using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Prisma
{
    // Base dos widgets que vivem dentro do Dock (mesma altura dos icones).
    public abstract class DockWidget : Border
    {
        public string Id;
        public double H;
        protected static readonly CultureInfo Br = new CultureInfo("pt-BR");

        protected DockWidget(string id, double width, double h)
        {
            Id = id;
            H = h;
            Width = width;
            Height = h;
            CornerRadius = new CornerRadius(Math.Round(h * 0.3));
            Background = Theme.B(0xFFFFFF, 16);
            BorderBrush = Theme.B(0xFFFFFF, 20);
            BorderThickness = new Thickness(1);
            Cursor = Cursors.Hand;
            SizeChanged += delegate { Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), CornerRadius.TopLeft, CornerRadius.TopLeft); };
            MouseEnter += delegate { Background = Theme.B(0xFFFFFF, 26); };
            MouseLeave += delegate { Background = Theme.B(0xFFFFFF, 16); };
        }

        public virtual void Tick() { }
        public virtual bool Wanted { get { return true; } }

        // ---- versao quadrada, para o Dock em pe: icone (ou uma linha grande) e um texto curto embaixo
        protected virtual string MiniTop { get { return null; } }     // null = usa o icone do widget
        protected virtual string MiniText { get { return ""; } }
        protected virtual string MiniGlyph { get { return Glyph(Id); } }
        TextBlock miniTop, miniText;

        public virtual void Compact()
        {
            Width = H;
            miniTop = MiniTop != null ? Ui.Display("", H * 0.33, Theme.TextBrush, FontWeights.SemiBold) : Ui.Glyph("", H * 0.34, Theme.AccentLightBrush);
            miniText = MiniTop != null ? Ui.Display("", H * 0.33, Theme.AccentLightBrush, FontWeights.SemiBold) : Ui.Text("", H * 0.21, Theme.TextBrush, FontWeights.SemiBold);
            miniTop.HorizontalAlignment = miniText.HorizontalAlignment = HorizontalAlignment.Center;
            var col = Ui.Col(miniTop, Ui.M(miniText, 0, MiniTop != null ? -H * 0.08 : 1, 0, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            Child = col;
            TickMini();
        }

        public void TickMini()
        {
            if (miniTop == null) return;
            string a = MiniTop ?? MiniGlyph, b = MiniText ?? "";
            if (miniTop.Text != a) miniTop.Text = a;
            if (miniText.Text != b) miniText.Text = b;
            var v = b.Length > 0 ? Visibility.Visible : Visibility.Collapsed;   // sem texto, o icone fica no centro
            if (miniText.Visibility != v) miniText.Visibility = v;
        }

        // Popup de vidro ancorado ao widget, para dentro da tela.
        protected void ShowPopup(FrameworkElement content, double w, double h)
        {
            GlassPopup.Open(this, content, w, h);
        }

        public static DockWidget Create(string id, double h)
        {
            switch (id)
            {
                case "clock": return new ClockWidget(h);
                case "week": return new WeekWidget(h);
                case "reminder": return new ReminderWidget(h);
                case "media": return new MediaWidget(h);
                case "dev": return new DevWidget(h);
                case "system": return new SystemWidget(h);
                case "agents": return new AgentsWidget(h);
                case "github": return new GitHubWidget(h);
                case "timer": return new TimerWidget(h);
                case "notes": return new NotesWidget(h);
                case "weather": return new WeatherWidget(h);
                case "network": return new NetWidget(h);
                case "disk": return new DiskWidget(h);
                case "battery": return new BatteryWidget(h);
                case "world": return new WorldClockWidget(h);
                case "countdown": return new CountdownWidget(h);
                case "git": return new GitWidget(h);
                case "volume": return new VolumeWidget(h);
            }
            return null;
        }

        public static readonly string[] All = { "clock", "week", "weather", "world", "countdown", "reminder", "timer", "agents", "github", "git", "media", "volume", "dev", "system", "network", "disk", "battery", "notes" };

        public static string Title(string id)
        {
            switch (id)
            {
                case "clock": return "Relógio";
                case "week": return "Semana";
                case "reminder": return "Lembretes";
                case "media": return "Tocando agora";
                case "dev": return "Servidores locais";
                case "system": return "Desempenho";
                case "agents": return "Agentes de IA";
                case "github": return "GitHub";
                case "timer": return "Timer de foco";
                case "notes": return "Nota rápida";
                case "weather": return "Clima";
                case "network": return "Rede";
                case "disk": return "Disco";
                case "battery": return "Bateria";
                case "world": return "Relógio mundial";
                case "countdown": return "Contagem regressiva";
                case "git": return "Git do projeto";
                case "volume": return "Volume";
            }
            return id;
        }

        public static string Glyph(string id)
        {
            switch (id)
            {
                case "clock": return "\uE823";
                case "week": return "\uE787";
                case "reminder": return "\uEA8F";
                case "media": return "\uE8D6";
                case "dev": return "\uE943";
                case "system": return "\uE9D9";
                case "agents": return "\uE99A";
                case "github": return "\uE80A";
                case "timer": return "\uE916";
                case "notes": return "\uE70B";
                case "weather": return "\uE753";
                case "network": return "\uE839";
                case "disk": return "\uEDA2";
                case "battery": return "\uEBA5";
                case "world": return "\uE909";
                case "countdown": return "\uE916";
                case "git": return "\uE943";
                case "volume": return "\uE767";
            }
            return "\uE71D";
        }
    }

    // ------------------------------------------------------------------ Relogio
    public class ClockWidget : DockWidget
    {
        readonly TextBlock time, date;
        public ClockWidget(double h) : base("clock", h * 2.45, h)
        {
            time = Ui.Display("", h * 0.42, Theme.TextBrush, FontWeights.SemiBold);
            time.HorizontalAlignment = HorizontalAlignment.Center;
            date = Ui.Text("", h * 0.2, Theme.SubBrush, FontWeights.Medium);
            date.HorizontalAlignment = HorizontalAlignment.Center;
            var col = Ui.Col(time, Ui.M(date, 0, -1, 0, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            Child = col;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(MonthView.Build(), 300, 318); };
            Tick();
        }

        protected override string MiniTop { get { return DateTime.Now.ToString("HH", Br); } }
        protected override string MiniText { get { return DateTime.Now.ToString("mm", Br); } }

        public override void Tick()
        {
            var n = DateTime.Now;
            time.Text = n.ToString("H:mm", Br);
            string d = n.ToString("ddd., d 'de' MMM.", Br);
            date.Text = d.Replace("..", ".");
        }
    }

    // ------------------------------------------------------------------ Semana (D S T Q Q S S)
    public class WeekWidget : DockWidget
    {
        readonly Grid grid;
        int lastDay = -1;
        public WeekWidget(double h) : base("week", h * 4.6, h)
        {
            grid = new Grid();
            grid.Margin = new Thickness(6, 5, 6, 5);
            for (int i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            Child = grid;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(MonthView.Build(), 300, 318); };
            Tick();
        }

        protected override string MiniText { get { return DateTime.Today.ToString("ddd", Br).TrimEnd('.') + " " + DateTime.Today.Day; } }

        public override void Tick()
        {
            var today = DateTime.Today;
            if (today.Day == lastDay) return;
            lastDay = today.Day;
            grid.Children.Clear();
            var start = today.AddDays(-(int)today.DayOfWeek);
            string letters = "DSTQQSS";
            for (int i = 0; i < 7; i++)
            {
                var d = start.AddDays(i);
                bool isToday = d == today;
                var cell = new Border();
                cell.CornerRadius = new CornerRadius(H * 0.2);
                cell.Margin = new Thickness(1.5, 0, 1.5, 0);
                if (isToday) cell.Background = Theme.AccentBrush;
                var l = Ui.Text(letters[i].ToString(), H * 0.19, isToday ? Theme.TextBrush : Theme.WeakBrush, FontWeights.SemiBold);
                l.HorizontalAlignment = HorizontalAlignment.Center;
                var n = Ui.Display(d.Day.ToString(), H * 0.3, Theme.TextBrush, FontWeights.SemiBold);
                n.HorizontalAlignment = HorizontalAlignment.Center;
                var col = Ui.Col(l, n);
                col.VerticalAlignment = VerticalAlignment.Center;
                cell.Child = col;
                Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }
        }
    }

    // ------------------------------------------------------------------ Calendario do mes (popup)
    public static class MonthView
    {
        public static FrameworkElement Build()
        {
            var br = new CultureInfo("pt-BR");
            var today = DateTime.Today;
            var first = new DateTime(today.Year, today.Month, 1);
            var root = new StackPanel();
            root.Margin = new Thickness(18, 16, 18, 16);
            string title = first.ToString("MMMM 'de' yyyy", br);
            title = char.ToUpper(title[0]) + title.Substring(1);
            root.Children.Add(Ui.M(Ui.Display(title, 17, Theme.TextBrush, FontWeights.SemiBold), 2, 0, 0, 12));
            var g = new UniformGrid { Columns = 7 };
            foreach (var c in new[] { "D", "S", "T", "Q", "Q", "S", "S" })
            {
                var t = Ui.Text(c, 11, Theme.WeakBrush, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Margin = new Thickness(0, 0, 0, 6);
                g.Children.Add(t);
            }
            int offset = (int)first.DayOfWeek;
            for (int i = 0; i < offset; i++) g.Children.Add(new Border());
            int days = DateTime.DaysInMonth(today.Year, today.Month);
            for (int d = 1; d <= days; d++)
            {
                bool isToday = d == today.Day;
                var cell = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(1) };
                if (isToday) cell.Background = Theme.AccentBrush;
                var t = Ui.Text(d.ToString(), 13, isToday ? Theme.TextBrush : (d < today.Day ? Theme.WeakBrush : Theme.TextBrush), isToday ? FontWeights.Bold : FontWeights.Medium);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                cell.Child = t;
                g.Children.Add(cell);
            }
            root.Children.Add(g);
            return root;
        }
    }

    // ------------------------------------------------------------------ Lembrete recorrente (copo d'agua que esvazia)
    public class ReminderWidget : DockWidget
    {
        public static DateTime NextDue = DateTime.Now.AddMinutes(30);
        public static event Action<Reminder> Fired;
        static bool firedOnce;
        readonly Path water;
        readonly TextBlock big, small;
        readonly Canvas fillLayer;
        double phase;

        public static Reminder Active
        {
            get { return Config.S.Reminders.FirstOrDefault(r => r.Enabled); }
        }

        public ReminderWidget(double h) : base("reminder", h * 3.4, h)
        {
            var root = new Grid();
            fillLayer = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
            water = new Path();
            var g = new LinearGradientBrush(Theme.C(Theme.AccentLightRgb, 235), Theme.C(Theme.AccentRgb, 235), 90);
            water.Fill = g;
            fillLayer.Children.Add(water);
            root.Children.Add(fillLayer);

            big = Ui.Display("", h * 0.36, Theme.TextBrush, FontWeights.Bold);
            small = Ui.Text("", h * 0.19, Theme.B(0xFFFFFF, 200), FontWeights.Medium);
            var col = Ui.Col(big, small);
            col.VerticalAlignment = VerticalAlignment.Center;
            col.Margin = new Thickness(h * 0.24, 0, 0, 0);
            root.Children.Add(col);

            var plus = Ui.Button(Ui.Glyph("\uE710", h * 0.24, Theme.TextBrush), h * 0.27, Theme.B(0xFFFFFF, 40), Theme.B(0xFFFFFF, 70), delegate { ShowPopup(Options(), 300, 250); });
            plus.Width = plus.Height = h * 0.54;
            plus.HorizontalAlignment = HorizontalAlignment.Right;
            plus.VerticalAlignment = VerticalAlignment.Center;
            plus.Margin = new Thickness(0, 0, h * 0.2, 0);
            root.Children.Add(plus);
            Child = root;

            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Done(); };
            SizeChanged += delegate { Draw(); };
            if (NextDue < DateTime.Now) Reset();
            Tick();
        }

        public static void Reset()
        {
            var r = Active;
            NextDue = DateTime.Now.AddMinutes(r == null ? 30 : r.Minutes);
            firedOnce = false;
        }

        public static void Done() { Reset(); }
        public static void Snooze(int min) { NextDue = DateTime.Now.AddMinutes(min); firedOnce = false; }

        public override bool Wanted { get { return Active != null; } }
        protected override string MiniText { get { return big.Text; } }

        public override void Tick()
        {
            var r = Active;
            if (r == null) { big.Text = "0"; small.Text = "Sem lembretes"; return; }
            var left = NextDue - DateTime.Now;
            if (left.TotalSeconds <= 0)
            {
                big.Text = "Agora";
                small.Text = r.Label;
                if (!firedOnce) { firedOnce = true; var f = Fired; if (f != null) f(r); }
            }
            else
            {
                int min = (int)Math.Ceiling(left.TotalMinutes);
                big.Text = min + " min";
                small.Text = r.Label + " · a cada " + r.Minutes;
            }
            phase += 0.6;
            Draw();
        }

        void Draw()
        {
            var r = Active;
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double frac = 0;
            if (r != null)
            {
                double total = r.Minutes * 60.0;
                frac = Math.Max(0, Math.Min(1, (NextDue - DateTime.Now).TotalSeconds / total));
            }
            double level = h - frac * h;
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                c.BeginFigure(new Point(0, h), true, true);
                double amp = frac > 0.02 && frac < 0.98 ? 2.6 : 0;
                for (double x = 0; x <= w; x += 4)
                    c.LineTo(new Point(x, level + Math.Sin(x / 14.0 + phase) * amp), true, true);
                c.LineTo(new Point(w, h), true, false);
            }
            geo.Freeze();
            water.Data = geo;
        }

        FrameworkElement Options()
        {
            var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
            root.Children.Add(Ui.M(Ui.Display("Lembretes", 16, Theme.TextBrush, FontWeights.SemiBold), 2, 0, 0, 10));
            foreach (var rem in Config.S.Reminders)
            {
                var r = rem;
                var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var sub = Ui.Text("a cada " + r.Minutes + " min", 11, Theme.SubBrush, FontWeights.Normal);
                var name = Ui.Col(Ui.Text(r.Label, 13, Theme.TextBrush, FontWeights.Medium), sub);
                row.Children.Add(name);
                var minus = Ui.Button(Ui.Glyph("\uE738", 11, Theme.TextBrush), 12, Theme.B(0xFFFFFF, 22), Theme.B(0xFFFFFF, 44),
                    delegate { r.Minutes = Math.Max(5, r.Minutes - 5); sub.Text = "a cada " + r.Minutes + " min"; Config.Save(); Reset(); });
                var plusB = Ui.Button(Ui.Glyph("\uE710", 11, Theme.TextBrush), 12, Theme.B(0xFFFFFF, 22), Theme.B(0xFFFFFF, 44),
                    delegate { r.Minutes = Math.Min(240, r.Minutes + 5); sub.Text = "a cada " + r.Minutes + " min"; Config.Save(); Reset(); });
                minus.Width = minus.Height = plusB.Width = plusB.Height = 24;
                var steps = Ui.Row(minus, Ui.M(plusB, 6, 0, 12, 0));
                steps.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(steps, 1);
                row.Children.Add(steps);
                var tg = Ui.Toggle(r.Enabled, delegate(bool on) { r.Enabled = on; Config.Save(); Reset(); Tick(); });
                tg.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(tg, 2);
                row.Children.Add(tg);
                root.Children.Add(row);
            }
            return root;
        }
    }

    // ------------------------------------------------------------------ Tocando agora
    public class MediaWidget : DockWidget
    {
        readonly Border art;
        readonly TextBlock title, artist, playGlyph;
        public MediaWidget(double h) : base("media", h * 4.2, h)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            art = new Border { Width = h - 12, Height = h - 12, CornerRadius = new CornerRadius(h * 0.18), Margin = new Thickness(6, 0, 8, 0), Background = Theme.B(0xFFFFFF, 30) };
            g.Children.Add(art);
            title = Ui.Text("", h * 0.24, Theme.TextBrush, FontWeights.SemiBold);
            artist = Ui.Text("", h * 0.2, Theme.SubBrush, FontWeights.Medium);
            var col = Ui.Col(title, artist);
            col.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            playGlyph = Ui.Glyph("\uE768", h * 0.3, Theme.TextBrush);
            var btn = Ui.Button(playGlyph, h * 0.3, Brushes.Transparent, Theme.B(0xFFFFFF, 30), delegate { Media.PlayPause(); });
            btn.Width = btn.Height = h * 0.62;
            btn.Margin = new Thickness(4, 0, 8, 0);
            btn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(btn, 2);
            g.Children.Add(btn);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Island.Instance.Expand(true); };
            Media.Changed += Update;
            Update();
        }

        public override bool Wanted { get { return Media.Current != null; } }

        // em pe: so a capa, ocupando o quadrado
        Border miniArt;
        public override void Compact()
        {
            Width = H;
            Child = miniArt = new Border();
            Update();
        }

        void Update()
        {
            var m = Media.Current;
            if (m == null) return;
            title.Text = m.Title;
            artist.Text = m.Artist;
            playGlyph.Text = m.Playing ? "\uE769" : "\uE768";
            if (m.Art != null) art.Background = new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill };
            else art.Background = Theme.B(0xFFFFFF, 30);
            if (miniArt == null) return;
            miniArt.Background = m.Art != null ? art.Background : Brushes.Transparent;
            miniArt.Child = m.Art != null ? null : Ui.VCenter(Ui.Glyph(Glyph(Id), H * 0.4, Theme.AccentLightBrush));
            if (miniArt.Child != null) ((FrameworkElement)miniArt.Child).HorizontalAlignment = HorizontalAlignment.Center;
        }
    }

    // ------------------------------------------------------------------ Servidores locais (dev)
    public class DevServer { public int Port; public uint Pid; public string Proc; }

    public class DevWidget : DockWidget
    {
        readonly TextBlock big, small;
        List<DevServer> servers = new List<DevServer>();
        int tick;

        static readonly HashSet<string> devProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node", "deno", "bun", "python", "pythonw", "py", "uvicorn", "gunicorn", "dotnet", "java", "javaw", "php", "php-cgi",
            "ruby", "go", "air", "nginx", "httpd", "caddy", "postgres", "mysqld", "mariadbd", "redis-server", "mongod", "wslrelay",
            "com.docker.backend", "docker", "vpnkit", "ngrok", "dart", "flutter", "hugo", "jekyll", "live-server", "esbuild", "iisexpress"
        };

        public DevWidget(double h) : base("dev", h * 3.3, h)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var ic = Ui.Glyph("\uE943", h * 0.34, Theme.AccentLightBrush);
            ic.Margin = new Thickness(h * 0.24, 0, h * 0.16, 0);
            g.Children.Add(ic);
            big = Ui.Text("", h * 0.25, Theme.TextBrush, FontWeights.SemiBold);
            small = Ui.Text("", h * 0.19, Theme.SubBrush, FontWeights.Medium);
            var col = Ui.Col(big, small);
            col.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(List(), 320, Math.Min(420, 86 + Math.Max(1, servers.Count) * 48)); };
            Scan();
        }

        public override void Tick()
        {
            if (++tick % 4 == 0) Scan();
        }

        protected override string MiniText { get { return servers.Count > 0 ? servers.Count.ToString() : ""; } }

        void Scan()
        {
            servers = Listening();
            if (servers.Count == 0) { big.Text = "Nenhum servidor"; small.Text = "localhost livre"; }
            else
            {
                big.Text = servers.Count == 1 ? "1 servidor" : servers.Count + " servidores";
                small.Text = string.Join(" · ", servers.Take(3).Select(s => ":" + s.Port));
            }
        }

        public static List<DevServer> Listening()
        {
            var res = new List<DevServer>();
            foreach (int af in new[] { 2, 23 })
            {
                int size = 0;
                Native.GetExtendedTcpTable(IntPtr.Zero, ref size, true, af, 3, 0);
                if (size <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    if (Native.GetExtendedTcpTable(buf, ref size, true, af, 3, 0) != 0) continue;
                    int n = Marshal.ReadInt32(buf);
                    IntPtr row = buf + 4;
                    int rowSize = af == 2 ? 24 : 56;
                    for (int i = 0; i < n; i++)
                    {
                        int portOffset = af == 2 ? 8 : 20;
                        int pidOffset = af == 2 ? 20 : 52;
                        int rawPort = Marshal.ReadInt32(row + portOffset);
                        int port = ((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF);
                        uint pid = (uint)Marshal.ReadInt32(row + pidOffset);
                        row += rowSize;
                        if (port < 1024 || res.Any(r => r.Port == port)) continue;
                        string name = null;
                        try { name = Process.GetProcessById((int)pid).ProcessName; } catch { }
                        if (name == null || !devProcs.Contains(name)) continue;
                        res.Add(new DevServer { Port = port, Pid = pid, Proc = name });
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            return res.OrderBy(r => r.Port).ToList();
        }

        FrameworkElement List()
        {
            var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
            root.Children.Add(Ui.M(Ui.Display("Servidores locais", 16, Theme.TextBrush, FontWeights.SemiBold), 2, 0, 0, 10));
            if (servers.Count == 0)
            {
                root.Children.Add(Ui.Text("Nada escutando em localhost. Rode seu npm run dev, dotnet watch, etc.", 12, Theme.SubBrush, FontWeights.Normal));
                ((TextBlock)root.Children[1]).TextWrapping = TextWrapping.Wrap;
            }
            foreach (var srv in servers)
            {
                var s = srv;
                var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(Ui.Col(Ui.Display(":" + s.Port, 15, Theme.TextBrush, FontWeights.SemiBold), Ui.Text(s.Proc + " · PID " + s.Pid, 11, Theme.SubBrush, FontWeights.Normal)));
                var open = Ui.Button(Ui.M(Ui.Text("Abrir", 12, Theme.TextBrush, FontWeights.SemiBold), 12, 5, 12, 6), 13, Theme.AccentBrush, Theme.AccentLightBrush, delegate { AppIndex.Open("http://localhost:" + s.Port, null); GlassPopup.CloseAll(); });
                var kill = Ui.Button(Ui.M(Ui.Text("Encerrar", 12, Theme.TextBrush, FontWeights.Medium), 12, 5, 12, 6), 13, Theme.B(0xFFFFFF, 22), Theme.B(0xF0566A, 120), delegate
                {
                    try { Process.GetProcessById((int)s.Pid).Kill(); } catch { }
                    GlassPopup.CloseAll();
                    Scan();
                });
                var btns = Ui.Row(open, Ui.M(kill, 6, 0, 0, 0));
                btns.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(btns, 1);
                row.Children.Add(btns);
                root.Children.Add(row);
            }
            return root;
        }
    }

    // ------------------------------------------------------------------ Desempenho (CPU/RAM)
    public class SystemWidget : DockWidget
    {
        readonly Border cpuBar, ramBar;
        readonly TextBlock cpuText, ramText;
        long lastIdle, lastTotal;
        public SystemWidget(double h) : base("system", h * 2.9, h)
        {
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(h * 0.22, 0, h * 0.22, 0) };
            cpuText = Ui.Text("CPU", h * 0.18, Theme.SubBrush, FontWeights.SemiBold);
            ramText = Ui.Text("RAM", h * 0.18, Theme.SubBrush, FontWeights.SemiBold);
            cpuBar = Bar(h); ramBar = Bar(h);
            col.Children.Add(cpuText); col.Children.Add(Track(cpuBar, h));
            col.Children.Add(Ui.M(ramText, 0, 3, 0, 0)); col.Children.Add(Track(ramBar, h));
            Child = col;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; AppIndex.Open("taskmgr.exe", null); };
            Tick();
        }

        protected override string MiniText { get { return cpuText.Text.Replace("CPU ", "").Replace("CPU", ""); } }

        static Border Bar(double h) { return new Border { Height = h * 0.09, CornerRadius = new CornerRadius(2), Background = Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; }
        static Border Track(Border bar, double h) { return new Border { Height = h * 0.09, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 30), Child = bar, Margin = new Thickness(0, 2, 0, 0) }; }

        public override void Tick()
        {
            long idle, kernel, user;
            if (Native.GetSystemTimes(out idle, out kernel, out user))
            {
                long total = kernel + user;
                double cpu = lastTotal == 0 ? 0 : 1.0 - (double)(idle - lastIdle) / Math.Max(1, total - lastTotal);
                lastIdle = idle; lastTotal = total;
                cpu = Math.Max(0, Math.Min(1, cpu));
                cpuText.Text = "CPU " + Math.Round(cpu * 100) + "%";
                cpuBar.Width = Math.Max(2, (Width - H * 0.44) * cpu);
            }
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                ramText.Text = "RAM " + m.dwMemoryLoad + "%";
                ramBar.Width = Math.Max(2, (Width - H * 0.44) * m.dwMemoryLoad / 100.0);
            }
        }
    }
}
