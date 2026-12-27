using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Mixer
{
    /// <summary>
    /// Verstärkt einen Prozess über 100 %. Windows selbst kann eine App nur leiser machen. Deshalb wird das
    /// Original auf <see cref="Attenuation"/> abgesenkt, der Ton des Prozesses (32-Bit-Float, daher ohne
    /// hörbaren Verlust) abgegriffen und verstärkt auf demselben Gerät wieder ausgegeben.
    /// </summary>
    sealed class Booster
    {
        /// <summary>Lautstärke des Originals während der Verstärkung. Krummer Wert, damit er eindeutig von uns stammt.</summary>
#if TEST
        public const float Attenuation = 0.0137f; // anderer Wert, damit ein nebenher laufender Mixer nicht eingreift
#else
        public const float Attenuation = 0.0123f;
#endif

        const int TargetFrames = 960;  // 20 ms Puffer
        const int MaxFrames = 3840;    // 80 ms: darüber wird verworfen, damit die Verzögerung nicht wächst

        public readonly uint Pid;
        public readonly string DeviceId;
        volatile float gain;           // 1.0 = 100 %
        volatile float peak;
        volatile bool stop;
        volatile Exception error;
        readonly Thread thread;
        readonly ManualResetEvent ready = new ManualResetEvent(false);
        readonly AutoResetEvent signal = new AutoResetEvent(false);

        public Booster(uint pid, string deviceId, float gain)
        {
            Pid = pid;
            DeviceId = deviceId;
            this.gain = gain;
            thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Booster " + pid };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public float Gain { set { gain = value; } }
        public float Peak { get { return peak; } }
        public Exception Error { get { return error; } }

        /// <summary>Wartet, bis Aufnahme und Wiedergabe laufen. false = fehlgeschlagen.</summary>
        public bool WaitReady() { return ready.WaitOne(5000) && error == null; }

        public void Stop()
        {
            stop = true;
            signal.Set();
            thread.Join(1000);
        }

        [DllImport("avrt.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref uint index);

        unsafe void Run()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioClient capClient = null, renClient = null;
            IAudioCaptureClient capture = null;
            IAudioRenderClient render = null;
            try
            {
                uint task = 0;
                AvSetMmThreadCharacteristicsW("Pro Audio", ref task);

                enumerator = CoreAudio.CreateEnumerator();
                enumerator.GetDevice(DeviceId, out device);
                var fmt = WaveFormat.Float48kStereo();

                renClient = CoreAudio.Activate<IAudioClient>(device);
                renClient.Initialize(0, CoreAudio.AutoConvert | CoreAudio.GoodSrc, 1500000, 0, ref fmt, IntPtr.Zero);
                uint renSize;
                renClient.GetBufferSize(out renSize);
                render = CoreAudio.Service<IAudioRenderClient>(renClient);

                capClient = CoreAudio.ActivateProcessLoopback(Pid);
                capClient.Initialize(0, CoreAudio.Loopback | CoreAudio.EventCallback | CoreAudio.AutoConvert | CoreAudio.GoodSrc,
                    2000000, 0, ref fmt, IntPtr.Zero);
                capClient.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
                capture = CoreAudio.Service<IAudioCaptureClient>(capClient);

                var limiter = new Limiter();
                var buffer = new float[48000 * 2];
                float current = 0;     // geglättete Verstärkung
                int guard = 0;         // Restdauer der Schutz-Stummschaltung in Frames
                double fill = TargetFrames;

                renClient.Start();
                capClient.Start();
                ready.Set();

                while (!stop)
                {
                    signal.WaitOne(100);
                    if (stop) break;
                    uint state;
                    device.GetState(out state);
                    uint padding;
                    renClient.GetCurrentPadding(out padding); // wirft, wenn das Gerät weg ist
                    bool any = false;

                    while (true)
                    {
                        uint next;
                        capture.GetNextPacketSize(out next);
                        if (next == 0) break;
                        any = true;

                        IntPtr data;
                        uint frames, flags;
                        ulong pos, qpc;
                        capture.GetBuffer(out data, out frames, out flags, out pos, out qpc);
                        int n = (int)Math.Min(frames, 48000u);
                        float* src = (float*)data;
                        bool silent = (flags & 2) != 0;
                        float inPeak = 0;
                        for (int i = 0; i < n * 2; i++)
                        {
                            float x = silent ? 0 : src[i];
                            buffer[i] = x;
                            if (x < 0) x = -x;
                            if (x > inPeak) inPeak = x;
                        }
                        capture.ReleaseBuffer(frames);

                        // Gehörschutz: Lauter als das abgesenkte Original kann das Signal nicht sein. Ist es das doch,
                        // ist noch unabgesenkter Ton darin (neue Sitzung, Umschaltmoment) und darf nicht 100-fach raus.
                        if (inPeak > Attenuation * 1.5f) guard = 1440;
                        bool blocked = guard > 0;
                        guard = Math.Max(0, guard - n);
                        if (blocked) current = 0;
                        float target = blocked ? 0 : gain / Attenuation;
                        float step = (target - current) / n;
                        for (int i = 0; i < n; i++)
                        {
                            current += step;
                            buffer[2 * i] *= current;
                            buffer[2 * i + 1] *= current;
                        }
                        current = target;

                        int count = limiter.Process(buffer, n);
                        float outPeak = limiter.TakePeak();
                        peak = Math.Max(outPeak, peak * 0.85f);

                        renClient.GetCurrentPadding(out padding);
                        if (padding == 0)
                        {
                            Write(render, null, 0, TargetFrames);
                            padding = TargetFrames;
                            fill = TargetFrames;
                        }
                        if (padding + count > MaxFrames || padding + count + 1 > renSize) continue;

                        // Aufnahme- und Wiedergabeuhr laufen minimal auseinander: ab und zu ein Frame weglassen/verdoppeln.
                        fill += (padding - fill) * 0.02;
                        int adjust = 0;
                        if (count > 1 && fill > TargetFrames + 480) adjust = -1;
                        else if (count > 1 && fill < TargetFrames - 480) adjust = 1;
                        if (adjust == 1)
                        {
                            buffer[2 * count] = buffer[2 * count - 2];
                            buffer[2 * count + 1] = buffer[2 * count - 1];
                        }
                        count += adjust;
                        if (count > 0) Write(render, buffer, count, count);
                    }
                    if (!any) peak *= 0.7f;
                }
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                peak = 0;
                try { if (capClient != null) capClient.Stop(); } catch { }
                try { if (renClient != null) renClient.Stop(); } catch { }
                CoreAudio.Release(capture);
                CoreAudio.Release(render);
                CoreAudio.Release(capClient);
                CoreAudio.Release(renClient);
                CoreAudio.Release(device);
                CoreAudio.Release(enumerator);
                ready.Set();
            }
        }

        static void Write(IAudioRenderClient render, float[] samples, int count, int frames)
        {
            IntPtr dst;
            render.GetBuffer((uint)frames, out dst);
            if (samples == null) { render.ReleaseBuffer((uint)frames, 2); return; }
            Marshal.Copy(samples, 0, dst, count * 2);
            render.ReleaseBuffer((uint)frames, 0);
        }
    }

    /// <summary>
    /// Vorausschauender Begrenzer: hält die Spitzen unter 0,98, ohne sie hart abzuschneiden. Arbeitet in Blöcken
    /// von 1 ms mit 1 ms Vorlauf; an jeder Blockgrenze gilt das Minimum der beiden Nachbarblöcke.
    /// </summary>
    sealed class Limiter
    {
        const int Block = 48;
        const float Ceiling = 0.98f, Release = 0.015f;
        float[] pending = new float[Block * 2], filling = new float[Block * 2];
        float pendingLimit = 1, edge = 1, peak;
        int filled;
        readonly float[] input = new float[48000 * 2];

        /// <summary>Verarbeitet die Frames an Ort und Stelle und liefert die Anzahl fertiger Frames (ganze Blöcke).</summary>
        public int Process(float[] data, int frames)
        {
            Array.Copy(data, input, frames * 2);
            int done = 0;
            for (int f = 0; f < frames; f++)
            {
                filling[2 * filled] = input[2 * f];
                filling[2 * filled + 1] = input[2 * f + 1];
                if (++filled < Block) continue;
                filled = 0;

                float max = 0;
                for (int i = 0; i < Block * 2; i++) max = Math.Max(max, Math.Abs(filling[i]));
                float limit = max > Ceiling ? Ceiling / max : 1;
                float next = Math.Min(Math.Min(pendingLimit, limit), edge + (1 - edge) * Release);
                for (int i = 0; i < Block; i++)
                {
                    float g = edge + (next - edge) * i / Block;
                    float l = pending[2 * i] * g, r = pending[2 * i + 1] * g;
                    data[2 * done] = l;
                    data[2 * done + 1] = r;
                    peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                    done++;
                }
                edge = next;
                pendingLimit = limit;
                var swap = pending; pending = filling; filling = swap;
            }
            return done;
        }

        public float TakePeak() { float p = peak; peak = 0; return p; }
    }
}
