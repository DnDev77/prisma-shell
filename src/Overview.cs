using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Prisma
{
    // Visao geral das janelas (substitui o Alt+Tab e o Win+Tab): miniaturas ao vivo feitas pelo proprio DWM sobre vidro.
    public class OverviewWindow : Window
    {
        static readonly Brush AccRim = Glass.AccentRim(), GlassRim = Glass.Rim();
        static OverviewWindow inst;
        public static bool IsOpen { get { return inst != null && inst.IsVisible; } }
        public static bool Holding;    // aberto pelo Alt+Tab: soltar o Alt escolhe

        class Card
        {
            public AppWindow Win;
            public IntPtr Thumb;
            public Rect Box, ThumbRect;
            public Border Visual;
            public ScaleTransform Zoom;
            public bool Minimized;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct THUMBPROPS
        {
            public uint dwFlags;
            public RECT rcDestination;
            public RECT rcSource;
            public byte opacity;
            [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
            [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
        }
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMBPROPS props);
        [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
        const uint TNP_RECTDEST = 1, TNP_OPACITY = 4, TNP_VISIBLE = 8, TNP_CLIENTONLY = 0x10;

        readonly Grid root = new Grid();
        readonly Image backdrop = new Image { Stretch = Stretch.Fill };
        readonly Canvas canvas = new Canvas();
        readonly Border tint = new Border { Background = Theme.B(0x07060B, 150) };
        readonly TextBlock title, hint, filterText;
        readonly Border filterPill;
        readonly List<Card> cards = new List<Card>();
        List<AppWindow> all = new List<AppWindow>();
        IntPtr hwnd;
        double scale = 1, W, H;
        int sel;
        string filter = "";
        DateTime openedAt;
        bool animating;

        public static void Toggle()
        {
            if (IsOpen) { inst.Close(false); return; }
            Open(false, false);
        }

        public static void Open(bool hold, bool back)
        {
            if (inst == null) inst = new OverviewWindow();
            if (inst.IsVisible) { inst.Move(back ? -1 : 1); return; }
            Holding = hold;
            inst.Present(hold ? (back ? -1 : 1) : 0);
        }

        // chamados pelo gancho de teclado enquanto o Alt esta seguro
        public static void HoldKey(Key k, bool shift)
        {
            if (!IsOpen) return;
            if (k == Key.Tab) inst.Move(shift ? -1 : 1);
            else if (k == Key.Left) inst.Move(-1);
            else if (k == Key.Right) inst.Move(1);
            else if (k == Key.Up) inst.MoveRow(-1);
            else if (k == Key.Down) inst.MoveRow(1);
            else if (k == Key.Escape) inst.Close(false);
            else if (k == Key.Enter) inst.Close(true);
        }

        public static void HoldRelease()
        {
            Holding = false;
            if (IsOpen) inst.Close(true);
        }

        OverviewWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;          // miniaturas do DWM nao aparecem em janelas "layered"
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Title = "Prisma Janelas";
            Background = Theme.B(0x07060B, 255);
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            root.Children.Add(backdrop);
            root.Children.Add(tint);
            root.Children.Add(new Border { Background = Glass.NoiseBrush() });
            root.Children.Add(canvas);

            var head = new Grid { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(56, 30, 56, 0) };
            title = Ui.Display("", 24, Theme.TextBrush, FontWeights.SemiBold);
            filterText = Ui.Text("", 13, Theme.TextBrush, FontWeights.SemiBold);
            filterPill = new Border { CornerRadius = new CornerRadius(12), Background = Theme.B(Theme.AccentRgb, 90), Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(14, 0, 0, 0), Child = filterText, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var left = Ui.Row(Ui.VCenter(title), filterPill);
            head.Children.Add(left);
            hint = Ui.Text("←→ escolher   ·   Enter abrir   ·   Ctrl+W fechar janela   ·   digite para filtrar   ·   Esc", 12, Theme.B(0xD9D4E6, 170), FontWeights.Medium);
            hint.HorizontalAlignment = HorizontalAlignment.Right;
            hint.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(hint);
            root.Children.Add(head);
            Content = root;

            PreviewKeyDown += OnKey;
            TextInput += OnTextInput;
            Deactivated += delegate { if (IsVisible && !Holding && (DateTime.Now - openedAt).TotalMilliseconds > 400) Close(false); };
            MouseRightButtonUp += delegate { Close(false); };
            SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(hwnd);
                scale = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
            };
        }

        void Present(int step)
        {
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = mon.Left / s; Top = mon.Top / s; Width = W = mon.Width / s; Height = H = mon.Height / s;
            backdrop.Source = Glass.Snapshot(mon.Left, mon.Top, mon.Width, mon.Height);
            WindowTracker.Refresh();
            all = WindowTracker.Windows.Where(w => Native.IsWindow(w.Hwnd)).ToList();
            filter = "";
            filterPill.Visibility = Visibility.Collapsed;
            openedAt = DateTime.Now;
            Show();
            Native.SendKeys(0xE8, 0xE8 | 0x8000);
            Activate();
            Focus();
            Build();
            sel = all.Count > 1 && step != 0 ? (step > 0 ? 1 : cards.Count - 1) : 0;
            Highlight();
            Animate(true);
            Sounds.Play("open");
        }

        List<AppWindow> Visible()
        {
            if (filter.Length == 0) return all;
            string f = Providers.Norm(filter);
            return all.Where(w => Providers.Norm(w.Title).Contains(f) || Providers.Norm(AppName(w)).Contains(f)).ToList();
        }

        static string AppName(AppWindow w)
        {
            var app = w.Aumid != null ? AppIndex.FindByAumid(w.Aumid) : null;
            if (app == null && w.Exe != null) app = AppIndex.FindByExe(w.Exe);
            if (app != null) return app.Name;
            return w.Exe != null ? System.IO.Path.GetFileNameWithoutExtension(w.Exe) : "";
        }

        void Build()
        {
            Unregister();
            canvas.Children.Clear();
            cards.Clear();
            var list = Visible();
            title.Text = list.Count == 0 ? (all.Count == 0 ? "Nenhuma janela aberta" : "Nada com esse nome") : (list.Count == 1 ? "1 janela" : list.Count + " janelas");
            if (list.Count == 0) return;

            double top = 96, side = 56, bottom = 56, gap = 22, label = 40;
            double aw = W - side * 2, ah = H - top - bottom;
            var sizes = new List<Size>();
            foreach (var w in list)
            {
                RECT r;
                bool min = Native.IsIconic(w.Hwnd);
                if (!min && AskSession.WindowBounds(w.Hwnd, out r) && r.Width > 40 && r.Height > 40) sizes.Add(new Size(r.Width / scale, r.Height / scale));
                else sizes.Add(new Size(W * 0.6, H * 0.6));
            }
            // escolhe o numero de linhas que deixa as miniaturas maiores
            int bestRows = 1; double bestArea = -1;
            for (int rows = 1; rows <= list.Count; rows++)
            {
                int cols = (int)Math.Ceiling(list.Count / (double)rows);
                double cw = (aw - (cols - 1) * gap) / cols, ch = (ah - (rows - 1) * gap) / rows - label;
                if (cw < 120 || ch < 80) continue;
                double area = 0;
                foreach (var sz in sizes) { double k = Math.Min(Math.Min(cw / sz.Width, ch / sz.Height), 0.62); area += sz.Width * k * sz.Height * k; }
                if (area > bestArea) { bestArea = area; bestRows = rows; }
            }
            int nc = (int)Math.Ceiling(list.Count / (double)bestRows);
            double cellW = (aw - (nc - 1) * gap) / nc, cellH = (ah - (bestRows - 1) * gap) / bestRows;
            double usedH = 0;
            var rowsH = new List<double>();
            for (int r = 0; r < bestRows; r++)
            {
                double mh = 0;
                for (int c = 0; c < nc; c++)
                {
                    int i = r * nc + c;
                    if (i >= list.Count) break;
                    double k = Math.Min(Math.Min(cellW / sizes[i].Width, (cellH - label) / sizes[i].Height), 0.62);
                    mh = Math.Max(mh, sizes[i].Height * k + label);
                }
                rowsH.Add(mh);
                usedH += mh;
            }
            usedH += (bestRows - 1) * gap;
            double y = top + Math.Max(0, (ah - usedH) / 2);
            for (int r = 0; r < bestRows; r++)
            {
                int start = r * nc, count = Math.Min(nc, list.Count - start);
                var ks = new List<double>();
                double rowW = 0;
                for (int c = 0; c < count; c++)
                {
                    int i = start + c;
                    double k = Math.Min(Math.Min(cellW / sizes[i].Width, (cellH - label) / sizes[i].Height), 0.62);
                    ks.Add(k);
                    rowW += Math.Max(sizes[i].Width * k, 180);
                }
                rowW += (count - 1) * gap;
                double x = side + (aw - rowW) / 2;
                for (int c = 0; c < count; c++)
                {
                    int i = start + c;
                    double tw = sizes[i].Width * ks[c], th = sizes[i].Height * ks[c];
                    double boxW = Math.Max(tw, 180);
                    var card = new Card { Win = list[i], Minimized = Native.IsIconic(list[i].Hwnd) };
                    card.Box = new Rect(x - 8, y + (rowsH[r] - th - label) / 2 - 8, boxW + 16, th + label + 16);
                    card.ThumbRect = new Rect(x + (boxW - tw) / 2, card.Box.Top + 8, tw, th);
                    MakeVisual(card, cards.Count);
                    cards.Add(card);
                    x += boxW + gap;
                }
                y += rowsH[r] + gap;
            }
            foreach (var c in cards)
            {
                if (c.Minimized) continue;
                IntPtr t;
                if (DwmRegisterThumbnail(hwnd, c.Win.Hwnd, out t) == 0) c.Thumb = t;
            }
            if (sel >= cards.Count) sel = cards.Count - 1;
            if (sel < 0) sel = 0;
            Place(1, 255);
        }

        void MakeVisual(Card c, int index)
        {
            var g = new Grid();
            if (c.Minimized)
            {
                var ph = new Border { Width = c.ThumbRect.Width, Height = c.ThumbRect.Height, CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
                var big = new Image { Width = 56, Height = 56 };
                Icons.GetAsync(IconTarget(c.Win), 96, Icons.ICONONLY, delegate(ImageSource src) { big.Source = src; });
                var col = Ui.Col(big, Ui.M(Ui.Text("Minimizada", 12, Theme.SubBrush, FontWeights.Medium), 0, 8, 0, 0));
                ((TextBlock)col.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
                col.VerticalAlignment = VerticalAlignment.Center; col.HorizontalAlignment = HorizontalAlignment.Center;
                ph.Child = col;
                g.Children.Add(ph);
            }
            var icon = new Image { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center };
            Icons.GetAsync(IconTarget(c.Win), 32, Icons.ICONONLY, delegate(ImageSource src) { icon.Source = src; });
            var name = Ui.Text(string.IsNullOrEmpty(c.Win.Title) ? AppName(c.Win) : c.Win.Title, 13, Theme.TextBrush, FontWeights.SemiBold);
            name.MaxWidth = c.Box.Width - 70;
            var row = Ui.Row(icon, Ui.M(Ui.VCenter(name), 8, 0, 0, 0));
            row.VerticalAlignment = VerticalAlignment.Bottom;
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.Margin = new Thickness(10, 0, 10, 11);
            g.Children.Add(row);
            var x = Ui.Button(Ui.Glyph("\uE711", 10, Theme.TextBrush), 11, Theme.B(0x000000, 150), Theme.B(0xF0566A, 230), null);
            x.Width = x.Height = 22;
            x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top;
            x.Margin = new Thickness(0, -8, -8, 0);
            x.Visibility = Visibility.Collapsed;
            var win = c.Win;
            x.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; CloseWindow(win); };
            g.Children.Add(x);
            var b = new Border { Child = g, Width = c.Box.Width, Height = c.Box.Height, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand };
            c.Zoom = new ScaleTransform(1, 1, c.Box.Width / 2, c.Box.Height / 2);
            b.RenderTransform = c.Zoom;
            Canvas.SetLeft(b, c.Box.Left);
            Canvas.SetTop(b, c.Box.Top);
            int idx = index;
            b.MouseEnter += delegate { x.Visibility = Visibility.Visible; if (sel != idx) { sel = idx; Highlight(); } };
            b.MouseLeave += delegate { x.Visibility = Visibility.Collapsed; };
            b.MouseLeftButtonUp += delegate { sel = idx; Close(true); };
            b.MouseUp += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) CloseWindow(win); };
            c.Visual = b;
            canvas.Children.Add(b);
        }

        static string IconTarget(AppWindow w)
        {
            var app = w.Aumid != null ? AppIndex.FindByAumid(w.Aumid) : null;
            if (app == null && w.Exe != null) app = AppIndex.FindByExe(w.Exe);
            if (app != null) return app.Target;
            if (w.Aumid != null && (w.Exe == null || w.Exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))) return "shell:AppsFolder\\" + w.Aumid;
            return w.Exe;
        }

        void Highlight()
        {
            for (int i = 0; i < cards.Count; i++)
            {
                bool on = i == sel;
                cards[i].Visual.Background = on ? Theme.B(Theme.AccentRgb, 46) : Theme.B(0xFFFFFF, 12);
                cards[i].Visual.BorderBrush = on ? AccRim : GlassRim;
            }
        }

        void Move(int d)
        {
            if (cards.Count == 0) return;
            sel = (sel + d + cards.Count) % cards.Count;
            Highlight();
        }

        void MoveRow(int d)
        {
            if (cards.Count == 0) return;
            var cur = cards[sel].Box;
            int best = -1; double bestD = double.MaxValue;
            for (int i = 0; i < cards.Count; i++)
            {
                var b = cards[i].Box;
                if (d > 0 ? b.Top <= cur.Top + 4 : b.Top >= cur.Top - 4) continue;
                double dist = Math.Abs(b.Top - cur.Top) * 3 + Math.Abs((b.Left + b.Width / 2) - (cur.Left + cur.Width / 2));
                if (dist < bestD) { bestD = dist; best = i; }
            }
            if (best >= 0) { sel = best; Highlight(); }
        }

        // posiciona as miniaturas do DWM (pixels do dispositivo) acompanhando a escala de cada cartao
        void Place(double k, byte opacity)
        {
            foreach (var c in cards)
            {
                c.Zoom.ScaleX = c.Zoom.ScaleY = k;
                if (c.Thumb == IntPtr.Zero) continue;
                double cx = c.Box.Left + c.Box.Width / 2, cy = c.Box.Top + c.Box.Height / 2;
                var r = c.ThumbRect;
                double l = cx + (r.Left - cx) * k, t = cy + (r.Top - cy) * k, rr = cx + (r.Right - cx) * k, b = cy + (r.Bottom - cy) * k;
                var p = new THUMBPROPS
                {
                    dwFlags = TNP_RECTDEST | TNP_OPACITY | TNP_VISIBLE | TNP_CLIENTONLY,
                    rcDestination = new RECT { Left = (int)(l * scale), Top = (int)(t * scale), Right = (int)(rr * scale), Bottom = (int)(b * scale) },
                    opacity = opacity, fVisible = true, fSourceClientAreaOnly = false
                };
                DwmUpdateThumbnailProperties(c.Thumb, ref p);
            }
        }

        void Animate(bool opening)
        {
            if (animating) return;
            animating = true;
            var t0 = DateTime.Now;
            EventHandler tick = null;
            tick = delegate
            {
                double p = Math.Min(1, (DateTime.Now - t0).TotalMilliseconds / 200.0);
                double e = 1 - Math.Pow(1 - p, 3);
                canvas.Opacity = e; tint.Opacity = 0.35 + 0.65 * e;
                Place(0.94 + 0.06 * e, (byte)(255 * e));
                if (p >= 1) { CompositionTarget.Rendering -= tick; animating = false; }
            };
            CompositionTarget.Rendering += tick;
        }

        void CloseWindow(AppWindow w)
        {
            WindowTracker.Close(w.Hwnd);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            t.Tick += delegate
            {
                t.Stop();
                if (!IsVisible) return;
                if (!Native.IsWindow(w.Hwnd) || !Native.IsWindowVisible(w.Hwnd)) all.Remove(w);
                Build();
                Highlight();
            };
            t.Start();
        }

        void Close(bool activate)
        {
            if (!IsVisible) return;
            Holding = false;
            AppWindow target = activate && sel >= 0 && sel < cards.Count ? cards[sel].Win : null;
            Unregister();
            Hide();
            canvas.Children.Clear();
            cards.Clear();
            backdrop.Source = null;
            if (target != null) WindowTracker.Activate(target.Hwnd);
        }

        void Unregister()
        {
            foreach (var c in cards) if (c.Thumb != IntPtr.Zero) { DwmUnregisterThumbnail(c.Thumb); c.Thumb = IntPtr.Zero; }
        }

        void OnKey(object s, KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (k == Key.Escape) { e.Handled = true; if (filter.Length > 0) SetFilter(""); else Close(false); }
            else if (k == Key.Enter) { e.Handled = true; Close(true); }
            else if (k == Key.Tab) { e.Handled = true; Move(shift ? -1 : 1); }
            else if (k == Key.Right) { e.Handled = true; Move(1); }
            else if (k == Key.Left) { e.Handled = true; Move(-1); }
            else if (k == Key.Down) { e.Handled = true; MoveRow(1); }
            else if (k == Key.Up) { e.Handled = true; MoveRow(-1); }
            else if (ctrl && k == Key.W) { e.Handled = true; if (sel < cards.Count) CloseWindow(cards[sel].Win); }
            else if (k == Key.Back) { e.Handled = true; if (filter.Length > 0) SetFilter(filter.Substring(0, filter.Length - 1)); }
        }

        void OnTextInput(object s, TextCompositionEventArgs e)
        {
            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            SetFilter(filter + e.Text);
        }

        void SetFilter(string f)
        {
            filter = f;
            filterText.Text = f;
            filterPill.Visibility = f.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            sel = 0;
            Build();
            Highlight();
        }

        // usado pelo --render-ui (sem DWM: so os cartoes)
        public static FrameworkElement SnapContent()
        {
            var w = new OverviewWindow();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            w.W = mon.Width / s; w.H = mon.Height / s;
            w.root.Width = w.W; w.root.Height = w.H;
            w.backdrop.Source = Glass.Snapshot(mon.Left, mon.Top, mon.Width, mon.Height);
            w.all = WindowTracker.Windows.Take(7).ToList();
            w.scale = s;
            w.Build();
            w.sel = Math.Min(1, w.cards.Count - 1);
            w.Highlight();
            foreach (var c in w.cards)
                if (!c.Minimized)
                {
                    var ph = new Border { Width = c.ThumbRect.Width, Height = c.ThumbRect.Height, Background = Theme.B(0xFFFFFF, 30) };
                    Canvas.SetLeft(ph, c.ThumbRect.Left); Canvas.SetTop(ph, c.ThumbRect.Top);
                    w.canvas.Children.Add(ph);
                }
            w.Content = null;
            return w.root;
        }
    }
}
