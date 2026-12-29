using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Prisma
{
    // Roda de cores (matiz em volta, saturacao do centro para a borda) com brilho embaixo. So avisa ao apertar Aplicar.
    public class ColorWheel : StackPanel
    {
        public const double W = 268, H = 372;
        const double D = 208;
        double hue, sat, val;
        readonly Ellipse knob = new Ellipse { Width = 18, Height = 18, Stroke = Brushes.White, StrokeThickness = 2.5, IsHitTestVisible = false };
        readonly Border sample = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderBrush = Theme.B(0xFFFFFF, 60), BorderThickness = new Thickness(1) };
        readonly TextBlock code = Ui.Text("", 13, Theme.TextBrush, FontWeights.SemiBold);
        readonly Ellipse shade = new Ellipse { Width = D, Height = D, IsHitTestVisible = false, Fill = Brushes.Black };
        static BitmapSource disc;

        public uint Rgb { get { return FromHsv(hue, sat, val); } }

        public ColorWheel(uint start, Action<uint> apply)
        {
            ToHsv(start, out hue, out sat, out val);
            Margin = new Thickness(18, 16, 18, 16);
            Children.Add(Ui.M(Ui.Display("Cor de destaque", 16, Theme.TextBrush, FontWeights.SemiBold), 2, 0, 0, 12));
            var wheel = new Grid { Width = D, Height = D, HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Cross, Background = Brushes.Transparent };
            wheel.Children.Add(new Image { Source = disc ?? (disc = Disc((int)D * 2)), Width = D, Height = D });
            wheel.Children.Add(shade);
            knob.HorizontalAlignment = HorizontalAlignment.Left; knob.VerticalAlignment = VerticalAlignment.Top;
            knob.Effect = Ui.Shadow(6, 1, 0.5);
            wheel.Children.Add(knob);
            wheel.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; wheel.CaptureMouse(); Pick(e.GetPosition(wheel)); };
            wheel.MouseMove += delegate(object s, MouseEventArgs e) { if (wheel.IsMouseCaptured) Pick(e.GetPosition(wheel)); };
            wheel.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; wheel.ReleaseMouseCapture(); };
            Children.Add(wheel);
            var slider = new MiniSlider(val);
            slider.Changed += delegate(double v) { val = Math.Max(0.2, v); Draw(); };   // preto como destaque deixaria o shell ilegivel
            var bright = new Grid { Margin = new Thickness(2, 12, 2, 12) };
            bright.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            bright.ColumnDefinitions.Add(new ColumnDefinition());
            bright.Children.Add(Ui.VCenter(Ui.Glyph("\uE706", 14, Theme.SubBrush)));
            Grid.SetColumn(slider, 1);
            bright.Children.Add(slider);
            Children.Add(bright);
            var foot = new Grid();
            foot.Children.Add(Ui.Row(sample, Ui.M(Ui.VCenter(code), 10, 0, 0, 0)));
            var ok = WPop.Btn("Aplicar", true, delegate { GlassPopup.CloseAll(); apply(Rgb); });
            ok.Margin = new Thickness(0); ok.HorizontalAlignment = HorizontalAlignment.Right; ok.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(ok);
            Children.Add(foot);
            Draw();
        }

        void Pick(Point p)
        {
            double x = p.X - D / 2, y = p.Y - D / 2;
            hue = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
            sat = Math.Min(1, Math.Sqrt(x * x + y * y) / (D / 2));
            Draw();
        }

        void Draw()
        {
            double a = hue * Math.PI / 180, r = sat * D / 2;
            knob.Margin = new Thickness(D / 2 + Math.Cos(a) * r - 9, D / 2 + Math.Sin(a) * r - 9, -20, -20);
            var b = Theme.B(Theme.C(Rgb));
            knob.Fill = b; sample.Background = b;
            shade.Opacity = (1 - val) * 0.85;
            code.Text = Theme.Hex(Rgb);
        }

        static BitmapSource Disc(int n)
        {
            var px = new byte[n * n * 4];
            double c = n / 2.0;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dx = x + 0.5 - c, dy = y + 0.5 - c, r = Math.Sqrt(dx * dx + dy * dy), alpha = Math.Max(0, Math.Min(1, c - r));   // borda suavizada
                    if (alpha <= 0) continue;
                    uint rgb = FromHsv((Math.Atan2(dy, dx) * 180 / Math.PI + 360) % 360, Math.Min(1, r / c), 1);
                    int i = (y * n + x) * 4;
                    px[i] = (byte)((rgb & 255) * alpha); px[i + 1] = (byte)((rgb >> 8 & 255) * alpha); px[i + 2] = (byte)((rgb >> 16) * alpha); px[i + 3] = (byte)(255 * alpha);
                }
            var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
            b.Freeze();
            return b;
        }

        public static uint FromHsv(double h, double s, double v)
        {
            Func<double, uint> f = k0 => { double k = (k0 + h / 60) % 6; return (uint)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); };
            return f(5) << 16 | f(3) << 8 | f(1);
        }

        public static void ToHsv(uint rgb, out double h, out double s, out double v)
        {
            double r = (rgb >> 16 & 255) / 255.0, g = (rgb >> 8 & 255) / 255.0, b = (rgb & 255) / 255.0;
            v = Math.Max(r, Math.Max(g, b));
            double d = v - Math.Min(r, Math.Min(g, b));
            s = v == 0 ? 0 : d / v;
            h = d == 0 ? 0 : v == r ? 60 * ((g - b) / d) : v == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
    }
}
