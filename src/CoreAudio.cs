// COM-Schnittstellen der Windows Core Audio API (nur was gebraucht wird).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Mixer
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorClass { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, uint stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        void OpenPropertyStore(uint access, [MarshalAs(UnmanagedType.IUnknown)] out object store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out uint state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr sessionGuid, uint flags, out IntPtr control);
        void GetSimpleAudioVolume(IntPtr sessionGuid, uint flags, out IntPtr volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(out int state); // 0 inaktiv, 1 aktiv, 2 beendet
        void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr context);
        void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr context);
        void GetGroupingParam(out Guid param);
        void SetGroupingParam(ref Guid param, IntPtr context);
        void RegisterAudioSessionNotification(IntPtr events);
        void UnregisterAudioSessionNotification(IntPtr events);
        void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, IntPtr context);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        void GetPeakValue(out float peak);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, ref WaveFormat format, IntPtr sessionGuid);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        void GetBuffer(uint frames, out IntPtr data);
        void ReleaseBuffer(uint frames, uint flags);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpc);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SampleRate, BytesPerSecond;
        public ushort BlockAlign, Bits, ExtraSize;

        /// <summary>32-Bit-Float, Stereo, 48 kHz.</summary>
        public static WaveFormat Float48kStereo()
        {
            return new WaveFormat { Tag = 3, Channels = 2, SampleRate = 48000, BytesPerSecond = 384000, BlockAlign = 8, Bits = 32 };
        }
    }

    static class CoreAudio
    {
        public const uint Loopback = 0x00020000, EventCallback = 0x00040000, AutoConvert = 0x80000000, GoodSrc = 0x08000000;
        const uint ClsCtxAll = 23;

        public static IMMDeviceEnumerator CreateEnumerator()
        {
            return (IMMDeviceEnumerator)new MMDeviceEnumeratorClass();
        }

        public static T Activate<T>(IMMDevice device)
        {
            Guid iid = typeof(T).GUID;
            object o;
            device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o);
            return (T)o;
        }

        public static T Service<T>(IAudioClient client)
        {
            Guid iid = typeof(T).GUID;
            object o;
            client.GetService(ref iid, out o);
            return (T)o;
        }

        public static void Release(object o)
        {
            if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ActivationParams { public int Type; public uint ProcessId; public int Mode; }

        [StructLayout(LayoutKind.Sequential)]
        struct PropVariantBlob { public ushort Vt, R1, R2, R3; public uint Size; public IntPtr Data; }

        [DllImport("mmdevapi.dll", PreserveSig = false)]
        static extern void ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid iid,
            IntPtr activationParams, IActivateAudioInterfaceCompletionHandler handler,
            out IActivateAudioInterfaceAsyncOperation operation);

        class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) { Done.Set(); }
        }

        /// <summary>Audio-Client, der nur den Ton eines Prozesses (samt Unterprozessen) aufnimmt. Ab Windows 10 2004.</summary>
        public static IAudioClient ActivateProcessLoopback(uint pid)
        {
            var p = new ActivationParams { Type = 1, ProcessId = pid, Mode = 0 };
            IntPtr blob = Marshal.AllocHGlobal(Marshal.SizeOf(p));
            IntPtr variant = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(PropVariantBlob)));
            bool completed = false;
            try
            {
                Marshal.StructureToPtr(p, blob, false);
                Marshal.StructureToPtr(new PropVariantBlob { Vt = 65, Size = (uint)Marshal.SizeOf(p), Data = blob }, variant, false);
                var handler = new Completion();
                Guid iid = typeof(IAudioClient).GUID;
                IActivateAudioInterfaceAsyncOperation op;
                ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, variant, handler, out op);
                completed = handler.Done.WaitOne(3000);
                if (!completed) throw new TimeoutException("Process-Loopback antwortet nicht");
                int hr;
                object result;
                op.GetActivateResult(out hr, out result);
                Marshal.ThrowExceptionForHR(hr);
                return (IAudioClient)result;
            }
            finally
            {
                // Nach einem Timeout könnte Windows die Parameter noch lesen: dann lieber nicht freigeben.
                if (completed) { Marshal.FreeHGlobal(blob); Marshal.FreeHGlobal(variant); }
            }
        }
    }

    static class Processes
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Entry
        {
            public uint Size, Usage, Pid;
            public IntPtr Heap;
            public uint Module, Threads, ParentPid;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
        }

        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref Entry e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref Entry e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);

        /// <summary>pid → Elternprozess-pid für alle laufenden Prozesse.</summary>
        public static Dictionary<uint, uint> Parents()
        {
            var map = new Dictionary<uint, uint>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == new IntPtr(-1)) return map;
            var e = new Entry { Size = (uint)Marshal.SizeOf(typeof(Entry)) };
            for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e)) map[e.Pid] = e.ParentPid;
            CloseHandle(snap);
            return map;
        }

        public static bool IsDescendant(uint pid, uint ancestor, Dictionary<uint, uint> parents)
        {
            for (int depth = 0; depth < 32; depth++)
            {
                uint parent;
                if (!parents.TryGetValue(pid, out parent) || parent == 0 || parent == pid) return false;
                if (parent == ancestor) return true;
                pid = parent;
            }
            return false;
        }

        public static string Path(uint pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid); // QUERY_LIMITED_INFORMATION: geht auch bei Admin-Programmen
            if (h == IntPtr.Zero) return null;
            var sb = new StringBuilder(1024);
            uint size = 1024;
            bool ok = QueryFullProcessImageNameW(h, 0, sb, ref size);
            CloseHandle(h);
            return ok ? sb.ToString() : null;
        }
    }
}
