using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Prisma
{
    // Alt+Tab / Win+Tab: painel de vidro centralizado com uma grade uniforme de cartoes
    // (icone + titulo em cima, miniatura ao vivo do DWM embaixo) e um destaque que desliza ate a escolha.
    // Alt+Tab rapido (soltar antes de ~0,12 s) troca direto, sem desenhar nada.
    public class OverviewWindow : Window
    {
        static OverviewWindow inst;
        public static bool IsOpen { get { return inst != null && !inst.warming && (inst.IsVisible || inst.pending); } }
        public static bool Holding;    // aberto pelo Alt+Tab: soltar o Alt escolhe

        // captura da tela feita em paralelo assim que o atalho chega (some atras do atraso de 120 ms do Alt)
        Task<BitmapSource[]> shot;
        bool warming;

        class Card
        {
            public AppWindow Win;
            public IntPtr Thumb;
            public Rect Box;        // cartao, relativo ao painel
            public Rect ThumbRect;  // miniatura, relativa ao painel
            public Border Visual;
            public Border CloseBtn;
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
        const uint TNP_RECTDEST = 1, TNP_OPACITY = 4, TNP_VISIBLE = 8, TNP_CLIENTONLY = 0x10;

        // medidas do painel (unidades WPF)
        const double Pad = 26, HeadH = 58, FootH = 40, Gap = 14, CardPad = 8, LabelH = 30, Aspect = 1.6, MaxThumbW = 330, MinPanelW = 560;

        readonly Grid root = new Grid();
        readonly Image sharpBg = new Image { Stretch = Stretch.Fill };
        readonly Border dim = new Border { Background = Theme.B(0x05040A, 120) };
        readonly Canvas stage = new Canvas();
        readonly Grid panel = new Grid();
        readonly Canvas glassHost = new Canvas { ClipToBounds = true };
        readonly Image glassImg = new Image { Stretch = Stretch.Fill };
        readonly Border rim = new Border { BorderThickness = new Thickness(1.1), IsHitTestVisible = false };
        readonly Canvas layer = new Canvas();
        readonly Border selector = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2), IsHitTestVisible = false };
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly TextBlock title, count, filterText, hint;
        readonly Border filterPill, countPill;
        readonly List<Card> cards = new List<Card>();
        List<AppWindow> all = new List<AppWindow>();
        IntPtr hwnd;
        double scale = 1, W, H, px, py, pw, ph;
        int sel;
        string filter = "";
        DateTime openedAt;
        bool animating, pending;
        readonly DispatcherTimer showTimer;

        public static void Toggle()
        {
            if (inst != null) inst.EndWarm();
            if (inst != null && inst.IsVisible) { inst.Close(false); return; }
            Open(false, false);
        }

        public static void Open(bool hold, bool back)
        {
            if (inst == null) inst = new OverviewWindow();
            inst.EndWarm();
            if (inst.IsVisible || inst.pending) { inst.Move(back ? -1 : 1); return; }
            Holding = hold;
            inst.hint.Text = HintText(hold);
            inst.BeginShot();
            inst.Prepare(hold ? (back ? -1 : 1) : 0);
            // segurando o Alt: so desenha se ele continuar seguro (troca rapida nao pisca a tela)
            if (hold) { inst.pending = true; inst.showTimer.Start(); }
            else inst.Present();
        }

        // segurando o Alt, as letras nao filtram: Q fecha (como o Cmd+Q do Mac); aberto por clique, Delete fecha
        static string HintText(bool hold)
        {
            return hold ? "Tab / ←→ escolher   ·   Q fechar a janela   ·   solte o Alt para abrir"
                        : "Tab / ←→ escolher   ·   Enter abrir   ·   Delete fechar   ·   digite para filtrar   ·   Esc";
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
            else if (k == Key.Delete) inst.CloseSelected();
        }

        // fecha a janela escolhida sem sair do Alt+Tab
        void CloseSelected()
        {
            if (pending) { pending = false; showTimer.Stop(); Present(); }
            if (IsVisible && sel >= 0 && sel < cards.Count) CloseWindow(cards[sel].Win);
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

            // fundo: a tela nitida, escurecida
            RenderOptions.SetBitmapScalingMode(sharpBg, BitmapScalingMode.Linear);
            root.Children.Add(sharpBg);
            root.Children.Add(dim);
            root.Children.Add(stage);

            // painel de vidro: recorte desfocado da tela + tinta + granulado + brilho + borda
            RenderOptions.SetBitmapScalingMode(glassImg, BitmapScalingMode.Linear);
            glassHost.Children.Add(glassImg);
            panel.Children.Add(glassHost);
            panel.Children.Add(new Border { Background = Theme.B(0x0E0D14, 150), CornerRadius = new CornerRadius(26) });
            panel.Children.Add(new Border { Background = Glass.NoiseBrush(), CornerRadius = new CornerRadius(26), Opacity = 0.7 });
            panel.Children.Add(new Border { Background = Glass.Sheen(), CornerRadius = new CornerRadius(26) });
            rim.BorderBrush = Glass.Rim();
            rim.CornerRadius = new CornerRadius(26);
            panel.Children.Add(rim);
            panel.Effect = Ui.Shadow(48, 14, 0.55);
            panel.RenderTransform = zoom;

            selector.Background = Theme.B(Theme.AccentRgb, 54);
            selector.BorderBrush = Glass.AccentRim();
            layer.Children.Add(selector);
            panel.Children.Add(layer);

            // cabecalho: titulo, contagem e filtro
            title = Ui.Display("Janelas", 20, Theme.TextBrush, FontWeights.SemiBold);
            count = Ui.Text("", 11.5, Theme.TextBrush, FontWeights.SemiBold);
            countPill = new Border { CornerRadius = new CornerRadius(9), Background = Theme.B(0xFFFFFF, 26), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(10, 3, 0, 0), Child = count, VerticalAlignment = VerticalAlignment.Center };
            filterText = Ui.Text("", 12.5, Theme.TextBrush, FontWeights.SemiBold);
            filterPill = new Border { CornerRadius = new CornerRadius(11), Background = Theme.B(Theme.AccentRgb, 110), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(10, 3, 0, 0), Child = Ui.Row(Ui.VCenter(Ui.Glyph("\uE721", 11, Theme.TextBrush)), Ui.M(Ui.VCenter(filterText), 6, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var head = Ui.Row(Ui.VCenter(title), countPill, filterPill);
            head.VerticalAlignment = VerticalAlignment.Top;
            head.Margin = new Thickness(Pad + 4, 20, Pad, 0);
            panel.Children.Add(head);

            hint = Ui.Text(HintText(false), 11.5, Theme.B(0xD9D4E6, 150), FontWeights.Medium);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.VerticalAlignment = VerticalAlignment.Bottom;
            hint.Margin = new Thickness(0, 0, 0, 15);
            panel.Children.Add(hint);

            stage.Children.Add(panel);
            Content = root;

            showTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            showTimer.Tick += delegate { showTimer.Stop(); if (pending) { pending = false; Present(); } };

            PreviewKeyDown += OnKey;
            TextInput += OnTextInput;
            Deactivated += delegate { if (IsVisible && !Holding && (DateTime.Now - openedAt).TotalMilliseconds > 400) Close(false); };
            // clique fora do painel fecha
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                var p = e.GetPosition(stage);
                if (p.X < px || p.Y < py || p.X > px + pw || p.Y > py + ph) Close(false);
            };
            MouseRightButtonUp += delegate { Close(false); };
            SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(hwnd);
                scale = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
            };
        }

        // lista de janelas na ordem de uso (a primeira e a atual); a escolha inicial e a anterior
        void Prepare(int step)
        {
            all = FreshList();
            filter = "";
            int n = all.Count;
            sel = n > 1 && step != 0 ? (step > 0 ? 1 : n - 1) : 0;
        }

        // Ordem Z atual sem refazer o WindowTracker inteiro (que avisa o Dock e o faz se remontar a cada Alt+Tab).
        // Se aparecer uma janela de app que o rastreador ainda nao conhece, cai no Refresh completo.
        static List<AppWindow> FreshList()
        {
            var known = new Dictionary<IntPtr, AppWindow>();
            foreach (var w in WindowTracker.Windows) known[w.Hwnd] = w;
            var list = new List<AppWindow>();
            bool unknown = false;
            IntPtr shellWin = Native.GetShellWindow();
            uint self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                AppWindow w;
                if (known.TryGetValue(h, out w))
                {
                    if (WindowTracker.IsAppWindow(h)) { w.Title = Native.WindowText(h); list.Add(w); }
                    return true;
                }
                if (unknown || h == shellWin || WindowTracker.Own.Contains(h) || !WindowTracker.IsAppWindow(h)) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid != self) unknown = true;
                return true;
            }, IntPtr.Zero);
            if (!unknown) return list;
            WindowTracker.Refresh();
            return WindowTracker.Windows.Where(w => Native.IsWindow(w.Hwnd)).ToList();
        }

        void BeginShot()
        {
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            shot = Task.Factory.StartNew(delegate()
            {
                BitmapSource sharp;
                var blur = Glass.Snapshot(mon.Left, mon.Top, mon.Width, mon.Height, out sharp);
                return new BitmapSource[] { blur, sharp };
            });
        }

        void Present()
        {
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = mon.Left / s; Top = mon.Top / s; Width = W = mon.Width / s; Height = H = mon.Height / s;
            stage.Width = W; stage.Height = H;
            if (shot == null) BeginShot();
            BitmapSource[] pics = null;
            try { if (shot.Wait(400)) pics = shot.Result; } catch (Exception ex) { Log.Write("overview captura: " + ex.Message); }
            shot = null;
            double waited = t0.Elapsed.TotalMilliseconds;
            glassImg.Source = pics != null ? pics[0] : null;
            sharpBg.Source = pics != null ? pics[1] : null;
            filterPill.Visibility = Visibility.Collapsed;
            openedAt = DateTime.Now;
            Show();
            Native.SendKeys(0xE8, 0xE8 | 0x8000);
            Activate();
            Focus();
            all = all.Where(w => Native.IsWindow(w.Hwnd)).ToList();
            Build(false);
            Animate();
            Sounds.Play("open");
            PerfLog.Write("alt+tab abrir", t0.Elapsed.TotalMilliseconds, "espera da captura " + waited.ToString("0.0") + " ms, " + cards.Count + " janelas");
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

        // ------------------------------------------------------------ layout: grade uniforme que deixa as miniaturas maiores
        void Build(bool keepPanel)
        {
            Unregister();
            foreach (var c in cards) layer.Children.Remove(c.Visual);
            cards.Clear();
            var list = Visible();
            int n = list.Count;
            count.Text = n.ToString();
            countPill.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            title.Text = n == 0 ? (all.Count == 0 ? "Nenhuma janela aberta" : "Nada com esse nome") : "Janelas";

            double maxW = W * 0.9, maxH = H * 0.84;
            int cols = 1, rows = 1;
            double tw = 0;
            int waste = int.MaxValue;
            for (int c = 1; c <= Math.Max(1, n); c++)
            {
                int r = (int)Math.Ceiling(Math.Max(1, n) / (double)c);
                double byW = (maxW - Pad * 2 - (c - 1) * Gap) / c - CardPad * 2;
                double byH = ((maxH - HeadH - FootH - (r - 1) * Gap) / r - CardPad * 2 - LabelH) * Aspect;
                double t = Math.Min(MaxThumbW, Math.Min(byW, byH));
                int wst = c * r - Math.Max(1, n);
                // maior miniatura; empate: menos buracos na grade, depois mais colunas (painel deitado)
                if (t > tw + 0.5 || (Math.Abs(t - tw) <= 0.5 && wst <= waste)) { tw = t; cols = c; rows = r; waste = wst; }
            }
            tw = Math.Floor(Math.Max(110, tw));
            double th = Math.Floor(tw / Aspect);
            double cw = tw + CardPad * 2, ch = th + CardPad * 2 + LabelH;

            double gridW = n == 0 ? 0 : cols * cw + (cols - 1) * Gap;
            double gridH = n == 0 ? 60 : rows * ch + (rows - 1) * Gap;
            if (!keepPanel || n > 0)
            {
                pw = Math.Max(MinPanelW, gridW + Pad * 2);
                ph = HeadH + gridH + FootH;
                px = Math.Round((W - pw) / 2); py = Math.Round((H - ph) / 2);
                PlacePanel();
            }

            double y0 = HeadH;
            for (int i = 0; i < n; i++)
            {
                int r = i / cols, c = i % cols;
                int inRow = Math.Min(cols, n - r * cols);
                double rowW = inRow * cw + (inRow - 1) * Gap;
                double x = (pw - rowW) / 2 + c * (cw + Gap);   // ultima linha centralizada
                double y = y0 + r * (ch + Gap);
                var card = new Card { Win = list[i], Minimized = Native.IsIconic(list[i].Hwnd) };
                card.Box = new Rect(x, y, cw, ch);
                // miniatura: proporcao da janela, encaixada na area 16:10
                double ww = tw, wh = th;
                RECT wr;
                if (!card.Minimized && AskSession.WindowBounds(list[i].Hwnd, out wr) && wr.Width > 40 && wr.Height > 40)
                {
                    double k = Math.Min(tw / (wr.Width / scale), th / (wr.Height / scale));
                    ww = Math.Floor(wr.Width / scale * k); wh = Math.Floor(wr.Height / scale * k);
                }
                double areaX = x + CardPad, areaY = y + CardPad + LabelH;
                card.ThumbRect = new Rect(areaX + (tw - ww) / 2, areaY + (th - wh) / 2, ww, wh);
                MakeVisual(card, i, tw, th);
                cards.Add(card);
            }
            if (hwnd != IntPtr.Zero && !warming)
                foreach (var c in cards)
                {
                    if (c.Minimized) continue;
                    IntPtr t;
                    if (DwmRegisterThumbnail(hwnd, c.Win.Hwnd, out t) == 0) c.Thumb = t;
                }
            if (sel >= cards.Count) sel = cards.Count - 1;
            if (sel < 0) sel = 0;
            selector.Visibility = cards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Highlight(false);
            Place(zoom.ScaleX, animating ? (byte)(255 * Math.Max(0, (zoom.ScaleX - 0.95) / 0.05)) : (byte)255);
        }

        void PlacePanel()
        {
            Canvas.SetLeft(panel, px); Canvas.SetTop(panel, py);
            panel.Width = pw; panel.Height = ph;
            glassHost.Width = pw; glassHost.Height = ph;
            glassHost.Clip = new RectangleGeometry(new Rect(0, 0, pw, ph), 26, 26);
            glassImg.Width = W; glassImg.Height = H;
            Canvas.SetLeft(glassImg, -px); Canvas.SetTop(glassImg, -py);
            layer.Width = pw; layer.Height = ph;
            zoom.CenterX = pw / 2; zoom.CenterY = ph / 2;
        }

        void MakeVisual(Card c, int index, double tw, double th)
        {
            var g = new Grid();
            // area da miniatura (fundo discreto: a janela entra por cima, pelo DWM)
            var area = new Border { Width = tw, Height = th, CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 9), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, CardPad + LabelH, 0, 0) };
            if (c.Minimized)
            {
                var big = new Image { Width = 44, Height = 44 };
                RenderOptions.SetBitmapScalingMode(big, BitmapScalingMode.HighQuality);
                Icons.GetAsync(IconTarget(c.Win), 96, Icons.ICONONLY, delegate(ImageSource src) { big.Source = src; });
                var lbl = Ui.Text("Minimizada", 11.5, Theme.SubBrush, FontWeights.Medium);
                lbl.HorizontalAlignment = HorizontalAlignment.Center;
                var col = Ui.Col(big, Ui.M(lbl, 0, 8, 0, 0));
                col.VerticalAlignment = VerticalAlignment.Center; col.HorizontalAlignment = HorizontalAlignment.Center;
                area.Child = col;
            }
            g.Children.Add(area);

            // rotulo: icone + titulo, e o fechar aparece no hover (fora da miniatura, que cobre o que estiver embaixo)
            var head = new Grid { Height = LabelH, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(CardPad + 2, CardPad - 1, CardPad, 0) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new Image { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            Icons.GetAsync(IconTarget(c.Win), 32, Icons.ICONONLY, delegate(ImageSource src) { icon.Source = src; });
            head.Children.Add(icon);
            string app = AppName(c.Win);
            var name = Ui.Text(string.IsNullOrEmpty(c.Win.Title) ? app : c.Win.Title, 12, Theme.TextBrush, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(8, 0, 6, 1);
            name.ToolTip = string.IsNullOrEmpty(app) ? c.Win.Title : app + " — " + c.Win.Title;
            Grid.SetColumn(name, 1);
            head.Children.Add(name);
            var win = c.Win;
            var x = Ui.Button(Ui.Glyph("\uE711", 9, Theme.TextBrush), 10, Theme.B(0xFFFFFF, 20), Theme.B(0xF0566A, 230), delegate { CloseWindow(win); });
            x.Width = x.Height = 20;
            x.VerticalAlignment = VerticalAlignment.Center;
            x.Visibility = index == sel ? Visibility.Visible : Visibility.Hidden;
            x.ToolTip = "Fechar (Q, W ou Delete)";
            c.CloseBtn = x;
            Grid.SetColumn(x, 2);
            head.Children.Add(x);
            g.Children.Add(head);

            var b = new Border { Child = g, Width = c.Box.Width, Height = c.Box.Height, CornerRadius = new CornerRadius(16), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            Canvas.SetLeft(b, c.Box.Left);
            Canvas.SetTop(b, c.Box.Top);
            int idx = index;
            b.MouseEnter += delegate { x.Visibility = Visibility.Visible; b.Background = Theme.B(0xFFFFFF, 12); if (sel != idx) { sel = idx; Highlight(true); } };
            b.MouseLeave += delegate { if (sel != idx) x.Visibility = Visibility.Hidden; b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; sel = idx; Close(true); };
            b.MouseUp += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; CloseWindow(win); } };
            c.Visual = b;
            layer.Children.Add(b);
        }

        static string IconTarget(AppWindow w)
        {
            var app = w.Aumid != null ? AppIndex.FindByAumid(w.Aumid) : null;
            if (app == null && w.Exe != null) app = AppIndex.FindByExe(w.Exe);
            if (app != null) return app.Target;
            if (w.Aumid != null && w.Aumid.IndexOf('!') > 0) return "shell:AppsFolder\\" + w.Aumid;
            return w.Exe;
        }

        // ------------------------------------------------------------ selecao: o destaque desliza ate o cartao
        void Highlight(bool animate)
        {
            if (sel < 0 || sel >= cards.Count) return;
            // o X fica a mostra no cartao escolhido (da para fechar pelo teclado ou com um clique)
            for (int i = 0; i < cards.Count; i++)
                if (cards[i].CloseBtn != null) cards[i].CloseBtn.Visibility = i == sel || cards[i].Visual.IsMouseOver ? Visibility.Visible : Visibility.Hidden;
            var r = cards[sel].Box;
            if (!animate || selector.Width == 0 || double.IsNaN(selector.Width))
            {
                Canvas.SetLeft(selector, r.Left); Canvas.SetTop(selector, r.Top);
                selector.BeginAnimation(Canvas.LeftProperty, null); selector.BeginAnimation(Canvas.TopProperty, null);
                selector.BeginAnimation(WidthProperty, null); selector.BeginAnimation(HeightProperty, null);
                selector.Width = r.Width; selector.Height = r.Height;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Action<DependencyProperty, double> go = delegate(DependencyProperty p, double to)
            {
                selector.BeginAnimation(p, new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
            };
            go(Canvas.LeftProperty, r.Left); go(Canvas.TopProperty, r.Top);
            go(WidthProperty, r.Width); go(HeightProperty, r.Height);
        }

        void Move(int d)
        {
            int n = IsVisible ? cards.Count : Visible().Count;
            if (n == 0) return;
            sel = (sel + d + n) % n;
            if (IsVisible) Highlight(true);
        }

        void MoveRow(int d)
        {
            if (!IsVisible || cards.Count == 0) return;
            var cur = cards[sel].Box;
            int best = -1; double bestD = double.MaxValue;
            for (int i = 0; i < cards.Count; i++)
            {
                var b = cards[i].Box;
                if (d > 0 ? b.Top <= cur.Top + 4 : b.Top >= cur.Top - 4) continue;
                double dist = Math.Abs(b.Top - cur.Top) * 3 + Math.Abs((b.Left + b.Width / 2) - (cur.Left + cur.Width / 2));
                if (dist < bestD) { bestD = dist; best = i; }
            }
            if (best >= 0) { sel = best; Highlight(true); }
        }

        // miniaturas do DWM em pixels do dispositivo, acompanhando a escala do painel (k) em volta do centro
        void Place(double k, byte opacity)
        {
            double cx = px + pw / 2, cy = py + ph / 2;
            foreach (var c in cards)
            {
                if (c.Thumb == IntPtr.Zero) continue;
                var r = c.ThumbRect;
                double l = cx + (px + r.Left - cx) * k, t = cy + (py + r.Top - cy) * k;
                double rr = cx + (px + r.Right - cx) * k, b = cy + (py + r.Bottom - cy) * k;
                var p = new THUMBPROPS
                {
                    dwFlags = TNP_RECTDEST | TNP_OPACITY | TNP_VISIBLE | TNP_CLIENTONLY,
                    rcDestination = new RECT { Left = (int)Math.Round(l * scale), Top = (int)Math.Round(t * scale), Right = (int)Math.Round(rr * scale), Bottom = (int)Math.Round(b * scale) },
                    opacity = opacity, fVisible = true, fSourceClientAreaOnly = false
                };
                DwmUpdateThumbnailProperties(c.Thumb, ref p);
            }
        }

        // entrada: fundo escurece, painel cresce de 95% para 100% e as miniaturas acompanham
        void Animate()
        {
            if (animating) return;
            animating = true;
            var t0 = DateTime.Now;
            EventHandler tick = null;
            tick = delegate
            {
                double p = Math.Min(1, (DateTime.Now - t0).TotalMilliseconds / 150.0);
                double e = 1 - Math.Pow(1 - p, 3);
                double k = 0.95 + 0.05 * e;
                zoom.ScaleX = zoom.ScaleY = k;
                panel.Opacity = e;
                dim.Opacity = e;
                Place(k, (byte)(255 * e));
                if (p >= 1) { CompositionTarget.Rendering -= tick; animating = false; }
            };
            zoom.ScaleX = zoom.ScaleY = 0.95;
            panel.Opacity = 0; dim.Opacity = 0;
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
                Build(false);
            };
            t.Start();
        }

        void Close(bool activate)
        {
            if (pending)
            {
                // Alt+Tab rapido: nada foi desenhado, so troca
                pending = false;
                showTimer.Stop();
                Holding = false;
                shot = null;
                var list = Visible();
                if (activate && sel >= 0 && sel < list.Count) WindowTracker.Activate(list[sel].Hwnd);
                return;
            }
            if (!IsVisible) return;
            Holding = false;
            AppWindow target = activate && sel >= 0 && sel < cards.Count ? cards[sel].Win : null;
            Unregister();
            Hide();
            foreach (var c in cards) layer.Children.Remove(c.Visual);
            cards.Clear();
            glassImg.Source = null;
            sharpBg.Source = null;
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
            else if ((ctrl && k == Key.W) || k == Key.Delete) { e.Handled = true; CloseSelected(); }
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
            Build(true);   // o painel so muda de tamanho se sobrar algo, sem "pular" a cada letra
        }

        // Pre-aquecimento: mostra a janela uma vez fora da tela, sem ativar e sem miniaturas, e monta a grade.
        // Assim o primeiro Alt+Tab nao paga a criacao do HWND, o JIT e a primeira passada de layout/render.
        public static void Prewarm()
        {
            if (inst == null) inst = new OverviewWindow();
            var w = inst;
            if (w.IsVisible || w.pending || w.warming) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            w.warming = true;
            w.ShowActivated = false;
            w.Left = -32000; w.Top = -32000; w.Width = w.W = 1280; w.Height = w.H = 800;
            w.stage.Width = w.W; w.stage.Height = w.H;
            w.Show();
            w.all = WindowTracker.Windows.Take(6).ToList();
            w.sel = 0;
            w.Build(false);
            w.Highlight(true);
            w.UpdateLayout();
            PerfLog.Write("alt+tab pre-aquecer", sw.Elapsed.TotalMilliseconds, null);
            // esconde depois de um quadro desenhado (paga tambem o render)
            var done = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
            done.Tick += delegate { done.Stop(); w.EndWarm(); };
            done.Start();
        }

        void EndWarm()
        {
            if (!warming) return;
            warming = false;
            Unregister();
            foreach (var c in cards) layer.Children.Remove(c.Visual);
            cards.Clear();
            Hide();
            ShowActivated = true;
        }

        // usados pelo --bench
        public static void BenchList() { FreshList(); }

        // Alt segurado: a captura corre durante o atraso de 120 ms; devolve quanto a UI ainda esperou por ela
        public static double BenchHold()
        {
            var w = inst;
            w.EndWarm();
            w.BeginShot();
            w.Prepare(1);
            System.Threading.Thread.Sleep(120);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            BitmapSource[] pics = w.shot.Result;
            double waited = sw.Elapsed.TotalMilliseconds;
            w.shot = null;
            w.glassImg.Source = pics[0];
            w.sharpBg.Source = pics[1];
            w.Build(false);
            w.UpdateLayout();
            w.Unregister();
            return waited;
        }
        public static void BenchBuild()
        {
            var w = inst;
            w.EndWarm();
            w.BeginShot();
            w.Prepare(1);
            BitmapSource[] pics = w.shot.Result;
            w.shot = null;
            w.glassImg.Source = pics[0];
            w.sharpBg.Source = pics[1];
            w.Build(false);
            w.UpdateLayout();
            w.Unregister();
        }

        // usado pelo --render-ui (sem DWM: placeholders no lugar das miniaturas)
        public static FrameworkElement SnapContent()
        {
            var w = new OverviewWindow();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            w.W = mon.Width / s; w.H = mon.Height / s;
            w.root.Width = w.W; w.root.Height = w.H;
            w.stage.Width = w.W; w.stage.Height = w.H;
            BitmapSource sharp;
            w.glassImg.Source = Glass.Snapshot(mon.Left, mon.Top, mon.Width, mon.Height, out sharp);
            w.sharpBg.Source = sharp;
            w.all = WindowTracker.Windows.Take(7).ToList();
            w.scale = s;
            w.sel = Math.Min(1, Math.Max(0, w.all.Count - 1));
            w.Build(false);
            foreach (var c in w.cards)
                if (!c.Minimized)
                {
                    var ph = new Border { Width = c.ThumbRect.Width, Height = c.ThumbRect.Height, CornerRadius = new CornerRadius(6), Background = Theme.B(0xFFFFFF, 30) };
                    Canvas.SetLeft(ph, c.ThumbRect.Left); Canvas.SetTop(ph, c.ThumbRect.Top);
                    w.layer.Children.Add(ph);
                }
            w.Content = null;
            return w.root;
        }
    }
}
