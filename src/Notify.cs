using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Prisma
{
    public class AppNotice
    {
        public long Id;
        public string App, Aumid, Title, Body;
        public DateTime At = DateTime.Now;
    }

    // Notificacoes no estilo Prisma: le a base de notificacoes do proprio Windows (wpndatabase.db, via winsqlite3.dll
    // que ja vem no sistema), mostra cada aviso num cartao de vidro e desliga o balao padrao de cada app
    // (o aviso continua na Central de Acoes).
    public static class Notify
    {
        static long lastId = -1;
        static DateTime lastStamp;
        static Thread worker;
        static volatile bool enabled;
        public static string DbPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db"); } }
        const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

        public static void Start()
        {
            enabled = Config.S.PrismaNotify;
            if (worker != null) { Apply(); return; }
            worker = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            worker.Start();
            Apply();
        }

        // Liga/desliga os baloes do Windows conforme o ajuste (so quando a shell assume a area de trabalho).
        public static void Apply()
        {
            enabled = Config.S.PrismaNotify;
            if (!App.TakeOver) return;
            if (enabled)
            {
                var ids = new List<string>();
                try { foreach (var row in Query("SELECT PrimaryId FROM NotificationHandler", 0)) if (row.Length > 0 && row[0] != null) ids.Add(row[0]); }
                catch (Exception ex) { Log.Write("notify handlers: " + ex.Message); }
                foreach (var id in ids) Mute(id);
                Config.Save();
            }
            else RestoreBanners();
        }

        static readonly string[] Keep = { "Windows.SystemToast", "Microsoft.Windows.Defender", "Windows.Defender", "Microsoft.WindowsStore", "windows.immersivecontrolpanel" };

        static void Mute(string aumid)
        {
            if (string.IsNullOrEmpty(aumid) || Keep.Any(k => aumid.StartsWith(k, StringComparison.OrdinalIgnoreCase))) return;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey + "\\" + aumid))
                {
                    object cur = k.GetValue("ShowBanner");
                    if (cur is int && (int)cur == 0) return;
                    k.SetValue("ShowBanner", 0, RegistryValueKind.DWord);
                }
                lock (Config.S) if (!Config.S.MutedBanners.Contains(aumid)) Config.S.MutedBanners.Add(aumid);
            }
            catch (Exception ex) { Log.Write("mute " + aumid + ": " + ex.Message); }
        }

        public static void RestoreBanners()
        {
            foreach (var id in Config.S.MutedBanners.ToList())
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey + "\\" + id, true)) if (k != null) k.DeleteValue("ShowBanner", false); } catch { }
            }
            Config.S.MutedBanners.Clear();
            Config.Save();
        }

        static void Loop()
        {
            while (true)
            {
                try { Poll(); } catch (Exception ex) { Log.Write("notify: " + ex.Message); Thread.Sleep(15000); }
                Thread.Sleep(1500);
            }
        }

        static void Poll()
        {
            string wal = DbPath + "-wal";
            DateTime stamp = File.Exists(wal) ? File.GetLastWriteTimeUtc(wal) : File.GetLastWriteTimeUtc(DbPath);
            if (stamp == lastStamp && lastId >= 0) return;
            lastStamp = stamp;
            if (lastId < 0)
            {
                var max = Query("SELECT MAX(Id) FROM Notification", 0).FirstOrDefault();
                long v;
                lastId = max != null && max.Length > 0 && long.TryParse(max[0], out v) ? v : 0;
                return;
            }
            var rows = Query("SELECT n.Id, h.PrimaryId, n.Payload, n.Type FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId WHERE n.Id > " + lastId + " ORDER BY n.Id", 2);
            foreach (var r in rows)
            {
                long id;
                if (!long.TryParse(r[0], out id)) continue;
                lastId = Math.Max(lastId, id);
                if (!enabled || !string.Equals(r[3], "toast", StringComparison.OrdinalIgnoreCase)) continue;
                var n = Parse(id, r[1], r[2]);
                if (n == null) continue;
                if (App.TakeOver) Mute(n.Aumid);
                var notice = n;
                App.UI(delegate { NoticeWindow.Push(notice); });
            }
        }

        static AppNotice Parse(long id, string aumid, string xml)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            var texts = Regex.Matches(xml, "<text[^>]*>(.*?)</text>", RegexOptions.Singleline).Cast<Match>()
                .Select(m => System.Net.WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")).Trim())
                .Where(t => t.Length > 0).ToList();
            if (texts.Count == 0) return null;
            var app = AppIndex.FindByAumid(aumid);
            string name = app != null ? app.Name : Friendly(aumid);
            return new AppNotice { Id = id, Aumid = aumid, App = name, Title = texts[0], Body = string.Join(" ", texts.Skip(1)) };
        }

        static string Friendly(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "Aviso";
            string s = aumid.Split('!')[0].Split('_')[0];
            s = s.Substring(s.LastIndexOf('.') + 1);
            if (s.Contains("\\")) s = Path.GetFileNameWithoutExtension(s);
            return s.Length > 0 ? char.ToUpper(s[0]) + s.Substring(1) : aumid;
        }

        // ------------------------------------------------------------ SQLite (winsqlite3.dll do Windows)
        [DllImport("winsqlite3.dll", CharSet = CharSet.Ansi)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_close_v2(IntPtr db);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_column_type(IntPtr stmt, int i);
        [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_column_blob(IntPtr stmt, int i);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_column_bytes(IntPtr stmt, int i);
        [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_errmsg(IntPtr db);

        static byte[] Utf8(string s) { var b = Encoding.UTF8.GetBytes(s); Array.Resize(ref b, b.Length + 1); return b; }

        // Cada linha vira string[]; a coluna blobColumn (XML do aviso) e lida como UTF-8.
        public static List<string[]> Query(string sql, int blobColumn)
        {
            var rows = new List<string[]>();
            if (!File.Exists(DbPath)) return rows;
            IntPtr db;
            const int READONLY = 0x1, URI = 0x40;
            string uri = "file:" + DbPath.Replace('\\', '/') + "?mode=ro";
            int rc = sqlite3_open_v2(Utf8(uri), out db, READONLY | URI, IntPtr.Zero);
            if (rc != 0) { if (db != IntPtr.Zero) sqlite3_close_v2(db); throw new Exception("sqlite open " + rc); }
            try
            {
                sqlite3_busy_timeout(db, 800);
                IntPtr st;
                rc = sqlite3_prepare_v2(db, Utf8(sql), -1, out st, IntPtr.Zero);
                if (rc != 0) throw new Exception("sqlite prepare " + rc + ": " + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)));
                try
                {
                    int cols = sqlite3_column_count(st);
                    while (sqlite3_step(st) == 100)
                    {
                        var r = new string[cols];
                        for (int i = 0; i < cols; i++)
                        {
                            if (sqlite3_column_type(st, i) == 5) continue; // NULL
                            IntPtr p = sqlite3_column_blob(st, i);
                            int n = sqlite3_column_bytes(st, i);
                            if (p == IntPtr.Zero || n <= 0) { r[i] = ""; continue; }
                            var buf = new byte[n];
                            Marshal.Copy(p, buf, 0, n);
                            r[i] = Encoding.UTF8.GetString(buf);
                        }
                        rows.Add(r);
                    }
                }
                finally { sqlite3_finalize(st); }
            }
            finally { sqlite3_close_v2(db); }
            return rows;
        }

        // --test-notify: valida acesso e esquema sem registrar o conteudo dos avisos.
        public static string SelfTest()
        {
            var sb = new StringBuilder();
            try
            {
                sb.Append("db=" + File.Exists(DbPath));
                var n = Query("SELECT COUNT(*) FROM Notification", -1).FirstOrDefault();
                sb.Append(" notifications=" + (n != null ? n[0] : "?"));
                var h = Query("SELECT COUNT(*) FROM NotificationHandler", -1).FirstOrDefault();
                sb.Append(" handlers=" + (h != null ? h[0] : "?"));
                var cols = Query("SELECT name FROM pragma_table_info('Notification')", -1).Select(r => r[0]);
                sb.Append(" cols=" + string.Join(",", cols));
                var rows = Query("SELECT n.Id, h.PrimaryId, n.Payload, n.Type FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId WHERE n.Type='toast' ORDER BY n.Id DESC LIMIT 5", 2);
                int parsed = rows.Count(r => Parse(0, r[1], r[2]) != null);
                sb.Append(" lastToasts=" + rows.Count + " parsed=" + parsed);
            }
            catch (Exception ex) { sb.Append(" ERRO " + ex.Message); }
            return sb.ToString();
        }
    }

    // Cartoes de vidro no canto superior direito (mesmo material da Busca).
    public class NoticeWindow : Window
    {
        static NoticeWindow inst;
        const double CW = 380, M = 22;
        readonly StackPanel stack = new StackPanel();

        public static void Push(AppNotice n)
        {
            if (WindowTracker.FullscreenForeground() || Modes.Quiet || Config.S.DoNotDisturb) return;   // nada de avisos por cima do jogo / no Modo Jogo
            if (inst == null) inst = new NoticeWindow();
            inst.Add(n);
            Sounds.Play("notice");
        }

        NoticeWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; ShowActivated = false;
            Title = "Prisma Notices"; FontFamily = Theme.Font; UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            SizeToContent = SizeToContent.Height;
            Width = CW + M * 2;
            stack.Margin = new Thickness(M, M - 8, M, M);
            Content = stack;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
                WindowTracker.Own.Add(h);
            };
        }

        void Place()
        {
            RECT work;
            Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = work.Right / s - Width + 4;
            Top = work.Top / s + 6;
        }

        void Add(AppNotice n)
        {
            Place();
            double s = App.Scale;
            double cardTop = Top + M - 8;
            var snap = Glass.Snapshot((int)((Left + M) * s), (int)(cardTop * s), (int)(CW * s), (int)(96 * s));
            var card = Card(n, snap);
            stack.Children.Insert(0, card);
            while (stack.Children.Count > 4) stack.Children.RemoveAt(stack.Children.Count - 1);
            if (!IsVisible) Show();
            card.Opacity = 0;
            var tt = new TranslateTransform(40, 0);
            card.RenderTransform = tt;
            card.BeginAnimation(OpacityProperty, Ui.Anim(1, 220, Ui.EaseOut));
            tt.BeginAnimation(TranslateTransform.XProperty, Ui.Anim(0, 380, Ui.Spring));
        }

        FrameworkElement Card(AppNotice n, System.Windows.Media.Imaging.BitmapSource snap)
        {
            var g = new Grid { Margin = new Thickness(14, 12, 12, 13) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = new Image { Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
            if (!string.IsNullOrEmpty(n.Aumid)) Icons.GetAsync("shell:AppsFolder\\" + n.Aumid, 64, Icons.ICONONLY, delegate(ImageSource src) { icon.Source = src; });
            g.Children.Add(icon);
            var head = new Grid();
            head.Children.Add(Ui.Text(n.App.ToUpperInvariant(), 10.5, Theme.SubBrush, FontWeights.Bold));
            var when = Ui.Text("agora", 10.5, Theme.WeakBrush, FontWeights.Medium);
            when.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(when);
            var title = Ui.Text(n.Title, 13.5, Theme.TextBrush, FontWeights.SemiBold);
            var body = Ui.Text(n.Body ?? "", 12.5, Theme.B(0xD9D4E6, 255), FontWeights.Normal);
            body.TextWrapping = TextWrapping.Wrap;
            body.MaxHeight = 52;
            var col = Ui.Col(head, Ui.M(title, 0, 4, 0, 0), Ui.M(body, 0, 2, 0, 0));
            if (string.IsNullOrEmpty(n.Body)) body.Visibility = Visibility.Collapsed;
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            var panel = GlassPanel.Build(snap, 18, Theme.C(0x0E0D14, 160), g);
            var close = Ui.Button(Ui.Glyph("\uE711", 9, Theme.TextBrush), 10, Theme.B(0x2A2440, 230), Theme.B(0x3A3352, 255), null);
            close.Width = close.Height = 20;
            close.HorizontalAlignment = HorizontalAlignment.Left; close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(-6, -6, 0, 0);
            close.Visibility = Visibility.Hidden;
            panel.Children.Add(close);
            var host = new Border { Child = panel, Margin = new Thickness(0, 8, 0, 0), Effect = Ui.Shadow(26, 8, 0.45), Cursor = Cursors.Hand };
            DispatcherTimer life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
            Action remove = delegate
            {
                life.Stop();
                var a = Ui.Anim(0, 180, Ui.EaseOut);
                a.Completed += delegate { stack.Children.Remove(host); if (stack.Children.Count == 0) Hide(); };
                host.BeginAnimation(OpacityProperty, a);
            };
            life.Tick += delegate { remove(); };
            life.Start();
            host.MouseEnter += delegate { life.Stop(); close.Visibility = Visibility.Visible; };
            host.MouseLeave += delegate { life.Start(); close.Visibility = Visibility.Hidden; };
            close.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; remove(); };
            host.MouseLeftButtonUp += delegate
            {
                remove();
                var app = AppIndex.FindByAumid(n.Aumid);
                var wins = app != null ? WindowTracker.For(app.Exe, app.Aumid) : new List<AppWindow>();
                if (wins.Count > 0) WindowTracker.Activate(wins[0].Hwnd);
                else if (!string.IsNullOrEmpty(n.Aumid)) AppIndex.Open("shell:AppsFolder\\" + n.Aumid, null);
            };
            return host;
        }

        // usado pelo --render-ui
        public static FrameworkElement Snap(AppNotice n)
        {
            var w = new NoticeWindow();
            w.Place();
            double s = App.Scale;
            var snap = Glass.Snapshot((int)((w.Left + M) * s), (int)((w.Top + M - 8) * s), (int)(CW * s), (int)(96 * s));
            var c = w.Card(n, snap);
            var host = new StackPanel { Margin = new Thickness(M) };
            host.Children.Add(c);
            return host;
        }
    }
}
