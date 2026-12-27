using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Mixer
{
    /// <summary>Ermittelt, welche App gerade im Vordergrund ist.</summary>
    static class Focus
    {
        delegate bool EnumProc(IntPtr hwnd, IntPtr param);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr hwnd, StringBuilder name, int size);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr param);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr hwnd);

        // Taskleiste, Desktop, Alt+Tab, Startmenü usw. sind keine Apps: Dort bleibt die zuletzt benutzte App hörbar.
        static readonly HashSet<string> ShellClasses = new HashSet<string>
        {
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
            "TaskSwitcherWnd", "TaskListThumbnailWnd", "ForegroundStaging"
        };
        static readonly HashSet<string> ShellPrograms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SearchHost.exe", "SearchApp.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "ShellHost.exe",
            "TextInputHost.exe", "LockApp.exe", "LogonUI.exe"
        };

        static IntPtr lastWindow;
        static uint lastPid;

        /// <summary>Prozess des Fensters im Vordergrund oder 0, wenn dort gerade keine App ist.</summary>
        public static uint ForegroundPid()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return 0;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (hwnd == lastWindow && lastPid != 0) return lastPid;
            lastWindow = hwnd;
            lastPid = 0;

            var name = new StringBuilder(256);
            GetClassNameW(hwnd, name, name.Capacity);
            if (ShellClasses.Contains(name.ToString())) return 0;
            string exe = Path.GetFileName(Processes.Path(pid) ?? "");
            if (ShellPrograms.Contains(exe)) return 0;
            if (exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Rahmen einer Store-App: Die eigentliche App steckt in einem Unterfenster.
                uint host = pid, inner = 0;
                EnumChildWindows(hwnd, (child, p) =>
                {
                    uint c;
                    GetWindowThreadProcessId(child, out c);
                    if (c != host) inner = c;
                    return inner == 0;
                }, IntPtr.Zero);
                if (inner == 0) { lastWindow = IntPtr.Zero; return 0; } // Fenster ist noch im Aufbau
                pid = inner;
            }
            return lastPid = pid;
        }

        /// <summary>Alle Prozesse, die ein eigenes sichtbares Fenster haben.</summary>
        public static HashSet<uint> WithWindow()
        {
            var pids = new HashSet<uint>();
            EnumWindows((hwnd, p) =>
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (IsWindowVisible(hwnd) && GetWindowTextLengthW(hwnd) > 0) pids.Add(pid);
                return true;
            }, IntPtr.Zero);
            return pids;
        }
    }
}
