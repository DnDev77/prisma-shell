using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Prisma
{
    public enum ItemKind { Launcher, Games, App, Folder, Trash, Separator, Widget }

    public class DockItem
    {
        public ItemKind Kind;
        public PinItem Pin;
        public string Name, Target, Exe, Aumid, GroupKey;
        public List<AppWindow> Wins = new List<AppWindow>();
        public Grid Visual;
        public Image Icon;
        public Rectangle Dot;   // indicador de app aberto: ponto ou traco (retangulo de cantos redondos)
        public TranslateTransform Lift = new TranslateTransform();
        public double Size, Goal, X, RestCenter;   // X e RestCenter: lugar em repouso, que nao muda com a ampliacao
        public double Push, Slide;                  // empurrao da ampliacao; sobra do lugar antigo ao reordenar (some sozinha)
        public DockWidget Widget;
        public Rectangle Line;
        public bool Squeezed;   // nao coube neste monitor (widgets do fim da lista saem primeiro)
        public bool Running { get { return Wins.Count > 0; } }
        public bool IconLike { get { return Kind == ItemKind.App || Kind == ItemKind.Launcher || Kind == ItemKind.Games || Kind == ItemKind.Folder || Kind == ItemKind.Trash; } }
    }

    public class DockWindow : Window
    {
        public static DockWindow Instance;
        const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";

        double S, MaxS, PadX = 10, PadY = 9, Gap = 7, BottomMargin = 8, PillH, WinH, WinW;
        double scale = 1;
        RECT monitor;
        readonly Canvas root = new Canvas();
        readonly Canvas items = new Canvas();
        readonly Image glass = new Image();
        readonly Border shadow = new Border(), tint = new Border(), sheen = new Border(), rim = new Border(), inner = new Border(), grain = new Border();
        readonly Border label = new Border();
        readonly TextBlock labelText;
        readonly TranslateTransform slide = new TranslateTransform();
        // a janela cobre so uma faixa em volta da pilula (janela transparente e redesenhada inteira a cada quadro);
        // as coordenadas internas continuam relativas ao monitor inteiro, deslocadas por bandShift
        readonly TranslateTransform bandShift = new TranslateTransform();
        double bandX = -1, bandW, monStart;

        // ---- borda do monitor: bottom, left ou right. Todas as contas sao feitas como se o Dock estivesse embaixo:
        // "ao longo" (a) = da ponta esquerda/de cima para a outra; "atravessado" (c) = de dentro da tela (0) ate a
        // borda (WinH). Map converte para a posicao real no canvas. Assim WinW e o comprimento da borda e WinH a
        // espessura da janela, em qualquer lado.
        string edge = "bottom";
        int edgePx;
        bool Side { get { return edge != "bottom"; } }
        const double SideLabel = 240;   // largura maxima do rotulo ao lado do icone

        Rect Map(double a, double c, double la, double lc)
        {
            if (edge == "left") return new Rect(WinH - c - lc, a, lc, la);
            if (edge == "right") return new Rect(c, a, lc, la);
            return new Rect(a, c, la, lc);
        }

        Point Unmap(Point p)
        {
            if (edge == "left") return new Point(p.Y, WinH - p.X);
            if (edge == "right") return new Point(p.Y, p.X);
            return p;
        }

        static void Put(FrameworkElement e, Rect r, bool size)
        {
            Canvas.SetLeft(e, r.X); Canvas.SetTop(e, r.Y);
            if (size) { e.Width = r.Width; e.Height = r.Height; }
        }

        // deslize para fora da tela, sempre positivo (0 = no lugar)
        double SlideV { get { return edge == "left" ? -slide.X : edge == "right" ? slide.X : slide.Y; } }

        void SetSlide(double v)
        {
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.X = edge == "left" ? -v : edge == "right" ? v : 0;
            slide.Y = Side ? 0 : v;
        }

        // posicao do cursor nas contas do Dock
        double Along(POINT p) { return (Side ? p.Y : p.X) / scale - monStart; }
        double Across(POINT p) { return WinH - DockMonitors.Distance(edgePx, edge, p) / scale; }

        // borda do Dock que contem o elemento (popups abrem para dentro da tela)
        public static string EdgeOf(DependencyObject o)
        {
            var d = GetWindow(o) as DockWindow;
            return d != null ? d.edge : "bottom";
        }
        readonly List<DockItem> list = new List<DockItem>();
        DockItem launcher, trash;
        IntPtr hwnd;
        AppBar appBar;
        Backdrop backdrop;
        bool realGlass, sliding;
        readonly Canvas shadowHost = new Canvas();
        double pillRadius;
        bool animating, hovering, hiddenForFullscreen, autoHidden;
        DateTime lastFrame;
        double pillX, pillY, pillW;
        DispatcherTimer tick, hover;
        int tickCount;
        bool trashFull, trashBusy;
        DockItem dropTarget;

        // ---- varios monitores: o Dock principal (Instance, criado pelo App) cuida dos extras, um por monitor.
        // device = monitor deste Dock (null = o principal). Ajustes sao globais: Configure/Rebuild/... no
        // principal valem para todos.
        string device;
        readonly bool main;
        readonly List<DockWindow> extras = new List<DockWindow>();
        DispatcherTimer reconfigure;
        Action onWatch, onWindows;

        public DockWindow() : this(null, true) { }

        DockWindow(string device, bool main)
        {
            this.device = device;
            this.main = main;
            if (main) Instance = this;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Title = "Prisma Dock";
            AllowDrop = true;
            UseLayoutRounding = true;
            FontFamily = Theme.Font;

            RenderOptions.SetBitmapScalingMode(glass, BitmapScalingMode.Linear);
            glass.Stretch = Stretch.Fill;

            shadow.Background = Theme.B(0x000000, 255);
            shadow.Effect = Ui.Shadow(34, 8, 0.45);
            tint.Background = Theme.B(0x0E0D14, 120);
            grain.Background = Glass.NoiseBrush();
            sheen.Background = Glass.Sheen();
            rim.BorderBrush = Glass.Rim();
            rim.BorderThickness = new Thickness(1.1);
            inner.BorderBrush = Glass.InnerRim();
            inner.BorderThickness = new Thickness(1);
            foreach (var b in new[] { tint, grain, sheen, rim, inner }) b.IsHitTestVisible = false;
            shadow.IsHitTestVisible = false;

            labelText = Ui.Text("", 12.5, Theme.TextBrush, FontWeights.Medium);
            label.Child = labelText;
            label.Padding = new Thickness(10, 5, 10, 6);
            label.CornerRadius = new CornerRadius(9);
            label.Background = Theme.B(0x16141D, 235);
            label.BorderBrush = Theme.HairBrush;
            label.BorderThickness = new Thickness(1);
            label.Opacity = 0;
            label.IsHitTestVisible = false;

            var tg = new TransformGroup();
            tg.Children.Add(bandShift);
            tg.Children.Add(slide);
            root.RenderTransform = tg;
            // a sombra fica num recorte que exclui o miolo da pilula: assim o vidro real nao escurece
            shadowHost.IsHitTestVisible = false;
            shadowHost.Children.Add(shadow);
            root.Children.Add(shadowHost);
            root.Children.Add(glass);
            root.Children.Add(tint);
            root.Children.Add(grain);
            root.Children.Add(sheen);
            root.Children.Add(rim);
            root.Children.Add(inner);
            root.Children.Add(items);
            root.Children.Add(label);
            Content = root;

            // area "viva" da pilula: recebe clique direito e soltar arquivos
            tint.IsHitTestVisible = true;
            tint.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenMenu(BackgroundMenu(), Unmap(e.GetPosition(root)).X); };

            MouseEnter += delegate { StartAnim(); };
            MouseMove += delegate { StartAnim(); };
            MouseLeave += delegate { StartAnim(); };
            DragOver += OnDragOver;
            DragLeave += delegate { SetDropTarget(null); };
            Drop += OnDrop;
            SourceInitialized += OnSourceInitialized;
        }

        void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            WindowTracker.Own.Add(hwnd);
            var src = HwndSource.FromHwnd(hwnd);
            scale = src.CompositionTarget.TransformToDevice.M11;
            src.AddHook(WndProc);
            appBar = new AppBar(hwnd);
            appBar.FullscreenChanged += delegate(bool fs) { CheckFullscreen(); };
            // vidro de verdade: desfoca o que estiver atras do Dock (pagina, app ou desktop)
            try
            {
                backdrop = new Backdrop();
                backdrop.Show();
                realGlass = backdrop.Ok;
                if (!realGlass) { backdrop.Close(); backdrop = null; }
            }
            catch (Exception ex) { Log.Write("dock vidro: " + ex.Message); backdrop = null; realGlass = false; }
            IsVisibleChanged += delegate { SyncBackdrop(true); };
            onWatch = delegate { CheckFullscreen(); };
            FullscreenWatch.Changed += onWatch;
            FullscreenWatch.Start();
            onWindows = delegate
            {
                CheckFullscreen();
                // janela que acabou de entrar em tela cheia: nao traz o Dock de volta por cima dela
                if (Popups.AnyOpen || hiddenForFullscreen || !IsVisible || (fsConfirm != null && fsConfirm.IsEnabled)) return;
                Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
                SyncBackdrop(true);
            };
            WindowTracker.Changed += onWindows;
            if (main) Configure(); else ConfigureSelf();
            tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            tick.Tick += delegate { OnTick(); };
            tick.Start();
            hover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            hover.Tick += delegate { AutoHideTick(); };
            hover.Start();
        }

        static readonly uint TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Native.WM_MOUSEACTIVATE) { handled = true; return new IntPtr(Native.MA_NOACTIVATE); }
            if (appBar != null && msg == appBar.CallbackMessage) { appBar.Handle(w, l); handled = true; return IntPtr.Zero; }
            if (msg == TaskbarCreated)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                t.Tick += delegate { t.Stop(); if (App.TakeOver) ExplorerTaskbar.Hide(); RequestConfigure(); };
                t.Start();
            }
            // monitor ligado/desligado, resolucao ou escala: refaz todos os Docks (uma vez so, mesmo vindo de varios)
            if (msg == Native.WM_DISPLAYCHANGE || msg == 0x02E0 /* WM_DPICHANGED */) RequestConfigure();
            if (msg == Native.WM_SETTINGCHANGE && (w.ToInt64() == 0x14 || w.ToInt64() == 0x2F)) Dispatcher.BeginInvoke(new Action(RefreshGlass), DispatcherPriority.Background);
            return IntPtr.Zero;
        }

        // ------------------------------------------------------------ geometria / posicao
        // ajustes sao globais: no principal, refaz ele, cria/fecha os Docks dos outros monitores e refaz os extras
        public void Configure()
        {
            if (!main && Instance != null) { Instance.Configure(); return; }
            DockMonitors.Forget();
            var mons = DockMonitors.All();
            if (DockMonitors.Mode != "mouse" || !mons.Any(m => (device == null ? m.Primary : m.Device == device) && !DockMonitors.Off(m)))
                device = DockMonitors.MainDevice(DockMonitors.Mode, mons);
            ConfigureSelf();
            if (main) SyncMonitors();
            foreach (var d in extras) d.ConfigureSelf();
        }

        void RequestConfigure()
        {
            var m = main || Instance == null ? this : Instance;
            if (m.reconfigure == null)
            {
                m.reconfigure = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
                m.reconfigure.Tick += delegate { m.reconfigure.Stop(); m.Configure(); };
            }
            m.reconfigure.Stop();
            m.reconfigure.Start();
        }

        // um Dock extra para cada monitor que nao e o principal (modo "todos os monitores")
        void SyncMonitors()
        {
            if (App.RenderOnly) return;
            var want = DockMonitors.Extras(DockMonitors.Mode, DockMonitors.All(), device);
            foreach (var d in extras.Where(x => !want.Contains(x.device)).ToList())
            {
                extras.Remove(d);
                try { d.Close(); } catch (Exception ex) { Log.Write("dock extra: " + ex.Message); }
            }
            foreach (var dev in want)
            {
                if (extras.Any(x => x.device == dev)) continue;
                var d = new DockWindow(dev, false);
                extras.Add(d);
                d.Show();   // OnSourceInitialized faz o ConfigureSelf
            }
        }

        void ConfigureSelf()
        {
            ApplyLook();
            Geometry(Config.S.IconSize);
            RefreshGlassSelf();
            RebuildSelf();
            // nao coube? encolhe os icones (como o macOS) e, se ainda faltar espaco, tira widgets do fim da lista
            double size; int hide;
            Plan(out size, out hide);
            for (int i = 0; i < 3 && size < S; i++)
            {
                Geometry(size);
                RefreshGlassSelf();
                RebuildSelf();
                Plan(out size, out hide);
            }
            Squeeze(hide);
            Layout();
        }

        static double Magnified(double s) { return Config.S.Magnify ? Math.Round(s * 1.42) : s; }

        void Geometry(double size)
        {
            S = size;
            MaxS = Magnified(S);
            PillH = S + PadY * 2;
            var mi = DockMonitors.Find(device);
            string e = DockMonitors.Edge(mi);
            if (e != edge)
            {
                double v = SlideV;
                edge = e;
                SetSlide(v);
                lastPillX = double.NaN;
            }
            // espaco para o rotulo: em cima do icone, ou ao lado quando o Dock esta em pe
            WinH = PillH + BottomMargin + (MaxS - S) + (Side ? SideLabel + 24 : 52);
            monitor = mi.Bounds;
            onPrimary = mi.Primary;
            edgePx = DockMonitors.EdgeOf(App.TakeOver ? monitor : mi.Work, edge);
            WinW = (Side ? monitor.Height : monitor.Width) / scale;
            monStart = (Side ? monitor.Top : monitor.Left) / scale;
            bandX = -1;
            if (Side)
            {
                Left = edgePx / scale - (edge == "right" ? WinH : 0);
                Width = WinH;
                root.Width = WinH; root.Height = WinW;
            }
            else
            {
                Top = edgePx / scale - WinH;
                Height = WinH;
                root.Width = WinW; root.Height = WinH;
            }
            FitBand();
            // por padrao o Dock flutua sobre as janelas (como no macOS); reservar a faixa e opcional
            if (App.TakeOver && !Config.S.AutoHide && Config.S.ReserveDockSpace)
                appBar.Reserve((int)Math.Ceiling((PillH + BottomMargin + 4) * scale), monitor, edge == "left" ? Native.ABE_LEFT : edge == "right" ? Native.ABE_RIGHT : Native.ABE_BOTTOM);
            else if (appBar != null) appBar.Remove();
        }

        // ------------------------------------------------------------ caber no monitor
        const double SmallIcon = 36, MinIcon = 20;

        static bool Shown(DockItem it) { return !it.Squeezed && (it.Kind != ItemKind.Widget || it.Widget.Wanted); }

        // comprimento livre: sobra uma margem nas pontas (a pilula nao cresce com o mouse em cima)
        double Room(double s) { return WinW - 48; }

        double FitSize(double want, int hide)
        {
            for (double s = want; s >= MinIcon; s--) if (RestWidth(s, hide) <= Room(s)) return s;
            return 0;
        }

        // tamanho dos icones e quantos widgets ficam de fora. Encolhe ate 36, depois tira widgets, e so com todos
        // fora (muitos apps abertos) encolhe mais: nada fica cortado na borda da tela.
        void Plan(out double size, out int hide)
        {
            double want = Config.S.IconSize, soft = Math.Min(want, SmallIcon);
            int n = list.Count(i => i.Kind == ItemKind.Widget && i.Widget.Wanted);
            for (hide = 0; hide <= n; hide++)
            {
                size = FitSize(want, hide);
                if (size >= soft) return;
            }
            hide = n;
            size = Math.Max(MinIcon, FitSize(want, n));
        }

        bool Squeeze(int hide)
        {
            var ws = list.Where(i => i.Kind == ItemKind.Widget).ToList();
            int keep = ws.Count(i => i.Widget.Wanted) - hide;
            bool changed = false;
            foreach (var it in ws)
            {
                bool sq = it.Widget.Wanted && keep-- <= 0;
                if (it.Squeezed != sq) { it.Squeezed = sq; changed = true; }
            }
            // sem nenhum widget a vista, o separador deles tambem sai
            int first = list.FindIndex(i => i.Kind == ItemKind.Widget);
            if (first > 0 && list[first - 1].Kind == ItemKind.Separator)
            {
                bool sq = !ws.Any(Shown);
                if (list[first - 1].Squeezed != sq) { list[first - 1].Squeezed = sq; changed = true; }
            }
            return changed;
        }

        // comprimento da pilula em repouso se os icones tivessem tamanho s
        double RestWidth(double s) { return RestWidth(s, -1); }

        // hide: quantos widgets do fim da lista ficam de fora (-1 = como esta agora)
        double RestWidth(double s, int hide)
        {
            double x = 0;
            int n = 0, keep = list.Count(i => i.Kind == ItemKind.Widget && i.Widget.Wanted) - hide;
            bool none = keep <= 0;
            for (int i = 0; i < list.Count; i++)
            {
                var it = list[i];
                if (hide < 0) { if (!Shown(it)) continue; }
                else if (it.Kind == ItemKind.Widget) { if (!it.Widget.Wanted || keep-- <= 0) continue; }
                else if (it.Kind == ItemKind.Separator && none && i + 1 < list.Count && list[i + 1].Kind == ItemKind.Widget) continue;
                if (it.IconLike) x += s;
                else if (it.Kind == ItemKind.Widget) x += it.Widget.Width * s / S;
                else x += 1;
                n++;
            }
            return x + Math.Max(0, n - 1) * Gap + PadX * 2;
        }

        // cada Dock cabe no seu monitor: refaz quando apps abrem e fecham ou um widget aparece (musica, lembrete)
        void Refit()
        {
            double size; int hide;
            Plan(out size, out hide);
            // 1 px de diferenca e so arredondamento da largura dos widgets
            if (size != S && !(Math.Abs(size - S) <= 1 && RestWidth(S, hide) <= Room(S))) { ConfigureSelf(); return; }
            if (Squeeze(hide)) { FitBand(); Layout(); }
        }

        public void RefreshGlass()
        {
            if (!main && Instance != null) { Instance.RefreshGlass(); return; }
            RefreshGlassSelf();
            foreach (var d in extras) d.RefreshGlassSelf();
        }

        void RefreshGlassSelf()
        {
            // estilos sem desfoque (flutuante, solida) nao precisam do vidro nem do papel de parede
            if (realGlass || !look.Blur)
            {
                glass.Source = null;
                glass.Visibility = Visibility.Collapsed;
                tint.Background = look.Tint(realGlass || !look.Blur);
                Layout();
                return;
            }
            var img = Glass.Wallpaper(monitor.Width, monitor.Height);
            glass.Source = img;
            glass.Visibility = Visibility.Visible;
            glass.Width = monitor.Width / scale;
            glass.Height = monitor.Height / scale;
            Canvas.SetLeft(glass, Side ? monitor.Left / scale - Left : 0);
            Canvas.SetTop(glass, Side ? 0 : monitor.Top / scale - Top);
            if (img == null) tint.Background = Theme.B(0x16141D, 235);
            else tint.Background = look.Tint(false);
            Layout();
        }

        // ------------------------------------------------------------ estilo (Personalizar > Dock)
        DockLook look = DockLook.For(null);
        System.Windows.Media.Effects.DropShadowEffect iconShadow;

        void ApplyLook()
        {
            look = DockLook.For(Config.S.DockStyle);
            PadX = look.PadX; PadY = look.PadY; Gap = look.Gap; BottomMargin = look.Bottom;
            // cantos de pilula: as pontas sao meio circulo, entao o primeiro e o ultimo icone precisam de mais respiro
            if (look.RimBrush != null && DockLook.RadiusFor(look, Config.S.DockCorners) >= 0.45) PadX = Math.Max(PadX, PadY + 7);
            shadow.Effect = look.PillShadow();
            shadow.Visibility = shadow.Effect != null ? Visibility.Visible : Visibility.Collapsed;
            grain.Visibility = look.Grain ? Visibility.Visible : Visibility.Collapsed;
            sheen.Visibility = look.Sheen ? Visibility.Visible : Visibility.Collapsed;
            rim.BorderBrush = look.RimBrush;
            rim.Visibility = look.RimBrush != null ? Visibility.Visible : Visibility.Collapsed;
            inner.Visibility = look.Inner ? Visibility.Visible : Visibility.Collapsed;
            if (look.IconShadow && iconShadow == null) { iconShadow = Ui.Shadow(12, 3, 0.55); iconShadow.Freeze(); }
            lastPillX = double.NaN; // forca refazer a geometria da pilula
            SyncBackdrop();
        }

        // ------------------------------------------------------------ itens
        public void Rebuild()
        {
            if (!main && Instance != null) { Instance.Rebuild(); return; }
            RebuildSelf();
            Refit();
            foreach (var d in extras) { d.RebuildSelf(); d.Refit(); }
        }

        void RebuildSelf()
        {
            foreach (var it in list) if (it.Widget != null) it.Widget.Visibility = Visibility.Collapsed;
            list.Clear();
            items.Children.Clear();

            launcher = NewIcon(ItemKind.Launcher, "Buscar  ·  tecla Win", null);
            launcher.Icon.Source = Assets.Logo();
            list.Add(launcher);
            if (Config.S.GamesInDock)
            {
                var games = NewIcon(ItemKind.Games, "Jogos", null);
                games.Icon.Source = Games.DockIcon();
                list.Add(games);
            }

            foreach (var p in Config.S.Pins)
            {
                bool isDir = p.Target != null && Directory.Exists(p.Target);
                var it = NewIcon(isDir ? ItemKind.Folder : ItemKind.App, p.Name, p.Target);
                it.Pin = p; it.Exe = p.Exe; it.Aumid = p.Aumid;
                LoadIcon(it, p.Target);
                list.Add(it);
            }
            SyncRunning(false);

            var ws = new List<DockItem>();
            foreach (var id in Config.S.Widgets)
            {
                var w = DockWidget.Create(id, S);
                if (w == null) continue;
                var it = new DockItem { Kind = ItemKind.Widget, Widget = w, Name = DockWidget.Title(id) };
                it.Visual = new Grid();
                it.Visual.Children.Add(w);
                it.Size = S;
                var wi = it;
                it.Visual.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; HideLabel(); OpenMenu(WidgetMenu(wi.Widget), Center(wi)); };
                if (Side)
                {
                    // Dock em pe: o widget vira um quadrado do tamanho do icone; o nome aparece ao lado
                    w.Compact();
                    var self = it;
                    it.Visual.MouseEnter += delegate { ShowLabel(self); };
                    it.Visual.MouseLeave += delegate { HideLabel(); };
                }
                ws.Add(it);
            }
            if (ws.Count > 0) { list.Add(Separator()); list.AddRange(ws); }

            list.Add(Separator());
            trash = NewIcon(ItemKind.Trash, "Lixeira", RecycleBin);
            UpdateTrash(true);
            list.Add(trash);

            foreach (var it in list)
            {
                if (it.Visual != null) items.Children.Add(it.Visual);
                if (it.Dot != null) items.Children.Add(it.Dot);
                if (it.Line != null) items.Children.Add(it.Line);
            }
            foreach (var it in list) { it.Size = it.Goal = S; }
            Layout();
        }

        DockItem Separator()
        {
            var it = new DockItem { Kind = ItemKind.Separator };
            it.Line = new Rectangle { Width = 1, Fill = look.SepBrush, IsHitTestVisible = false };
            return it;
        }

        DockItem NewIcon(ItemKind kind, string name, string target)
        {
            var it = new DockItem { Kind = kind, Name = name, Target = target, Size = S, Goal = S };
            it.Visual = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            it.Icon = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(it.Icon, BitmapScalingMode.HighQuality);
            it.Icon.RenderTransform = it.Lift;
            it.Visual.Children.Add(it.Icon);
            bool bar = Config.S.DockIndicator == "bar";
            it.Dot = new Rectangle { Width = bar ? 14 : 4.5, Height = bar ? 3 : 4.5, Fill = Theme.B(0xFFFFFF, 190), Opacity = 0, IsHitTestVisible = false };
            it.Dot.RadiusX = it.Dot.RadiusY = it.Dot.Height / 2;
            if (Side) { double t = it.Dot.Width; it.Dot.Width = it.Dot.Height; it.Dot.Height = t; }
            if (look.IconShadow) it.Icon.Effect = iconShadow;
            var self = it;
            it.Visual.MouseEnter += delegate { ShowLabel(self); };
            it.Visual.MouseLeave += delegate { HideLabel(); };
            it.Visual.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Press(self, e); };
            it.Visual.MouseMove += delegate(object s, MouseEventArgs e) { PressMove(self, e); };
            it.Visual.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Release(self, e); };
            it.Visual.LostMouseCapture += delegate { EndPress(self); };
            it.Visual.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; HideLabel(); OpenMenu(ItemMenu(self), Center(self)); };
            return it;
        }

        void LoadIcon(DockItem it, string parsing)
        {
            int px = (int)Math.Min(256, Math.Ceiling(MaxS * scale * 1.1));
            px = px <= 64 ? 64 : (px <= 96 ? 96 : (px <= 128 ? 128 : 256));
            ImageSource img = null;
            // app empacotado aberto mas casado so pelo exe: prefere o icone do pacote (sem a placa colorida)
            if (it.Aumid != null && it.Aumid.IndexOf('!') > 0 && (parsing == null || !parsing.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)))
                img = Icons.Get("shell:AppsFolder\\" + it.Aumid, px, Icons.ICONONLY);
            if (img == null) img = Icons.Get(parsing, px, Icons.ICONONLY);
            if (img == null && it.Exe != null) img = Icons.Get(it.Exe, px, Icons.ICONONLY);
            it.Icon.Source = img;
        }

        // Casa janelas abertas com os fixados e acrescenta os apps abertos nao fixados.
        void SyncRunning(bool relayout)
        {
            var wins = WindowTracker.Windows;
            var used = new HashSet<IntPtr>();
            foreach (var it in list.Where(i => i.Kind == ItemKind.App && i.Pin != null))
            {
                it.Wins = wins.Where(w => Matches(it, w)).ToList();
                foreach (var w in it.Wins) used.Add(w.Hwnd);
            }
            var groups = new List<KeyValuePair<string, List<AppWindow>>>();
            if (Config.S.ShowRunning)
            {
                foreach (var w in wins)
                {
                    if (used.Contains(w.Hwnd)) continue;
                    string k = w.Key;
                    var g = groups.FirstOrDefault(x => x.Key == k);
                    if (g.Key == null) groups.Add(new KeyValuePair<string, List<AppWindow>>(k, new List<AppWindow> { w }));
                    else g.Value.Add(w);
                }
            }
            bool changed = false;
            var running = list.Where(i => i.Kind == ItemKind.App && i.Pin == null).ToList();
            foreach (var it in running)
            {
                var g = groups.FirstOrDefault(x => x.Key == it.GroupKey);
                if (g.Key == null)
                {
                    list.Remove(it);
                    items.Children.Remove(it.Visual);
                    items.Children.Remove(it.Dot);
                    changed = true;
                }
                else it.Wins = g.Value;
            }
            int insertAt = list.FindLastIndex(i => i.Kind == ItemKind.App || i.Kind == ItemKind.Folder || i.Kind == ItemKind.Launcher || i.Kind == ItemKind.Games) + 1;
            foreach (var g in groups)
            {
                if (list.Any(i => i.GroupKey == g.Key)) continue;
                var w = g.Value[0];
                var app = w.Aumid != null ? AppIndex.FindByAumid(w.Aumid) : null;
                if (app == null) app = AppIndex.FindByExe(w.Exe);
                string name = app != null ? app.Name : FriendlyName(w);
                var it = NewIcon(ItemKind.App, name, app != null ? app.Target : w.Exe);
                it.GroupKey = g.Key; it.Exe = w.Exe; it.Aumid = w.Aumid; it.Wins = g.Value;
                string parsing = app != null ? app.Target : (w.Aumid != null && (w.Exe == null || w.Exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) ? "shell:AppsFolder\\" + w.Aumid : w.Exe);
                LoadIcon(it, parsing);
                list.Insert(Math.Min(insertAt++, list.Count), it);
                if (relayout || items.Children.Count > 0)
                {
                    items.Children.Add(it.Visual);
                    items.Children.Add(it.Dot);
                }
                changed = true;
            }
            foreach (var it in list.Where(i => i.Kind == ItemKind.App))
            {
                bool active = it.Wins.Any(x => x.Hwnd == WindowTracker.Foreground);
                it.Dot.Fill = active ? Theme.AccentLightBrush : look.DotBrush;
                it.Dot.Opacity = it.Running && Config.S.DockIndicator != "none" ? 1 : 0;
                if (it.Running && it.Lift.Y != 0) it.Lift.BeginAnimation(TranslateTransform.YProperty, null);
                if (it.Running && it.Lift.X != 0) it.Lift.BeginAnimation(TranslateTransform.XProperty, null);
            }
            if (changed && relayout) Layout();
        }

        static string FriendlyName(AppWindow w)
        {
            try
            {
                if (w.Exe != null)
                {
                    var fv = FileVersionInfo.GetVersionInfo(w.Exe);
                    if (!string.IsNullOrWhiteSpace(fv.FileDescription)) return fv.FileDescription.Trim();
                    return System.IO.Path.GetFileNameWithoutExtension(w.Exe);
                }
            }
            catch { }
            return w.Title;
        }

        static readonly Dictionary<string, string> descCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static string Describe(string exe)
        {
            string d;
            if (descCache.TryGetValue(exe, out d)) return d;
            try { d = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch { d = null; }
            descCache[exe] = d;
            return d;
        }

        static bool Matches(DockItem it, AppWindow w)
        {
            if (it.Aumid != null && w.Aumid != null) return string.Equals(it.Aumid, w.Aumid, StringComparison.OrdinalIgnoreCase);
            if (it.Exe != null && w.Exe != null && string.Equals(it.Exe, w.Exe, StringComparison.OrdinalIgnoreCase)) return true;
            // processos auxiliares na pasta do app (ex.: steamwebhelper.exe dentro da pasta do Steam)
            if (it.Exe != null && w.Exe != null)
            {
                string dir = System.IO.Path.GetDirectoryName(it.Exe);
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                bool generic = dir.Length <= 3 || dir.StartsWith(win, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(dir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase);
                if (!generic && w.Exe.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            // app fixado so com AUMID (Discord, Spotify, Chrome...) e janela sem AUMID: casa pelo nome do exe/descricao
            if (w.Exe != null && it.Name != null)
            {
                string n = Providers.Norm(it.Name);
                string f = Providers.Norm(System.IO.Path.GetFileNameWithoutExtension(w.Exe));
                string desc = Describe(w.Exe);
                if (n == f || (desc != null && Providers.Norm(desc.Trim()) == n))
                {
                    it.Exe = w.Exe;
                    if (it.Pin != null && it.Pin.Exe == null) { it.Pin.Exe = w.Exe; Config.Save(); }
                    return true;
                }
            }
            return false;
        }

        public void OnWindowsChanged() { if (dragItem == null) { SyncRunning(true); Refit(); } foreach (var d in extras) d.OnWindowsChanged(); }

        // ------------------------------------------------------------ layout + ampliacao
        void Layout()
        {
            if (list.Count == 0) return;
            double x = 0;
            foreach (var it in list)
            {
                // so escreve a propriedade quando muda (Layout roda a cada quadro na ampliacao)
                var vis = Shown(it) ? Visibility.Visible : Visibility.Collapsed;
                var el = (FrameworkElement)it.Visual ?? it.Line;
                if (el.Visibility != vis) el.Visibility = vis;
                if (vis != Visibility.Visible) continue;
                it.X = x;
                double iw = ItemWidth(it);
                it.RestCenter = x + iw / 2;
                x += iw + Gap;
            }
            double content = x - Gap;
            pillW = content + PadX * 2;
            FitBand();
            pillX = Math.Round((WinW - pillW) / 2);
            pillY = WinH - BottomMargin - PillH;
            double radius = Math.Round(PillH * DockLook.RadiusFor(look, Config.S.DockCorners));

            bool same = pillX == lastPillX && pillW == lastPillW && pillY == lastPillY && radius == pillRadius && glassAt == GlassAt() && !double.IsNaN(lastPillX);
            if (!same) PlacePill(radius);
            SyncBackdrop();
            PlaceItems();
        }

        double lastPillX = double.NaN, lastPillW, lastPillY;
        Point glassAt;

        Point GlassAt()
        {
            double x = Canvas.GetLeft(glass), y = Canvas.GetTop(glass);
            return new Point(double.IsNaN(x) ? 0 : x, double.IsNaN(y) ? 0 : y);
        }

        // geometrias reaproveitadas quando a pilula muda de largura (app abriu, fechou)
        RectangleGeometry glassClip, holeClip, outerClip;
        Border[] pillLayers;

        void PlacePill(double radius)
        {
            lastPillX = pillX; lastPillW = pillW; lastPillY = pillY; glassAt = GlassAt();
            bool newRadius = radius != pillRadius;
            Rect pill = Map(pillX, pillY, pillW, PillH);
            if (pillLayers == null) pillLayers = new[] { shadow, tint, grain, sheen, rim };
            foreach (var b in pillLayers)
            {
                Put(b, pill, true);
                if (newRadius) b.CornerRadius = new CornerRadius(radius);
            }
            Put(inner, new Rect(pill.X + 1, pill.Y + 1, Math.Max(0, pill.Width - 2), Math.Max(0, pill.Height - 2)), true);
            if (newRadius) inner.CornerRadius = new CornerRadius(Math.Max(0, radius - 1));
            pillRadius = radius;
            if (glass.Visibility == Visibility.Visible)
            {
                if (glassClip == null) { glassClip = new RectangleGeometry(); glass.Clip = glassClip; }
                glassClip.Rect = new Rect(pill.X - glassAt.X, pill.Y - glassAt.Y, pill.Width, pill.Height);
                glassClip.RadiusX = glassClip.RadiusY = radius;
            }
            if (shadow.Visibility != Visibility.Visible) return;
            if (holeClip == null)
            {
                holeClip = new RectangleGeometry();
                outerClip = new RectangleGeometry();
                shadowHost.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, outerClip, holeClip);
            }
            shadowHost.Width = root.Width; shadowHost.Height = root.Height;
            outerClip.Rect = new Rect(-80, -80, root.Width + 160, root.Height + 160);
            holeClip.Rect = pill;
            holeClip.RadiusX = holeClip.RadiusY = radius;
        }

        void PlaceItems()
        {
            foreach (var it in list)
            {
                if (!Shown(it)) continue;
                double at = pillX + PadX + it.X + it.Slide;
                if (it.IconLike)
                {
                    double mid = it == dragItem ? dragAt : at + S / 2 + it.Push;
                    at = mid - it.Size / 2;
                    int z = it == dragItem ? 999 : (int)Math.Round(it.Size - S);   // o maior fica na frente dos vizinhos
                    if (Panel.GetZIndex(it.Visual) != z) Panel.SetZIndex(it.Visual, z);
                    Put(it.Visual, Map(at, pillY + PillH - PadY - it.Size, it.Size, it.Size), true);
                    var dot = Map(at + it.Size / 2, pillY + PillH - Math.Min(3.25, PadY * 0.5), 0, 0);
                    Canvas.SetLeft(it.Dot, dot.X - it.Dot.Width / 2);
                    Canvas.SetTop(it.Dot, dot.Y - it.Dot.Height / 2);
                }
                else if (it.Kind == ItemKind.Widget) Put(it.Visual, Map(at, pillY + PadY, ItemWidth(it), S), false);
                else if (it.Kind == ItemKind.Separator) Put(it.Line, Map(at, pillY + (PillH - S * 0.62) / 2, 1, S * 0.62), true);
            }
        }

        // largura da faixa: pilula + folga para sombra, rotulo e o icone ampliado da ponta
        void FitBand()
        {
            double want = Math.Min(WinW, Math.Ceiling(RestWidth(S) + (MaxS - S) * 2 + 300));
            double x = Math.Round((WinW - want) / 2);
            if (Math.Abs(want - bandW) < 1 && Math.Abs(x - bandX) < 1) return;
            bandW = want; bandX = x;
            if (Side) { Top = monStart + bandX; Height = bandW; bandShift.X = 0; bandShift.Y = -bandX; }
            else { Left = monStart + bandX; Width = bandW; bandShift.X = -bandX; bandShift.Y = 0; }
        }

        double ItemWidth(DockItem it)
        {
            if (it.Kind == ItemKind.Widget) return it.Widget.Width;
            if (it.Kind == ItemKind.Separator) return 1;
            return S;
        }

        double Center(DockItem it) { return pillX + PadX + it.RestCenter; }

        void StartAnim() { if (Config.S.Magnify) Animate(); }

        void Animate()
        {
            if (animating) return;
            animating = true;
            lastFrame = DateTime.UtcNow;
            CompositionTarget.Rendering += OnFrame;
        }

        POINT lastCursor;

        void OnFrame(object sender, EventArgs e)
        {
            var now = DateTime.UtcNow;
            double dt = Math.Min(0.05, (now - lastFrame).TotalSeconds);
            lastFrame = now;
            POINT p;
            Native.GetCursorPos(out p);
            bool still = p.X == lastCursor.X && p.Y == lastCursor.Y;
            lastCursor = p;
            double mx = Along(p), my = Across(p) - SlideV;
            hovering = mx >= pillX - 6 && mx <= pillX + pillW + 6 && my >= pillY - (MaxS - S) - 8 && my <= WinH;
            double k = 1 - Math.Exp(-dt * 22);
            bool settled, moved = Magnify(mx, hovering && Config.S.Magnify && !Popups.AnyOpen && dragItem == null, k, out settled);
            // nada mudou neste quadro: nao redesenha (a janela transparente seria refeita inteira)
            if (moved) PlaceItems();
            if (moved && label.Opacity > 0 && labelFor != null) PlaceLabel(labelFor);
            // parado: sai do laco de quadros, inclusive com o cursor em cima do Dock. Volta no MouseMove
            // (ou pelo AutoHideTick, se o cursor andar sem a janela perceber)
            if (settled && (!hovering || still))
            {
                animating = false;
                CompositionTarget.Rendering -= OnFrame;
            }
        }

        double hotAt, hotAmount;   // ultimo ponto do cursor e o quanto a ampliacao ja entrou (0 a 1)

        // Ampliacao com a pilula parada: o icone sob o cursor cresce para fora e os vizinhos abrem espaco usando so as
        // folgas entre eles. O empurrao some antes das pontas, entao nem a barra nem os widgets saem do lugar.
        bool Magnify(double at, bool on, double k, out bool settled)
        {
            bool moved = false;
            settled = true;
            if (on) hotAt = at;
            double want = on ? 1 : 0, was = hotAmount;
            hotAmount += (want - hotAmount) * k;
            if (Math.Abs(want - hotAmount) > 0.004) settled = false; else hotAmount = want;
            double sigma = S * 0.85, step = S + Gap, room = (MaxS - S) * 0.36;
            foreach (var it in list)
            {
                if (it.Slide != 0)
                {
                    it.Slide *= 1 - k;
                    if (Math.Abs(it.Slide) < 0.3) it.Slide = 0; else settled = false;
                    moved = true;
                }
                if (!it.IconLike) continue;
                double d = Center(it) - hotAt;
                it.Goal = on ? S + (MaxS - S) * Math.Exp(-(d * d) / (2 * sigma * sigma)) : S;
                double size = it.Size + (it.Goal - it.Size) * k;
                if (Math.Abs(it.Goal - size) > 0.15) settled = false; else size = it.Goal;
                double t = Math.Abs(d) / step, push = hotAmount * room * Math.Sign(d) * t * Math.Exp(1 - t);
                if (size != it.Size || Math.Abs(push - it.Push) > 0.02) moved = true;
                it.Size = size; it.Push = push;
            }
            return moved || was != hotAmount;
        }

        // ------------------------------------------------------------ reordenar arrastando
        DockItem pressItem, dragItem;
        Point pressAt;
        double dragAt;

        static bool Movable(DockItem it) { return it.Kind == ItemKind.App || it.Kind == ItemKind.Folder; }

        void Press(DockItem it, MouseButtonEventArgs e)
        {
            pressItem = it;
            pressAt = Unmap(e.GetPosition(root));
            it.Icon.Opacity = 0.72;
            it.Visual.CaptureMouse();
        }

        void PressMove(DockItem it, MouseEventArgs e)
        {
            if (pressItem != it || e.LeftButton != MouseButtonState.Pressed) return;
            var p = Unmap(e.GetPosition(root));
            if (dragItem == null)
            {
                if (!Movable(it) || Math.Abs(p.X - pressAt.X) < 7) return;
                dragItem = it;
                HideLabel();
            }
            DragTo(p.X);
        }

        void Release(DockItem it, MouseButtonEventArgs e)
        {
            if (pressItem != it) return;
            bool drag = dragItem != null;
            var p = e.GetPosition(it.Visual);
            bool over = p.X >= 0 && p.Y >= 0 && p.X <= it.Visual.ActualWidth && p.Y <= it.Visual.ActualHeight;
            it.Visual.ReleaseMouseCapture();   // LostMouseCapture termina o arrasto
            if (!drag && over) Click(it);
        }

        void DragTo(double at)
        {
            dragAt = at;
            var row = list.Where(i => Movable(i) && Shown(i)).ToList();
            int from = row.IndexOf(dragItem);
            if (from < 0) return;
            int to = (int)Math.Round((at - pillX - PadX - row[0].X - S / 2) / (S + Gap));
            to = Math.Max(0, Math.Min(row.Count - 1, to));
            if (to != from)
            {
                var old = row.ToDictionary(i => i, i => i.X + i.Slide);
                int pos = list.IndexOf(row[to]);
                list.Remove(dragItem);
                list.Insert(pos, dragItem);
                Layout();
                foreach (var i in row) if (i != dragItem) i.Slide = old[i] - i.X;   // os outros deslizam ate o lugar novo
            }
            PlaceItems();
            Animate();
        }

        void EndPress(DockItem it)
        {
            it.Icon.Opacity = 1;
            if (pressItem == it) pressItem = null;
            if (dragItem != it) return;
            dragItem = null;
            if (!list.Contains(it)) return;
            it.Slide = dragAt - S / 2 - pillX - PadX - it.X;   // solta deslizando ate o lugar
            // app so aberto que foi parar no meio dos fixados: fixa ali
            if (it.Pin == null && list.Skip(list.IndexOf(it) + 1).Any(i => i.Pin != null))
            {
                it.Pin = new PinItem { Name = it.Name, Target = it.Target ?? it.Exe, Exe = it.Exe, Aumid = it.Aumid };
                it.GroupKey = null;
            }
            var pins = list.Where(i => i.Pin != null).Select(i => i.Pin).ToList();
            bool changed = !pins.SequenceEqual(Config.S.Pins);
            if (changed) { Config.S.Pins = pins; Config.Save(); }
            Animate();
            var m = main || Instance == null ? this : Instance;
            if (changed)
                foreach (var d in m.extras.Concat(new[] { m })) if (d != this) { d.RebuildSelf(); d.Refit(); }
            OnWindowsChanged();   // o que abriu ou fechou durante o arrasto
        }

        // ------------------------------------------------------------ rotulo (tooltip)
        DockItem labelFor;
        void ShowLabel(DockItem it)
        {
            if (Popups.AnyOpen || dragItem != null) return;
            labelFor = it;
            string n = it.Name;
            if (it.Kind == ItemKind.App && it.Wins.Count > 1) n += "  ·  " + it.Wins.Count + " janelas";
            labelText.Text = n;
            labelText.MaxWidth = Side ? SideLabel - 24 : double.PositiveInfinity;
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            PlaceLabel(it);
            label.BeginAnimation(OpacityProperty, Ui.Anim(1, 90, Ui.EaseOut));
        }

        void PlaceLabel(DockItem it)
        {
            double w = label.DesiredSize.Width, h = label.DesiredSize.Height;
            double la = Side ? h : w, lc = Side ? w : h;
            double at = Center(it) + it.Push - la / 2;
            Put(label, Map(Math.Max(4, Math.Min(WinW - la - 4, at)), pillY + PillH - PadY - it.Size - lc - 12, la, lc), false);
        }

        void HideLabel()
        {
            labelFor = null;
            label.BeginAnimation(OpacityProperty, Ui.Anim(0, 80, Ui.EaseOut));
        }

        // ------------------------------------------------------------ cliques
        void Click(DockItem it)
        {
            HideLabel();
            switch (it.Kind)
            {
                case ItemKind.Launcher: SearchWindow.Toggle(); return;
                case ItemKind.Games: Bounce(it); GamesWindow.Open(); return;
                case ItemKind.Trash: AppIndex.Open("explorer.exe", "shell:RecycleBinFolder"); return;
                case ItemKind.Folder: Stack.Open(it.Visual, it.Target); return;
                case ItemKind.App:
                    if (it.Running) WindowTracker.Toggle(it.Wins);
                    else { Bounce(it); AppIndex.Launch(it.Target ?? it.Exe); }
                    return;
            }
        }

        void Bounce(DockItem it)
        {
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1500) };
            double h = S * 0.42 * (edge == "left" ? -1 : 1);   // pula para dentro da tela
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-h, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(440)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-h * 0.6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(640)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(840)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(-h * 0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1160)), new BounceEase { EasingMode = EasingMode.EaseOut, Bounces = 1 }));
            it.Lift.BeginAnimation(Side ? TranslateTransform.XProperty : TranslateTransform.YProperty, a);
        }

        // ------------------------------------------------------------ menus
        // centralizado no ponto "at" (ao longo da borda), logo acima da pilula: os icones nunca ficam por cima do menu
        void OpenMenu(ContextMenu m, double at)
        {
            var p = Map(at, pillY, 0, 0);
            Point a = root.PointToScreen(new Point(p.X, p.Y));
            double x = a.X / scale, y = a.Y / scale;
            const double shadow = 14, air = 8;
            Popups.OpenMenu(m, delegate(Size s)
            {
                if (edge == "left") return new Point(x + air - shadow, y - s.Height / 2);
                if (edge == "right") return new Point(x - air + shadow - s.Width, y - s.Height / 2);
                return new Point(x - s.Width / 2, y - air + shadow - s.Height);
            });
            StartAnim();
        }

        ContextMenu WidgetMenu(DockWidget w)
        {
            var m = Menu();
            w.FillMenu(delegate(string text, Action run) { m.Items.Add(Item(text, delegate { run(); })); });
            if (m.Items.Count > 0) m.Items.Add(new System.Windows.Controls.Separator());
            m.Items.Add(Item("Tirar do Dock", delegate { Config.S.Widgets.Remove(w.Id); Config.Touch(); }));
            m.Items.Add(new System.Windows.Controls.Separator());
            m.Items.Add(Item("Personalizar Dock…", delegate { CustomizeWindow.Open(); }));
            return m;
        }

        ContextMenu Menu() { var m = new ContextMenu(); m.FontFamily = Theme.Font; m.Style = (Style)Application.Current.Resources["PrismaMenu"]; return m; }

        static MenuItem Item(string text, Action a) { return Item(text, a, false); }
        static MenuItem Item(string text, Action a, bool check)
        {
            var mi = new MenuItem();
            var g = new Grid { MinWidth = 190 };
            g.Children.Add(Ui.Text(text, 13, Theme.TextBrush, FontWeights.Medium));
            if (check) { var c = Ui.Glyph("\uE73E", 12, Theme.TextBrush); c.HorizontalAlignment = HorizontalAlignment.Right; g.Children.Add(c); }
            mi.Header = g;
            mi.Click += delegate { if (a != null) a(); };
            return mi;
        }

        ContextMenu ItemMenu(DockItem it)
        {
            var m = Menu();
            if (it.Kind == ItemKind.Launcher) return BackgroundMenu();
            if (it.Kind == ItemKind.Games)
            {
                m.Items.Add(Item("Abrir Jogos", delegate { GamesWindow.Open(); }));
                m.Items.Add(Item(Modes.Quiet ? "Sair do Modo Jogo" : "Modo Jogo", delegate { if (Modes.Quiet) Modes.Normal(); else Modes.Game(); }));
                m.Items.Add(new System.Windows.Controls.Separator());
                m.Items.Add(Item("Remover do Dock", delegate { Config.S.GamesInDock = false; Config.Save(); Rebuild(); }));
                return m;
            }
            if (it.Kind == ItemKind.Trash)
            {
                m.Items.Add(Item("Abrir Lixeira", delegate { Click(it); }));
                m.Items.Add(Item("Esvaziar Lixeira", delegate { Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0); UpdateTrash(true); }));
                return m;
            }
            if (it.Kind == ItemKind.Folder)
            {
                m.Items.Add(Item("Abrir no Explorador", delegate { AppIndex.Open(it.Target, null); }));
                m.Items.Add(Item("Remover do Dock", delegate { Unpin(it); }));
                return m;
            }
            foreach (var w in it.Wins.Take(8))
            {
                var win = w;
                string t = string.IsNullOrEmpty(w.Title) ? it.Name : w.Title;
                if (t.Length > 48) t = t.Substring(0, 46) + "…";
                m.Items.Add(Item(t, delegate { WindowTracker.Activate(win.Hwnd); }, win.Hwnd == WindowTracker.Foreground));
            }
            if (it.Wins.Count > 0) m.Items.Add(new System.Windows.Controls.Separator());
            if (it.Running) m.Items.Add(Item("Nova janela", delegate { Bounce(it); AppIndex.Launch(it.Target ?? it.Exe); }));
            else m.Items.Add(Item("Abrir", delegate { Click(it); }));
            if (it.Pin != null) m.Items.Add(Item("Remover do Dock", delegate { Unpin(it); }));
            else m.Items.Add(Item("Manter no Dock", delegate { PinRunning(it); }));
            if (it.Exe != null && File.Exists(it.Exe)) m.Items.Add(Item("Mostrar no Explorador", delegate { AppIndex.Open("explorer.exe", "/select,\"" + it.Exe + "\""); }));
            if (it.Running)
            {
                m.Items.Add(new System.Windows.Controls.Separator());
                m.Items.Add(Item(it.Wins.Count > 1 ? "Fechar todas as janelas" : "Fechar", delegate { foreach (var w in it.Wins) WindowTracker.Close(w.Hwnd); }));
            }
            return m;
        }

        public ContextMenu BackgroundMenu()
        {
            var m = Menu();
            m.Items.Add(Item("Personalizar Dock…", delegate { CustomizeWindow.Open(); }));
            m.Items.Add(new System.Windows.Controls.Separator());
            // vale so para o monitor deste Dock
            var here = DockMonitors.Find(device);
            m.Items.Add(Item("Dock embaixo", delegate { SetPlace(here, "bottom"); }, edge == "bottom"));
            m.Items.Add(Item("Dock à esquerda", delegate { SetPlace(here, "left"); }, edge == "left"));
            m.Items.Add(Item("Dock à direita", delegate { SetPlace(here, "right"); }, edge == "right"));
            if (DockMonitors.Mode == "all" && DockMonitors.All().Count(x => !DockMonitors.Off(x)) > 1)
                m.Items.Add(Item("Tirar deste monitor", delegate { SetPlace(here, "off"); }));
            m.Items.Add(new System.Windows.Controls.Separator());
            m.Items.Add(Item("Ampliação", delegate { Config.S.Magnify = !Config.S.Magnify; Config.Save(); Configure(); }, Config.S.Magnify));
            m.Items.Add(Item("Ocultar automaticamente", delegate { Config.S.AutoHide = !Config.S.AutoHide; Config.Save(); Configure(); }, Config.S.AutoHide));
            m.Items.Add(Item("Ilha no topo", delegate { Config.S.Island = !Config.S.Island; Config.Save(); Island.Instance.ApplyConfig(); }, Config.S.Island));
            m.Items.Add(Item("Mostrar apps abertos", delegate { Config.S.ShowRunning = !Config.S.ShowRunning; Config.Save(); Rebuild(); }, Config.S.ShowRunning));
            m.Items.Add(new System.Windows.Controls.Separator());
            m.Items.Add(Item("Instalar ferramentas (Prisma Hub)", delegate { App.RunHub(); }));
            m.Items.Add(Item("Reiniciar Prisma Shell", delegate { App.Restart(); }));
            m.Items.Add(Item("Sair da Prisma Shell", delegate { App.Quit(); }));
            return m;
        }

        // depois do menu fechar: Configure pode fechar esta janela (Dock tirado do monitor)
        void SetPlace(MonInfo m, string place)
        {
            DockMonitors.SetPlace(m, place);
            Dispatcher.BeginInvoke(new Action(delegate { if (Instance != null) Instance.Configure(); }), DispatcherPriority.Background);
        }

        void Unpin(DockItem it)
        {
            Config.S.Pins.Remove(it.Pin);
            Config.Touch();
        }

        void PinRunning(DockItem it)
        {
            Config.S.Pins.Add(new PinItem { Name = it.Name, Target = it.Target ?? it.Exe, Exe = it.Exe, Aumid = it.Aumid });
            Config.Touch();
        }

        public void PinPath(string path)
        {
            if (Config.S.Pins.Any(p => string.Equals(p.Target, path, StringComparison.OrdinalIgnoreCase))) return;
            string name = Directory.Exists(path) ? new DirectoryInfo(path).Name : System.IO.Path.GetFileNameWithoutExtension(path);
            string exe = path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path : null;
            Config.S.Pins.Add(new PinItem { Name = name, Target = path, Exe = exe });
            Config.Touch();
        }

        // ------------------------------------------------------------ arrastar e soltar
        DockItem HitItem(Point at)
        {
            var p = Unmap(at);
            foreach (var it in list)
            {
                if (!it.IconLike || it.Visual.Visibility != Visibility.Visible) continue;
                double left = pillX + PadX + it.X;
                if (p.X >= left - Gap / 2 && p.X <= left + S + Gap / 2 && p.Y >= pillY - (MaxS - S)) return it;
            }
            return null;
        }

        void SetDropTarget(DockItem it)
        {
            if (dropTarget == it) return;
            if (dropTarget != null) dropTarget.Icon.Opacity = 1;
            dropTarget = it;
            if (it != null) it.Icon.Opacity = 0.65;
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; return; }
            StartAnim();
            var it = HitItem(e.GetPosition(root));
            SetDropTarget(it);
            if (it == null) e.Effects = DragDropEffects.Link;
            else if (it.Kind == ItemKind.Trash) e.Effects = DragDropEffects.Move;
            else if (it.Kind == ItemKind.Folder) e.Effects = DragDropEffects.Move;
            else if (it.Kind == ItemKind.App && (it.Exe != null || it.Target != null)) e.Effects = DragDropEffects.Copy;
            else e.Effects = DragDropEffects.None;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            var it = dropTarget ?? HitItem(e.GetPosition(root));
            SetDropTarget(null);
            if (files == null || files.Length == 0) return;
            try
            {
                if (it == null) { foreach (var f in files) PinPath(f); return; }
                if (it.Kind == ItemKind.Trash)
                {
                    foreach (var f in files)
                    {
                        if (Directory.Exists(f)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    }
                    UpdateTrash(true);
                }
                else if (it.Kind == ItemKind.Folder)
                {
                    foreach (var f in files)
                    {
                        string dst = System.IO.Path.Combine(it.Target, System.IO.Path.GetFileName(f));
                        if (Directory.Exists(f)) Microsoft.VisualBasic.FileIO.FileSystem.MoveDirectory(f, dst, Microsoft.VisualBasic.FileIO.UIOption.AllDialogs);
                        else Microsoft.VisualBasic.FileIO.FileSystem.MoveFile(f, dst, Microsoft.VisualBasic.FileIO.UIOption.AllDialogs);
                    }
                }
                else if (it.Kind == ItemKind.App)
                {
                    string args = string.Join(" ", files.Select(f => "\"" + f + "\""));
                    string target = it.Exe ?? it.Target;
                    AppIndex.Open(target, args);
                    Bounce(it);
                }
            }
            catch (Exception ex) { Log.Write("drop: " + ex.Message); }
        }

        void TickOwn() { foreach (var it in list) if (it.Widget != null) { it.Widget.Tick(); it.Widget.TickMini(); } }
        public void TickWidgets() { TickOwn(); foreach (var d in extras) d.TickWidgets(); }

        // ------------------------------------------------------------ estado periodico
        void OnTick()
        {
            tickCount++;
            TickOwn();
            if (App.TakeOver) ExplorerTaskbar.Enforce();
            OnTickFullscreen();
            if (tickCount % 3 == 0) UpdateTrash(false);
            if (tickCount % 2 == 0 && dragItem == null)
            {
                bool layoutNeeded = list.Any(i => i.Kind == ItemKind.Widget && (Shown(i) != (i.Visual.Visibility == Visibility.Visible)));
                if (layoutNeeded) { Refit(); Layout(); }
            }
            SyncBackdrop(true); // mantem o desfoque logo abaixo do Dock na ordem das janelas
        }

        void UpdateTrash(bool force)
        {
            // consultar a lixeira pode demorar (varios discos): fora da thread da interface
            if (trashBusy) return;
            trashBusy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                bool full = false;
                try
                {
                    var info = new SHQUERYRBINFO();
                    info.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(SHQUERYRBINFO));
                    Native.SHQueryRecycleBin(null, ref info);
                    full = info.i64NumItems > 0;
                }
                catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    trashBusy = false;
                    if (!force && full == trashFull && trash.Icon.Source != null) return;
                    trashFull = full;
                    trash.Icon.Source = Assets.Trash(full);
                }));
            });
        }

        DispatcherTimer fsConfirm;

        // Tela cheia: chamado pelo tick de 1 s, pela troca/redimensionamento da janela em foco (FullscreenWatch)
        // e pelo aviso ABN_FULLSCREENAPP do AppBar. Esconde depois de uma confirmacao curta (telas passageiras,
        // como o recorte de tela, nao fazem o Dock piscar) e volta na hora quando sai da tela cheia.
        void CheckFullscreen()
        {
            // tela cheia e por monitor: video no monitor 2 esconde so o Dock do monitor 2
            bool fs = WindowTracker.FullscreenOn(monitor);
            if (fs && !hiddenForFullscreen)
            {
                if (fsConfirm == null)
                {
                    fsConfirm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
                    fsConfirm.Tick += delegate { fsConfirm.Stop(); if (WindowTracker.FullscreenOn(monitor)) SetFullscreenHidden(true); };
                }
                if (!fsConfirm.IsEnabled) fsConfirm.Start();
                return;
            }
            if (fsConfirm != null && !fs) fsConfirm.Stop();
            if (!fs && hiddenForFullscreen) { SetFullscreenHidden(false); return; }
            // seguranca: o Dock nunca fica sumido sem motivo
            if (!hiddenForFullscreen && !IsVisible) { Log.Write("dock: estava escondido sem motivo, mostrando de novo"); Show(); Layout(); }
        }

        void SetFullscreenHidden(bool hide)
        {
            if (hide == hiddenForFullscreen) return;
            hiddenForFullscreen = hide;
            if (hide) Hide(); else { Show(); Layout(); }
            SyncIsland();
        }

        // a Ilha e o painel de jogo ficam no monitor principal: refletem a tela cheia de la
        void SyncIsland()
        {
            if (!main) return;
            bool fs = onPrimary ? hiddenForFullscreen : WindowTracker.FullscreenForeground();
            if (fs != islandFullscreen)
            {
                islandFullscreen = fs;
                if (Island.Instance != null) Island.Instance.SetFullscreen(fs);
            }
            GameHud.Update(fs);
        }

        bool onPrimary = true, islandFullscreen;

        void OnTickFullscreen()
        {
            CheckFullscreen();
            SyncIsland();
            if (!Popups.AnyOpen && !hiddenForFullscreen && hwnd != IntPtr.Zero && tickCount % 3 == 0)
                Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // continua por cima (NOSIZE|NOMOVE|NOACTIVATE)
        }

        // "segue o mouse": encostou na borda do Dock (embaixo, esquerda ou direita) de outro monitor, o Dock vai para la (como no macOS).
        // A troca e feita escondida: desce no monitor antigo, muda de lugar fora da tela e so entao sobe no novo,
        // assim a reconstrucao (tamanho, icones, vidro) nunca aparece no meio do caminho.
        bool switching;
        int showTicks, hideTicks, followTicks;

        double HiddenY { get { return PillH + BottomMargin + 6; } }

        static System.Windows.Media.Animation.IEasingFunction SmoothOut { get { return new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }; } }
        static System.Windows.Media.Animation.IEasingFunction SmoothIn { get { return new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn }; } }

        bool FollowMouse(POINT p)
        {
            if (switching) return true;
            if (DockMonitors.Contains(monitor, p)) { followTicks = 0; return false; }
            var target = DockMonitors.At(p);
            if (target == null || DockMonitors.Off(target)) { followTicks = 0; return false; }
            string e = DockMonitors.Edge(target);
            if (DockMonitors.Distance(DockMonitors.EdgeOf(target.Bounds, e), e, p) > 3) { followTicks = 0; return false; }
            // borda entre dois monitores: so passar por ela nao conta, tem que parar um instante
            if (DockMonitors.Shared(target.Bounds, e, p) && ++followTicks < 4) return false;
            followTicks = 0;
            switching = true;
            string dev = target.Primary ? null : target.Device;
            if (IsVisible && !hiddenForFullscreen && SlideV < HiddenY - 1)
            {
                var down = Ui.Anim(HiddenY, 140, SmoothIn);
                down.Completed += delegate { MoveToMonitor(dev); };
                SlideTo(down);
            }
            else MoveToMonitor(dev);
            return true;
        }

        void MoveToMonitor(string dev)
        {
            try
            {
                StopSliding();
                SetSlide(WinH);
                if (backdrop != null && backdrop.IsVisible) backdrop.Hide();
                device = dev;
                hiddenForFullscreen = false;
                if (!IsVisible) Show();
                ConfigureSelf();
                SetSlide(HiddenY);
                if (App.TakeOver) ExplorerTaskbar.Enforce();
                CheckFullscreen();
                SyncIsland();
            }
            catch (Exception ex) { Log.Write("dock troca de monitor: " + ex.Message); }
            if (hiddenForFullscreen) { switching = false; return; }
            autoHidden = false;
            hideTicks = 0;
            // sobe depois do primeiro quadro ja no lugar novo
            Dispatcher.BeginInvoke(new Action(delegate
            {
                switching = false;
                SlideTo(Ui.Anim(0, 300, SmoothOut));
            }), DispatcherPriority.ContextIdle);
        }

        // lembrete, timer ou alarme: o Dock escondido aparece por alguns segundos para mostrar o widget piscando
        static DateTime callUntil;
        public static void CallAttention() { if (!Modes.Quiet) callUntil = DateTime.UtcNow.AddSeconds(8); }

        // o Dock esta na tela (e nao escondido embaixo da borda)? Animacoes continuas so rodam assim
        public static bool OnScreen(DependencyObject o)
        {
            var w = GetWindow(o);
            var d = w as DockWindow;
            return w != null && w.IsVisible && (d == null || !d.autoHidden);
        }

        // o cursor esta em cima de algum Dock?
        public static bool Hovered(POINT p)
        {
            if (Instance == null) return false;
            foreach (var d in Instance.extras.Concat(new[] { Instance }))
            {
                double a = d.Along(p), c = d.Across(p);
                if (d.IsVisible && DockMonitors.Contains(d.monitor, p) && a >= d.pillX - 6 && a <= d.pillX + d.pillW + 6 && c >= d.pillY - 24) return true;
            }
            return false;
        }

        void AutoHideTick()
        {
            POINT p;
            Native.GetCursorPos(out p);
            if (main && DockMonitors.Mode == "mouse" && FollowMouse(p)) return;
            if (switching) return;
            // ampliacao parada com o cursor em cima: se o cursor andou (ex.: saiu por uma area transparente), reavalia
            if (!animating && hovering && (p.X != lastCursor.X || p.Y != lastCursor.Y)) StartAnim();
            if (!Config.S.AutoHide || hiddenForFullscreen)
            {
                if (autoHidden) { autoHidden = false; SlideTo(Ui.Anim(0, 240, SmoothOut)); }
                return;
            }
            // escondido: aparece ao encostar na borda ou ao parar o mouse na faixa onde o Dock fica.
            // Nada e reservado na tela: as janelas ocupam tudo e o Dock so sobe por cima delas.
            int dist = DockMonitors.Distance(edgePx, edge, p);
            bool inMon = DockMonitors.Contains(monitor, p) && dist >= 0;
            bool atEdge = inMon && dist <= 3;
            double px = Along(p);
            bool overSpot = inMon && px >= pillX - 16 && px <= pillX + pillW + 16 && dist <= Math.Max(12, PillH * 0.4) * scale;
            bool calling = DateTime.UtcNow < callUntil;
            bool overDock = hovering || Popups.AnyOpen || dragItem != null || calling;
            // a barra do Windows (auto-ocultar) tenta subir quando o mouse encosta embaixo
            if (App.TakeOver && inMon && p.Y >= monitor.Bottom - 3) ExplorerTaskbar.Enforce();
            if (autoHidden)
            {
                showTicks = overSpot ? showTicks + 1 : 0;
                // borda colada em outro monitor: o mouse passa direto por ela, entao so conta se parar ali
                if (showTicks >= 2 || calling || (atEdge && !DockMonitors.Shared(monitor, edge, p)))
                {
                    autoHidden = false;
                    showTicks = 0; hideTicks = 0;
                    SlideTo(Ui.Anim(0, 260, SmoothOut));
                }
                return;
            }
            double my = Across(p);
            bool away = !overDock && !atEdge && (my < pillY - (MaxS - S) - 20 || !inMon || px < pillX - 40 || px > pillX + pillW + 40);
            hideTicks = away ? hideTicks + 1 : 0;
            // pequena folga para nao piscar quando o mouse sai e volta
            if (hideTicks >= 4)
            {
                autoHidden = true;
                hideTicks = 0; showTicks = 0;
                SlideTo(Ui.Anim(HiddenY, 220, SmoothIn));
            }
        }

        // ------------------------------------------------------------ vidro real (janela de desfoque abaixo da pilula)
        void SlideTo(System.Windows.Media.Animation.DoubleAnimation a)
        {
            if (edge == "left" && a.To.HasValue) a.To = -a.To.Value;
            a.Completed += delegate { StopSliding(); SyncBackdrop(); };
            if (!sliding && realGlass) { sliding = true; CompositionTarget.Rendering += OnSlideFrame; }
            slide.BeginAnimation(Side ? TranslateTransform.XProperty : TranslateTransform.YProperty, a);
        }

        void StopSliding()
        {
            if (!sliding) return;
            sliding = false;
            CompositionTarget.Rendering -= OnSlideFrame;
        }

        void OnSlideFrame(object s, EventArgs e) { SyncBackdrop(); }

        void SyncBackdrop() { SyncBackdrop(false); }

        // force: reafirma a ordem das janelas mesmo sem mudar de lugar (tick, troca de janela)
        void SyncBackdrop(bool force)
        {
            if (backdrop == null || !realGlass) return;
            if (!IsVisible || pillW <= 0 || !look.Blur || SlideV >= HiddenY - 1)
            {
                if (backdrop.IsVisible) backdrop.Hide();
                return;
            }
            Rect r = Map(pillX, pillY, pillW, PillH);
            int x = (int)Math.Round(Side ? (Left + r.X + slide.X) * scale : monitor.Left + r.X * scale);
            int y = (int)Math.Round(Side ? monitor.Top + r.Y * scale : (Top + r.Y + slide.Y) * scale);
            int w = (int)Math.Round(r.Width * scale), h = (int)Math.Round(r.Height * scale);
            // deslizando para fora: o vidro nao pode invadir o monitor vizinho
            int x2 = Math.Min(x + w, monitor.Right), y2 = Math.Min(y + h, monitor.Bottom);
            x = Math.Max(x, monitor.Left); y = Math.Max(y, monitor.Top);
            if (x2 <= x || y2 <= y) { if (backdrop.IsVisible) backdrop.Hide(); return; }
            if (!backdrop.IsVisible) { backdrop.Show(); force = true; }
            backdrop.Place(hwnd, x, y, x2 - x, y2 - y, (int)Math.Round(pillRadius * scale), force);
        }

        // --render-ui: o Dock num estilo, recortado em volta da pilula, sobre o papel de parede (sem mostrar a janela).
        // hoverAt >= 0 simula o cursor sobre o item de indice hoverAt (ampliacao).
        public static FrameworkElement SnapContent(string style, string indicator, string corners, int hoverAt, out double w, out double h) { return SnapContent(style, indicator, corners, hoverAt, null, out w, out h); }

        // device: monitor (null = principal), para conferir o Dock de outro monitor
        public static FrameworkElement SnapContent(string style, string indicator, string corners, int hoverAt, string device, out double w, out double h)
        {
            string os = Config.S.DockStyle, oi = Config.S.DockIndicator, oc = Config.S.DockCorners;
            Config.S.DockStyle = style; Config.S.DockIndicator = indicator; Config.S.DockCorners = corners;
            var prev = Instance;
            var d = new DockWindow(device, true);
            Instance = prev;
            d.scale = App.Scale;
            d.ConfigureSelf();
            // os 3 primeiros fixados "abertos" (o 2o em foco) para mostrar o indicador
            int n = 0;
            foreach (var it in d.list)
            {
                if (it.Kind != ItemKind.App || n >= 3) continue;
                it.Dot.Opacity = indicator == "none" ? 0 : 1;
                it.Dot.Fill = n == 1 ? Theme.AccentLightBrush : d.look.DotBrush;
                n++;
            }
            if (hoverAt >= 0 && d.MaxS > d.S)
            {
                var icons = d.list.Where(i => i.IconLike).ToList();
                bool ok;
                d.Magnify(d.Center(icons[Math.Min(hoverAt, icons.Count - 1)]), true, 1, out ok);
                d.Layout();
            }
            Config.S.DockStyle = os; Config.S.DockIndicator = oi; Config.S.DockCorners = oc;
            d.bandShift.X = d.bandShift.Y = 0;
            d.Content = null;
            double margin = 70;
            double len = Math.Ceiling(d.pillW + margin * 2), start = d.pillX - margin;
            w = d.Side ? d.WinH : len;
            h = d.Side ? len : d.WinH;
            var host = new Canvas { Width = w, Height = h, ClipToBounds = true };
            var wall = Wallpapers.CurrentThumb((int)(d.monitor.Width / d.scale));
            if (wall != null)
            {
                // mesmo lugar do vidro (que e o papel de parede desfocado): o monitor inteiro
                var bg = new Image { Source = wall, Width = d.monitor.Width / d.scale, Height = d.monitor.Height / d.scale, Stretch = Stretch.UniformToFill };
                Canvas.SetLeft(bg, d.Side ? d.monitor.Left / d.scale - d.Left : -start);
                Canvas.SetTop(bg, d.Side ? -start : d.monitor.Top / d.scale - d.Top);
                host.Children.Add(bg);
            }
            Canvas.SetLeft(d.root, d.Side ? 0 : -start);
            Canvas.SetTop(d.root, d.Side ? -start : 0);
            host.Children.Add(d.root);
            d.Close();
            return host;
        }

        protected override void OnClosed(EventArgs e)
        {
            foreach (var d in extras.ToList()) { try { d.Close(); } catch { } }
            extras.Clear();
            if (onWatch != null) FullscreenWatch.Changed -= onWatch;
            if (onWindows != null) WindowTracker.Changed -= onWindows;
            if (tick != null) tick.Stop();
            if (hover != null) hover.Stop();
            if (fsConfirm != null) fsConfirm.Stop();
            if (animating) { animating = false; CompositionTarget.Rendering -= OnFrame; }
            StopSliding();
            if (backdrop != null) { try { backdrop.Close(); } catch { } backdrop = null; }
            if (appBar != null) appBar.Remove();
            base.OnClosed(e);
        }
    }

    // ------------------------------------------------------------------ estilos do Dock
    // Cada estilo so muda medidas e pinceis; o desenho (pilula, vidro, itens) e o mesmo para todos.
    public class DockLook
    {
        public string Id = "glass";
        public double PadX = 10, PadY = 9, Gap = 7, Bottom = 8, Radius = 0.36;
        public bool Blur = true, Grain = true, Sheen = true, Inner = true, IconShadow;
        public uint TintRgb = 0x0E0D14;
        public byte TintReal = 168, TintWall = 120;   // alfa sobre o desfoque real / sobre o papel de parede
        public Brush RimBrush = Glass.Rim();
        public Brush SepBrush = Theme.B(0xFFFFFF, 46);
        public Brush DotBrush = Theme.B(0xFFFFFF, 170);
        public double ShadowBlur = 34, ShadowDepth = 8, ShadowOpacity = 0.45;
        public Color ShadowColor = Colors.Black;

        public static readonly string[][] All =
        {
            new[] { "glass", "Vidro" },
            new[] { "compact", "Compacta" },
            new[] { "floating", "Flutuante" },
            new[] { "solid", "Sólida" },
            new[] { "light", "Vidro claro" },
            new[] { "accent", "Destaque" },
        };

        public Brush Tint(bool real) { return Theme.B(TintRgb, real ? TintReal : TintWall); }

        public System.Windows.Media.Effects.DropShadowEffect PillShadow()
        {
            if (ShadowOpacity <= 0) return null;
            var e = Ui.Shadow(ShadowBlur, ShadowDepth, ShadowOpacity);
            e.Color = ShadowColor;
            e.Freeze();
            return e;
        }

        public static double RadiusFor(DockLook l, string corners)
        {
            switch (corners ?? "")
            {
                case "pill": return 0.5;
                case "soft": return 0.36;
                case "square": return 0.2;
                default: return l.Radius;
            }
        }

        // borda especular tingida na cor de destaque (Glass.AccentRim e fixa no violeta)
        static Brush AccentRim()
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            uint hi = Theme.Mix(Theme.AccentLightRgb, 0xFFFFFF, 0.45);
            g.GradientStops.Add(new GradientStop(Theme.C(hi, 235), 0));
            g.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentRgb, 120), 0.35));
            g.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentRgb, 90), 0.7));
            g.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentLightRgb, 200), 1));
            g.Freeze();
            return g;
        }

        public static DockLook For(string id)
        {
            var l = new DockLook();
            switch (id ?? "")
            {
                case "compact":
                    // mais justa: menos respiro em volta dos icones, sem textura
                    l.Id = id; l.PadX = 6; l.PadY = 5; l.Gap = 4; l.Bottom = 6; l.Radius = 0.3;
                    l.Grain = false; l.Inner = false; l.TintReal = 182; l.TintWall = 145;
                    l.ShadowBlur = 24; l.ShadowDepth = 6; l.ShadowOpacity = 0.35;
                    break;
                case "floating":
                    // so os icones, cada um com a propria sombra; o fundo invisivel ainda recebe o clique direito
                    l.Id = id; l.PadX = 6; l.PadY = 7; l.Gap = 9; l.Bottom = 4;
                    l.Blur = false; l.Grain = false; l.Sheen = false; l.Inner = false; l.IconShadow = true;
                    l.TintRgb = 0x000000; l.TintReal = 1; l.TintWall = 1;
                    l.RimBrush = null; l.ShadowOpacity = 0;
                    l.SepBrush = Theme.B(0xFFFFFF, 90); l.DotBrush = Theme.B(0xFFFFFF, 225);
                    break;
                case "solid":
                    // opaca, sem desfoque: a mais leve para a GPU
                    l.Id = id; l.Blur = false; l.Grain = false; l.Inner = false;
                    l.TintRgb = 0x141319; l.TintReal = 250; l.TintWall = 250;
                    l.RimBrush = Theme.B(0xFFFFFF, 24);
                    l.ShadowBlur = 30; l.ShadowDepth = 8; l.ShadowOpacity = 0.55;
                    break;
                case "light":
                    // vidro mais claro e transparente, borda mais acesa
                    l.Id = id; l.TintRgb = 0xFFFFFF; l.TintReal = 54; l.TintWall = 78;
                    l.SepBrush = Theme.B(0xFFFFFF, 110); l.DotBrush = Theme.B(0xFFFFFF, 235);
                    l.ShadowBlur = 30; l.ShadowDepth = 8; l.ShadowOpacity = 0.28;
                    break;
                case "accent":
                    // vidro com borda e brilho na cor de destaque
                    l.Id = id; l.TintRgb = Theme.Mix(0x0E0D14, Theme.AccentRgb, 0.16); l.TintReal = 172; l.TintWall = 130;
                    l.RimBrush = AccentRim(); l.Inner = false;
                    l.ShadowColor = Theme.Accent; l.ShadowBlur = 26; l.ShadowDepth = 0; l.ShadowOpacity = 0.6;
                    l.DotBrush = Theme.B(Theme.Mix(Theme.AccentLightRgb, 0xFFFFFF, 0.5), 220);
                    break;
            }
            return l;
        }

        // Veste uma borda com o estilo (miniaturas em Personalizar). h = altura da pilula.
        public static void Dress(Border b, string id, double h)
        {
            var l = For(id);
            b.CornerRadius = new CornerRadius(Math.Round(h * RadiusFor(l, Config.S.DockCorners)));
            b.Background = l.Blur ? Theme.B(l.TintRgb, (byte)Math.Min(255, l.TintWall + 22)) : (l.TintReal <= 1 ? (Brush)Brushes.Transparent : l.Tint(true));
            b.BorderBrush = l.RimBrush;
            b.BorderThickness = new Thickness(l.RimBrush != null ? 1 : 0);
            var fx = l.PillShadow();
            if (fx != null) { fx = fx.Clone(); fx.BlurRadius = Math.Min(fx.BlurRadius, h * 0.7); fx.ShadowDepth = Math.Min(fx.ShadowDepth, h * 0.12); }
            b.Effect = fx;
        }

        // Grade de miniaturas: um vidro em cima do papel de parede para cada estilo.
        public static FrameworkElement Picker(ImageSource wall, Action changed)
        {
            var wrap = new WrapPanel();
            string cur = For(Config.S.DockStyle).Id;
            foreach (var s in All)
            {
                string id = s[0];
                bool on = id == cur;
                var scene = new Grid { Width = 82, Height = 56, ClipToBounds = true };
                scene.Children.Add(new Border { CornerRadius = new CornerRadius(11), Background = wall != null ? (Brush)new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : Theme.B(0x2A2733, 255) });
                scene.Children.Add(new Border { CornerRadius = new CornerRadius(11), Background = new LinearGradientBrush(Theme.C(0x000000, 20), Theme.C(0x000000, 110), 90) });
                var l = For(id);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(l.PadX * 0.5 + 3, l.PadY * 0.5 + 2, l.PadX * 0.5 + 3, l.PadY * 0.5 + 2) };
                uint[] colors = { Theme.AccentRgb, 0x3DDC97, 0xFFB648, 0x4DA3FF };
                for (int i = 0; i < colors.Length; i++)
                {
                    var ic = new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(3), Background = Theme.B(colors[i], 255), Margin = new Thickness(i == 0 ? 0 : Math.Max(2, l.Gap * 0.45), 0, 0, 0) };
                    if (l.IconShadow) ic.Effect = Ui.Shadow(4, 1, 0.6);
                    row.Children.Add(ic);
                }
                var pill = new Border { Child = row, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 7) };
                Dress(pill, id, 11 + l.PadY + 4);
                scene.Children.Add(pill);
                var frame = new Border { CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2), Padding = new Thickness(2), BorderBrush = on ? Theme.AccentBrush : Brushes.Transparent, Child = scene };
                var name = Ui.Text(s[1], 12, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.Margin = new Thickness(0, 5, 0, 0);
                var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                cell.Children.Add(frame);
                cell.Children.Add(name);
                cell.MouseLeftButtonUp += delegate
                {
                    if (Config.S.DockStyle == id) return;
                    Config.S.DockStyle = id;
                    Config.Save();
                    if (DockWindow.Instance != null) DockWindow.Instance.Configure();
                    if (changed != null) changed();
                };
                wrap.Children.Add(cell);
            }
            return wrap;
        }
    }

    // ------------------------------------------------------------------ painel de vidro reutilizavel
    public static class GlassPanel
    {
        public static Grid Build(ImageSource backdrop, double radius, Color tintColor, UIElement content)
        {
            var g = new Grid();
            var bg = new Border { CornerRadius = new CornerRadius(radius) };
            if (backdrop != null)
            {
                var ib = new ImageBrush(backdrop) { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(ib, BitmapScalingMode.Linear);
                bg.Background = ib;
            }
            else bg.Background = Theme.B(0x16141D, 255);
            g.Children.Add(bg);
            g.Children.Add(new Border { CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(tintColor) });
            g.Children.Add(new Border { CornerRadius = new CornerRadius(radius), Background = Glass.NoiseBrush() });
            g.Children.Add(new Border { CornerRadius = new CornerRadius(radius), Background = Glass.Sheen() });
            g.Children.Add(Glass.Liquid(radius));
            if (content != null) g.Children.Add(content);
            return g;
        }
    }

    // ------------------------------------------------------------------ popup de vidro acima do Dock
    public static class GlassPopup
    {
        static Popup current;
        static FrameworkElement openFor, closedFor;
        static DateTime closedAt;
        public static bool IsOpen { get { return current != null && current.IsOpen; } }

        // Canto (em DIP) de um painel w x h ao lado da ancora, para dentro da tela, no monitor do proprio Dock.
        public static string Place(FrameworkElement anchor, double w, double h, out double left, out double top)
        {
            string edge = DockWindow.EdgeOf(anchor);
            double scale = App.Scale, aw = anchor.ActualWidth, ah = anchor.ActualHeight;
            Point a = anchor.PointToScreen(edge == "left" ? new Point(aw, ah / 2) : edge == "right" ? new Point(0, ah / 2) : new Point(aw / 2, 0));
            Point c = anchor.PointToScreen(new Point(aw / 2, ah / 2));
            var at = DockMonitors.At(new POINT { X = (int)c.X, Y = (int)c.Y });
            RECT work;
            RECT mon = at != null ? at.Bounds : Native.PrimaryMonitor(out work);
            left = edge == "left" ? a.X / scale + 16 : edge == "right" ? a.X / scale - w - 16 : a.X / scale - w / 2;
            top = edge == "bottom" ? a.Y / scale - h - 16 : a.Y / scale - h / 2;
            left = Math.Max(mon.Left / scale + 8, Math.Min(mon.Right / scale - w - 8, left));
            top = Math.Max(mon.Top / scale + 8, Math.Min(mon.Bottom / scale - h - 8, top));
            return edge;
        }

        public static void Open(FrameworkElement anchor, FrameworkElement content, double w, double h)
        {
            // clicar de novo no mesmo widget fecha: o painel sumiu ao apertar o botao, e soltar nao pode reabrir
            if (IsOpen && openFor == anchor) { CloseAll(); return; }
            if (closedFor == anchor && (DateTime.UtcNow - closedAt).TotalMilliseconds < 600) { closedFor = null; return; }
            CloseAll();
            double scale = App.Scale;
            double left, top;
            string edge = Place(anchor, w, h, out left, out top);
            var snap = Glass.Snapshot((int)(left * scale), (int)(top * scale), (int)(w * scale), (int)(h * scale));
            var panel = GlassPanel.Build(snap, 18, Theme.C(0x0E0D14, 150), content);
            panel.Width = w; panel.Height = h;
            var shadowHost = new Border { Child = panel, Margin = new Thickness(24), Effect = Ui.Shadow(30, 10, 0.5), CornerRadius = new CornerRadius(18) };
            var p = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = true,   // quem fecha e o Popups, que tambem ve cliques em outros programas
                Placement = PlacementMode.Absolute,
                HorizontalOffset = left - 24,
                VerticalOffset = top - 24,
                Child = shadowHost,
                PopupAnimation = PopupAnimation.None
            };
            TextOptions.SetTextFormattingMode(shadowHost, TextFormattingMode.Ideal);
            shadowHost.Opacity = 0;
            var st = new ScaleTransform(0.96, 0.96, edge == "left" ? 24 : edge == "right" ? w + 24 : w / 2 + 24, edge == "bottom" ? h + 24 : h / 2 + 24);
            shadowHost.RenderTransform = st;
            p.Opened += delegate
            {
                shadowHost.BeginAnimation(UIElement.OpacityProperty, Ui.Anim(1, 140, Ui.EaseOut));
                st.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 180, Ui.Spring));
                st.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 180, Ui.Spring));
            };
            p.Closed += delegate { Popups.Forget(shadowHost); if (current == p) Outside(); };
            current = p;
            openFor = anchor;
            p.IsOpen = true;
            Popups.Watch(shadowHost, 24, Window.GetWindow(anchor) is DockWindow, Outside);
        }

        static void Outside()
        {
            closedFor = openFor;
            closedAt = DateTime.UtcNow;
            Drop();
        }

        static void Drop()
        {
            var p = current;
            current = null; openFor = null;
            Popups.Form = Popups.Pinned = false;
            if (p != null) p.IsOpen = false;
        }

        public static void CloseAll() { closedFor = null; Drop(); }

        // campo de texto dentro de um painel. O painel nasce sem foco (o Dock nunca ativa): o clique no campo pede o teclado
        public static Border Field(string value, string hint, Action enter, out TextBox made)
        {
            var box = new TextBox { Style = (Style)Application.Current.Resources["Bare"], Text = value, FontFamily = Theme.Font, FontSize = 13, Foreground = Theme.TextBrush, VerticalAlignment = VerticalAlignment.Center };
            var ph = Ui.Text(hint, 13, Theme.WeakBrush, FontWeights.Normal);
            ph.IsHitTestVisible = false; ph.VerticalAlignment = VerticalAlignment.Center; ph.Margin = new Thickness(2, 0, 0, 0);
            ph.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate { ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter && enter != null) { e.Handled = true; enter(); } };
            var g = new Grid();
            g.Children.Add(ph); g.Children.Add(box);
            var b = new Border { CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 16), BorderBrush = Theme.B(0xFFFFFF, 30), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7), Child = g, Cursor = Cursors.IBeam };
            b.PreviewMouseLeftButtonDown += delegate { TakeKeyboard(box); };
            made = box;
            return b;
        }

        public static void TakeKeyboard(TextBox box)
        {
            var src = PresentationSource.FromVisual(box) as HwndSource;
            if (src == null) return;
            Native.SetForegroundWindow(src.Handle);
            Keyboard.Focus(box);
        }
    }

    // ------------------------------------------------------------------ "pilha" de pasta (Downloads etc.)
    public static class Stack
    {
        public static void Open(FrameworkElement anchor, string folder)
        {
            if (folder == null || !Directory.Exists(folder)) return;
            var files = new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(f => (f.Attributes & FileAttributes.Hidden) == 0)
                .OrderByDescending(f => f.LastWriteTime).Take(12).ToList();
            var root = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
            var head = new DockPanel { Margin = new Thickness(2, 0, 0, 10) };
            var openBtn = Ui.Button(Ui.M(Ui.Text("Abrir no Explorador", 12, Theme.TextBrush, FontWeights.SemiBold), 12, 5, 12, 6), 13, Theme.B(0xFFFFFF, 26), Theme.B(0xFFFFFF, 50),
                delegate { AppIndex.Open(folder, null); GlassPopup.CloseAll(); });
            DockPanel.SetDock(openBtn, System.Windows.Controls.Dock.Right);
            head.Children.Add(openBtn);
            head.Children.Add(Ui.VCenter(Ui.Display(new DirectoryInfo(folder).Name, 16, Theme.TextBrush, FontWeights.SemiBold)));
            DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
            root.Children.Add(head);
            var grid = new WrapPanel();
            if (files.Count == 0) grid.Children.Add(Ui.Text("Pasta vazia", 12, Theme.SubBrush, FontWeights.Normal));
            foreach (var fi in files)
            {
                var f = fi;
                var img = new Image { Width = 52, Height = 52 };
                Icons.GetAsync(f.FullName, 96, Icons.THUMB, delegate(ImageSource src) { img.Source = src; });
                var name = Ui.Text(f.Name, 11, Theme.TextBrush, FontWeights.Medium);
                name.TextAlignment = TextAlignment.Center;
                name.HorizontalAlignment = HorizontalAlignment.Center;
                name.MaxWidth = 84;
                var cell = Ui.Button(Ui.Col(Ui.M(img, 0, 6, 0, 4), name), 12, Brushes.Transparent, Theme.B(0xFFFFFF, 26),
                    delegate { AppIndex.Open(f.FullName, null); GlassPopup.CloseAll(); });
                cell.Width = 92; cell.Height = 92;
                cell.Padding = new Thickness(4);
                ((StackPanel)cell.Child).HorizontalAlignment = HorizontalAlignment.Center;
                grid.Children.Add(cell);
            }
            root.Children.Add(grid);
            int rows = Math.Max(1, (int)Math.Ceiling(files.Count / 4.0));
            GlassPopup.Open(anchor, root, 4 * 92 + 34, 62 + rows * 92 + 20);
        }
    }
}
