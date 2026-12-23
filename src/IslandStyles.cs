using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Prisma
{
    // Estilos da Ilha (forma, preenchimento, borda e brilho), tamanho e quais atividades ao vivo aparecem.
    // Escolhidos em Personalizar > Ajustes > Ilha. Island.ApplyStyle le daqui.
    public static class IslandLook
    {
        // id, nome, descricao curta
        public static readonly string[][] Styles =
        {
            new[] { "notch", "Clássica", "Preta, colada no topo" },
            new[] { "pill", "Pílula", "Flutua abaixo da borda" },
            new[] { "glass", "Vidro", "Fosca e translúcida" },
            new[] { "neon", "Neon", "Halo na cor de destaque" },
            new[] { "minimal", "Mínima", "Parada vira um traço" },
            new[] { "tint", "Cor", "Tingida no destaque" }
        };

        // id, nome
        public static readonly string[][] Activities =
        {
            new[] { "peek", "Música" }, new[] { "volume", "Volume" }, new[] { "audio", "Fones" },
            new[] { "battery", "Bateria" }, new[] { "caps", "Caps Lock" }, new[] { "copied", "Copiado" },
            new[] { "timer", "Timer" }, new[] { "downloads", "Downloads" }, new[] { "events", "Eventos" }
        };

        public static string Current
        {
            get
            {
                string s = Config.S.IslandStyle;
                foreach (var x in Styles) if (x[0] == s) return s;
                return "notch";
            }
        }

        public static bool Floating(string s) { return s == "pill" || s == "glass"; }

        public static double Scale()
        {
            switch (Config.S.IslandSize)
            {
                case "compact": return 0.78;
                case "large": return 1.0;
            }
            return 0.88;
        }

        public static bool On(string key)
        {
            var off = Config.S.IslandOff;
            return off == null || !off.Contains(key);
        }

        public static void SetOn(string key, bool on)
        {
            if (Config.S.IslandOff == null) Config.S.IslandOff = new List<string>();
            Config.S.IslandOff.Remove(key);
            if (!on) Config.S.IslandOff.Add(key);
            Config.Save();
        }

        public static int ToastSeconds(int s)
        {
            switch (Config.S.IslandToastTime)
            {
                case "short": return Math.Max(2, (int)Math.Round(s * 0.6));
                case "long": return (int)Math.Round(s * 1.7);
            }
            return s;
        }

        public static void Apply() { if (Island.Instance != null) Island.Instance.ApplyStyle(); }

        // ------------------------------------------------------------ pintura de cada estilo
        public static Brush Fill(string s)
        {
            Brush b;
            switch (s)
            {
                case "glass":
                    b = new LinearGradientBrush(Theme.C(0x24212E, 196), Theme.C(0x121118, 214), 90);
                    break;
                case "tint":
                    b = new LinearGradientBrush(Theme.C(Theme.Mix(Theme.AccentDeepRgb, 0x000000, 0.25), 252), Theme.C(Theme.Mix(Theme.AccentInkRgb, 0x000000, 0.35), 250), 90);
                    break;
                default:
                    b = new LinearGradientBrush(Theme.C(0x000000, 252), Theme.C(0x0B0A10, 250), 90);
                    break;
            }
            b.Freeze();
            return b;
        }

        public static Brush Stroke(string s)
        {
            switch (s)
            {
                case "glass": return Glass.Rim();
                case "neon":
                    var g = new LinearGradientBrush(Theme.C(Theme.AccentSoftRgb, 235), Theme.C(Theme.AccentRgb, 150), 90);
                    g.Freeze();
                    return g;
                case "tint": return Theme.B(Theme.AccentLightRgb, 90);
                case "minimal": return Theme.B(0xFFFFFF, 16);
                case "pill": return Theme.B(0xFFFFFF, 26);
            }
            return Theme.B(0xFFFFFF, 20);
        }

        public static double StrokeThickness(string s) { return s == "neon" ? 1.3 : s == "glass" ? 1.1 : 1; }

        public static Effect Effect(string s)
        {
            switch (s)
            {
                case "neon":
                    return new DropShadowEffect { Color = Theme.Accent, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.85, RenderingBias = RenderingBias.Performance };
                case "pill":
                case "glass":
                    return Ui.Shadow(28, 8, 0.55);
                case "minimal":
                    return Ui.Shadow(16, 3, 0.35);
            }
            return Ui.Shadow(26, 6, 0.5);
        }

        // brilho de cima (reflexo) e granulado do vidro: so nos estilos que pedem
        public static Brush Gloss(string s) { return s == "glass" || s == "tint" ? Glass.Sheen() : null; }
        public static Brush Grain(string s) { return s == "glass" ? Glass.NoiseBrush() : null; }

        // ------------------------------------------------------------ seletores do Personalizar
        public static FrameworkElement Picker()
        {
            var wrap = new WrapPanel { Width = 186 };   // 3 por linha
            var chips = new List<Border>();
            foreach (var st in Styles)
            {
                string id = st[0];
                var chip = StyleChip(id, st[1]);
                chip.ToolTip = st[2];
                chips.Add(chip);
                wrap.Children.Add(chip);
            }
            Action mark = delegate
            {
                string cur = Current;
                for (int i = 0; i < chips.Count; i++)
                {
                    bool on = Styles[i][0] == cur;
                    var c = chips[i];
                    var frame = (Border)((StackPanel)c.Child).Children[0];
                    frame.BorderBrush = on ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, 26);
                    frame.BorderThickness = new Thickness(on ? 1.8 : 1);
                    ((TextBlock)((StackPanel)c.Child).Children[1]).Foreground = on ? Theme.TextBrush : Theme.SubBrush;
                }
            };
            for (int i = 0; i < chips.Count; i++)
            {
                string id = Styles[i][0];
                chips[i].MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Config.S.IslandStyle = id; Config.Save(); mark(); Apply(); };
            }
            mark();
            return wrap;
        }

        static Border StyleChip(string id, string name)
        {
            // miniatura: faixa de "tela" com a Ilha daquele estilo pendurada no topo
            var screen = new Canvas { Width = 50, Height = 30, ClipToBounds = true };
            var bg = new LinearGradientBrush(Theme.C(Theme.Mix(Theme.AccentDeepRgb, 0x1A1824, 0.55)), Theme.C(0x15131C), 90);
            bg.Freeze();
            var frame = new Border { Width = 52, Height = 32, CornerRadius = new CornerRadius(8), Background = bg, BorderThickness = new Thickness(1), Child = screen, ClipToBounds = true };
            screen.Clip = new RectangleGeometry(new Rect(0, 0, 50, 30), 7, 7);
            var p = new Path { Fill = Fill(id), Stroke = Stroke(id), StrokeThickness = Math.Min(1, StrokeThickness(id)) };
            if (id == "neon") p.Effect = new DropShadowEffect { Color = Theme.Accent, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 };
            double w = 26, h = 9, top = 0;
            Geometry geo;
            if (id == "minimal") { w = 16; h = 3; }
            if (Floating(id)) { top = 4; geo = new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2); Canvas.SetLeft(p, (50 - w) / 2); }
            else { double ear = Math.Min(3, h / 3); geo = Ui.NotchGeometry(w + ear * 2, h, h / 2, ear); Canvas.SetLeft(p, (50 - w) / 2 - ear); }
            p.Data = geo;
            Canvas.SetTop(p, top);
            screen.Children.Add(p);
            var gloss = Gloss(id);
            if (gloss != null)
            {
                var gp = new Path { Data = geo, Fill = gloss, IsHitTestVisible = false };
                Canvas.SetLeft(gp, Canvas.GetLeft(p)); Canvas.SetTop(gp, top);
                screen.Children.Add(gp);
            }
            if (id != "minimal")
            {
                // pontinho de "conteudo" dentro da Ilha
                var dot = new Ellipse { Width = 3, Height = 3, Fill = Theme.AccentLightBrush };
                Canvas.SetLeft(dot, 25 + w / 2 - 6); Canvas.SetTop(dot, top + h / 2 - 1.5);
                screen.Children.Add(dot);
            }
            var label = Ui.Text(name, 10.5, Theme.SubBrush, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 4, 0, 0);
            var col = new StackPanel();
            col.Children.Add(frame);
            col.Children.Add(label);
            return new Border { Child = col, Margin = new Thickness(0, 0, 4, 6), Padding = new Thickness(2), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        }

        public static FrameworkElement ActivityPicker()
        {
            var wrap = new WrapPanel { Width = 300 };
            foreach (var a in Activities)
            {
                string id = a[0];
                bool on = On(id);
                var check = Ui.Glyph(on ? "\uE73E" : "\uE710", 9.5, on ? Theme.TextBrush : Theme.SubBrush);
                var text = Ui.Text(a[1], 12, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold);
                var row = Ui.Row(Ui.VCenter(check), Ui.M(Ui.VCenter(text), 6, 0, 0, 0));
                var chip = new Border
                {
                    Child = row, CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 5, 12, 6), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
                    Background = on ? Theme.B(Theme.AccentRgb, 120) : Theme.B(0xFFFFFF, 14),
                    BorderBrush = on ? Theme.B(Theme.AccentLightRgb, 140) : Theme.B(0xFFFFFF, 26), BorderThickness = new Thickness(1)
                };
                chip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    on = !on;
                    SetOn(id, on);
                    check.Text = on ? "\uE73E" : "\uE710";
                    check.Foreground = text.Foreground = on ? Theme.TextBrush : Theme.SubBrush;
                    chip.Background = on ? Theme.B(Theme.AccentRgb, 120) : Theme.B(0xFFFFFF, 14);
                    chip.BorderBrush = on ? Theme.B(Theme.AccentLightRgb, 140) : Theme.B(0xFFFFFF, 26);
                };
                wrap.Children.Add(chip);
            }
            return wrap;
        }
    }

    // --render-ui: uma folha por estilo (parada, musica, previa da faixa, aberta, aviso) e uma com as atividades ao vivo.
    // Com PRISMA_SNAP=ilha no ambiente, o render faz so estas folhas (mais rapido para revisar a Ilha).
    public static class IslandShots
    {
        public static bool Only { get { return Environment.GetEnvironmentVariable("PRISMA_SNAP") == "ilha"; } }

        static ImageSource FakeArt()
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var g = new LinearGradientBrush(Color.FromRgb(0xFF, 0x6A, 0x3D), Color.FromRgb(0x7C, 0x4D, 0xFF), 45);
                dc.DrawRectangle(g, null, new Rect(0, 0, 160, 160));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), null, new Point(110, 50), 34, 34);
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(160, 160, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        static Brush Backdrop()
        {
            var w = Wallpapers.CurrentThumb(1280);
            if (w != null) return new ImageBrush(w) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top };
            return new LinearGradientBrush(Color.FromRgb(0x3A, 0x2A, 0x6A), Color.FromRgb(0x14, 0x12, 0x1C), 90);
        }

        static FrameworkElement Cell(FrameworkElement island, double h, string label, Brush back)
        {
            var g = new Grid { Width = 780, Height = h, ClipToBounds = true, Background = back };
            g.Children.Add(island);
            var t = Ui.Text(label, 11, Theme.B(0xFFFFFF, 200), FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Left; t.VerticalAlignment = VerticalAlignment.Bottom; t.Margin = new Thickness(10, 0, 0, 6);
            g.Children.Add(t);
            return new Border { Child = g, Margin = new Thickness(0, 0, 0, 6) };
        }

        public static void Run(string dir, Action<FrameworkElement, double, double, string> save)
        {
            string keep = Config.S.IslandStyle, keepSize = Config.S.IslandSize;
            Media.Current = new MediaState { Title = "Midnight City", Artist = "M83", Playing = true, Art = FakeArt(), Position = 83, Duration = 243 };
            var back = Backdrop();
            foreach (var st in IslandLook.Styles)
            {
                Config.S.IslandStyle = st[0];
                var col = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(22, 20, 29)) };
                col.Children.Add(Cell(new Island().SnapState("idle"), 60, st[1] + " · parada", back));
                col.Children.Add(Cell(new Island().SnapState("live"), 64, "tocando", back));
                col.Children.Add(Cell(new Island().SnapState("peek"), 64, "faixa nova", back));
                col.Children.Add(Cell(new Island().SnapFlash(IslandActivities.Volume(0.62f, false)), 64, "volume", back));
                col.Children.Add(Cell(new Island().SnapExpanded(0), 236, "aberta", back));
                save(col, 780, 60 + 64 * 3 + 236 + 30, System.IO.Path.Combine(dir, "island-style-" + st[0] + ".png"));
            }
            // a Ilha parada de cada estilo, ampliada 2,5x
            var idle = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(22, 20, 29)) };
            foreach (var st in IslandLook.Styles)
            {
                Config.S.IslandStyle = st[0];
                var zoom = new Canvas { Width = 780, Height = 90, RenderTransform = new ScaleTransform(2.5, 2.5, 390, 0) };
                zoom.Children.Add(new Island().SnapState("idle"));
                idle.Children.Add(Cell(zoom, 90, st[1], back));
            }
            save(idle, 780, 96 * IslandLook.Styles.Length, System.IO.Path.Combine(dir, "island-idle-zoom.png"));
            Config.S.IslandStyle = keep;

            // atividades ao vivo, no estilo atual
            var sheet = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(22, 20, 29)) };
            int count = 0;
            Action<string, IslandActivity> add = delegate(string label, IslandActivity a)
            {
                sheet.Children.Add(Cell(new Island().SnapFlash(a), 56, label, back));
                count++;
                IslandActivities.Fresh();   // a proxima captura nao reaproveita as pecas desta
            };
            add("volume", IslandActivities.Volume(0.38f, false));
            add("mudo", IslandActivities.Volume(0.38f, true));
            add("caps lock", IslandActivities.Caps(true));
            add("copiado", IslandActivities.Copied("git push origin feat/ilha --force-with-lease", true));
            add("fone", IslandActivities.AudioDevice("Fones de ouvido (WH-1000XM4 Stereo)"));
            add("carregando", IslandActivities.BatteryAct(64, true, "Carregando"));
            add("bateria fraca", IslandActivities.BatteryAct(14, false, "Bateria fraca"));
            bool wasRunning = TimerWidget.Running; DateTime wasEnds = TimerWidget.EndsAt; TimeSpan wasTotal = TimerWidget.Total;
            TimerWidget.Total = TimeSpan.FromMinutes(25); TimerWidget.EndsAt = DateTime.Now.AddMinutes(16).AddSeconds(42); TimerWidget.Running = true;
            add("timer de foco", IslandActivities.TimerAct());
            TimerWidget.Running = wasRunning; TimerWidget.EndsAt = wasEnds; TimerWidget.Total = wasTotal;
            IslandActivities.FakeDownload("prisma-shell-1.2.0.zip", 48L << 20, 3.4 * (1 << 20));
            add("download", IslandActivities.DownloadAct());
            string keepLabel = Config.S.CountdownLabel;
            Config.S.CountdownLabel = "Daily do time";
            IslandActivities.FakeEvent(TimeSpan.FromMinutes(7.2));
            add("próximo evento", IslandActivities.EventAct());
            save(sheet, 780, count * 62, System.IO.Path.Combine(dir, "island-activities.png"));
            Config.S.CountdownLabel = keepLabel;
            IslandActivities.FakeEvent(TimeSpan.MinValue);

            // tamanhos
            var sizes = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(22, 20, 29)) };
            foreach (var sz in new[] { "compact", "normal", "large" })
            {
                Config.S.IslandSize = sz;
                sizes.Children.Add(Cell(new Island().SnapState("peek"), 64, sz, back));
            }
            Config.S.IslandSize = keepSize;
            save(sizes, 780, 3 * 70, System.IO.Path.Combine(dir, "island-sizes.png"));
            save(CustomizeWindow.SnapContent("Ajustes", "estilo da ilha"), 1152, 732, System.IO.Path.Combine(dir, "customize-ilha-estilo.png"));
            save(CustomizeWindow.SnapContent("Ajustes", "atividades ao vivo"), 1152, 732, System.IO.Path.Combine(dir, "customize-ilha-atividades.png"));
            save(CustomizeWindow.SnapContent("Ajustes", "a ilha"), 1152, 732, System.IO.Path.Combine(dir, "customize-ilha.png"));
        }
    }
}
