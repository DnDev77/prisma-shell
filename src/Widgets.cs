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
            MouseEnter += delegate { if (!calling) Background = Theme.B(0xFFFFFF, 26); };
            MouseLeave += delegate { if (!calling) Background = Theme.B(0xFFFFFF, 16); };
        }

        // ---- chamar atencao (lembrete, timer, alarme): pisca ate a pessoa clicar, e o Dock escondido aparece
        bool calling, blinking;
        protected void Call(bool on, uint rgb)
        {
            if (on && !calling) DockWindow.CallAttention();
            bool run = on && DockWindow.OnScreen(this);   // escondido nao gasta CPU animando
            if (on == calling && run == blinking) return;
            calling = on; blinking = run;
            if (!on)
            {
                Background = Theme.B(0xFFFFFF, 16);
                BorderBrush = Theme.B(0xFFFFFF, 20);
                return;
            }
            var back = new SolidColorBrush(Theme.C(rgb, 150));
            Background = back;
            BorderBrush = Theme.B(rgb, 255);
            if (!run) return;
            var a = new System.Windows.Media.Animation.ColorAnimation(Theme.C(rgb, 20), Theme.C(rgb, 225), TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(a, 24);
            back.BeginAnimation(SolidColorBrush.ColorProperty, a);
        }

        // itens proprios no menu do botao direito
        public virtual void FillMenu(Action<string, Action> add) { }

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
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; if (Alarms.Ringing != null) { Alarms.Stop(); return; } ShowPopup(new ClockPanel(), ClockPanel.W, ClockPanel.H); };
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
            Call(Alarms.Ringing != null, Theme.AccentRgb);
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
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(new ClockPanel(), ClockPanel.W, ClockPanel.H); };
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

    // ------------------------------------------------------------------ Lembrete recorrente (copo d'agua que esvazia)
    public class ReminderWidget : DockWidget
    {
        public static DateTime NextDue = DateTime.Now.AddMinutes(30);
        public static event Action<Reminder> Fired;
        static bool firedOnce;
        const uint Blue = 0x2BA6E9;
        readonly Path water, deep, crest, bubbles;
        readonly System.Windows.Threading.DispatcherTimer flow;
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
            // agua: onda clara atras, onda da frente que escurece no fundo, fio de luz na superficie e bolhas
            deep = new Path { Fill = Theme.B(0x8FDCFF, 120) };
            water = new Path { Fill = new LinearGradientBrush(Theme.C(0x37B1F0, 240), Theme.C(0x0B4F9E, 250), 90) };
            crest = new Path { Stroke = Theme.B(0xE6F8FF, 215), StrokeThickness = 1.2 };
            bubbles = new Path { Fill = Theme.B(0xFFFFFF, 70), Stroke = Theme.B(0xFFFFFF, 110), StrokeThickness = 0.6 };
            foreach (var p in new[] { deep, water, bubbles, crest }) fillLayer.Children.Add(p);
            flow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            flow.Tick += delegate { if (!Flowing) { flow.Stop(); return; } phase += 0.11; Draw(); };
            MouseEnter += delegate { flow.Start(); };
            Unloaded += delegate { flow.Stop(); };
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
            if (r == null) { big.Text = "0"; small.Text = "Sem lembretes"; Call(false, Blue); return; }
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
            Call(left.TotalSeconds <= 0, Blue);
            if (Flowing) flow.Start(); else { phase += 0.6; Draw(); }
        }

        // a agua se mexe com o mouse em cima, ou enquanto um Dock que se esconde estiver na tela (sempre visivel gastaria CPU a toa)
        bool Flowing { get { return DockWindow.OnScreen(this) && (IsMouseOver || Config.S.AutoHide); } }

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
            double level = h - frac * h, calm = frac > 0.02 && frac < 0.98 ? 1 : 0;
            Func<double, double> front = x => level + (Math.Sin(x / 17.0 + phase) * 2.1 + Math.Sin(x / 7.0 - phase * 1.6) * 0.7) * calm;
            Func<double, double> back = x => level - 1.2 * calm + Math.Sin(x / 21.0 - phase * 0.8 + 2) * 2.7 * calm;
            deep.Data = Wave(back, w, h, true);
            water.Data = Wave(front, w, h, true);
            crest.Data = calm > 0 ? Wave(front, w, h, false) : null;
            var g = new GeometryGroup();
            for (int i = 0; i < 6; i++)
            {
                double rise = (phase * (0.035 + i * 0.006) + i * 0.37) % 1, size = 0.8 + (i % 3) * 0.6;
                double x = w * ((0.13 + i * 0.171) % 1) + Math.Sin(phase * 0.9 + i) * 1.6, y = h - rise * (h - level);
                if (y - size > front(x) + 1.5) g.Children.Add(new EllipseGeometry(new Point(x, y), size, size));
            }
            g.Freeze();
            bubbles.Data = g;
        }

        static Geometry Wave(Func<double, double> y, double w, double h, bool filled)
        {
            var geo = new StreamGeometry();
            using (var c = geo.Open())
            {
                c.BeginFigure(new Point(0, filled ? h : y(0)), filled, filled);
                for (double x = 0; x < w + 3; x += 3) c.LineTo(new Point(x, y(x)), true, true);
                if (filled) c.LineTo(new Point(w + 3, h), true, false);
            }
            geo.Freeze();
            return geo;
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
        readonly TextBlock title, artist, playGlyph, muteGlyph;
        public MediaWidget(double h) : base("media", h * 5.7, h)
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
            playGlyph = Ui.Glyph("\uE768", h * 0.29, Theme.TextBrush);
            muteGlyph = Ui.Glyph("\uE767", h * 0.24, Theme.TextBrush);
            var btns = Ui.Row(
                Btn(Ui.Glyph("\uE892", h * 0.23, Theme.TextBrush), "Anterior", Media.Previous),
                Btn(playGlyph, "Tocar ou pausar", Media.PlayPause),
                Btn(Ui.Glyph("\uE893", h * 0.23, Theme.TextBrush), "Próxima", Media.Next),
                Btn(muteGlyph, "Silenciar o player", Mute));
            btns.Margin = new Thickness(4, 0, 6, 0);
            btns.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(btns, 2);
            g.Children.Add(btns);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Media.OpenPlayer(); };
            // o Dock recria os widgets a cada mudanca: sem soltar o evento, os antigos continuariam trabalhando
            Loaded += delegate { Media.Changed -= Update; Media.Changed += Update; Update(); };
            Unloaded += delegate { Media.Changed -= Update; };
            Update();
        }

        Border Btn(TextBlock glyph, string tip, Action click)
        {
            var b = Ui.Button(glyph, H * 0.25, Brushes.Transparent, Theme.B(0xFFFFFF, 34), click);
            b.Width = b.Height = H * 0.5;
            b.ToolTip = tip;
            return b;
        }

        void Mute() { Media.ToggleMute(); muteGlyph.Text = Media.Muted ? "\uE74F" : "\uE767"; }

        public override void FillMenu(Action<string, Action> add)
        {
            add(Media.Current != null && Media.Current.Playing ? "Pausar" : "Tocar", Media.PlayPause);
            add("Próxima", Media.Next);
            add("Anterior", Media.Previous);
            add(Media.Muted ? "Ativar o som" : "Silenciar", Mute);
            add("Abrir o player", Media.OpenPlayer);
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
            muteGlyph.Text = Media.Muted ? "\uE74F" : "\uE767";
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

        // so aparece quando ha um servidor rodando: quem nao programa nunca ve
        public override bool Wanted { get { return servers.Count > 0; } }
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
