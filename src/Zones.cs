using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Prisma
{
    // Layouts de janela (como os Snap Layouts do Windows 11, que o Windows 10 nao tem):
    // ao arrastar uma janela ate o topo da tela aparece uma pilula com layouts; solte numa area e a janela encaixa.
    // So o arrasto pela barra de titulo conta (redimensionar pela borda nao). Nada roda fora de um arrasto.
    public static class SnapZones
    {
        const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        const uint WM_NCHITTEST = 0x0084;

        // cada area: x, y, largura, altura (fracoes da area de trabalho)
        public static readonly double[][][] Layouts =
        {
            new[] { new[] { 0, 0, .5, 1 }, new[] { .5, 0, .5, 1 } },
            new[] { new[] { 0, 0, 2 / 3.0, 1 }, new[] { 2 / 3.0, 0, 1 / 3.0, 1 } },
            new[] { new[] { 0, 0, 1 / 3.0, 1 }, new[] { 1 / 3.0, 0, 1 / 3.0, 1 }, new[] { 2 / 3.0, 0, 1 / 3.0, 1 } },
            new[] { new[] { 0, 0, .5, .5 }, new[] { .5, 0, .5, .5 }, new[] { 0, .5, .5, .5 }, new[] { .5, .5, .5, .5 } },
            new[] { new[] { 0, 0, .6, 1 }, new[] { .6, 0, .4, .5 }, new[] { .6, .5, .4, .5 } },
            new[] { new[] { 0, 0, .25, 1 }, new[] { .25, 0, .5, 1 }, new[] { .75, 0, .25, 1 } }
        };
        public static readonly string[] Names = { "Metades", "Dois terços", "Terços", "Quartos", "Dev", "Centro" };

        static Native.WinEventDelegate proc;
        static IntPtr hook;
        static IntPtr dragging;
        static DispatcherTimer poll;
        static SnapBar bar;
        static ZoneGhost ghost;
        static int hotL = -1, hotZ = -1;
        static RECT dragWork;

        public static void Start()
        {
            if (hook != IntPtr.Zero) return;
            proc = OnEvent;
            hook = Native.SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
            if (hook == IntPtr.Zero) Log.Write("layouts: SetWinEventHook falhou");
        }

        public static void Stop()
        {
            if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }

        static void OnEvent(IntPtr h, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || hwnd == IntPtr.Zero) return;
            if (evt == EVENT_SYSTEM_MOVESIZESTART) Begin(hwnd);
            else if (evt == EVENT_SYSTEM_MOVESIZEEND) End(hwnd);
        }

        static void Begin(IntPtr hwnd)
        {
            if (!Config.S.SnapZones || Modes.Quiet) return;
            long style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
            if ((style & 0x00040000L) == 0) return;   // sem WS_THICKFRAME: janela de tamanho fixo
            // arrasto pela borda e redimensionar, nao mover
            POINT pt;
            Native.GetCursorPos(out pt);
            IntPtr res;
            IntPtr lp = new IntPtr(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
            if (Native.SendMessageTimeout(hwnd, WM_NCHITTEST, IntPtr.Zero, lp, 2 /* SMTO_ABORTIFHUNG */, 60, out res) != IntPtr.Zero)
            {
                int hit = res.ToInt32();
                if (hit >= 10 && hit <= 17) return;
            }
            dragging = hwnd;
            hotL = hotZ = -1;
            if (poll == null)
            {
                poll = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
                poll.Tick += delegate { Track(); };
            }
            poll.Start();
        }

        static int clearIn;

        static void Track()
        {
            if (dragging == IntPtr.Zero) { poll.Stop(); return; }
            POINT pt;
            Native.GetCursorPos(out pt);
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            Native.GetMonitorInfo(Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST), ref mi);
            double s = App.Scale;
            var mon = mi.rcMonitor;
            int cx = mon.Left + mon.Width / 2;
            bool visible = bar != null && bar.IsVisible;
            bool near;
            if (!visible) near = pt.Y - mon.Top <= 56 * s && Math.Abs(pt.X - cx) <= 360 * s;
            else near = pt.Y <= (bar.Top + bar.ActualHeight) * s + 70 * s && Math.Abs(pt.X - cx) <= (bar.ActualWidth / 2 + 110) * s;
            if (!near)
            {
                HideAll();
                return;
            }
            if (!visible)
            {
                if (Island.Instance != null && Island.Instance.Yield(true, mon)) clearIn = 3;
                if (clearIn-- > 0) return;   // a Ilha saiu da frente agora: espera a tela atualizar
                if (bar == null) bar = new SnapBar();
                bar.ShowAt(mon);
            }
            dragWork = mi.rcWork;
            int l, z;
            bar.HitTest(pt, out l, out z);
            if (l != hotL || z != hotZ)
            {
                hotL = l; hotZ = z;
                bar.Highlight(l, z);
                if (l >= 0)
                {
                    if (ghost == null) ghost = new ZoneGhost();
                    ghost.ShowRect(ZoneRect(dragWork, Layouts[l][z]), dragging);
                }
                else if (ghost != null) ghost.Hide();
            }
        }

        static void End(IntPtr hwnd)
        {
            if (poll != null) poll.Stop();
            IntPtr target = dragging;
            dragging = IntPtr.Zero;
            int l = hotL, z = hotZ;
            RECT work = dragWork;
            HideAll();
            if (target == IntPtr.Zero || target != hwnd || l < 0) return;
            var rect = ZoneRect(work, Layouts[l][z]);
            // deixa o Windows terminar o arrasto (e um eventual Aero Snap) antes de encaixar
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += delegate { t.Stop(); try { Modes.Place(target, rect); } catch (Exception ex) { Log.Write("layouts: " + ex.Message); } };
            t.Start();
        }

        static void HideAll()
        {
            hotL = hotZ = -1;
            clearIn = 0;
            if (Island.Instance != null) Island.Instance.Yield(false, new RECT());
            if (bar != null && bar.IsVisible) bar.Hide();
            if (ghost != null && ghost.IsVisible) ghost.Hide();
        }

        // area em pixels fisicos, com o mesmo respiro de 8 px do Modo Dev
        public static RECT ZoneRect(RECT work, double[] z)
        {
            int gap = (int)Math.Round(8 * App.Scale);
            double w = work.Width - gap, h = work.Height - gap;
            return new RECT
            {
                Left = work.Left + gap + (int)Math.Round(z[0] * w),
                Top = work.Top + gap + (int)Math.Round(z[1] * h),
                Right = work.Left + (int)Math.Round((z[0] + z[2]) * w),
                Bottom = work.Top + (int)Math.Round((z[1] + z[3]) * h)
            };
        }

        // encaixa a janela em primeiro plano (comando da busca)
        public static void PlaceForeground(int layout, int zone)
        {
            IntPtr h = PinTop.LastApp();
            if (h == IntPtr.Zero) return;
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            Native.GetMonitorInfo(Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST), ref mi);
            Modes.Place(h, ZoneRect(mi.rcWork, Layouts[layout][zone]));
            WindowTracker.Activate(h);
        }
    }

    // Pilula de vidro no topo com as miniaturas dos layouts.
    public class SnapBar : Window
    {
        const double CardW = 66, CardH = 42, Gap = 8, Pad = 10;
        readonly List<List<Border>> zones = new List<List<Border>>();
        readonly List<Border> cards = new List<Border>();
        Grid panelHost;
        readonly bool snap;

        public SnapBar() : this(false) { }

        SnapBar(bool forSnap)
        {
            snap = forSnap;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            Title = "Prisma Layouts"; FontFamily = Theme.Font; UseLayoutRounding = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
                WindowTracker.Own.Add(h);
            };
        }

        double PanelW { get { return SnapZones.Layouts.Length * CardW + (SnapZones.Layouts.Length - 1) * Gap + Pad * 2; } }
        double PanelH { get { return CardH + Pad * 2; } }

        FrameworkElement Build(System.Windows.Media.Imaging.BitmapSource shot)
        {
            zones.Clear(); cards.Clear();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Pad) };
            for (int i = 0; i < SnapZones.Layouts.Length; i++)
            {
                var canvas = new Canvas { Width = CardW - 8, Height = CardH - 8 };
                var list = new List<Border>();
                foreach (var z in SnapZones.Layouts[i])
                {
                    double g = 1.5;
                    var b = new Border
                    {
                        Width = Math.Max(2, z[2] * canvas.Width - g * 2), Height = Math.Max(2, z[3] * canvas.Height - g * 2),
                        CornerRadius = new CornerRadius(4), Background = Theme.B(0xFFFFFF, 46), BorderBrush = Theme.B(0xFFFFFF, 30), BorderThickness = new Thickness(1)
                    };
                    Canvas.SetLeft(b, z[0] * canvas.Width + g);
                    Canvas.SetTop(b, z[1] * canvas.Height + g);
                    canvas.Children.Add(b);
                    list.Add(b);
                }
                zones.Add(list);
                var card = new Border { Width = CardW, Height = CardH, CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 12), BorderBrush = Theme.B(0xFFFFFF, 20), BorderThickness = new Thickness(1), Padding = new Thickness(3), Child = canvas, ToolTip = SnapZones.Names[i] };
                if (i > 0) card.Margin = new Thickness(Gap, 0, 0, 0);
                cards.Add(card);
                row.Children.Add(card);
            }
            var panel = GlassPanel.Build(shot, 18, Theme.C(0x0E0D14, 170), row);
            var host = new Grid { Margin = new Thickness(16, 10, 16, 22) };
            host.Children.Add(new Border { Child = panel, Effect = Ui.Shadow(24, 8, 0.45) });
            panelHost = host;
            return host;
        }

        public void ShowAt(RECT mon)
        {
            double s = App.Scale;
            double left = (mon.Left + mon.Width / 2.0) / s - PanelW / 2 - 16;
            double top = mon.Top / s + 2;
            Left = left; Top = top;
            var shot = Glass.Snapshot((int)((left + 16) * s), (int)((top + 10) * s), (int)(PanelW * s), (int)(PanelH * s));
            Content = Build(shot);
            Show();
            panelHost.Opacity = 0;
            var tt = new TranslateTransform(0, -10);
            panelHost.RenderTransform = tt;
            panelHost.BeginAnimation(OpacityProperty, Ui.Anim(1, 140, Ui.EaseOut));
            tt.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(0, 240, Ui.Spring));
        }

        // area sob o cursor (pixels fisicos); fora de qualquer miniatura: -1
        public void HitTest(POINT pt, out int layout, out int zone)
        {
            layout = zone = -1;
            for (int i = 0; i < cards.Count; i++)
            {
                if (!Inside(cards[i], pt, 4)) continue;
                layout = i;
                // dentro do cartao: a area mais proxima do cursor
                double best = double.MaxValue;
                for (int j = 0; j < zones[i].Count; j++)
                {
                    var b = zones[i][j];
                    Point p0 = b.PointToScreen(new Point(0, 0)), p1 = b.PointToScreen(new Point(b.ActualWidth, b.ActualHeight));
                    double dx = pt.X < p0.X ? p0.X - pt.X : (pt.X > p1.X ? pt.X - p1.X : 0);
                    double dy = pt.Y < p0.Y ? p0.Y - pt.Y : (pt.Y > p1.Y ? pt.Y - p1.Y : 0);
                    double d = dx * dx + dy * dy;
                    if (d < best) { best = d; zone = j; }
                }
                return;
            }
        }

        static bool Inside(FrameworkElement e, POINT pt, double slack)
        {
            try
            {
                Point p0 = e.PointToScreen(new Point(-slack, -slack)), p1 = e.PointToScreen(new Point(e.ActualWidth + slack, e.ActualHeight + slack));
                return pt.X >= p0.X && pt.X <= p1.X && pt.Y >= p0.Y && pt.Y <= p1.Y;
            }
            catch { return false; }
        }

        public void Highlight(int layout, int zone)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                bool hotCard = i == layout;
                cards[i].Background = hotCard ? Theme.B(0xFFFFFF, 26) : Theme.B(0xFFFFFF, 12);
                cards[i].BorderBrush = hotCard ? Theme.B(Theme.AccentLightRgb, 150) : Theme.B(0xFFFFFF, 20);
                for (int j = 0; j < zones[i].Count; j++)
                {
                    bool hot = hotCard && j == zone;
                    zones[i][j].Background = hot ? Theme.AccentBrush : Theme.B(0xFFFFFF, hotCard ? (byte)70 : (byte)46);
                    zones[i][j].BorderBrush = hot ? Theme.B(Theme.AccentLightRgb, 220) : Theme.B(0xFFFFFF, 30);
                }
            }
        }

        // usado pelo --render-ui
        public static FrameworkElement SnapContent()
        {
            var b = new SnapBar(true);
            var c = b.Build(null);
            b.Highlight(4, 0);
            return c;
        }
    }

    // Previa da area: retangulo no acento onde a janela vai ficar.
    public class ZoneGhost : Window
    {
        readonly Border box;

        public ZoneGhost()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            Title = "Prisma Area";
            box = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = Theme.B(Theme.AccentRgb, 56),
                BorderBrush = Theme.B(Theme.AccentLightRgb, 190),
                BorderThickness = new Thickness(2)
            };
            Content = box;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
                WindowTracker.Own.Add(h);
            };
        }

        public void ShowRect(RECT r, IntPtr below)
        {
            double s = App.Scale;
            Left = r.Left / s; Top = r.Top / s; Width = r.Width / s; Height = r.Height / s;
            if (!IsVisible) Show();
            // fica logo abaixo da janela arrastada, como a previa do Aero Snap
            if (below != IntPtr.Zero) Native.SetWindowPos(new WindowInteropHelper(this).Handle, below, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            box.Opacity = 0;
            box.BeginAnimation(OpacityProperty, Ui.Anim(1, 120, Ui.EaseOut));
        }
    }
}
