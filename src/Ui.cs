using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Mixer
{
    /// <summary>Farben für helles und dunkles Windows-Design.</summary>
    static class Theme
    {
        // Name, dunkel, hell
        static readonly string[,] Colors =
        {
            { "Bg", "#16171B", "#FBFBFD" },
            { "Surface", "#1E1F25", "#F1F2F6" },
            { "Hover", "#32343E", "#DFE1E9" },
            { "Switch", "#5A5D6B", "#8C90A0" },
            { "Text", "#F1F2F6", "#191B22" },
            { "Quiet", "#A3A6B3", "#5D6170" },
            { "Track", "#2A2C34", "#E3E5EC" },
            { "TrackBoost", "#352D20", "#F5E8CF" },
            { "Fill", "#2B47E8", "#2B47E8" },
            { "Level", "#8297FF", "#8297FF" },
            { "BoostFill", "#D98C0B", "#EA9E1C" },
            { "BoostLevel", "#FFCE73", "#FFD78A" },
            { "BoostText", "#FFB52E", "#8F5600" },
            { "Handle", "#FFFFFF", "#FFFFFF" },
            { "BoostHandle", "#241800", "#241800" },
        };

        public static bool WindowsIsLight()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k != null && k.GetValue("AppsUseLightTheme") is int && (int)k.GetValue("AppsUseLightTheme") == 1;
        }

        public static void Apply(ResourceDictionary resources, bool light)
        {
            for (int i = 0; i < Colors.GetLength(0); i++)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colors[i, light ? 2 : 1]));
                brush.Freeze();
                resources[Colors[i, 0]] = brush;
            }
        }
    }

    /// <summary>Das Fenster samt Symbol neben der Uhr. Schließen versteckt nur, beendet wird über das Symbol.</summary>
    sealed class MixerWindow
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Lautstaerkenmixer";
        readonly AudioEngine engine;
        readonly Window window;
        readonly AppList rows;
        readonly Flyout flyout;
        readonly FrameworkElement empty, list;
        readonly CheckBox autostart, focusOnly;
        readonly Forms.NotifyIcon tray;
        readonly DispatcherTimer timer;
        readonly string hintFile;
        bool shownBefore, closedByThisClick;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public MixerWindow(AudioEngine engine, string dataFolder)
        {
            this.engine = engine;
            hintFile = Path.Combine(dataFolder, "hinweis-gezeigt");
            using (var s = Resource("Window.xaml")) window = (Window)XamlReader.Load(s);
            using (var s = Resource("app.ico"))
            {
                var icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                window.Icon = icon;
                ((Image)window.FindName("EmptyLogo")).Source = icon.Decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            }
            rows = new AppList(engine, (StackPanel)window.FindName("Rows"));
            list = (FrameworkElement)window.FindName("List");
            empty = (FrameworkElement)window.FindName("Empty");
            autostart = (CheckBox)window.FindName("Autostart");
            autostart.Click += delegate { SetAutostart(autostart.IsChecked == true); };
            focusOnly = (CheckBox)window.FindName("FocusOnly");
            focusOnly.ToolTip = FocusHint;
            focusOnly.Click += delegate { engine.FocusOnly = focusOnly.IsChecked == true; };
            ((Button)window.FindName("ResetAll")).Click += delegate { rows.ResetAll(); };
            window.Closing += (o, e) => { e.Cancel = true; HideToTray(); };

            flyout = new Flyout(engine, window);
            ApplyTheme(Theme.WindowsIsLight());
            flyout.SourceInitialized += delegate
            {
                ApplyTheme(Theme.WindowsIsLight());
                int round = 2;
                DwmSetWindowAttribute(new WindowInteropHelper(flyout).Handle, 33, ref round, 4); // runde Ecken
            };
            window.SourceInitialized += delegate { ApplyTheme(Theme.WindowsIsLight()); };
            SystemEvents.UserPreferenceChanged += (o, e) =>
            {
                if (e.Category == UserPreferenceCategory.General)
                    window.Dispatcher.BeginInvoke(new Action(() => ApplyTheme(Theme.WindowsIsLight())));
            };

            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
            timer.Tick += delegate { Refresh(); };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Fenster öffnen", null, delegate { ShowWindow(); });
            menu.Items.Add("Beenden", null, delegate { Application.Current.Shutdown(); });
            using (var s = Resource("app.ico"))
                tray = new Forms.NotifyIcon
                {
                    Icon = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize),
                    Text = "Lautstärkenmixer", ContextMenuStrip = menu, Visible = true
                };
            // Schon das Drücken der Maustaste schließt ein offenes Flyout; das Loslassen soll es dann nicht wieder öffnen.
            tray.MouseDown += (o, e) => closedByThisClick = flyout.IsVisible || DateTime.UtcNow - flyout.HiddenAt < TimeSpan.FromMilliseconds(250);
            tray.MouseClick += (o, e) => { if (e.Button == Forms.MouseButtons.Left && !closedByThisClick) ShowFlyout(); };
            flyout.IsVisibleChanged += delegate { UpdateTimer(); };
            window.IsVisibleChanged += delegate { UpdateTimer(); };
        }

        public const string FocusHint = "Alle anderen Apps sind stumm, bis du zu ihnen wechselst. Systemsounds bleiben an.";

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        void ApplyTheme(bool light)
        {
            Theme.Apply(window.Resources, light);
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int dark = light ? 0 : 1;
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            // Titelleiste in Fensterfarbe (ab Windows 11, sonst wirkungslos)
            var c = ((SolidColorBrush)window.Resources["Bg"]).Color;
            int bgr = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(handle, 35, ref bgr, 4);
        }

        /// <summary>Aktualisiert nur, solange etwas zu sehen ist.</summary>
        void UpdateTimer() { timer.IsEnabled = window.IsVisible || flyout.IsVisible; }

        void ShowFlyout()
        {
            engine.WaitForFirstScan(1500);
            flyout.Open(engine.Snapshot());
        }

        public void ShowWindow()
        {
            autostart.IsChecked = GetAutostart();
            if (!shownBefore) engine.WaitForFirstScan(1500);
            RefreshWindow(engine.Snapshot());
            if (!shownBefore)
            {
                // Beim ersten Öffnen passt sich die Höhe der Anzahl der Apps an, danach bestimmt der Nutzer.
                shownBefore = true;
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(window.Width - 16, double.PositiveInfinity));
                double wanted = content.DesiredSize.Height + 40;
                window.Height = Math.Max(340, Math.Min(wanted, Math.Min(760, SystemParameters.WorkArea.Height - 60)));
            }
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        void HideToTray()
        {
            window.Hide();
            if (File.Exists(hintFile)) return;
            try { File.WriteAllText(hintFile, ""); } catch (IOException) { }
            tray.ShowBalloonTip(5000, "Der Mixer läuft weiter", "Klick auf das Symbol neben der Uhr für die Lautstärken. Rechtsklick → Beenden schließt ihn ganz.", Forms.ToolTipIcon.None);
        }

        public void DisposeTray() { tray.Visible = false; tray.Dispose(); }

        static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        static bool GetAutostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                var value = k == null ? null : k.GetValue(RunName) as string;
                return value != null && value.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        static void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, "\"" + ExePath + "\" --tray");
                else k.DeleteValue(RunName, false);
            }
        }

        void Refresh()
        {
            var apps = engine.Snapshot();
            if (window.IsVisible && window.WindowState != WindowState.Minimized) RefreshWindow(apps);
            if (flyout.IsVisible) flyout.Refresh(apps);
        }

        void RefreshWindow(List<AppInfo> apps)
        {
            rows.Refresh(apps);
            focusOnly.IsChecked = engine.FocusOnly;
            empty.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Visibility = apps.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>
    /// Kleines Fenster direkt über der Taskleiste, das nur die Regler zeigt. Öffnet per Klick auf das Symbol
    /// neben der Uhr und verschwindet, sobald man woanders hinklickt (oder Esc drückt).
    /// </summary>
    sealed class Flyout : Window
    {
        const double Gap = 12;
        readonly AudioEngine engine;
        readonly AppList rows;
        readonly CheckBox focusOnly = new CheckBox { Content = "Nur die App im Fokus hören", ToolTip = MixerWindow.FocusHint, HorizontalAlignment = HorizontalAlignment.Left };
        readonly TextBlock empty = new TextBlock { Text = "Gerade nutzt keine App den Ton.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 12) };
        System.Drawing.Rectangle area;
        public DateTime HiddenAt { get; private set; }

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        const uint NoSize = 1, NoZOrder = 4, NoActivate = 16;

        public Flyout(AudioEngine engine, Window owner)
        {
            this.engine = engine;
            Title = "Lautstärken";
            Resources = owner.Resources; // dieselben Stile und Farben, auch beim Wechsel hell/dunkel
            FontFamily = owner.FontFamily;
            FontSize = owner.FontSize;
            UseLayoutRounding = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 380;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Text");

            var panel = new StackPanel();
            rows = new AppList(engine, panel);
            var content = new StackPanel { Margin = new Thickness(16, 8, 12, 8) };
            content.Children.Add(empty);
            content.Children.Add(panel);
            focusOnly.Click += delegate { engine.FocusOnly = focusOnly.IsChecked == true; };
            var footer = new Border { Child = focusOnly, Padding = new Thickness(16, 12, 16, 12) };
            footer.SetResourceReference(Border.BackgroundProperty, "Surface");
            DockPanel.SetDock(footer, Dock.Bottom);
            var layout = new DockPanel();
            layout.Children.Add(footer);
            layout.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = layout;

            SizeChanged += delegate { if (IsVisible) Place(); }; // eine App kam dazu oder verschwand
            Deactivated += delegate { Dismiss(); };
            PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) Dismiss(); };
            Closing += (o, e) => { e.Cancel = true; Dismiss(); };
        }

        public void Refresh(List<AppInfo> apps)
        {
            rows.Refresh(apps);
            focusOnly.IsChecked = engine.FocusOnly;
            empty.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Open(List<AppInfo> apps)
        {
            Refresh(apps);
            var handle = new WindowInteropHelper(this).EnsureHandle();
            // Erst auf den richtigen Bildschirm schieben, damit Windows die passende Skalierung meldet.
            area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            SetWindowPos(handle, IntPtr.Zero, area.Left + area.Width / 2, area.Top + area.Height / 2, 0, 0, NoSize | NoZOrder | NoActivate);
            MaxHeight = Math.Min(560, area.Height / VisualTreeHelper.GetDpi(this).DpiScaleY - 2 * Gap);
            UpdateLayout();
            Place();
            Show();
            Place();
            Activate();
        }

        void Dismiss()
        {
            if (!IsVisible) return;
            HiddenAt = DateTime.UtcNow;
            Hide();
        }

        /// <summary>Rechts unten über der Taskleiste.</summary>
        void Place()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            int x = (int)(area.Right - (ActualWidth + Gap) * dpi.DpiScaleX), y = (int)(area.Bottom - (ActualHeight + Gap) * dpi.DpiScaleY);
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | NoActivate);
        }
    }

    /// <summary>Hält die Zeilen in einem Panel auf dem Stand der Engine.</summary>
    sealed class AppList
    {
        readonly AudioEngine engine;
        readonly Panel panel;
        readonly Dictionary<string, AppRow> byKey = new Dictionary<string, AppRow>();

        public AppList(AudioEngine engine, Panel panel) { this.engine = engine; this.panel = panel; }

        public void ResetAll() { foreach (var r in byKey.Values) r.Change(100); }

        public void Refresh(List<AppInfo> apps)
        {
            var keys = new HashSet<string>(apps.Select(a => a.Key));
            foreach (var old in byKey.Keys.Where(k => !keys.Contains(k)).ToList())
            {
                panel.Children.Remove(byKey[old].Root);
                byKey.Remove(old);
            }
            for (int i = 0; i < apps.Count; i++)
            {
                AppRow row;
                if (!byKey.TryGetValue(apps[i].Key, out row))
                {
                    byKey[apps[i].Key] = row = new AppRow(engine, apps[i]);
                    panel.Children.Insert(Math.Min(i, panel.Children.Count), row.Root);
                }
                row.Update(apps[i]);
            }
        }
    }

    /// <summary>Eine Zeile: Symbol, darüber Name und Prozentwert, darunter der Regler, rechts der Stummschalter.</summary>
    sealed class AppRow
    {
        static readonly FontFamily Glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        static readonly string GlyphOn = ((char)0xE767).ToString(), GlyphMuted = ((char)0xE74F).ToString();

        public readonly Grid Root = new Grid { Margin = new Thickness(0, 8, 0, 10) };
        readonly AudioEngine engine;
        readonly string key;
        readonly VolumeSlider slider;
        readonly Button percent, mute;
        readonly TextBlock name, problem;
        bool updating, muted, silenced;
        DateTime lastChange;

        public AppRow(AudioEngine engine, AppInfo app)
        {
            this.engine = engine;
            key = app.Key;
            // Dieselben Spalten wie die Skala in Window.xaml: 48 | Regler | 46
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            FrameworkElement icon;
            var source = app.Path == null ? null : LoadIcon(app.Path);
            if (source != null)
            {
                icon = new Image { Source = source };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            }
            else
            {
                var glyph = new TextBlock { Text = ((char)(app.CanBoost ? 0xE8D6 : 0xE7F5)).ToString(), FontFamily = Glyphs, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "Quiet");
                var box = new Border { CornerRadius = new CornerRadius(8), Child = glyph };
                box.SetResourceReference(Border.BackgroundProperty, "Track");
                icon = box;
            }
            icon.Width = icon.Height = 34;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.VerticalAlignment = VerticalAlignment.Center;
            Place(icon, 0, 0);
            Grid.SetRowSpan(icon, 2);

            percent = new Button { Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(8, 0, -6, 0), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Auf 100 % zurücksetzen" };
            Typography.SetNumeralAlignment(percent, FontNumeralAlignment.Tabular);
            percent.Click += delegate { Change(100); };
            DockPanel.SetDock(percent, Dock.Right);
            name = new TextBlock { Text = app.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = app.Path, VerticalAlignment = VerticalAlignment.Center };
            var top = new DockPanel();
            top.Children.Add(percent);
            top.Children.Add(name);
            Place(top, 0, 1);

            slider = new VolumeSlider { Maximum = AudioEngine.MaxPercent, SmallChange = 1, LargeChange = 10, IsMoveToPointEnabled = true, CanBoost = app.CanBoost };
            AutomationProperties.SetName(slider, "Lautstärke " + app.Name);
            slider.ValueChanged += (o, e) => { if (!updating) Change((int)Math.Round(slider.Value)); };
            Place(slider, 1, 1);

            mute = new Button { Padding = new Thickness(0), Width = 36, Height = 32, HorizontalAlignment = HorizontalAlignment.Right, FontFamily = Glyphs, FontSize = 17 };
            mute.Click += delegate { lastChange = DateTime.UtcNow; ShowMuted(!muted, silenced); engine.SetMuted(key, muted); };
            Place(mute, 1, 2);

            problem = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
            problem.SetResourceReference(TextBlock.ForegroundProperty, "BoostText");
            Place(problem, 2, 1);
            ShowMuted(app.Muted, app.Silenced);
        }

        void Place(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            Root.Children.Add(element);
        }

        public void Change(int value)
        {
            if (!slider.CanBoost) value = Math.Min(100, value);
            lastChange = DateTime.UtcNow;
            ShowPercent(value);
            engine.SetPercent(key, value);
        }

        public void Update(AppInfo app)
        {
            // Pegel in dB (-60…0), damit auch leiser Ton sichtbar ist; fällt weich ab statt zu flackern.
            double level = app.Peak <= 0.001 ? 0 : 1 + 20 * Math.Log10(Math.Min(1, app.Peak)) / 60;
            slider.Level = Math.Max(level, Math.Max(0, slider.Level - 0.04));
            problem.Text = app.Problem ?? "";
            problem.Visibility = app.Problem == null ? Visibility.Collapsed : Visibility.Visible;
            // Während der Bedienung nicht mit einem noch veralteten Stand dazwischenfunken.
            if (slider.IsMouseCaptureWithin || DateTime.UtcNow - lastChange < TimeSpan.FromMilliseconds(800)) return;
            ShowMuted(app.Muted, app.Silenced);
            ShowPercent(app.Percent);
        }

        void ShowPercent(int value)
        {
            updating = true;
            slider.Value = value;
            updating = false;
            string text = value + " %";
            if (!text.Equals(percent.Content)) percent.Content = text;
            percent.SetResourceReference(Control.ForegroundProperty, muted || silenced ? "Quiet" : value > 100 ? "BoostText" : "Text");
        }

        void ShowMuted(bool value, bool inBackground)
        {
            if (muted == value && silenced == inBackground && mute.Content != null) return;
            muted = value;
            silenced = inBackground;
            mute.Content = value ? GlyphMuted : GlyphOn;
            mute.SetResourceReference(Control.ForegroundProperty, value ? "Text" : "Quiet");
            if (value) mute.SetResourceReference(Control.BackgroundProperty, "Track");
            else mute.ClearValue(Control.BackgroundProperty);
            mute.ToolTip = value ? "Ton einschalten" : "Stummschalten";
            AutomationProperties.SetName(mute, (string)mute.ToolTip);
            name.SetResourceReference(TextBlock.ForegroundProperty, value || silenced ? "Quiet" : "Text");
            slider.Opacity = value || silenced ? 0.35 : 1;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIconsW(string file, int index, int cx, int cy, out IntPtr icon, out uint id, uint count, uint flags);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        /// <summary>Symbol in 64 px, damit es auch bei hoher Skalierung scharf bleibt.</summary>
        static ImageSource LoadIcon(string path)
        {
            IntPtr handle;
            uint id;
            uint found = PrivateExtractIconsW(path, 0, 64, 64, out handle, out id, 1, 0);
            if (found == 0 || found == uint.MaxValue || handle == IntPtr.Zero) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            catch (Exception) { return null; }
            finally { DestroyIcon(handle); }
        }
    }

    public sealed class VolumeSlider : Slider
    {
        public static readonly DependencyProperty LevelProperty = DependencyProperty.Register("Level", typeof(double), typeof(VolumeSlider));
        public static readonly DependencyProperty CanBoostProperty = DependencyProperty.Register("CanBoost", typeof(bool), typeof(VolumeSlider), new PropertyMetadata(true));
        public double Level { get { return (double)GetValue(LevelProperty); } set { SetValue(LevelProperty, value); } }
        public bool CanBoost { get { return (bool)GetValue(CanBoostProperty); } set { SetValue(CanBoostProperty, value); } }
    }

    /// <summary>
    /// Zeichnet den Regler: Die Füllung zeigt die eingestellte Lautstärke (blau bis 100 %, darüber gelb),
    /// der hellere Teil darin den aktuellen Pegel. Eine Lücke markiert 100 %.
    /// </summary>
    public sealed class VolumeBar : FrameworkElement
    {
        static FrameworkPropertyMetadata Meta(object value) { return new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender); }
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(VolumeBar), Meta(0.0));
        public static readonly DependencyProperty LevelProperty = DependencyProperty.Register("Level", typeof(double), typeof(VolumeBar), Meta(0.0));
        public static readonly DependencyProperty CanBoostProperty = DependencyProperty.Register("CanBoost", typeof(bool), typeof(VolumeBar), Meta(true));
        public double Value { get { return (double)GetValue(ValueProperty); } set { SetValue(ValueProperty, value); } }
        public double Level { get { return (double)GetValue(LevelProperty); } set { SetValue(LevelProperty, value); } }
        public bool CanBoost { get { return (bool)GetValue(CanBoostProperty); } set { SetValue(CanBoostProperty, value); } }

        /// <summary>Wird nicht gezeichnet, sondern löst beim Wechsel hell/dunkel das Neuzeichnen aus.</summary>
        public static readonly DependencyProperty PaletteProperty = DependencyProperty.Register("Palette", typeof(Brush), typeof(VolumeBar), Meta(null));
        public Brush Palette { get { return (Brush)GetValue(PaletteProperty); } set { SetValue(PaletteProperty, value); } }

        Brush Color(string name) { return (Brush)FindResource(name); }

        protected override void OnRender(DrawingContext dc)
        {
            const double grip = 14, radius = 8, gap = 1.5; // grip = Breite des (unsichtbaren) Thumb in Window.xaml
            double w = ActualWidth, h = ActualHeight, half = w / 2;
            if (w <= grip) return;
            double handle = grip / 2 + (w - grip) * Value / AudioEngine.MaxPercent;
            double fill = Math.Min(w, handle + grip / 2);
            if (Value <= 100) fill = Math.Min(fill, half - gap); // bei 100 % genau bis zur Marke
            double level = fill * Level;

            // Zwei Hälften, außen rund, an der 100-%-Marke gerade.
            DrawZone(dc, new Rect(0, 0, half - gap, h), CanBoost ? new CornerRadius(radius, 2, 2, radius) : new CornerRadius(radius),
                fill, level, "Track", "Fill", "Level");
            if (CanBoost)
                DrawZone(dc, new Rect(half + gap, 0, half - gap, h), new CornerRadius(2, radius, radius, 2),
                    fill, level, "TrackBoost", "BoostFill", "BoostLevel");

            double x = Value <= 100 ? Math.Min(handle, half - gap - grip / 2) : Math.Max(handle, half + gap + 4);
            dc.DrawRoundedRectangle(Color(Value > 100 ? "BoostHandle" : "Handle"), null, new Rect(x - 2, h / 2 - 7, 4, 14), 2, 2);
        }

        void DrawZone(DrawingContext dc, Rect zone, CornerRadius corners, double fill, double level, string track, string fillBrush, string levelBrush)
        {
            dc.PushClip(Rounded(zone, corners));
            dc.DrawRectangle(Color(track), null, zone);
            if (fill > zone.Left) dc.DrawRectangle(Color(fillBrush), null, new Rect(zone.Left, 0, fill - zone.Left, zone.Height));
            // Pegel als Streifen unten in der Füllung, damit der Griff immer gut zu sehen ist.
            if (level > zone.Left) dc.DrawRectangle(Color(levelBrush), null, new Rect(zone.Left, zone.Height - 5, level - zone.Left, 5));
            dc.Pop();
        }

        static Geometry Rounded(Rect r, CornerRadius c)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(r.Left + c.TopLeft, r.Top), true, true);
                s.LineTo(new Point(r.Right - c.TopRight, r.Top), false, false);
                s.ArcTo(new Point(r.Right, r.Top + c.TopRight), new Size(c.TopRight, c.TopRight), 0, false, SweepDirection.Clockwise, false, false);
                s.LineTo(new Point(r.Right, r.Bottom - c.BottomRight), false, false);
                s.ArcTo(new Point(r.Right - c.BottomRight, r.Bottom), new Size(c.BottomRight, c.BottomRight), 0, false, SweepDirection.Clockwise, false, false);
                s.LineTo(new Point(r.Left + c.BottomLeft, r.Bottom), false, false);
                s.ArcTo(new Point(r.Left, r.Bottom - c.BottomLeft), new Size(c.BottomLeft, c.BottomLeft), 0, false, SweepDirection.Clockwise, false, false);
                s.LineTo(new Point(r.Left, r.Top + c.TopLeft), false, false);
                s.ArcTo(new Point(r.Left + c.TopLeft, r.Top), new Size(c.TopLeft, c.TopLeft), 0, false, SweepDirection.Clockwise, false, false);
            }
            g.Freeze();
            return g;
        }
    }
}
