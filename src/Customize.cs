using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Prisma
{
    // Galeria "Personalizar Dock": widgets, pastas e apps com + / ✓, no estilo da referencia.
    public class CustomizeWindow : Window
    {
        static CustomizeWindow inst;
        const double PW = 1080, PH = 660, M = 36;
        readonly Image backdrop = new Image();
        readonly StackPanel sideList = new StackPanel();
        readonly StackPanel body = new StackPanel();
        readonly TextBlock title, count;
        readonly TextBox search = new TextBox();
        readonly Border usageFill = new Border();
        readonly TextBlock searchHint;
        readonly FrameworkElement usageWrap;
        string category = "Todos";

        public static void Open() { Open(null); }

        public static void Open(string cat)
        {
            GlassPopup.CloseAll();
            if (inst == null) inst = new CustomizeWindow();
            if (cat == "startup") cat = "Inicialização";
            if (cat != null) { if (inst.category != cat) inst.search.Text = ""; inst.category = cat; }
            inst.Present();
            inst.Activate();
        }

        CustomizeWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Title = "Personalizar Dock";
            Width = PW + M * 2; Height = PH + M * 2;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            backdrop.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(backdrop, BitmapScalingMode.Linear);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            // barra lateral
            var side = new StackPanel { Margin = new Thickness(16, 18, 14, 18) };
            var sb = new Border { CornerRadius = new CornerRadius(11), Background = Theme.B(0xFFFFFF, 18), Height = 40, Margin = new Thickness(0, 0, 0, 14) };
            var sg = new Grid();
            sg.Children.Add(Ui.M(Ui.Glyph("\uE721", 14, Theme.SubBrush), 12, 0, 0, 0));
            ((TextBlock)sg.Children[0]).HorizontalAlignment = HorizontalAlignment.Left;
            search.Style = (Style)Application.Current.Resources["Bare"];
            search.FontFamily = Theme.Font; search.FontSize = 14;
            search.VerticalAlignment = VerticalAlignment.Center;
            search.Margin = new Thickness(36, 0, 10, 0);
            searchHint = Ui.Text("Buscar", 14, Theme.WeakBrush, FontWeights.Normal);
            searchHint.IsHitTestVisible = false;
            searchHint.VerticalAlignment = VerticalAlignment.Center;
            searchHint.Margin = new Thickness(38, 0, 10, 0);
            sg.Children.Add(searchHint);
            search.TextChanged += delegate { searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Render(); };
            sg.Children.Add(search);
            sb.Child = sg;
            side.Children.Add(sb);
            side.Children.Add(sideList);
            grid.Children.Add(side);
            var line = new Border { Background = Theme.B(0xFFFFFF, 20), Margin = new Thickness(0, 18, 0, 18) };
            Grid.SetColumn(line, 1);
            grid.Children.Add(line);

            // cabecalho + conteudo
            var main = new DockPanel { Margin = new Thickness(26, 18, 22, 0) };
            var head = new Grid { Height = 44 };
            title = Ui.Display("", 22, Theme.TextBrush, FontWeights.SemiBold);
            count = Ui.Text("", 12, Theme.TextBrush, FontWeights.Bold);
            var countChip = new Border { CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 30), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(12, 0, 0, 0), Child = count, VerticalAlignment = VerticalAlignment.Center };
            var left = Ui.Row(Ui.VCenter(title), countChip);
            left.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(left);
            var usage = new Border { Width = 96, Height = 5, CornerRadius = new CornerRadius(3), Background = Theme.B(0xFFFFFF, 34), Child = usageFill, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 20, 0) };
            usageFill.HorizontalAlignment = HorizontalAlignment.Left;
            usageFill.CornerRadius = new CornerRadius(3);
            usageFill.Background = Theme.TextBrush;
            var done = Ui.Button(Ui.M(Ui.Text("Concluído", 14, Theme.B(0x0B0A10, 255), FontWeights.SemiBold), 20, 8, 20, 9), 18, Theme.B(0xF2F0F7, 255), Theme.B(0xFFFFFF, 255), delegate { Dismiss(); });
            usageWrap = Ui.Row(Ui.VCenter(Ui.Text("Espaço no Dock", 13, Theme.SubBrush, FontWeights.Medium)), usage);
            var right = Ui.Row(Ui.VCenter(usageWrap), Ui.VCenter(done));
            right.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(right);
            DockPanel.SetDock(head, System.Windows.Controls.Dock.Top);
            main.Children.Add(head);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 0, 0, 20) };
            main.Children.Add(scroll);
            Grid.SetColumn(main, 2);
            grid.Children.Add(main);

            var panel = GlassPanel.Build(null, 24, Theme.C(0x0E0D14, 188), grid);
            ((Border)panel.Children[0]).Background = new ImageBrush { Stretch = Stretch.Fill };
            panel.Width = PW; panel.Height = PH;
            var host = new Border { Child = panel, Margin = new Thickness(M), Effect = Ui.Shadow(46, 14, 0.55), CornerRadius = new CornerRadius(24) };
            Content = host;

            PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
            };
            Config.Changed += delegate { if (IsVisible) Render(); };
            AppIndex.Ready += delegate { if (IsVisible) Render(); };
        }

        public static FrameworkElement SnapContent(string cat) { return SnapContent(cat, null); }

        public static FrameworkElement SnapContent(string cat, string query)
        {
            var w = new CustomizeWindow();
            w.category = cat;
            if (query != null) w.search.Text = query;
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            double left = (mon.Left + mon.Width / 2.0) / s - w.Width / 2, top = (mon.Top + mon.Height / 2.0) / s - w.Height / 2 - 30;
            var snap = Glass.Snapshot((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
            var panel = (Grid)((Border)w.Content).Child;
            ((Border)panel.Children[0]).Background = new ImageBrush(snap) { Stretch = Stretch.Fill };
            w.Render();
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            return c;
        }

        void Present()
        {
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = (mon.Left + mon.Width / 2.0) / s - Width / 2;
            Top = (mon.Top + mon.Height / 2.0) / s - Height / 2 - 30;
            var snap = Glass.Snapshot((int)((Left + M) * s), (int)((Top + M) * s), (int)(PW * s), (int)(PH * s));
            var panel = (Grid)((Border)Content).Child;
            ((Border)panel.Children[0]).Background = snap != null ? (Brush)new ImageBrush(snap) { Stretch = Stretch.Fill } : Theme.B(0x16141D, 255);
            if (AppIndex.Apps.Count == 0) AppIndex.Refresh();
            Render();
            Opacity = 0;
            Show();
            Activate();
            BeginAnimation(OpacityProperty, Ui.Anim(1, 160, Ui.EaseOut));
        }

        void Dismiss()
        {
            var a = Ui.Anim(0, 110, Ui.EaseOut);
            a.Completed += delegate { Hide(); };
            BeginAnimation(OpacityProperty, a);
        }

        // ------------------------------------------------------------ render
        static readonly string[][] Cats =
        {
            new[] { "Todos", "\uF0E2" }, new[] { "Widgets", "\uE8A9" }, new[] { "Apps", "\uE71D" },
            new[] { "Pastas", "\uE8B7" }, new[] { "Papel de parede", "\uE771" }, new[] { "Ajustes", "\uE713" }, new[] { "Inicialização", "\uE7E8" }
        };

        void Render()
        {
            sideList.Children.Clear();
            foreach (var c in Cats)
            {
                var cat = c[0];
                bool on = cat == category;
                var row = Ui.Row(Ui.M(Ui.Glyph(c[1], 15, on ? Theme.B(0x0B0A10, 255) : Theme.TextBrush), 0, 0, 14, 0), Ui.Text(cat, 15, on ? Theme.B(0x0B0A10, 255) : Theme.TextBrush, FontWeights.SemiBold));
                row.VerticalAlignment = VerticalAlignment.Center;
                var b = Ui.Button(Ui.M(row, 14, 10, 14, 11), 11, on ? Theme.B(0xF2F0F7, 255) : Brushes.Transparent, on ? Theme.B(0xF2F0F7, 255) : Theme.B(0xFFFFFF, 20), delegate { category = cat; Render(); });
                b.Margin = new Thickness(0, 0, 0, 4);
                sideList.Children.Add(b);
            }

            body.Children.Clear();
            string q = Providers.Norm(search.Text.Trim());
            int total = 0;
            bool settingsLike = category == "Ajustes" || category == "Inicialização";
            searchHint.Text = settingsLike ? "Buscar ajuste" : "Buscar";
            usageWrap.Visibility = settingsLike ? Visibility.Collapsed : Visibility.Visible;
            if (category == "Ajustes") { title.Text = "Ajustes"; count.Text = RenderSettings(q).ToString(); UpdateUsage(); return; }
            if (category == "Inicialização") { title.Text = "Inicialização"; RenderStartup(q); return; }
            if (category == "Papel de parede") { title.Text = "Papel de parede"; RenderWallpapers(); UpdateUsage(); return; }
            if (category == "Todos" || category == "Widgets")
            {
                var cards = DockWidget.All.Where(id => q.Length == 0 || Providers.Norm(DockWidget.Title(id)).Contains(q))
                    .Select(id => WidgetCard(id)).ToList();
                total += cards.Count;
                Section("Widgets", cards);
            }
            if (category == "Todos" || category == "Pastas")
            {
                var folders = KnownFolders().Where(f => q.Length == 0 || Providers.Norm(f.Key).Contains(q)).Select(f => FolderCard(f.Key, f.Value)).ToList();
                total += folders.Count;
                Section("Pastas", folders);
            }
            if (category == "Todos" || category == "Apps")
            {
                var apps = AppIndex.Apps.Where(a => q.Length == 0 || Providers.Score(q, a.Name) > 0)
                    .OrderByDescending(a => Pinned(a.Target)).ThenBy(a => a.Name).Take(category == "Apps" || q.Length > 0 ? 400 : 40).Select(a => AppCard(a)).ToList();
                total += apps.Count;
                Section("Apps", apps);
            }
            title.Text = category == "Todos" ? "Todos os itens" : category;
            count.Text = total.ToString();
            UpdateUsage();
        }

        void UpdateUsage()
        {
            double w = Config.S.Pins.Count * (Config.S.IconSize + 7) + Config.S.Widgets.Count * Config.S.IconSize * 3.4 + 4 * Config.S.IconSize;
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double frac = Math.Min(1, w / (mon.Width / App.Scale - 80));
            usageFill.Width = Math.Max(4, 96 * frac);
            usageFill.Background = frac > 0.92 ? Theme.B(0xF0566A, 255) : Theme.TextBrush;
        }

        void Section(string name, List<FrameworkElement> cards)
        {
            if (cards.Count == 0) return;
            body.Children.Add(Ui.M(Ui.Text(name, 14, Theme.SubBrush, FontWeights.SemiBold), 2, 14, 0, 10));
            var wrap = new WrapPanel();
            foreach (var c in cards) wrap.Children.Add(c);
            body.Children.Add(wrap);
        }

        FrameworkElement Card(UIElement icon, string name, bool added, Action toggle)
        {
            var mark = Ui.Glyph(added ? "\uE73E" : "\uE710", 10, added ? Theme.B(0x0B0A10, 255) : Theme.TextBrush);
            var markBg = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = added ? Theme.TextBrush : Theme.B(0xFFFFFF, 50), Child = mark, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var label = Ui.Row(Ui.VCenter(Ui.Text(name, 14, Theme.TextBrush, FontWeights.SemiBold)), markBg);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)label.Children[0]).MaxWidth = 140;
            var col = Ui.Col(icon, Ui.M(label, 0, 12, 0, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            col.HorizontalAlignment = HorizontalAlignment.Center;
            var card = new Border
            {
                Width = 176, Height = 128, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 12, 12),
                Background = Theme.B(0xFFFFFF, 12), BorderBrush = added ? Theme.B(0xFFFFFF, 220) : Theme.B(0xFFFFFF, 22),
                BorderThickness = new Thickness(added ? 1.6 : 1), Child = col, Cursor = Cursors.Hand
            };
            card.MouseEnter += delegate { card.Background = Theme.B(0xFFFFFF, 22); };
            card.MouseLeave += delegate { card.Background = Theme.B(0xFFFFFF, 12); };
            card.MouseLeftButtonUp += delegate { toggle(); };
            return card;
        }

        FrameworkElement WidgetCard(string id)
        {
            bool added = Config.S.Widgets.Contains(id);
            var ic = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(12), Background = Theme.B(0xFFFFFF, 24), Child = Ui.Glyph(DockWidget.Glyph(id), 21, Theme.AccentLightBrush), HorizontalAlignment = HorizontalAlignment.Center };
            return Card(ic, DockWidget.Title(id), added, delegate
            {
                if (added) Config.S.Widgets.Remove(id); else Config.S.Widgets.Add(id);
                Config.Touch();
            });
        }

        static IEnumerable<KeyValuePair<string, string>> KnownFolders()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var list = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Downloads", Path.Combine(home, "Downloads")),
                new KeyValuePair<string, string>("Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                new KeyValuePair<string, string>("Área de Trabalho", Environment.GetFolderPath(Environment.SpecialFolder.Desktop)),
                new KeyValuePair<string, string>("Imagens", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                new KeyValuePair<string, string>("Vídeos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos))
            };
            foreach (var r in AppIndex.DefaultRoots().Where(Directory.Exists).Take(4))
                list.Add(new KeyValuePair<string, string>(new DirectoryInfo(r).Name + " (" + r.Substring(0, 2) + ")", r));
            return list.Where(k => Directory.Exists(k.Value));
        }

        FrameworkElement FolderCard(string name, string path)
        {
            bool added = Pinned(path);
            var img = new Image { Width = 48, Height = 48, Source = Icons.Get(path, 96, Icons.ICONONLY) };
            return Card(img, name, added, delegate
            {
                if (added) Config.S.Pins.RemoveAll(p => string.Equals(p.Target, path, StringComparison.OrdinalIgnoreCase));
                else Config.S.Pins.Add(new PinItem { Name = name, Target = path });
                Config.Touch();
            });
        }

        FrameworkElement AppCard(AppEntry a)
        {
            bool added = Pinned(a.Target);
            var img = new Image { Width = 48, Height = 48 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Icons.GetAsync(a.Target, 96, Icons.ICONONLY, delegate(ImageSource src) { img.Source = src; });
            return Card(img, a.Name, added, delegate
            {
                if (added) Config.S.Pins.RemoveAll(p => string.Equals(p.Target, a.Target, StringComparison.OrdinalIgnoreCase));
                else Config.S.Pins.Add(new PinItem { Name = a.Name, Target = a.Target, Exe = a.Exe, Aumid = a.Aumid });
                Config.Touch();
            });
        }

        static bool Pinned(string target) { return Config.S.Pins.Any(p => string.Equals(p.Target, target, StringComparison.OrdinalIgnoreCase)); }

        // ------------------------------------------------------------ ajustes: cartoes agrupados, textos curtos e "Saiba mais"
        class SRow
        {
            public string Group, Glyph, Title, Sub, More;
            public Func<FrameworkElement> Control;
            public SRow(string group, string glyph, string title, string sub, string more, Func<FrameworkElement> control) { Group = group; Glyph = glyph; Title = title; Sub = sub; More = more; Control = control; }
        }

        List<SRow> SettingsRows()
        {
            var d = DockWindow.Instance;
            return new List<SRow>
            {
                new SRow("Aparência", "\uE790", "Cor de destaque", "Em todo o shell", "Aplica na hora: o shell reinicia em um segundo e os papéis de parede do Prisma são refeitos na nova cor. O círculo colorido abre a roda de cores; quem tem o código pode escrever em hexadecimal, como FF6A3D.", () => AccentPicker()),
                new SRow("Dock", "\uE8A3", "Ampliação", "Ícones crescem sob o cursor", null, () => Ui.Toggle(Config.S.Magnify, v => { Config.S.Magnify = v; Config.Save(); if (d != null) d.Configure(); Render(); })),
                new SRow("Dock", "\uE73F", "Ocultar automaticamente", "Fica escondido e aparece ao encostar o mouse na borda", null, () => Ui.Toggle(Config.S.AutoHide, v => { Config.S.AutoHide = v; Config.Save(); if (d != null) d.Configure(); Render(); })),
                new SRow("Dock", "\uE740", "Janelas param acima do Dock", "Ligado, apps maximizados não ficam embaixo do Dock", null, () => Ui.Toggle(Config.S.ReserveDockSpace, v => { Config.S.ReserveDockSpace = v; Config.Save(); if (d != null) d.Configure(); Render(); })),
                new SRow("Dock", "\uE7C4", "Apps abertos", "Mostra apps não fixados", null, () => Ui.Toggle(Config.S.ShowRunning, v => { Config.S.ShowRunning = v; Config.Save(); if (d != null) d.Rebuild(); Render(); })),
                new SRow("Dock", "\uE7FC", "Jogos no Dock", "Atalho para a biblioteca", null, () => Ui.Toggle(Config.S.GamesInDock, v => { Config.S.GamesInDock = v; Config.Save(); if (d != null) d.Rebuild(); Render(); })),
                new SRow("Dock", "\uE740", "Tamanho dos ícones", "Pequeno, médio ou grande", null, () => Seg(new[] { new[] { "P", "44" }, new[] { "M", "52" }, new[] { "G", "62" } }, Config.S.IconSize.ToString(), v => { Config.S.IconSize = int.Parse(v); Config.Save(); if (d != null) d.Configure(); })),
                new SRow("Dock", "\uE91B", "Indicador de app aberto", "Embaixo do ícone", null, () => Seg(new[] { new[] { "Ponto", "dot" }, new[] { "Traço", "bar" }, new[] { "Nenhum", "none" } }, Config.S.DockIndicator ?? "dot", v => { Config.S.DockIndicator = v; Config.Save(); if (d != null) d.Configure(); })),
                new SRow("Dock", "\uE71A", "Cantos", "O estilo decide, ou escolha", null, () => Seg(new[] { new[] { "Estilo", "" }, new[] { "Pílula", "pill" }, new[] { "Suave", "soft" }, new[] { "Retos", "square" } }, Config.S.DockCorners ?? "", v => { Config.S.DockCorners = v; Config.Save(); if (d != null) d.Configure(); })),
                new SRow("Dock", "\uE7F4", "Monitores", "Onde o Dock aparece", "Todos: um Dock em cada monitor. Principal: só no monitor principal. Segue o mouse: um Dock só, que vai para o monitor onde o mouse encostar na borda do Dock. Em tela cheia, só o Dock daquele monitor some.", () => Seg(new[] { new[] { "Todos", "all" }, new[] { "Principal", "primary" }, new[] { "Segue o mouse", "mouse" } }, DockMonitors.Mode, v => { Config.S.DockMonitors = v; Config.Save(); if (d != null) d.Configure(); })),
                new SRow("Dock", "\uE90D", "Posição do Dock", "Embaixo ou de lado", "Cada monitor tem o seu lugar. De lado, os widgets viram quadrados do tamanho dos ícones. Se não couber tudo, os ícones encolhem e os últimos widgets da lista ficam de fora só naquele monitor. O clique direito no Dock também muda a posição.", () => PlacePicker()),

                new SRow("Ilha e busca", "\uE8A1", "Ilha no topo", "Mídia, agentes, cópias e avisos", null, () => Ui.Toggle(Config.S.Island, v => { Config.S.Island = v; Config.Save(); if (Island.Instance != null) Island.Instance.ApplyConfig(); })),
                new SRow("Ilha e busca", "\uE721", "Tecla Win abre a Busca", "No lugar do Iniciar", "Ctrl+Esc continua abrindo o Iniciar original. Win+Shift+A pergunta ao Claude sobre a janela em foco.", () => Ui.Toggle(Config.S.WinKeySearch, v => { Config.S.WinKeySearch = v; WinKey.Enabled = v; Config.Save(); })),
                new SRow("Ilha e busca", "\uE737", "Alt+Tab com visão geral", "Miniaturas ao vivo das janelas", "Segure Alt e aperte Tab para navegar; solte para trocar. Win+Tab abre a mesma visão. Digite para filtrar, Ctrl+W fecha a janela selecionada.", () => Ui.Toggle(Config.S.AltTab, v => { Config.S.AltTab = v; Config.Save(); })),
                new SRow("Ilha e busca", "\uE77F", "Histórico de cópias", "Últimos 30 textos, na Ilha", "Fica só na memória e some ao reiniciar. Senhas copiadas de gerenciadores são ignoradas. Clique com o botão direito num item para fixar como trecho.", () => Ui.Toggle(Config.S.ClipHistory, v => { Config.S.ClipHistory = v; if (!v) ClipHistory.Clear(); Config.Save(); })),

                new SRow("Janelas e sistema", "\uE895", "Atualizações automáticas", "Versão " + Brand.Version + ", procura no GitHub ao iniciar", "Quando sai uma versão nova, o Prisma baixa em segundo plano e avisa na Ilha. Se você não responder, ele atualiza sozinho quando o PC ficar parado por alguns minutos. Ligar aqui também procura na hora.", () => Ui.Toggle(Config.S.AutoUpdate, v => { Config.S.AutoUpdate = v; Config.Save(); if (v) Updater.Check(true); })),
                new SRow("Janelas e sistema", "\uE9E9", "Central de controle", "Win+A: Wi-Fi, Bluetooth, brilho, som e energia", "Abre no canto superior direito, no lugar da Central de Ações do Windows. Também tem Não perturbe, luz noturna, microfone mudo e Modo Jogo. O brilho funciona em notebooks e em monitores com DDC/CI.", () => Ui.Toggle(Config.S.ControlCenter, v => { Config.S.ControlCenter = v; Config.Save(); })),
                new SRow("Janelas e sistema", "\uE89F", "Layouts de janela", "Arraste uma janela até o topo da tela", "Aparece uma pílula com seis layouts: metades, dois terços, terços, quartos, Dev e centro. Solte a janela numa área e ela encaixa, com o mesmo respiro do Modo Dev.", () => Ui.Toggle(Config.S.SnapZones, v => { Config.S.SnapZones = v; Config.Save(); })),
                new SRow("Janelas e sistema", "\uE718", "Sempre no topo", "Win+Ctrl+T fixa a janela em foco", "A janela fixada ganha uma moldura fina na cor de destaque e fica acima das outras. Aperte de novo para soltar.", () => Ui.Toggle(Config.S.PinTop, v => { Config.S.PinTop = v; if (!v) PinTop.UnpinAll(); Config.Save(); })),
                new SRow("Janelas e sistema", "\uE793", "Luz noturna automática", "Tom quente das 19h às 7h", "A luz noturna do Prisma ajusta a cor de todos os monitores, mesmo onde a do Windows não funciona. Ligar ou desligar na Central de controle vale até a próxima virada de horário.", () => Ui.Toggle(Config.S.NightLightAuto, v => { Config.S.NightLightAuto = v; Config.Save(); })),

                new SRow("IA", "\uE99A", "Agentes na Ilha", "Claude Code, Codex, Gemini e outros", "Instala hooks no Claude Code e o notify do Codex para mostrar tarefas, permissões e conclusões. Gemini CLI, Copilot CLI, Qwen Code, OpenCode, Cursor Agent e Aider aparecem quando estão rodando. Os arquivos originais ficam com backup (.prisma-backup).", () => Ui.Toggle(Config.S.AgentHooks, v => { Config.S.AgentHooks = v; Config.Save(); Agents.Integrate(v); })),
                new SRow("IA", "\uE756", "Aviso de comandos longos", "Build e testes avisam ao terminar", "Comandos do PowerShell com mais de 10 s avisam na Ilha, com o tempo e o código de saída. Adiciona uma linha ao seu perfil do PowerShell; desligar remove a linha.", () => Ui.Toggle(Config.S.CommandNotify, v => { Config.S.CommandNotify = v; Config.Save(); ShellHooks.Install(v); })),
                new SRow("IA", "\uE8BD", "Velocidade do Claude", "Quando o Claude responde na busca", "Rápida usa o Haiku: responde em poucos segundos. Completa usa o modelo padrão do seu Claude Code.", () => Seg(new[] { new[] { "Rápida", "haiku" }, new[] { "Completa", "" } }, Config.S.AskModel ?? "", v => { Config.S.AskModel = v; Config.Save(); })),
                new SRow("IA", "\uE8F2", "Assistente", AssistantSub(), "Com a CLI instalada, a resposta aparece dentro da busca e da Home. Claude (app) e ChatGPT (app) abrem o app de desktop com a pergunta escrita: é só apertar Enter lá. Sem nenhum dos dois, a pergunta abre no navegador. Esmaecidos ainda não estão instalados; instale pelo Prisma Hub.", () => AssistantPicker()),
                new SRow("IA", "\uE950", "Modelo do Ollama", "Quando o assistente é o Ollama", "Qualquer modelo baixado com ollama pull, como llama3.2, qwen2.5 ou gemma3.", () => Field(Config.S.OllamaModel ?? "llama3.2", "llama3.2", v => { v = v.Trim(); if (v.Length > 0) { Config.S.OllamaModel = v; Config.Save(); } })),

                new SRow("Área de trabalho", "\uE80F", "Tela Hoje", "Ao chegar na área de trabalho", null, () => Ui.Toggle(Config.S.Greeting, v => { Config.S.Greeting = v; Config.Save(); })),
                new SRow("Área de trabalho", "\uEA8F", "Notificações do Prisma", "Avisos em vidro, no lugar dos do Windows", null, () => Ui.Toggle(Config.S.PrismaNotify, v => { Config.S.PrismaNotify = v; Config.Save(); Notify.Apply(); })),
                new SRow("Área de trabalho", "\uE767", "Sons da interface", "Discretos, mudos no Modo Jogo", null, () => Ui.Toggle(Config.S.UiSounds, v => { Config.S.UiSounds = v; Config.Save(); if (v) Sounds.Play("notice"); })),
                new SRow("Área de trabalho", "\uE714", "Som nas gravações", "Grava o que sai nas caixas de som junto com a tela", "Os botões de capturar e gravar ficam na aba Bandeja da Ilha e na busca. O microfone não é gravado. As fotos vão para Imagens\\Prisma e os vídeos para Vídeos\\Prisma.", () => Ui.Toggle(Config.S.RecordSound, v => { Config.S.RecordSound = v; Config.Save(); })),
                new SRow("Área de trabalho", "\uE9D9", "Painel de jogo", "GPU, CPU e memória durante o jogo", "Aparece no topo em jogos em tela cheia sem borda. Em tela cheia exclusiva o Windows não deixa nada por cima.", () => Ui.Toggle(Config.S.GameHud, v => { Config.S.GameHud = v; Config.Save(); })),

                new SRow("Ilha", "\uE771", "Estilo da Ilha", "Muda na hora, sem reiniciar", "Clássica é o notch preto colado no topo. Pílula e Vidro flutuam um pouco abaixo da borda. Neon ganha um halo na cor de destaque, Mínima vira um traço fino quando está parada e Cor tinge a Ilha com o destaque.", () => IslandLook.Picker()),
                new SRow("Ilha", "\uE740", "Tamanho da Ilha", "Compacta, normal ou grande", null, () => Seg(new[] { new[] { "Compacta", "compact" }, new[] { "Normal", "normal" }, new[] { "Grande", "large" } }, Config.S.IslandSize ?? "normal", v => { Config.S.IslandSize = v; Config.Save(); IslandLook.Apply(); })),
                new SRow("Ilha", "\uE7C2", "Posição da Ilha", "Arraste a Ilha para qualquer lugar da tela", "Segure e arraste a Ilha, aberta ou fechada. Fora do topo ela vira uma pílula solta. Solte perto da borda de cima para grudar de novo, ou no centro do topo para voltar ao lugar de sempre.", () => Ui.Button(Ui.M(Ui.Text("Voltar ao topo", 12.5, Theme.TextBrush, FontWeights.SemiBold), 12, 5, 12, 6), 8, Theme.B(0xFFFFFF, 22), Theme.B(0xFFFFFF, 40), delegate { if (Island.Instance != null) Island.Instance.ResetPosition(); })),
                new SRow("Ilha", "\uE8B0", "Abrir a Ilha", "Ao passar o mouse ou só ao clicar", "Mesmo no modo de clique, arrastar um arquivo até o topo abre a bandeja.", () => Seg(new[] { new[] { "Passar o mouse", "1" }, new[] { "Clique", "0" } }, Config.S.IslandHover ? "1" : "0", v => { Config.S.IslandHover = v == "1"; Config.Save(); })),
                new SRow("Ilha", "\uE916", "Duração dos avisos", "Quanto tempo os avisos ficam na tela", "Vale para lembretes, comandos longos, downloads e conclusões de agentes. Pedidos de permissão dos agentes não mudam.", () => Seg(new[] { new[] { "Curta", "short" }, new[] { "Normal", "normal" }, new[] { "Longa", "long" } }, Config.S.IslandToastTime ?? "normal", v => { Config.S.IslandToastTime = v; Config.Save(); })),
                new SRow("Ilha", "\uE9E9", "Atividades ao vivo", "O que aparece na Ilha", "Música mostra a faixa nova por alguns segundos. Volume e Fones aparecem ao mudar o volume ou a saída de áudio. Bateria avisa ao conectar o carregador e quando está fraca. Timer e Downloads ficam na Ilha enquanto duram; Eventos mostra a contagem regressiva nos últimos 10 minutos.", () => IslandLook.ActivityPicker()),

                new SRow("Widgets", "\uE753", "Cidade do clima", "Widget Clima, no Dock e na Home", "Previsão do Open-Meteo, sem conta e sem chave. Só o nome da cidade sai do seu PC.", () => Field(Config.S.WeatherCity ?? "", "ex.: São Paulo", v => { v = v.Trim(); if (v == (Config.S.WeatherCity ?? "")) return; Config.S.WeatherCity = v; Config.Save(); Weather.Refresh(true); })),
                new SRow("Widgets", "\uE916", "Contagem regressiva", "Nome do evento", null, () => Field(Config.S.CountdownLabel ?? "", "ex.: Lançamento", v => { Config.S.CountdownLabel = v.Trim(); Config.Save(); if (DockWindow.Instance != null) DockWindow.Instance.TickWidgets(); })),
                new SRow("Widgets", "\uE787", "Data da contagem", "Dia e, se quiser, a hora", "Formatos aceitos: 25/12/2026, 25/12/2026 18:00 ou 25/12 (o próximo 25 de dezembro).", () => Field(Config.S.CountdownDate ?? "", "dd/mm/aaaa hh:mm", v => { Config.S.CountdownDate = v.Trim(); Config.Save(); if (DockWindow.Instance != null) DockWindow.Instance.TickWidgets(); })),
                new SRow("Você", "\uE77B", "Seu nome", "Usado na saudação", null, () => Field(Config.S.DisplayName ?? "", "como prefere ser chamado", v => { Config.S.DisplayName = v.Trim(); Config.Save(); })),
                new SRow("Você", "\uE774", "Usuário do GitHub", "Contribuições e sequência", null, () => Field(Config.S.GitHubUser ?? "", "seu-usuario", v => { Config.S.GitHubUser = v.Trim().TrimStart('@'); Config.Save(); GitHub.Refresh(true); })),
            };
        }

        int RenderSettings(string q)
        {
            var list = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Width = 640, HorizontalAlignment = HorizontalAlignment.Left };
            if (q.Length == 0)
            {
                list.Children.Add(DockPreview());
                // estilos do Dock: miniaturas sobre o papel de parede
                list.Children.Add(Ui.M(Ui.Text(Track("ESTILO DO DOCK"), 10.5, Theme.WeakBrush, FontWeights.Bold), 4, 20, 0, 8));
                list.Children.Add(new Border { Child = DockLook.Picker(Wallpapers.CurrentThumb(200), Render), Padding = new Thickness(14, 14, 6, 12), CornerRadius = new CornerRadius(16), Background = Theme.B(0xFFFFFF, 10), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1) });
            }
            var rows = SettingsRows().Where(r => q.Length == 0 || Providers.Norm(r.Title + " " + r.Sub + " " + r.More + " " + r.Group).Contains(q)).ToList();
            foreach (var grp in rows.GroupBy(r => r.Group))
            {
                list.Children.Add(Ui.M(Ui.Text(Track(grp.Key.ToUpperInvariant()), 10.5, Theme.WeakBrush, FontWeights.Bold), 4, 20, 0, 8));
                var card = new StackPanel();
                bool first = true;
                foreach (var r in grp)
                {
                    if (!first) card.Children.Add(new Border { Height = 1, Background = Theme.B(0xFFFFFF, 14), Margin = new Thickness(62, 0, 0, 0) });
                    first = false;
                    card.Children.Add(SettingLine(r));
                }
                list.Children.Add(new Border { Child = card, CornerRadius = new CornerRadius(16), Background = Theme.B(0xFFFFFF, 10), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1) });
            }
            if (rows.Count == 0) list.Children.Add(Ui.M(Ui.Text("Nenhum ajuste com “" + search.Text.Trim() + "”", 14, Theme.SubBrush, FontWeights.Medium), 4, 20, 0, 0));
            body.Children.Add(list);
            return rows.Count;
        }

        static string Track(string s) { return string.Join("\u200A", s.ToCharArray().Select(c => c.ToString()).ToArray()); }

        FrameworkElement SettingLine(SRow r)
        {
            var g = new Grid { MinHeight = 60, Margin = new Thickness(14, 0, 16, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Background = Theme.B(Theme.AccentRgb, 46), BorderBrush = Theme.B(Theme.AccentLightRgb, 60), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 13, 0, 0) };
            tile.Child = Ui.Glyph(r.Glyph, 15, Theme.B(Theme.Mix(Theme.AccentRgb, 0xFFFFFF, 0.6), 255));
            g.Children.Add(tile);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 11, 16, 11) };
            text.Children.Add(Ui.Text(r.Title, 14.5, Theme.TextBrush, FontWeights.SemiBold));
            var sub = Ui.Row(Ui.Text(r.Sub, 12, Theme.SubBrush, FontWeights.Normal));
            sub.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(sub);
            if (r.More != null)
            {
                var more = Ui.Text(r.More, 12, Theme.SubBrush, FontWeights.Normal);
                more.TextWrapping = TextWrapping.Wrap;
                more.TextTrimming = TextTrimming.None;
                more.Margin = new Thickness(0, 6, 0, 2);
                more.Visibility = Visibility.Collapsed;
                var link = Ui.Text("Saiba mais", 12, Theme.AccentLightBrush, FontWeights.SemiBold);
                link.Margin = new Thickness(8, 0, 0, 0);
                link.Cursor = Cursors.Hand;
                link.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    bool open = more.Visibility != Visibility.Visible;
                    more.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    link.Text = open ? "Menos" : "Saiba mais";
                };
                sub.Children.Add(link);
                text.Children.Add(more);
            }
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var ctl = r.Control();
            ctl.VerticalAlignment = VerticalAlignment.Top;
            ctl.Margin = new Thickness(0, 17, 0, 0);
            if (ctl is Border && ((Border)ctl).Width > 100) ctl.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetColumn(ctl, 2);
            g.Children.Add(ctl);
            return g;
        }

        // uma linha por monitor: embaixo, esquerda, direita ou sem Dock
        FrameworkElement PlacePicker()
        {
            var col = new StackPanel();
            var mons = DockMonitors.All();
            bool only = DockMonitors.Mode == "primary";
            int n = 1;
            foreach (var mon in mons.OrderByDescending(x => x.Primary))
            {
                var m = mon;
                string label = DockMonitors.Label(m, n++);
                if (only && !m.Primary) continue;
                var opts = new List<string[]> { new[] { "Embaixo", "bottom" }, new[] { "Esquerda", "left" }, new[] { "Direita", "right" } };
                if (!only && mons.Count > 1) opts.Add(new[] { "Sem Dock", "off" });
                string cur = only ? DockMonitors.Edge(m) : DockMonitors.Place(m);
                var seg = Seg(opts.ToArray(), cur, v => { DockMonitors.SetPlace(m, v); if (DockWindow.Instance != null) DockWindow.Instance.Configure(); });
                seg.HorizontalAlignment = HorizontalAlignment.Right;
                if (mons.Count > 1) col.Children.Add(Ui.M(Ui.Text(label, 12, Theme.SubBrush, FontWeights.Medium), 4, col.Children.Count > 0 ? 10 : 0, 0, 5));
                col.Children.Add(seg);
            }
            col.Children.Add(new Border { Height = 14 });
            return col;
        }

        FrameworkElement AccentPicker()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            uint cur = Theme.AccentRgb;
            foreach (var p in Theme.AccentPresets)
            {
                uint rgb = Theme.ParseHex(p[1], Theme.DefaultAccent);
                bool on = rgb == cur;
                var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Theme.B(Theme.C(rgb)), BorderBrush = on ? Theme.TextBrush : Theme.B(0xFFFFFF, 34), BorderThickness = new Thickness(on ? 2 : 1), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, ToolTip = p[0], VerticalAlignment = VerticalAlignment.Center };
                string hex = p[1];
                dot.MouseLeftButtonUp += delegate { ApplyAccent(hex); };
                row.Children.Add(dot);
            }
            // roda de cores: qualquer cor sem precisar saber o codigo
            var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(Theme.C(ColorWheel.FromHsv(i * 60 % 360, 0.85, 1)), i / 6.0));
            bool own = !Theme.AccentPresets.Any(p => Theme.ParseHex(p[1], Theme.DefaultAccent) == cur);
            var wheel = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = rainbow, BorderBrush = own ? Theme.TextBrush : Theme.B(0xFFFFFF, 60), BorderThickness = new Thickness(own ? 2 : 1), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = "Escolher na roda de cores", VerticalAlignment = VerticalAlignment.Center };
            wheel.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; GlassPopup.Open(wheel, new ColorWheel(cur, rgb => ApplyAccent(Theme.Hex(rgb).TrimStart('#'))), ColorWheel.W, ColorWheel.H); };
            row.Children.Add(wheel);
            var box = Field(Theme.Hex(cur).TrimStart('#'), "hex", v => ApplyAccent(v));
            box.Width = 82;
            box.Margin = new Thickness(4, 0, 0, 0);
            box.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(box);
            return row;
        }

        static string AssistantSub()
        {
            var a = Assistants.Current;
            if (a.App != null && !Assistants.ToApp)
                return AiApps.Installed(AiApps.Get(a.App)) ? "Esta versão do app não recebe perguntas, abre no navegador" : a.Name + " não instalado, abre no navegador";
            if (a.Tool == null && a.Id != "ollama") return a.Note;
            return Assistants.CanInline(a) ? a.Note : a.Name + " não instalado, abre no navegador";
        }

        // Chips em duas linhas: CLIs instaladas em destaque, as que faltam esmaecidas.
        FrameworkElement AssistantPicker()
        {
            var wrap = new WrapPanel { Width = 300, HorizontalAlignment = HorizontalAlignment.Right };
            string cur = Assistants.Current.Id;
            foreach (var a in Assistants.All)
            {
                string id = a.Id;
                bool on = cur == id;
                bool ready = a.App != null ? AiApps.Installed(AiApps.Get(a.App)) : a.Web != null && a.Tool == null ? true : Assistants.CanInline(a);
                var label = Ui.Text(a.Name, 12, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold);
                var b = Ui.Button(Ui.M(label, 10, 4, 10, 5), 9, on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 14), on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 30),
                    delegate { Config.S.Assistant = id; Config.Save(); Render(); });
                b.Margin = new Thickness(0, 0, 5, 5);
                b.Opacity = ready || on ? 1 : 0.5;
                b.ToolTip = a.Note + (ready ? "" : " (não instalado)");
                wrap.Children.Add(b);
            }
            return wrap;
        }

        static void ApplyAccent(string hex)
        {
            uint rgb = Theme.ParseHex(hex, 0xFFFFFFFF);
            if (rgb == 0xFFFFFFFF || rgb == Theme.AccentRgb) return;
            Config.S.AccentColor = rgb.ToString("X6");
            Config.Save();
            App.Restart("--customize");
        }

        FrameworkElement Seg(string[][] opts, string current, Action<string> set)
        {
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            var bg = new Border { CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 16), Padding = new Thickness(3), Child = seg };
            foreach (var o in opts)
            {
                string val = o[1];
                bool on = current == val;
                var b = Ui.Button(Ui.M(Ui.Text(o[0], 12.5, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold), 12, 4, 12, 5), 8, on ? Theme.AccentBrush : Brushes.Transparent, on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 24),
                    delegate { set(val); Render(); });
                seg.Children.Add(b);
            }
            return bg;
        }

        static FrameworkElement Field(string value, string placeholder, Action<string> commit)
        {
            var box = new TextBox { Style = (Style)Application.Current.Resources["Bare"], Text = value, FontFamily = Theme.Font, FontSize = 13.5, Foreground = Theme.TextBrush, VerticalAlignment = VerticalAlignment.Center };
            var ph = Ui.Text(placeholder, 13.5, Theme.WeakBrush, FontWeights.Normal);
            ph.IsHitTestVisible = false; ph.VerticalAlignment = VerticalAlignment.Center; ph.Margin = new Thickness(2, 0, 0, 0);
            ph.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate { ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            box.LostKeyboardFocus += delegate { commit(box.Text); };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; commit(box.Text); Keyboard.ClearFocus(); } };
            var inner = new Grid();
            inner.Children.Add(ph);
            inner.Children.Add(box);
            return new Border { Width = 220, CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 16), BorderBrush = Theme.B(0xFFFFFF, 26), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7), Child = inner };
        }

        // ------------------------------------------------------------ previa do Dock ao vivo
        FrameworkElement DockPreview()
        {
            const double H = 168;
            var g = new Grid { Height = H };
            var wall = Wallpapers.CurrentThumb(640);
            g.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = wall != null ? (Brush)new ImageBrush(wall) { Stretch = Stretch.UniformToFill } : Theme.B(0x16141D, 255) });
            g.Children.Add(new Border { CornerRadius = new CornerRadius(16), Background = new LinearGradientBrush(Theme.C(0x000000, 60), Theme.C(0x000000, 150), 90) });
            g.Children.Add(new Border { CornerRadius = new CornerRadius(16), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1) });

            // cabecalho da previa: rotulo + espaco usado
            var head = new Grid { Margin = new Thickness(16, 12, 16, 0), VerticalAlignment = VerticalAlignment.Top };
            head.Children.Add(Ui.Text(Track("PRÉVIA DO DOCK"), 10.5, Theme.B(0xFFFFFF, 200), FontWeights.Bold));
            double used = Config.S.Pins.Count * (Config.S.IconSize + 7) + Config.S.Widgets.Count * Config.S.IconSize * 3.4 + 4 * Config.S.IconSize;
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double frac = Math.Min(1, used / (mon.Width / App.Scale - 80));
            var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, 80 * frac), Background = frac > 0.92 ? Theme.B(0xF0566A, 255) : Theme.TextBrush };
            var track = new Border { Width = 80, Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 50), Child = fill, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var space = Ui.Row(Ui.VCenter(Ui.Text("Espaço no Dock", 11.5, Theme.B(0xFFFFFF, 210), FontWeights.Medium)), track);
            space.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(space);
            g.Children.Add(head);

            // o dock em miniatura
            double k = 0.62, s = Config.S.IconSize * k;
            var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 6) };
            var scaled = new List<FrameworkElement>();
            Action<ImageSource, string> add = delegate(ImageSource src, string parsing)
            {
                var img = new Image { Width = s, Height = s, Source = src, Margin = new Thickness(2.5, 0, 2.5, 0), VerticalAlignment = VerticalAlignment.Bottom };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (src == null && parsing != null) Icons.GetAsync(parsing, 64, Icons.ICONONLY, delegate(ImageSource i) { img.Source = i; });
                img.LayoutTransform = new ScaleTransform(1, 1);
                icons.Children.Add(img);
                scaled.Add(img);
            };
            Action sep = delegate { icons.Children.Add(new Border { Width = 1, Height = s * 0.8, Background = Theme.B(0xFFFFFF, 60), Margin = new Thickness(5, 0, 5, s * 0.1), VerticalAlignment = VerticalAlignment.Bottom }); };
            add(Assets.Logo(), null);
            if (Config.S.GamesInDock) add(Games.DockIcon(), null);
            foreach (var p in Config.S.Pins.Take(14)) add(null, p.Target);
            if (Config.S.Widgets.Count > 0)
            {
                sep();
                foreach (var w in Config.S.Widgets.Take(4))
                {
                    var wb = new Border { Width = s * 3.1, Height = s, CornerRadius = new CornerRadius(s * 0.24), Background = Theme.B(0xFFFFFF, 30), BorderBrush = Theme.B(0xFFFFFF, 40), BorderThickness = new Thickness(1), Margin = new Thickness(2.5, 0, 2.5, 0), VerticalAlignment = VerticalAlignment.Bottom };
                    wb.Child = Ui.Row(Ui.M(Ui.VCenter(Ui.Glyph(DockWidget.Glyph(w), 11, Theme.AccentLightBrush)), 9, 0, 6, 0), Ui.VCenter(Ui.Text(DockWidget.Title(w), 10, Theme.TextBrush, FontWeights.SemiBold)));
                    icons.Children.Add(wb);
                }
            }
            sep();
            add(Assets.Trash(false), null);
            var dock = new Border { Child = icons, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(0, 6, 0, 0) };
            DockLook.Dress(dock, Config.S.DockStyle, s + 12);
            if (Config.S.AutoHide) dock.Opacity = 0.55;
            if (Config.S.Magnify)
            {
                icons.MouseMove += delegate(object o, MouseEventArgs e)
                {
                    double x = e.GetPosition(icons).X;
                    foreach (var el in scaled)
                    {
                        double c = el.TranslatePoint(new Point(el.ActualWidth / 2, 0), icons).X;
                        double f = 1 + 0.5 * Math.Max(0, 1 - Math.Abs(x - c) / (s * 2.4));
                        var st = (ScaleTransform)el.LayoutTransform;
                        st.ScaleX = st.ScaleY = f;
                    }
                };
                icons.MouseLeave += delegate { foreach (var el in scaled) { var st = (ScaleTransform)el.LayoutTransform; st.ScaleX = st.ScaleY = 1; } };
            }
            dock.Margin = new Thickness(0);
            var fit = new Viewbox { Child = dock, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 14) };
            g.Children.Add(fit);
            if (Config.S.AutoHide)
            {
                var tag = Ui.Text("oculto até encostar na borda", 10.5, Theme.B(0xFFFFFF, 190), FontWeights.Medium);
                tag.HorizontalAlignment = HorizontalAlignment.Center; tag.VerticalAlignment = VerticalAlignment.Bottom; tag.Margin = new Thickness(0, 0, 0, s + 26);
                g.Children.Add(tag);
            }
            return g;
        }

        // ------------------------------------------------------------ inicializacao
        List<StartupItem> startup;
        bool startupLoading;

        void RenderStartup(string q)
        {
            body.Children.Add(Ui.M(Ui.Text("Apps que abrem junto com o Windows. Desligar aqui não desinstala nada.", 12.5, Theme.SubBrush, FontWeights.Normal), 2, 8, 0, 12));
            if (startup == null)
            {
                count.Text = "…";
                body.Children.Add(Ui.M(Ui.Text("Lendo a inicialização…", 13, Theme.WeakBrush, FontWeights.Medium), 4, 6, 0, 0));
                if (App.RenderOnly) { startup = StartupItems.Load(); body.Children.Clear(); RenderStartup(q); return; }
                if (!startupLoading)
                {
                    startupLoading = true;
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        List<StartupItem> got;
                        try { got = StartupItems.Load(); } catch (Exception ex) { Log.Write("inicializacao: " + ex.Message); got = new List<StartupItem>(); }
                        App.UI(delegate { startup = got; startupLoading = false; if (IsVisible && category == "Inicialização") Render(); });
                    });
                }
                return;
            }
            var items = startup.Where(i => q.Length == 0 || Providers.Norm(i.Name + " " + i.Command).Contains(q)).ToList();
            count.Text = items.Count.ToString();
            if (items.Count == 0) { body.Children.Add(Ui.M(Ui.Text(q.Length > 0 ? "Nada com esse nome." : "Nenhum app abre com o Windows.", 14, Theme.SubBrush, FontWeights.Medium), 4, 6, 0, 0)); return; }
            var card = new StackPanel();
            bool first = true;
            foreach (var it in items.OrderByDescending(i => i.Enabled).ThenByDescending(i => i.MemoryMb).ThenBy(i => i.Name))
            {
                if (!first) card.Children.Add(new Border { Height = 1, Background = Theme.B(0xFFFFFF, 14), Margin = new Thickness(62, 0, 0, 0) });
                first = false;
                card.Children.Add(StartupLine(it));
            }
            var wrapCard = new Border { Child = card, CornerRadius = new CornerRadius(16), Background = Theme.B(0xFFFFFF, 10), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1), Width = 640, HorizontalAlignment = HorizontalAlignment.Left };
            body.Children.Add(wrapCard);
            long on = items.Where(i => i.Enabled && i.MemoryMb > 0).Sum(i => i.MemoryMb);
            if (on > 0) body.Children.Add(Ui.M(Ui.Text("Os ligados usam " + on + " MB agora.", 12, Theme.WeakBrush, FontWeights.Medium), 4, 10, 0, 0));
        }

        FrameworkElement StartupLine(StartupItem it)
        {
            var g = new Grid { MinHeight = 58, Margin = new Thickness(14, 0, 16, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var img = new Image { Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            if (it.Exe != null) Icons.GetAsync(it.Exe, 64, Icons.ICONONLY, delegate(ImageSource src) { img.Source = src; });
            g.Children.Add(img);
            var name = Ui.Row(Ui.VCenter(Ui.Text(it.Name, 14.5, it.Enabled ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold)));
            if (it.NeedsAdmin)
                name.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = Theme.B(0xFFFFFF, 20), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Text("admin", 10, Theme.SubBrush, FontWeights.SemiBold) });
            string mem = it.MemoryMb > 0 ? it.MemoryMb + " MB agora" : (it.Enabled ? "não está aberto" : "desligado");
            var sub = Ui.Text(mem + "  ·  " + Source(it.Source), 12, Theme.SubBrush, FontWeights.Normal);
            var text = Ui.Col(name, Ui.M(sub, 0, 2, 0, 0));
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 10, 16, 10);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var item = it;
            var t = Ui.Toggle(it.Enabled, delegate(bool v)
            {
                if (StartupItems.Set(item, v)) item.Enabled = v;
                else if (Island.Instance != null) Island.Instance.ShowToast("Não deu para mudar " + item.Name, "Precisa de permissão de administrador", "\uE7BA", false, 5, 440);
                Render();
            });
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(t, 2);
            g.Children.Add(t);
            g.ToolTip = it.Command;
            return g;
        }

        static string Source(string s)
        {
            switch (s)
            {
                case "HKCU": return "só para você";
                case "HKLM": case "HKLM32": return "todos os usuários";
                case "PastaUsuario": return "pasta Inicializar";
                case "PastaComum": return "pasta Inicializar comum";
            }
            return s ?? "";
        }

        FrameworkElement Segmented(string title, string sub, string[][] opts, string current, Action<string> set)
        {
            var g = new Grid { MinHeight = 62 };
            g.Children.Add(Ui.VCenter(Ui.Col(Ui.Text(title, 15, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text(sub, 12, Theme.SubBrush, FontWeights.Normal), 0, 2, 0, 0))));
            var seg = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            foreach (var o in opts)
            {
                string val = o[1];
                bool on = current == val;
                var b = Ui.Button(Ui.M(Ui.Text(o[0], 13, on ? Theme.B(0x0B0A10, 255) : Theme.TextBrush, FontWeights.SemiBold), 14, 5, 14, 6), 10, on ? Theme.B(0xF2F0F7, 255) : Theme.B(0xFFFFFF, 22), on ? Theme.B(0xF2F0F7, 255) : Theme.B(0xFFFFFF, 40),
                    delegate { set(val); Render(); });
                b.Margin = new Thickness(4, 0, 0, 0);
                seg.Children.Add(b);
            }
            g.Children.Add(seg);
            return new Border { Child = g, BorderBrush = Theme.B(0xFFFFFF, 16), BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        static FrameworkElement TextRow(string title, string sub, string value, string placeholder, Action<string> commit)
        {
            var g = new Grid { MinHeight = 62 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            g.Children.Add(Ui.VCenter(Ui.Col(Ui.Text(title, 15, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text(sub, 12, Theme.SubBrush, FontWeights.Normal), 0, 2, 0, 0))));
            var box = new TextBox { Style = (Style)Application.Current.Resources["Bare"], Text = value, FontFamily = Theme.Font, FontSize = 13.5, Foreground = Theme.TextBrush, VerticalAlignment = VerticalAlignment.Center };
            var ph = Ui.Text(placeholder, 13.5, Theme.WeakBrush, FontWeights.Normal);
            ph.IsHitTestVisible = false; ph.VerticalAlignment = VerticalAlignment.Center; ph.Margin = new Thickness(2, 0, 0, 0);
            ph.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += delegate { ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            box.LostKeyboardFocus += delegate { commit(box.Text); };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; commit(box.Text); Keyboard.ClearFocus(); } };
            var inner = new Grid();
            inner.Children.Add(ph);
            inner.Children.Add(box);
            var field = new Border { CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 18), BorderBrush = Theme.B(0xFFFFFF, 26), BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 10, 7), Child = inner, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(field, 1);
            g.Children.Add(field);
            return new Border { Child = g, BorderBrush = Theme.B(0xFFFFFF, 16), BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        // ------------------------------------------------------------ papel de parede
        void RenderWallpapers()
        {
            var items = Wallpapers.BuiltIn();
            count.Text = (items.Count + 2).ToString();
            var cards = new List<FrameworkElement>();
            foreach (var w in items) cards.Add(WallCard(w));
            cards.Add(ActionCard("\uEB9F", "Sua imagem", "JPG, PNG ou WebP", Config.S.WallpaperKind == "image" && !items.Any(Wallpapers.IsCurrent), delegate { Wallpapers.PickImage(); Render(); }));
            cards.Add(ActionCard("\uE714", "Vídeo em loop", Config.S.WallpaperKind == "video" ? Path.GetFileName(Config.S.Wallpaper ?? "") : "MP4 sem som, pausa em jogos", Config.S.WallpaperKind == "video", delegate { Wallpapers.PickVideo(); Render(); }));
            body.Children.Add(Ui.M(Ui.Text("Pausa sozinho quando um app maximizado ou um jogo em tela cheia cobre a área de trabalho.", 12.5, Theme.SubBrush, FontWeights.Normal), 2, 8, 0, 4));
            var wrap = new WrapPanel();
            foreach (var c in cards) wrap.Children.Add(c);
            body.Children.Add(wrap);
        }

        FrameworkElement WallCard(WallpaperItem w)
        {
            bool cur = Wallpapers.IsCurrent(w);
            var thumb = new Border { Height = 112, CornerRadius = new CornerRadius(12, 12, 0, 0), Background = new ImageBrush(Wallpapers.Thumb(w.File, 480)) { Stretch = Stretch.UniformToFill } };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(thumb);
            if (w.Kind == "live")
            {
                var tag = new Border { CornerRadius = new CornerRadius(8), Background = Theme.B(0x0B0A10, 190), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = Ui.Text("ANIMADO", 10, Theme.AccentLightBrush, FontWeights.Bold) };
                grid.Children.Add(tag);
            }
            var label = Ui.Row(Ui.VCenter(Ui.Text(w.Name, 13.5, Theme.TextBrush, FontWeights.SemiBold)));
            if (cur) label.Children.Add(Ui.M(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Theme.TextBrush, Child = Ui.Glyph("\uE73E", 10, Theme.B(0x0B0A10, 255)), VerticalAlignment = VerticalAlignment.Center }, 8, 0, 0, 0));
            label.Margin = new Thickness(12, 0, 12, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(label, 1);
            grid.Children.Add(label);
            var card = new Border { Width = 236, Height = 156, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 12, 12), Background = Theme.B(0xFFFFFF, 12), BorderBrush = cur ? Theme.B(0xFFFFFF, 220) : Theme.B(0xFFFFFF, 22), BorderThickness = new Thickness(cur ? 1.6 : 1), Child = grid, Cursor = Cursors.Hand, ClipToBounds = true };
            card.MouseEnter += delegate { card.Background = Theme.B(0xFFFFFF, 22); };
            card.MouseLeave += delegate { card.Background = Theme.B(0xFFFFFF, 12); };
            var item = w;
            card.MouseLeftButtonUp += delegate { Wallpapers.Apply(item.Kind, item.File); Render(); };
            return card;
        }

        FrameworkElement ActionCard(string glyph, string name, string sub, bool cur, Action a)
        {
            var col = Ui.Col(Ui.Glyph(glyph, 26, Theme.AccentLightBrush), Ui.M(Ui.Text(name, 13.5, Theme.TextBrush, FontWeights.SemiBold), 0, 12, 0, 0), Ui.M(Ui.Text(sub, 11.5, Theme.SubBrush, FontWeights.Medium), 0, 2, 0, 0));
            foreach (UIElement c in col.Children) ((FrameworkElement)c).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)col.Children[2]).MaxWidth = 200;
            col.VerticalAlignment = VerticalAlignment.Center;
            var card = new Border { Width = 236, Height = 156, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 12, 12), Background = Theme.B(0xFFFFFF, 12), BorderBrush = cur ? Theme.B(0xFFFFFF, 220) : Theme.B(0xFFFFFF, 22), BorderThickness = new Thickness(cur ? 1.6 : 1), Child = col, Cursor = Cursors.Hand };
            card.MouseEnter += delegate { card.Background = Theme.B(0xFFFFFF, 22); };
            card.MouseLeave += delegate { card.Background = Theme.B(0xFFFFFF, 12); };
            card.MouseLeftButtonUp += delegate { a(); };
            return card;
        }

        static FrameworkElement SettingRow(string title, string sub, bool value, Action<bool> changed)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 0), MinHeight = 62 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = Ui.Col(Ui.Text(title, 15, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text(sub, 12, Theme.SubBrush, FontWeights.Normal), 0, 2, 0, 0));
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 0, 16, 0);
            g.Children.Add(text);
            var t = Ui.Toggle(value, changed);
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(t, 1);
            g.Children.Add(t);
            return new Border { Child = g, BorderBrush = Theme.B(0xFFFFFF, 16), BorderThickness = new Thickness(0, 0, 0, 1) };
        }
    }
}
