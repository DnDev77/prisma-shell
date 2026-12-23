using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Prisma
{
    // Vidro de verdade: uma janelinha sem cliques, logo abaixo de outra janela, que desfoca o que estiver
    // atras dela (pagina, app ou area de trabalho) pelo DWM. Cantos arredondados pela regiao da janela.
    // Nao usa AllowsTransparency: em janela "layered" o DWM ignora a regiao e o desfoque sai quadrado.
    public class Backdrop : Window
    {
        [StructLayout(LayoutKind.Sequential)]
        struct AccentPolicy { public int AccentState, AccentFlags; public uint GradientColor; public int AnimationId; }

        [StructLayout(LayoutKind.Sequential)]
        struct CompositionData { public int Attribute; public IntPtr Data; public int SizeOfData; }

        [StructLayout(LayoutKind.Sequential)]
        struct Margins { public int Left, Right, Top, Bottom; }

        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref CompositionData d);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
        [StructLayout(LayoutKind.Sequential)]
        struct BlurBehind { public int Flags; public bool Enable; public IntPtr Region; public bool TransitionOnMaximized; }
        [DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(IntPtr h, ref BlurBehind b);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);

        const int WCA_ACCENT_POLICY = 19, ACCENT_ENABLE_BLURBEHIND = 3;
        const uint SWP_NOACTIVATE = 0x0010, SWP_NOOWNERZORDER = 0x0200;

        IntPtr hwnd;
        int lastW = -1, lastH = -1, lastR = -1;
        public bool Ok { get; private set; }

        public Backdrop()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = false;
            Width = 1; Height = 1; Left = -32000; Top = -32000;
            Title = "Prisma Backdrop";
            SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
                WindowTracker.Own.Add(hwnd);
                try
                {
                    var src = HwndSource.FromHwnd(hwnd);
                    src.CompositionTarget.BackgroundColor = Colors.Transparent;
                    var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                    DwmExtendFrameIntoClientArea(hwnd, ref m);
                    Ok = Blur(hwnd);
                }
                catch (Exception ex) { Log.Write("vidro real: " + ex.Message); Ok = false; }
                if (!Ok) Log.Write("vidro real indisponivel: usando o wallpaper");
            };
        }

        static bool Blur(IntPtr h)
        {
            var accent = new AccentPolicy { AccentState = ACCENT_ENABLE_BLURBEHIND };
            int size = Marshal.SizeOf(accent);
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, p, false);
                var d = new CompositionData { Attribute = WCA_ACCENT_POLICY, Data = p, SizeOfData = size };
                return SetWindowCompositionAttribute(h, ref d) != 0;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // posicao em pixels de tela; fica logo abaixo de 'above' na ordem das janelas
        public void Place(IntPtr above, int x, int y, int w, int h, int radius) { Place(above, x, y, w, h, radius, true); }

        int lastX = int.MinValue, lastY;

        // force = false: nao chama o SetWindowPos se nada mudou (o Dock chama isto a cada quadro da ampliacao);
        // o tick de 1 s usa force = true para reafirmar a ordem das janelas
        public void Place(IntPtr above, int x, int y, int w, int h, int radius, bool force)
        {
            if (hwnd == IntPtr.Zero || w <= 0 || h <= 0) return;
            if (!force && x == lastX && y == lastY && w == lastW && h == lastH && radius == lastR) return;
            lastX = x; lastY = y;
            Native.SetWindowPos(hwnd, above == IntPtr.Zero ? new IntPtr(-1) : above, x, y, w, h, SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            if (w != lastW || h != lastH || radius != lastR)
            {
                lastW = w; lastH = h; lastR = radius;
                IntPtr rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, radius * 2, radius * 2);
                if (SetWindowRgn(hwnd, rgn, true) == 0) DeleteObject(rgn);
                // limita o desfoque do DWM ao mesmo formato (o accent sozinho ignora a regiao da janela)
                IntPtr blur = CreateRoundRectRgn(0, 0, w + 1, h + 1, radius * 2, radius * 2);
                var bb = new BlurBehind { Flags = 1 | 2, Enable = true, Region = blur };
                DwmEnableBlurBehindWindow(hwnd, ref bb);
                DeleteObject(blur);
            }
        }

        // --test-glass <pasta>: mostra um vidro por meio segundo e grava a tela antes e depois (sem foco)
        public static string SelfTest(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            int x = 160, y = 180, w = 420, h = 84, r = 30;
            Action<string> grab = delegate(string file)
            {
                using (var bmp = new System.Drawing.Bitmap(w + 40, h + 40))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(x - 20, y - 20, 0, 0, bmp.Size);
                    bmp.Save(System.IO.Path.Combine(dir, file), System.Drawing.Imaging.ImageFormat.Png);
                }
            };
            grab("antes.png");
            var b = new Backdrop();
            b.Show();
            b.Place(IntPtr.Zero, x, y, w, h, r);
            var frame = new System.Windows.Threading.DispatcherFrame();
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            t.Tick += delegate { t.Stop(); frame.Continue = false; };
            t.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            grab("depois.png");
            bool ok = b.Ok;
            b.Close();
            return ok ? "ok" : "accent falhou";
        }
    }
}
