using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace Prisma
{
    // ------------------------------------------------------------------ Agentes de IA (Claude Code / Codex)
    public class AgentsWidget : DockWidget
    {
        readonly TextBlock title, sub;
        readonly FrameworkElement spark;
        string lastKey;

        public AgentsWidget(double h) : base("agents", h * 3.4, h)
        {
            var g = new Grid();
            spark = Assets.Orbit(h * 0.36, Theme.AccentLightBrush);
            var badge = new Border { Width = h * 0.62, Height = h * 0.62, CornerRadius = new CornerRadius(h * 0.2), Background = Theme.B(Theme.AccentRgb, 46), Child = spark, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(h * 0.19, 0, 0, 0) };
            g.Children.Add(badge);
            title = Ui.Text("", h * 0.235, Theme.TextBrush, FontWeights.SemiBold);
            sub = Ui.Text("", h * 0.19, Theme.SubBrush, FontWeights.Medium);
            var col = Ui.Col(title, sub);
            col.VerticalAlignment = VerticalAlignment.Center;
            col.Margin = new Thickness(h * 0.95, 0, h * 0.16, 0);
            g.Children.Add(col);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; var c = List(); ShowPopup(c, 360, Math.Min(640, 250 + Rows() * 52)); };
            Tick();
        }

        protected override string MiniText { get { return Agents.Pending.Count > 0 ? Agents.Pending.Count + "!" : Agents.Running > 0 ? Agents.Running.ToString() : ""; } }

        static int Rows() { return Math.Max(1, Agents.Pending.Count + Agents.Sessions.Count + AiTools.OthersRunning.Count() + AiApps.Open.Count()) + (AiTools.InstalledTools.Count() + AiApps.InstalledApps.Count() > 2 ? 1 : 0); }

        public override void Tick()
        {
            var s = Agents.Sessions.Where(x => x.State == "waiting").Concat(Agents.Sessions.Where(x => x.State == "working")).FirstOrDefault();
            string t, d;
            bool spin = false;
            if (Agents.Pending.Count > 0) { t = Agents.Pending.Count == 1 ? "1 pedido" : Agents.Pending.Count + " pedidos"; d = "toque para responder"; }
            else if (s != null) { t = (s.Source == "codex" ? "Codex" : "Claude") + (s.Project != null ? " · " + s.Project : ""); d = s.State == "working" ? "trabalhando…" : "aguardando você"; spin = s.State == "working"; }
            else if (Agents.Running > 0) { int n = Agents.Running; t = n == 1 ? "1 agente" : n + " agentes"; d = "rodando, sem tarefa"; }
            else if (AiApps.Open.Any()) { var open = AiApps.Open.Select(x => x.Name).ToArray(); t = string.Join(" e ", open); d = open.Length == 1 ? "app aberto" : "apps abertos"; }
            else { t = "Nenhum agente"; d = "Claude, Codex, Gemini"; }
            string key = t + "|" + d + "|" + spin;
            if (key == lastKey) return;
            lastKey = key;
            title.Text = t; sub.Text = d;
            var rot = (RotateTransform)spark.RenderTransform;
            if (spin) rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.6)) { RepeatBehavior = RepeatBehavior.Forever });
            else rot.BeginAnimation(RotateTransform.AngleProperty, null);
        }

        static FrameworkElement UsageRow(string name, string main, string sub, double pct)
        {
            var g = new Grid { Margin = new Thickness(2, 3, 2, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Ui.Text(name, 12, Theme.TextBrush, FontWeights.SemiBold));
            var col = Ui.Col(Ui.Text(main, 12, Theme.AccentLightBrush, FontWeights.SemiBold));
            if (pct >= 0)
            {
                var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 30), Margin = new Thickness(0, 5, 0, 1) };
                track.Child = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(3, Math.Min(100, pct) * 2.1) };
                col.Children.Add(track);
            }
            if (sub != null) col.Children.Add(Ui.M(Ui.Text(sub, 11, Theme.SubBrush, FontWeights.Normal), 0, 2, 0, 0));
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            return g;
        }

        public FrameworkElement SnapList() { return List(); }

        FrameworkElement List()
        {
            var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
            root.Children.Add(Ui.M(Ui.Display("Agentes de IA", 16, Theme.TextBrush, FontWeights.SemiBold), 2, 0, 0, 10));
            foreach (var r in Agents.Pending.ToList())
            {
                var req = r;
                var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                var txt = Ui.Col(Ui.Text("Quer usar " + Agents.ToolName(r.Tool) + (r.Project != null ? " · " + r.Project : ""), 12.5, Theme.TextBrush, FontWeights.SemiBold), Ui.Text(r.Summary ?? "", 11, Theme.SubBrush, FontWeights.Normal));
                ((TextBlock)txt.Children[1]).FontFamily = new FontFamily("Cascadia Mono, Consolas");
                var deny = Ui.Button(Ui.M(Ui.Text("Negar", 12, Theme.TextBrush, FontWeights.Medium), 12, 5, 12, 6), 13, Theme.B(0xFFFFFF, 24), Theme.B(0xFFFFFF, 48), delegate { Agents.Respond(req, "deny"); GlassPopup.CloseAll(); });
                var allow = Ui.Button(Ui.M(Ui.Text("Permitir", 12, Theme.TextBrush, FontWeights.SemiBold), 12, 5, 12, 6), 13, Theme.AccentBrush, Theme.AccentLightBrush, delegate { Agents.Respond(req, "allow"); GlassPopup.CloseAll(); });
                var btns = Ui.Row(deny, Ui.M(allow, 6, 0, 0, 0));
                btns.Margin = new Thickness(0, 8, 0, 0);
                var box = new Border { CornerRadius = new CornerRadius(12), Background = Theme.B(Theme.AccentRgb, 46), BorderBrush = Theme.B(Theme.AccentLightRgb, 110), BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 12, 10), Child = Ui.Col(txt, btns) };
                root.Children.Add(Ui.M(box, 0, 0, 0, 8));
            }
            foreach (var s in Agents.Sessions.OrderByDescending(x => x.Updated))
            {
                var ses = s;
                var row = Ui.Col(Ui.Text(s.Name + (s.Project != null ? " · " + s.Project : ""), 12.5, Theme.TextBrush, FontWeights.SemiBold), Ui.Text(s.Detail ?? "", 11, Theme.SubBrush, FontWeights.Normal));
                var b = Ui.Button(Ui.M(row, 10, 7, 10, 7), 10, Brushes.Transparent, Theme.B(0xFFFFFF, 20), delegate { GlassPopup.CloseAll(); Agents.Focus(ses); });
                root.Children.Add(b);
            }
            foreach (var other in AiTools.OthersRunning.ToList())
            {
                var tool = other;
                var row = Ui.Col(Ui.Text(tool.Name, 12.5, Theme.TextBrush, FontWeights.SemiBold), Ui.Text(tool.Running == 1 ? "rodando no terminal" : tool.Running + " rodando no terminal", 11, Theme.SubBrush, FontWeights.Normal));
                root.Children.Add(Ui.Button(Ui.M(row, 10, 7, 10, 7), 10, Brushes.Transparent, Theme.B(0xFFFFFF, 20), delegate { GlassPopup.CloseAll(); Agents.FocusTool(tool); }));
            }
            foreach (var open in AiApps.Open.ToList())
            {
                var app = open;
                var row = Ui.Col(Ui.Text(app.Name, 12.5, Theme.TextBrush, FontWeights.SemiBold), Ui.Text("app de desktop aberto", 11, Theme.SubBrush, FontWeights.Normal));
                root.Children.Add(Ui.Button(Ui.M(row, 10, 7, 10, 7), 10, Brushes.Transparent, Theme.B(0xFFFFFF, 20), delegate { GlassPopup.CloseAll(); AiApps.Show(app); }));
            }
            if (Agents.Pending.Count == 0 && Agents.Sessions.Count == 0)
            {
                var t = Ui.Text(Agents.Running > 0 ? "Agente rodando, aguardando uma tarefa." : "Nenhuma sessão ativa. Comece uma nova:", 12.5, Theme.SubBrush, FontWeights.Normal);
                t.TextWrapping = TextWrapping.Wrap;
                root.Children.Add(Ui.M(t, 2, 0, 0, 8));
            }
            root.Children.Add(Ui.M(Ui.Text("CONSUMO", 10.5, Theme.WeakBrush, FontWeights.Bold), 2, 8, 0, 4));
            root.Children.Add(UsageRow("Claude Code", Usage.ClaudeLineText(), Usage.Claude5h > 0 ? "últimas 5h: " + Usage.Tokens(Usage.Claude5h) + " · " + Usage.ClaudeMessagesToday + " respostas hoje" : null, -1));
            root.Children.Add(UsageRow("Codex", Usage.CodexLineText(), Usage.CodexToday > 0 ? Usage.Tokens(Usage.CodexToday) + " tokens hoje" : null, Usage.CodexPrimary));
            if (Usage.HasClaude || Usage.HasCodex)
            {
                var week = new long[7];
                for (int i = 0; i < 7; i++) week[i] = Usage.ClaudeWeek[i] + Usage.CodexWeek[i];
                var wg = new Grid { Margin = new Thickness(2, 10, 2, 4) };
                wg.ColumnDefinitions.Add(new ColumnDefinition());
                wg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var days = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                var br = new System.Globalization.CultureInfo("pt-BR");
                for (int i = 0; i < 7; i++) days.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 0; i < 7; i++)
                {
                    var d = Ui.Text(DateTime.Today.AddDays(i - 6).ToString("ddd", br).Substring(0, 1).ToUpper(br), 9.5, i == 6 ? Theme.AccentLightBrush : Theme.WeakBrush, FontWeights.SemiBold);
                    d.HorizontalAlignment = HorizontalAlignment.Center;
                    Grid.SetColumn(d, i);
                    days.Children.Add(d);
                }
                var chartCol = Ui.Col(UsageChart.Bars(week, 196, 38), days);
                chartCol.Width = 196;
                wg.Children.Add(chartCol);
                var sum = Ui.Col(Ui.Text(UsageChart.Days(week).Replace(" em 7 dias", ""), 15, Theme.TextBrush, FontWeights.SemiBold), Ui.Text("em 7 dias", 10.5, Theme.WeakBrush, FontWeights.Medium));
                sum.VerticalAlignment = VerticalAlignment.Bottom;
                sum.Margin = new Thickness(14, 0, 0, 14);
                Grid.SetColumn(sum, 1);
                wg.Children.Add(sum);
                root.Children.Add(wg);
            }
            var claude = Ui.Button(Ui.M(Ui.Text("Nova sessão Claude Code", 12, Theme.TextBrush, FontWeights.SemiBold), 12, 6, 12, 7), 14, Theme.AccentBrush, Theme.AccentLightBrush, delegate { GlassPopup.CloseAll(); Agents.NewSession("claude", null); });
            var codex = Ui.Button(Ui.M(Ui.Text("Codex", 12, Theme.TextBrush, FontWeights.Medium), 12, 6, 12, 7), 14, Theme.B(0xFFFFFF, 24), Theme.B(0xFFFFFF, 48), delegate { GlassPopup.CloseAll(); Agents.NewSession("codex", null); });
            var starts = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            starts.Children.Add(Ui.M(claude, 0, 0, 6, 6));
            starts.Children.Add(Ui.M(codex, 0, 0, 6, 6));
            foreach (var other in AiTools.InstalledTools.Where(x => x.Id != "claude" && x.Id != "codex"))
            {
                string oid = other.Id;
                starts.Children.Add(Ui.M(Ui.Button(Ui.M(Ui.Text(other.Name, 12, Theme.TextBrush, FontWeights.Medium), 12, 6, 12, 7), 14, Theme.B(0xFFFFFF, 24), Theme.B(0xFFFFFF, 48), delegate { GlassPopup.CloseAll(); Agents.NewSession(oid, null); }), 0, 0, 6, 6));
            }
            foreach (var installed in AiApps.InstalledApps)
            {
                var app = installed;
                starts.Children.Add(Ui.M(Ui.Button(Ui.M(Ui.Text(app.Name + " (app)", 12, Theme.TextBrush, FontWeights.Medium), 12, 6, 12, 7), 14, Theme.B(0xFFFFFF, 24), Theme.B(0xFFFFFF, 48), delegate { GlassPopup.CloseAll(); AiApps.Show(app); }), 0, 0, 6, 6));
            }
            root.Children.Add(starts);
            return root;
        }
    }

    // ------------------------------------------------------------------ Contribuicoes do GitHub
    public static class GitHub
    {
        public static readonly SortedDictionary<DateTime, int> Levels = new SortedDictionary<DateTime, int>();
        public static readonly Dictionary<DateTime, int> Counts = new Dictionary<DateTime, int>();
        public static int Total = -1;
        public static string User;
        public static DateTime Fetched = DateTime.MinValue;
        static bool fetching;
        public static event Action Updated;

        public static void Refresh(bool force)
        {
            string user = (Config.S.GitHubUser ?? "").Trim().TrimStart('@');
            if (user.Length == 0 || fetching) return;
            if (!force && user == User && (DateTime.Now - Fetched).TotalMinutes < 30) return;
            fetching = true;
            Task.Factory.StartNew(delegate
            {
                string html = null;
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new WebClient())
                    {
                        wc.Encoding = Encoding.UTF8;
                        wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) PrismaShell";
                        html = wc.DownloadString("https://github.com/users/" + Uri.EscapeDataString(user) + "/contributions");
                    }
                }
                catch (Exception ex) { Log.Write("github: " + ex.Message); }
                App.UI(delegate
                {
                    fetching = false;
                    Fetched = DateTime.Now;
                    if (html == null) return;
                    Parse(html);
                    User = user;
                    var h = Updated;
                    if (h != null) h();
                });
            });
        }

        static void Parse(string html)
        {
            Levels.Clear(); Counts.Clear();
            var ids = new Dictionary<string, DateTime>();
            foreach (Match td in Regex.Matches(html, "<td[^>]*ContributionCalendar-day[^>]*>"))
            {
                string tag = td.Value;
                var d = Regex.Match(tag, "data-date=\"(\\d{4}-\\d{2}-\\d{2})\"");
                var l = Regex.Match(tag, "data-level=\"(\\d)\"");
                var id = Regex.Match(tag, "\\bid=\"([^\"]+)\"");
                if (!d.Success) continue;
                var date = DateTime.ParseExact(d.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                Levels[date] = l.Success ? int.Parse(l.Groups[1].Value) : 0;
                if (id.Success) ids[id.Groups[1].Value] = date;
            }
            foreach (Match tt in Regex.Matches(html, "<tool-tip[^>]*\\bfor=\"([^\"]+)\"[^>]*>([^<]*)</tool-tip>"))
            {
                DateTime date;
                if (!ids.TryGetValue(tt.Groups[1].Value, out date)) continue;
                var n = Regex.Match(tt.Groups[2].Value, "^\\s*([\\d,]+)\\s+contribution");
                Counts[date] = n.Success ? int.Parse(n.Groups[1].Value.Replace(",", "")) : 0;
            }
            var total = Regex.Match(html, "([\\d,\\.]+)\\s+contributions?\\s+in the last year");
            Total = total.Success ? int.Parse(total.Groups[1].Value.Replace(",", "").Replace(".", "")) : (Counts.Count > 0 ? Counts.Values.Sum() : -1);
        }

        public static int Streak()
        {
            int s = 0;
            var d = DateTime.Today;
            int lv;
            if (Levels.TryGetValue(d, out lv) && lv == 0) d = d.AddDays(-1); // hoje ainda pode estar vazio
            while (Levels.TryGetValue(d, out lv) && lv > 0) { s++; d = d.AddDays(-1); }
            return s;
        }

        public static int Week()
        {
            var start = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
            int sum = 0, n;
            for (var d = start; d <= DateTime.Today; d = d.AddDays(1)) if (Counts.TryGetValue(d, out n)) sum += n;
            return sum;
        }

        public static Brush Cell(int level)
        {
            switch (level)
            {
                case 1: return Theme.B(Theme.AccentRgb, 95);
                case 2: return Theme.B(Theme.AccentRgb, 165);
                case 3: return Theme.B(Theme.AccentLightRgb, 225);
                case 4: return Theme.B(Theme.Mix(Theme.AccentRgb, 0xFFFFFF, 0.6), 255);
            }
            return Theme.B(0xFFFFFF, 22);
        }

        // Grade de semanas (colunas) x dias (linhas), terminando hoje.
        public static FrameworkElement Heatmap(int weeks, double cell, double gap)
        {
            var c = new Canvas { Width = weeks * (cell + gap) - gap, Height = 7 * (cell + gap) - gap };
            var end = DateTime.Today;
            var start = end.AddDays(-(int)end.DayOfWeek).AddDays(-7 * (weeks - 1));
            for (int w = 0; w < weeks; w++)
                for (int d = 0; d < 7; d++)
                {
                    var date = start.AddDays(w * 7 + d);
                    if (date > end) continue;
                    int lv;
                    Levels.TryGetValue(date, out lv);
                    var r = new Rectangle { Width = cell, Height = cell, RadiusX = cell * 0.28, RadiusY = cell * 0.28, Fill = Cell(lv) };
                    int n;
                    if (Counts.TryGetValue(date, out n)) r.ToolTip = n + (n == 1 ? " contribuição em " : " contribuições em ") + date.ToString("d 'de' MMM", new CultureInfo("pt-BR"));
                    Canvas.SetLeft(r, w * (cell + gap));
                    Canvas.SetTop(r, d * (cell + gap));
                    c.Children.Add(r);
                }
            return c;
        }
    }

    public class GitHubWidget : DockWidget
    {
        readonly Grid host;
        DateTime drawn = DateTime.MinValue;

        public GitHubWidget(double h) : base("github", h * 3.2, h)
        {
            host = new Grid();
            Child = host;
            GitHub.Updated += delegate { Draw(); };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (string.IsNullOrWhiteSpace(Config.S.GitHubUser)) { CustomizeWindow.Open("Ajustes"); return; }
                ShowPopup(Details(), 640, 262);
            };
            Draw();
            GitHub.Refresh(false);
        }

        public override void Tick()
        {
            GitHub.Refresh(false);
            if (drawn.Date != DateTime.Today) Draw();
        }

        void Draw()
        {
            drawn = DateTime.Now;
            host.Children.Clear();
            if (string.IsNullOrWhiteSpace(Config.S.GitHubUser) || GitHub.Levels.Count == 0)
            {
                var col = Ui.Col(Ui.Text("GitHub", H * 0.235, Theme.TextBrush, FontWeights.SemiBold),
                    Ui.Text(string.IsNullOrWhiteSpace(Config.S.GitHubUser) ? "toque para conectar" : "carregando…", H * 0.19, Theme.SubBrush, FontWeights.Medium));
                col.VerticalAlignment = VerticalAlignment.Center;
                col.Margin = new Thickness(H * 0.26, 0, 0, 0);
                host.Children.Add(col);
                return;
            }
            double cell = (H - 14) / 7.0 - 1.4;
            int weeks = (int)((Width - 18) / (cell + 1.4));
            var map = GitHub.Heatmap(weeks, cell, 1.4);
            map.HorizontalAlignment = HorizontalAlignment.Center;
            map.VerticalAlignment = VerticalAlignment.Center;
            host.Children.Add(map);
            ToolTip = "@" + GitHub.User + " · " + (GitHub.Total >= 0 ? GitHub.Total.ToString("#,0", new CultureInfo("pt-BR")) + " contribuições no último ano" : "");
        }

        FrameworkElement Details()
        {
            var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
            var br = new CultureInfo("pt-BR");
            root.Children.Add(Ui.Display("@" + (GitHub.User ?? Config.S.GitHubUser), 16, Theme.TextBrush, FontWeights.SemiBold));
            root.Children.Add(Ui.M(Ui.Text(GitHub.Total >= 0 ? GitHub.Total.ToString("#,0", br) + " contribuições no último ano" : "Contribuições no último ano", 12, Theme.SubBrush, FontWeights.Medium), 0, 2, 0, 14));
            root.Children.Add(GitHub.Heatmap(53, 9, 2));
            var stats = Ui.Row(Stat(GitHub.Week().ToString(), "esta semana"), Stat(GitHub.Streak() + " d", "sequência"));
            stats.Margin = new Thickness(0, 14, 0, 0);
            var open = Ui.Button(Ui.M(Ui.Text("Abrir perfil", 12, Theme.TextBrush, FontWeights.SemiBold), 12, 6, 12, 7), 14, Theme.B(0xFFFFFF, 24), Theme.B(0xFFFFFF, 48), delegate { GlassPopup.CloseAll(); AppIndex.Open("https://github.com/" + GitHub.User, null); });
            var row = new Grid();
            row.Children.Add(stats);
            open.HorizontalAlignment = HorizontalAlignment.Right; open.VerticalAlignment = VerticalAlignment.Bottom;
            row.Children.Add(open);
            root.Children.Add(row);
            return root;
        }

        static FrameworkElement Stat(string big, string small)
        {
            var c = Ui.Col(Ui.Display(big, 20, Theme.TextBrush, FontWeights.SemiBold), Ui.Text(small, 11, Theme.SubBrush, FontWeights.Medium));
            c.Margin = new Thickness(0, 0, 26, 0);
            return c;
        }
    }

    // ------------------------------------------------------------------ Timer de foco
    public class TimerWidget : DockWidget
    {
        public static bool Running;
        public static DateTime EndsAt;
        public static TimeSpan Left = TimeSpan.FromMinutes(25), Total = TimeSpan.FromMinutes(25);
        static bool fired, ended;   // ended: acabou e ninguem clicou ainda (o widget fica piscando)
        readonly Path ring;
        readonly TextBlock time, label;

        public TimerWidget(double h) : base("timer", h * 2.5, h)
        {
            if (!Running && Left == Total) { Total = Left = TimeSpan.FromMinutes(Math.Max(1, Config.S.TimerMinutes)); }
            var g = new Grid();
            double rs = h * 0.6;
            var track = new Ellipse { Width = rs, Height = rs, Stroke = Theme.B(0xFFFFFF, 34), StrokeThickness = h * 0.07 };
            ring = new Path { Stroke = Theme.AccentLightBrush, StrokeThickness = h * 0.07, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = rs, Height = rs };
            var ringHost = new Grid { Width = rs, Height = rs, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(h * 0.2, 0, 0, 0) };
            ringHost.Children.Add(track);
            ringHost.Children.Add(ring);
            g.Children.Add(ringHost);
            time = Ui.Display("", h * 0.33, Theme.TextBrush, FontWeights.SemiBold);
            label = Ui.Text("", h * 0.185, Theme.SubBrush, FontWeights.Medium);
            var col = Ui.Col(time, label);
            col.VerticalAlignment = VerticalAlignment.Center;
            col.Margin = new Thickness(h * 0.95, 0, 0, 0);
            g.Children.Add(col);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; if (ended) { ended = false; Left = Total; } else Toggle(); Tick(); };
            MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(Options(), 280, 172); };
            Tick();
        }

        protected override string MiniText { get { return time.Text; } }

        public static void Toggle()
        {
            if (Running) { Left = EndsAt - DateTime.Now; Running = false; }
            else
            {
                if (Left <= TimeSpan.Zero) Left = Total;
                EndsAt = DateTime.Now + Left; Running = true; fired = ended = false;
            }
        }

        public static void Set(int minutes)
        {
            Config.S.TimerMinutes = minutes; Config.Save();
            Total = Left = TimeSpan.FromMinutes(minutes);
            EndsAt = DateTime.Now + Left; Running = true; fired = ended = false;
        }

        public override void Tick()
        {
            var left = Running ? EndsAt - DateTime.Now : Left;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            if (Running && left == TimeSpan.Zero && !fired)
            {
                fired = ended = true; Running = false; Left = TimeSpan.Zero;
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
                if (Island.Instance != null)
                    Island.Instance.ShowToast("Tempo de foco concluído", (int)Total.TotalMinutes + " min focado. Respira um pouco.", "\uE916", false, 30, 470,
                        new ToastButton("+5 min", false, delegate { Total = TimeSpan.FromMinutes(5); Left = Total; Toggle(); }),
                        new ToastButton("Ok", true, delegate { ended = false; Left = Total; }));
            }
            time.Text = ((int)left.TotalMinutes).ToString("00") + ":" + left.Seconds.ToString("00");
            label.Text = Running ? "foco" : (left == TimeSpan.Zero ? "concluído" : (left == Total ? "toque p/ focar" : "pausado"));
            double frac = Total.TotalSeconds > 0 ? 1 - left.TotalSeconds / Total.TotalSeconds : 0;
            ring.Data = Arc(ring.Width, frac);
            Call(ended, Theme.AccentRgb);
        }

        static Geometry Arc(double size, double frac)
        {
            double r = size / 2 - size * 0.06, c = size / 2;
            frac = Math.Max(0.001, Math.Min(0.999, 1 - frac));
            double a = frac * 2 * Math.PI;
            var start = new Point(c, c - r);
            var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(start, false, false);
                x.ArcTo(end, new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        FrameworkElement Options()
        {
            var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
            root.Children.Add(Ui.M(Ui.Display("Timer de foco", 16, Theme.TextBrush, FontWeights.SemiBold), 2, 0, 0, 12));
            var row = new WrapPanel();
            foreach (int m in new[] { 5, 15, 25, 50, 90 })
            {
                int min = m;
                bool on = Config.S.TimerMinutes == m;
                var b = Ui.Button(Ui.M(Ui.Text(m + " min", 12, on ? Theme.B(0x0B0A10, 255) : Theme.TextBrush, FontWeights.SemiBold), 11, 6, 11, 7), 13, on ? Theme.B(0xF2F0F7, 255) : Theme.B(0xFFFFFF, 22), on ? Theme.B(0xFFFFFF, 255) : Theme.B(0xFFFFFF, 44),
                    delegate { Set(min); GlassPopup.CloseAll(); });
                b.Margin = new Thickness(0, 0, 6, 6);
                row.Children.Add(b);
            }
            root.Children.Add(row);
            var reset = Ui.Button(Ui.M(Ui.Text("Zerar", 12, Theme.TextBrush, FontWeights.Medium), 11, 6, 11, 7), 13, Theme.B(0xFFFFFF, 22), Theme.B(0xFFFFFF, 44), delegate { Running = false; Left = Total; GlassPopup.CloseAll(); });
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Margin = new Thickness(0, 4, 0, 0);
            root.Children.Add(reset);
            return root;
        }
    }

    // ------------------------------------------------------------------ Nota rapida
    public class NotesWidget : DockWidget
    {
        readonly TextBlock text;

        public NotesWidget(double h) : base("notes", h * 2.8, h)
        {
            var g = new Grid();
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Background = Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(h * 0.22, h * 0.22, 0, h * 0.22) };
            g.Children.Add(bar);
            text = Ui.Text("", h * 0.2, Theme.TextBrush, FontWeights.Medium);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.MaxHeight = h * 0.66;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(h * 0.22 + 10, 0, h * 0.18, 0);
            g.Children.Add(text);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; NotesWindow.Open(this); };
            Tick();
        }

        public override void Tick()
        {
            string n = (Config.S.Notes ?? "").Trim();
            text.Text = n.Length == 0 ? "Nota rápida…" : n;
            text.Foreground = n.Length == 0 ? Theme.WeakBrush : Theme.TextBrush;
        }
    }

    // Janela de vidro para editar a nota (precisa de teclado, por isso nao e popup do Dock).
    public class NotesWindow : Window
    {
        static NotesWindow inst;
        readonly TextBox box = new TextBox();
        readonly Border back = new Border { CornerRadius = new CornerRadius(18) };
        DispatcherTimer save;
        const double PW = 380, PH = 300, M = 24;

        public static void Open(FrameworkElement anchor)
        {
            GlassPopup.CloseAll();
            if (inst == null) inst = new NotesWindow();
            double s = App.Scale;
            double left, top;
            GlassPopup.Place(anchor, PW, PH, out left, out top);
            inst.Left = left - M; inst.Top = top - M;
            var snap = Glass.Snapshot((int)(left * s), (int)(top * s), (int)(PW * s), (int)(PH * s));
            inst.back.Background = snap != null ? (Brush)new ImageBrush(snap) { Stretch = Stretch.Fill } : Theme.B(0x16141D, 255);
            inst.box.Text = Config.S.Notes ?? "";
            inst.Show();
            inst.Activate();
            inst.box.Focus();
            inst.box.CaretIndex = inst.box.Text.Length;
        }

        NotesWindow()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; Title = "Nota rápida";
            Width = PW + M * 2; Height = PH + M * 2;
            FontFamily = Theme.Font;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            var content = new DockPanel { Margin = new Thickness(18, 14, 18, 16) };
            var head = new Grid { Height = 30 };
            head.Children.Add(Ui.VCenter(Ui.Display("Nota rápida", 15, Theme.TextBrush, FontWeights.SemiBold)));
            var hint = Ui.Text("salva sozinha · Esc fecha", 11, Theme.WeakBrush, FontWeights.Medium);
            hint.HorizontalAlignment = HorizontalAlignment.Right; hint.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(hint);
            DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
            content.Children.Add(head);
            box.Style = (Style)Application.Current.Resources["Bare"];
            box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap;
            box.FontFamily = Theme.Font; box.FontSize = 14; box.Foreground = Theme.TextBrush;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.Margin = new Thickness(0, 8, 0, 0);
            content.Children.Add(box);
            var panel = GlassPanel.Build(null, 18, Theme.C(0x0E0D14, 165), content);
            panel.Children.RemoveAt(0);
            panel.Children.Insert(0, back);
            panel.Width = PW; panel.Height = PH;
            Content = new Border { Child = panel, Margin = new Thickness(M), Effect = Ui.Shadow(30, 10, 0.5), CornerRadius = new CornerRadius(18) };
            save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            save.Tick += delegate { save.Stop(); Commit(); };
            box.TextChanged += delegate { save.Stop(); save.Start(); };
            PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Hide(); } };
            Deactivated += delegate { if (IsVisible) Hide(); };
            IsVisibleChanged += delegate { if (!IsVisible) Commit(); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
            };
        }

        void Commit()
        {
            if (Config.S.Notes == box.Text) return;
            Config.S.Notes = box.Text;
            Config.Save();
            if (DockWindow.Instance != null) DockWindow.Instance.TickWidgets();
        }
    }
}
