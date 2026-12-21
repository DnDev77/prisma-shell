using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Prisma
{
    public class WallpaperItem
    {
        public string Name, Kind, File;   // Kind: image, live, video
    }

    // Papeis de parede: imagens da Prisma Shell, "Horizonte vivo" (animado) e video do usuario rodando atras dos icones.
    public static class Wallpapers
    {
        static readonly string[][] Names =
        {
            new[] { "prisma-dark", "Horizonte" }, new[] { "prisma-prism", "Prisma" },
            new[] { "prisma-graphite", "Grafite" }, new[] { "prisma-aurora", "Aurora" }
        };

        public static string Dir
        {
            get
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                var c = new[]
                {
                    Path.Combine(Brand.Root, "Wallpapers"),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "Wallpapers")),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "assets")),
                    Path.Combine(baseDir, "wallpapers")
                };
                return c.FirstOrDefault(d => Directory.Exists(d) && Directory.GetFiles(d, "prisma-*.*").Length > 0) ?? c[0];
            }
        }

        public static List<WallpaperItem> BuiltIn()
        {
            var list = new List<WallpaperItem>();
            string dir = Dir;
            foreach (var n in Names)
            {
                string f = new[] { ".jpg", ".png" }.Select(e => Path.Combine(dir, n[0] + e)).FirstOrDefault(File.Exists);
                if (f != null) list.Add(new WallpaperItem { Name = n[1], Kind = "image", File = f });
            }
            var first = list.FirstOrDefault();
            if (first != null) list.Insert(1, new WallpaperItem { Name = "Horizonte vivo", Kind = "live", File = first.File });
            return list;
        }

        public static bool IsCurrent(WallpaperItem w)
        {
            return string.Equals(Config.S.WallpaperKind, w.Kind, StringComparison.OrdinalIgnoreCase) && string.Equals(Config.S.Wallpaper, w.File, StringComparison.OrdinalIgnoreCase);
        }

        public static void Apply(string kind, string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
            Config.S.WallpaperKind = kind;
            Config.S.Wallpaper = file;
            Config.Save();
            if (kind == "image") { WallpaperHost.Stop(); SetStatic(file); }
            else
            {
                if (kind == "live") SetStatic(file);
                WallpaperHost.Start(kind, file);
            }
        }

        public static void SetStatic(string file)
        {
            Task.Factory.StartNew(delegate
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                    {
                        k.SetValue("WallpaperStyle", "10");
                        k.SetValue("TileWallpaper", "0");
                    }
                    Native.SystemParametersInfoSet(Native.SPI_SETDESKWALLPAPER, 0, file, Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE);
                }
                catch (Exception ex) { Log.Write("wallpaper: " + ex.Message); }
                App.UI(delegate { if (DockWindow.Instance != null) DockWindow.Instance.RefreshGlass(); });
            });
        }

        public static void PickImage()
        {
            var d = new OpenFileDialog { Title = "Escolher imagem", Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp;*.webp|Todos|*.*" };
            if (d.ShowDialog() == true) Apply("image", d.FileName);
        }

        public static void PickVideo()
        {
            var d = new OpenFileDialog { Title = "Escolher vídeo", Filter = "Vídeos|*.mp4;*.m4v;*.mov;*.wmv;*.avi|Todos|*.*" };
            if (d.ShowDialog() == true) Apply("video", d.FileName);
        }

        public static void Restore()
        {
            string k = Config.S.WallpaperKind ?? "system";
            if ((k == "video" || k == "live") && File.Exists(Config.S.Wallpaper ?? "")) WallpaperHost.Start(k, Config.S.Wallpaper);
        }

        static string thumbKey;
        static ImageSource thumbCache;

        // Miniatura do papel de parede atual (previa do Dock nos Ajustes).
        public static ImageSource CurrentThumb(int width)
        {
            string f = null;
            string k = Config.S.WallpaperKind ?? "";
            if ((k == "image" || k == "live") && File.Exists(Config.S.Wallpaper ?? "")) f = Config.S.Wallpaper;
            if (f == null)
            {
                try { using (var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) { var v = key != null ? key.GetValue("WallPaper") as string : null; if (!string.IsNullOrEmpty(v) && File.Exists(v)) f = v; } } catch { }
            }
            if (f == null) { var b = BuiltIn().FirstOrDefault(); if (b != null) f = b.File; }
            if (f == null) return null;
            string key2 = f + "|" + width;
            if (key2 != thumbKey) { thumbCache = Thumb(f, width); thumbKey = key2; }
            return thumbCache;
        }

        // Miniatura rapida (decodifica em baixa resolucao).
        public static ImageSource Thumb(string file, int width)
        {
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(file);
                b.DecodePixelWidth = width;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }
    }

    // Janela pendurada no WorkerW (camada do papel de parede, atras dos icones da area de trabalho).
    public class WallpaperHost : Window
    {
        static WallpaperHost inst;
        readonly string kind, file;
        MediaElement video;
        readonly List<Storyboard> boards = new List<Storyboard>();
        DispatcherTimer watch;
        bool paused;
        IntPtr hwnd;

        public static void Start(string kind, string file)
        {
            Stop();
            if (App.RenderOnly) return;
            try { inst = new WallpaperHost(kind, file); inst.Attach(); }
            catch (Exception ex) { Log.Write("wallpaper host: " + ex.Message); inst = null; }
        }

        public static void Stop()
        {
            if (inst == null) return;
            var i = inst;
            inst = null;
            try { if (i.watch != null) i.watch.Stop(); i.Close(); } catch { }
        }

        WallpaperHost(string kind, string file)
        {
            this.kind = kind; this.file = file;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Background = Brushes.Black;
            Title = "Prisma Wallpaper";
            Left = -32000; Top = -32000; Width = 64; Height = 64;
            var root = new Grid { ClipToBounds = true };
            if (kind == "video")
            {
                video = new MediaElement { Source = new Uri(file), LoadedBehavior = System.Windows.Controls.MediaState.Manual, UnloadedBehavior = System.Windows.Controls.MediaState.Stop, IsMuted = true, Stretch = Stretch.UniformToFill };
                video.MediaEnded += delegate { video.Position = TimeSpan.Zero; video.Play(); };
                video.MediaFailed += delegate(object s, ExceptionRoutedEventArgs e) { Log.Write("video wallpaper: " + (e.ErrorException != null ? e.ErrorException.Message : "falhou")); };
                root.Children.Add(video);
            }
            else BuildLive(root);
            Content = root;
        }

        void BuildLive(Grid root)
        {
            var img = new Image { Source = Wallpapers.Thumb(file, 2560), Stretch = Stretch.UniformToFill };
            root.Children.Add(img);
            var c = new Canvas();
            root.Children.Add(c);
            var rnd = new Random(7);
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double W = mon.Width / App.Scale, H = mon.Height / App.Scale;
            // brilhos que derivam devagar
            for (int i = 0; i < 3; i++)
            {
                double r = W * (0.18 + rnd.NextDouble() * 0.14);
                var blob = new Ellipse { Width = r * 2, Height = r * 2, IsHitTestVisible = false };
                var g = new RadialGradientBrush();
                g.GradientStops.Add(new GradientStop(Theme.C(i == 1 ? 0xB69CFFu : 0x7C4DFFu, (byte)(i == 1 ? 26 : 40)), 0));
                g.GradientStops.Add(new GradientStop(Theme.C(0x7C4DFF, 0), 1));
                blob.Fill = g;
                var tt = new TranslateTransform();
                blob.RenderTransform = tt;
                Canvas.SetLeft(blob, W * (0.15 + 0.3 * i) - r);
                Canvas.SetTop(blob, H * (0.1 + rnd.NextDouble() * 0.4) - r);
                c.Children.Add(blob);
                var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
                var ax = new DoubleAnimation(-W * 0.06, W * 0.06, TimeSpan.FromSeconds(38 + i * 9)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                var ay = new DoubleAnimation(-H * 0.04, H * 0.05, TimeSpan.FromSeconds(29 + i * 7)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                Storyboard.SetTarget(ax, blob); Storyboard.SetTargetProperty(ax, new PropertyPath("RenderTransform.X"));
                Storyboard.SetTarget(ay, blob); Storyboard.SetTargetProperty(ay, new PropertyPath("RenderTransform.Y"));
                sb.Children.Add(ax); sb.Children.Add(ay);
                Timeline.SetDesiredFrameRate(sb, 24);
                boards.Add(sb);
            }
            // estrelas piscando
            for (int i = 0; i < 70; i++)
            {
                double s = 1 + Math.Pow(rnd.NextDouble(), 3) * 2.4;
                var star = new Ellipse { Width = s, Height = s, Fill = Theme.B(0xF1EBFF, 255), IsHitTestVisible = false, Opacity = 0.2 };
                Canvas.SetLeft(star, rnd.NextDouble() * W);
                Canvas.SetTop(star, rnd.NextDouble() * H * 0.72);
                c.Children.Add(star);
                var a = new DoubleAnimation(0.08, 0.6 + rnd.NextDouble() * 0.4, TimeSpan.FromSeconds(1.6 + rnd.NextDouble() * 3.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(rnd.NextDouble() * 4) };
                var sb = new Storyboard();
                Storyboard.SetTarget(a, star); Storyboard.SetTargetProperty(a, new PropertyPath(UIElement.OpacityProperty));
                sb.Children.Add(a);
                Timeline.SetDesiredFrameRate(sb, 20);
                boards.Add(sb);
            }
            // estrela cadente de vez em quando
            var meteor = new Rectangle { Width = 140, Height = 1.4, RadiusX = 0.7, RadiusY = 0.7, Opacity = 0, IsHitTestVisible = false };
            meteor.Fill = new LinearGradientBrush(Theme.C(0xFFFFFF, 0), Theme.C(0xE9E1FF, 230), 0);
            meteor.RenderTransform = new TransformGroup { Children = { new RotateTransform(28), new TranslateTransform() } };
            c.Children.Add(meteor);
            var ms = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
            var mx = new DoubleAnimation(W * 0.25, W * 0.62, TimeSpan.FromSeconds(1.1)) { BeginTime = TimeSpan.FromSeconds(9) };
            var my = new DoubleAnimation(H * 0.05, H * 0.27, TimeSpan.FromSeconds(1.1)) { BeginTime = TimeSpan.FromSeconds(9) };
            var mo = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(9) };
            mo.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            mo.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.25))));
            mo.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.1))));
            var pause = new DoubleAnimation(0, 0, TimeSpan.FromSeconds(24));
            Storyboard.SetTarget(mx, meteor); Storyboard.SetTargetProperty(mx, new PropertyPath("RenderTransform.Children[1].X"));
            Storyboard.SetTarget(my, meteor); Storyboard.SetTargetProperty(my, new PropertyPath("RenderTransform.Children[1].Y"));
            Storyboard.SetTarget(mo, meteor); Storyboard.SetTargetProperty(mo, new PropertyPath(UIElement.OpacityProperty));
            Storyboard.SetTarget(pause, meteor); Storyboard.SetTargetProperty(pause, new PropertyPath(FrameworkElement.TagProperty));
            ms.Children.Add(mx); ms.Children.Add(my); ms.Children.Add(mo);
            ms.Duration = TimeSpan.FromSeconds(24);
            Timeline.SetDesiredFrameRate(ms, 30);
            boards.Add(ms);
        }

        void Attach()
        {
            Show();
            hwnd = new WindowInteropHelper(this).Handle;
            WindowTracker.Own.Add(hwnd);
            IntPtr worker = Desktop.WorkerW();
            if (worker == IntPtr.Zero) { Log.Write("wallpaper: WorkerW nao encontrado"); Close(); inst = null; return; }
            const int GWL_STYLE = -16;
            const long WS_CHILD = 0x40000000, WS_POPUP = 0x80000000;
            long style = Native.GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            Native.SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr((style & ~WS_POPUP) | WS_CHILD));
            Native.SetParent(hwnd, worker);
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
            Native.SetWindowPos(hwnd, IntPtr.Zero, mon.Left - vx, mon.Top - vy, mon.Width, mon.Height, 0x0004 | 0x0010 | 0x0040);
            if (video != null) video.Play();
            foreach (var b in boards) b.Begin(this, true);
            watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            watch.Tick += delegate { CheckCovered(); };
            watch.Start();
            Log.Write("papel de parede " + kind + ": " + file);
        }

        // Economiza GPU: pausa quando um app maximizado ou um jogo em tela cheia cobre a area de trabalho.
        void CheckCovered()
        {
            bool covered = WindowTracker.FullscreenForeground();
            if (!covered)
            {
                IntPtr fg = Native.GetForegroundWindow();
                covered = fg != IntPtr.Zero && Native.IsZoomed(fg) && WindowTracker.IsAppWindow(fg);
            }
            if (covered == paused) return;
            paused = covered;
            if (video != null) { if (covered) video.Pause(); else video.Play(); }
            foreach (var b in boards) { if (covered) b.Pause(this); else b.Resume(this); }
        }
    }

    public static class Desktop
    {
        // Pede ao Progman para criar o WorkerW atras dos icones e devolve o handle dele.
        public static IntPtr WorkerW()
        {
            IntPtr progman = Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
            IntPtr res;
            Native.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), 0, 1000, out res);
            Native.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out res);
            IntPtr worker = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr top, IntPtr l)
            {
                IntPtr view = Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view != IntPtr.Zero) worker = Native.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                return true;
            }, IntPtr.Zero);
            if (worker == IntPtr.Zero) worker = Native.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null); // Windows 11 24H2+
            return worker;
        }

        // Nenhuma janela de app aberta (nao minimizada) no monitor principal.
        public static bool Empty()
        {
            foreach (var w in WindowTracker.Windows)
            {
                if (!Native.IsWindowVisible(w.Hwnd) || Native.IsIconic(w.Hwnd)) continue;
                return false;
            }
            return true;
        }
    }

    // ------------------------------------------------------------------ "Hoje": tela editorial ao chegar na area de trabalho
    // Tipografia grande e fina (Inter Display ExtraLight), rotulos em negrito, uma linha no acento e o dia da semana
    // gigante e apagado ao fundo. Sem icones de "IA".
    public class HomeWindow : Window
    {
        static HomeWindow inst;
        static DispatcherTimer watcher;
        static bool suppressed;          // usuario fechou: so volta depois que algum app abrir e fechar
        static bool sawWindows = true;
        const double PW = 1080, PH = 600, M = 40, R = 30;
        static readonly CultureInfo Br = new CultureInfo("pt-BR");

        readonly Image backdrop = new Image { Stretch = Stretch.Fill };
        readonly TextBox box = new TextBox();
        readonly TextBlock hello, ask, hint, action, dayBig, timeT, monthT, mediaT, watermark, barLabel;
        readonly StackPanel stats = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        readonly StackPanel mediaRow;
        readonly List<FrameworkElement> stagger = new List<FrameworkElement>();
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly DispatcherTimer clock;
        BitmapSource snap;
        Action primary;

        public static void Watch()
        {
            watcher = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            watcher.Tick += delegate { Check(); };
            watcher.Start();
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
            first.Tick += delegate { first.Stop(); sawWindows = true; Check(); };
            first.Start();
        }

        static void Check()
        {
            bool empty = Desktop.Empty();
            bool blocked = !Config.S.Greeting || WindowTracker.FullscreenForeground() || SearchWindow.IsOpen || Modes.Quiet;
            if (!empty) { sawWindows = true; suppressed = false; if (inst != null && inst.IsVisible && !inst.IsActive) inst.Dismiss(); return; }
            if (blocked || suppressed || !sawWindows) return;
            sawWindows = false;
            ShowHome(false);
        }

        public static void ShowHome(bool force)
        {
            if (inst == null) inst = new HomeWindow();
            if (inst.IsVisible) { inst.Activate(); return; }
            inst.Present();
        }

        public static FrameworkElement SnapContent()
        {
            var w = new HomeWindow();
            w.Fill();
            double left, top;
            Spot(out left, out top);
            double s = App.Scale;
            w.backdrop.Source = Glass.Snapshot((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
            foreach (var e in w.stagger) e.Opacity = 1;
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            return c;
        }

        static void Spot(out double left, out double top)
        {
            RECT work;
            Native.PrimaryMonitor(out work);
            double s = App.Scale;
            left = (work.Left + work.Width / 2.0) / s - PW / 2 - M;
            top = (work.Top + work.Height / 2.0) / s - PH / 2 - M - 24;
        }

        static string Track(string s) { return string.Join("\u200A", s.ToCharArray().Select(c => c.ToString()).ToArray()); }

        static TextBlock Label(string s, Brush fg)
        {
            var t = Ui.Text(Track(s.ToUpper(Br)), 10.5, fg, FontWeights.Bold);
            return t;
        }

        HomeWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; Title = "Hoje";
            Width = PW + M * 2; Height = PH + M * 2;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            // painel de vidro
            var panel = new Grid { Width = PW, Height = PH, Margin = new Thickness(M) };
            panel.Clip = new RectangleGeometry(new Rect(0, 0, PW, PH), R, R);
            RenderOptions.SetBitmapScalingMode(backdrop, BitmapScalingMode.Linear);
            panel.Children.Add(backdrop);
            panel.Children.Add(new Border { Background = Theme.B(0x0B0A10, 192) });
            panel.Children.Add(new Border { Background = Glass.Sheen() });
            panel.Children.Add(new Border { Background = Glass.NoiseBrush() });

            // dia da semana gigante e apagado, cortado pela borda
            watermark = Ui.Display("", 250, Theme.B(0x7C4DFF, 38), FontWeights.Bold);
            watermark.TextTrimming = TextTrimming.None;
            watermark.HorizontalAlignment = HorizontalAlignment.Right;
            watermark.VerticalAlignment = VerticalAlignment.Bottom;
            watermark.Margin = new Thickness(0, 0, -30, -58);
            watermark.IsHitTestVisible = false;
            panel.Children.Add(watermark);
            panel.Children.Add(Glass.Liquid(R));

            var lay = new Grid { Margin = new Thickness(58, 48, 52, 40) };
            lay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            lay.RowDefinitions.Add(new RowDefinition());
            lay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // cabecalho: saudacao + pergunta no acento
            var head = new StackPanel();
            hello = Ui.Display("", 34, Theme.TextBrush, FontWeights.SemiBold);
            ask = Ui.Display("", 34, Theme.AccentLightBrush, FontWeights.SemiBold);
            ask.Margin = new Thickness(0, -2, 0, 0);
            head.Children.Add(hello);
            head.Children.Add(ask);
            lay.Children.Add(head);
            var esc = new Border { CornerRadius = new CornerRadius(8), Background = Theme.B(0xFFFFFF, 16), Padding = new Thickness(9, 3, 9, 4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0), Cursor = Cursors.Hand };
            esc.Child = Ui.Text("esc", 11, Theme.SubBrush, FontWeights.SemiBold);
            esc.MouseLeftButtonUp += delegate { suppressed = true; Dismiss(); };
            lay.Children.Add(esc);

            // meio: data gigante (esquerda) + numeros do dia (direita)
            var mid = new Grid();
            Grid.SetRow(mid, 1);
            mid.ColumnDefinitions.Add(new ColumnDefinition());
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
            var date = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            var tag = Label("Hoje", Theme.SubBrush);
            tag.Margin = new Thickness(2, 0, 0, 0);
            date.Children.Add(tag);
            dayBig = Ui.Display("", 172, Theme.TextBrush, FontWeights.ExtraLight);
            dayBig.TextTrimming = TextTrimming.None;
            dayBig.Margin = new Thickness(-8, -22, 0, -26);
            date.Children.Add(dayBig);
            timeT = Ui.Display("", 26, Theme.TextBrush, FontWeights.Light);
            monthT = Ui.Text("", 15, Theme.SubBrush, FontWeights.Medium);
            var when = Ui.Row(Ui.VCenter(timeT), Ui.VCenter(new Border { Width = 1, Height = 18, Background = Theme.B(0xFFFFFF, 46), Margin = new Thickness(14, 2, 14, 0) }), Ui.VCenter(monthT));
            when.Margin = new Thickness(0, 4, 0, 0);
            date.Children.Add(when);
            mediaT = Ui.Text("", 12.5, Theme.SubBrush, FontWeights.Medium);
            mediaT.MaxWidth = 460;
            mediaRow = Ui.Row(Ui.VCenter(Ui.Glyph("\uE8D6", 12, Theme.AccentLightBrush)), Ui.M(Ui.VCenter(mediaT), 8, 0, 0, 0));
            mediaRow.Margin = new Thickness(1, 12, 0, 0);
            date.Children.Add(mediaRow);
            mid.Children.Add(date);
            Grid.SetColumn(stats, 1);
            mid.Children.Add(stats);
            lay.Children.Add(mid);

            // base: caixa de pergunta + barra de atalhos
            var bottom = new Grid();
            Grid.SetRow(bottom, 2);
            bottom.ColumnDefinitions.Add(new ColumnDefinition());
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var input = new Grid { Height = 58, Margin = new Thickness(0, 0, 18, 0) };
            input.Children.Add(new Border { CornerRadius = new CornerRadius(29), Background = Theme.B(0xFFFFFF, 14) });
            input.Children.Add(Glass.Liquid(29, false));
            var row = new Grid { Margin = new Thickness(24, 0, 9, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            box.Style = (Style)Application.Current.Resources["Bare"];
            box.FontFamily = Theme.Font; box.FontSize = 17; box.Foreground = Theme.TextBrush;
            box.VerticalAlignment = VerticalAlignment.Center;
            hint = Ui.Text("Pergunte, abra um app ou digite > comando", 17, Theme.WeakBrush, FontWeights.Normal);
            hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.Margin = new Thickness(2, 0, 0, 0);
            row.Children.Add(hint);
            row.Children.Add(box);
            action = Ui.Text("", 12, Theme.SubBrush, FontWeights.SemiBold);
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(12, 0, 12, 0);
            Grid.SetColumn(action, 1);
            row.Children.Add(action);
            var send = Ui.Button(Ui.Glyph("\uE72A", 15, Theme.TextBrush), 20, Theme.AccentBrush, Theme.AccentLightBrush, delegate { Run(Keyboard.Modifiers); });
            send.Width = send.Height = 40;
            send.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(send, 2);
            row.Children.Add(send);
            input.Children.Add(row);
            bottom.Children.Add(input);

            var barHost = new Grid();
            Grid.SetColumn(barHost, 1);
            var pill = new Border { CornerRadius = new CornerRadius(29), Height = 58, Background = Theme.B(0xFFFFFF, 14), Child = bar };
            barHost.Children.Add(pill);
            var drop = Glass.Liquid(29, false);
            drop.Height = 58;
            barHost.Children.Add(drop);
            barLabel = Ui.Text("", 11.5, Theme.SubBrush, FontWeights.SemiBold);
            barLabel.HorizontalAlignment = HorizontalAlignment.Center;
            barLabel.VerticalAlignment = VerticalAlignment.Top;
            barLabel.Margin = new Thickness(0, -26, 0, 0);
            barHost.Children.Add(barLabel);
            bottom.Children.Add(barHost);
            lay.Children.Add(bottom);
            panel.Children.Add(lay);

            var shadowHost = new Grid();
            shadowHost.Children.Add(new Border { Margin = new Thickness(M + 8, M + 14, M + 8, M - 6), CornerRadius = new CornerRadius(R), Background = Theme.B(0x000000, 210), Effect = Ui.Shadow(44, 16, 0.6) });
            shadowHost.Children.Add(panel);
            shadowHost.RenderTransform = zoom;
            Content = shadowHost;
            stagger.AddRange(new FrameworkElement[] { head, date, stats, input, barHost });

            clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            clock.Tick += delegate { FillDate(); };
            box.TextChanged += delegate { OnText(); };
            PreviewKeyDown += OnKey;
            Deactivated += delegate { if (IsVisible && box.Text.Length == 0) Dismiss(); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
            };
        }

        static string GreetName()
        {
            string n = Config.S.DisplayName;
            if (string.IsNullOrWhiteSpace(n)) n = Native.FullUserName();
            if (string.IsNullOrWhiteSpace(n)) n = Environment.UserName;
            n = n.Trim().Split(' ')[0];
            return n.Length > 0 ? char.ToUpper(n[0]) + n.Substring(1) : n;
        }

        void Fill()
        {
            var now = DateTime.Now;
            string g = now.Hour >= 5 && now.Hour < 12 ? "Bom dia" : now.Hour >= 12 && now.Hour < 18 ? "Boa tarde" : "Boa noite";
            hello.Text = g + ", " + GreetName();
            var lines = now.Hour >= 23 || now.Hour < 5
                ? new[] { "Ainda por aqui? O que falta terminar?", "No que vamos mexer agora?" }
                : new[] { "O que temos para hoje?", "No que vamos trabalhar hoje?", "Bora codar ou jogar?", "Qual é o plano de hoje?" };
            ask.Text = lines[new Random().Next(lines.Length)];
            watermark.Text = now.ToString("dddd", Br).Split('-')[0];
            box.Text = "";
            OnText();
            FillDate();
            FillStats();
            FillBar();
        }

        void FillDate()
        {
            var now = DateTime.Now;
            string wd = now.ToString("ddd", Br).TrimEnd('.').ToUpper(Br);
            dayBig.Text = now.Day + " " + wd + ".";
            timeT.Text = now.ToString("HH:mm", Br);
            monthT.Text = now.ToString("MMMM 'de' yyyy", Br);
            var m = Media.Current;
            if (m != null && m.Playing && !string.IsNullOrEmpty(m.Title))
            {
                mediaT.Text = m.Title + (string.IsNullOrEmpty(m.Artist) ? "" : "  ·  " + m.Artist);
                mediaRow.Visibility = Visibility.Visible;
            }
            else mediaRow.Visibility = Visibility.Collapsed;
        }

        // ------------------------------------------------------------ numeros do dia
        void FillStats()
        {
            stats.Children.Clear();
            var now = DateTime.Now;
            bool ai = Usage.HasClaude || Usage.HasCodex;
            if (ai)
            {
                string tk = Usage.Tokens(Usage.ClaudeToday + Usage.CodexToday);
                int sp = tk.LastIndexOf(' ');
                Stat(sp > 0 ? tk.Substring(0, sp) : tk, sp > 0 ? tk.Substring(sp + 1) : "", "tokens de IA hoje", delegate { if (Island.Instance != null) Island.Instance.OpenTab(1); });
            }
            if (Agents.Pending.Count > 0) Stat(Agents.Pending.Count.ToString(), "", Agents.Pending.Count == 1 ? "pedido esperando você" : "pedidos esperando você", delegate { if (Island.Instance != null) Island.Instance.OpenTab(1); });
            else Stat(Agents.Running.ToString(), "", Agents.Running == 1 ? "agente ativo" : "agentes ativos", delegate { if (Island.Instance != null) Island.Instance.OpenTab(1); });

            var r = ReminderWidget.Active;
            if (r != null)
            {
                int min = (int)Math.Max(0, Math.Ceiling((ReminderWidget.NextDue - now).TotalMinutes));
                Stat(min.ToString(), "min", "até " + r.Label.ToLower(Br), null);
            }
            else if (!string.IsNullOrWhiteSpace(Config.S.GitHubUser) && GitHub.Levels.Count > 0)
            {
                int st = GitHub.Streak();
                Stat(st.ToString(), "d", "sequência no GitHub", delegate { AppIndex.Open("https://github.com/" + GitHub.User, null); });
            }
            else
            {
                int n = AppIndex.Projects.Count;
                Stat(n.ToString(), "", n == 1 ? "projeto" : "projetos", delegate { SearchWindow.Open(""); });
            }
            if (!ai && stats.Children.Count < 5 && Games.List.Count > 0)
                Stat(Games.List.Count.ToString(), "", Games.List.Count == 1 ? "jogo instalado" : "jogos instalados", delegate { GamesWindow.Open(); });
        }

        void Stat(string num, string unit, string label, Action click)
        {
            if (stats.Children.Count > 0) stats.Children.Add(new Border { Height = 1, Background = Theme.B(0xFFFFFF, 20), Margin = new Thickness(0, 12, 0, 12) });
            var n = Ui.Display(num, 58, Theme.TextBrush, FontWeights.ExtraLight);
            n.TextTrimming = TextTrimming.None;
            var u = Ui.Display(unit, 22, Theme.SubBrush, FontWeights.Light);
            u.VerticalAlignment = VerticalAlignment.Bottom;
            u.Margin = new Thickness(4, 0, 0, 10);
            var top = Ui.Row(n, u);
            top.Margin = new Thickness(-3, -10, 0, -8);
            var col = Ui.Col(top, Ui.M(Label(label, Theme.WeakBrush), 0, 0, 0, 0));
            var b = new Border { Child = col, Background = Brushes.Transparent, Cursor = click != null ? Cursors.Hand : Cursors.Arrow };
            if (click != null)
            {
                b.MouseEnter += delegate { n.Foreground = Theme.AccentLightBrush; };
                b.MouseLeave += delegate { n.Foreground = Theme.TextBrush; };
                b.MouseLeftButtonUp += delegate { Dismiss(); click(); };
            }
            stats.Children.Add(b);
        }

        // ------------------------------------------------------------ barra de atalhos
        void FillBar()
        {
            bar.Children.Clear();
            var proj = AppIndex.Projects.OrderByDescending(p => Config.Launches(p.Path) * 1000 + p.Modified.Ticks / TimeSpan.TicksPerDay).FirstOrDefault();
            if (proj != null)
            {
                var p = proj;
                BarItem("\uE8B7", "Continuar " + p.Name, delegate { AppIndex.OpenProject(p); });
                BarItem("\uE943", "Claude Code em " + p.Name, delegate { AppIndex.Terminal(p.Path, "claude"); });
            }
            BarItem("\uE7F4", "Modo Dev", delegate { Modes.Dev(); });
            BarItem("\uE7FC", "Jogar", delegate { if (Games.List.Count > 0) GamesWindow.Open(); else Modes.Game(); });
            BarItem("\uE756", "Terminal", delegate { AppIndex.Terminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null); });
            BarItem("\uE787", "Planejar o dia", null);
        }

        void BarItem(string glyph, string label, Action a)
        {
            if (bar.Children.Count > 0) bar.Children.Add(new Border { Width = 1, Height = 22, Background = Theme.B(0xFFFFFF, 34), Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            var g = Ui.Glyph(glyph, 17, Theme.TextBrush);
            var b = Ui.Button(g, 21, Brushes.Transparent, Theme.B(0xFFFFFF, 26), delegate
            {
                if (a == null) { box.Text = "Me ajude a planejar meu dia. Hoje eu preciso: "; box.CaretIndex = box.Text.Length; box.Focus(); return; }
                Dismiss();
                a();
            });
            b.Width = b.Height = 42;
            b.MouseEnter += delegate { barLabel.Text = label; g.Foreground = Theme.AccentLightBrush; };
            b.MouseLeave += delegate { barLabel.Text = ""; g.Foreground = Theme.TextBrush; };
            bar.Children.Add(b);
        }

        // ------------------------------------------------------------ entrada
        static bool InlineAsk { get { return Config.S.Assistant != "chatgpt" && AskSession.Available; } }

        void OnText()
        {
            string t = box.Text.Trim();
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            string ai = Config.S.Assistant == "chatgpt" ? "ChatGPT" : "Claude";
            primary = null;
            if (t.Length == 0) { action.Text = ""; return; }
            if (t.StartsWith(">")) { string cmd = t.Substring(1).Trim(); action.Text = "rodar no terminal"; primary = delegate { AppIndex.Terminal(Agents.LastProjectPath(), cmd); }; return; }
            double v;
            if (Calc.TryEval(t, out v)) { string shown = v.ToString("#,0.##########", Br); action.Text = "= " + shown; primary = delegate { Clipboard.SetText(shown); }; return; }
            if (t.Split(' ').Length <= 3)
            {
                var top = Providers.Run(t).FirstOrDefault(r => r.Badge == "Aplicativo" || r.Badge == "Jogo" || (r.Badge ?? "").StartsWith("Projeto"));
                if (top != null && Providers.Norm(top.Title).StartsWith(Providers.Norm(t)) && t.Length >= 2)
                {
                    action.Text = "abrir " + (top.Title.Length > 22 ? top.Title.Substring(0, 21) + "…" : top.Title);
                    primary = top.Run;
                    return;
                }
            }
            action.Text = "perguntar ao " + ai;
        }

        void Run(ModifierKeys mods)
        {
            string t = box.Text.Trim();
            if ((mods & ModifierKeys.Control) != 0) { Dismiss(); SearchWindow.Open(t); return; }
            if ((mods & ModifierKeys.Alt) != 0) { Dismiss(); Agents.NewSession("claude", t); return; }
            if (t.Length == 0) { box.Focus(); return; }
            Dismiss();
            if (primary != null) { primary(); return; }
            if (InlineAsk) { SearchWindow.AskInline(t); return; }
            string url = Config.S.Assistant == "chatgpt" ? "https://chatgpt.com/?q=" : "https://claude.ai/new?q=";
            AppIndex.Open(url + Uri.EscapeDataString(t), null);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; suppressed = true; Dismiss(); return; }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Enter) { e.Handled = true; Run(Keyboard.Modifiers); }
        }

        // ------------------------------------------------------------ mostrar / esconder
        void Present()
        {
            Fill();
            double left, top;
            Spot(out left, out top);
            Left = left; Top = top;
            double s = App.Scale;
            backdrop.Source = Glass.Snapshot((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
            Opacity = 0;
            foreach (var e in stagger) { e.Opacity = 0; e.RenderTransform = new TranslateTransform(0, 12); }
            zoom.CenterX = Width / 2; zoom.CenterY = Height / 2;
            zoom.ScaleX = zoom.ScaleY = 0.975;
            Show();
            Activate();
            box.Focus();
            BeginAnimation(OpacityProperty, Ui.Anim(1, 220, Ui.EaseOut));
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 420, Ui.EaseOut));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 420, Ui.EaseOut));
            int i = 0;
            foreach (var e in stagger)
            {
                var a = Ui.Anim(1, 460, Ui.EaseOut);
                a.BeginTime = TimeSpan.FromMilliseconds(80 + i * 70);
                e.BeginAnimation(OpacityProperty, a);
                var m = Ui.Anim(0, 560, Ui.EaseOut);
                m.BeginTime = a.BeginTime;
                ((TranslateTransform)e.RenderTransform).BeginAnimation(TranslateTransform.YProperty, m);
                i++;
            }
            clock.Start();
        }

        void Dismiss()
        {
            if (!IsVisible) return;
            clock.Stop();
            var a = Ui.Anim(0, 160, Ui.EaseOut);
            a.Completed += delegate { Hide(); BeginAnimation(OpacityProperty, null); Opacity = 1; backdrop.Source = null; };
            BeginAnimation(OpacityProperty, a);
        }
    }
}
