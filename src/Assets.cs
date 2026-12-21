using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Prisma
{
    // Identidade visual gerada em codigo: logo, icone do app e papel de parede (originais da Prisma Shell).
    public static class Assets
    {
        static DrawingImage logo, mark;

        // ------------------------------------------------------------ marca: cubo isometrico em tres tons
        // Face de cima em vidro claro, esquerda grafite, direita no acento violeta; arestas com reflexo.
        // Quadro 100x100. Os mesmos caminhos (sintaxe de path do SVG) geram o prisma-logo.svg.
        const string PTop = "M50,27 L72.5,40 L50,53 L27.5,40 Z";
        const string PLeft = "M27.5,40 L50,53 L50,79 L27.5,66 Z";
        const string PRight = "M72.5,40 L72.5,66 L50,79 L50,53 Z";
        const string PHull = "M50,27 L72.5,40 L72.5,66 L50,79 L27.5,66 L27.5,40 Z";
        const string PFront = "M27.5,40 L50,53 L72.5,40";
        const string PSpine = "M50,53 L50,79";

        static Geometry G(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }

        static LinearGradientBrush Lin(double x0, double y0, double x1, double y1, params object[] stops)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(x0, y0), EndPoint = new Point(x1, y1) };
            for (int i = 0; i + 1 < stops.Length; i += 2) b.GradientStops.Add(new GradientStop((Color)stops[i + 1], (double)stops[i]));
            b.Freeze();
            return b;
        }

        static void AddCube(DrawingGroup dg)
        {
            dg.Children.Add(new GeometryDrawing(Lin(0, 0, 0, 1, 0.0, Theme.C(0x5A556B), 1.0, Theme.C(0x1C1A24)), null, G(PLeft)));
            dg.Children.Add(new GeometryDrawing(Lin(1, 0, 0, 1, 0.0, Theme.C(Theme.AccentSoftRgb), 0.45, Theme.C(Theme.AccentRgb), 1.0, Theme.C(Theme.AccentDeepRgb)), null, G(PRight)));
            dg.Children.Add(new GeometryDrawing(Lin(0, 0, 1, 1, 0.0, Theme.C(0xFFFFFF), 1.0, Theme.C(0xC4BDD6)), null, G(PTop)));
            var hull = new Pen(Theme.B(0xFFFFFF, 40), 0.8) { LineJoin = PenLineJoin.Round };
            hull.Freeze();
            dg.Children.Add(new GeometryDrawing(null, hull, G(PHull)));
            var front = new Pen(Theme.B(0xFFFFFF, 235), 1.1) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            front.Freeze();
            dg.Children.Add(new GeometryDrawing(null, front, G(PFront)));
            var spine = new Pen(Lin(0, 0, 0, 1, 0.0, Theme.C(0xFFFFFF, 190), 1.0, Theme.C(0xFFFFFF, 20)), 0.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            spine.Freeze();
            dg.Children.Add(new GeometryDrawing(null, spine, G(PSpine)));
        }

        // so o cubo, sem fundo (cabecalhos, marcas grandes)
        public static DrawingImage Mark()
        {
            if (mark != null) return mark;
            var dg = new DrawingGroup();
            dg.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
            AddCube(dg);
            dg.Freeze();
            mark = new DrawingImage(dg);
            mark.Freeze();
            return mark;
        }

        // icone do app: cubo sobre um bloco de vidro grafite
        public static DrawingImage Logo()
        {
            if (logo != null) return logo;
            var dg = new DrawingGroup();
            var rect = new RectangleGeometry(new Rect(0, 0, 100, 100), 23, 23);
            dg.Children.Add(new GeometryDrawing(Lin(0, 0, 0, 1, 0.0, Theme.C(0x27242F), 1.0, Theme.C(0x0B0A0F)), null, rect));
            var glow = new RadialGradientBrush { Center = new Point(0.62, 0.66), GradientOrigin = new Point(0.62, 0.66), RadiusX = 0.42, RadiusY = 0.42 };
            glow.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentRgb, 105), 0));
            glow.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentRgb, 0), 1));
            dg.Children.Add(new GeometryDrawing(glow, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
            var shadow = new RadialGradientBrush(Theme.C(0x000000, 150), Theme.C(0x000000, 0));
            dg.Children.Add(new GeometryDrawing(shadow, null, new EllipseGeometry(new Point(50, 81.5), 25, 4.6)));
            AddCube(dg);
            dg.Children.Add(new GeometryDrawing(Lin(0, 0, 0, 1, 0.0, Theme.C(0xFFFFFF, 22), 0.5, Theme.C(0xFFFFFF, 0)), new Pen(Lin(0, 0, 1, 1, 0.0, Theme.C(0xFFFFFF, 90), 0.5, Theme.C(0xFFFFFF, 18), 1.0, Theme.C(0xFFFFFF, 50)), 1.2), rect));
            dg.ClipGeometry = rect;
            dg.Freeze();
            logo = new DrawingImage(dg);
            logo.Freeze();
            return logo;
        }

        public static string LogoSvg()
        {
            return "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\" width=\"512\" height=\"512\">\n" +
                "  <defs>\n" +
                "    <clipPath id=\"tile\"><rect width=\"100\" height=\"100\" rx=\"23\"/></clipPath>\n" +
                "    <linearGradient id=\"bg\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#27242F\"/><stop offset=\"1\" stop-color=\"#0B0A0F\"/></linearGradient>\n" +
                "    <radialGradient id=\"glow\" cx=\"0.62\" cy=\"0.66\" r=\"0.42\"><stop offset=\"0\" stop-color=\"" + Theme.Hex(Theme.AccentRgb) + "\" stop-opacity=\"0.41\"/><stop offset=\"1\" stop-color=\"" + Theme.Hex(Theme.AccentRgb) + "\" stop-opacity=\"0\"/></radialGradient>\n" +
                "    <radialGradient id=\"shadow\"><stop offset=\"0\" stop-color=\"#000\" stop-opacity=\"0.59\"/><stop offset=\"1\" stop-color=\"#000\" stop-opacity=\"0\"/></radialGradient>\n" +
                "    <linearGradient id=\"left\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#5A556B\"/><stop offset=\"1\" stop-color=\"#1C1A24\"/></linearGradient>\n" +
                "    <linearGradient id=\"right\" x1=\"1\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"" + Theme.Hex(Theme.AccentSoftRgb) + "\"/><stop offset=\"0.45\" stop-color=\"" + Theme.Hex(Theme.AccentRgb) + "\"/><stop offset=\"1\" stop-color=\"" + Theme.Hex(Theme.AccentDeepRgb) + "\"/></linearGradient>\n" +
                "    <linearGradient id=\"top\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"#FFFFFF\"/><stop offset=\"1\" stop-color=\"#C4BDD6\"/></linearGradient>\n" +
                "    <linearGradient id=\"spine\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#FFF\" stop-opacity=\"0.75\"/><stop offset=\"1\" stop-color=\"#FFF\" stop-opacity=\"0.08\"/></linearGradient>\n" +
                "    <linearGradient id=\"sheen\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#FFF\" stop-opacity=\"0.09\"/><stop offset=\"0.5\" stop-color=\"#FFF\" stop-opacity=\"0\"/></linearGradient>\n" +
                "    <linearGradient id=\"rim\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"#FFF\" stop-opacity=\"0.35\"/><stop offset=\"0.5\" stop-color=\"#FFF\" stop-opacity=\"0.07\"/><stop offset=\"1\" stop-color=\"#FFF\" stop-opacity=\"0.2\"/></linearGradient>\n" +
                "  </defs>\n" +
                "  <g clip-path=\"url(#tile)\">\n" +
                "    <rect width=\"100\" height=\"100\" fill=\"url(#bg)\"/>\n" +
                "    <rect width=\"100\" height=\"100\" fill=\"url(#glow)\"/>\n" +
                "    <ellipse cx=\"50\" cy=\"81.5\" rx=\"25\" ry=\"4.6\" fill=\"url(#shadow)\"/>\n" +
                "    <path d=\"" + PLeft + "\" fill=\"url(#left)\"/>\n" +
                "    <path d=\"" + PRight + "\" fill=\"url(#right)\"/>\n" +
                "    <path d=\"" + PTop + "\" fill=\"url(#top)\"/>\n" +
                "    <path d=\"" + PHull + "\" fill=\"none\" stroke=\"#FFF\" stroke-opacity=\"0.16\" stroke-width=\"0.8\" stroke-linejoin=\"round\"/>\n" +
                "    <path d=\"" + PFront + "\" fill=\"none\" stroke=\"#FFF\" stroke-opacity=\"0.92\" stroke-width=\"1.1\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>\n" +
                "    <path d=\"" + PSpine + "\" fill=\"none\" stroke=\"url(#spine)\" stroke-width=\"0.9\" stroke-linecap=\"round\"/>\n" +
                "    <rect width=\"100\" height=\"100\" rx=\"23\" fill=\"url(#sheen)\" stroke=\"url(#rim)\" stroke-width=\"1.2\"/>\n" +
                "  </g>\n" +
                "</svg>\n";
        }

        // indicador de agente: orbita (nucleo + satelite). Gira enquanto o agente trabalha.
        public static System.Windows.Controls.Grid Orbit(double size, Brush fill)
        {
            var g = new System.Windows.Controls.Grid { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(0) };
            double dot = Math.Max(3, size * 0.27), th = Math.Max(1, size * 0.085);
            g.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = fill, StrokeThickness = th, Opacity = 0.42, Margin = new Thickness(dot / 2 - th / 2) });
            g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = fill, Width = size * 0.3, Height = size * 0.3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = fill, Width = dot, Height = dot, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top });
            return g;
        }

        public static BitmapSource Render(ImageSource img, int size)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawImage(img, new Rect(0, 0, size, size));
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        static byte[] Png(BitmapSource b)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        public static void WriteIco(string path)
        {
            int[] sizes = { 256, 64, 48, 32, 24, 16 };
            var pngs = new List<byte[]>();
            foreach (var s in sizes) pngs.Add(Png(Render(Logo(), s)));
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }

        // ------------------------------------------------------------ papel de parede "Horizonte"
        public static void WriteWallpaper(string path, int W, int H, bool lockVariant)
        {
            var dv = new DrawingVisual();
            var rnd = new Random(lockVariant ? 11 : 42);
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Theme.C(0x0D0C11), Theme.C(0x050407), 90), null, new Rect(0, 0, W, H));
                Blob(dc, W * 0.5, H * -0.1, W * 0.7, Theme.C(0x2A2833, 120));
                Blob(dc, W * 0.76, H * 0.16, W * 0.46, Theme.C(Theme.AccentRgb, 44));
                Blob(dc, W * 0.16, H * 0.9, W * 0.6, Theme.C(0x1E1C26, 120));
                // poeira de estrelas: pontos pequenos e neutros, sem brilhos
                for (int i = 0; i < 260; i++)
                {
                    double x = rnd.NextDouble() * W, y = rnd.NextDouble() * H * 0.78;
                    double r = (0.5 + Math.Pow(rnd.NextDouble(), 3) * 1.4) * W / 3840.0 * 1.5;
                    byte a = (byte)(26 + rnd.Next(0, 120));
                    dc.DrawEllipse(Theme.B(0xECEAF2, a), null, new Point(x, y), r, r);
                }
                // horizonte: planeta escuro com borda iluminada no acento
                double R = W * 1.05, cx = W * 0.5, cy = H + R - H * 0.2;
                var planet = new RadialGradientBrush(Theme.C(0x0A0910), Theme.C(0x030206));
                planet.Center = new Point(0.5, 0.0); planet.GradientOrigin = new Point(0.5, 0.0); planet.RadiusX = 0.6; planet.RadiusY = 0.6;
                dc.DrawEllipse(planet, null, new Point(cx, cy), R, R);
                for (int i = 10; i >= 1; i--)
                {
                    var rimBrush = new RadialGradientBrush();
                    rimBrush.Center = new Point(0.5, 0); rimBrush.GradientOrigin = new Point(0.5, 0);
                    rimBrush.RadiusX = 0.45; rimBrush.RadiusY = 0.08;
                    rimBrush.GradientStops.Add(new GradientStop(Theme.C((uint)(i == 1 ? 0xE9E1FF : Theme.AccentLightRgb), (byte)(i == 1 ? 230 : 26)), 0));
                    rimBrush.GradientStops.Add(new GradientStop(Theme.C(Theme.AccentRgb, 0), 1));
                    dc.DrawEllipse(null, new Pen(rimBrush, i == 1 ? W / 1400.0 : W / 3840.0 * i * 7), new Point(cx, cy), R, R);
                }
                Blob(dc, cx, H * 0.8, W * 0.32, Theme.C(Theme.AccentRgb, 40));
            }
            Encode(path, W, H, dv);
        }

        // ------------------------------------------------------------ cubo isometrico para as cenas 3D
        static Point Iso(double cx, double cy, double s, double a, double b, double c)
        {
            // a = eixo direita, b = eixo esquerda, c = altura (unidades da aresta)
            const double k = 0.8660254;
            return new Point(cx + (a - b) * s * k, cy + (a + b) * s * 0.5 - c * s);
        }

        static Geometry Poly(params Point[] p)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(p[0], true, true);
                for (int i = 1; i < p.Length; i++) c.LineTo(p[i], true, true);
            }
            g.Freeze();
            return g;
        }

        // lum: 0..1 brilho das faces; acc: 0..1 quanto do violeta aparece na face direita
        static void Cube(DrawingContext dc, double cx, double cy, double s, double lum, double acc)
        {
            cy += s * 0.5; // (cx, cy) passa a ser o centro visual
            Point t = Iso(cx, cy, s, -0.5, -0.5, 1), ul = Iso(cx, cy, s, -0.5, 0.5, 1), ur = Iso(cx, cy, s, 0.5, -0.5, 1), c = Iso(cx, cy, s, 0.5, 0.5, 1);
            Point ll = Iso(cx, cy, s, -0.5, 0.5, 0), lr = Iso(cx, cy, s, 0.5, -0.5, 0), b = Iso(cx, cy, s, 0.5, 0.5, 0);
            Func<uint, double, Color> sh = delegate(uint rgb, double f)
            {
                return Color.FromRgb((byte)Math.Min(255, ((rgb >> 16) & 255) * f), (byte)Math.Min(255, ((rgb >> 8) & 255) * f), (byte)Math.Min(255, (rgb & 255) * f));
            };
            double L = 0.55 + lum * 0.9;
            dc.DrawGeometry(Lin(0, 0, 0, 1, 0.0, sh(0x34313E, L), 1.0, sh(0x111016, L)), null, Poly(ul, c, b, ll));
            Color rTop = Color.FromRgb((byte)(0x2A + (0x7C - 0x2A) * acc), (byte)(0x27 + (0x4D - 0x27) * acc), (byte)(0x33 + (0xFF - 0x33) * acc));
            dc.DrawGeometry(Lin(1, 0, 0, 1, 0.0, sh((uint)((rTop.R << 16) | (rTop.G << 8) | rTop.B), L), 1.0, sh(0x0E0B18, L)), null, Poly(c, ur, lr, b));
            dc.DrawGeometry(Lin(0, 0, 1, 1, 0.0, sh(0x5E5A6C, L), 1.0, sh(0x2A2833, L)), null, Poly(t, ur, c, ul));
            double w = Math.Max(1, s / 110.0);
            var hull = new Pen(Theme.B(0xFFFFFF, (byte)(18 + lum * 30)), w) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, hull, Poly(t, ur, lr, b, ll, ul));
            var edge = new Pen(Theme.B(0xFFFFFF, (byte)(60 + lum * 150)), w * 1.3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(edge, ul, c); dc.DrawLine(edge, c, ur);
            dc.DrawLine(new Pen(Lin(0, 0, 0, 1, 0.0, Theme.C(0xFFFFFF, (byte)(40 + lum * 120)), 1.0, Theme.C(0xFFFFFF, 6)), w), c, b);
            if (acc > 0.3) dc.DrawLine(new Pen(Lin(0, 0, 0, 1, 0.0, Theme.C(Theme.AccentSoftRgb, (byte)(120 * acc)), 1.0, Theme.C(Theme.AccentRgb, 0)), w * 1.2), ur, lr);
        }

        // ------------------------------------------------------------ variacoes: nebulosa, grafite, aurora (mesmo acento violeta)
        static void Stars(DrawingContext dc, Random rnd, int W, int H, int count, double maxY)
        {
            for (int i = 0; i < count; i++)
            {
                double x = rnd.NextDouble() * W, y = rnd.NextDouble() * H * maxY;
                double r = (0.5 + Math.Pow(rnd.NextDouble(), 3) * 1.8) * W / 3840.0 * 1.6;
                dc.DrawEllipse(Theme.B(0xF1EBFF, (byte)(30 + rnd.Next(0, 160))), null, new Point(x, y), r, r);
            }
        }

        public static void WriteVariant(string path, int W, int H, string variant)
        {
            var dv = new DrawingVisual();
            var rnd = new Random(variant.Length * 97 + 5);
            DrawingVisual far = null, near = null;
            using (var dc = dv.RenderOpen())
            {
                if (variant == "prism")
                {
                    // cena 3D: cubos de vidro grafite flutuando, luz violeta vindo de tras
                    dc.DrawRectangle(new LinearGradientBrush(Theme.C(0x111016), Theme.C(0x050407), 90), null, new Rect(0, 0, W, H));
                    Blob(dc, W * 0.45, H * -0.05, W * 0.75, Theme.C(0x2C2A35, 130));
                    Blob(dc, W * 0.66, H * 0.5, W * 0.34, Theme.C(Theme.AccentRgb, 64));
                    Blob(dc, W * 0.62, H * 0.62, W * 0.16, Theme.C(Theme.AccentSoftRgb, 30));
                    Blob(dc, W * 0.1, H * 1.0, W * 0.4, Theme.C(0x1E1C26, 140));
                    far = new DrawingVisual();
                    using (var fc = far.RenderOpen())
                    {
                        Cube(fc, W * 0.2, H * 0.3, H * 0.05, 0.25, 0.1);
                        Cube(fc, W * 0.47, H * 0.84, H * 0.06, 0.2, 0.2);
                        Cube(fc, W * 0.9, H * 0.78, H * 0.045, 0.2, 0.4);
                    }
                    far.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = H / 150.0, KernelType = System.Windows.Media.Effects.KernelType.Gaussian };
                    near = new DrawingVisual();
                    using (var nc = near.RenderOpen())
                    {
                        Blob(nc, W * 0.66, H * 0.73, H * 0.3, Theme.C(0x000000, 120));
                        Cube(nc, W * 0.66, H * 0.48, H * 0.22, 0.85, 1.0);
                        Cube(nc, W * 0.33, H * 0.66, H * 0.085, 0.55, 0.45);
                        Cube(nc, W * 0.83, H * 0.2, H * 0.05, 0.45, 0.7);
                    }
                }
                else if (variant == "graphite")
                {
                    dc.DrawRectangle(new LinearGradientBrush(Theme.C(0x16151B), Theme.C(0x08070B), 90), null, new Rect(0, 0, W, H));
                    Blob(dc, W * 0.08, H * 1.02, W * 0.55, Theme.C(Theme.AccentRgb, 40));
                    Blob(dc, W * 0.92, H * -0.05, W * 0.4, Theme.C(0x2A2833, 90));
                    Blob(dc, W * 0.5, H * 0.5, W * 0.18, Theme.C(Theme.AccentRgb, 22));
                    Cube(dc, W * 0.5, H * 0.47, H * 0.07, 0.6, 0.9);
                }
                else // aurora
                {
                    dc.DrawRectangle(new LinearGradientBrush(Theme.C(0x050409), Theme.C(0x0A0812), 90), null, new Rect(0, 0, W, H));
                    Stars(dc, rnd, W, H, 380, 0.7);
                    for (int band = 0; band < 3; band++)
                    {
                        double baseY = H * (0.34 + band * 0.12), amp = H * (0.07 + band * 0.025), freq = 1.6 + band * 0.7, ph = band * 1.9;
                        for (int k = 0; k < 70; k++)
                        {
                            var g = new StreamGeometry();
                            using (var c = g.Open())
                            {
                                double off = k * H * 0.0042;
                                c.BeginFigure(new Point(-20, baseY + Math.Sin(ph) * amp - off), false, false);
                                for (double x = 0; x <= W + 40; x += W / 160.0)
                                    c.LineTo(new Point(x, baseY + Math.Sin(x / W * Math.PI * freq + ph) * amp + Math.Sin(x / W * 11 + band) * amp * 0.12 - off), true, true);
                            }
                            g.Freeze();
                            double f = k / 70.0;
                            uint col = f < 0.3 ? Theme.AccentSoftRgb : f < 0.7 ? Theme.AccentLightRgb : Theme.AccentRgb;
                            byte a = (byte)Math.Max(3, (band == 1 ? 22 : 15) * (1 - f));
                            dc.DrawGeometry(null, new Pen(Theme.B(col, a), W / 260.0), g);
                        }
                    }
                    Blob(dc, W * 0.5, H * 1.05, W * 0.6, Theme.C(0x1E1C26, 110));
                }
            }
            if (far != null) Encode(path, W, H, dv, far, near);
            else Encode(path, W, H, dv);
        }

        static void Encode(string path, int W, int H, params Visual[] layers)
        {
            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            foreach (var v in layers) rtb.Render(v);
            int stride = W * 4;
            var px = new byte[stride * H];
            rtb.CopyPixels(px, stride, 0);
            var nr = new Random(3);
            for (int i = 0; i < px.Length; i += 4)
            {
                int n = nr.Next(-3, 4);
                for (int c = 0; c < 3; c++) { int v = px[i + c] + n; px[i + c] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
                px[i + 3] = 255;
            }
            var outBmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, stride);
            using (var fs = File.Create(path))
            {
                BitmapEncoder enc = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 93 } : new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(outBmp));
                enc.Save(fs);
            }
        }

        static void Blob(DrawingContext dc, double x, double y, double r, Color c)
        {
            var b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(c, 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(c.A * 0.35), c.R, c.G, c.B), 0.45));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
            dc.DrawEllipse(b, null, new Point(x, y), r, r);
        }

        // ------------------------------------------------------------ icones de sistema (lixeira)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHSTOCKICONINFO { public uint cbSize; public IntPtr hIcon; public int iSysImageIndex; public int iIcon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPath; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetStockIconInfo(uint siid, uint flags, ref SHSTOCKICONINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHDefExtractIcon(string file, int index, uint flags, out IntPtr large, out IntPtr small, uint size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        static readonly Dictionary<uint, ImageSource> stock = new Dictionary<uint, ImageSource>();

        public static ImageSource Trash(bool full) { return Stock(full ? 32u : 31u); }

        public static ImageSource Stock(uint siid)
        {
            ImageSource hit;
            if (stock.TryGetValue(siid, out hit)) return hit;
            try
            {
                var info = new SHSTOCKICONINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(SHSTOCKICONINFO));
                if (SHGetStockIconInfo(siid, 0, ref info) == 0)
                {
                    IntPtr large, small;
                    if (SHDefExtractIcon(info.szPath, info.iIcon, 0, out large, out small, (16u << 16) | 256u) == 0 && large != IntPtr.Zero)
                    {
                        var bs = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        bs.Freeze();
                        DestroyIcon(large);
                        if (small != IntPtr.Zero) DestroyIcon(small);
                        stock[siid] = bs;
                        return bs;
                    }
                }
            }
            catch (Exception ex) { Log.Write("stock icon: " + ex.Message); }
            return null;
        }

        public static void RenderAll(string dir)
        {
            Directory.CreateDirectory(dir);
            WriteIco(Path.Combine(dir, "prisma.ico"));
            using (var fs = File.Create(Path.Combine(dir, "prisma-logo.png")))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(Render(Logo(), 512)));
                enc.Save(fs);
            }
            File.WriteAllText(Path.Combine(dir, "prisma-logo.svg"), LogoSvg(), new System.Text.UTF8Encoding(false));
            WriteWallpaper(Path.Combine(dir, "prisma-dark.jpg"), 3840, 2160, false);
            WriteWallpaper(Path.Combine(dir, "prisma-lock.jpg"), 3840, 2160, true);
            WriteVariant(Path.Combine(dir, "prisma-prism.jpg"), 3840, 2160, "prism");
            WriteVariant(Path.Combine(dir, "prisma-graphite.jpg"), 3840, 2160, "graphite");
            WriteVariant(Path.Combine(dir, "prisma-aurora.jpg"), 3840, 2160, "aurora");
        }
    }
}
