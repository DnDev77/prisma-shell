using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WColor = System.Windows.Media.Color;
using WBrush = System.Windows.Media.Brush;
using WLinear = System.Windows.Media.LinearGradientBrush;
using D2 = System.Drawing.Drawing2D;

namespace Prisma
{
    // Glassmorphism sem depender de APIs do DWM: o fundo e uma copia desfocada + saturada do que esta atras
    // (papel de parede para o Dock, snapshot da tela para busca/ilha/popups). Assim os cantos ficam
    // perfeitamente arredondados e funciona igual no Windows 10 e 11.
    public static class Glass
    {
        static ImageSource noise;

        public static BitmapSource Snapshot(int x, int y, int w, int h)
        {
            try
            {
                if (w < 4 || h < 4) return null;
                using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h), CopyPixelOperation.SourceCopy);
                    return Process(bmp, 10, 1.45);
                }
            }
            catch (Exception ex) { Log.Write("snapshot: " + ex.Message); return null; }
        }

        // Mesma captura, devolvendo tambem a imagem nitida (fundo da Home em tela cheia, que e uma janela opaca).
        public static BitmapSource Snapshot(int x, int y, int w, int h, out BitmapSource sharp)
        {
            sharp = null;
            try
            {
                if (w < 4 || h < 4) return null;
                using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h), CopyPixelOperation.SourceCopy);
                    var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    try { sharp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * h, data.Stride); sharp.Freeze(); }
                    finally { bmp.UnlockBits(data); }
                    return Process(bmp, 10, 1.45);
                }
            }
            catch (Exception ex) { Log.Write("snapshot: " + ex.Message); return null; }
        }

        // Imagem de arquivo cobrindo w x h (como "Preencher"), já desfocada. Usada nas capturas públicas.
        public static BitmapSource FromFile(string path, int w, int h)
        {
            try
            {
                if (path == null || !File.Exists(path) || w < 4 || h < 4) return null;
                using (var img = Image.FromFile(path))
                using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    double sc = Math.Max((double)w / img.Width, (double)h / img.Height);
                    int dw = (int)Math.Ceiling(img.Width * sc), dh = (int)Math.Ceiling(img.Height * sc);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = D2.InterpolationMode.HighQualityBilinear;
                        g.DrawImage(img, (w - dw) / 2, (h - dh) / 2, dw, dh);
                    }
                    return Process(bmp, 10, 1.45);
                }
            }
            catch (Exception ex) { Log.Write("fundo: " + ex.Message); return null; }
        }

        public static string WallpaperPath()
        {
            var sb = new StringBuilder(520);
            if (Native.SystemParametersInfoStr(Native.SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0)) return sb.ToString();
            return null;
        }

        // Papel de parede renderizado como a area de trabalho desenha (Preencher/Ajustar/Esticar/Centro), ja desfocado.
        public static BitmapSource Wallpaper(int screenW, int screenH)
        {
            const int f = 8;
            int sw = Math.Max(8, screenW / f), sh = Math.Max(8, screenH / f);
            try
            {
                using (var canvas = new Bitmap(sw, sh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(canvas))
                    {
                        g.InterpolationMode = D2.InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = D2.PixelOffsetMode.HighQuality;
                        g.Clear(DesktopColor());
                        string p = WallpaperPath();
                        if (!string.IsNullOrEmpty(p) && File.Exists(p))
                        {
                            using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            using (var img = System.Drawing.Image.FromStream(fs))
                            {
                                string style = "10", tile = "0";
                                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                                {
                                    if (k != null) { style = (k.GetValue("WallpaperStyle") ?? "10").ToString(); tile = (k.GetValue("TileWallpaper") ?? "0").ToString(); }
                                }
                                double iw = img.Width, ih = img.Height;
                                RectangleF dst;
                                if (style == "2") dst = new RectangleF(0, 0, sw, sh);
                                else if (style == "6")
                                {
                                    double s = Math.Min(sw / iw, sh / ih);
                                    dst = new RectangleF((float)((sw - iw * s) / 2), (float)((sh - ih * s) / 2), (float)(iw * s), (float)(ih * s));
                                }
                                else if (style == "0" && tile != "1")
                                {
                                    double s = 1.0 / f;
                                    dst = new RectangleF((float)((sw - iw * s) / 2), (float)((sh - ih * s) / 2), (float)(iw * s), (float)(ih * s));
                                }
                                else
                                {
                                    double s = Math.Max(sw / iw, sh / ih);
                                    dst = new RectangleF((float)((sw - iw * s) / 2), (float)((sh - ih * s) / 2), (float)(iw * s), (float)(ih * s));
                                }
                                g.DrawImage(img, dst);
                            }
                        }
                    }
                    return Process(canvas, 1, 1.35);
                }
            }
            catch (Exception ex)
            {
                Log.Write("wallpaper: " + ex.Message);
                return null;
            }
        }

        static System.Drawing.Color DesktopColor()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors"))
                {
                    var v = k == null ? null : k.GetValue("Background") as string;
                    if (v != null)
                    {
                        var p = v.Split(' ');
                        if (p.Length == 3) return System.Drawing.Color.FromArgb(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]));
                    }
                }
            }
            catch { }
            return System.Drawing.Color.FromArgb(10, 9, 14);
        }

        static BitmapSource Process(Bitmap src, int factor, double saturation)
        {
            int sw = Math.Max(4, src.Width / factor), sh = Math.Max(4, src.Height / factor);
            using (var small = new Bitmap(sw, sh, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = D2.InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = D2.PixelOffsetMode.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, sw, sh));
                }
                var data = small.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                int stride = data.Stride;
                var px = new byte[stride * sh];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                small.UnlockBits(data);
                int r = Math.Max(1, Math.Min(sw, sh) / 24);
                for (int i = 0; i < 3; i++) BoxBlur(px, sw, sh, stride, r);
                Saturate(px, saturation);
                var bs = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, px, stride);
                bs.Freeze();
                return bs;
            }
        }

        static void BoxBlur(byte[] px, int w, int h, int stride, int r)
        {
            var tmp = new byte[px.Length];
            int win = r * 2 + 1;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride;
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int k = -r; k <= r; k++) sum += px[row + Clamp(k, w) * 4 + c];
                    for (int x = 0; x < w; x++)
                    {
                        tmp[row + x * 4 + c] = (byte)(sum / win);
                        sum += px[row + Clamp(x + r + 1, w) * 4 + c] - px[row + Clamp(x - r, w) * 4 + c];
                    }
                }
                for (int x = 0; x < w; x++) tmp[row + x * 4 + 3] = 255;
            }
            for (int x = 0; x < w; x++)
            {
                for (int c = 0; c < 3; c++)
                {
                    int sum = 0;
                    for (int k = -r; k <= r; k++) sum += tmp[Clamp(k, h) * stride + x * 4 + c];
                    for (int y = 0; y < h; y++)
                    {
                        px[y * stride + x * 4 + c] = (byte)(sum / win);
                        sum += tmp[Clamp(y + r + 1, h) * stride + x * 4 + c] - tmp[Clamp(y - r, h) * stride + x * 4 + c];
                    }
                }
            }
        }

        static int Clamp(int v, int n) { return v < 0 ? 0 : (v >= n ? n - 1 : v); }

        static void Saturate(byte[] px, double s)
        {
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i], g = px[i + 1], r = px[i + 2];
                double gray = 0.299 * r + 0.587 * g + 0.114 * b;
                px[i] = Byte(gray + (b - gray) * s);
                px[i + 1] = Byte(gray + (g - gray) * s);
                px[i + 2] = Byte(gray + (r - gray) * s);
            }
        }

        static byte Byte(double v) { return (byte)(v < 0 ? 0 : (v > 255 ? 255 : v)); }

        // Granulado sutil que da o acabamento "fosco" do vidro.
        public static ImageSource Noise()
        {
            if (noise != null) return noise;
            const int n = 128;
            var rnd = new Random(7);
            var px = new byte[n * n * 4];
            for (int i = 0; i < px.Length; i += 4)
            {
                byte v = (byte)rnd.Next(0, 256);
                px[i] = v; px[i + 1] = v; px[i + 2] = v; px[i + 3] = (byte)rnd.Next(0, 18);
            }
            var bs = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
            bs.Freeze();
            noise = bs;
            return noise;
        }

        public static WBrush NoiseBrush()
        {
            var b = new ImageBrush(Noise());
            b.TileMode = TileMode.Tile;
            b.ViewportUnits = BrushMappingMode.Absolute;
            b.Viewport = new System.Windows.Rect(0, 0, 128, 128);
            b.Freeze();
            return b;
        }

        // ------------------------------------------------------------ Liquid Glass
        // Toque do "Liquid Glass": luz especular que corre pela borda (forte no canto superior esquerdo e volta
        // no inferior direito), uma segunda borda interna que da espessura ao vidro e um brilho suave nas bordas,
        // como luz refratada. Tudo em branco translucido: o unico acento continua sendo o violeta.

        static WLinear Diag(params double[] stops)
        {
            var g = new WLinear { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
            for (int i = 0; i + 1 < stops.Length; i += 2) g.GradientStops.Add(new GradientStop(WColor.FromArgb((byte)stops[i + 1], 255, 255, 255), stops[i]));
            g.Freeze();
            return g;
        }

        static WLinear Vert(params double[] stops)
        {
            var g = new WLinear { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(0, 1) };
            for (int i = 0; i + 1 < stops.Length; i += 2) g.GradientStops.Add(new GradientStop(WColor.FromArgb((byte)stops[i + 1], 255, 255, 255), stops[i]));
            g.Freeze();
            return g;
        }

        public static WBrush Sheen() { return Vert(0, 30, 0.28, 9, 0.55, 0, 1, 0); }

        // borda externa especular
        public static WBrush Rim() { return Diag(0, 150, 0.2, 52, 0.48, 14, 0.78, 30, 1, 105); }

        // borda interna (1 px para dentro): a "espessura" do vidro
        public static WBrush InnerRim() { return Vert(0, 46, 0.16, 10, 0.6, 0, 0.9, 6, 1, 28); }

        // borda de selecao no acento, com o mesmo reflexo
        public static WBrush AccentRim()
        {
            var g = new WLinear { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
            g.GradientStops.Add(new GradientStop(WColor.FromArgb(230, 0xD4, 0xC6, 0xFF), 0));
            g.GradientStops.Add(new GradientStop(WColor.FromArgb(90, 0x9D, 0x6B, 0xFF), 0.4));
            g.GradientStops.Add(new GradientStop(WColor.FromArgb(70, 0x9D, 0x6B, 0xFF), 0.7));
            g.GradientStops.Add(new GradientStop(WColor.FromArgb(170, 0xC9, 0xB8, 0xFF), 1));
            g.Freeze();
            return g;
        }

        // Camadas por cima do vidro (nao capturam o mouse). glow = brilho difuso nas bordas + reflexo no canto;
        // desligado em superficies pequenas ou que mudam de tamanho a cada quadro.
        public static System.Windows.Controls.Grid Liquid(double radius, bool glow = true)
        {
            var g = new System.Windows.Controls.Grid { IsHitTestVisible = false };
            if (glow)
            {
                var host = new System.Windows.Controls.Grid();
                host.SizeChanged += delegate(object s, System.Windows.SizeChangedEventArgs e)
                {
                    host.Clip = new RectangleGeometry(new System.Windows.Rect(0, 0, e.NewSize.Width, e.NewSize.Height), radius, radius);
                };
                host.Children.Add(new System.Windows.Controls.Border
                {
                    CornerRadius = new System.Windows.CornerRadius(radius + 2),
                    BorderThickness = new System.Windows.Thickness(10),
                    BorderBrush = Diag(0, 34, 0.3, 10, 0.65, 6, 1, 26),
                    Margin = new System.Windows.Thickness(-3),
                    Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 12, KernelType = System.Windows.Media.Effects.KernelType.Gaussian }
                });
                var spec = new RadialGradientBrush { Center = new System.Windows.Point(0.14, -0.05), GradientOrigin = new System.Windows.Point(0.14, -0.05), RadiusX = 0.5, RadiusY = 0.75 };
                spec.GradientStops.Add(new GradientStop(WColor.FromArgb(30, 255, 255, 255), 0));
                spec.GradientStops.Add(new GradientStop(WColor.FromArgb(0, 255, 255, 255), 1));
                spec.Freeze();
                host.Children.Add(new System.Windows.Controls.Border { Background = spec });
                g.Children.Add(host);
            }
            g.Children.Add(new System.Windows.Controls.Border { CornerRadius = new System.Windows.CornerRadius(Math.Max(0, radius - 1)), Margin = new System.Windows.Thickness(1), BorderThickness = new System.Windows.Thickness(1), BorderBrush = InnerRim() });
            g.Children.Add(new System.Windows.Controls.Border { CornerRadius = new System.Windows.CornerRadius(radius), BorderThickness = new System.Windows.Thickness(1.1), BorderBrush = Rim() });
            return g;
        }
    }
}
