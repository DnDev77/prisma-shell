using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Prisma
{
    // Paleta Prisma Shell: grafite quase preto + um unico acento (violeta por padrao, trocavel). Nada de paletas misturadas.
    public static class Theme
    {
        // cores de destaque prontas (uma por vez, nunca misturadas)
        public static readonly string[][] AccentPresets =
        {
            new[] { "Violeta", "7C4DFF" }, new[] { "Azul", "3D7BFF" }, new[] { "Ciano", "1FB6C9" }, new[] { "Verde", "2FBF71" },
            new[] { "Âmbar", "F5A524" }, new[] { "Laranja", "FF6A3D" }, new[] { "Rosa", "FF4D8D" }, new[] { "Grafite", "C9C4D6" }
        };
        public const uint DefaultAccent = 0x7C4DFF;
        public static uint AccentRgb, AccentLightRgb, AccentSoftRgb, AccentDeepRgb, AccentInkRgb;
        public static Color Accent, AccentLight, AccentSoft;

        static Theme() { SetAccent(DefaultAccent); }

        // define o acento e deriva as variacoes (clara, suave, funda) misturando com branco/preto
        public static void SetAccent(uint rgb)
        {
            rgb &= 0xFFFFFF;
            AccentRgb = rgb;
            if (rgb == DefaultAccent) { AccentLightRgb = 0x9D6BFF; AccentSoftRgb = 0xB69CFF; AccentDeepRgb = 0x3A1D9E; AccentInkRgb = 0x2A2142; }
            else
            {
                AccentLightRgb = Mix(rgb, 0xFFFFFF, 0.22);
                AccentSoftRgb = Mix(rgb, 0xFFFFFF, 0.45);
                AccentDeepRgb = Mix(rgb, 0x000000, 0.53);
                AccentInkRgb = Mix(rgb, 0x0E0D14, 0.78);
            }
            Accent = C(AccentRgb); AccentLight = C(AccentLightRgb); AccentSoft = C(AccentSoftRgb);
            if (AccentBrush != null) { AccentBrush = B(Accent); AccentLightBrush = B(AccentLight); }
        }

        public static uint Mix(uint a, uint b, double t)
        {
            Func<int, int> ch = delegate(int shift)
            {
                int x = (int)((a >> shift) & 0xFF), y = (int)((b >> shift) & 0xFF);
                return (int)Math.Round(x + (y - x) * t);
            };
            return (uint)((ch(16) << 16) | (ch(8) << 8) | ch(0));
        }

        public static uint ParseHex(string s, uint fallback)
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            s = s.Trim().TrimStart('#');
            uint v;
            if (s.Length == 6 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out v)) return v;
            return fallback;
        }

        public static string Hex(uint rgb) { return "#" + (rgb & 0xFFFFFF).ToString("X6"); }
        public static readonly Color Ink = C(0x060509);
        public static readonly Color Panel = C(0x0E0D14);
        public static readonly Color Text = C(0xFFFFFF);
        public static readonly Color Sub = C(0xA19DAE);
        public static readonly Color Weak = C(0x76718A);
        public static readonly Color Danger = C(0xF0566A);

        public static Brush AccentBrush, AccentLightBrush, TextBrush, SubBrush, WeakBrush, HairBrush, CardBrush, CardHoverBrush, SelBrush;
        public static FontFamily Font, FontDisplay, Icons;
        public static string FontsDir;
        public static string FontsOverride; // instalador: fontes extraidas do proprio EXE

        public static Color C(uint rgb) { return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }
        public static Color C(uint rgb, byte a) { return Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }
        public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static SolidColorBrush B(uint rgb, byte a) { return B(C(rgb, a)); }

        public static void Init()
        {
            AccentBrush = B(Accent);
            AccentLightBrush = B(AccentLight);
            TextBrush = B(Text);
            SubBrush = B(Sub);
            WeakBrush = B(Weak);
            HairBrush = B(0xFFFFFF, 26);
            CardBrush = B(0xFFFFFF, 14);
            CardHoverBrush = B(0xFFFFFF, 24);
            SelBrush = B(0xFFFFFF, 20);

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            FontsDir = FontsOverride ?? System.IO.Path.Combine(baseDir, "fonts");
            if (Directory.Exists(FontsDir))
            {
                var uri = new Uri(FontsDir.TrimEnd('\\') + "\\");
                Font = new FontFamily(uri, "./#Inter, Segoe UI");
                FontDisplay = new FontFamily(uri, "./#Inter Display, ./#Inter, Segoe UI");
            }
            else
            {
                Font = new FontFamily("Inter, Segoe UI Variable Text, Segoe UI");
                FontDisplay = new FontFamily("Inter Display, Inter, Segoe UI Variable Display, Segoe UI");
            }
            Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

            Application.Current.Resources.MergedDictionaries.Add(Styles());
        }

        static ResourceDictionary Styles()
        {
            string xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='8'/>
    <Setter Property='MinWidth' Value='8'/>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Grid Background='Transparent'>
            <Track x:Name='PART_Track' IsDirectionReversed='True'>
              <Track.Thumb>
                <Thumb>
                  <Thumb.Template>
                    <ControlTemplate TargetType='Thumb'>
                      <Border CornerRadius='3' Margin='2,0,2,0' Background='#33FFFFFF'/>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ContextMenu' x:Key='PrismaMenu'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='SnapsToDevicePixels' Value='True'/>
    <Setter Property='HasDropShadow' Value='False'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Margin='14' CornerRadius='12' Background='#F2141219' BorderBrush='#2EFFFFFF' BorderThickness='1' Padding='5'>
            <Border.Effect><DropShadowEffect BlurRadius='26' ShadowDepth='8' Direction='270' Opacity='0.5' Color='Black'/></Border.Effect>
            <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Cycle'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='MenuItem'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Foreground' Value='White'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='Bd' CornerRadius='7' Padding='11,7,11,8' Background='Transparent'>
            <ContentPresenter ContentSource='Header' RecognizesAccessKey='False'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'>
              <Setter TargetName='Bd' Property='Background' Value='" + Hex(AccentRgb) + @"'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Margin='10,4,10,4' Background='#22FFFFFF'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='Separator'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'>
          <Border Height='1' Margin='10,4,10,4' Background='#22FFFFFF'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='TextBox' x:Key='Bare'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Foreground' Value='White'/>
    <Setter Property='CaretBrush' Value='" + Hex(AccentLightRgb) + @"'/>
    <Setter Property='SelectionBrush' Value='" + Hex(AccentRgb) + @"'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }
    }

    // Helpers para montar UI em codigo (sem XAML compilado).
    public static class Ui
    {
        public static TextBlock Text(string s, double size, Brush fg, FontWeight weight)
        {
            var t = new TextBlock();
            t.Text = s;
            t.FontSize = size;
            t.Foreground = fg;
            t.FontWeight = weight;
            t.FontFamily = Theme.Font;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            TextOptions.SetTextFormattingMode(t, TextFormattingMode.Ideal);
            return t;
        }

        public static TextBlock Display(string s, double size, Brush fg, FontWeight weight)
        {
            var t = Text(s, size, fg, weight);
            t.FontFamily = Theme.FontDisplay;
            return t;
        }

        // rotulo editorial: caixa alta, negrito, letras espacadas (sem tracos decorativos)
        public static TextBlock Caps(string s, double size, Brush fg)
        {
            var up = s.ToUpper(new System.Globalization.CultureInfo("pt-BR"));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < up.Length; i++) { if (i > 0) sb.Append('\u200A'); sb.Append(up[i]); }
            return Text(sb.ToString(), size, fg, FontWeights.Bold);
        }

        public static TextBlock Glyph(string g, double size, Brush fg)
        {
            var t = new TextBlock();
            t.Text = g;
            t.FontFamily = Theme.Icons;
            t.FontSize = size;
            t.Foreground = fg;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        public static Border Round(double radius, Brush bg)
        {
            var b = new Border();
            b.CornerRadius = new CornerRadius(radius);
            b.Background = bg;
            return b;
        }

        public static Border Card(double radius)
        {
            var b = Round(radius, Theme.CardBrush);
            b.BorderBrush = Theme.HairBrush;
            b.BorderThickness = new Thickness(1);
            return b;
        }

        // Botao "pilula" minimalista com hover.
        public static Border Button(UIElement content, double radius, Brush bg, Brush hover, Action onClick)
        {
            var b = Round(radius, bg);
            b.Child = content;
            b.Cursor = System.Windows.Input.Cursors.Hand;
            b.MouseEnter += delegate { b.Background = hover; };
            b.MouseLeave += delegate { b.Background = bg; };
            b.MouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; if (onClick != null) onClick(); };
            return b;
        }

        public static StackPanel Row(params UIElement[] kids)
        {
            var p = new StackPanel();
            p.Orientation = Orientation.Horizontal;
            foreach (var k in kids) p.Children.Add(k);
            return p;
        }

        public static StackPanel Col(params UIElement[] kids)
        {
            var p = new StackPanel();
            foreach (var k in kids) p.Children.Add(k);
            return p;
        }

        public static T M<T>(T e, double l, double t, double r, double b) where T : FrameworkElement
        {
            e.Margin = new Thickness(l, t, r, b);
            return e;
        }

        public static T VCenter<T>(T e) where T : FrameworkElement { e.VerticalAlignment = VerticalAlignment.Center; return e; }

        public static void Fade(UIElement e, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            e.BeginAnimation(UIElement.OpacityProperty, a);
        }

        public static DoubleAnimation Anim(double to, int ms, IEasingFunction ease)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.EasingFunction = ease;
            return a;
        }

        public static IEasingFunction EaseOut { get { return new CubicEase { EasingMode = EasingMode.EaseOut }; } }
        public static IEasingFunction Spring { get { return new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }; } }

        public static DropShadowEffect Shadow(double blur, double depth, double opacity)
        {
            var d = new DropShadowEffect();
            d.BlurRadius = blur;
            d.ShadowDepth = depth;
            d.Direction = 270;
            d.Opacity = opacity;
            d.Color = Colors.Black;
            d.RenderingBias = RenderingBias.Performance;
            return d;
        }

        // Interruptor estilo iOS no acento unico.
        public static Border Toggle(bool initial, Action<bool> changed)
        {
            bool on = initial;
            var track = Round(11, on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 40));
            track.Width = 40; track.Height = 22;
            track.Cursor = System.Windows.Input.Cursors.Hand;
            var knob = new Ellipse();
            knob.Width = 18; knob.Height = 18; knob.Fill = Brushes.White;
            knob.HorizontalAlignment = HorizontalAlignment.Left;
            var tt = new TranslateTransform(on ? 20 : 2, 0);
            knob.RenderTransform = tt;
            track.Child = knob;
            track.MouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
            {
                e.Handled = true;
                on = !on;
                track.Background = on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 40);
                tt.BeginAnimation(TranslateTransform.XProperty, Anim(on ? 20 : 2, 160, EaseOut));
                if (changed != null) changed(on);
            };
            return track;
        }

        // Retangulo com cantos inferiores arredondados e "orelhas" concavas no topo (formato de notch).
        public static Geometry NotchGeometry(double w, double h, double r, double ear)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, 0), true, true);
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
    }
}
