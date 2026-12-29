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
                    Theme.AccentRgb != Theme.DefaultAccent ? AccentDir : Path.Combine(Brand.Root, "Wallpapers"),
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
            // cada imagem tem a sua versao animada (o efeito sai do nome do arquivo, em WallpaperHost)
            var live = new[] { "Horizonte vivo", "Luzes", "Vaga-lumes", "Aurora viva" };
            for (int i = 0; i < Names.Length; i++)
            {
                var img = list.FirstOrDefault(x => Path.GetFileNameWithoutExtension(x.File) == Names[i][0]);
                if (img != null) list.Add(new WallpaperItem { Name = live[i], Kind = "live", File = img.File });
            }
            return list.OrderBy(x => x.Kind == "live" ? 0 : 1).ToList();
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

        static string AccentDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Data, "Wallpapers", Theme.AccentRgb.ToString("X6")); }
        }

        // Papéis embutidos na cor de destaque atual: gerados uma vez em segundo plano, sem misturar paletas.
        public static void EnsureAccent()
        {
            if (Theme.AccentRgb == Theme.DefaultAccent) { Retarget(); return; }
            string dir = AccentDir;
            if (Directory.Exists(dir) && Directory.GetFiles(dir, "prisma-*.jpg").Length >= Names.Length) { Retarget(); return; }
            var t = new System.Threading.Thread(delegate()
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    Assets.WriteWallpaper(Path.Combine(dir, "prisma-dark.jpg"), 3840, 2160, false);
                    Assets.WriteVariant(Path.Combine(dir, "prisma-prism.jpg"), 3840, 2160, "prism");
                    Assets.WriteVariant(Path.Combine(dir, "prisma-graphite.jpg"), 3840, 2160, "graphite");
                    Assets.WriteVariant(Path.Combine(dir, "prisma-aurora.jpg"), 3840, 2160, "aurora");
                }
                catch (Exception ex) { Log.Write("papel na cor: " + ex.Message); }
                App.UI(Retarget);
            });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.IsBackground = true;
            t.Priority = System.Threading.ThreadPriority.BelowNormal;
            t.Start();
        }

        // Se o papel atual é um dos embutidos, troca pela versão na cor atual.
        static void Retarget()
        {
            string cur = Config.S.Wallpaper;
            string k = Config.S.WallpaperKind ?? "";
            if (string.IsNullOrEmpty(cur) || (k != "image" && k != "live")) return;
            string name = Path.GetFileName(cur);
            if (!Names.Any(n => name.StartsWith(n[0] + ".", StringComparison.OrdinalIgnoreCase))) return;
            string f = Path.Combine(Dir, name);
            if (!File.Exists(f) || string.Equals(f, cur, StringComparison.OrdinalIgnoreCase)) return;
            Apply(k, f);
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
            if (f == null) { var b = BuiltIn().FirstOrDefault(x => x.Kind == "image"); if (b != null) f = b.File; }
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
            Animate(c, Path.GetFileNameWithoutExtension(file), mon.Width / App.Scale, mon.Height / App.Scale, rnd, boards);
        }

        // para conferir o efeito sem pendurar a janela na area de trabalho
        internal static FrameworkElement Preview(string file, double w, double h, List<Storyboard> boards)
        {
            var g = new Grid { Width = w, Height = h, ClipToBounds = true };
            g.Children.Add(new Image { Source = Wallpapers.Thumb(file, 1600), Stretch = Stretch.UniformToFill });
            var c = new Canvas();
            g.Children.Add(c);
            Animate(c, Path.GetFileNameWithoutExtension(file), w, h, new Random(7), boards);
            return g;
        }

        static void Loop(List<Storyboard> boards, UIElement el, string path, double from, double to, double seconds, double begin, int fps)
        {
            var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
            Storyboard.SetTarget(a, el); Storyboard.SetTargetProperty(a, new PropertyPath(path));
            sb.Children.Add(a);
            Timeline.SetDesiredFrameRate(sb, fps);
            sb.BeginTime = TimeSpan.FromSeconds(-begin);   // cada um comeca num ponto diferente do ciclo
            boards.Add(sb);
        }

        static Brush Glow(uint rgb, byte core, double mid)
        {
            var g = new RadialGradientBrush();
            g.GradientStops.Add(new GradientStop(Theme.C(rgb, core), 0));
            g.GradientStops.Add(new GradientStop(Theme.C(rgb, (byte)(core * 0.35)), mid));
            g.GradientStops.Add(new GradientStop(Theme.C(rgb, 0), 1));
            g.Freeze();
            return g;
        }

        static void Animate(Canvas c, string name, double W, double H, Random rnd, List<Storyboard> boards)
        {
            if (name == "prisma-aurora") { Aurora(c, W, H, rnd, boards); Stars(c, W, H, rnd, boards, 60); }
            else if (name == "prisma-prism") Lights(c, W, H, rnd, boards);
            else if (name == "prisma-graphite") Fireflies(c, W, H, rnd, boards);
            else Horizon(c, W, H, rnd, boards);
        }

        // cortinas de luz balancando no ceu
        static void Aurora(Canvas c, double W, double H, Random rnd, List<Storyboard> boards)
        {
            var tones = new[] { Theme.AccentRgb, Theme.AccentLightRgb, Theme.Mix(Theme.AccentRgb, 0x38E8C6, 0.6), Theme.AccentSoftRgb, Theme.Mix(Theme.AccentLightRgb, 0x4FA8FF, 0.5) };
            for (int i = 0; i < 9; i++)
            {
                double w = W * (0.14 + rnd.NextDouble() * 0.14), h = H * (0.42 + rnd.NextDouble() * 0.3), x = W * (i / 8.0) - w / 2;
                uint tone = tones[i % tones.Length];
                var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                fill.GradientStops.Add(new GradientStop(Theme.C(tone, 0), 0));
                fill.GradientStops.Add(new GradientStop(Theme.C(tone, 60), 0.5));
                fill.GradientStops.Add(new GradientStop(Theme.C(tone, 120), 0.82));
                fill.GradientStops.Add(new GradientStop(Theme.C(tone, 0), 1));
                fill.Freeze();
                var side = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                foreach (var s in new[] { new[] { 0.0, 0 }, new[] { 0.5, 255 }, new[] { 1.0, 0 } }) side.GradientStops.Add(new GradientStop(Color.FromArgb((byte)s[1], 0, 0, 0), s[0]));
                side.Freeze();
                var p = new Rectangle { Width = w, Height = h, Fill = fill, OpacityMask = side, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0) };
                p.RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new SkewTransform(), new TranslateTransform() } };
                Canvas.SetLeft(p, x); Canvas.SetTop(p, -H * 0.04);
                c.Children.Add(p);
                Loop(boards, p, "RenderTransform.Children[2].X", -W * 0.05, W * 0.05, 11 + rnd.NextDouble() * 9, rnd.NextDouble() * 20, 24);
                Loop(boards, p, "RenderTransform.Children[1].AngleX", -9, 9, 8 + rnd.NextDouble() * 7, rnd.NextDouble() * 15, 24);
                Loop(boards, p, "RenderTransform.Children[0].ScaleY", 0.8, 1.2, 7 + rnd.NextDouble() * 6, rnd.NextDouble() * 12, 24);
                Loop(boards, p, "Opacity", 0.25, 1, 5 + rnd.NextDouble() * 5, rnd.NextDouble() * 10, 20);
            }
        }

        // circulos de luz desfocados subindo devagar
        static void Lights(Canvas c, double W, double H, Random rnd, List<Storyboard> boards)
        {
            var tones = new[] { Theme.AccentRgb, Theme.AccentLightRgb, Theme.AccentSoftRgb, Theme.Mix(Theme.AccentRgb, 0xFFFFFF, 0.5) };
            for (int i = 0; i < 26; i++)
            {
                double s = H * (0.03 + Math.Pow(rnd.NextDouble(), 2) * 0.2);
                uint tone = tones[rnd.Next(tones.Length)];
                var e = new Ellipse { Width = s, Height = s, Fill = Glow(tone, (byte)(30 + rnd.Next(60)), 0.82), IsHitTestVisible = false, RenderTransform = new TranslateTransform() };
                Canvas.SetLeft(e, rnd.NextDouble() * W - s / 2); Canvas.SetTop(e, 0);
                c.Children.Add(e);
                double secs = 34 + rnd.NextDouble() * 40;
                var up = new DoubleAnimation(H + s * 0.2, -s * 1.2, TimeSpan.FromSeconds(secs));
                var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(-rnd.NextDouble() * secs) };
                Storyboard.SetTarget(up, e); Storyboard.SetTargetProperty(up, new PropertyPath("RenderTransform.Y"));
                sb.Children.Add(up);
                Timeline.SetDesiredFrameRate(sb, 30);
                boards.Add(sb);
                Loop(boards, e, "RenderTransform.X", -W * 0.02, W * 0.02, 6 + rnd.NextDouble() * 8, rnd.NextDouble() * 12, 30);
                Loop(boards, e, "Opacity", 0.3, 1, 3 + rnd.NextDouble() * 4, rnd.NextDouble() * 6, 20);
            }
        }

        // pontos de luz passeando, e o brilho atras do cubo respirando
        static void Fireflies(Canvas c, double W, double H, Random rnd, List<Storyboard> boards)
        {
            double r = H * 0.42;
            var halo = new Ellipse { Width = r * 2, Height = r * 2, Fill = Glow(Theme.AccentRgb, 70, 0.4), IsHitTestVisible = false };
            Canvas.SetLeft(halo, W / 2 - r); Canvas.SetTop(halo, H * 0.47 - r);
            c.Children.Add(halo);
            Loop(boards, halo, "Opacity", 0.15, 1, 4.5, 0, 20);
            for (int i = 0; i < 46; i++)
            {
                double s = 7 + Math.Pow(rnd.NextDouble(), 2) * 16;
                var e = new Ellipse { Width = s, Height = s, Fill = Glow(i % 3 == 0 ? 0xFFFFFF : Theme.AccentLightRgb, 255, 0.28), IsHitTestVisible = false, RenderTransform = new TranslateTransform() };
                Canvas.SetLeft(e, rnd.NextDouble() * W); Canvas.SetTop(e, rnd.NextDouble() * H);
                c.Children.Add(e);
                Loop(boards, e, "RenderTransform.X", -W * 0.05 * rnd.NextDouble(), W * 0.05 * rnd.NextDouble(), 7 + rnd.NextDouble() * 9, rnd.NextDouble() * 14, 30);
                Loop(boards, e, "RenderTransform.Y", -H * 0.08 * rnd.NextDouble(), H * 0.08 * rnd.NextDouble(), 5 + rnd.NextDouble() * 8, rnd.NextDouble() * 12, 30);
                Loop(boards, e, "Opacity", 0, 0.5 + rnd.NextDouble() * 0.5, 1.4 + rnd.NextDouble() * 3, rnd.NextDouble() * 5, 20);
            }
        }

        static void Horizon(Canvas c, double W, double H, Random rnd, List<Storyboard> boards)
        {
            // brilhos que derivam devagar
            for (int i = 0; i < 3; i++)
            {
                double r = W * (0.18 + rnd.NextDouble() * 0.14);
                var blob = new Ellipse { Width = r * 2, Height = r * 2, IsHitTestVisible = false };
                var g = new RadialGradientBrush();
                g.GradientStops.Add(new GradientStop(Theme.C(i == 1 ? Theme.AccentSoftRgb : Theme.AccentRgb, (byte)(i == 1 ? 26 : 40)), 0));
                g.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentRgb, 0), 1));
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
            Stars(c, W, H, rnd, boards, 70);
            Meteor(c, W, H, boards);
        }

        static void Stars(Canvas c, double W, double H, Random rnd, List<Storyboard> boards, int n)
        {
            for (int i = 0; i < n; i++)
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
        }

        // estrela cadente de vez em quando
        static void Meteor(Canvas c, double W, double H, List<Storyboard> boards)
        {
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
        const double CW = 1080, CH = 600, CM = 40, CR = 30;   // modo cartao
        static readonly CultureInfo Br = new CultureInfo("pt-BR");

        readonly bool full;
        readonly double pw, ph, m, r, k;
        readonly Image backdrop = new Image { Stretch = Stretch.Fill };
        readonly Image sharp = new Image { Stretch = Stretch.Fill };   // tela cheia: captura nitida por baixo do fade
        UIElement fade;                                                  // o que aparece/some (painel em tela cheia, a janela no cartao)
        readonly TextBox box = new TextBox();
        readonly TextBlock hello, ask, hint, action, dayBig, timeT, monthT, mediaT, watermark, barLabel;
        readonly StackPanel stats = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        readonly StackPanel mediaRow;
        readonly WrapPanel widgetRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
        readonly List<DockWidget> live = new List<DockWidget>();
        readonly Grid editLayer = new Grid { Visibility = Visibility.Collapsed };
        readonly StackPanel editBody = new StackPanel();
        readonly List<FrameworkElement> stagger = new List<FrameworkElement>();
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly DispatcherTimer clock, ticker;
        Action primary;

        public static void Watch()
        {
            watcher = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            watcher.Tick += delegate { Check(); };
            watcher.Start();
            // reage na hora em que a ultima janela minimiza/fecha (o timer acima fica so de reserva);
            // espera a animacao de minimizar acabar para a captura do fundo nao pegar a janela sumindo
            var soon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(230) };
            soon.Tick += delegate { soon.Stop(); Check(); };
            WindowTracker.Changed += delegate
            {
                if (Desktop.Empty()) { if (!soon.IsEnabled) soon.Start(); }
                else { soon.Stop(); Check(); }
            };
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
            first.Tick += delegate
            {
                first.Stop();
                // cria a janela antes de precisar: a primeira abertura nao paga o custo de montar tudo
                if (inst == null && !App.RenderOnly)
                {
                    try { inst = new HomeWindow(Config.S.HomeFull, 0, 0); new WindowInteropHelper(inst).EnsureHandle(); }
                    catch (Exception ex) { Log.Write("home pre-criacao: " + ex.Message); inst = null; }
                }
                sawWindows = true; Check();
            };
            first.Start();
        }

        static void Check()
        {
            bool empty = Desktop.Empty();
            bool blocked = !Config.S.Greeting || WindowTracker.FullscreenForeground() || SearchWindow.IsOpen || Modes.Quiet;
            if (!empty) { sawWindows = true; suppressed = false; if (inst != null && inst.IsVisible && !inst.IsActive && !inst.Editing) inst.Dismiss(); return; }
            if (blocked || suppressed || !sawWindows) return;
            sawWindows = false;
            ShowHome(false);
        }

        public static void ShowHome(bool force)
        {
            if (inst != null && !inst.IsVisible && (inst.full != Config.S.HomeFull || inst.Stale())) { var old = inst; inst = null; old.Close(); }
            if (inst == null) inst = new HomeWindow(Config.S.HomeFull, 0, 0);
            if (inst.IsVisible) { inst.Activate(); return; }
            inst.Present();
        }

        // Renderização para as capturas: tela cheia num tamanho fixo, fundo do papel de parede do Prisma.
        public static FrameworkElement SnapContent(bool full, double w, double h)
        {
            var win = new HomeWindow(full, w, h);
            win.Fill();
            string wall = Path.Combine(Wallpapers.Dir, "prisma-dark.jpg");
            if (!File.Exists(wall)) wall = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "prisma-dark.jpg");
            win.backdrop.Source = Glass.FromFile(wall, (int)win.pw, (int)win.ph);
            foreach (var e in win.stagger) e.Opacity = 1;
            var c = (FrameworkElement)win.Content;
            win.Content = null;
            return c;
        }

        bool Editing { get { return editLayer.Visibility == Visibility.Visible; } }

        static void PrimarySize(out RECT mon, out double s)
        {
            RECT work;
            mon = Native.PrimaryMonitor(out work);
            s = App.Scale;
        }

        bool Stale()
        {
            if (!full) return false;
            RECT mon; double s;
            PrimarySize(out mon, out s);
            return Math.Abs(mon.Width / s - pw) > 1 || Math.Abs(mon.Height / s - ph) > 1;
        }

        void Spot(out double left, out double top)
        {
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            if (full) { left = mon.Left / s; top = mon.Top / s; return; }
            left = (work.Left + work.Width / 2.0) / s - pw / 2 - m;
            top = (work.Top + work.Height / 2.0) / s - ph / 2 - m - 24;
        }

        static string Track(string s) { return string.Join("\u200A", s.ToCharArray().Select(c => c.ToString()).ToArray()); }

        static TextBlock Label(string s, Brush fg)
        {
            return Ui.Text(Track(s.ToUpper(Br)), 10.5, fg, FontWeights.Bold);
        }

        HomeWindow(bool full, double w, double h)
        {
            this.full = full;
            if (full)
            {
                if (w <= 0) { RECT mon; double s; PrimarySize(out mon, out s); w = mon.Width / s; h = mon.Height / s; }
                pw = w; ph = h; m = 0; r = 0;
                k = Math.Max(0.85, Math.Min(1.35, Math.Min(pw / 1600, ph / 900)));
            }
            else { pw = CW; ph = CH; m = CM; r = CR; k = 1; }

            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; Title = "Hoje";
            Width = pw + m * 2; Height = ph + m * 2;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            var panel = new Grid { Width = pw, Height = ph, Margin = new Thickness(m) };
            if (r > 0) panel.Clip = new RectangleGeometry(new Rect(0, 0, pw, ph), r, r);
            RenderOptions.SetBitmapScalingMode(backdrop, BitmapScalingMode.Linear);
            panel.Children.Add(backdrop);
            panel.Children.Add(new Border { Background = Theme.B(0x0B0A10, (byte)(full ? 200 : 192)) });
            panel.Children.Add(new Border { Background = Glass.Sheen() });
            panel.Children.Add(new Border { Background = Glass.NoiseBrush() });

            // dia da semana gigante e apagado, cortado pela borda
            double wmSize = full ? ph * 0.36 : 250;
            watermark = Ui.Display("", wmSize, Theme.B(Theme.AccentRgb, (byte)(full ? 24 : 38)), FontWeights.Bold);
            watermark.TextTrimming = TextTrimming.None;
            watermark.HorizontalAlignment = HorizontalAlignment.Right;
            watermark.VerticalAlignment = VerticalAlignment.Bottom;
            watermark.Margin = full ? new Thickness(0, 0, -wmSize * 0.12, -wmSize * 0.24) : new Thickness(0, 0, -30, -58);
            watermark.IsHitTestVisible = false;
            panel.Children.Add(watermark);
            if (!full) panel.Children.Add(Glass.Liquid(r));

            // margens: em tela cheia, espaco para a Ilha em cima e para o Dock embaixo
            double side = full ? Math.Max(56, pw * 0.065) : 0;
            var lay = full
                ? new Grid { Margin = new Thickness(side, Math.Max(70, ph * 0.09), side, Config.S.IconSize + 74), MaxWidth = 1760 }
                : new Grid { Margin = new Thickness(58, 48, 52, 40) };
            lay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            lay.RowDefinitions.Add(new RowDefinition());
            lay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            lay.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // cabecalho: saudacao + pergunta no acento; a direita, editar e esc
            double headSize = full ? 40 * k : 34;
            var head = new StackPanel();
            hello = Ui.Display("", headSize, Theme.TextBrush, FontWeights.SemiBold);
            ask = Ui.Display("", headSize, Theme.AccentLightBrush, FontWeights.SemiBold);
            ask.Margin = new Thickness(0, -2, 0, 0);
            head.Children.Add(hello);
            head.Children.Add(ask);
            lay.Children.Add(head);
            var tools = Ui.Row(Chip("\uE70F", "Personalizar", delegate { ToggleEdit(); }), Ui.M(Chip(null, "esc", delegate { suppressed = true; Dismiss(); }), 6, 0, 0, 0));
            tools.HorizontalAlignment = HorizontalAlignment.Right;
            tools.VerticalAlignment = VerticalAlignment.Top;
            tools.Margin = new Thickness(0, 4, 0, 0);
            lay.Children.Add(tools);

            // meio: data gigante (esquerda) + numeros do dia (direita)
            var mid = new Grid();
            Grid.SetRow(mid, 1);
            mid.ColumnDefinitions.Add(new ColumnDefinition());
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(full ? 340 * k : 320) });
            var date = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            var tag = Label("Hoje", Theme.SubBrush);
            tag.Margin = new Thickness(2, 0, 0, 0);
            date.Children.Add(tag);
            double daySize = full ? Math.Min(ph * 0.25, 260) : 172;
            dayBig = Ui.Display("", daySize, Theme.TextBrush, FontWeights.ExtraLight);
            dayBig.TextTrimming = TextTrimming.None;
            dayBig.Margin = new Thickness(-daySize * 0.047, -daySize * 0.128, 0, -daySize * 0.15);
            date.Children.Add(dayBig);
            timeT = Ui.Display("", full ? 30 * k : 26, Theme.TextBrush, FontWeights.Light);
            monthT = Ui.Text("", full ? 17 * k : 15, Theme.SubBrush, FontWeights.Medium);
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

            // widgets escolhidos para a Home (so em tela cheia)
            Grid.SetRow(widgetRow, 2);
            widgetRow.Margin = new Thickness(0, 0, 0, full ? 26 * k : 0);
            widgetRow.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
            lay.Children.Add(widgetRow);

            // base: caixa de pergunta + barra de atalhos
            var bottom = new Grid();
            Grid.SetRow(bottom, 3);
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

            // painel de edicao: widgets da Home e opcoes de layout
            BuildEditor(side);
            panel.Children.Add(editLayer);

            if (full)
            {
                // tela cheia cobre tudo: janela opaca (a GPU desenha direto) em vez de transparente,
                // que o WPF redesenharia inteira, 1920x1080, a cada quadro da animacao
                AllowsTransparency = false;
                Background = Brushes.Black;
                panel.RenderTransform = zoom;
                var stack = new Grid();
                RenderOptions.SetBitmapScalingMode(sharp, BitmapScalingMode.Linear);
                stack.Children.Add(sharp);
                stack.Children.Add(panel);
                Content = stack;
                fade = panel;
            }
            else
            {
                var shadowHost = new Grid();
                shadowHost.Children.Add(new Border { Margin = new Thickness(m + 8, m + 14, m + 8, m - 6), CornerRadius = new CornerRadius(r), Background = Theme.B(0x000000, 210), Effect = Ui.Shadow(44, 16, 0.6) });
                shadowHost.Children.Add(panel);
                shadowHost.RenderTransform = zoom;
                Content = shadowHost;
                fade = this;
            }
            stagger.AddRange(new FrameworkElement[] { head, date, stats, widgetRow, input, barHost });

            clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            clock.Tick += delegate { FillDate(); };
            ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            ticker.Tick += delegate { TickWidgets(); };
            box.TextChanged += delegate { OnText(); };
            PreviewKeyDown += OnKey;
            Deactivated += delegate { if (IsVisible && box.Text.Length == 0 && !Editing && !GlassPopup.IsOpen) Dismiss(); };
            SourceInitialized += delegate
            {
                var hw = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(hw, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(hw);
            };
        }

        static Border Chip(string glyph, string text, Action click)
        {
            var t = Ui.Text(text, 11.5, Theme.SubBrush, FontWeights.SemiBold);
            UIElement content = glyph == null ? (UIElement)t : Ui.Row(Ui.VCenter(Ui.Glyph(glyph, 11, Theme.SubBrush)), Ui.M(Ui.VCenter(t), 6, 0, 0, 0));
            var b = Ui.Button(Ui.M((FrameworkElement)content, 10, 4, 10, 5), 8, Theme.B(0xFFFFFF, 16), Theme.B(0xFFFFFF, 34), click);
            return b;
        }

        // ------------------------------------------------------------ editar a Home
        void BuildEditor(double side)
        {
            editLayer.Children.Add(new Border { Background = Theme.B(0x000000, 90) });
            editLayer.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { if (e.OriginalSource == editLayer.Children[0]) ToggleEdit(); };
            var card = new Border
            {
                Width = 560, CornerRadius = new CornerRadius(20), Background = Theme.B(0x16141E, 246), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, full ? Math.Max(70, ph * 0.09) + 40 : 84, full ? side : 52, 0),
                Padding = new Thickness(22, 20, 22, 18), Effect = Ui.Shadow(40, 14, 0.55), Child = editBody
            };
            editLayer.Children.Add(card);
        }

        void ToggleEdit()
        {
            bool open = !Editing;
            editLayer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) RenderEditor(); else box.Focus();
        }

        void RenderEditor()
        {
            editBody.Children.Clear();
            var head = Ui.Display("Personalizar a Home", 20, Theme.TextBrush, FontWeights.SemiBold);
            editBody.Children.Add(head);
            editBody.Children.Add(Ui.M(Ui.Text("Escolha o que aparece aqui. Vale na hora.", 12.5, Theme.SubBrush, FontWeights.Normal), 0, 2, 0, 14));

            editBody.Children.Add(Ui.M(Label("Widgets", Theme.WeakBrush), 0, 0, 0, 8));
            var wrap = new WrapPanel();
            foreach (var id in DockWidget.All)
            {
                string wid = id;
                bool on = Config.S.HomeWidgets.Contains(id);
                var t = Ui.Text(DockWidget.Title(id), 12, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold);
                var chip = Ui.Button(Ui.M(Ui.Row(Ui.VCenter(Ui.Glyph(DockWidget.Glyph(id), 12, on ? Theme.TextBrush : Theme.AccentLightBrush)), Ui.M(Ui.VCenter(t), 7, 0, 0, 0)), 10, 5, 11, 6), 10,
                    on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 14), on ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, 32), delegate
                    {
                        if (!Config.S.HomeWidgets.Remove(wid)) Config.S.HomeWidgets.Add(wid);
                        Config.Save();
                        BuildWidgets();
                        RenderEditor();
                    });
                chip.Margin = new Thickness(0, 0, 6, 6);
                wrap.Children.Add(chip);
            }
            editBody.Children.Add(wrap);
            if (!full) editBody.Children.Add(Ui.M(Ui.Text("Os widgets aparecem com a Home em tela cheia.", 11.5, Theme.WeakBrush, FontWeights.Medium), 0, 2, 0, 0));

            editBody.Children.Add(Ui.M(Label("Layout", Theme.WeakBrush), 0, 16, 0, 4));
            editBody.Children.Add(EditRow("Tela inteira", "Ocupa o monitor todo, com widgets", Ui.Toggle(Config.S.HomeFull, v =>
            {
                Config.S.HomeFull = v; Config.Save();
                var me = this;
                inst = null;
                me.Hide(); me.Close();
                ShowHome(true);
                if (inst != null) inst.ToggleEdit();
            })));
            editBody.Children.Add(EditRow("Números do dia", "Tokens de IA, agentes e sequência", Ui.Toggle(Config.S.HomeStats, v => { Config.S.HomeStats = v; Config.Save(); FillStats(); })));
            editBody.Children.Add(EditRow("Abrir sozinha", "Quando a área de trabalho fica vazia", Ui.Toggle(Config.S.Greeting, v => { Config.S.Greeting = v; Config.Save(); })));

            var done = Ui.Button(Ui.M(Ui.Text("Pronto", 12.5, Theme.TextBrush, FontWeights.SemiBold), 16, 6, 16, 7), 12, Theme.AccentBrush, Theme.AccentLightBrush, delegate { ToggleEdit(); });
            var more = Ui.Button(Ui.M(Ui.Text("Mais ajustes", 12.5, Theme.TextBrush, FontWeights.Medium), 14, 6, 14, 7), 12, Theme.B(0xFFFFFF, 20), Theme.B(0xFFFFFF, 40), delegate { Dismiss(); CustomizeWindow.Open("Ajustes"); });
            var btns = Ui.Row(done, Ui.M(more, 8, 0, 0, 0));
            btns.Margin = new Thickness(0, 16, 0, 0);
            editBody.Children.Add(btns);
        }

        static FrameworkElement EditRow(string title, string sub, FrameworkElement ctl)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(Ui.Col(Ui.Text(title, 13.5, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text(sub, 11.5, Theme.SubBrush, FontWeights.Normal), 0, 1, 0, 0)));
            ctl.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(ctl, 1);
            g.Children.Add(ctl);
            return g;
        }

        // ------------------------------------------------------------ widgets
        void BuildWidgets()
        {
            widgetRow.Children.Clear();
            live.Clear();
            if (!full) return;
            double h = Math.Round(86 * k);
            foreach (var id in Config.S.HomeWidgets.Where(i => DockWidget.All.Contains(i)))
            {
                DockWidget w;
                try { w = DockWidget.Create(id, h); } catch (Exception ex) { Log.Write("widget home " + id + ": " + ex.Message); continue; }
                if (w == null) continue;
                w.Margin = new Thickness(0, 0, 12, 12);
                w.Visibility = w.Wanted ? Visibility.Visible : Visibility.Collapsed;
                live.Add(w);
                widgetRow.Children.Add(w);
            }
            if (live.Count == 0)
            {
                var add = Chip("\uE710", "Adicionar widgets", delegate { if (!Editing) ToggleEdit(); });
                add.Margin = new Thickness(0, 0, 0, 12);
                widgetRow.Children.Add(add);
            }
        }

        void TickWidgets()
        {
            foreach (var w in live)
            {
                try { w.Tick(); } catch { }
                var v = w.Wanted ? Visibility.Visible : Visibility.Collapsed;
                if (w.Visibility != v) w.Visibility = v;
            }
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
            editLayer.Visibility = Visibility.Collapsed;
            OnText();
            FillDate();
            FillStats();
            FillBar();
            BuildWidgets();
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
            stats.Visibility = Config.S.HomeStats ? Visibility.Visible : Visibility.Collapsed;
            if (!Config.S.HomeStats) return;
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
            var n = Ui.Display(num, full ? 58 * k : 58, Theme.TextBrush, FontWeights.ExtraLight);
            n.TextTrimming = TextTrimming.None;
            var u = Ui.Display(unit, full ? 22 * k : 22, Theme.SubBrush, FontWeights.Light);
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
                var tool = AiTools.Get(Assistants.SessionTool);
                BarItem("\uE8B7", "Continuar " + p.Name, delegate { AppIndex.OpenProject(p); });
                BarItem("\uE943", tool.Name + " em " + p.Name, delegate { AppIndex.Terminal(p.Path, tool.Cmd); });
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
        static bool InlineAsk { get { return AskSession.Available; } }

        void OnText()
        {
            string t = box.Text.Trim();
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            string ai = Assistants.Current.Name;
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
            if ((mods & ModifierKeys.Alt) != 0) { Dismiss(); Agents.NewSession(Assistants.SessionTool, t); return; }
            if (t.Length == 0) { box.Focus(); return; }
            Dismiss();
            if (primary != null) { primary(); return; }
            if (InlineAsk) { SearchWindow.AskInline(t); return; }
            AppIndex.Open(Assistants.WebUrl(t), null);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (Editing) { ToggleEdit(); return; }
                suppressed = true; Dismiss(); return;
            }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Enter && !Editing) { e.Handled = true; Run(Keyboard.Modifiers); }
        }

        // ------------------------------------------------------------ mostrar / esconder
        void Present()
        {
            Fill();
            double left, top;
            Spot(out left, out top);
            Left = left; Top = top;
            double s = App.Scale;
            BitmapSource raw;
            backdrop.Source = Glass.Snapshot((int)((left + m) * s), (int)((top + m) * s), (int)(pw * s), (int)(ph * s), out raw);
            if (full) sharp.Source = raw;
            fade.Opacity = 0;
            foreach (var e in stagger) { e.Opacity = 0; e.RenderTransform = new TranslateTransform(0, 12); }
            zoom.CenterX = Width / 2; zoom.CenterY = Height / 2;
            zoom.ScaleX = zoom.ScaleY = full ? 1.012 : 0.975;
            // janela opaca: fica invisivel (cloak do DWM) ate o primeiro quadro pronto, para nao piscar preto/conteudo antigo
            IntPtr hw = new WindowInteropHelper(this).EnsureHandle();
            if (full) Cloak(hw, true);
            Show();
            Activate();
            box.Focus();
            if (full)
            {
                int frames = 0;
                EventHandler once = null;
                once = delegate { if (++frames < 2) return; CompositionTarget.Rendering -= once; Cloak(hw, false); };
                CompositionTarget.Rendering += once;
            }
            fade.BeginAnimation(OpacityProperty, Ui.Anim(1, 220, Ui.EaseOut));
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 420, Ui.EaseOut));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 420, Ui.EaseOut));
            int i = 0;
            foreach (var e in stagger)
            {
                var a = Ui.Anim(1, 340, Ui.EaseOut);
                a.BeginTime = TimeSpan.FromMilliseconds(30 + i * 40);
                e.BeginAnimation(OpacityProperty, a);
                var mv = Ui.Anim(0, 420, Ui.EaseOut);
                mv.BeginTime = a.BeginTime;
                ((TranslateTransform)e.RenderTransform).BeginAnimation(TranslateTransform.YProperty, mv);
                i++;
            }
            clock.Start();
            ticker.Start();
        }

        void Dismiss()
        {
            if (!IsVisible) return;
            clock.Stop();
            ticker.Stop();
            GlassPopup.CloseAll();
            var a = Ui.Anim(0, 160, Ui.EaseOut);
            a.Completed += delegate { Hide(); fade.BeginAnimation(OpacityProperty, null); fade.Opacity = 1; backdrop.Source = null; sharp.Source = null; editLayer.Visibility = Visibility.Collapsed; };
            fade.BeginAnimation(OpacityProperty, a);
        }

        static void Cloak(IntPtr h, bool on)
        {
            int v = on ? 1 : 0;
            try { Native.DwmSetWindowAttribute(h, 13, ref v, 4); } catch { }
        }
    }
}
