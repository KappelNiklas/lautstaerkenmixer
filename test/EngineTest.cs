// Prüft die Engine Ende-zu-Ende auf einem Wiedergabegerät, das niemand hört (Standard: "Steam Streaming Speakers").
// Ein zweiter Prozess spielt einen 1-kHz-Ton, die Engine stellt ihn ein, der Geräte-Loopback misst das Ergebnis.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace Mixer
{
    static class EngineTest
    {
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint n);
            void GetAt(uint i, IntPtr key);
            void GetValue([MarshalAs(UnmanagedType.LPArray)] byte[] key, IntPtr variant);
        }

        static IMMDevice Find(string name)
        {
            IMMDeviceCollection c;
            CoreAudio.CreateEnumerator().EnumAudioEndpoints(0, 1, out c);
            uint n;
            c.GetCount(out n);
            var key = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0").ToByteArray().Concat(BitConverter.GetBytes(14)).ToArray();
            for (uint i = 0; i < n; i++)
            {
                IMMDevice d;
                c.Item(i, out d);
                object store;
                d.OpenPropertyStore(0, out store);
                IntPtr v = Marshal.AllocHGlobal(24);
                ((IPropertyStore)store).GetValue(key, v);
                string s = Marshal.PtrToStringUni(Marshal.ReadIntPtr(v, 8));
                if (s.Contains(name)) return d;
                Console.WriteLine("  (Gerät: " + s + ")");
            }
            throw new Exception("Gerät nicht gefunden: " + name);
        }

        static void Tone(string device, float amplitude, double seconds)
        {
            var client = CoreAudio.Activate<IAudioClient>(Find(device));
            var fmt = WaveFormat.Float48kStereo();
            client.Initialize(0, CoreAudio.AutoConvert | CoreAudio.GoodSrc, 1000000, 0, ref fmt, IntPtr.Zero);
            uint size, pad;
            client.GetBufferSize(out size);
            var render = CoreAudio.Service<IAudioRenderClient>(client);
            client.Start();
            long t = 0;
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < seconds)
            {
                client.GetCurrentPadding(out pad);
                int n = (int)(size - pad);
                var b = new float[n * 2];
                for (int i = 0; i < n; i++, t++) b[2 * i] = b[2 * i + 1] = amplitude * (float)Math.Sin(2 * Math.PI * 1000 * t / 48000);
                IntPtr p;
                render.GetBuffer((uint)n, out p);
                Marshal.Copy(b, 0, p, n * 2);
                render.ReleaseBuffer((uint)n, 0);
                Thread.Sleep(20);
            }
        }

        /// <summary>Nimmt eine Sekunde vom Gerät auf: Amplitude bei 1 kHz, Rest (Störungen) in dB, Spitze.</summary>
        static void Measure(IMMDevice device, out double tone, out double noiseDb, out float peak)
        {
            var client = CoreAudio.Activate<IAudioClient>(device);
            var fmt = WaveFormat.Float48kStereo();
            client.Initialize(0, CoreAudio.Loopback | CoreAudio.AutoConvert | CoreAudio.GoodSrc, 5000000, 0, ref fmt, IntPtr.Zero);
            var cap = CoreAudio.Service<IAudioCaptureClient>(client);
            client.Start();
            var x = new float[48000];
            int have = 0;
            var watch = Stopwatch.StartNew();
            while (have < x.Length && watch.ElapsedMilliseconds < 4000)
            {
                uint n;
                cap.GetNextPacketSize(out n);
                if (n == 0) { Thread.Sleep(5); continue; }
                IntPtr p; uint frames, flags; ulong a, q;
                cap.GetBuffer(out p, out frames, out flags, out a, out q);
                var b = new float[frames * 2];
                if ((flags & 2) == 0) Marshal.Copy(p, b, 0, b.Length);
                cap.ReleaseBuffer(frames);
                for (int i = 0; i < frames && have < x.Length; i++) x[have++] = b[2 * i];
            }
            client.Stop();
            double re = 0, im = 0, sum = 0;
            peak = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double w = 2 * Math.PI * 1000 * i / 48000;
                re += x[i] * Math.Cos(w); im += x[i] * Math.Sin(w); sum += (double)x[i] * x[i];
                peak = Math.Max(peak, Math.Abs(x[i]));
            }
            tone = 2 * Math.Sqrt(re * re + im * im) / x.Length;
            double rest = Math.Max(1e-20, sum / x.Length - tone * tone / 2);
            noiseDb = 10 * Math.Log10(rest / Math.Max(1e-20, tone * tone / 2));
        }

        static float SessionVolume(IMMDevice device, uint pid)
        {
            IAudioSessionEnumerator l;
            CoreAudio.Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out l);
            int n;
            l.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IAudioSessionControl2 c;
                l.GetSession(i, out c);
                uint p;
                c.GetProcessId(out p);
                if (p == pid) { float v; ((ISimpleAudioVolume)c).GetMasterVolume(out v); return v; }
            }
            return -1;
        }

        static uint focus; // simulierter Vordergrund, 0 = keine App

        static bool SessionMuted(IMMDevice device, uint pid)
        {
            for (int attempt = 0; attempt < 20; attempt++, Thread.Sleep(250)) // frisch gestarteter Prozess
            {
                IAudioSessionEnumerator l;
                CoreAudio.Activate<IAudioSessionManager2>(device).GetSessionEnumerator(out l);
                int n;
                l.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IAudioSessionControl2 c;
                    l.GetSession(i, out c);
                    uint p;
                    c.GetProcessId(out p);
                    if (p == pid) { bool m; ((ISimpleAudioVolume)c).GetMute(out m); return m; }
                }
            }
            throw new Exception("Sitzung nicht gefunden");
        }

        static int failures;
        static void Check(bool ok, string text) { if (!ok) failures++; Console.WriteLine((ok ? "OK      " : "FEHLER  ") + text); }

        static Process Play(string exe, string device, string amp, int sec)
        {
            return Process.Start(new ProcessStartInfo(exe, "tone \"" + device + "\" " + amp + " " + sec) { UseShellExecute = false, CreateNoWindow = true });
        }

        [MTAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "tone")
            {
                Tone(args[1], float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), double.Parse(args[3]));
                return 0;
            }
            string deviceName = args.Length > 0 ? args[0] : "Steam Streaming Speakers";
            var device = Find(deviceName);
            // Nur dieses Gerät anfassen, damit der Test echte Apps in Ruhe lässt.
            string deviceId;
            device.GetId(out deviceId);
            Func<string, AudioEngine> create = folder => new AudioEngine(folder, deviceId, () => focus);
            string self = Assembly.GetExecutingAssembly().Location;
            string dir = Path.Combine(Path.GetTempPath(), "mixertest" + Process.GetCurrentProcess().Id);
            Directory.CreateDirectory(dir);
            string toneExe = Path.Combine(dir, "MixerTestTon.exe");
            File.Copy(self, toneExe);
            string key = toneExe.ToLowerInvariant();

            var player = Play(toneExe, deviceName, "0.3", 60);
            var engine = create(dir);
            try
            {
                Thread.Sleep(1500);
                double tone, noise;
                float peak;
                Measure(device, out tone, out noise, out peak);
                double reference = tone;
                Console.WriteLine("Referenz 100 %: Ton " + tone.ToString("F4") + ", Störabstand " + noise.ToString("F1") + " dB");
                foreach (int percent in new[] { 0, 50, 100, 101, 150, 200, 30, 200 })
                {
                    engine.SetPercent(key, percent);
                    Thread.Sleep(1200);
                    Measure(device, out tone, out noise, out peak);
                    double got = tone / reference * 100;
                    Check(Math.Abs(got - percent) < 3 && (percent == 0 || noise < -40),
                        percent + " % -> " + got.ToString("F1") + " %, Störungen " + noise.ToString("F1") + " dB, Spitze " + peak.ToString("F3"));
                }
                engine.SetMuted(key, true);
                Thread.Sleep(600);
                Measure(device, out tone, out noise, out peak);
                Check(tone < 0.001, "Stumm bei 200 % -> " + tone.ToString("F5"));
                engine.SetMuted(key, false);

                engine.Shutdown();
                Check(Math.Abs(SessionVolume(device, (uint)player.Id) - 1) < 0.001, "Nach dem Beenden steht die App wieder auf 100 %");

                engine = create(dir);
                Thread.Sleep(1500);
                var info = engine.Snapshot().FirstOrDefault(a => a.Key == key);
                Check(info != null && info.Percent == 200, "Verstärkung nach Neustart gemerkt");
                player.Kill();
                player.WaitForExit();
                Thread.Sleep(1500);
                engine.Shutdown();
                player = Play(toneExe, deviceName, "0.8", 60);
                Thread.Sleep(1500);
                float left = SessionVolume(device, (uint)player.Id);
                Check(left > 0.99f, "App während Verstärkung geschlossen, Mixer aus, App neu gestartet -> Lautstärke " + left);

                engine = create(dir);
                Thread.Sleep(2500);
                Measure(device, out tone, out noise, out peak);
                Check(peak <= 1.0f && noise < -30, "Lauter Ton (0,8) bei 200 % wird sauber begrenzt: Spitze " + peak.ToString("F3") + ", Verzerrung " + noise.ToString("F1") + " dB");

                // Nur die App im Fokus hören. Prozess 4 (System) steht für irgendeine andere App.
                uint tonePid = (uint)player.Id, other = 4;
                engine.SetPercent(key, 100);
                focus = other;
                engine.FocusOnly = true;
                Thread.Sleep(300);
                Check(SessionMuted(device, tonePid), "Fokus-Modus: andere App im Fokus -> stumm");
                var app = engine.Snapshot().First(a => a.Key == key);
                Check(app.Silenced && !app.Muted, "Fokus-Modus zählt nicht als Stummschalten durch den Nutzer");
                focus = tonePid;
                Thread.Sleep(150);
                Check(!SessionMuted(device, tonePid), "In den Fokus geholt -> nach höchstens 150 ms hörbar");
                focus = 0;
                Thread.Sleep(700);
                Check(!SessionMuted(device, tonePid), "Taskleiste/Desktop angeklickt -> letzte App bleibt hörbar");
                focus = other;
                Thread.Sleep(150);
                focus = (uint)Process.GetCurrentProcess().Id;
                Thread.Sleep(150);
                Check(!SessionMuted(device, tonePid), "Hilfsprozess ohne Fenster gehört zur App, die ihn gestartet hat");
                engine.SetMuted(key, true);
                Thread.Sleep(700);
                focus = other;
                Thread.Sleep(700);
                engine.FocusOnly = false;
                Thread.Sleep(300);
                Check(SessionMuted(device, tonePid), "Vom Nutzer stummgeschaltet -> bleibt nach dem Fokus-Modus stumm");
                engine.SetMuted(key, false);
                Thread.Sleep(300);
                engine.FocusOnly = true;
                Thread.Sleep(300);
                engine.SetPercent(key, 200);
                Thread.Sleep(1500);
                Measure(device, out tone, out noise, out peak);
                Check(tone < 0.001, "Im Hintergrund stumm, auch bei 200 %");
                engine.Shutdown();
                Check(!SessionMuted(device, tonePid) && SessionVolume(device, tonePid) > 0.99f, "Mixer beendet -> App wieder hörbar");

                engine = create(dir);
                Thread.Sleep(1500);
                Check(engine.FocusOnly && SessionMuted(device, tonePid), "Option nach Neustart gemerkt");
                player.Kill();
                player.WaitForExit();
                Thread.Sleep(1500);
                engine.Shutdown();
                player = Play(toneExe, deviceName, "0.3", 30);
                Thread.Sleep(1500);
                Check(!SessionMuted(device, (uint)player.Id), "Im Hintergrund geschlossen, Mixer aus, App neu gestartet -> hörbar");
            }
            finally
            {
                engine.Shutdown();
                if (!player.HasExited) { player.Kill(); player.WaitForExit(); }
                try { Directory.Delete(dir, true); } catch { }
            }
            Console.WriteLine(failures == 0 ? "Alles in Ordnung" : failures + " Fehler");
            return failures;
        }
    }
}
