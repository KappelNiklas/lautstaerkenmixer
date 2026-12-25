using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Mixer
{
    /// <summary>Momentaufnahme einer App für die Oberfläche.</summary>
    sealed class AppInfo
    {
        public string Key, Name, Path, Problem;
        public int Percent;
        public bool Muted, CanBoost;
        public float Peak;
    }

    /// <summary>
    /// Findet alle Audiositzungen, fasst sie pro Programm zusammen und stellt deren Lautstärke ein.
    /// Alles COM läuft auf einem eigenen Thread; die Oberfläche spricht nur über Set*/Snapshot damit.
    /// </summary>
    sealed class AudioEngine
    {
        const string SystemKey = "::system";
        public const int MaxPercent = 200;

        sealed class Session
        {
            public string Id, DeviceId, AppKey;
            public uint Pid;
            public IAudioSessionControl2 Control;
            public ISimpleAudioVolume Volume { get { return (ISimpleAudioVolume)Control; } }
            public int State;
        }

        sealed class App
        {
            public string Key, Name, Path, Problem;
            public int Percent = 100;
            public bool Muted;
            public float Peak;
            public readonly List<Session> Sessions = new List<Session>();
            public readonly List<Booster> Boosters = new List<Booster>();
            public DateTime LastActive = DateTime.UtcNow, RetryAt;
        }

        readonly Thread thread;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object();
        readonly Dictionary<string, int> pendingPercent = new Dictionary<string, int>();
        readonly Dictionary<string, bool> pendingMute = new Dictionary<string, bool>();
        List<AppInfo> snapshot = new List<AppInfo>();
        volatile bool stop;

        // Nur vom Engine-Thread benutzt:
        readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;
        readonly Dictionary<string, Session> sessions = new Dictionary<string, Session>();
        readonly Dictionary<string, App> apps = new Dictionary<string, App>();
        readonly Dictionary<string, int> boosts = new Dictionary<string, int>();
        readonly string boostFile;
        IMMDeviceEnumerator enumerator;

        public AudioEngine(string dataFolder)
        {
            Directory.CreateDirectory(dataFolder);
            boostFile = Path.Combine(dataFolder, "boosts.txt");
            thread = new Thread(Run) { IsBackground = true, Name = "AudioEngine" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void SetPercent(string key, int percent)
        {
            lock (gate) pendingPercent[key] = Math.Max(0, Math.Min(MaxPercent, percent));
            wake.Set();
        }

        public void SetMuted(string key, bool muted)
        {
            lock (gate) pendingMute[key] = muted;
            wake.Set();
        }

        readonly ManualResetEvent scanned = new ManualResetEvent(false);
        public void WaitForFirstScan(int milliseconds) { scanned.WaitOne(milliseconds); }

        public List<AppInfo> Snapshot() { lock (gate) return snapshot; }

        /// <summary>Beendet die Verstärkung und gibt allen Apps ihre normale Lautstärke zurück.</summary>
        public void Shutdown()
        {
            stop = true;
            wake.Set();
            thread.Join(5000);
        }

        void Run()
        {
            LoadBoosts();
            DateTime nextScan = DateTime.MinValue;
            while (!stop)
            {
                try
                {
                    if (enumerator == null) enumerator = CoreAudio.CreateEnumerator();
                    ApplyPending();
                    if (DateTime.UtcNow >= nextScan)
                    {
                        Scan();
                        nextScan = DateTime.UtcNow.AddMilliseconds(500);
                    }
                    UpdateLevels();
                    Publish();
                }
                catch (Exception ex)
                {
                    // Etwa beim Neustart des Windows-Audiodienstes: gleich noch einmal versuchen.
                    Debug.WriteLine(ex);
                    enumerator = null;
                    wake.WaitOne(1000);
                }
                wake.WaitOne(40);
            }
            foreach (var app in apps.Values)
                if (boosts.ContainsKey(app.Key)) StopBoost(app);
            RepairStoredVolumes();
        }

        void ApplyPending()
        {
            List<KeyValuePair<string, int>> percents;
            List<KeyValuePair<string, bool>> mutes;
            lock (gate)
            {
                percents = pendingPercent.ToList();
                mutes = pendingMute.ToList();
                pendingPercent.Clear();
                pendingMute.Clear();
            }
            foreach (var p in percents)
            {
                App app;
                if (!apps.TryGetValue(p.Key, out app)) continue;
                app.Percent = app.Key == SystemKey ? Math.Min(100, p.Value) : p.Value;
                if (app.Percent > 100)
                {
                    int old;
                    bool changed = !boosts.TryGetValue(app.Key, out old) || old != app.Percent;
                    if (!boosts.ContainsKey(app.Key)) app.RetryAt = DateTime.MinValue;
                    boosts[app.Key] = app.Percent;
                    if (changed) SaveBoosts();
                    EnsureBoost(app);
                }
                else
                {
                    if (boosts.Remove(app.Key)) { StopBoost(app); SaveBoosts(); }
                    app.Problem = null;
                    foreach (var s in app.Sessions) SetVolume(s, app.Percent / 100f);
                }
            }
            foreach (var m in mutes)
            {
                App app;
                if (!apps.TryGetValue(m.Key, out app)) continue;
                app.Muted = m.Value;
                foreach (var s in app.Sessions)
                    try { s.Volume.SetMute(m.Value, IntPtr.Zero); } catch { }
            }
        }

        void Scan()
        {
            var seen = new HashSet<string>();
            IMMDeviceCollection devices;
            enumerator.EnumAudioEndpoints(0, 1, out devices);
            uint count;
            devices.GetCount(out count);
            for (uint i = 0; i < count; i++)
            {
                IMMDevice device = null;
                IAudioSessionManager2 manager = null;
                IAudioSessionEnumerator list = null;
                try
                {
                    devices.Item(i, out device);
                    string deviceId;
                    device.GetId(out deviceId);
                    manager = CoreAudio.Activate<IAudioSessionManager2>(device);
                    manager.GetSessionEnumerator(out list);
                    int n;
                    list.GetCount(out n);
                    for (int k = 0; k < n; k++) AddSession(list, k, deviceId, seen);
                }
                catch (Exception ex) { Debug.WriteLine(ex); } // Gerät gerade abgezogen
                finally
                {
                    CoreAudio.Release(list);
                    CoreAudio.Release(manager);
                    CoreAudio.Release(device);
                }
            }
            CoreAudio.Release(devices);

            foreach (var gone in sessions.Values.Where(s => !seen.Contains(s.Id)).ToList())
            {
                sessions.Remove(gone.Id);
                App app = apps[gone.AppKey];
                app.Sessions.Remove(gone);
                CoreAudio.Release(gone.Control);
                if (app.Sessions.Count == 0)
                {
                    StopBoost(app);
                    apps.Remove(app.Key);
                }
            }

            foreach (var app in apps.Values)
            {
                if (boosts.ContainsKey(app.Key)) { EnsureBoost(app); ReadMute(app); }
                else ReadVolume(app);
            }
        }

        void AddSession(IAudioSessionEnumerator list, int index, string deviceId, HashSet<string> seen)
        {
            IAudioSessionControl2 control = null;
            bool keep = false;
            try
            {
                list.GetSession(index, out control);
                int state;
                control.GetState(out state);
                if (state == 2) return;
                string id;
                control.GetSessionInstanceIdentifier(out id);
                id = deviceId + "|" + id;
                if (sessions.ContainsKey(id)) { seen.Add(id); return; }

                uint pid;
                control.GetProcessId(out pid);
                bool system = control.IsSystemSoundsSession() == 0 || pid == 0;
                if (pid == ownPid) return;
                string path = system ? null : Processes.Path(pid);
                string key = system ? SystemKey : path != null ? path.ToLowerInvariant() : "pid:" + pid;

                App app;
                if (!apps.TryGetValue(key, out app))
                {
                    app = new App { Key = key, Path = path, Name = system ? "Systemsounds" : DisplayName(path, pid) };
                    int boost;
                    if (boosts.TryGetValue(key, out boost)) app.Percent = boost;
                    apps[key] = app;
                }
                var session = new Session { Id = id, DeviceId = deviceId, AppKey = key, Pid = pid, Control = control, State = state };
                app.Sessions.Add(session);
                sessions[id] = session;
                seen.Add(id);
                keep = true;
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
            finally { if (!keep) CoreAudio.Release(control); }
        }

        static string DisplayName(string path, uint pid)
        {
            if (path == null) return "Prozess " + pid;
            try
            {
                string text = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
            }
            catch { }
            return Path.GetFileNameWithoutExtension(path);
        }

        void ReadMute(App app)
        {
            try
            {
                bool all = app.Sessions.Count > 0;
                foreach (var s in app.Sessions) { bool m; s.Volume.GetMute(out m); all &= m; }
                app.Muted = all;
            }
            catch { }
        }

        /// <summary>Übernimmt Änderungen, die außerhalb gemacht wurden (Windows-Mixer oder die App selbst).</summary>
        void ReadVolume(App app)
        {
            ReadMute(app);
            float max = -1;
            foreach (var s in app.Sessions)
            {
                try
                {
                    float v;
                    s.Volume.GetMasterVolume(out v);
                    if (Math.Abs(v - Booster.Attenuation) < 0.0002f)
                    {
                        // Überbleibsel einer Verstärkung, die nicht sauber beendet wurde.
                        SetVolume(s, 1);
                        v = 1;
                    }
                    max = Math.Max(max, v);
                }
                catch { }
            }
            if (max >= 0) app.Percent = (int)Math.Round(max * 100);
        }

        static void SetVolume(Session s, float volume)
        {
            try
            {
                float now;
                s.Volume.GetMasterVolume(out now);
                if (Math.Abs(now - volume) > 0.0001f) s.Volume.SetMasterVolume(volume, IntPtr.Zero);
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }

        /// <summary>
        /// Windows nimmt immer den ganzen Prozessbaum auf. Hat ein Unterprozess einer anderen App eigenen Ton
        /// (z. B. ein Spiel unter Steam), würde er mitverstärkt; dann bleibt die App bei 100 %.
        /// </summary>
        string FindConflict(App app, Dictionary<uint, uint> parents)
        {
            foreach (var pid in app.Sessions.Select(s => s.Pid).Distinct())
            {
                if (Processes.IsDescendant(ownPid, pid, parents))
                    return "Über 100 % nicht möglich: Der Mixer wurde von dieser App gestartet.";
                foreach (var other in sessions.Values)
                    if (other.AppKey != app.Key && other.Pid != 0 && Processes.IsDescendant(other.Pid, pid, parents))
                        return "Über 100 % gerade nicht möglich: Hier würde auch „" + apps[other.AppKey].Name + "“ verstärkt.";
            }
            return null;
        }

        void EnsureBoost(App app)
        {
            float gain = app.Percent / 100f;
            app.Boosters.ForEach(b => b.Gain = gain);
            if (DateTime.UtcNow < app.RetryAt) return;

            var parents = Processes.Parents();
            string conflict = FindConflict(app, parents);
            if (conflict != null) { StopBoost(app); app.Problem = conflict; return; }

            if (app.Sessions.Any(s => s.State == 1)) app.LastActive = DateTime.UtcNow;
            if (DateTime.UtcNow - app.LastActive > TimeSpan.FromSeconds(30))
            {
                // Spielt nichts: Streams schließen, damit der PC in den Energiesparmodus gehen kann.

                StopBoost(app);
                return;

            }

            // Ein Booster je Prozess; Unterprozesse derselben App sind in der Aufnahme schon enthalten.
            var pids = app.Sessions.Select(s => s.Pid).Distinct().ToList();
            var roots = pids.Where(p => !pids.Any(q => q != p && Processes.IsDescendant(p, q, parents))).ToList();
            var wanted = new Dictionary<uint, string>();
            foreach (var root in roots)
            {
                wanted[root] = app.Sessions
                    .Where(s => s.Pid == root || Processes.IsDescendant(s.Pid, root, parents))
                    .OrderByDescending(s => s.State == 1).First().DeviceId;
            }

            foreach (var b in app.Boosters.ToList())
            {
                string device;
                if (b.Error == null && wanted.TryGetValue(b.Pid, out device) && device == b.DeviceId) { wanted.Remove(b.Pid); continue; }
                b.Stop();
                app.Boosters.Remove(b);
            }
            foreach (var w in wanted)
            {
                var b = new Booster(w.Key, w.Value, gain);
                if (!b.WaitReady())
                {
                    Debug.WriteLine(b.Error);
                    b.Stop();
                    StopBoost(app);
                    app.Problem = "Verstärkung konnte nicht gestartet werden (benötigt Windows 10 Version 2004 oder neuer).";
                    app.RetryAt = DateTime.UtcNow.AddSeconds(5);
                    return;
                }
                app.Boosters.Add(b);
            }
            app.Problem = null;
            foreach (var s in app.Sessions) SetVolume(s, Booster.Attenuation);
        }

        void StopBoost(App app)
        {
            app.Boosters.ForEach(b => b.Stop());
            app.Boosters.Clear();
            foreach (var s in app.Sessions) SetVolume(s, 1);
        }

        /// <summary>
        /// Windows merkt sich die Lautstärke jeder App in der Registry. Wurde eine App geschlossen, während sie
        /// verstärkt war, steht dort noch unser abgesenkter Wert: auf 100 % zurücksetzen.
        /// </summary>
        static void RepairStoredVolumes()
        {
            try
            {
                using (var store = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore"))
                {
                    if (store == null) return;
                    foreach (var name in store.GetSubKeyNames())
                        using (var key = store.OpenSubKey(name + @"\{219ED5A0-9CBF-4F3A-B927-37C9E5C5F14F}", true))
                        {
                            var value = key == null ? null : key.GetValue("3") as byte[]; // PROPVARIANT mit float ab Byte 8
                            if (value == null || value.Length < 12 || value[0] != 4) continue;
                            if (Math.Abs(BitConverter.ToSingle(value, 8) - Booster.Attenuation) > 0.0002f) continue;
                            BitConverter.GetBytes(1f).CopyTo(value, 8);
                            key.SetValue("3", value, RegistryValueKind.Binary);
                        }
                }
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }

        void UpdateLevels()
        {
            foreach (var app in apps.Values)
            {
                bool wasActive = app.Sessions.Any(s => s.State == 1);
                float peak = 0;
                foreach (var s in app.Sessions)
                {
                    try
                    {
                        s.Control.GetState(out s.State);
                        float p;
                        ((IAudioMeterInformation)s.Control).GetPeakValue(out p);
                        peak = Math.Max(peak, p);
                    }
                    catch { }
                }
                if (app.Boosters.Count > 0) peak = app.Boosters.Max(b => b.Peak);
                app.Peak = app.Muted ? 0 : peak;
                // Wiedergabe beginnt nach einer Pause: Verstärkung sofort wieder starten.
                if (!wasActive && app.Boosters.Count == 0 && boosts.ContainsKey(app.Key) && app.Sessions.Any(s => s.State == 1))
                    EnsureBoost(app);
            }
        }

        void Publish()
        {
            var list = apps.Values
                .OrderBy(a => a.Key == SystemKey).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Key)
                .Select(a => new AppInfo
                {
                    Key = a.Key, Name = a.Name, Path = a.Path, Problem = a.Problem, Percent = a.Percent,
                    Muted = a.Muted, Peak = a.Peak, CanBoost = a.Key != SystemKey
                }).ToList();
            lock (gate) snapshot = list;
            scanned.Set();
        }

        void LoadBoosts()
        {
            try
            {
                foreach (var line in File.ReadAllLines(boostFile, Encoding.UTF8))
                {
                    var parts = line.Split(new[] { '\t' }, 2);
                    int percent;
                    if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out percent)
                        && percent > 100 && percent <= MaxPercent) boosts[parts[1]] = percent;
                }
            }
            catch (IOException) { } // noch keine Datei
        }

        void SaveBoosts()
        {
            try { File.WriteAllLines(boostFile, boosts.Select(b => b.Value + "\t" + b.Key), Encoding.UTF8); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }
}
