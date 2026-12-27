using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("Lautstärkenmixer")]
[assembly: AssemblyProduct("Lautstärkenmixer")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Mixer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Lautstaerkenmixer.Show", out first))
            {
                if (!first) { show.Set(); return; } // läuft schon: vorhandenes Fenster zeigen

                var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lautstaerkenmixer");
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var engine = new AudioEngine(data);
                AppDomain.CurrentDomain.UnhandledException += delegate { engine.Shutdown(); };
                app.SessionEnding += delegate { engine.Shutdown(); };
                var ui = new MixerWindow(engine, data);
                ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(ui.ShowWindow)); }, null, -1, false);
                if (!args.Contains("--tray")) ui.ShowWindow();
                app.Run();
                ui.DisposeTray();
                engine.Shutdown();
            }
        }
    }
}
