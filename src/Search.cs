using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Prisma
{
    public class SearchResult
    {
        public string Title, Subtitle, Badge, IconParsing, Glyph, AltHint;
        public ImageSource Image;
        public Action Run, AltRun;
        public double Score;
        public AppEntry App; public Project Project; public Game Game; public string File;   // o que o resultado e: define as opcoes do menu
        public bool Stay;        // nao fecha a busca ao executar (resposta da IA aparece aqui)
    }

    public class SearchWindow : Window
    {
        static SearchWindow inst;
        const double PW = 720, RowH = 52, InputH = 68, FootH = 38, MaxRows = 8, M = 40;
        static double PH { get { return InputH + MaxRows * RowH + 14 + FootH; } }

        readonly Grid panel = new Grid();
        readonly Image backdrop = new Image();
        readonly RectangleGeometry clip = new RectangleGeometry();
        readonly TextBox box = new TextBox();
        readonly TextBlock hint;
        readonly StackPanel rows = new StackPanel();
        readonly Border footer = new Border(), divider = new Border();
        readonly TextBlock footText;
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        List<SearchResult> results = new List<SearchResult>();
        int sel;
        double scale = 1;
        DispatcherTimer fileTimer;
        string lastQuery = "";
        bool closing;
        ContextMenu menu;        // opcoes do resultado (SearchMenu), enquanto aberto

        // resposta da IA dentro da busca
        readonly StackPanel answerWrap = new StackPanel { Visibility = Visibility.Collapsed };
        readonly StackPanel answerBody = new StackPanel();
        readonly ScrollViewer answerScroll;
        readonly TextBlock answerQ, answerStatus;
        readonly System.Windows.Shapes.Ellipse answerDot;
        readonly Border imageChip = new Border { Width = 40, Height = 28, CornerRadius = new CornerRadius(6), Visibility = Visibility.Collapsed, BorderBrush = Theme.B(0xFFFFFF, 60), BorderThickness = new Thickness(1) };
        TextBlock mag;
        readonly AskSession ask = new AskSession();
        bool answering, asked, streaming, userScrolled;
        string askImage, lastQuestion = "", answerText = "";
        DispatcherTimer renderTimer;
        const string DefaultHint = "Buscar apps, projetos, arquivos e comandos";
        static readonly Brush SelRim = Glass.AccentRim();

        public static void Toggle()
        {
            if (inst == null) inst = new SearchWindow();
            inst.EndWarm();
            if (inst.IsVisible && !inst.closing) inst.Dismiss();
            else inst.Present("");
        }

        public static bool IsOpen { get { return inst != null && !inst.warming && inst.IsVisible; } }

        public static void Open(string text)
        {
            if (inst == null) inst = new SearchWindow();
            inst.EndWarm();
            inst.Present(text);
        }

        // ------------------------------------------------------------ captura antecipada
        // O gancho de teclado chama PreCapture quando a tecla Win desce: o vidro fica pronto antes de ela subir.
        // (copiar a tela pela GDI espera a composicao do DWM, ~1 quadro; assim isso nao atrasa a abertura.)
        static readonly object shotGate = new object();
        static System.Threading.Tasks.Task<BitmapSource> preShot;
        static DateTime preShotAt;
        bool warming;

        static Int32Rect ShotRect()
        {
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            double left = (mon.Left + mon.Width / 2.0) / s - (PW + M * 2) / 2, top = (mon.Top + mon.Height * 0.2) / s - M;
            return new Int32Rect((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
        }

        public static void PreCapture()
        {
            try
            {
                var r = ShotRect();
                var t = System.Threading.Tasks.Task.Factory.StartNew(() => Glass.Snapshot(r.X, r.Y, r.Width, r.Height));
                lock (shotGate) { preShot = t; preShotAt = DateTime.UtcNow; }
            }
            catch (Exception ex) { Log.Write("pre-captura: " + ex.Message); }
        }

        // captura antecipada recente (ate 1,5 s) ou uma nova, feita agora
        static BitmapSource TakeShot()
        {
            System.Threading.Tasks.Task<BitmapSource> t;
            DateTime at;
            lock (shotGate) { t = preShot; at = preShotAt; preShot = null; }
            if (t != null && (DateTime.UtcNow - at).TotalMilliseconds < 1500)
            {
                try { if (t.Wait(300) && t.Result != null) return t.Result; } catch { }
            }
            var r = ShotRect();
            return Glass.Snapshot(r.X, r.Y, r.Width, r.Height);
        }

        SearchWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Title = "Prisma Search";
            Width = PW + M * 2;
            Height = PH + M * 2;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            backdrop.Stretch = Stretch.Fill;
            backdrop.Width = PW; backdrop.Height = PH;
            backdrop.VerticalAlignment = VerticalAlignment.Top;
            RenderOptions.SetBitmapScalingMode(backdrop, BitmapScalingMode.Linear);

            panel.Width = PW;
            panel.VerticalAlignment = VerticalAlignment.Top;
            panel.Margin = new Thickness(M);
            panel.Clip = clip;
            panel.SizeChanged += delegate { clip.Rect = new Rect(0, 0, panel.ActualWidth, panel.ActualHeight); clip.RadiusX = clip.RadiusY = 22; };
            var backHost = new Canvas();
            backHost.Children.Add(backdrop);
            panel.Children.Add(backHost);
            panel.Children.Add(new Border { Background = Theme.B(0x0E0D14, 138) });
            panel.Children.Add(new Border { Background = Glass.NoiseBrush() });
            panel.Children.Add(new Border { Background = Glass.Sheen() });
            panel.Children.Add(Glass.Liquid(22));

            var content = new StackPanel();
            var inputRow = new Grid { Height = InputH };
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            inputRow.ColumnDefinitions.Add(new ColumnDefinition());
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mag = Ui.Glyph("\uE721", 20, Theme.SubBrush);
            inputRow.Children.Add(mag);
            imageChip.HorizontalAlignment = HorizontalAlignment.Center;
            imageChip.VerticalAlignment = VerticalAlignment.Center;
            inputRow.Children.Add(imageChip);
            box.Style = (Style)Application.Current.Resources["Bare"];
            box.FontFamily = Theme.Font;
            box.FontSize = 22;
            box.VerticalAlignment = VerticalAlignment.Center;
            box.Foreground = Theme.TextBrush;
            box.TextChanged += delegate { Query(box.Text); };
            Grid.SetColumn(box, 1);
            hint = Ui.Text(DefaultHint, 22, Theme.WeakBrush, FontWeights.Normal);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(2, 0, 0, 0);
            Grid.SetColumn(hint, 1);
            inputRow.Children.Add(hint);
            inputRow.Children.Add(box);
            var chip = new Border { CornerRadius = new CornerRadius(7), Background = Theme.B(0xFFFFFF, 18), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            chip.Child = Ui.Text("esc", 11, Theme.SubBrush, FontWeights.SemiBold);
            Grid.SetColumn(chip, 2);
            inputRow.Children.Add(chip);
            content.Children.Add(inputRow);

            divider.Height = 1;
            divider.Background = Theme.B(0xFFFFFF, 20);
            content.Children.Add(divider);
            rows.Margin = new Thickness(7, 7, 7, 7);
            content.Children.Add(rows);

            // area da resposta
            var aHead = new Grid { Margin = new Thickness(22, 14, 20, 6) };
            answerQ = Ui.Text("", 12.5, Theme.SubBrush, FontWeights.SemiBold);
            answerQ.Margin = new Thickness(0, 0, 160, 0);
            aHead.Children.Add(answerQ);
            answerDot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Theme.AccentLightBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            answerStatus = Ui.Text("", 11.5, Theme.WeakBrush, FontWeights.Medium);
            var st = Ui.Row(answerDot, Ui.VCenter(answerStatus));
            st.HorizontalAlignment = HorizontalAlignment.Right;
            aHead.Children.Add(st);
            answerWrap.Children.Add(aHead);
            answerScroll = new ScrollViewer { Content = answerBody, MaxHeight = MaxRows * RowH - 30, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(22, 2, 16, 14) };
            answerScroll.ScrollChanged += delegate(object s, ScrollChangedEventArgs e)
            {
                if (e.ExtentHeightChange == 0) userScrolled = answerScroll.VerticalOffset < answerScroll.ScrollableHeight - 4;
            };
            answerWrap.Children.Add(answerScroll);
            content.Children.Add(answerWrap);
            renderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            renderTimer.Tick += delegate { renderTimer.Stop(); RenderAnswer(); };
            ask.Delta += delegate(string t) { if (!answering) return; answerText = t; if (answerStatus.Text != "respondendo…") answerStatus.Text = "respondendo…"; if (!renderTimer.IsEnabled) renderTimer.Start(); };
            ask.Status += delegate(string s) { if (answering) answerStatus.Text = s; };
            ask.Done += delegate(string t, bool err)
            {
                if (!answering) return;
                streaming = false;
                answerText = t;
                RenderAnswer();
                answerDot.BeginAnimation(OpacityProperty, null);
                answerDot.Opacity = err ? 0 : 1;
                double secs = (DateTime.Now - ask.StartedAt).TotalSeconds;
                answerStatus.Text = err ? "não deu certo" : ask.Who + " · " + secs.ToString("0.0", new CultureInfo("pt-BR")) + " s";
                if (secs > 8) Sounds.Play(err ? "error" : "done");
            };
            footText = Ui.Text("", 11.5, Theme.WeakBrush, FontWeights.Medium);
            footText.VerticalAlignment = VerticalAlignment.Center;
            footText.Margin = new Thickness(18, 0, 0, 0);
            var footGrid = new Grid();
            footGrid.Children.Add(footText);
            var brand = Ui.Row(new Image { Source = Assets.Logo(), Width = 16, Height = 16, Margin = new Thickness(0, 0, 7, 0) }, Ui.Text(Brand.Shell, 11.5, Theme.SubBrush, FontWeights.SemiBold));
            brand.HorizontalAlignment = HorizontalAlignment.Right;
            brand.VerticalAlignment = VerticalAlignment.Center;
            brand.Margin = new Thickness(0, 0, 18, 0);
            footGrid.Children.Add(brand);
            footer.Height = FootH;
            footer.Background = Theme.B(0x000000, 40);
            footer.BorderBrush = Theme.B(0xFFFFFF, 16);
            footer.BorderThickness = new Thickness(0, 1, 0, 0);
            footer.Child = footGrid;
            content.Children.Add(footer);
            panel.Children.Add(content);

            var shadowHost = new Grid();
            var shade = new Border { Margin = new Thickness(M + 6, M + 10, M + 6, 0), VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(22), Background = Theme.B(0x000000, 200), Effect = Ui.Shadow(40, 14, 0.55) };
            shade.SetBinding(HeightProperty, new System.Windows.Data.Binding("ActualHeight") { Source = panel });
            shadowHost.Children.Add(shade);
            shadowHost.Children.Add(panel);
            shadowHost.RenderTransform = zoom;
            Content = shadowHost;

            fileTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            fileTimer.Tick += delegate { fileTimer.Stop(); AddFiles(lastQuery); };

            PreviewKeyDown += OnKey;
            Deactivated += delegate { if (IsVisible && !closing && menu == null) Dismiss(); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
                scale = HwndSource.FromHwnd(h).CompositionTarget.TransformToDevice.M11;
            };
        }

        // usado pelo --render-ui (gera PNG sem mostrar a janela)
        public static FrameworkElement SnapContent(string text)
        {
            var w = new SearchWindow();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            double left = (mon.Left + mon.Width / 2.0) / s - w.Width / 2, top = (mon.Top + mon.Height * 0.2) / s - M;
            w.backdrop.Source = Glass.Snapshot((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
            w.box.Text = text;
            w.Query(text);
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            return c;
        }

        public static FrameworkElement SnapAnswer(string q, string md, bool image)
        {
            var w = new SearchWindow();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            double left = (mon.Left + mon.Width / 2.0) / s - w.Width / 2, top = (mon.Top + mon.Height * 0.2) / s - M;
            w.backdrop.Source = Glass.Snapshot((int)((left + M) * s), (int)((top + M) * s), (int)(PW * s), (int)(PH * s));
            if (image)
            {
                w.imageChip.Background = Theme.B(Theme.AccentRgb, 120);
                w.imageChip.Visibility = Visibility.Visible;
                w.mag.Visibility = Visibility.Collapsed;
            }
            w.EnterAnswer();
            w.answerQ.Text = q;
            w.answerText = md;
            w.streaming = false;
            w.RenderAnswer();
            w.answerStatus.Text = "Claude · 4,2 s";
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            return c;
        }

        void Present(string text)
        {
            var t0 = Stopwatch.StartNew();
            closing = false;
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = (mon.Left + mon.Width / 2.0) / s - Width / 2;
            Top = (mon.Top + mon.Height * 0.2) / s - M;
            backdrop.Source = TakeShot();
            double shotMs = t0.Elapsed.TotalMilliseconds;
            if (AppIndex.Loaded < DateTime.Now.AddMinutes(-10)) AppIndex.Refresh();
            ResetAnswer();
            Sounds.Play("open");
            box.Text = text ?? "";
            Query(box.Text);
            Opacity = 0;
            zoom.CenterX = Width / 2; zoom.CenterY = M + 30;
            Show();
            Native.SendKeys(0xE8, 0xE8 | 0x8000);
            Activate();
            box.Focus();
            Keyboard.Focus(box);
            box.CaretIndex = box.Text.Length;
            // entrada curta, sem "quique": aparece quase na hora, como os paineis do sistema
            BeginAnimation(OpacityProperty, Ui.Anim(1, 100, Ui.EaseOut));
            zoom.ScaleX = zoom.ScaleY = 0.975;
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 160, Ui.EaseOut));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 160, Ui.EaseOut));
            PerfLog.Write("busca abrir", t0.Elapsed.TotalMilliseconds, "captura " + shotMs.ToString("0.0") + " ms");
        }

        // primeira exibicao fora da tela, sem ativar: paga HWND, JIT, layout e render antes da primeira tecla Win
        public static void Prewarm()
        {
            if (inst == null) inst = new SearchWindow();
            var w = inst;
            if (w.IsVisible || w.warming) return;
            var sw = Stopwatch.StartNew();
            w.warming = true;
            w.Left = -32000; w.Top = -32000;
            w.ShowActivated = false;
            w.Query("ab");
            w.Query("1+1");
            w.Query("");
            w.BeginAnimation(OpacityProperty, null);   // o fade de fechar deixaria a janela em 0 e pularia o render
            w.Opacity = 1;
            w.Show();
            w.UpdateLayout();
            // resposta da IA: o markdown tambem e montado uma vez (JIT do Md)
            try { Md.Render(new StackPanel(), "**a** `b`\n\n- c\n\n```\nx\n```", PW - 60); } catch { }
            PerfLog.Write("busca pre-aquecer", sw.Elapsed.TotalMilliseconds, null);
            var done = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
            done.Tick += delegate { done.Stop(); w.EndWarm(); };
            done.Start();
        }

        void EndWarm()
        {
            if (!warming) return;
            warming = false;
            Hide();
            Opacity = 0;
            ShowActivated = true;
        }

        // usado pelo --bench: digita a palavra letra a letra
        public static void BenchType(string word)
        {
            if (inst == null) inst = new SearchWindow();
            for (int i = 1; i <= word.Length; i++) inst.box.Text = word.Substring(0, i);
            inst.box.Text = "";
        }

        public static void BenchShot() { TakeShot(); }

        public void Dismiss()
        {
            if (closing) return;
            closing = true;
            if (menu != null) menu.IsOpen = false;
            ask.Cancel();
            var a = Ui.Anim(0, 90, Ui.EaseOut);
            a.Completed += delegate { if (closing) { Hide(); closing = false; } };
            BeginAnimation(OpacityProperty, a);
        }

        // ------------------------------------------------------------ teclado
        void OnKey(object sender, KeyEventArgs e)
        {
            if (menu != null) return;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (answering || askImage != null)
            {
                if (e.Key == Key.Escape) { e.Handled = true; if (box.Text.Length > 0) box.Text = ""; else if (answering && askImage == null) ExitAnswer(); else Dismiss(); return; }
                if (e.Key == Key.Enter && ctrl) { e.Handled = true; string q = lastQuestion.Length > 0 ? lastQuestion : box.Text; Dismiss(); Agents.NewSession(Assistants.SessionTool, q); return; }
                if (e.Key == Key.Enter) { e.Handled = true; Ask(box.Text); return; }
                if (ctrl && e.Key == Key.C && box.SelectionLength == 0 && answerText.Length > 0) { e.Handled = true; try { Clipboard.SetText(answerText); answerStatus.Text = "resposta copiada"; } catch { } return; }
                if (answering && e.Key == Key.Down) { e.Handled = true; answerScroll.LineDown(); answerScroll.LineDown(); return; }
                if (answering && e.Key == Key.Up) { e.Handled = true; answerScroll.LineUp(); answerScroll.LineUp(); return; }
                if (answering && (e.Key == Key.PageDown || e.Key == Key.PageUp)) { e.Handled = true; if (e.Key == Key.PageDown) answerScroll.PageDown(); else answerScroll.PageUp(); return; }
                return;
            }
            if (e.Key == Key.Escape) { e.Handled = true; if (box.Text.Length > 0) box.Text = ""; else Dismiss(); }
            else if (e.Key == Key.Down || (e.Key == Key.Tab && !ctrl)) { e.Handled = true; Select(sel + 1); }
            else if (e.Key == Key.Up) { e.Handled = true; Select(sel - 1); }
            else if (e.Key == Key.Enter && ctrl && shift) { e.Handled = true; RunAdmin(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Execute(sel, ctrl); }
            // seta para a direita so com o cursor no fim do texto: antes disso ela anda pelo que foi digitado
            else if (e.Key == Key.Apps || (e.Key == Key.System && e.SystemKey == Key.F10 && shift) || (e.Key == Key.Right && !ctrl && !shift && box.SelectionLength == 0 && box.CaretIndex == box.Text.Length)) { e.Handled = true; OpenMenu(true); }
            else if (ctrl && e.Key >= Key.D1 && e.Key <= Key.D8) { e.Handled = true; Execute(e.Key - Key.D1, false); }
        }

        void Execute(int index, bool alt)
        {
            if (index < 0 || index >= results.Count) return;
            var r = results[index];
            var act = alt && r.AltRun != null ? r.AltRun : r.Run;
            if (r.Stay && !alt) { if (act != null) act(); return; }
            Dismiss();
            if (act != null)
            {
                try { act(); } catch (Exception ex) { Log.Write("search run: " + ex.Message); }
            }
        }

        // ------------------------------------------------------------ opcoes do resultado
        void RunAdmin()
        {
            var act = sel >= 0 && sel < results.Count ? SearchMenu.Admin(results[sel]) : null;
            if (act == null) { footText.Text = "Este resultado não roda como administrador"; return; }
            Dismiss();
            act();
        }

        void OpenMenu(bool keyboard)
        {
            if (menu != null || sel < 0 || sel >= results.Count) return;
            var options = SearchMenu.For(results[sel]);
            if (options.Count == 0) return;
            var m = SearchMenu.Build(options, Pick);
            m.PlacementTarget = rows;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            if (keyboard)
            {
                // embaixo da linha escolhida, alinhado ao texto; o primeiro item ja vem marcado
                var row = rows.Children.OfType<Border>().First(b => b.Tag is int && (int)b.Tag == sel);
                var at = row.TranslatePoint(new Point(34, row.ActualHeight - 16), rows);
                m.Placement = System.Windows.Controls.Primitives.PlacementMode.RelativePoint;
                m.HorizontalOffset = at.X;
                m.VerticalOffset = at.Y;
                m.Opened += delegate { ((MenuItem)m.Items[0]).Focus(); };
                m.PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Left) { e.Handled = true; m.IsOpen = false; } };
            }
            m.Closed += delegate
            {
                menu = null;
                if (closing || !IsVisible) return;
                if (IsActive) { box.Focus(); Keyboard.Focus(box); }
                else Dismiss();   // clicou fora: o Deactivated foi ignorado com o menu aberto
            };
            menu = m;
            m.IsOpen = true;
        }

        void Pick(ResultOption o)
        {
            if (o.Done == null) Dismiss();
            try { o.Run(); if (o.Done != null) footText.Text = o.Done; }
            catch (Exception ex) { Log.Write("search menu: " + ex.Message); }
        }

        // ------------------------------------------------------------ resposta do Claude
        public static void AskInline(string q)
        {
            if (inst == null) inst = new SearchWindow();
            if (!inst.IsVisible) inst.Present("");
            inst.Ask(q);
        }

        public static void AskScreen()
        {
            if (Assistants.ForImage() == null)
            {
                if (Island.Instance != null) Island.Instance.ShowToast("Nenhuma IA enxerga a tela", "Instale o Claude Code pelo Prisma Hub", "\uE946", false, 5, 440);
                return;
            }
            string file = AskSession.CaptureForeground();
            if (file == null) return;
            if (inst == null) inst = new SearchWindow();
            inst.Present("");
            inst.AttachImage(file);
        }

        void ResetAnswer()
        {
            ask.Cancel();
            answering = asked = streaming = userScrolled = false;
            askImage = null;
            lastQuestion = answerText = "";
            answerBody.Children.Clear();
            answerWrap.Visibility = Visibility.Collapsed;
            imageChip.Visibility = Visibility.Collapsed;
            imageChip.Background = null;
            mag.Visibility = Visibility.Visible;
            hint.Text = DefaultHint;
        }

        void AttachImage(string file)
        {
            askImage = file;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 120; bi.UriSource = new Uri(file); bi.EndInit(); bi.Freeze();
                imageChip.Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill };
            }
            catch { imageChip.Background = Theme.B(Theme.AccentRgb, 90); }
            imageChip.Visibility = Visibility.Visible;
            mag.Visibility = Visibility.Collapsed;
            hint.Text = "Pergunte sobre esta tela…";
            results.Clear();
            rows.Children.Clear();
            rows.Visibility = Visibility.Collapsed;
            divider.Visibility = Visibility.Visible;
            footer.Visibility = Visibility.Visible;
            footText.Text = "↵ perguntar sobre a captura      Esc cancelar";
        }

        void EnterAnswer()
        {
            answering = true;
            rows.Children.Clear();
            rows.Visibility = Visibility.Collapsed;
            answerWrap.Visibility = Visibility.Visible;
            divider.Visibility = Visibility.Visible;
            footer.Visibility = Visibility.Visible;
            footText.Text = "↵ perguntar de novo      Ctrl+↵ continuar no " + Assistants.SessionName + "      Ctrl+C copiar      Esc voltar";
            hint.Text = "Pergunte mais alguma coisa…";
        }

        void ExitAnswer()
        {
            string keep = box.Text;
            ResetAnswer();
            Query(keep);
        }

        void Ask(string raw)
        {
            string q = (raw ?? "").Trim();
            if (q.Length == 0 && askImage != null) q = "O que tem nesta tela? Explique de forma resumida e diga o que eu posso fazer.";
            if (q.Length == 0) return;
            if (!AskSession.Available && askImage == null)
            {
                string url = Assistants.WebUrl(q);
                Dismiss();
                AppIndex.Open(url, null);
                return;
            }
            bool follow = answering && asked;
            EnterAnswer();
            lastQuestion = q;
            answerQ.Text = q.Length > 90 ? q.Substring(0, 88) + "…" : q;
            answerStatus.Text = askImage != null ? "olhando a tela…" : "pensando…";
            answerDot.Opacity = 1;
            var pulse = new System.Windows.Media.Animation.DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(650)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            answerDot.BeginAnimation(OpacityProperty, pulse);
            answerText = "";
            answerBody.Children.Clear();
            streaming = true;
            userScrolled = false;
            box.Text = "";
            ask.Start(q, follow, askImage);
            asked = true;
            askImage = null;
        }

        void RenderAnswer()
        {
            if (!answering) return;
            if (answerText.Length == 0) { answerBody.Children.Clear(); return; }
            Md.Render(answerBody, answerText + (streaming ? " ▍" : ""), PW - 60);
            if (!userScrolled) answerScroll.ScrollToEnd();
        }

        void Select(int i)
        {
            if (results.Count == 0) return;
            sel = (i + results.Count) % results.Count;
            for (int k = 0; k < rows.Children.Count; k++)
            {
                // o titulo "SUGESTOES" tambem e filho da lista: compara pelo indice do resultado, nao pela posicao
                var row = rows.Children[k] as Border;
                if (row == null || !(row.Tag is int)) continue;
                bool on = (int)row.Tag == sel;
                row.Background = on ? Theme.B(Theme.AccentRgb, 70) : Brushes.Transparent;
                row.BorderBrush = on ? SelRim : Brushes.Transparent;
            }
            var r = results[sel];
            footText.Text = "↵ " + (r.Badge == "Calculadora" ? "Copiar" : "Abrir") + (r.AltHint != null ? "      Ctrl+↵ " + r.AltHint : "") + (r.Run != null ? "      → Opções" : "") + "      ↑↓ Navegar";
        }

        // ------------------------------------------------------------ consulta
        void Query(string q)
        {
            hint.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
            if (answering || askImage != null) return;
            lastQuery = q;
            results = Providers.Run(q);
            Render();
            fileTimer.Stop();
            if (!string.IsNullOrWhiteSpace(q) && q.Trim().Length >= 3 && !q.StartsWith(">")) fileTimer.Start();
        }

        // arquivos vem do indice do Windows numa thread do pool: digitar nunca espera a consulta.
        // Cada consulta tem um numero; resposta de uma consulta velha e descartada.
        int fileGen;

        void AddFiles(string q)
        {
            if (q != lastQuery || !IsVisible) return;
            int gen = ++fileGen;
            string term = q.Trim();
            var t0 = Stopwatch.StartNew();
            System.Threading.Tasks.Task.Factory.StartNew(() => AppIndex.Files(term, 5)).ContinueWith(t =>
            {
                var found = t.IsFaulted ? new List<string>() : t.Result;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (gen != fileGen) return;
                    PerfLog.Write("busca arquivos", t0.Elapsed.TotalMilliseconds, found.Count + " itens, fora da UI");
                    MergeFiles(q, found);
                }));
            });
        }

        void MergeFiles(string q, List<string> files)
        {
            if (q != lastQuery || !IsVisible || answering || askImage != null) return;
            if (files.Count == 0) return;
            var keep = sel >= 0 && sel < results.Count ? results[sel] : null;
            int insertBeforeWeb = results.FindIndex(r => r.Badge == "Web");
            if (insertBeforeWeb < 0) insertBeforeWeb = results.Count;
            foreach (var f in files)
            {
                var path = f;
                if (results.Any(r => r.Subtitle == path)) continue;
                results.Insert(insertBeforeWeb++, new SearchResult
                {
                    Title = Path.GetFileName(path), Subtitle = path, Badge = Directory.Exists(path) ? "Pasta" : "Arquivo",
                    IconParsing = path, File = path, Run = delegate { AppIndex.Open(path, null); },
                    AltRun = delegate { AppIndex.Open("explorer.exe", "/select,\"" + path + "\""); }, AltHint = "Mostrar no Explorador"
                });
            }
            if (results.Count > MaxRows) results = results.Take((int)MaxRows).ToList();
            Render();
            // os arquivos chegam depois: mantem a escolha que a pessoa ja tinha feito com as setas
            int again = keep != null ? results.IndexOf(keep) : -1;
            if (again > 0) Select(again);
        }

        void Render()
        {
            rows.Children.Clear();
            bool any = results.Count > 0;
            divider.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            rows.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            footer.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (!any) return;
            if (string.IsNullOrEmpty(lastQuery))
            {
                var h = Ui.Text("SUGESTÕES", 10.5, Theme.WeakBrush, FontWeights.Bold);
                h.Margin = new Thickness(12, 4, 0, 6);
                rows.Children.Add(h);
            }
            int idx = 0;
            foreach (var r in results)
            {
                rows.Children.Add(Row(r, idx++));
            }
            sel = 0;
            Select(0);
        }

        Border Row(SearchResult r, int index)
        {
            var g = new Grid { Height = RowH - 4 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement icon;
            if (r.Glyph != null)
            {
                var gb = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Theme.B(0xFFFFFF, 22) };
                gb.Child = Ui.Glyph(r.Glyph, 15, Theme.TextBrush);
                icon = gb;
            }
            else
            {
                var img = new Image { Width = 30, Height = 30, Source = r.Image };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (r.Image == null && r.IconParsing != null)
                    Icons.GetAsync(r.IconParsing, 64, r.Badge == "Arquivo" ? Icons.THUMB : Icons.ICONONLY, delegate(ImageSource src) { img.Source = src; });
                icon = img;
            }
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
            var title = Ui.Text(r.Title, 14.5, Theme.TextBrush, FontWeights.SemiBold);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(title);
            if (!string.IsNullOrEmpty(r.Subtitle)) texts.Children.Add(Ui.Text(r.Subtitle, 11.5, Theme.SubBrush, FontWeights.Normal));
            Grid.SetColumn(texts, 1);
            g.Children.Add(texts);
            var badge = Ui.Text(r.Badge ?? "", 11.5, Theme.WeakBrush, FontWeights.Medium);
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.Margin = new Thickness(12, 0, 14, 0);
            Grid.SetColumn(badge, 2);
            g.Children.Add(badge);
            var b = new Border { Child = g, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand, Tag = index };
            b.MouseEnter += delegate { if (sel != index) Select(index); };
            b.MouseLeftButtonUp += delegate { Execute(index, (Keyboard.Modifiers & ModifierKeys.Control) != 0); };
            b.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Select(index); OpenMenu(false); };
            return b;
        }
    }

    // ------------------------------------------------------------------ provedores de resultado
    public static class Providers
    {
        static readonly CultureInfo Br = new CultureInfo("pt-BR");

        public static string Norm(string s)
        {
            if (s == null) return "";
            var d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString();
        }

        public static double Score(string q, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            string t = Norm(text);
            if (t == q) return 1000;
            if (t.StartsWith(q)) return 900 - t.Length * 0.5;
            var words = t.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Any(w => w.StartsWith(q))) return 800 - t.Length * 0.3;
            string initials = new string(words.Where(w => w.Length > 0).Select(w => w[0]).ToArray());
            if (q.Length >= 2 && initials.StartsWith(q)) return 720;
            int i = t.IndexOf(q, StringComparison.Ordinal);
            if (i >= 0) return 600 - i;
            int pos = 0, gaps = 0;
            foreach (var c in q)
            {
                int f = t.IndexOf(c, pos);
                if (f < 0) return 0;
                gaps += f - pos;
                pos = f + 1;
            }
            return q.Length >= 3 ? Math.Max(1, 320 - gaps * 8) : 0;
        }

        public static List<SearchResult> Run(string raw)
        {
            var list = new List<SearchResult>();
            string query = (raw ?? "").Trim();
            if (query.Length == 0) return Suggestions();
            string q = Norm(query);

            // > comando no terminal
            if (query.StartsWith(">"))
            {
                string cmd = query.Substring(1).Trim();
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                list.Add(new SearchResult { Title = cmd.Length == 0 ? "Abrir terminal" : cmd, Subtitle = "Executar no terminal · " + home, Badge = "Terminal", Glyph = "\uE756", Run = delegate { AppIndex.Terminal(home, cmd); } });
                foreach (var p in AppIndex.Projects.Take(5))
                {
                    var proj = p;
                    list.Add(new SearchResult { Title = cmd.Length == 0 ? "Terminal em " + p.Name : cmd, Subtitle = "em " + p.Path, Badge = "Projeto · " + p.Kind, Glyph = "\uE756", Run = delegate { AppIndex.Terminal(proj.Path, cmd); } });
                }
                return list;
            }

            // calculadora
            double value;
            if (Calc.TryEval(query, out value))
            {
                string shown = Math.Abs(value) < 1e15 ? value.ToString("#,0.##########", Br) : value.ToString("E6", Br);
                list.Add(new SearchResult { Title = "= " + shown, Subtitle = query, Badge = "Calculadora", Glyph = "\uE8EF", Score = 5000, Run = delegate { Clipboard.SetText(shown); } });
            }

            // porta local  (:3000 / localhost:5173)
            var portText = q.StartsWith(":") ? q.Substring(1) : (q.StartsWith("localhost:") ? q.Substring(10) : null);
            int port;
            if (portText != null && int.TryParse(portText, out port))
                list.Add(new SearchResult { Title = "localhost:" + port, Subtitle = "Abrir no navegador", Badge = "Dev", Glyph = "\uE774", Score = 4900, Run = delegate { AppIndex.Open("http://localhost:" + port, null); } });

            // kill processo
            if (q.StartsWith("kill ") && q.Length > 5)
            {
                string pn = q.Substring(5).Trim();
                foreach (var pr in Process.GetProcesses().Where(p => Norm(p.ProcessName).Contains(pn)).Take(6))
                {
                    var proc = pr;
                    list.Add(new SearchResult { Title = "Encerrar " + proc.ProcessName, Subtitle = "PID " + proc.Id, Badge = "Processo", Glyph = "\uE711", Score = 4800, Run = delegate { try { proc.Kill(); } catch { } } });
                }
            }

            // atalhos de busca web
            foreach (var w in WebPrefixes)
            {
                if (query.StartsWith(w[0] + " ", StringComparison.OrdinalIgnoreCase) && query.Length > w[0].Length + 1)
                {
                    string term = query.Substring(w[0].Length + 1);
                    string url = w[2] + Uri.EscapeDataString(term);
                    list.Add(new SearchResult { Title = term, Subtitle = "Buscar no " + w[1], Badge = w[1], Glyph = "\uE774", Score = 4700, Run = delegate { AppIndex.Open(url, null); } });
                }
            }

            // apps
            foreach (var a in AppIndex.Apps)
            {
                double s = Score(q, a.Name);
                if (s <= 0) continue;
                s += Math.Min(220, Config.Launches(a.Target) * 30);
                var app = a;
                list.Add(new SearchResult
                {
                    Title = a.Name, Subtitle = a.Exe, Badge = "Aplicativo", IconParsing = a.Target, Score = s, App = app,
                    Run = delegate { AppIndex.Launch(app.Target); },
                    AltRun = app.Exe != null ? (Action)delegate { AppIndex.Open("explorer.exe", "/select,\"" + app.Exe + "\""); } : null,
                    AltHint = app.Exe != null ? "Mostrar no Explorador" : null
                });
            }

            // projetos
            foreach (var p in AppIndex.Projects)
            {
                double s = Score(q, p.Name);
                if (s <= 0) continue;
                var proj = p;
                list.Add(new SearchResult
                {
                    Title = p.Name, Subtitle = p.Path, Badge = "Projeto · " + p.Kind, Glyph = KindGlyph(p.Kind), Project = proj, Score = s * 0.97 + Math.Min(150, Config.Launches(p.Path) * 25),
                    Run = delegate { AppIndex.OpenProject(proj); },
                    AltRun = delegate { AppIndex.Terminal(proj.Path, null); }, AltHint = "Terminal aqui"
                });
            }

            // jogos instalados
            foreach (var gm in Games.List)
            {
                double s = Score(q, gm.Name);
                if (s <= 0) continue;
                var game = gm;
                list.Add(new SearchResult
                {
                    Title = gm.Name, Subtitle = gm.Source + (gm.Dir != null ? " · " + gm.Dir : ""), Badge = "Jogo", IconParsing = gm.Exe, Glyph = gm.Exe == null ? "\uE7FC" : null, Game = game,
                    Score = s * 0.96 + Math.Min(150, Config.Launches(gm.Id) * 25),
                    Run = delegate { Games.Play(game); },
                    AltRun = gm.Dir != null ? (Action)delegate { AppIndex.Open(game.Dir, null); } : null, AltHint = gm.Dir != null ? "Abrir pasta" : null
                });
            }

            // acoes do sistema
            foreach (var act in Actions().Concat(Systems.SearchActions()))
            {
                double s = Math.Max(Score(q, act.Title), Score(q, act.Subtitle) * 0.8);
                if (s <= 0) continue;
                act.Score = s * 0.95;
                list.Add(act);
            }

            var ordered = list.OrderByDescending(r => r.Score).Take(6).ToList();
            if (query.Length >= 3 && !list.Any(r => r.Badge == "Calculadora"))
            {
                string ai = Assistants.Current.Name;
                string aiUrl = Assistants.WebUrl(query);
                string prompt = query;
                string tool = Assistants.SessionTool, toolName = Assistants.SessionName;
                if (AskSession.Available)
                    ordered.Add(new SearchResult { Title = "Perguntar ao " + ai + ": “" + query + "”", Subtitle = "Resposta aqui mesmo · Ctrl+↵ abre no " + toolName, Badge = "IA", Glyph = "\uE8BD", Stay = true, Run = delegate { SearchWindow.AskInline(prompt); }, AltRun = delegate { Agents.NewSession(tool, prompt); }, AltHint = toolName });
                else
                    ordered.Add(new SearchResult { Title = "Perguntar ao " + ai + ": “" + query + "”", Subtitle = (Assistants.ToApp ? "Abre no app, com a pergunta escrita · " : "") + "Ctrl+↵ manda pro " + toolName + " no projeto atual", Badge = "IA", Glyph = "\uE8BD", Run = delegate { AppIndex.Open(aiUrl, null); }, AltRun = delegate { Agents.NewSession(tool, prompt); }, AltHint = toolName });
            }
            string webTerm = query;
            ordered.Add(new SearchResult { Title = "Pesquisar “" + query + "” na web", Subtitle = "Google", Badge = "Web", Glyph = "\uE774", Run = delegate { AppIndex.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(webTerm), null); } });
            return ordered;
        }

        static readonly string[][] WebPrefixes =
        {
            new[] { "g", "Google", "https://www.google.com/search?q=" },
            new[] { "yt", "YouTube", "https://www.youtube.com/results?search_query=" },
            new[] { "gh", "GitHub", "https://github.com/search?q=" },
            new[] { "npm", "npm", "https://www.npmjs.com/search?q=" },
            new[] { "mdn", "MDN", "https://developer.mozilla.org/pt-BR/search?q=" },
            new[] { "so", "Stack Overflow", "https://stackoverflow.com/search?q=" },
            new[] { "nuget", "NuGet", "https://www.nuget.org/packages?q=" },
            new[] { "pypi", "PyPI", "https://pypi.org/search/?q=" },
            new[] { "unity", "Unity Docs", "https://docs.unity3d.com/ScriptReference/30_search.html?q=" },
            new[] { "godot", "Godot Docs", "https://docs.godotengine.org/en/stable/search.html?q=" }
        };

        static string KindGlyph(string kind)
        {
            switch (kind)
            {
                case "Unity": case "Unreal": case "Godot": return "\uE7FC";
                case "Node": case "Python": case "Rust": case "Go": case "Java": case ".NET": case "C++": return "\uE943";
                case "Flutter": return "\uE8EA";
            }
            return "\uE8B7";
        }

        static List<SearchResult> Suggestions()
        {
            var list = new List<SearchResult>();
            var apps = AppIndex.Apps.Select(a => new { a, n = Config.Launches(a.Target) }).Where(x => x.n > 0).OrderByDescending(x => x.n).Take(4).Select(x => x.a).ToList();
            if (apps.Count == 0) apps = Config.S.Pins.Select(p => AppIndex.Apps.FirstOrDefault(a => a.Target == p.Target)).Where(a => a != null).Take(4).ToList();
            foreach (var a in apps)
            {
                var app = a;
                list.Add(new SearchResult { Title = a.Name, Badge = "Aplicativo", IconParsing = a.Target, App = app, Run = delegate { AppIndex.Launch(app.Target); } });
            }
            foreach (var p in AppIndex.Projects.Take(3))
            {
                var proj = p;
                list.Add(new SearchResult { Title = p.Name, Subtitle = p.Path, Badge = "Projeto · " + p.Kind, Glyph = KindGlyph(p.Kind), Project = proj, Run = delegate { AppIndex.OpenProject(proj); }, AltRun = delegate { AppIndex.Terminal(proj.Path, null); }, AltHint = "Terminal aqui" });
            }
            list.Add(new SearchResult { Title = "Dica: digite uma pergunta e o " + Assistants.Current.Name + " responde aqui", Subtitle = "Win+Shift+A pergunta sobre a tela · > comando · :3000 · kill node · 2^10*3", Badge = "Prisma", Glyph = "\uE82F", Run = null });
            return list;
        }

        static SearchResult A(string title, string keywords, string glyph, Action run)
        {
            return new SearchResult { Title = title, Subtitle = keywords, Badge = "Sistema", Glyph = glyph, Run = run };
        }

        static Action Uri_(string u) { return delegate { AppIndex.Open(u, null); }; }

        static void Hidden(string exe, string args)
        {
            try { Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); } catch { }
        }

        static List<SearchResult> Actions()
        {
            return new List<SearchResult>
            {
                A("Capturar tela", "print screenshot foto captura", "\uE7F4", Capture.Screen),
                A("Capturar área", "print screenshot recorte foto captura", "\uE7A8", Capture.Area),
                A(Recorder.Active ? "Parar gravação" : "Gravar tela", "video gravador gravacao screen record", "\uE714", delegate { if (Recorder.Active) Recorder.Stop(); else Capture.RecordScreen(); }),
                A("Gravar área", "video gravador gravacao recorte", "\uE123", Capture.RecordArea),
                A("Bloquear", "lock tela", "\uE72E", delegate { Native.LockWorkStation(); }),
                A("Suspender", "sleep dormir", "\uE708", delegate { Native.SetSuspendState(false, false, false); }),
                A("Reiniciar", "restart reboot", "\uE777", delegate { Hidden("shutdown.exe", "/r /t 0"); }),
                A("Desligar", "shutdown power off", "\uE7E8", delegate { Hidden("shutdown.exe", "/s /t 0"); }),
                A("Sair da conta", "logoff sign out", "\uF3B1", delegate { Native.ExitWindowsEx(0, 0); }),
                A("Esvaziar Lixeira", "trash lixo", "\uE74D", delegate { Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0); }),
                A("Configurações", "settings ajustes", "\uE713", Uri_("ms-settings:")),
                A("Wi-Fi", "rede internet network", "\uE701", Uri_("ms-settings:network-wifi")),
                A("Bluetooth", "fone mouse dispositivos", "\uE702", Uri_("ms-settings:bluetooth")),
                A("Som", "audio volume microfone", "\uE767", Uri_("ms-settings:sound")),
                A("Tela", "display monitor resolucao hdr", "\uE7F4", Uri_("ms-settings:display")),
                A("Windows Update", "atualizacoes updates", "\uE895", Uri_("ms-settings:windowsupdate")),
                A("Aplicativos instalados", "desinstalar programas apps", "\uE71D", Uri_("ms-settings:appsfeatures")),
                A("Modo de jogo do Windows", "game mode gaming configuracao", "\uE7FC", Uri_("ms-settings:gaming-gamemode")),
                A("Para desenvolvedores", "developer mode dev", "\uEC7A", Uri_("ms-settings:developers")),
                A("Papel de parede", "wallpaper fundo personalizar", "\uE771", Uri_("ms-settings:personalization-background")),
                A("Gerenciador de Tarefas", "task manager processos", "\uE9D9", delegate { AppIndex.Open("taskmgr.exe", null); }),
                A("Painel de Controle", "control panel", "\uE713", delegate { AppIndex.Open("control.exe", null); }),
                A("Variáveis de ambiente", "env path dev", "\uE943", delegate { AppIndex.Open("rundll32.exe", "sysdm.cpl,EditEnvironmentVariables"); }),
                A("Editar arquivo hosts", "hosts dns dev", "\uE774", delegate { try { Process.Start(new ProcessStartInfo("notepad.exe", @"C:\Windows\System32\drivers\etc\hosts") { Verb = "runas", UseShellExecute = true }); } catch { } }),
                A("Limpar cache DNS", "flushdns rede dev", "\uE72C", delegate { Hidden("ipconfig.exe", "/flushdns"); }),
                A("Terminal", "powershell cmd console shell", "\uE756", delegate { AppIndex.Terminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null); }),
                A("Captura de tela", "screenshot print recorte", "\uE722", Uri_("ms-screenclip:")),
                A("Personalizar Dock", "widgets apps dock prisma", "\uE771", delegate { CustomizeWindow.Open(); }),
                A("Prisma Hub", "instalar ferramentas dev jogos pacotes", "\uE896", delegate { App.RunHub(); }),
                A("Reiniciar Explorer", "explorer travou", "\uE72C", delegate { foreach (var p in Process.GetProcessesByName("explorer")) try { p.Kill(); } catch { } }),
                A("Recarregar índice", "reindexar apps projetos", "\uE72C", delegate { AppIndex.Refresh(); }),
                A("Modo Dev", "trabalhar editor terminal navegador organizar janelas", "\uE943", delegate { Modes.Dev(); }),
                A("Modo Jogo", "jogar game foco desempenho", "\uE7FC", delegate { Modes.Game(); }),
                A("Modo normal", "sair do modo jogo dev", "\uE80F", delegate { Modes.Normal(); }),
                A("Jogos", "biblioteca steam epic xbox gog", "\uE7FC", delegate { GamesWindow.Open(); }),
                A("Janelas abertas", "alt tab visao geral overview", "\uE737", delegate { OverviewWindow.Toggle(); }),
                A("Perguntar sobre a tela", "ia claude captura explicar win shift a", "\uE8BD", delegate
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                    t.Tick += delegate { t.Stop(); SearchWindow.AskScreen(); };
                    t.Start();
                }),
                A("Histórico de cópias", "clipboard area de transferencia copiados snippets", "\uE77F", delegate { if (Island.Instance != null) Island.Instance.OpenTab(3); }),
                A("Programas na inicialização", "startup iniciar com o windows boot", "\uE7E8", delegate { CustomizeWindow.Open("startup"); })
            };
        }
    }

    // ------------------------------------------------------------------ calculadora (descendente recursivo)
    public static class Calc
    {
        public static bool TryEval(string s, out double v)
        {
            v = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string e = s.Trim();
            if (e.StartsWith("=")) e = e.Substring(1);
            if (!e.Any(char.IsDigit)) return false;
            if (!e.Any(c => "+-*/^%()x×÷".IndexOf(c) >= 0) && !e.Contains("sqrt") && !e.Contains("pi")) return false;
            e = e.Replace("×", "*").Replace("÷", "/").Replace(" ", "");
            // virgula decimal brasileira
            if (e.Contains(",") && !e.Contains(".")) e = e.Replace(",", ".");
            else e = e.Replace(",", "");
            try
            {
                var p = new Parser(e.ToLowerInvariant());
                v = p.Expr();
                return p.Done && !double.IsNaN(v) && !double.IsInfinity(v);
            }
            catch { return false; }
        }

        class Parser
        {
            readonly string s; int i;
            public Parser(string t) { s = t; }
            public bool Done { get { return i >= s.Length; } }
            char Peek { get { return i < s.Length ? s[i] : '\0'; } }
            public double Expr()
            {
                double v = Term();
                while (Peek == '+' || Peek == '-') { char o = s[i++]; double r = Term(); v = o == '+' ? v + r : v - r; }
                return v;
            }
            double Term()
            {
                double v = Power();
                while (Peek == '*' || Peek == '/' || Peek == '%' || Peek == 'x')
                {
                    char o = s[i++]; double r = Power();
                    v = o == '/' ? v / r : (o == '%' ? v % r : v * r);
                }
                return v;
            }
            double Power()
            {
                double b = Unary();
                if (Peek == '^') { i++; return Math.Pow(b, Power()); }
                return b;
            }
            double Unary()
            {
                if (Peek == '-') { i++; return -Unary(); }
                if (Peek == '+') { i++; return Unary(); }
                return Atom();
            }
            double Atom()
            {
                if (Peek == '(') { i++; double v = Expr(); if (Peek == ')') i++; return v; }
                if (char.IsLetter(Peek))
                {
                    int st = i;
                    while (char.IsLetter(Peek)) i++;
                    string name = s.Substring(st, i - st);
                    if (name == "pi") return Math.PI;
                    if (name == "e") return Math.E;
                    double a = Atom();
                    switch (name)
                    {
                        case "sqrt": return Math.Sqrt(a);
                        case "sin": return Math.Sin(a);
                        case "cos": return Math.Cos(a);
                        case "tan": return Math.Tan(a);
                        case "log": return Math.Log10(a);
                        case "ln": return Math.Log(a);
                        case "abs": return Math.Abs(a);
                        case "round": return Math.Round(a);
                    }
                    throw new FormatException();
                }
                int start = i;
                while (char.IsDigit(Peek) || Peek == '.') i++;
                if (start == i) throw new FormatException();
                return double.Parse(s.Substring(start, i - start), CultureInfo.InvariantCulture);
            }
        }
    }
}
