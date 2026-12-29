using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Prisma
{
    public class Alarm
    {
        public string Time { get; set; }    // "HH:mm"
        public string Label { get; set; }
        public string Days { get; set; }    // dias da semana, 0 = domingo: "12345"; vazio = toca uma vez so
        public bool Enabled { get; set; }
    }

    // Despertador: criado no painel do Relogio, toca por cima de tudo ate parar.
    public static class Alarms
    {
        public static Alarm Ringing;
        static DateTime last, stopAt, snoozeAt = DateTime.MaxValue;
        static Alarm snoozed;
        static DispatcherTimer timer;
        static SoundPlayer player;
        static AlarmWindow window;

        public static void Start()
        {
            if (App.RenderOnly || timer != null) return;
            last = DateTime.Now;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate { Tick(DateTime.Now); };
            timer.Start();
        }

        public static bool Parse(string s, out int hour, out int minute)
        {
            hour = minute = 0;
            var p = (s ?? "").Split(':');
            return p.Length == 2 && int.TryParse(p[0], out hour) && int.TryParse(p[1], out minute) && hour >= 0 && hour < 24 && minute >= 0 && minute < 60;
        }

        // proxima vez que toca depois de "from"; MaxValue se o horario for invalido
        public static DateTime Next(Alarm a, DateTime from)
        {
            int h, m;
            if (!Parse(a.Time, out h, out m)) return DateTime.MaxValue;
            string days = a.Days ?? "";
            for (int i = 0; i < 8; i++)
            {
                var t = from.Date.AddDays(i).AddHours(h).AddMinutes(m);
                if (t > from && (days.Length == 0 || days.IndexOf((char)('0' + (int)t.DayOfWeek)) >= 0)) return t;
            }
            return DateTime.MaxValue;
        }

        internal static void Tick(DateTime now)
        {
            if (Ringing != null && now > stopAt) Missed();
            if (now < last || (now - last).TotalMinutes > 30) last = now.AddMinutes(-30);   // relogio mudou ou o PC dormiu: so toca o que passou ha pouco
            if (now >= snoozeAt) { var s = snoozed; snoozeAt = DateTime.MaxValue; snoozed = null; Ring(s, now); }
            foreach (var a in Config.S.Alarms.Where(x => x.Enabled).ToList())
            {
                if (Next(a, last) > now) continue;
                if (string.IsNullOrEmpty(a.Days)) { a.Enabled = false; Config.Save(); }
                Ring(a, now);
            }
            last = now;
        }

        static void Ring(Alarm a, DateTime now)
        {
            Silence();
            Ringing = a;
            stopAt = now.AddMinutes(3);
            if (App.RenderOnly) return;
            try
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
                if (File.Exists(f)) { player = new SoundPlayer(f); player.PlayLooping(); }
                else SystemSounds.Exclamation.Play();
            }
            catch (Exception ex) { Log.Write("alarme: " + ex.Message); }
            window = new AlarmWindow(a);
            window.Show();
        }

        static void Silence()
        {
            Ringing = null;
            if (player != null) { try { player.Stop(); player.Dispose(); } catch { } player = null; }
            if (window != null) { var w = window; window = null; w.Close(); }
        }

        public static void Stop() { Silence(); }

        public static void Snooze(int minutes)
        {
            var a = Ringing;
            Silence();
            snoozed = a;
            snoozeAt = DateTime.Now.AddMinutes(minutes);
        }

        static void Missed()
        {
            var a = Ringing;
            Silence();
            if (Island.Instance != null) Island.Instance.ShowToast("Alarme das " + a.Time, "Tocou por 3 minutos e parou. " + (a.Label ?? ""), "\uEA8F", false, 60, 470, new ToastButton("Ok", true, null));
        }

        public static string DaysText(string days)
        {
            if (string.IsNullOrEmpty(days)) return "uma vez";
            if (days.Length == 7) return "todo dia";
            var set = new string(days.OrderBy(c => c).ToArray());
            if (set == "12345") return "seg a sex";
            if (set == "06") return "fim de semana";
            var names = new[] { "dom", "seg", "ter", "qua", "qui", "sex", "sáb" };
            return string.Join(", ", set.Select(c => names[c - '0']).ToArray());
        }
    }

    // cartao no centro da tela: funciona com a Ilha desligada, o Dock escondido ou um app em tela cheia
    class AlarmWindow : Window
    {
        public AlarmWindow(Alarm a)
        {
            const double PW = 340, PH = 216;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            Title = "Prisma Alarme"; FontFamily = Theme.Font; UseLayoutRounding = true;
            Width = PW + 60; Height = PH + 60;
            RECT work;
            var mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = (mon.Left + mon.Width / 2.0) / s - Width / 2;
            Top = (mon.Top + mon.Height * 0.36) / s - Height / 2;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
                WindowTracker.Own.Add(h);
            };
            var bell = Ui.Glyph("\uEA8F", 22, Theme.AccentLightBrush);
            var time = Ui.Display(a.Time, 58, Theme.TextBrush, FontWeights.SemiBold);
            var label = Ui.Text(string.IsNullOrWhiteSpace(a.Label) ? "Alarme" : a.Label, 14, Theme.SubBrush, FontWeights.Medium);
            var snooze = WPop.Btn("Soneca de 5 min", false, delegate { Alarms.Snooze(5); });
            var stop = WPop.Btn("Parar", true, Alarms.Stop);
            stop.Margin = new Thickness(0);
            var btns = Ui.Row(snooze, stop);
            btns.Margin = new Thickness(0, 16, 0, 0);
            var col = Ui.Col(bell, Ui.M(time, 0, 2, 0, 0), label, btns);
            foreach (FrameworkElement e in col.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
            col.VerticalAlignment = VerticalAlignment.Center;
            var shot = Glass.Snapshot((int)((Left + 30) * s), (int)((Top + 30) * s), (int)(PW * s), (int)(PH * s));
            var panel = GlassPanel.Build(shot, 26, Theme.C(0x0E0D14, 190), col);
            Content = new Border { Child = panel, Margin = new Thickness(30), Effect = Ui.Shadow(34, 10, 0.55), CornerRadius = new CornerRadius(26) };
            bell.RenderTransformOrigin = new Point(0.5, 0.1);
            var rot = new RotateTransform();
            bell.RenderTransform = rot;
            var swing = new System.Windows.Media.Animation.DoubleAnimation(-16, 16, TimeSpan.FromMilliseconds(170)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(swing, 30);
            rot.BeginAnimation(RotateTransform.AngleProperty, swing);
        }
    }

    // ------------------------------------------------------------------ painel do Relogio e da Semana: mes, agenda do dia e alarmes
    public class ClockPanel : Grid
    {
        public const double W = 330, H = 548;
        static readonly CultureInfo Br = new CultureInfo("pt-BR");
        DateTime month, day;
        readonly Action refresh;

        public ClockPanel()
        {
            day = DateTime.Today;
            month = new DateTime(day.Year, day.Month, 1);
            refresh = delegate { if (onMain) Main(); };
            Loaded += delegate { Agenda.Updated += refresh; Agenda.Refresh(false); };
            Unloaded += delegate { Agenda.Updated -= refresh; };
            Main();
        }

        bool onMain;

        static string Cap(string s) { return s.Length == 0 ? s : char.ToUpper(s[0], Br) + s.Substring(1); }

        static Border IconBtn(string glyph, string tip, Action click)
        {
            var b = Ui.Button(Ui.Glyph(glyph, 11, Theme.TextBrush), 13, Theme.B(0xFFFFFF, 16), Theme.B(0xFFFFFF, 44), click);
            b.Width = b.Height = 26; b.ToolTip = tip; b.Margin = new Thickness(6, 0, 0, 0);
            return b;
        }

        static Border Link(string text, Action click)
        {
            return Ui.Button(Ui.M(Ui.Text(text, 11.5, Theme.AccentLightBrush, FontWeights.SemiBold), 7, 3, 7, 4), 8, Brushes.Transparent, Theme.B(0xFFFFFF, 24), click);
        }

        static Grid Head(string caps, params Border[] right)
        {
            var g = new Grid { Margin = new Thickness(2, 10, 0, 4), Height = 24 };
            g.Children.Add(Ui.VCenter(Ui.Text(caps, 10.5, Theme.WeakBrush, FontWeights.Bold)));
            var r = Ui.Row(right);
            r.HorizontalAlignment = HorizontalAlignment.Right;
            g.Children.Add(r);
            return g;
        }

        static Border Rule() { return new Border { Height = 1, Background = Theme.B(0xFFFFFF, 20), Margin = new Thickness(0, 8, 0, 0) }; }

        void Show(StackPanel root, bool main) { onMain = main; Popups.Form = !main && IsLoaded; Popups.Pinned = false; Children.Clear(); Children.Add(root); }

        void Main()
        {
            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 10) };
            var head = new Grid { Margin = new Thickness(2, 0, 0, 8) };
            head.Children.Add(Ui.VCenter(Ui.Display(Cap(month.ToString("MMMM 'de' yyyy", Br)), 16, Theme.TextBrush, FontWeights.SemiBold)));
            var nav = Ui.Row(IconBtn("\uE76B", "Mês anterior", delegate { Go(-1); }), IconBtn("\uE76C", "Próximo mês", delegate { Go(1); }));
            nav.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(nav);
            root.Children.Add(head);

            var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7 };
            foreach (var c in new[] { "D", "S", "T", "Q", "Q", "S", "S" })
            {
                var t = Ui.Text(c, 11, Theme.WeakBrush, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 0, 0, 4);
                g.Children.Add(t);
            }
            var first = month.AddDays(-(int)month.DayOfWeek);
            var items = Agenda.Between(first, first.AddDays(42));
            for (int i = 0; i < 42; i++)
            {
                var d = first.AddDays(i);
                bool today = d == DateTime.Today, sel = d == day, other = d.Month != month.Month;
                var cell = new Border { Width = 31, Height = 31, CornerRadius = new CornerRadius(15.5), Cursor = Cursors.Hand, Background = today ? Theme.AccentBrush : sel ? Theme.B(0xFFFFFF, 34) : Brushes.Transparent, BorderThickness = new Thickness(1.5), BorderBrush = sel && today ? Theme.TextBrush : Brushes.Transparent };
                var n = Ui.Text(d.Day.ToString(), 12.5, today ? Theme.TextBrush : other ? Theme.B(0xFFFFFF, 60) : Theme.TextBrush, today ? FontWeights.Bold : FontWeights.Medium);
                n.HorizontalAlignment = HorizontalAlignment.Center; n.VerticalAlignment = VerticalAlignment.Center;
                var host = new Grid();
                host.Children.Add(n);
                if (items.Any(x => x.On(d))) host.Children.Add(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = today ? Theme.TextBrush : Theme.AccentLightBrush, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) });
                cell.Child = host;
                cell.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; day = d; if (other) month = new DateTime(d.Year, d.Month, 1); Main(); };
                g.Children.Add(cell);
            }
            root.Children.Add(g);

            // agenda do dia
            root.Children.Add(Rule());
            string when = day == DateTime.Today ? "HOJE" : day.ToString("ddd, d 'de' MMM", Br).Replace(".", "").ToUpper(Br);
            root.Children.Add(Head(when, Link("Novo evento", NewEvent), Link(Agenda.Connected ? "Agendas" : "Conectar", delegate { Connect(null); })));
            var list = new StackPanel();
            if (!Agenda.Connected) list.Children.Add(Note("Conecte o Google Agenda para ver seus eventos aqui e ser avisado 10 minutos antes."));
            else
            {
                var of = items.Where(x => x.On(day)).ToList();
                if (of.Count == 0) list.Children.Add(Note(Agenda.Error ?? (Agenda.Loaded ? "Nada marcado." : "Carregando a agenda…")));
                foreach (var it in of)
                {
                    var row = new Grid { Margin = new Thickness(2, 3, 2, 3), ToolTip = string.IsNullOrEmpty(it.Place) ? null : it.Place };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Children.Add(Ui.Text(it.AllDay ? "dia todo" : it.Start.ToString("HH:mm") + "–" + it.End.ToString("HH:mm"), 12, Theme.AccentLightBrush, FontWeights.SemiBold));
                    var t = Ui.Text(it.Title, 12.5, it.End < DateTime.Now ? Theme.SubBrush : Theme.TextBrush, FontWeights.Medium);
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    Grid.SetColumn(t, 1);
                    row.Children.Add(t);
                    list.Children.Add(row);
                }
            }
            root.Children.Add(new ScrollViewer { Content = list, Height = 72, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });

            // alarmes
            root.Children.Add(Rule());
            root.Children.Add(Head("ALARMES", Link("Novo alarme", delegate { Edit(null); })));
            var al = new StackPanel();
            if (Config.S.Alarms.Count == 0) al.Children.Add(Note("Nenhum alarme."));
            foreach (var x in Config.S.Alarms.OrderBy(q => q.Time).ToList())
            {
                var a = x;
                var row = new Grid { Height = 40 };
                var text = Ui.Row(Ui.VCenter(Ui.Display(a.Time, 19, a.Enabled ? Theme.TextBrush : Theme.WeakBrush, FontWeights.SemiBold)),
                    Ui.M(Ui.VCenter(Ui.Text((string.IsNullOrWhiteSpace(a.Label) ? "" : a.Label + " · ") + Alarms.DaysText(a.Days), 12, Theme.SubBrush, FontWeights.Medium)), 10, 0, 0, 0));
                var open = Ui.Button(Ui.M(text, 4, 0, 4, 0), 10, Brushes.Transparent, Theme.B(0xFFFFFF, 18), delegate { Edit(a); });
                open.Margin = new Thickness(-2, 1, 54, 1);
                row.Children.Add(open);
                var tg = Ui.Toggle(a.Enabled, delegate(bool on) { a.Enabled = on; Config.Save(); });
                tg.HorizontalAlignment = HorizontalAlignment.Right; tg.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(tg);
                al.Children.Add(row);
            }
            root.Children.Add(new ScrollViewer { Content = al, Height = 82, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            Show(root, true);
        }

        static TextBlock Note(string s)
        {
            var t = Ui.Text(s, 12, Theme.SubBrush, FontWeights.Normal);
            t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; t.Margin = new Thickness(2, 2, 2, 2); t.LineHeight = 17;
            return t;
        }

        void Go(int months)
        {
            month = month.AddMonths(months);
            day = month.Year == DateTime.Today.Year && month.Month == DateTime.Today.Month ? DateTime.Today : month;
            Main();
        }

        void NewEvent()
        {
            var from = day == DateTime.Today ? DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1) : day.AddHours(9);
            const string F = "yyyyMMdd'T'HHmmss";
            GlassPopup.CloseAll();
            AppIndex.Open("https://calendar.google.com/calendar/render?action=TEMPLATE&dates=" + from.ToString(F) + "/" + from.AddHours(1).ToString(F), null);
        }

        // ------------------------------------------------------------ criar/editar alarme
        void Edit(Alarm a)
        {
            int h, m;
            if (a == null || !Alarms.Parse(a.Time, out h, out m)) { var n = DateTime.Now.AddHours(1); h = n.Hour; m = 0; }
            string days = a != null ? a.Days ?? "" : "";
            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            root.Children.Add(Ui.Display(a == null ? "Novo alarme" : "Editar alarme", 16, Theme.TextBrush, FontWeights.SemiBold));

            var hour = Ui.Display(h.ToString("00"), 50, Theme.TextBrush, FontWeights.SemiBold);
            var minute = Ui.Display(m.ToString("00"), 50, Theme.TextBrush, FontWeights.SemiBold);
            Action<int> sh = d => { h = (h + d + 24) % 24; hour.Text = h.ToString("00"); };
            Action<int> sm = d => { m = (m + d + 60) % 60; minute.Text = m.ToString("00"); };
            var clock = Ui.Row(Wheel(hour, 1, sh), Ui.M(Ui.VCenter(Ui.Display(":", 44, Theme.SubBrush, FontWeights.SemiBold)), 8, 0, 8, 8), Wheel(minute, 5, sm));
            clock.HorizontalAlignment = HorizontalAlignment.Center;
            clock.Margin = new Thickness(0, 14, 0, 0);
            root.Children.Add(clock);
            var tip = Ui.Text("A rodinha do mouse muda de 1 em 1 minuto", 11, Theme.WeakBrush, FontWeights.Medium);
            tip.HorizontalAlignment = HorizontalAlignment.Center; tip.Margin = new Thickness(0, 6, 0, 0);
            root.Children.Add(tip);

            root.Children.Add(Ui.M(Ui.Text("REPETIR", 10.5, Theme.WeakBrush, FontWeights.Bold), 2, 18, 0, 8));
            var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7 };
            var repeat = Ui.Text(Cap(Alarms.DaysText(days)), 12, Theme.SubBrush, FontWeights.Medium);
            for (int i = 0; i < 7; i++)
            {
                char c = (char)('0' + i);
                var dot = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Cursor = Cursors.Hand };
                var l = Ui.Text("DSTQQSS"[i].ToString(), 12.5, Theme.TextBrush, FontWeights.SemiBold);
                l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Center;
                dot.Child = l;
                Action paint = delegate { dot.Background = days.IndexOf(c) >= 0 ? Theme.AccentBrush : Theme.B(0xFFFFFF, 18); };
                paint();
                dot.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    days = days.IndexOf(c) >= 0 ? days.Replace(c.ToString(), "") : new string((days + c).OrderBy(x => x).ToArray());
                    paint(); repeat.Text = Cap(Alarms.DaysText(days));
                };
                row.Children.Add(dot);
            }
            root.Children.Add(row);
            root.Children.Add(Ui.M(repeat, 2, 8, 0, 0));

            root.Children.Add(Ui.M(Ui.Text("NOME", 10.5, Theme.WeakBrush, FontWeights.Bold), 2, 18, 0, 8));
            TextBox box;
            root.Children.Add(GlassPopup.Field(a != null ? a.Label ?? "" : "", "ex.: Reunião", null, out box));

            var save = WPop.Btn("Salvar", true, delegate
            {
                if (a == null) { a = new Alarm(); Config.S.Alarms.Add(a); }
                a.Time = h.ToString("00") + ":" + m.ToString("00"); a.Days = days; a.Label = box.Text.Trim(); a.Enabled = true;
                Config.Save();
                Main();
            });
            var bs = new List<Border> { save, WPop.Btn("Cancelar", false, Main) };
            if (a != null) bs.Add(WPop.Btn("Excluir", false, delegate { Config.S.Alarms.Remove(a); Config.Save(); Main(); }));
            root.Children.Add(Ui.M((FrameworkElement)WPop.Buttons(bs.ToArray()), 0, 20, 0, 0));
            Show(root, false);
        }

        static FrameworkElement Wheel(TextBlock number, int step, Action<int> change)
        {
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var up = Ui.Button(Ui.Glyph("\uE70E", 12, Theme.TextBrush), 10, Theme.B(0xFFFFFF, 16), Theme.B(0xFFFFFF, 44), delegate { change(step); });
            var down = Ui.Button(Ui.Glyph("\uE70D", 12, Theme.TextBrush), 10, Theme.B(0xFFFFFF, 16), Theme.B(0xFFFFFF, 44), delegate { change(-step); });
            up.Width = down.Width = 76; up.Height = down.Height = 26;
            var col = Ui.Col(up, number, down);
            col.Background = Brushes.Transparent; col.Width = 80;
            col.MouseWheel += delegate(object s, MouseWheelEventArgs e) { e.Handled = true; change(e.Delta > 0 ? 1 : -1); };
            return col;
        }

        // ------------------------------------------------------------ Google Agenda pelo endereco iCal secreto
        void Connect(string error)
        {
            var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            root.Children.Add(Ui.Display("Google Agenda", 16, Theme.TextBrush, FontWeights.SemiBold));
            int n = 1;
            foreach (var step in new[]
            {
                "Abra as configurações do Google Agenda no computador.",
                "Na lista à esquerda, clique na sua agenda e desça até “Integrar agenda”.",
                "Copie o “Endereço secreto no formato iCal” e cole aqui."
            })
            {
                var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(Ui.Text((n++) + ".", 12.5, Theme.AccentLightBrush, FontWeights.Bold));
                var t = Note(step); t.Margin = new Thickness(0); t.Foreground = Theme.TextBrush;
                Grid.SetColumn(t, 1);
                g.Children.Add(t);
                root.Children.Add(g);
            }
            var open = Link("Abrir as configurações", delegate { AppIndex.Open("https://calendar.google.com/calendar/u/0/r/settings", null); });
            open.HorizontalAlignment = HorizontalAlignment.Left; open.Margin = new Thickness(17, 8, 0, 14);
            root.Children.Add(open);
            TextBox box;
            Action add = null;
            root.Children.Add(GlassPopup.Field("", "https://calendar.google.com/…/basic.ics", delegate { add(); }, out box));
            var msg = Note(error ?? "Quem tem esse endereço lê sua agenda: ele fica cifrado neste PC e só é usado para falar com o Google. Outras agendas com link iCal também funcionam.");
            if (error != null) msg.Foreground = Theme.B(Theme.Danger);
            msg.Margin = new Thickness(2, 10, 2, 0);
            root.Children.Add(msg);
            bool busy = false;
            add = delegate
            {
                if (busy) return;
                busy = true;
                msg.Text = "Conectando…"; msg.Foreground = Theme.SubBrush;
                Agenda.Add(box.Text, delegate(string err) { busy = false; if (err != null) { msg.Text = err; msg.Foreground = Theme.B(Theme.Danger); } else Main(); });
            };
            root.Children.Add(WPop.Buttons(WPop.Btn("Conectar", true, delegate { add(); }), WPop.Btn("Voltar", false, Main), WPop.Btn("Fechar", false, GlassPopup.CloseAll)));
            if (Agenda.Connected)
            {
                root.Children.Add(Ui.M(Ui.Text("CONECTADAS", 10.5, Theme.WeakBrush, FontWeights.Bold), 2, 18, 0, 4));
                var names = Agenda.Names();
                for (int i = 0; i < names.Count; i++)
                {
                    int at = i;
                    var row = new Grid { Height = 30 };
                    row.Children.Add(Ui.M(Ui.VCenter(Ui.Text(names[i], 12.5, Theme.TextBrush, FontWeights.Medium)), 2, 0, 80, 0));
                    var rm = Link("Remover", delegate { Agenda.Remove(at); Connect(null); });
                    rm.HorizontalAlignment = HorizontalAlignment.Right; rm.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(rm);
                    root.Children.Add(row);
                }
            }
            Show(root, false);
            Popups.Pinned = IsLoaded;
        }
    }
}
