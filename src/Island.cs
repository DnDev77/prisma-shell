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
        enum Mode { Idle, Live, Agent, Expanded, Toast }

        const double W = 780, H = 250, EW = 640, EH = 186;
        const double IS = 0.88;        // a Ilha inteira um pouco menor (escala a partir do topo central)
        const double IdleW = 64, IdleH = 21;
        Mode mode = Mode.Idle;
        double curW = IdleW, curH = IdleH, vW, vH, goalW = IdleW, goalH = IdleH, toastW = 470, toastH = 74;
        readonly Canvas root = new Canvas();
        readonly Path shape = new Path();
        readonly Canvas clipHost = new Canvas();
        readonly Grid live = new Grid(), agentLive = new Grid(), expanded = new Grid(), toast = new Grid(), idleView = new Grid();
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

            var fill = new LinearGradientBrush(Theme.C(0x000000, 252), Theme.C(0x0B0A10, 250), 90);
            fill.Freeze();
            shape.Fill = fill;
            shape.Stroke = Theme.B(0xFFFFFF, 20);
            shape.StrokeThickness = 1;
            shape.Effect = Ui.Shadow(26, 6, 0.5);
            root.Children.Add(shape);
            root.Children.Add(clipHost);
            root.RenderTransform = new ScaleTransform(IS, IS, W / 2, 0);
            Content = root;

            BuildLive();
            BuildAgentLive();
            BuildExpanded();
            BuildToast();
            BuildIdle();
            foreach (var v in new FrameworkElement[] { live, agentLive, expanded, toast, idleView }) { v.Opacity = 0; v.Visibility = Visibility.Collapsed; clipHost.Children.Add(v); }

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
            poll.Tick += delegate { Poll(); if (++pollCount % 14 == 0) Raise(); };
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
            ApplyConfig();
            Frame(true);
            FitHeight();
        }

        public void ApplyConfig()
        {
            if (App.RenderOnly) return;
            if (Config.S.Island && !fullscreen) { if (!IsVisible) Show(); }
            else if (IsVisible) Hide();
        }

        public void SetFullscreen(bool fs) { fullscreen = fs; ApplyConfig(); }

        int pollCount;

        // HWND_TOPMOST de novo, sem mover, redimensionar nem ativar
        public void Raise()
        {
            if (hwnd == IntPtr.Zero || !IsVisible || fullscreen) return;
            Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
        }

        void Place()
        {
            RECT work;
            monitor = Native.PrimaryMonitor(out work);
            Left = (monitor.Left + monitor.Width / 2.0) / scale - W / 2;
            Top = monitor.Top / scale;
        }

        static FrameworkElement Spark(double size, Brush fill) { return Assets.Orbit(size, fill); }

        // ------------------------------------------------------------ construcao das vistas
        // repouso: pilula pequena com o cubo do Prisma
        void BuildIdle()
        {
            idleView.Width = IdleW; idleView.Height = IdleH;
            var cube = new Image { Source = Assets.Mark(), Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            RenderOptions.SetBitmapScalingMode(cube, BitmapScalingMode.HighQuality);
            idleView.Children.Add(cube);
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
        }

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
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 34), Margin = new Thickness(0, 12, 0, 10) };
            progressFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.TextBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Child = progressFill;
            playGlyph = Ui.Glyph("\uE768", 20, Theme.TextBrush);
            var controls = Ui.Row(
                CtrlBtn(Ui.Glyph("\uE892", 15, Theme.TextBrush), delegate { Media.Previous(); }),
                Ui.M(CtrlBtn(playGlyph, delegate { Media.PlayPause(); }), 10, 0, 10, 0),
                CtrlBtn(Ui.Glyph("\uE893", 15, Theme.TextBrush), delegate { Media.Next(); }));
            mcol.Children.Add(mTitle); mcol.Children.Add(mArtist); mcol.Children.Add(track); mcol.Children.Add(controls);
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
            shelfHint = Ui.Text("Arraste arquivos para cá e leve-os para onde quiser", 13, Theme.SubBrush, FontWeights.Medium);
            shelfHint.HorizontalAlignment = HorizontalAlignment.Center;
            shelfHint.VerticalAlignment = VerticalAlignment.Center;
            shelfGrid.Children.Add(shelfHint);
            shelfList = new WrapPanel { Margin = new Thickness(10, 8, 10, 8) };
            shelfGrid.Children.Add(shelfList);
            var clear = Ui.Button(Ui.M(Ui.Text("Limpar", 11.5, Theme.TextBrush, FontWeights.SemiBold), 10, 4, 10, 5), 11, Theme.B(0xFFFFFF, 26), Theme.B(0xFFFFFF, 50), delegate { Shelf.Clear(); RenderShelf(); });
            clear.HorizontalAlignment = HorizontalAlignment.Right; clear.VerticalAlignment = VerticalAlignment.Bottom; clear.Margin = new Thickness(0, 0, 10, 8);
            shelfGrid.Children.Add(clear);
            drop.Child = shelfGrid;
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
            if (Media.Current != null && Media.Current.Playing) return Mode.Live;
            return Mode.Idle;
        }

        public void Collapse()
        {
            if (mode == Mode.Toast) return;
            SetMode(RestMode());
        }

        void Settle()
        {
            if (mode == Mode.Expanded || mode == Mode.Toast) return;
            var m = RestMode();
            if (m != mode) SetMode(m);
            else if (m == Mode.Agent) UpdateAgentLive();
        }

        public void ShowToast(string title, string sub, string glyph, bool spark, int seconds, double width, params ToastButton[] buttons)
        {
            if (!IsVisible && !App.RenderOnly) return;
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
                var g = new Grid { Height = 40, Margin = new Thickness(8, 0, 8, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var ic = Ui.Glyph(tool.Glyph, 14, Theme.TextBrush);
                ic.HorizontalAlignment = HorizontalAlignment.Left; ic.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(ic);
                var col = Ui.VCenter(Ui.Col(Ui.Text(tool.Name, 12, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text("No terminal", 11, Theme.SubBrush, FontWeights.Normal), 0, 1, 0, 0)));
                col.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(col, 1);
                g.Children.Add(col);
                var chip = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center, Background = Theme.B(0xFFFFFF, 20), Child = Ui.Text(tool.Running == 1 ? "rodando" : tool.Running + " rodando", 10.5, Theme.SubBrush, FontWeights.SemiBold) };
                Grid.SetColumn(chip, 2);
                g.Children.Add(chip);
                aiList.Children.Add(Ui.Button(g, 10, Brushes.Transparent, Theme.B(0xFFFFFF, 18), delegate { Collapse(); Agents.FocusTool(tool); }));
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
        }

        void SetMode(Mode m)
        {
            mode = m;
            FrameworkElement view = null;
            switch (m)
            {
                case Mode.Idle: goalW = IdleW; goalH = IdleH; view = idleView; break;
                case Mode.Live: goalW = 250; goalH = 32; view = live; break;
                case Mode.Agent: goalW = 320; goalH = 32; view = agentLive; UpdateAgentLive(); break;
                case Mode.Expanded: goalW = EW; goalH = EH; view = expanded; break;
                case Mode.Toast: goalW = toastW; goalH = toastH; view = toast; break;
            }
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
                a.BeginTime = TimeSpan.FromMilliseconds(m == Mode.Live || m == Mode.Agent ? 120 : 70);
                view.BeginAnimation(OpacityProperty, a);
                Canvas.SetLeft(view, (W - view.Width) / 2);
                Canvas.SetTop(view, 0);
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
            if (done) { animating = false; CompositionTarget.Rendering -= OnRender; FitHeight(); }
        }

        // janela transparente e redesenhada inteira a cada quadro (equalizador, hover...):
        // parada, ela fica so da altura da forma + sombra, em vez dos 250 px
        void FitHeight()
        {
            double want = Math.Ceiling(Math.Max(curH, goalH) * IS + 40);
            if (want < H && Math.Abs(Height - want) > 0.5) Height = want;
        }

        void Frame(bool first)
        {
            double w = Math.Max(20, curW), h = Math.Max(4, curH);
            double r = Math.Min(28, h / 2), ear = Math.Min(10, h / 3);
            var geo = Ui.NotchGeometry(w + ear * 2, h, r, ear);
            shape.Data = geo;
            double left = (W - w) / 2 - ear;
            Canvas.SetLeft(shape, left);
            Canvas.SetTop(shape, 0);
            var clip = Ui.NotchGeometry(w + ear * 2, h, r, ear).Clone();
            clip.Transform = new TranslateTransform(left, 0);
            clipHost.Clip = clip;
            clipHost.Width = W; clipHost.Height = H;
        }

        // ------------------------------------------------------------ mouse / hover
        void Poll()
        {
            if (!IsVisible) return;
            POINT p;
            Native.GetCursorPos(out p);
            double x = p.X / scale - Left, y = p.Y / scale - Top;
            double cw = curW * IS, ch = curH * IS;
            bool dragging = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
            double half = Math.Max(cw, 140) / 2 + 14;
            bool inside = x >= W / 2 - half && x <= W / 2 + half && y >= -2 && y <= ch + 14;
            bool onPill = Math.Abs(x - W / 2) <= cw / 2 + 6 && y >= -2 && y <= ch;
            bool topEdge = Math.Abs(x - W / 2) <= Math.Max(130, cw / 2) && y >= -2 && y <= 6;
            bool trigger = topEdge || (onPill && mode != Mode.Expanded);
            if (mode == Mode.Toast) return;
            if (mode != Mode.Expanded)
            {
                if (trigger)
                {
                    if (dragging) { tab = 2; ShowTab(); }
                    else if (mode == Mode.Agent) { tab = 1; ShowTab(); }
                    else if (tab == 2 && Shelf.Count == 0) { tab = 0; ShowTab(); }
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
                playGlyph.Text = "\uE768";
                Settle();
                return;
            }
            mTitle.Text = m.Title;
            mArtist.Text = m.Artist;
            playGlyph.Text = m.Playing ? "\uE769" : "\uE768";
            if (m.Art != null)
            {
                var ib = new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill };
                artBig.Background = ib; artBig.Child = null;
                artSmall.Background = ib;
            }
            progressFill.Width = m.Duration > 0 ? Math.Max(0, Math.Min(1, m.Position / m.Duration)) * 172 : 0;
            Settle();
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
