using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Path = System.Windows.Shapes.Path;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Prisma
{
    public class ToastButton
    {
        public string Label;
        public bool Primary;
        public Action Click;
        public ToastButton(string label, bool primary, Action click) { Label = label; Primary = primary; Click = click; }
    }

    // Ilha dinamica no topo da tela (estilo notch): ociosa vira um traco discreto; passa o mouse e ela abre.
    // Mostra midia tocando, agentes de IA trabalhando (Claude Code / Codex), pedidos de permissao, lembretes e a bandeja de arquivos.
    public class Island : Window
    {
        public static Island Instance;
        enum Mode { Idle, Live, Agent, Expanded, Toast, Activity }

        const double W = 780, H = 250, EW = 640, EH = 186;
        double isc = 0.88;             // escala da Ilha inteira a partir do topo central (tamanho em Personalizar)
        double idleW = 64, idleH = 21;
        double gap;                    // estilos flutuantes descolam do topo
        string style = "notch";
        Mode mode = Mode.Idle;
        double curW = 64, curH = 21, vW, vH, goalW = 64, goalH = 21, toastW = 470, toastH = 74;
        readonly Canvas root = new Canvas();
        readonly Path shape = new Path(), gloss = new Path { IsHitTestVisible = false }, grain = new Path { IsHitTestVisible = false };
        readonly Canvas clipHost = new Canvas();
        readonly Grid live = new Grid(), agentLive = new Grid(), expanded = new Grid(), toast = new Grid(), idleView = new Grid(), act = new Grid();
        IslandActivity actShown, flash;
        DispatcherTimer flashTimer;
        FrameworkElement idleCube, idleLine;
        DockPanel liveText;
        TextBlock liveTitle, liveSub, mElapsed, mTotal;
        DateTime peekUntil = DateTime.MinValue, mediaSeenAt;
        string lastMediaKey;
        MediaState mediaSeen;
        FrameworkElement shown;
        double scale = 1;
        RECT monitor;
        IntPtr hwnd;
        bool animating, fullscreen;
        int tab;   // 0 inicio, 1 IA, 2 bandeja, 3 copiados
        DateTime lastFrame, leftAt = DateTime.MaxValue;
        DispatcherTimer poll, eqTimer;
        readonly List<Rectangle> eq = new List<Rectangle>();
        readonly Random rnd = new Random();
        public static readonly List<string> Shelf = new List<string>();

        // vistas
        Border artBig, artSmall;
        TextBlock mTitle, mArtist, playGlyph, dayName, dayNum, monthName, reminderLine, toastTitle, toastSub;
        Border progressFill, toastIcon;
        Grid homeTab, aiTab, shelfTab, clipTab;
        StackPanel clipList, snipList;
        Border claudeChart, codexChart;
        TextBlock modeLabel;
        StackPanel aiList, toastBtns;
        TextBlock aiClaudeCount, aiCodexCount, aiClaudeUse, aiCodexUse;
        WrapPanel shelfList;
        TextBlock shelfHint;
        Border tabHomeBtn, tabAiBtn, tabShelfBtn, tabClipBtn, aiBadge;
        TextBlock agentName, agentState;
        FrameworkElement agentSpark;
        Ellipse agentDot;
        DispatcherTimer toastTimer;
        AgentRequest toastRequest;
        int toastGen;

        public Island()
        {
            Instance = this;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Title = "Prisma Island";
            Width = W; Height = H;
            AllowDrop = true;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            // forma, brilho e granulado: a pintura vem do estilo (ApplyStyle)
            root.Children.Add(shape);
            root.Children.Add(grain);
            root.Children.Add(gloss);
            root.Children.Add(clipHost);
            Content = root;

            BuildLive();
            BuildAgentLive();
            BuildExpanded();
            BuildToast();
            BuildIdle();
            BuildActivity();
            foreach (var v in new FrameworkElement[] { live, agentLive, expanded, toast, idleView, act }) { v.Opacity = 0; v.Visibility = Visibility.Collapsed; clipHost.Children.Add(v); }
            // arrastar para qualquer lugar (o clique simples continua abrindo)
            root.MouseLeftButtonDown += OnPress;
            root.AddHandler(UIElement.MouseMoveEvent, new MouseEventHandler(OnDragMove), true);   // mesmo se um filho ja tratou
            root.PreviewMouseLeftButtonUp += OnRelease;
            // modo "so ao clicar": o clique na pilula abre
            root.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (Config.S.IslandHover || mode == Mode.Expanded || mode == Mode.Toast) return;
                e.Handled = true;
                PickTab(false);
                Expand(false);
            };

            DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { tab = 2; ShowTab(); Expand(false); } };
            DragOver += delegate(object s, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; leftAt = DateTime.MaxValue; };
            Drop += OnDrop;
            SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
                WindowTracker.Own.Add(hwnd);
                var src = HwndSource.FromHwnd(hwnd);
                scale = src.CompositionTarget.TransformToDevice.M11;
                src.AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
                {
                    if (msg == Native.WM_MOUSEACTIVATE) { handled = true; return new IntPtr(Native.MA_NOACTIVATE); }
                    return IntPtr.Zero;
                });
                Place();
                // outra janela "sempre no topo" ativada depois passaria por cima: volta pra frente a cada troca de janela
                WindowTracker.Changed += Raise;
            };
            poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            poll.Tick += delegate
            {
                IslandActivities.Tick(pollCount);
                Poll();
                if (++pollCount % 14 == 0) { Raise(); Second(); }
            };
            poll.Start();
            eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            eqTimer.Tick += delegate { Equalizer(); };
            Media.Changed += OnMedia;
            ReminderWidget.Fired += delegate(Reminder r)
            {
                if (toastRequest != null || Modes.Quiet) return;
                Sounds.Play("notice");
                ShowToast("Hora de: " + r.Label.ToLowerInvariant(), "Lembrete a cada " + r.Minutes + " min", "\uEA8F", false, 30, 470,
                    new ToastButton("+5 min", false, delegate { ReminderWidget.Snooze(5); }),
                    new ToastButton("Feito", true, delegate { ReminderWidget.Done(); }));
            };
            Agents.Changed += OnAgents;
            Usage.Updated += delegate { if (mode == Mode.Expanded && tab == 1) RenderAgents(); };
            Agents.Asked += OnAsked;
            Agents.Notice += delegate(AgentSession s, string title, string sub)
            {
                if (toastRequest != null || Modes.Quiet) return;   // nao atropela um pedido de permissao; silencio no Modo Jogo
                var ses = s;
                Sounds.Play("done");
                ShowToast(title, sub ?? "", null, true, 6, 520, new ToastButton("Abrir", true, delegate { Agents.Focus(ses); }));
            };
            Agents.CommandDone += OnCommandDone;
            Modes.Changed += delegate { if (modeLabel != null) modeLabel.Text = Modes.Quiet ? "Sair do jogo" : "Jogo"; };
            ApplyStyle();
            ApplyConfig();
            Frame(true);
            FitHeight();
            if (!App.RenderOnly) IslandActivities.Start();
        }

        public void ApplyConfig()
        {
            if (App.RenderOnly) return;
            if (Config.S.Island && !fullscreen) { if (!IsVisible) Show(); }
            else if (IsVisible) Hide();
        }

        // estilo e tamanho (Personalizar > Ilha): troca a pintura e a forma na hora, sem recriar a janela
        public void ApplyStyle()
        {
            style = IslandLook.Current;
            isc = IslandLook.Scale();
            gap = Floats ? 8 : 0;
            root.RenderTransform = new ScaleTransform(isc, isc, W / 2, 0);
            shape.Fill = IslandLook.Fill(style);
            shape.Stroke = IslandLook.Stroke(style);
            shape.StrokeThickness = IslandLook.StrokeThickness(style);
            shape.Effect = IslandLook.Effect(style);
            gloss.Fill = IslandLook.Gloss(style);
            grain.Fill = IslandLook.Grain(style);
            gloss.Visibility = gloss.Fill != null ? Visibility.Visible : Visibility.Collapsed;
            grain.Visibility = grain.Fill != null ? Visibility.Visible : Visibility.Collapsed;
            bool minimal = style == "minimal";
            idleW = minimal ? 52 : (Floats ? 58 : 64);
            idleH = minimal ? 8 : 21;
            idleView.Width = idleW; idleView.Height = idleH;
            idleCube.Visibility = minimal ? Visibility.Collapsed : Visibility.Visible;
            idleLine.Visibility = minimal ? Visibility.Visible : Visibility.Collapsed;
            foreach (var r in eq) r.Fill = style == "tint" ? Theme.TextBrush : Theme.AccentLightBrush;   // contraste na Ilha tingida
            if (mode == Mode.Idle) { goalW = idleW; goalH = idleH; }
            foreach (FrameworkElement v in clipHost.Children) Canvas.SetTop(v, gap);
            if (shown != null) Canvas.SetLeft(shown, (W - shown.Width) / 2);
            Frame(false);
            if (IsVisible) StartAnim(); else { curW = goalW; curH = goalH; FitHeight(); }
        }

        public void SetFullscreen(bool fs) { fullscreen = fs; ApplyConfig(); }

        int pollCount;

        // HWND_TOPMOST de novo, sem mover, redimensionar nem ativar
        public void Raise()
        {
            if (hwnd == IntPtr.Zero || !IsVisible || fullscreen || Popups.AnyOpen) return;
            Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
        }

        // some enquanto a barra de layouts esta no topo do mesmo monitor (as duas ocupam o mesmo lugar).
        // Devolve true quando acabou de sair da frente: quem chamou espera um instante antes de fotografar o fundo
        bool yielding;
        public bool Yield(bool on, RECT mon)
        {
            if (on == yielding || (on && (!IsVisible || mon.Left != monitor.Left || mon.Top != monitor.Top))) return false;
            yielding = on;
            if (on) { if (mode == Mode.Expanded) Collapse(); root.BeginAnimation(OpacityProperty, null); root.Opacity = 0; }
            else root.BeginAnimation(OpacityProperty, Ui.Anim(1, 160, Ui.EaseOut));
            return on;
        }

        // sai da tela na hora da captura
        public void StepAside(bool on) { Yield(on, monitor); }

        public void AddToShelf(string file)
        {
            if (!Shelf.Contains(file)) Shelf.Add(file);
            RenderShelf();
        }

        // ------------------------------------------------------------ posicao (arrastavel)
        // Config.IslandPos: "" = centro do topo do monitor principal; senao "cx,top" em pixels da tela
        bool detached, moving, pressed;
        POINT pressAt;
        double pressLeft, pressTop;

        // solta do topo, a Ilha vira pilula (as "orelhas" do notch so fazem sentido coladas na borda)
        bool Floats { get { return IslandLook.Floating(style) || detached; } }

        void Place()
        {
            RECT work;
            monitor = Native.PrimaryMonitor(out work);
            double cx = monitor.Left + monitor.Width / 2.0, top = monitor.Top;
            string pos = Config.S.IslandPos;
            if (!string.IsNullOrEmpty(pos))
            {
                var parts = pos.Split(',');
                double x, y;
                if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                { cx = x; top = y; }
            }
            anchorL = cx / scale - W / 2; anchorT = top / scale;
            Fit();
        }

        double anchorL = double.NaN, anchorT;   // onde o usuario deixou a Ilha (a janela pode desviar da borda quando ela abre)

        // reposiciona para o tamanho atual: aberta perto da borda, desliza para dentro; fechada, volta ao lugar
        void Fit()
        {
            if (double.IsNaN(anchorL) || hwnd == IntPtr.Zero) return;
            double l = anchorL, t = anchorT;
            Clamp(ref l, ref t);
            if (Math.Abs(Left - l) > 0.5) Left = l;
            if (Math.Abs(Top - t) > 0.5) Top = t;
        }

        // a forma visivel (e a sombra) fica dentro do monitor onde a Ilha esta
        void Clamp(ref double left, ref double top)
        {
            var mi = DockMonitors.At(new POINT { X = (int)Math.Round((left + W / 2) * scale), Y = (int)Math.Round((top + 20) * scale) });
            if (mi != null) monitor = mi.Bounds;
            double ml = monitor.Left / scale, mt = monitor.Top / scale, mr = monitor.Right / scale, mb = monitor.Bottom / scale;
            double half = (Math.Max(goalW, curW) + 28) * isc / 2 + 8;
            double tall = (Math.Max(goalH, curH) + gap) * isc + 24;
            double cx = Math.Max(ml + half, Math.Min(left + W / 2, mr - half));
            left = cx - W / 2;
            top = Math.Max(mt, Math.Min(top, mb - tall));
            bool det = anchorT > mt + 1;
            if (det != detached) { detached = det; ApplyStyle(); }
        }

        // arrastando: a Ilha vai para onde o mouse levar
        void MoveTo(double left, double top)
        {
            double l = left, t = top;
            Clamp(ref l, ref t);
            anchorL = l; anchorT = t;
            Clamp(ref l, ref t);   // de novo: solta/colada pode mudar o espaco (gap)
            Left = l; Top = t;
        }

        void OnPress(object s, MouseButtonEventArgs e)
        {
            if (mode == Mode.Toast) return;
            pressed = true; moving = false;
            Native.GetCursorPos(out pressAt);
            pressLeft = Left; pressTop = Top;
        }

        void OnDragMove(object s, MouseEventArgs e)
        {
            if (!pressed) return;
            if (e.LeftButton != MouseButtonState.Pressed) { pressed = false; moving = false; return; }
            POINT p;
            Native.GetCursorPos(out p);
            double dx = (p.X - pressAt.X) / scale, dy = (p.Y - pressAt.Y) / scale;
            if (!moving)
            {
                if (Math.Abs(dx) < 6 && Math.Abs(dy) < 6) return;
                moving = true;
                root.CaptureMouse();
                // arrastando, a Ilha fica compacta
                if (mode == Mode.Expanded) Collapse();
            }
            MoveTo(pressLeft + dx, pressTop + dy);
        }

        void OnRelease(object s, MouseButtonEventArgs e)
        {
            pressed = false;
            if (!moving) return;
            moving = false;
            root.ReleaseMouseCapture();
            e.Handled = true;   // nao conta como clique (nao abre a Ilha)
            double mt = monitor.Top / scale, cx = (Left + W / 2) * scale;
            // perto da borda de cima: gruda no topo; perto do centro do topo: volta ao lugar padrao
            if (Top - mt < 28) MoveTo(Left, mt);
            RECT work;
            var prim = Native.PrimaryMonitor(out work);
            if (!detached && monitor.Left == prim.Left && monitor.Top == prim.Top && Math.Abs(cx - (prim.Left + prim.Width / 2.0)) < 70 * scale)
            {
                Config.S.IslandPos = "";
                Place();
            }
            else Config.S.IslandPos = ((Left + W / 2) * scale).ToString("0", CultureInfo.InvariantCulture) + "," + (Top * scale).ToString("0", CultureInfo.InvariantCulture);
            Config.Save();
            leftAt = DateTime.MaxValue;
        }

        public void ResetPosition() { Config.S.IslandPos = ""; Config.Save(); Place(); }

        static FrameworkElement Spark(double size, Brush fill) { return Assets.Orbit(size, fill); }

        // ------------------------------------------------------------ construcao das vistas
        // repouso: pilula pequena com o cubo do Prisma
        void BuildIdle()
        {
            idleView.Width = idleW; idleView.Height = idleH;
            var cube = new Image { Source = Assets.Mark(), Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            RenderOptions.SetBitmapScalingMode(cube, BitmapScalingMode.HighQuality);
            idleCube = cube;
            idleView.Children.Add(cube);
            // estilo Minima: so um traco claro no lugar do cubo
            idleLine = new Border { Width = 18, Height = 2, CornerRadius = new CornerRadius(1), Background = Theme.B(0xFFFFFF, 80), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            idleView.Children.Add(idleLine);
        }

        // atividade ao vivo: [icone] titulo · detalhe ............ [valor]
        void BuildActivity()
        {
            act.Height = 32;
            act.Width = 300;
        }

        void FillActivity(IslandActivity a)
        {
            act.Children.Clear();
            foreach (var el in new[] { a.Icon, a.Center, a.Right })
                if (el != null && el.Parent is Panel) ((Panel)el.Parent).Children.Remove(el);
            act.Width = a.Width;
            var g = new Grid { Margin = new Thickness(13, 2, 16, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (a.Icon != null)
            {
                a.Icon.VerticalAlignment = VerticalAlignment.Center;
                a.Icon.Margin = new Thickness(0, 0, 9, 0);
                g.Children.Add(a.Icon);
            }
            FrameworkElement mid = a.Center;
            if (mid == null)
            {
                var title = Ui.Text(a.Title ?? "", 12, Theme.TextBrush, FontWeights.SemiBold);
                var row = new DockPanel { LastChildFill = true };
                if (!string.IsNullOrEmpty(a.Sub))
                {
                    title.MaxWidth = a.Width * 0.45;
                    DockPanel.SetDock(title, System.Windows.Controls.Dock.Left);
                    row.Children.Add(title);
                    row.Children.Add(Ui.M(Ui.Text(a.Sub, 11.5, a.SubBrush ?? Theme.SubBrush, FontWeights.Medium), 7, 0, 0, 0));
                }
                else row.Children.Add(title);
                mid = row;
            }
            mid.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(mid, 1);
            g.Children.Add(mid);
            if (a.Right != null)
            {
                a.Right.VerticalAlignment = VerticalAlignment.Center;
                a.Right.Margin = new Thickness(10, 0, 0, 0);
                Grid.SetColumn(a.Right, 2);
                g.Children.Add(a.Right);
            }
            act.Children.Add(g);
        }

        // aviso rapido ao vivo (volume, caps lock, copiado...): some sozinho e a Ilha volta ao que estava
        public void Flash(IslandActivity a)
        {
            if (a == null || fullscreen || (!IsVisible && !App.RenderOnly)) return;
            if (mode == Mode.Expanded || mode == Mode.Toast) return;
            bool same = mode == Mode.Activity && actShown != null && actShown.Key == a.Key;
            flash = a;
            if (same)
            {
                actShown = a;
                FillActivity(a);
                if (goalW != a.Width) { goalW = a.Width; Canvas.SetLeft(act, (W - act.Width) / 2); StartAnim(); }
            }
            else SetMode(Mode.Activity);
            if (flashTimer == null)
            {
                flashTimer = new DispatcherTimer();
                flashTimer.Tick += delegate
                {
                    flashTimer.Stop();
                    flash = null;
                    if (mode == Mode.Activity) SetMode(RestMode());
                };
            }
            flashTimer.Stop();
            flashTimer.Interval = TimeSpan.FromMilliseconds(a.Ms);
            flashTimer.Start();
        }

        // 1x por segundo: atividades persistentes, fim da previa da musica e o progresso da midia aberta
        void Second()
        {
            if (!IsVisible) return;   // inclui o --render-ui: as capturas nao podem mudar de modo no meio
            if (peekUntil != DateTime.MinValue && DateTime.Now > peekUntil)
            {
                peekUntil = DateTime.MinValue;
                if (mode == Mode.Live) SetMode(Mode.Live);
            }
            if (mode == Mode.Activity && actShown != null && actShown.Refresh != null && flash == null)
            {
                string before = actShown.Title;
                actShown.Refresh();
                if (actShown.Title != before) FillActivity(actShown);
            }
            Settle();
            if (mode == Mode.Expanded && tab == 0) UpdateProgress();
        }

        void BuildLive()
        {
            live.Width = 250; live.Height = 32;
            artSmall = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 2, 0, 0), Background = Theme.B(0xFFFFFF, 30) };
            live.Children.Add(artSmall);
            var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 16, 0), Height = 16 };
            for (int i = 0; i < 4; i++)
            {
                var r = new Rectangle { Width = 3, Height = 6, RadiusX = 1.5, RadiusY = 1.5, Fill = Theme.AccentLightBrush, Margin = new Thickness(1.5, 0, 1.5, 0), VerticalAlignment = VerticalAlignment.Center };
                eq.Add(r);
                bars.Children.Add(r);
            }
            live.Children.Add(bars);
            // previa da faixa nova: titulo e artista aparecem por alguns segundos
            liveTitle = Ui.Text("", 12, Theme.TextBrush, FontWeights.SemiBold);
            liveSub = Ui.Text("", 11.5, Theme.SubBrush, FontWeights.Medium);
            liveTitle.MaxWidth = 168;
            liveText = new DockPanel { Width = 274 };
            DockPanel.SetDock(liveTitle, System.Windows.Controls.Dock.Left);
            liveText.Children.Add(liveTitle);
            liveText.Children.Add(Ui.M(liveSub, 7, 0, 0, 0));
            liveText.VerticalAlignment = VerticalAlignment.Center;
            liveText.HorizontalAlignment = HorizontalAlignment.Left;
            liveText.Margin = new Thickness(46, 2, 60, 0);
            liveText.Opacity = 0;
            live.Children.Add(liveText);
        }

        bool Peeking { get { return peekUntil != DateTime.MinValue && DateTime.Now < peekUntil; } }

        void BuildAgentLive()
        {
            agentLive.Width = 320; agentLive.Height = 32;
            agentSpark = Spark(16, Theme.AccentLightBrush);
            agentSpark.HorizontalAlignment = HorizontalAlignment.Left;
            agentSpark.VerticalAlignment = VerticalAlignment.Center;
            agentSpark.Margin = new Thickness(17, 2, 0, 0);
            agentLive.Children.Add(agentSpark);
            agentName = Ui.Text("", 12, Theme.TextBrush, FontWeights.SemiBold);
            agentState = Ui.Text("", 11.5, Theme.SubBrush, FontWeights.Medium);
            var row = Ui.Row(agentName, Ui.M(agentState, 7, 0, 0, 0));
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(44, 2, 40, 0);
            agentName.MaxWidth = 150;
            agentState.MaxWidth = 110;
            agentLive.Children.Add(row);
            agentDot = new Ellipse { Width = 8, Height = 8, Fill = Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 20, 0) };
            agentLive.Children.Add(agentDot);
        }

        void BuildExpanded()
        {
            expanded.Width = EW; expanded.Height = EH;
            var top = new Grid { Height = 34, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(26, 8, 26, 0) };
            tabHomeBtn = Tab("Início", 0);
            tabAiBtn = Tab("IA", 1);
            aiBadge = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = Theme.AccentLightBrush, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
            tabShelfBtn = Tab("Bandeja", 2);
            tabClipBtn = Tab("Copiados", 3);
            var brand = new Image { Source = Assets.Mark(), Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var tabs = Ui.Row(brand, tabHomeBtn, Ui.M(tabAiBtn, 4, 0, 0, 0), Ui.VCenter(aiBadge), Ui.M(tabClipBtn, 4, 0, 0, 0), Ui.M(tabShelfBtn, 4, 0, 0, 0));
            tabs.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(tabs);
            var gear = Ui.Button(Ui.Glyph("\uE713", 13, Theme.SubBrush), 13, Brushes.Transparent, Theme.B(0xFFFFFF, 26), delegate { Collapse(); CustomizeWindow.Open(); });
            gear.Width = gear.Height = 28;
            gear.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(gear);
            expanded.Children.Add(top);

            // aba inicio
            homeTab = new Grid { Margin = new Thickness(26, 46, 26, 16) };
            homeTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            homeTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            homeTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            homeTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            homeTab.ColumnDefinitions.Add(new ColumnDefinition());

            var media = new Grid();
            media.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(102) });
            media.ColumnDefinitions.Add(new ColumnDefinition());
            artBig = new Border { Width = 92, Height = 92, CornerRadius = new CornerRadius(16), Background = Theme.B(0xFFFFFF, 24), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            artBig.Child = Ui.Glyph("\uE8D6", 30, Theme.WeakBrush);
            media.Children.Add(artBig);
            var mcol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
            mTitle = Ui.Text("Nada tocando", 15, Theme.TextBrush, FontWeights.SemiBold);
            mArtist = Ui.Text("Spotify, YouTube, qualquer player", 12, Theme.SubBrush, FontWeights.Medium);
            var track = new Border { Width = 172, HorizontalAlignment = HorizontalAlignment.Left, Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 34), Margin = new Thickness(0, 11, 0, 3) };
            progressFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.TextBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Child = progressFill;
            var times = new Grid { Width = 172, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 3) };
            mElapsed = Ui.Text("", 10, Theme.WeakBrush, FontWeights.SemiBold);
            mTotal = Ui.Text("", 10, Theme.WeakBrush, FontWeights.SemiBold);
            mTotal.HorizontalAlignment = HorizontalAlignment.Right;
            System.Windows.Documents.Typography.SetNumeralAlignment(mElapsed, FontNumeralAlignment.Tabular);
            System.Windows.Documents.Typography.SetNumeralAlignment(mTotal, FontNumeralAlignment.Tabular);
            times.Children.Add(mElapsed);
            times.Children.Add(mTotal);
            playGlyph = Ui.Glyph("\uE768", 20, Theme.TextBrush);
            var controls = Ui.Row(
                CtrlBtn(Ui.Glyph("\uE892", 15, Theme.TextBrush), delegate { Media.Previous(); }),
                Ui.M(CtrlBtn(playGlyph, delegate { Media.PlayPause(); }), 10, 0, 10, 0),
                CtrlBtn(Ui.Glyph("\uE893", 15, Theme.TextBrush), delegate { Media.Next(); }));
            mcol.Children.Add(mTitle); mcol.Children.Add(mArtist); mcol.Children.Add(track); mcol.Children.Add(times); mcol.Children.Add(controls);
            Grid.SetColumn(mcol, 1);
            media.Children.Add(mcol);
            homeTab.Children.Add(media);

            homeTab.Children.Add(Divider(1));
            var day = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            dayName = Ui.Text("", 12.5, Theme.AccentLightBrush, FontWeights.SemiBold);
            dayNum = Ui.Display("", 44, Theme.TextBrush, FontWeights.SemiBold);
            monthName = Ui.Text("", 12, Theme.SubBrush, FontWeights.Medium);
            reminderLine = Ui.Text("", 11, Theme.WeakBrush, FontWeights.Medium);
            foreach (var t in new[] { dayName, dayNum, monthName, reminderLine }) { t.HorizontalAlignment = HorizontalAlignment.Center; day.Children.Add(t); }
            dayNum.Margin = new Thickness(0, -4, 0, -4);
            reminderLine.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetColumn(day, 2);
            homeTab.Children.Add(day);
            homeTab.Children.Add(Divider(3));

            var quick = new UniformGrid2(2);
            quick.Margin = new Thickness(14, 0, 0, 0);
            quick.Add(Quick("\uE943", "Modo Dev", delegate { Collapse(); Modes.Dev(); }));
            quick.Add(Quick("\uE756", "Terminal", delegate { AppIndex.Terminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null); }));
            var gameBtn = Quick("\uE7FC", "Jogo", delegate { Collapse(); if (Modes.Quiet) Modes.Normal(); else Modes.Game(); });
            modeLabel = (TextBlock)((StackPanel)gameBtn.Child).Children[1];
            quick.Add(gameBtn);
            quick.Add(Quick("\uE80F", "Hoje", delegate { Collapse(); HomeWindow.ShowHome(true); }));
            Grid.SetColumn(quick.Panel, 4);
            homeTab.Children.Add(quick.Panel);
            expanded.Children.Add(homeTab);

            // aba IA (Claude Code / Codex)
            aiTab = new Grid { Margin = new Thickness(26, 46, 26, 14), Visibility = Visibility.Collapsed };
            aiTab.ColumnDefinitions.Add(new ColumnDefinition());
            aiTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            aiList = new StackPanel();
            var aiScroll = new ScrollViewer { Content = aiList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(0, 0, 12, 0) };
            aiTab.Children.Add(aiScroll);
            var aiSide = new UniformGrid2(1);
            aiClaudeCount = Ui.Text("", 10.5, Theme.SubBrush, FontWeights.Medium);
            aiCodexCount = Ui.Text("", 10.5, Theme.SubBrush, FontWeights.Medium);
            aiClaudeUse = Ui.Text("", 10.5, Theme.AccentLightBrush, FontWeights.SemiBold);
            aiCodexUse = Ui.Text("", 10.5, Theme.AccentLightBrush, FontWeights.SemiBold);
            aiSide.Add(AgentButton(true, aiClaudeCount, aiClaudeUse));
            aiSide.Add(AgentButton(false, aiCodexCount, aiCodexUse));
            Grid.SetColumn(aiSide.Panel, 1);
            aiTab.Children.Add(aiSide.Panel);
            expanded.Children.Add(aiTab);

            // aba bandeja
            shelfTab = new Grid { Margin = new Thickness(26, 46, 26, 16), Visibility = Visibility.Collapsed };
            var drop = new Border { CornerRadius = new CornerRadius(16), BorderBrush = Theme.B(0xFFFFFF, 46), BorderThickness = new Thickness(1.2), Background = Theme.B(0xFFFFFF, 8) };
            var shelfGrid = new Grid();
            shelfHint = Ui.Text("Arraste arquivos para cá\ne leve-os para onde quiser", 13, Theme.SubBrush, FontWeights.Medium);
            shelfHint.TextAlignment = TextAlignment.Center;
            shelfHint.HorizontalAlignment = HorizontalAlignment.Center;
            shelfHint.VerticalAlignment = VerticalAlignment.Center;
            shelfGrid.Children.Add(shelfHint);
            shelfList = new WrapPanel { Margin = new Thickness(10, 8, 10, 8) };
            shelfGrid.Children.Add(shelfList);
            var clear = Ui.Button(Ui.M(Ui.Text("Limpar", 11.5, Theme.TextBrush, FontWeights.SemiBold), 10, 4, 10, 5), 11, Theme.B(0xFFFFFF, 26), Theme.B(0xFFFFFF, 50), delegate { Shelf.Clear(); RenderShelf(); });
            clear.HorizontalAlignment = HorizontalAlignment.Right; clear.VerticalAlignment = VerticalAlignment.Bottom; clear.Margin = new Thickness(0, 0, 10, 8);
            shelfGrid.Children.Add(clear);
            drop.Child = shelfGrid;
            // captura e gravacao de tela
            shelfTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(222) });
            shelfTab.ColumnDefinitions.Add(new ColumnDefinition());
            var shots = new UniformGrid2(2);
            shots.Add(ShotButton("\uE7F4", "Capturar tela", "Foto do monitor onde está o mouse", Capture.Screen));
            shots.Add(ShotButton("\uE7A8", "Capturar área", "Arraste para escolher o pedaço da tela", Capture.Area));
            shots.Add(ShotButton("\uE714", "Gravar tela", "Vídeo do monitor onde está o mouse, com o som do PC", Capture.RecordScreen));
            shots.Add(ShotButton("\uE123", "Gravar área", "Vídeo só do pedaço da tela que você escolher", Capture.RecordArea));
            shelfTab.Children.Add(shots.Panel);
            Grid.SetColumn(drop, 1);
            drop.Margin = new Thickness(6, 0, 0, 0);
            shelfTab.Children.Add(drop);
            expanded.Children.Add(shelfTab);

            // aba copiados (historico da area de transferencia, so em memoria) + snippets fixados
            clipTab = new Grid { Margin = new Thickness(22, 44, 22, 12), Visibility = Visibility.Collapsed };
            clipTab.ColumnDefinitions.Add(new ColumnDefinition());
            clipTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            clipTab.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
            clipList = new StackPanel();
            clipTab.Children.Add(new ScrollViewer { Content = clipList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(0, 0, 10, 0) });
            clipTab.Children.Add(Divider(1));
            var snipCol = new DockPanel { Margin = new Thickness(12, 2, 0, 0) };
            var snipHead = Ui.Text("FIXADOS", 9.5, Theme.WeakBrush, FontWeights.Bold);
            snipHead.Margin = new Thickness(4, 0, 0, 4);
            DockPanel.SetDock(snipHead, System.Windows.Controls.Dock.Top);
            snipCol.Children.Add(snipHead);
            snipList = new StackPanel();
            snipCol.Children.Add(new ScrollViewer { Content = snipList, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            Grid.SetColumn(snipCol, 2);
            clipTab.Children.Add(snipCol);
            expanded.Children.Add(clipTab);
            ClipHistory.Changed += delegate { if (mode == Mode.Expanded && tab == 3) RenderClips(); };
            ShowTab();
            RenderShelf();
        }

        Border AgentButton(bool claude, TextBlock count, TextBlock use)
        {
            FrameworkElement icon = claude ? (FrameworkElement)Spark(17, Theme.AccentLightBrush) : Ui.Glyph("\uE943", 16, Theme.TextBrush);
            var col = Ui.Col(Ui.Row(Ui.VCenter(icon), Ui.M(Ui.VCenter(Ui.Text(claude ? "Claude Code" : "Codex", 12, Theme.TextBrush, FontWeights.SemiBold)), 8, 0, 0, 0)), Ui.M(use, 0, 3, 0, 0), Ui.M(count, 0, 1, 0, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            col.Margin = new Thickness(12, 0, 8, 0);
            var host = new Grid();
            host.Children.Add(col);
            var chart = new Border { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 9, 11, 0), Width = 30, Height = 13 };
            if (claude) claudeChart = chart; else codexChart = chart;
            host.Children.Add(chart);
            var b = Ui.Button(host, 14, Theme.B(0xFFFFFF, 14), Theme.B(0xFFFFFF, 32), delegate { Collapse(); Agents.NewSession(claude ? "claude" : "codex", null); });
            b.Margin = new Thickness(0, 0, 0, 6);
            b.ToolTip = "Nova sessão no projeto mais recente";
            return b;
        }

        Border ShotButton(string glyph, string text, string tip, Action run)
        {
            var col = Ui.Col(Ui.Glyph(glyph, 16, Theme.AccentLightBrush), Ui.M(Ui.Text(text, 11.5, Theme.TextBrush, FontWeights.SemiBold), 0, 6, 0, 0));
            foreach (FrameworkElement e in col.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
            col.VerticalAlignment = VerticalAlignment.Center;
            var b = Ui.Button(col, 14, Theme.B(0xFFFFFF, 14), Theme.B(0xFFFFFF, 34), delegate { Collapse(); run(); });
            b.Margin = new Thickness(0, 0, 6, 6);
            b.ToolTip = tip;
            return b;
        }

        UIElement Divider(int col)
        {
            var d = new Border { Background = Theme.B(0xFFFFFF, 22), Margin = new Thickness(0, 10, 0, 10) };
            Grid.SetColumn(d, col);
            return d;
        }

        Border Tab(string text, int index)
        {
            return Ui.Button(Ui.M(Ui.Text(text, 12, Theme.TextBrush, FontWeights.SemiBold), 12, 4, 12, 5), 12, Brushes.Transparent, Theme.B(0xFFFFFF, 24), delegate { tab = index; ShowTab(); });
        }

        void ShowTab()
        {
            homeTab.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
            aiTab.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
            shelfTab.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
            clipTab.Visibility = tab == 3 ? Visibility.Visible : Visibility.Collapsed;
            tabClipBtn.Background = tab == 3 ? Theme.B(0xFFFFFF, 30) : Brushes.Transparent;
            if (tab == 3) RenderClips();
            tabHomeBtn.Background = tab == 0 ? Theme.B(0xFFFFFF, 30) : Brushes.Transparent;
            tabAiBtn.Background = tab == 1 ? Theme.B(0xFFFFFF, 30) : Brushes.Transparent;
            tabShelfBtn.Background = tab == 2 ? Theme.B(0xFFFFFF, 30) : Brushes.Transparent;
            if (tab == 1) RenderAgents();
        }

        static Border CtrlBtn(TextBlock glyph, Action a)
        {
            var b = Ui.Button(glyph, 17, Brushes.Transparent, Theme.B(0xFFFFFF, 30), a);
            b.Width = b.Height = 34;
            return b;
        }

        static Border Quick(string glyph, string text, Action a)
        {
            var col = Ui.Col(Ui.Glyph(glyph, 16, Theme.TextBrush), Ui.M(Ui.Text(text, 10.5, Theme.SubBrush, FontWeights.Medium), 0, 5, 0, 0));
            ((TextBlock)col.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
            col.VerticalAlignment = VerticalAlignment.Center;
            var b = Ui.Button(col, 14, Theme.B(0xFFFFFF, 14), Theme.B(0xFFFFFF, 32), a);
            b.Margin = new Thickness(3);
            return b;
        }

        static Border Pill(string text, bool primary, Action a)
        {
            var b = Ui.Button(Ui.M(Ui.Text(text, 12, Theme.TextBrush, primary ? FontWeights.SemiBold : FontWeights.Medium), 13, 6, 13, 7), 15,
                primary ? Theme.AccentBrush : Theme.B(0xFFFFFF, 26), primary ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, 50), a);
            b.Margin = new Thickness(6, 0, 0, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        void BuildToast()
        {
            toast.Height = 74;
            var g = new Grid { Margin = new Thickness(20, 12, 16, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            toastIcon = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Theme.AccentBrush };
            g.Children.Add(toastIcon);
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
            toastTitle = Ui.Text("", 14, Theme.TextBrush, FontWeights.SemiBold);
            toastSub = Ui.Text("", 11.5, Theme.SubBrush, FontWeights.Medium);
            col.Children.Add(toastTitle); col.Children.Add(toastSub);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            toastBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(toastBtns, 2);
            g.Children.Add(toastBtns);
            toast.Children.Add(g);
        }

        // usado pelo --render-ui
        public FrameworkElement SnapContent(int which)
        {
            tab = which;
            ShowTab();
            RefreshExpanded();
            SetMode(Mode.Expanded);
            curW = goalW; curH = goalH;
            Frame(false);
            expanded.BeginAnimation(OpacityProperty, null);
            expanded.Opacity = 1;
            return Detach();
        }

        public FrameworkElement SnapToast(AgentRequest r)
        {
            OnAsked(r);
            curW = goalW; curH = goalH;
            Frame(false);
            toast.BeginAnimation(OpacityProperty, null);
            toast.Opacity = 1;
            return Detach();
        }

        public FrameworkElement SnapCommand(CommandResult r)
        {
            OnCommandDone(r);
            curW = goalW; curH = goalH;
            Frame(false);
            toast.BeginAnimation(OpacityProperty, null);
            toast.Opacity = 1;
            return Detach();
        }

        public FrameworkElement SnapAgentLive()
        {
            SetMode(Mode.Agent);
            UpdateAgentLive();
            curW = goalW; curH = goalH;
            Frame(false);
            agentLive.BeginAnimation(OpacityProperty, null);
            agentLive.Opacity = 1;
            return Detach();
        }

        // usado pelo --render-ui: "idle", "live", "peek"
        public FrameworkElement SnapState(string what)
        {
            if (what == "peek") { liveTitle.Text = Media.Current != null ? Media.Current.Title : ""; liveSub.Text = Media.Current != null ? Media.Current.Artist : ""; peekUntil = DateTime.Now.AddMinutes(5); }
            if (what == "live" || what == "peek") { OnMedia(); SetMode(Mode.Live); }
            else SetMode(Mode.Idle);
            return SnapNow();
        }

        public FrameworkElement SnapFlash(IslandActivity a)
        {
            Flash(a);
            if (flashTimer != null) flashTimer.Stop();
            return SnapNow();
        }

        public FrameworkElement SnapExpanded(int which) { return SnapContent(which); }

        FrameworkElement SnapNow()
        {
            curW = goalW; curH = goalH;
            Frame(false);
            if (shown != null) { shown.BeginAnimation(OpacityProperty, null); shown.Opacity = 1; }
            liveText.BeginAnimation(OpacityProperty, null);
            liveText.Opacity = Peeking ? 1 : 0;
            return Detach();
        }

        FrameworkElement Detach()
        {
            var c = (FrameworkElement)Content;
            Content = null;
            return c;
        }

        // ------------------------------------------------------------ estados
        public void Expand(bool home)
        {
            if ((!IsVisible && !App.RenderOnly) || mode == Mode.Toast) return;
            if (home) { tab = Agents.Pending.Count > 0 ? 1 : 0; ShowTab(); }
            RefreshExpanded();
            SetMode(Mode.Expanded);
            leftAt = DateTime.MaxValue;
        }

        Mode RestMode()
        {
            if (Agents.Busy) return Mode.Agent;
            if (IslandActivities.Persistent() != null) return Mode.Activity;
            if (Media.Current != null && Media.Current.Playing) return Mode.Live;
            return Mode.Idle;
        }

        public void Collapse()
        {
            if (mode == Mode.Toast) return;
            flash = null;
            if (flashTimer != null) flashTimer.Stop();
            SetMode(RestMode());
        }

        void Settle()
        {
            if (mode == Mode.Expanded || mode == Mode.Toast) return;
            if (flash != null) return;   // aviso rapido na tela: o timer dele devolve a Ilha
            var m = RestMode();
            if (m != mode) SetMode(m);
            else if (m == Mode.Agent) UpdateAgentLive();
            else if (m == Mode.Activity && IslandActivities.Persistent() != actShown) SetMode(Mode.Activity);
        }

        // aba que abre ao passar o mouse/clicar, conforme o que a Ilha mostra
        void PickTab(bool dragging)
        {
            if (dragging) { tab = 2; ShowTab(); }
            else if (mode == Mode.Agent) { tab = 1; ShowTab(); }
            else if (tab == 2 && Shelf.Count == 0) { tab = 0; ShowTab(); }
        }

        public void ShowToast(string title, string sub, string glyph, bool spark, int seconds, double width, params ToastButton[] buttons)
        {
            if (!IsVisible && !App.RenderOnly) return;
            if (seconds < 40) seconds = IslandLook.ToastSeconds(seconds);   // pedidos de permissao (40 s) nao mudam
            flash = null;
            if (flashTimer != null) flashTimer.Stop();
            toastTitle.Text = title;
            toastSub.Text = sub;
            toastSub.FontFamily = Theme.Font;
            toastIcon.Child = spark ? (UIElement)Spark(18, Brushes.White) : Ui.Glyph(glyph ?? "\uEA8F", 17, Theme.TextBrush);
            toastBtns.Children.Clear();
            int gen = ++toastGen;
            foreach (var b in buttons)
            {
                var btn = b;
                toastBtns.Children.Add(Pill(btn.Label, btn.Primary, delegate { if (btn.Click != null) btn.Click(); if (gen == toastGen) EndToast(); }));
            }
            toastW = width;
            toast.Width = width;
            SetMode(Mode.Toast);
            if (toastTimer != null) toastTimer.Stop();
            toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            toastTimer.Tick += delegate
            {
                toastTimer.Stop();
                if (gen != toastGen) return;
                if (toastRequest != null && Agents.Pending.Contains(toastRequest)) Agents.Respond(toastRequest, "ask", false);
                if (gen == toastGen) EndToast();
            };
            toastTimer.Start();
        }

        void EndToast()
        {
            if (mode != Mode.Toast) return;
            toastRequest = null;
            mode = Mode.Idle;
            var next = Agents.Pending.FirstOrDefault();
            if (next != null) { OnAsked(next); return; }
            Collapse();
        }

        // ------------------------------------------------------------ agentes de IA
        void OnAsked(AgentRequest r)
        {
            if (!IsVisible && !App.RenderOnly) { Agents.Respond(r, "ask", false); return; }
            if (toastRequest != null && toastRequest != r && Agents.Pending.Contains(toastRequest)) return; // mostra quando o atual for respondido
            if (toastRequest != r) Sounds.Play("notice");
            toastRequest = r;
            var req = r;
            ShowToast("Claude quer usar " + Agents.ToolName(r.Tool) + (r.Project != null ? " · " + r.Project : ""), r.Summary ?? "", null, true, 40, 620,
                new ToastButton("Terminal", false, delegate { Agents.Respond(req, "ask"); }),
                new ToastButton("Negar", false, delegate { Agents.Respond(req, "deny"); }),
                new ToastButton("Permitir", true, delegate { Agents.Respond(req, "allow"); }));
            toastSub.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            toastRequest = r;
        }

        void OnAgents()
        {
            aiBadge.Visibility = Agents.Pending.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (mode == Mode.Toast && toastRequest != null && !Agents.Pending.Contains(toastRequest)) { EndToast(); return; }
            if (mode == Mode.Expanded && tab == 1) RenderAgents();
            Settle();
        }

        static string StateText(AgentSession s)
        {
            switch (s.State)
            {
                case "working": return "trabalhando";
                case "waiting": return "aguardando você";
                case "done": return "concluído";
            }
            return "pronto";
        }

        void UpdateAgentLive()
        {
            var s = Agents.Sessions.Where(x => x.State == "waiting").Concat(Agents.Sessions.Where(x => x.State == "working")).FirstOrDefault();
            int busy = Agents.Sessions.Count(x => x.State == "working" || x.State == "waiting");
            if (s == null) { agentName.Text = "Agentes"; agentState.Text = Agents.Pending.Count > 0 ? "pedido pendente" : ""; }
            else
            {
                agentName.Text = (s.Source == "codex" ? "Codex" : "Claude") + (s.Project != null ? " · " + s.Project : "");
                agentState.Text = busy > 1 ? StateText(s) + " · +" + (busy - 1) : StateText(s);
            }
            bool waiting = Agents.Pending.Count > 0 || (s != null && s.State == "waiting");
            var rot = (RotateTransform)agentSpark.RenderTransform;
            if (!waiting)
            {
                var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.6)) { RepeatBehavior = RepeatBehavior.Forever };
                rot.BeginAnimation(RotateTransform.AngleProperty, spin);
            }
            else rot.BeginAnimation(RotateTransform.AngleProperty, null);
            var pulse = new DoubleAnimation(waiting ? 0.25 : 0.35, 1, TimeSpan.FromMilliseconds(waiting ? 520 : 900)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            agentDot.Fill = waiting ? Brushes.White : Theme.AccentLightBrush;
            agentDot.BeginAnimation(OpacityProperty, pulse);
        }

        void RenderAgents()
        {
            aiList.Children.Clear();
            aiClaudeCount.Text = Agents.ClaudeProcs == 0 ? "parado" : Agents.ClaudeProcs + " rodando";
            aiCodexCount.Text = Agents.CodexProcs == 0 ? "parado" : Agents.CodexProcs + " rodando";
            aiClaudeUse.Text = Usage.ClaudeLineText();
            aiCodexUse.Text = Usage.CodexLineText();
            if (claudeChart != null) { claudeChart.Child = Usage.HasClaude ? UsageChart.Bars(Usage.ClaudeWeek, 30, 13) : null; claudeChart.ToolTip = UsageChart.Days(Usage.ClaudeWeek); }
            if (codexChart != null) { codexChart.Child = Usage.HasCodex ? UsageChart.Bars(Usage.CodexWeek, 30, 13) : null; codexChart.ToolTip = UsageChart.Days(Usage.CodexWeek); }

            foreach (var r in Agents.Pending.ToList())
            {
                var req = r;
                var g = new Grid { Margin = new Thickness(10, 7, 8, 7) };
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var t = Ui.Text("Quer usar " + Agents.ToolName(r.Tool) + (r.Project != null ? " · " + r.Project : ""), 12, Theme.TextBrush, FontWeights.SemiBold);
                var d = Ui.Text(r.Summary ?? "", 11, Theme.SubBrush, FontWeights.Normal);
                d.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                g.Children.Add(Ui.VCenter(Ui.Col(t, Ui.M(d, 0, 2, 0, 0))));
                var btns = Ui.Row(Pill("Negar", false, delegate { Agents.Respond(req, "deny"); }), Pill("Permitir", true, delegate { Agents.Respond(req, "allow"); }));
                btns.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(btns, 1);
                g.Children.Add(btns);
                aiList.Children.Add(new Border { Child = g, CornerRadius = new CornerRadius(12), Background = Theme.B(Theme.AccentRgb, 46), BorderBrush = Theme.B(Theme.AccentLightRgb, 120), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6) });
            }

            foreach (var s in Agents.Sessions.OrderByDescending(x => x.State == "waiting").ThenByDescending(x => x.State == "working").ThenByDescending(x => x.Updated).Take(6))
            {
                var ses = s;
                var g = new Grid { Height = 40, Margin = new Thickness(8, 0, 8, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                FrameworkElement ic = s.Source == "codex" ? (FrameworkElement)Ui.Glyph("\uE943", 14, Theme.TextBrush) : Spark(15, Theme.AccentLightBrush);
                ic.HorizontalAlignment = HorizontalAlignment.Left; ic.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(ic);
                var name = Ui.Text(s.Name + (s.Project != null ? " · " + s.Project : ""), 12, Theme.TextBrush, FontWeights.SemiBold);
                var det = Ui.Text(s.Detail ?? "", 11, Theme.SubBrush, FontWeights.Normal);
                var col = Ui.VCenter(Ui.Col(name, Ui.M(det, 0, 1, 0, 0)));
                col.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(col, 1);
                g.Children.Add(col);
                bool hot = s.State == "working" || s.State == "waiting";
                var chip = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center, Background = hot ? Theme.B(Theme.AccentRgb, 70) : Theme.B(0xFFFFFF, 20), Child = Ui.Text(StateText(s), 10.5, hot ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold) };
                Grid.SetColumn(chip, 2);
                g.Children.Add(chip);
                var row = Ui.Button(g, 10, Brushes.Transparent, Theme.B(0xFFFFFF, 18), delegate { Collapse(); Agents.Focus(ses); });
                aiList.Children.Add(row);
            }

            // outras CLIs (Gemini, Copilot, Qwen...) aparecem pelo processo, sem hooks
            foreach (var other in AiTools.OthersRunning.ToList())
            {
                var tool = other;
                aiList.Children.Add(AiRow(tool.Glyph, tool.Name, "No terminal", tool.Running == 1 ? "rodando" : tool.Running + " rodando", delegate { Collapse(); Agents.FocusTool(tool); }));
            }

            if (aiList.Children.Count == 0)
            {
                var empty = Ui.Col(Ui.Text(Agents.Running > 0 ? "Agente rodando, sem tarefa no momento" : "Nenhum agente ativo", 14, Theme.TextBrush, FontWeights.SemiBold),
                    Ui.M(Ui.Text("Rode claude, codex, gemini ou outra CLI de IA no terminal: tarefas, pedidos de permissão e conclusões aparecem aqui.", 11.5, Theme.SubBrush, FontWeights.Normal), 0, 4, 0, 0));
                ((TextBlock)empty.Children[1]).TextWrapping = TextWrapping.Wrap;
                empty.VerticalAlignment = VerticalAlignment.Center;
                empty.Margin = new Thickness(6, 22, 12, 0);
                aiList.Children.Add(empty);
                if (!Config.S.AgentHooks)
                {
                    var on = Pill("Ativar integração", true, delegate { Config.S.AgentHooks = true; Config.Save(); Agents.Integrate(true); RenderAgents(); });
                    on.HorizontalAlignment = HorizontalAlignment.Left;
                    on.Margin = new Thickness(6, 10, 0, 0);
                    aiList.Children.Add(on);
                }
            }

            // apps de desktop abertos (Claude, ChatGPT): clique traz a janela
            foreach (var open in AiApps.Open.ToList())
            {
                var app = open;
                aiList.Children.Add(AiRow(app.Glyph, app.Name, "App de desktop", AiApps.Window(app) != null ? "aberto" : "em segundo plano", delegate { Collapse(); AiApps.Show(app); }));
            }
        }

        static Border AiRow(string glyph, string name, string sub, string state, Action click)
        {
            var g = new Grid { Height = 40, Margin = new Thickness(8, 0, 8, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = Ui.Glyph(glyph, 14, Theme.TextBrush);
            ic.HorizontalAlignment = HorizontalAlignment.Left; ic.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(ic);
            var col = Ui.VCenter(Ui.Col(Ui.Text(name, 12, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text(sub, 11, Theme.SubBrush, FontWeights.Normal), 0, 1, 0, 0)));
            col.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            var chip = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center, Background = Theme.B(0xFFFFFF, 20), Child = Ui.Text(state, 10.5, Theme.SubBrush, FontWeights.SemiBold) };
            Grid.SetColumn(chip, 2);
            g.Children.Add(chip);
            return Ui.Button(g, 10, Brushes.Transparent, Theme.B(0xFFFFFF, 18), click);
        }

        void SetMode(Mode m)
        {
            if (m == Mode.Activity)
            {
                var a = flash ?? IslandActivities.Persistent();
                if (a == null) m = Media.Current != null && Media.Current.Playing ? Mode.Live : Mode.Idle;
                else
                {
                    bool swap = shown == act && actShown != a;
                    actShown = a;
                    FillActivity(a);
                    if (swap) { act.BeginAnimation(OpacityProperty, null); act.Opacity = 0; }   // troca de uma atividade para outra: entra com fade
                }
            }
            mode = m;
            FrameworkElement view = null;
            switch (m)
            {
                case Mode.Idle: goalW = idleW; goalH = idleH; view = idleView; break;
                case Mode.Live:
                    bool peek = Peeking && IslandLook.On("peek");
                    live.Width = peek ? 380 : 250;
                    goalW = live.Width; goalH = 32; view = live;
                    liveText.BeginAnimation(OpacityProperty, Ui.Anim(peek ? 1 : 0, peek ? 260 : 120, Ui.EaseOut));
                    break;
                case Mode.Activity: goalW = actShown.Width; goalH = 32; view = act; break;
                case Mode.Agent: goalW = 320; goalH = 32; view = agentLive; UpdateAgentLive(); break;
                case Mode.Expanded: goalW = EW; goalH = EH; view = expanded; break;
                case Mode.Toast: goalW = toastW; goalH = toastH; view = toast; break;
            }
            if (!moving) Fit();
            if (shown != null && shown != view)
            {
                var old = shown;
                var a = Ui.Anim(0, 90, Ui.EaseOut);
                a.Completed += delegate { if (shown != old) old.Visibility = Visibility.Collapsed; };
                old.BeginAnimation(OpacityProperty, a);
            }
            shown = view;
            if (view != null)
            {
                view.Visibility = Visibility.Visible;
                var a = Ui.Anim(1, 220, Ui.EaseOut);
                a.BeginTime = TimeSpan.FromMilliseconds(m == Mode.Live || m == Mode.Agent || m == Mode.Activity ? 120 : 70);
                view.BeginAnimation(OpacityProperty, a);
                Canvas.SetLeft(view, (W - view.Width) / 2);
                Canvas.SetTop(view, gap);
            }
            eqTimer.IsEnabled = m == Mode.Live;
            StartAnim();
        }

        void StartAnim()
        {
            if (animating) return;
            animating = true;
            if (Height != H) Height = H;   // altura cheia so enquanto anima
            lastFrame = DateTime.Now;
            CompositionTarget.Rendering += OnRender;
        }

        void OnRender(object sender, EventArgs e)
        {
            var now = DateTime.Now;
            double dt = Math.Min(0.034, (now - lastFrame).TotalSeconds);
            lastFrame = now;
            const double k = 330, d = 25;
            vW += (k * (goalW - curW) - d * vW) * dt; curW += vW * dt;
            vH += (k * (goalH - curH) - d * vH) * dt; curH += vH * dt;
            bool done = Math.Abs(goalW - curW) < 0.3 && Math.Abs(goalH - curH) < 0.3 && Math.Abs(vW) < 1 && Math.Abs(vH) < 1;
            if (done) { curW = goalW; curH = goalH; vW = vH = 0; }
            Frame(false);
            if (done) { animating = false; CompositionTarget.Rendering -= OnRender; FitHeight(); if (!moving) Fit(); }
        }

        // janela transparente e redesenhada inteira a cada quadro (equalizador, hover...):
        // parada, ela fica so da altura da forma + sombra, em vez dos 250 px
        void FitHeight()
        {
            double want = Math.Ceiling((Math.Max(curH, goalH) + gap) * isc + 40);
            if (want < H && Math.Abs(Height - want) > 0.5) Height = want;
        }

        void Frame(bool first)
        {
            double w = Math.Max(20, curW), h = Math.Max(4, curH);
            Geometry geo;
            double left;
            if (Floats)
            {
                // pilula solta: retangulo bem arredondado, sem as "orelhas" do notch
                double r = Math.Min(30, h / 2);
                geo = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
                geo.Freeze();
                left = (W - w) / 2;
            }
            else
            {
                double r = Math.Min(28, h / 2), ear = Math.Min(10, h / 3);
                geo = NotchOpen(w + ear * 2, h, r, ear);
                left = (W - w) / 2 - ear;
            }
            shape.Data = geo;
            Canvas.SetLeft(shape, left);
            Canvas.SetTop(shape, gap);
            foreach (var p in new[] { gloss, grain })
            {
                if (p.Visibility != Visibility.Visible) continue;
                p.Data = geo;
                Canvas.SetLeft(p, left);
                Canvas.SetTop(p, gap);
            }
            var clip = geo.Clone();
            clip.Transform = new TranslateTransform(left, gap);
            clipHost.Clip = clip;
            clipHost.Width = W; clipHost.Height = H;
        }

        // mesmo desenho do Ui.NotchGeometry, mas sem fechar a figura: a borda nao passa pela beira de cima da tela
        // (no estilo Neon o halo virava uma linha no topo). O preenchimento fecha sozinho.
        static Geometry NotchOpen(double w, double h, double r, double ear)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, 0), true, false);
                c.ArcTo(new Point(ear, ear), new Size(ear, ear), 0, false, SweepDirection.Clockwise, true, false);
                c.LineTo(new Point(ear, h - r), true, false);
                c.ArcTo(new Point(ear + r, h), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
                c.LineTo(new Point(w - ear - r, h), true, false);
                c.ArcTo(new Point(w - ear, h - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
                c.LineTo(new Point(w - ear, ear), true, false);
                c.ArcTo(new Point(w, 0), new Size(ear, ear), 0, false, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        // ------------------------------------------------------------ mouse / hover
        void Poll()
        {
            if (!IsVisible || moving || yielding) return;
            POINT p;
            Native.GetCursorPos(out p);
            double x = p.X / scale - Left, y = p.Y / scale - Top;
            double cw = curW * isc, ch = (curH + gap) * isc;
            bool dragging = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
            double half = Math.Max(cw, 140) / 2 + 14;
            bool inside = x >= W / 2 - half && x <= W / 2 + half && y >= -2 && y <= ch + 14;
            bool onPill = Math.Abs(x - W / 2) <= cw / 2 + 6 && y >= -2 && y <= ch;
            bool topEdge = Math.Abs(x - W / 2) <= Math.Max(130, cw / 2) && y >= -2 && y <= 6;
            bool trigger = topEdge || (onPill && mode != Mode.Expanded);
            if (mode == Mode.Toast) return;
            if (mode != Mode.Expanded)
            {
                // "so ao clicar": arrastar arquivo ate o topo ainda abre a bandeja
                if (trigger && (Config.S.IslandHover || (dragging && topEdge)))
                {
                    PickTab(dragging);
                    Expand(false);
                }
                return;
            }
            if (inside || GlassPopup.IsOpen) { leftAt = DateTime.MaxValue; return; }
            if (leftAt == DateTime.MaxValue) leftAt = DateTime.Now;
            else if ((DateTime.Now - leftAt).TotalMilliseconds > 380) { leftAt = DateTime.MaxValue; Collapse(); }
        }

        void Equalizer()
        {
            bool playing = Media.Current != null && Media.Current.Playing;
            foreach (var r in eq) r.Height = playing ? 4 + rnd.NextDouble() * 12 : 4;
        }

        // ------------------------------------------------------------ dados
        static readonly CultureInfo Br = new CultureInfo("pt-BR");

        void RefreshExpanded()
        {
            var now = DateTime.Now;
            string dn = now.ToString("dddd", Br);
            dayName.Text = char.ToUpper(dn[0]) + dn.Substring(1);
            dayNum.Text = now.Day.ToString();
            string mn = now.ToString("MMMM", Br);
            monthName.Text = char.ToUpper(mn[0]) + mn.Substring(1);
            var r = ReminderWidget.Active;
            if (r != null)
            {
                int min = (int)Math.Max(0, Math.Ceiling((ReminderWidget.NextDue - now).TotalMinutes));
                reminderLine.Text = r.Label + " em " + min + " min";
            }
            else reminderLine.Text = "";
            if (tab == 1) RenderAgents();
            OnMedia();
        }

        void OnMedia()
        {
            var m = Media.Current;
            if (m == null)
            {
                mTitle.Text = "Nada tocando";
                mArtist.Text = "Spotify, YouTube, qualquer player";
                artBig.Background = Theme.B(0xFFFFFF, 24);
                artBig.Child = Ui.Glyph("\uE8D6", 30, Theme.WeakBrush);
                progressFill.Width = 0;
                mElapsed.Text = mTotal.Text = "";
                playGlyph.Text = "\uE768";
                lastMediaKey = null;
                Settle();
                return;
            }
            mTitle.Text = m.Title;
            mArtist.Text = m.Artist;
            playGlyph.Text = m.Playing ? "\uE769" : "\uE768";
            string key = m.Title + "|" + m.Artist;
            if (key != lastMediaKey)
            {
                lastMediaKey = key;
                if (m.Art != null)
                {
                    var ib = new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill };
                    ib.Freeze();
                    artBig.Background = ib; artBig.Child = null;
                    artSmall.Background = ib;
                }
                else
                {
                    // faixa sem capa: nao fica com a capa da musica anterior
                    artBig.Background = Theme.B(0xFFFFFF, 24);
                    artBig.Child = Ui.Glyph("\uE8D6", 30, Theme.WeakBrush);
                    artSmall.Background = Theme.B(0xFFFFFF, 30);
                }
                // faixa nova tocando: a Ilha mostra titulo e artista por alguns segundos
                if (m.Playing && IslandLook.On("peek") && !App.RenderOnly)
                {
                    liveTitle.Text = m.Title;
                    liveSub.Text = m.Artist;
                    peekUntil = DateTime.Now.AddSeconds(4.5);
                    if (mode == Mode.Live) SetMode(Mode.Live);
                }
            }
            else if (m.Art != null && artSmall.Background is SolidColorBrush)
            {
                var ib = new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill };
                ib.Freeze();
                artBig.Background = ib; artBig.Child = null;
                artSmall.Background = ib;
            }
            UpdateProgress();
            Settle();
        }

        // progresso da faixa: o Windows so manda a posicao de vez em quando, entao estima entre um aviso e outro
        void UpdateProgress()
        {
            var m = Media.Current;
            if (m == null || m.Duration <= 0) { progressFill.Width = 0; mElapsed.Text = mTotal.Text = ""; return; }
            if (!ReferenceEquals(m, mediaSeen)) { mediaSeen = m; mediaSeenAt = DateTime.Now; }
            double pos = m.Position + (m.Playing ? (DateTime.Now - mediaSeenAt).TotalSeconds : 0);
            pos = Math.Max(0, Math.Min(m.Duration, pos));
            progressFill.Width = pos / m.Duration * 172;
            mElapsed.Text = Clock(pos);
            mTotal.Text = "-" + Clock(m.Duration - pos);
        }

        static string Clock(double s)
        {
            int t = (int)Math.Round(s);
            return t >= 3600 ? (t / 3600) + ":" + (t / 60 % 60).ToString("00") + ":" + (t % 60).ToString("00") : (t / 60) + ":" + (t % 60).ToString("00");
        }

        // ------------------------------------------------------------ copiados
        public void OpenTab(int which)
        {
            tab = which;
            ShowTab();
            Expand(false);
        }

        void RenderClips()
        {
            clipList.Children.Clear();
            snipList.Children.Clear();
            if (!Config.S.ClipHistory)
            {
                var off = Ui.Col(Ui.Text("Histórico de cópias desligado", 13.5, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text("Ligue em Ajustes › Ilha e busca.", 11.5, Theme.SubBrush, FontWeights.Normal), 0, 4, 0, 0));
                off.Margin = new Thickness(6, 26, 0, 0);
                clipList.Children.Add(off);
            }
            else if (ClipHistory.Items.Count == 0)
            {
                var empty = Ui.Col(Ui.Text("Nada copiado ainda", 13.5, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text("O que você copiar aparece aqui. Fica só na memória.", 11.5, Theme.SubBrush, FontWeights.Normal), 0, 4, 0, 0));
                empty.Margin = new Thickness(6, 26, 0, 0);
                clipList.Children.Add(empty);
            }
            foreach (var it in ClipHistory.Items.Take(30)) clipList.Children.Add(ClipRow(it.Text, it.Code, ClipHistory.Ago(it.At), false));
            if (Config.S.Snippets.Count == 0)
            {
                var t = Ui.Text("Clique com o botão direito num item para fixar.", 11, Theme.WeakBrush, FontWeights.Normal);
                t.TextWrapping = TextWrapping.Wrap;
                t.Margin = new Thickness(4, 4, 6, 0);
                snipList.Children.Add(t);
            }
            foreach (var s in Config.S.Snippets) snipList.Children.Add(ClipRow(s, ClipHistory.LooksLikeCode(s), null, true));
        }

        Border ClipRow(string text, bool code, string ago, bool snippet)
        {
            var g = new Grid { Height = 30, Margin = new Thickness(8, 0, 8, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = Ui.Glyph(code ? "\uE943" : "\uE8C8", 11.5, ClipHistory.Pinned(text) && !snippet ? Theme.AccentLightBrush : Theme.WeakBrush);
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(ic);
            var t = Ui.Text(ClipHistory.OneLine(text, snippet ? 40 : 90), 12, Theme.TextBrush, FontWeights.Medium);
            if (code) { t.FontFamily = new FontFamily("Cascadia Mono, Consolas"); t.FontSize = 11.5; }
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            var right = Ui.Text(ago ?? "", 10.5, Theme.WeakBrush, FontWeights.Medium);
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            string value = text;
            var row = Ui.Button(g, 9, Brushes.Transparent, Theme.B(0xFFFFFF, 20), delegate
            {
                ClipHistory.Copy(value);
                right.Text = "copiado";
                right.Foreground = Theme.AccentLightBrush;
                var tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(520) };
                tm.Tick += delegate { tm.Stop(); Collapse(); };
                tm.Start();
            });
            row.ToolTip = snippet ? "Clique para copiar · botão direito desafixa" : "Clique para copiar · botão direito fixa";
            row.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ClipHistory.TogglePin(value); RenderClips(); };
            return row;
        }

        // ------------------------------------------------------------ comando longo no terminal
        void OnCommandDone(CommandResult r)
        {
            if (Modes.Quiet || toastRequest != null) return;
            bool ok = r.Exit == 0;
            string kind = ShellHooks.Kind(r.Command);
            string proj = "";
            try { if (!string.IsNullOrEmpty(r.Dir)) proj = " · " + System.IO.Path.GetFileName(r.Dir.TrimEnd('\\', '/')); } catch { }
            string title = kind + (ok ? " terminou em " : " falhou em ") + ShellHooks.Duration(r.Seconds);
            string sub = "$ " + ClipHistory.OneLine(r.Command, 64) + proj + (ok ? "" : " · código " + r.Exit);
            var res = r;
            Sounds.Play(ok ? "done" : "error");
            ShowToast(title, sub, ok ? "\uE73E" : "\uE783", false, 9, 540, new ToastButton("Abrir", true, delegate { ShellHooks.Focus(res); }));
            toastSub.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        }

        // ------------------------------------------------------------ bandeja de arquivos
        void OnDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            foreach (var f in files) if (!Shelf.Contains(f)) Shelf.Add(f);
            tab = 2;
            ShowTab();
            RenderShelf();
        }

        void RenderShelf()
        {
            shelfList.Children.Clear();
            shelfHint.Visibility = Shelf.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var path in Shelf.ToList())
            {
                var f = path;
                if (!File.Exists(f) && !Directory.Exists(f)) { Shelf.Remove(f); continue; }
                var img = new Image { Width = 40, Height = 40 };
                Icons.GetAsync(f, 64, Icons.THUMB, delegate(ImageSource src) { img.Source = src; });
                var name = Ui.Text(System.IO.Path.GetFileName(f), 10.5, Theme.TextBrush, FontWeights.Medium);
                name.MaxWidth = 76; name.HorizontalAlignment = HorizontalAlignment.Center;
                var tile = Ui.Col(Ui.M(img, 0, 4, 0, 4), name);
                tile.HorizontalAlignment = HorizontalAlignment.Center;
                var cell = new Border { Width = 84, Height = 74, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Child = tile, Cursor = Cursors.Hand, ToolTip = f };
                Point downAt = new Point();
                bool down = false;
                cell.MouseEnter += delegate { cell.Background = Theme.B(0xFFFFFF, 22); };
                cell.MouseLeave += delegate { cell.Background = Brushes.Transparent; };
                cell.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { down = true; downAt = e.GetPosition(cell); e.Handled = true; };
                cell.MouseMove += delegate(object s, MouseEventArgs e)
                {
                    if (!down || e.LeftButton != MouseButtonState.Pressed) return;
                    var p = e.GetPosition(cell);
                    if (Math.Abs(p.X - downAt.X) + Math.Abs(p.Y - downAt.Y) < 6) return;
                    down = false;
                    var data = new DataObject(DataFormats.FileDrop, new[] { f });
                    var res = DragDrop.DoDragDrop(cell, data, DragDropEffects.Copy | DragDropEffects.Move);
                    if (res == DragDropEffects.Move || !File.Exists(f) && !Directory.Exists(f)) { Shelf.Remove(f); RenderShelf(); }
                };
                cell.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { if (down) { down = false; AppIndex.Open(f, null); } };
                cell.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Shelf.Remove(f); RenderShelf(); };
                shelfList.Children.Add(cell);
            }
        }
    }

    // grade simples de N colunas (UniformGrid sem depender de Primitives no chamador)
    public class UniformGrid2
    {
        public readonly System.Windows.Controls.Primitives.UniformGrid Panel;
        public Thickness Margin { set { Panel.Margin = value; } }
        public UniformGrid2(int cols) { Panel = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols }; }
        public void Add(UIElement e) { Panel.Children.Add(e); }
    }
}
