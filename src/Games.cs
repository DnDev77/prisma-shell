using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Prisma
{
    public class Game
    {
        public string Id, Name, Source, Launch, Dir, Exe, Cover, CoverUrl;
    }

    // Biblioteca de jogos: le o que ja esta instalado na Steam, Epic, Xbox (PC Game Pass) e GOG. Nada de login.
    public static class Games
    {
        public static List<Game> List = new List<Game>();
        public static event Action Ready;
        static DateTime scannedAt = DateTime.MinValue;
        static bool scanning;
        static readonly List<string> roots = new List<string>();

        public static string CoverDir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Data, "covers");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static void Refresh(bool force = false)
        {
            if (scanning || (!force && (DateTime.Now - scannedAt).TotalMinutes < 10)) return;
            scanning = true;
            var t = new Thread(delegate()
            {
                var found = new List<Game>();
                var rs = new List<string>();
                try { Steam(found, rs); } catch (Exception ex) { Log.Write("jogos steam: " + ex.Message); }
                try { Epic(found, rs); } catch (Exception ex) { Log.Write("jogos epic: " + ex.Message); }
                try { Xbox(found, rs); } catch (Exception ex) { Log.Write("jogos xbox: " + ex.Message); }
                try { Gog(found, rs); } catch (Exception ex) { Log.Write("jogos gog: " + ex.Message); }
                var list = found.GroupBy(g => Providers.Norm(g.Name)).Select(g => g.First()).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                App.UI(delegate
                {
                    List = list;
                    lock (roots) { roots.Clear(); roots.AddRange(rs); }
                    scannedAt = DateTime.Now;
                    scanning = false;
                    var h = Ready;
                    if (h != null) h();
                });
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        public static bool IsGamePath(string exe)
        {
            if (exe == null) return false;
            string e = exe.ToLowerInvariant();
            if (e.Contains("\\steamapps\\common\\") || e.Contains("\\xboxgames\\") || e.Contains("\\epic games\\") || e.Contains("\\gog galaxy\\games\\") || e.Contains("\\gog games\\")) return true;
            lock (roots) return roots.Any(r => e.StartsWith(r));
        }

        // ------------------------------------------------------------ Steam
        static void Steam(List<Game> into, List<string> rs)
        {
            string steam = null;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) if (k != null) steam = k.GetValue("SteamPath") as string;
            if (steam == null) using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")) if (k != null) steam = k.GetValue("InstallPath") as string;
            if (steam == null) return;
            steam = steam.Replace('/', '\\');
            var libs = new List<string> { steam };
            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            string cache = Path.Combine(steam, "appcache", "librarycache");
            foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                rs.Add(Path.Combine(apps, "common").ToLowerInvariant() + "\\");
                foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    string t = File.ReadAllText(acf);
                    string id = Val(t, "appid"), name = Val(t, "name"), dir = Val(t, "installdir");
                    if (id == null || name == null) continue;
                    if (id == "228980" || Regex.IsMatch(name, "Redistributable|Steamworks|Proton|Steam Linux Runtime|SteamVR|Dedicated Server|SDK", RegexOptions.IgnoreCase)) continue;
                    var g = new Game { Id = "steam:" + id, Name = name, Source = "Steam", Launch = "steam://rungameid/" + id, Dir = dir != null ? Path.Combine(apps, "common", dir) : null };
                    g.Cover = SteamCover(cache, id);
                    if (g.Cover == null)
                    {
                        string cached = Path.Combine(CoverDir, "steam-" + id + ".jpg");
                        if (File.Exists(cached)) g.Cover = cached;
                        else g.CoverUrl = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/" + id + "/library_600x900.jpg";
                    }
                    into.Add(g);
                }
            }
        }

        static string Val(string vdf, string key)
        {
            var m = Regex.Match(vdf, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        static string SteamCover(string cache, string id)
        {
            if (!Directory.Exists(cache)) return null;
            foreach (var n in new[] { id + "_library_600x900_2x.jpg", id + "_library_600x900.jpg" })
            {
                string p = Path.Combine(cache, n);
                if (File.Exists(p)) return p;
            }
            string d = Path.Combine(cache, id);
            if (!Directory.Exists(d)) return null;
            var hit = Directory.GetFiles(d, "library_600x900*.jpg", SearchOption.AllDirectories).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            return hit;
        }

        // ------------------------------------------------------------ Epic
        static void Epic(List<Game> into, List<string> rs)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(dir)) return;
            var js = new JavaScriptSerializer();
            foreach (var f in Directory.GetFiles(dir, "*.item"))
            {
                var d = js.DeserializeObject(File.ReadAllText(f)) as Dictionary<string, object>;
                if (d == null) continue;
                var cats = d.ContainsKey("AppCategories") ? d["AppCategories"] as object[] : null;
                if (cats != null && !cats.Any(c => string.Equals(c as string, "games", StringComparison.OrdinalIgnoreCase))) continue;
                string name = S(d, "DisplayName"), loc = S(d, "InstallLocation"), exe = S(d, "LaunchExecutable");
                string ns = S(d, "CatalogNamespace"), item = S(d, "CatalogItemId"), app = S(d, "AppName");
                if (name == null || app == null) continue;
                if (loc != null) rs.Add(loc.TrimEnd('\\').ToLowerInvariant() + "\\");
                into.Add(new Game
                {
                    Id = "epic:" + app, Name = name, Source = "Epic", Dir = loc,
                    Exe = loc != null && exe != null ? Path.Combine(loc, exe) : null,
                    Launch = "com.epicgames.launcher://apps/" + Uri.EscapeDataString(ns ?? "") + "%3A" + Uri.EscapeDataString(item ?? "") + "%3A" + Uri.EscapeDataString(app) + "?action=launch&silent=true"
                });
            }
        }

        static string S(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }

        // ------------------------------------------------------------ Xbox / PC Game Pass (pastas XboxGames)
        static void Xbox(List<Game> into, List<string> rs)
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string root = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                if (!Directory.Exists(root)) continue;
                rs.Add(root.ToLowerInvariant() + "\\");
                foreach (var gdir in Directory.GetDirectories(root))
                {
                    string content = Path.Combine(gdir, "Content");
                    string cfg = Path.Combine(content, "MicrosoftGame.config");
                    if (!File.Exists(cfg)) continue;
                    XDocument x;
                    try { x = XDocument.Load(cfg); } catch { continue; }
                    var identity = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity");
                    var visuals = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals");
                    var exeEl = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "Executable");
                    string idName = identity != null ? (string)identity.Attribute("Name") : null;
                    string name = visuals != null ? (string)visuals.Attribute("DefaultDisplayName") : null;
                    if (string.IsNullOrEmpty(name) || name.StartsWith("ms-resource")) name = Path.GetFileName(gdir);
                    string exe = exeEl != null && exeEl.Attribute("Name") != null ? Path.Combine(content, (string)exeEl.Attribute("Name")) : null;
                    string logo = visuals != null ? (string)(visuals.Attribute("Square480x480Logo") ?? visuals.Attribute("Square150x150Logo") ?? visuals.Attribute("StoreLogo")) : null;
                    var g = new Game { Id = "xbox:" + (idName ?? name), Name = name, Source = "Xbox", Dir = content, Exe = exe };
                    var app = idName != null ? AppIndex.Apps.FirstOrDefault(a => a.Aumid != null && a.Aumid.StartsWith(idName + "_", StringComparison.OrdinalIgnoreCase)) : null;
                    g.Launch = app != null ? app.Target : exe;
                    if (logo != null) g.Cover = Variant(Path.Combine(content, logo));
                    if (g.Launch != null) into.Add(g);
                }
            }
        }

        static string Variant(string path)
        {
            if (File.Exists(path)) return path;
            try
            {
                string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
                if (!Directory.Exists(dir)) return null;
                return Directory.GetFiles(dir, stem + ".*" + ext).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ GOG
        static void Gog(List<Game> into, List<string> rs)
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games"))
            {
                if (k == null) return;
                foreach (var sub in k.GetSubKeyNames())
                    using (var g = k.OpenSubKey(sub))
                    {
                        if (g == null) continue;
                        string name = g.GetValue("gameName") as string, exe = g.GetValue("exe") as string, path = g.GetValue("path") as string;
                        if (name == null || exe == null || !File.Exists(exe)) continue;
                        if (path != null) rs.Add(path.TrimEnd('\\').ToLowerInvariant() + "\\");
                        into.Add(new Game { Id = "gog:" + sub, Name = name, Source = "GOG", Launch = exe, Exe = exe, Dir = path });
                    }
            }
        }

        // ------------------------------------------------------------ capas
        static readonly object coverGate = new object();
        static readonly Queue<KeyValuePair<Game, Action<string>>> downloads = new Queue<KeyValuePair<Game, Action<string>>>();
        static Thread downloader;

        public static void FetchCover(Game g, Action<string> done)
        {
            if (g.CoverUrl == null) return;
            lock (coverGate)
            {
                downloads.Enqueue(new KeyValuePair<Game, Action<string>>(g, done));
                if (downloader != null && downloader.IsAlive) return;
                downloader = new Thread(DownloadLoop) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                downloader.Start();
            }
        }

        static void DownloadLoop()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            while (true)
            {
                KeyValuePair<Game, Action<string>> job;
                lock (coverGate) { if (downloads.Count == 0) return; job = downloads.Dequeue(); }
                var g = job.Key;
                if (g.CoverUrl == null) continue;
                string id = g.Id.Substring(g.Id.IndexOf(':') + 1);
                string file = Path.Combine(CoverDir, "steam-" + id + ".jpg");
                foreach (var url in new[] { g.CoverUrl, "https://cdn.cloudflare.steamstatic.com/steam/apps/" + id + "/library_600x900.jpg" })
                {
                    try
                    {
                        using (var wc = new WebClient())
                        {
                            wc.Headers[HttpRequestHeader.UserAgent] = "PrismaShell";
                            var bytes = wc.DownloadData(url);
                            if (bytes.Length < 2000) continue;
                            File.WriteAllBytes(file, bytes);
                        }
                        g.Cover = file; g.CoverUrl = null;
                        var cb = job.Value;
                        App.UI(delegate { cb(file); });
                        break;
                    }
                    catch { }
                }
                g.CoverUrl = null;
            }
        }

        public static void LoadImage(string path, int width, Action<ImageSource> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bi.DecodePixelWidth = width;
                    bi.UriSource = new Uri(path);
                    bi.EndInit();
                    bi.Freeze();
                    App.UI(delegate { done(bi); });
                }
                catch { }
            });
        }

        public static void Play(Game g)
        {
            Config.CountLaunch(g.Id);
            AppIndex.Open(g.Launch, null);
            if (Island.Instance != null) Island.Instance.ShowToast("Abrindo " + g.Name, g.Source, "\uE7FC", false, 4, 420);
        }

        static DrawingImage icon;
        public static ImageSource DockIcon()
        {
            if (icon != null) return icon;
            var dg = new DrawingGroup();
            var rect = new RectangleGeometry(new Rect(0, 0, 100, 100), 23, 23);
            dg.Children.Add(new GeometryDrawing(new LinearGradientBrush(Theme.C(0x2A2440), Theme.C(0x0B0A10), 90), new Pen(Theme.B(0xFFFFFF, 30), 1.2), rect));
            var glow = new RadialGradientBrush(Theme.C(Theme.AccentRgb, 140), Theme.C(Theme.AccentRgb, 0));
            dg.Children.Add(new GeometryDrawing(glow, null, new EllipseGeometry(new Point(50, 56), 42, 36)));
            var ft = new FormattedText("\uE7FC", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 50, Brushes.White, 1.0);
            var geo = ft.BuildGeometry(new Point(0, 0));
            var b = geo.Bounds;
            geo.Transform = new TranslateTransform(50 - b.Left - b.Width / 2, 51 - b.Top - b.Height / 2);
            var fill = new LinearGradientBrush(Theme.C(0xF1EBFF), Theme.C(Theme.AccentSoftRgb), 90);
            dg.Children.Add(new GeometryDrawing(fill, null, geo));
            dg.ClipGeometry = rect;
            dg.Freeze();
            icon = new DrawingImage(dg);
            icon.Freeze();
            return icon;
        }
    }

    // ------------------------------------------------------------------ janela da biblioteca
    public class GamesWindow : Window
    {
        static GamesWindow inst;
        const double PW = 1080, PH = 680, M = 36;
        readonly StackPanel body = new StackPanel();
        readonly TextBox search = new TextBox();
        readonly TextBlock count, searchHint;
        readonly StackPanel filters = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string source = "Todos";

        public static void Open()
        {
            GlassPopup.CloseAll();
            if (inst == null) inst = new GamesWindow();
            Games.Refresh();
            inst.Present();
        }

        GamesWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; Title = "Jogos";
            Width = PW + M * 2; Height = PH + M * 2;
            FontFamily = Theme.Font; UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            var main = new DockPanel { Margin = new Thickness(30, 24, 22, 0) };
            var head = new Grid { Height = 48 };
            var title = Ui.Display("Jogos", 26, Theme.TextBrush, FontWeights.SemiBold);
            count = Ui.Text("", 12, Theme.TextBrush, FontWeights.Bold);
            var chip = new Border { CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 30), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(12, 0, 18, 0), Child = count, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(Ui.Row(Ui.VCenter(title), chip, filters));
            var sb = new Border { CornerRadius = new CornerRadius(11), Background = Theme.B(0xFFFFFF, 18), Width = 240, Height = 36, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var sg = new Grid();
            var mag = Ui.Glyph("\uE721", 13, Theme.SubBrush); mag.HorizontalAlignment = HorizontalAlignment.Left; mag.Margin = new Thickness(12, 0, 0, 0);
            sg.Children.Add(mag);
            searchHint = Ui.Text("Buscar jogo", 13.5, Theme.WeakBrush, FontWeights.Normal);
            searchHint.Margin = new Thickness(34, 0, 0, 0); searchHint.VerticalAlignment = VerticalAlignment.Center; searchHint.IsHitTestVisible = false;
            sg.Children.Add(searchHint);
            search.Style = (Style)Application.Current.Resources["Bare"];
            search.FontFamily = Theme.Font; search.FontSize = 13.5; search.VerticalAlignment = VerticalAlignment.Center; search.Margin = new Thickness(34, 0, 10, 0);
            search.TextChanged += delegate { searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Render(); };
            sg.Children.Add(search);
            sb.Child = sg;
            var close = Ui.Button(Ui.M(Ui.Text("Fechar", 14, Theme.B(0x0B0A10, 255), FontWeights.SemiBold), 20, 8, 20, 9), 18, Theme.B(0xF2F0F7, 255), Theme.B(0xFFFFFF, 255), delegate { Dismiss(); });
            var right = Ui.Row(sb, Ui.VCenter(close));
            right.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(right);
            DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
            main.Children.Add(head);
            main.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(0, 0, 0, 24) });

            var panel = GlassPanel.Build(null, 24, Theme.C(0x0E0D14, 196), main);
            panel.Width = PW; panel.Height = PH;
            Content = new Border { Child = panel, Margin = new Thickness(M), Effect = Ui.Shadow(46, 14, 0.55), CornerRadius = new CornerRadius(24) };

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; if (search.Text.Length > 0) search.Text = ""; else Dismiss(); }
                else if (!search.IsKeyboardFocused && e.Key >= Key.A && e.Key <= Key.Z) search.Focus();
            };
            Deactivated += delegate { if (IsVisible) Dismiss(); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
            };
            Games.Ready += delegate { if (IsVisible) Render(); };
        }

        void Present()
        {
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = (work.Left + work.Width / 2.0) / s - Width / 2;
            Top = (work.Top + work.Height / 2.0) / s - Height / 2;
            var snap = Glass.Snapshot((int)((Left + M) * s), (int)((Top + M) * s), (int)(PW * s), (int)(PH * s));
            var panel = (Grid)((Border)Content).Child;
            ((Border)panel.Children[0]).Background = snap != null ? (Brush)new ImageBrush(snap) { Stretch = Stretch.Fill } : Theme.B(0x16141D, 255);
            search.Text = "";
            Render();
            Opacity = 0;
            Show();
            Activate();
            BeginAnimation(OpacityProperty, Ui.Anim(1, 160, Ui.EaseOut));
            Sounds.Play("open");
        }

        void Dismiss()
        {
            var a = Ui.Anim(0, 110, Ui.EaseOut);
            a.Completed += delegate { Hide(); body.Children.Clear(); };
            BeginAnimation(OpacityProperty, a);
        }

        void Render()
        {
            body.Children.Clear();
            filters.Children.Clear();
            var all = Games.List;
            var sources = new[] { "Todos" }.Concat(all.Select(g => g.Source).Distinct().OrderBy(x => x)).ToList();
            if (!sources.Contains(source)) source = "Todos";
            if (sources.Count > 2)
                foreach (var src in sources)
                {
                    string sv = src;
                    bool on = sv == source;
                    var b = Ui.Button(Ui.M(Ui.Text(sv, 12.5, on ? Theme.B(0x0B0A10, 255) : Theme.TextBrush, FontWeights.SemiBold), 12, 5, 12, 6), 13, on ? Theme.B(0xF2F0F7, 255) : Theme.B(0xFFFFFF, 18), on ? Theme.B(0xF2F0F7, 255) : Theme.B(0xFFFFFF, 36), delegate { source = sv; Render(); });
                    b.Margin = new Thickness(0, 0, 6, 0);
                    filters.Children.Add(b);
                }
            string q = Providers.Norm(search.Text.Trim());
            var list = all.Where(g => (source == "Todos" || g.Source == source) && (q.Length == 0 || Providers.Norm(g.Name).Contains(q))).ToList();
            count.Text = list.Count.ToString();
            if (all.Count == 0)
            {
                var col = Ui.Col(Ui.Display("Nenhum jogo instalado ainda", 20, Theme.TextBrush, FontWeights.SemiBold),
                    Ui.M(Ui.Text("Jogos da Steam, Epic, Xbox (Game Pass) e GOG aparecem aqui sozinhos, com capa.", 13.5, Theme.SubBrush, FontWeights.Normal), 0, 6, 0, 18),
                    Ui.Button(Ui.M(Ui.Text("Instalar launchers pelo Prisma Hub", 13, Theme.TextBrush, FontWeights.SemiBold), 16, 8, 16, 9), 16, Theme.AccentBrush, Theme.AccentLightBrush, delegate { Dismiss(); App.RunHub(); }));
                ((FrameworkElement)col.Children[2]).HorizontalAlignment = HorizontalAlignment.Left;
                col.Margin = new Thickness(4, 60, 0, 0);
                body.Children.Add(col);
                return;
            }
            var recent = q.Length == 0 && source == "Todos" ? all.Where(g => Config.Launches(g.Id) > 0).OrderByDescending(g => Config.Launches(g.Id)).Take(6).ToList() : new List<Game>();
            if (recent.Count > 0) Section("Jogados recentemente", recent);
            Section(recent.Count > 0 ? "Todos" : null, list);
        }

        void Section(string name, List<Game> games)
        {
            if (name != null) body.Children.Add(Ui.M(Ui.Text(name, 14, Theme.SubBrush, FontWeights.SemiBold), 2, 12, 0, 12));
            var wrap = new WrapPanel();
            foreach (var g in games) wrap.Children.Add(Card(g));
            body.Children.Add(wrap);
        }

        FrameworkElement Card(Game g)
        {
            const double CW = 150, CH = 225;
            var cover = new Border { Width = CW, Height = CH, CornerRadius = new CornerRadius(14), ClipToBounds = true };
            Poster(cover, g);
            if (g.Cover != null) Games.LoadImage(g.Cover, 300, delegate(ImageSource src) { cover.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill }; cover.Child = null; });
            else if (g.CoverUrl != null) Games.FetchCover(g, delegate(string file) { Games.LoadImage(file, 300, delegate(ImageSource src) { cover.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill }; cover.Child = null; }); });

            var overlay = new Grid { Width = CW, Height = CH, Opacity = 0 };
            overlay.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = new LinearGradientBrush(Theme.C(0x000000, 0), Theme.C(0x07060B, 220), 90) });
            var play = new Border { CornerRadius = new CornerRadius(15), Background = Theme.AccentBrush, Padding = new Thickness(14, 6, 14, 7), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 14), Child = Ui.Row(Ui.VCenter(Ui.Glyph("\uE768", 11, Theme.TextBrush)), Ui.M(Ui.VCenter(Ui.Text("Jogar", 12.5, Theme.TextBrush, FontWeights.SemiBold)), 6, 0, 0, 0)) };
            overlay.Children.Add(play);
            var badge = new Border { CornerRadius = new CornerRadius(8), Background = Theme.B(0x07060B, 190), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = Ui.Text(g.Source.ToUpperInvariant(), 9.5, Theme.AccentLightBrush, FontWeights.Bold) };
            overlay.Children.Add(badge);
            var frame = new Border { Width = CW, Height = CH, CornerRadius = new CornerRadius(14), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1) };
            var stack = new Grid();
            stack.Children.Add(cover);
            stack.Children.Add(overlay);
            stack.Children.Add(frame);
            var name = Ui.Text(g.Name, 13, Theme.TextBrush, FontWeights.SemiBold);
            name.MaxWidth = CW;
            var col = Ui.Col(stack, Ui.M(name, 2, 9, 0, 0));
            var host = new Border { Child = col, Margin = new Thickness(0, 0, 14, 18), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var st = new ScaleTransform(1, 1, CW / 2, CH / 2);
            stack.RenderTransform = st;
            host.MouseEnter += delegate
            {
                overlay.BeginAnimation(OpacityProperty, Ui.Anim(1, 140, Ui.EaseOut));
                st.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1.035, 180, Ui.EaseOut));
                st.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1.035, 180, Ui.EaseOut));
                frame.BorderBrush = Glass.AccentRim();
            };
            host.MouseLeave += delegate
            {
                overlay.BeginAnimation(OpacityProperty, Ui.Anim(0, 140, Ui.EaseOut));
                st.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 180, Ui.EaseOut));
                st.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 180, Ui.EaseOut));
                frame.BorderBrush = Glass.Rim();
            };
            var game = g;
            host.MouseLeftButtonUp += delegate { Dismiss(); Games.Play(game); };
            return host;
        }

        // capa gerada (Epic/GOG sem arte local): degrade grafite + icone do jogo + nome
        static void Poster(Border cover, Game g)
        {
            var grad = new LinearGradientBrush(Theme.C(Theme.AccentInkRgb), Theme.C(0x0E0D14), 90);
            cover.Background = grad;
            var img = new Image { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
            if (g.Exe != null && File.Exists(g.Exe)) Icons.GetAsync(g.Exe, 128, Icons.ICONONLY, delegate(ImageSource src) { img.Source = src; });
            var name = Ui.Display(g.Name, 15, Theme.TextBrush, FontWeights.SemiBold);
            name.TextWrapping = TextWrapping.Wrap; name.TextAlignment = TextAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxHeight = 60;
            var col = Ui.Col(img, Ui.M(name, 12, 14, 12, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            cover.Child = col;
        }

        public static FrameworkElement SnapContent()
        {
            var w = new GamesWindow();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            double left = (work.Left + work.Width / 2.0) / s - w.Width / 2, top = (work.Top + work.Height / 2.0) / s - w.Height / 2;
            var snap = Glass.Snapshot((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
            var panel = (Grid)((Border)w.Content).Child;
            ((Border)panel.Children[0]).Background = new ImageBrush(snap) { Stretch = Stretch.Fill };
            w.Render();
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            return c;
        }
    }
}
