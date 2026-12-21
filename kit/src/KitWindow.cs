using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Prisma
{
    // Instalador do Prisma Shell para um Windows 10 que ja existe: mesmo visual do Hub e da Home.
    public class KitWindow : Window
    {
        const double R = 28;
        static readonly Brush RimBrush = Glass.Rim(), AccentRimBrush = Glass.AccentRim();

        class Pack { public string Key, Glyph, Title, Desc, Items; public bool Locked; }

        static readonly Pack[] Packs =
        {
            new Pack { Key = "core", Glyph = "\uE737", Title = "Prisma Shell", Locked = true, Desc = "Dock, busca no centro, ilha com IA, notificações e widgets.", Items = "Dock · Busca · Ilha · Home · Widgets · Hub" },
            new Pack { Key = "visual", Glyph = "\uE790", Title = "Visual", Desc = "Tema escuro, acento violeta, wallpaper e tela de bloqueio.", Items = "Tema · Acento · Wallpaper · Terminal · VS Code" },
            new Pack { Key = "dev", Glyph = "\uE943", Title = "Dev", Desc = "Extensões visíveis, caminhos longos e modo desenvolvedor.", Items = "Extensões · Ocultos · Caminhos longos · PowerShell" },
            new Pack { Key = "games", Glyph = "\uE7FC", Title = "Jogos", Desc = "Modo de jogo, GPU agendada e mouse sem aceleração.", Items = "Modo jogo · HAGS · Sem DVR · Plano de energia" },
            new Pack { Key = "privacy", Glyph = "\uE72E", Title = "Privacidade e leveza", Desc = "Sem telemetria, sem anúncios e menos coisa em segundo plano.", Items = "Telemetria · Bing · Dicas · Serviços · Tarefas" },
            new Pack { Key = "debloat", Glyph = "\uE74D", Title = "Remover apps", Desc = "Tira apps pré-instalados. Não volta ao desinstalar.", Items = "Candy Crush · Notícias · Clima · Dicas · outros" },
        };

        readonly HashSet<string> chosen = new HashSet<string> { "core", "visual", "dev", "games", "privacy" };
        readonly TextBlock kicker, title1, title2, statBig, statLabel, footInfo, primaryText, secondaryText;
        readonly Border primaryBtn, secondaryBtn;
        readonly Grid body = new Grid();
        Action primaryAction, secondaryAction;
        bool primaryEnabled = true, busy;
        public string Warning;

        static readonly string[] StepNames = { "Fechando o shell antigo", "Copiando os arquivos", "Ajustes do sistema", "Ajustes da sua conta", "Abrindo o Prisma Shell" };
        readonly List<Border> stepIcons = new List<Border>();
        readonly List<TextBlock> stepTexts = new List<TextBlock>();
        Border progressFill, progressTrack;

        public KitWindow()
        {
            Title = "Prisma Shell";
            Width = 980; Height = 720;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            try { Icon = Assets.Render(Assets.Logo(), 64); } catch { }

            var shell = new DockPanel();
            var top = new Grid { Margin = new Thickness(46, 40, 28, 4), Background = Brushes.Transparent };
            var head = new StackPanel();
            kicker = Ui.Caps("", 10.5, Theme.SubBrush);
            head.Children.Add(Ui.M(kicker, 2, 0, 0, 12));
            title1 = Ui.Display("", 34, Theme.TextBrush, FontWeights.SemiBold);
            title2 = Ui.Display("", 34, Theme.AccentLightBrush, FontWeights.SemiBold);
            title2.Margin = new Thickness(0, -2, 0, 0);
            head.Children.Add(title1);
            head.Children.Add(title2);
            top.Children.Add(head);
            statBig = Ui.Display("", 76, Theme.TextBrush, FontWeights.ExtraLight);
            statBig.TextTrimming = TextTrimming.None;
            statBig.HorizontalAlignment = HorizontalAlignment.Right;
            statBig.Margin = new Thickness(0, -12, 0, -10);
            System.Windows.Documents.Typography.SetNumeralAlignment(statBig, FontNumeralAlignment.Tabular);
            statLabel = Ui.Caps("", 10.5, Theme.SubBrush);
            statLabel.HorizontalAlignment = HorizontalAlignment.Right;
            var stat = Ui.Col(statBig, statLabel);
            stat.HorizontalAlignment = HorizontalAlignment.Right;
            stat.VerticalAlignment = VerticalAlignment.Bottom;
            stat.Margin = new Thickness(0, 0, 18, 4);
            top.Children.Add(stat);
            var close = Ui.Button(Ui.Glyph("\uE8BB", 11, Theme.SubBrush), 15, Brushes.Transparent, Theme.B(0xFFFFFF, 26), delegate { Close(); });
            close.Width = close.Height = 30;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(0, -14, 0, 0);
            top.Children.Add(close);
            top.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) try { DragMove(); } catch { } };
            DockPanel.SetDock(top, System.Windows.Controls.Dock.Top);
            shell.Children.Add(top);

            var foot = new Grid { Height = 84, Margin = new Thickness(46, 0, 34, 0) };
            footInfo = Ui.Text("", 13, Theme.SubBrush, FontWeights.Medium);
            footInfo.VerticalAlignment = VerticalAlignment.Center;
            footInfo.MaxWidth = 500;
            footInfo.TextWrapping = TextWrapping.Wrap;
            footInfo.HorizontalAlignment = HorizontalAlignment.Left;
            foot.Children.Add(footInfo);
            secondaryText = Ui.Text("", 14, Theme.TextBrush, FontWeights.Medium);
            secondaryBtn = Ui.Button(Ui.M(secondaryText, 20, 10, 20, 11), 21, Theme.B(0xFFFFFF, 18), Theme.B(0xFFFFFF, 34), delegate { if (secondaryAction != null) secondaryAction(); });
            secondaryBtn.BorderBrush = RimBrush; secondaryBtn.BorderThickness = new Thickness(1);
            primaryText = Ui.Text("", 14, Theme.TextBrush, FontWeights.SemiBold);
            primaryBtn = Ui.Button(Ui.M(primaryText, 28, 10, 28, 11), 21, Theme.AccentBrush, Theme.AccentLightBrush, delegate { if (primaryEnabled && primaryAction != null) primaryAction(); });
            primaryBtn.BorderBrush = RimBrush; primaryBtn.BorderThickness = new Thickness(1);
            var btns = Ui.Row(secondaryBtn, Ui.M(primaryBtn, 10, 0, 0, 0));
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(btns);
            DockPanel.SetDock(foot, System.Windows.Controls.Dock.Bottom);
            shell.Children.Add(foot);
            shell.Children.Add(body);

            var panel = new Grid();
            panel.SizeChanged += delegate(object s, SizeChangedEventArgs e) { panel.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), R, R); };
            panel.Children.Add(new Border { Background = new LinearGradientBrush(Theme.C(0x15141A), Theme.C(0x08070B), 90) });
            panel.Children.Add(new Border { Background = Glass.Sheen() });
            panel.Children.Add(new Border { Background = Glass.NoiseBrush() });
            var wm = Ui.Display("PRISMA", 230, Theme.B(0x7C4DFF, 28), FontWeights.Bold);
            wm.TextTrimming = TextTrimming.None;
            wm.HorizontalAlignment = HorizontalAlignment.Right;
            wm.VerticalAlignment = VerticalAlignment.Bottom;
            wm.Margin = new Thickness(0, 0, -24, -56);
            wm.IsHitTestVisible = false;
            panel.Children.Add(wm);
            panel.Children.Add(shell);
            panel.Children.Add(Glass.Liquid(R));
            Content = new Border { CornerRadius = new CornerRadius(R), Background = Theme.B(0x0A090E, 255), Child = panel, Margin = new Thickness(20), Effect = Ui.Shadow(40, 12, 0.5) };

            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (busy) { e.Cancel = true; footInfo.Text = "Espere terminar, ainda estou aplicando os ajustes."; }
            };
        }

        // ------------------------------------------------------------ pecas
        void Header(string k, string t1, string t2, string big, string label)
        {
            kicker.Text = Ui.Caps(k, 10.5, Theme.SubBrush).Text;
            title1.Text = t1; title2.Text = t2;
            statBig.Text = big;
            statLabel.Text = Ui.Caps(label, 10.5, Theme.SubBrush).Text;
        }

        void Buttons(string primary, Action p, string secondary, Action s)
        {
            primaryText.Text = primary ?? "";
            primaryAction = p;
            primaryBtn.Visibility = primary == null ? Visibility.Collapsed : Visibility.Visible;
            secondaryText.Text = secondary ?? "";
            secondaryAction = s;
            secondaryBtn.Visibility = secondary == null ? Visibility.Collapsed : Visibility.Visible;
            SetPrimaryEnabled(true);
        }

        void SetPrimaryEnabled(bool on)
        {
            primaryEnabled = on;
            primaryBtn.Opacity = on ? 1 : 0.4;
            primaryBtn.Cursor = on ? Cursors.Hand : Cursors.Arrow;
        }

        static Border Card()
        {
            return new Border { CornerRadius = new CornerRadius(20), Background = Theme.B(0xFFFFFF, 8), BorderBrush = RimBrush, BorderThickness = new Thickness(1) };
        }

        static FrameworkElement Fact(string glyph, string title, string sub)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Background = Theme.B(0xFFFFFF, 13), Child = Ui.Glyph(glyph, 15, Theme.SubBrush), VerticalAlignment = VerticalAlignment.Top });
            var col = new StackPanel { Margin = new Thickness(13, 0, 0, 0) };
            col.Children.Add(Ui.Text(title, 14, Theme.TextBrush, FontWeights.SemiBold));
            var d = Ui.Text(sub, 12, Theme.SubBrush, FontWeights.Normal);
            d.TextWrapping = TextWrapping.Wrap;
            d.Margin = new Thickness(0, 2, 0, 0);
            col.Children.Add(d);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            return g;
        }

        static void Spin(FrameworkElement e, bool on)
        {
            var rot = e.RenderTransform as RotateTransform;
            if (rot == null) return;
            rot.BeginAnimation(RotateTransform.AngleProperty, on ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.2)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }

        FrameworkElement PackCard(Pack p)
        {
            bool on = chosen.Contains(p.Key);
            var g = new Grid { Margin = new Thickness(16, 14, 14, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = on ? Theme.B(0x7C4DFF, 70) : Theme.B(0xFFFFFF, 13), Child = Ui.Glyph(p.Glyph, 17, on ? Theme.TextBrush : Theme.SubBrush), VerticalAlignment = VerticalAlignment.Top });
            var col = new StackPanel { Margin = new Thickness(12, 0, 8, 0) };
            col.Children.Add(Ui.Text(p.Title, 15, Theme.TextBrush, FontWeights.SemiBold));
            var d = Ui.Text(p.Desc, 12, Theme.SubBrush, FontWeights.Normal);
            d.TextWrapping = TextWrapping.Wrap;
            col.Children.Add(d);
            var items = Ui.Text(p.Items, 11.5, Theme.WeakBrush, FontWeights.Medium);
            items.TextWrapping = TextWrapping.Wrap;
            items.Margin = new Thickness(0, 6, 0, 0);
            col.Children.Add(items);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            FrameworkElement mark;
            if (p.Locked) mark = Ui.Caps("sempre", 9.5, Theme.AccentLightBrush);
            else
            {
                var check = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = on ? Theme.AccentBrush : Brushes.Transparent, BorderBrush = on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 60), BorderThickness = new Thickness(1.5) };
                if (on) check.Child = Ui.Glyph("\uE73E", 11, Theme.TextBrush);
                mark = check;
            }
            mark.VerticalAlignment = VerticalAlignment.Top;
            mark.Margin = new Thickness(0, 3, 0, 0);
            Grid.SetColumn(mark, 2);
            g.Children.Add(mark);
            Brush rest = on ? Theme.B(0x7C4DFF, 26) : Theme.B(0xFFFFFF, 8), hover = on ? Theme.B(0x7C4DFF, 34) : Theme.B(0xFFFFFF, 14);
            var card = new Border
            {
                Width = 420, MinHeight = 108, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 14, 14), Cursor = p.Locked ? Cursors.Arrow : Cursors.Hand,
                Background = rest, BorderBrush = on ? AccentRimBrush : RimBrush, BorderThickness = new Thickness(1), Child = g
            };
            if (!p.Locked)
            {
                card.MouseEnter += delegate { card.Background = hover; };
                card.MouseLeave += delegate { card.Background = rest; };
                card.MouseLeftButtonUp += delegate { if (!chosen.Remove(p.Key)) chosen.Add(p.Key); ShowPicker(); };
            }
            return card;
        }

        IEnumerable<string> Groups() { return chosen.Where(k => k != "core"); }

        // ------------------------------------------------------------ estados
        public void ShowPicker()
        {
            bool update = Kit.Installed;
            Header(update ? "Atualizar" : "Instalar", "Seu Windows 10,", "no estilo Prisma.", chosen.Count.ToString(), chosen.Count == 1 ? "pacote" : "pacotes");
            body.Children.Clear();
            var wrap = new WrapPanel { Margin = new Thickness(46, 14, 16, 0) };
            foreach (var p in Packs) wrap.Children.Add(PackCard(p));
            body.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            footInfo.Text = Warning ?? "Tudo pode ser desfeito em Aplicativos, Prisma Shell, Desinstalar.";
            footInfo.Foreground = Warning != null ? Theme.AccentLightBrush : Theme.SubBrush;
            Buttons(Kit.DryRun ? "Simular" : update ? "Atualizar" : "Instalar", Start, update ? "Desinstalar" : "Cancelar", update ? (Action)ShowUninstall : delegate { Close(); });
        }

        public void ShowBlocked(string reason)
        {
            Header("Prisma Shell", "Este PC ainda", "não dá conta.", "!", "requisito");
            body.Children.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            var col = new StackPanel { Margin = new Thickness(22, 20, 22, 6) };
            col.Children.Add(Ui.M(Ui.Caps("O que falta", 10, Theme.SubBrush), 0, 0, 0, 14));
            col.Children.Add(Fact("\uE783", reason, "Nada foi alterado. Resolva e abra o instalador de novo."));
            card.Child = col;
            body.Children.Add(card);
            footInfo.Text = "Windows 10 de 64 bits com .NET Framework 4.8.";
            Buttons(null, null, "Fechar", delegate { Close(); });
        }

        public void ShowRunning(bool uninstall)
        {
            Header(uninstall ? "Desinstalar" : "Instalando", uninstall ? "Voltando o Windows" : "Aplicando o Prisma,", uninstall ? "ao que era antes." : "leva menos de um minuto.", "0", "por cento");
            body.Children.Clear();
            stepIcons.Clear(); stepTexts.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            var col = new StackPanel { Margin = new Thickness(24, 22, 24, 22) };
            col.Children.Add(Ui.M(Ui.Caps("Etapas", 10, Theme.SubBrush), 0, 0, 0, 14));
            string[] names = uninstall ? new[] { "Fechando o Prisma Shell", "Tirando os ganchos do Claude Code e Codex", "Devolvendo os ajustes da sua conta", "Devolvendo os ajustes do sistema", "Removendo os arquivos" } : StepNames;
            for (int i = 0; i < names.Length; i++)
            {
                var ic = new Border { Width = 26, Height = 18, HorizontalAlignment = HorizontalAlignment.Left };
                var t = Ui.Text(names[i], 14, Theme.WeakBrush, FontWeights.Medium);
                stepIcons.Add(ic); stepTexts.Add(t);
                var r = Ui.Row(Ui.VCenter(ic), Ui.VCenter(t));
                r.Margin = new Thickness(0, 0, 0, 12);
                col.Children.Add(r);
                SetStep(i, 0);
            }
            progressTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 22), Margin = new Thickness(0, 8, 0, 0) };
            progressFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            progressTrack.Child = progressFill;
            col.Children.Add(progressTrack);
            card.Child = col;
            body.Children.Add(card);
            footInfo.Foreground = Theme.SubBrush;
            footInfo.Text = "O Windows pode pedir permissão de administrador uma vez.";
            Buttons(null, null, null, null);
        }

        void SetStep(int i, int state)
        {
            FrameworkElement ic = state == 2 ? (FrameworkElement)Ui.Glyph("\uE73E", 12, Theme.AccentLightBrush)
                : state == 1 ? (FrameworkElement)Assets.Orbit(14, Theme.AccentLightBrush)
                : new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1.4), BorderBrush = Theme.B(0xFFFFFF, 60) };
            ic.HorizontalAlignment = HorizontalAlignment.Left;
            ic.VerticalAlignment = VerticalAlignment.Center;
            if (state == 1) Spin(ic, true);
            stepIcons[i].Child = ic;
            stepTexts[i].Foreground = state == 0 ? Theme.WeakBrush : Theme.TextBrush;
            stepTexts[i].FontWeight = state == 1 ? FontWeights.SemiBold : FontWeights.Medium;
        }

        void Step(int i, int state, double f)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                SetStep(i, state);
                statBig.Text = ((int)Math.Round(f * 100)).ToString();
                if (progressTrack != null) progressFill.Width = Math.Max(4, progressTrack.ActualWidth * f);
            }));
        }

        public void SetProgressForRender(int done, int active, double f)
        {
            for (int i = 0; i < stepIcons.Count; i++) SetStep(i, i < done ? 2 : i == active ? 1 : 0);
            statBig.Text = ((int)Math.Round(f * 100)).ToString();
            progressFill.Width = 828 * f;
        }

        public void ShowDone()
        {
            busy = false;
            Header("Pronto", "Pronto,", "o Prisma já está rodando.", "100", "por cento");
            body.Children.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            var col = new StackPanel { Margin = new Thickness(22, 20, 22, 6) };
            col.Children.Add(Ui.M(Ui.Caps("Atalhos", 10, Theme.SubBrush), 0, 0, 0, 14));
            col.Children.Add(Fact("\uE721", "A tecla Windows abre a busca", "No centro da tela. Alt + Espaço também abre. Calcula, converte e pergunta para a IA."));
            col.Children.Add(Fact("\uE8A9", "Dock na parte de baixo", "Arraste apps para fixar. Clique com o direito para personalizar."));
            col.Children.Add(Fact("\uE912", "Prisma Hub", "Instala suas ferramentas de dev e jogos pelo winget, quando quiser."));
            card.Child = col;
            body.Children.Add(card);
            footInfo.Foreground = Theme.SubBrush;
            footInfo.Text = "Alguns ajustes do sistema aparecem por completo depois de sair e entrar de novo.";
            Buttons("Abrir o Prisma Hub", delegate { try { Kit.StartShell(true); } catch { } Close(); }, "Fechar", delegate { Close(); });
        }

        public void ShowUninstalled()
        {
            busy = false;
            Header("Desinstalado", "Tudo de volta,", "como estava antes.", "0", "ajustes");
            body.Children.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            var col = new StackPanel { Margin = new Thickness(22, 20, 22, 6) };
            col.Children.Add(Ui.M(Ui.Caps("O que ficou", 10, Theme.SubBrush), 0, 0, 0, 14));
            col.Children.Add(Fact("\uE7E8", "Saia e entre de novo", "A barra de tarefas e o tema voltam por completo depois de entrar de novo."));
            col.Children.Add(Fact("\uE74D", "Apps removidos", "O que saiu pelo pacote Remover apps volta pela Microsoft Store."));
            card.Child = col;
            body.Children.Add(card);
            footInfo.Foreground = Theme.SubBrush;
            footInfo.Text = "Obrigado por testar o Prisma Shell.";
            Buttons(null, null, "Fechar", delegate { Close(); });
        }

        public void ShowUninstall()
        {
            Header("Desinstalar", "Tirar o Prisma Shell,", "e voltar tudo ao que era.", "1", "clique");
            body.Children.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            var col = new StackPanel { Margin = new Thickness(22, 20, 22, 6) };
            col.Children.Add(Ui.M(Ui.Caps("O que acontece", 10, Theme.SubBrush), 0, 0, 0, 14));
            col.Children.Add(Fact("\uE777", "Cada ajuste volta ao valor anterior", "O instalador anotou como estava antes de mudar."));
            col.Children.Add(Fact("\uE943", "Claude Code e Codex sem ganchos", "Os avisos da ilha saem das configurações deles."));
            col.Children.Add(Fact("\uE74D", "Arquivos e configurações do shell saem", "Seus arquivos pessoais não são tocados."));
            card.Child = col;
            body.Children.Add(card);
            footInfo.Foreground = Theme.SubBrush;
            footInfo.Text = "O Windows pode pedir permissão de administrador uma vez.";
            Buttons("Desinstalar", StartUninstall, "Voltar", Kit.Installed ? (Action)ShowPicker : delegate { Close(); });
        }

        public void ShowDryRun(List<string> plan)
        {
            busy = false;
            int n = plan.Count(l => l.Contains("->"));
            Header("Simulação", "Simulação pronta,", "nada foi alterado.", n.ToString(), "mudanças");
            body.Children.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            var col = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
            col.Children.Add(Ui.M(Ui.Caps("O que seria feito", 10, Theme.SubBrush), 0, 0, 0, 12));
            var t = Ui.Text(string.Join("\n", plan), 11.5, Theme.SubBrush, FontWeights.Medium);
            t.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            col.Children.Add(t);
            card.Child = new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            body.Children.Add(card);
            footInfo.Foreground = Theme.SubBrush;
            footInfo.Text = "Só leitura. O registro não foi alterado.";
            Buttons(null, null, "Fechar", delegate { Close(); });
        }

        public void ShowError(string message)
        {
            busy = false;
            Header("Prisma Shell", "Não deu certo,", "nada ficou pela metade.", "!", "erro");
            body.Children.Clear();
            var card = Card();
            card.Margin = new Thickness(46, 18, 46, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            var col = new StackPanel { Margin = new Thickness(22, 20, 22, 6) };
            col.Children.Add(Ui.M(Ui.Caps("O que houve", 10, Theme.SubBrush), 0, 0, 0, 14));
            col.Children.Add(Fact("\uE783", message, "O que já tinha sido aplicado está anotado e sai no Desinstalar."));
            card.Child = col;
            body.Children.Add(card);
            footInfo.Foreground = Theme.SubBrush;
            footInfo.Text = "Log em " + Log.FilePath;
            Buttons("Tentar de novo", ShowPicker, "Ver log", delegate { try { Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); } catch { } });
        }

        // ------------------------------------------------------------ execucao
        void Start()
        {
            var groups = new HashSet<string>(Groups());
            if (Kit.DryRun) { ShowDryRun(Kit.DryRunPlan(groups)); return; }
            busy = true;
            ShowRunning(false);
            Run(delegate
            {
                Step(0, 1, 0.02); Kit.StopShell(); Step(0, 2, 0.08);
                Step(1, 1, 0.1);
                Step(2, 1, 0.2);
                Kit.Machine("install " + string.Join(",", groups));
                Step(1, 2, 0.6); Step(2, 2, 0.7);
                Step(3, 1, 0.72); Kit.UserInstall(groups); Step(3, 2, 0.9);
                Step(4, 1, 0.92); Kit.StartShell(false); Thread.Sleep(900); Step(4, 2, 1);
                Thread.Sleep(400);
                Dispatcher.BeginInvoke(new Action(ShowDone));
            });
        }

        void StartUninstall()
        {
            busy = true;
            ShowRunning(true);
            Run(delegate
            {
                Step(0, 1, 0.04); Kit.StopShell(); Step(0, 2, 0.12);
                Step(1, 1, 0.14); Step(2, 1, 0.2);
                Kit.UserUninstall();
                Step(1, 2, 0.4); Step(2, 2, 0.5);
                Step(3, 1, 0.55); Step(4, 1, 0.6);
                Kit.Machine("uninstall");
                Step(3, 2, 0.95); Step(4, 2, 1);
                Thread.Sleep(400);
                Dispatcher.BeginInvoke(new Action(ShowUninstalled));
            });
        }

        void Run(Action work)
        {
            var t = new Thread(delegate()
            {
                try { work(); }
                catch (Exception ex)
                {
                    Log.Write("falha: " + ex);
                    Dispatcher.BeginInvoke(new Action(delegate { ShowError(ex.Message); }));
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
