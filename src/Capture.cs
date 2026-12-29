using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Prisma
{
    // Captura de tela (inteira ou area) e gravacao em MP4. Botoes na aba Bandeja da Ilha e acoes na busca.
    public static class Capture
    {
        static bool busy;

        static string Folder(Environment.SpecialFolder root)
        {
            string d = Path.Combine(Environment.GetFolderPath(root), "Prisma");
            Directory.CreateDirectory(d);
            return d;
        }

        static string NewFile(Environment.SpecialFolder root, string name, string ext)
        {
            string f = Path.Combine(Folder(root), name + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss")), path = f + ext;
            for (int i = 2; File.Exists(path); i++) path = f + " (" + i + ")" + ext;
            return path;
        }

        static RECT CursorMonitor()
        {
            POINT p;
            Native.GetCursorPos(out p);
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            Native.GetMonitorInfo(Native.MonitorFromPoint(p, Native.MONITOR_DEFAULTTONEAREST), ref mi);
            return mi.rcMonitor;
        }

        // tira a Ilha e os paineis da frente e espera a tela atualizar
        static void Clear(Action then)
        {
            if (busy) return;
            busy = true;
            GlassPopup.CloseAll();
            var isl = Island.Instance;
            if (isl != null) isl.StepAside(true);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            t.Tick += delegate { t.Stop(); try { then(); } catch (Exception ex) { Log.Write("captura: " + ex.Message); Done(); } };
            t.Start();
        }

        static void Done()
        {
            busy = false;
            if (Island.Instance != null) Island.Instance.StepAside(false);
        }

        public static void Screen()
        {
            var mon = CursorMonitor();
            Clear(delegate { var shot = ScreenGrab.Shot(mon.Left, mon.Top, mon.Width, mon.Height); Done(); Keep(shot); });
        }

        public static void Area()
        {
            Clear(delegate { AreaPicker.Pick(delegate(RECT r, BitmapSource shot) { Done(); if (shot != null) Keep(shot); }); });
        }

        public static void RecordScreen() { if (!Recorder.Active) Recorder.Start(CursorMonitor(), false); }

        public static void RecordArea()
        {
            if (Recorder.Active) return;
            Clear(delegate { AreaPicker.Pick(delegate(RECT r, BitmapSource shot) { Done(); if (shot != null) Recorder.Start(r, true); }); });
        }

        // PNG em Imagens\Prisma, copia para colar e item na bandeja
        static void Keep(BitmapSource shot)
        {
            if (shot == null) { Toast("Não consegui capturar a tela", "", null); return; }
            for (int i = 0; i < 4; i++)
            {
                try { Clipboard.SetImage(shot); break; }
                catch (COMException) { Thread.Sleep(40); }   // outro programa esta usando a area de transferencia
            }
            Task.Factory.StartNew(delegate
            {
                string path = null, err = null;
                try
                {
                    path = NewFile(Environment.SpecialFolder.MyPictures, "Captura", ".png");
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(shot));
                    using (var fs = File.Create(path)) enc.Save(fs);
                }
                catch (Exception ex) { err = ex.Message; Log.Write("captura: " + ex.Message); }
                App.UI(delegate
                {
                    if (err != null) { Toast("Captura copiada, mas não consegui salvar", err, null); return; }
                    Sounds.Play("done");
                    Toast("Captura salva e copiada", "É só colar, ou pegar na bandeja", path);
                });
            });
        }

        internal static void Toast(string title, string sub, string path)
        {
            if (path != null && Island.Instance != null) Island.Instance.AddToShelf(path);
            if (Island.Instance == null) return;
            if (path == null) Island.Instance.ShowToast(title, sub, "\uE783", false, 8, 480, new ToastButton("Ok", true, null));
            else Island.Instance.ShowToast(title, sub, "\uE722", false, 8, 500,
                new ToastButton("Pasta", false, delegate { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } }),
                new ToastButton("Abrir", true, delegate { AppIndex.Open(path, null); }));
        }

        internal static string NewVideo() { return NewFile(Environment.SpecialFolder.MyVideos, "Gravação", ".mp4"); }
    }

    // ------------------------------------------------------------------ copia de uma area da tela para um DIB de 32 bits
    class ScreenGrab : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct BMIH { public int Size, Width, Height; public short Planes, Bits; public int Compression, SizeImage, X, Y, Used, Important; }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public POINT At; }
        [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public int Icon, X, Y; public IntPtr Mask, Color; }
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BMIH bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);

        readonly int x, y, w, h;
        public readonly int OutW, OutH;
        public readonly IntPtr Bits;
        IntPtr screen, mem, dib, old;

        // bottomUp: ordem das linhas que o Media Foundation espera em RGB
        public ScreenGrab(int x, int y, int w, int h, int outW, int outH, bool bottomUp)
        {
            this.x = x; this.y = y; this.w = w; this.h = h; OutW = outW; OutH = outH;
            screen = GetDC(IntPtr.Zero);
            mem = CreateCompatibleDC(screen);
            var bi = new BMIH { Size = 40, Width = outW, Height = bottomUp ? outH : -outH, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(screen, ref bi, 0, out Bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) { Dispose(); throw new InvalidOperationException("sem memória para a captura"); }
            old = SelectObject(mem, dib);
            SetStretchBltMode(mem, 3);
        }

        public bool Take(bool cursor)
        {
            bool ok = OutW == w && OutH == h ? BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020) : StretchBlt(mem, 0, 0, OutW, OutH, screen, x, y, w, h, 0x00CC0020);
            if (ok && cursor) Cursor();
            GdiFlush();
            return ok;
        }

        void Cursor()
        {
            var ci = new CURSORINFO();
            ci.Size = Marshal.SizeOf(typeof(CURSORINFO));
            ICONINFO ii;
            if (!GetCursorInfo(ref ci) || ci.Flags != 1 || !GetIconInfo(ci.Cursor, out ii)) return;
            if (ii.Mask != IntPtr.Zero) Native.DeleteObject(ii.Mask);
            if (ii.Color != IntPtr.Zero) Native.DeleteObject(ii.Color);
            DrawIconEx(mem, (int)((ci.At.X - x) * (double)OutW / w) - ii.X, (int)((ci.At.Y - y) * (double)OutH / h) - ii.Y, ci.Cursor, 0, 0, 0, IntPtr.Zero, 3);
        }

        public void Dispose()
        {
            if (mem != IntPtr.Zero) { if (old != IntPtr.Zero) SelectObject(mem, old); DeleteDC(mem); mem = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; }
            if (screen != IntPtr.Zero) { ReleaseDC(IntPtr.Zero, screen); screen = IntPtr.Zero; }
        }

        public static BitmapSource Shot(int x, int y, int w, int h)
        {
            using (var g = new ScreenGrab(x, y, w, h, w, h, false))
            {
                if (!g.Take(false)) return null;
                var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, g.Bits, w * 4 * h, w * 4);
                b.Freeze();
                return b;
            }
        }
    }

    // ------------------------------------------------------------------ escolher a area: a tela congela e a pessoa arrasta
    class AreaPicker : Window
    {
        readonly Action<RECT, BitmapSource> done;
        readonly BitmapSource shot;
        readonly int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77), vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
        readonly double s = App.Scale;
        readonly Path2 dim = new Path2();
        readonly Rectangle frame = new Rectangle { Stroke = Theme.AccentLightBrush, StrokeThickness = 1.5, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        readonly Border tag;
        readonly TextBlock size = Ui.Text("", 12, Theme.TextBrush, FontWeights.SemiBold);
        Point from;
        bool dragging, finished;

        public static void Pick(Action<RECT, BitmapSource> done)
        {
            var w = new AreaPicker(done);
            w.Show();
            w.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(w).Handle);
        }

        AreaPicker(Action<RECT, BitmapSource> done)
        {
            this.done = done;
            shot = ScreenGrab.Shot(vx, vy, vw, vh);
            if (shot == null) throw new InvalidOperationException("a tela não pôde ser copiada");
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            Title = "Prisma Captura"; FontFamily = Theme.Font; Cursor = Cursors.Cross; Background = Brushes.Black;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = vx / s; Top = vy / s; Width = vw / s; Height = vh / s;
            var c = new Canvas { Background = Brushes.Transparent };
            var img = new Image { Source = shot, Width = vw / s, Height = vh / s, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            c.Children.Add(img);
            c.Children.Add(dim);
            c.Children.Add(frame);
            tag = new Border { Child = size, Background = Theme.B(0x0B0A10, 225), CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 4, 9, 5), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            c.Children.Add(tag);
            RECT work;
            var mon = Native.PrimaryMonitor(out work);
            var hint = new Border { Child = Ui.Text("Arraste para escolher a área  ·  Esc cancela", 13.5, Theme.TextBrush, FontWeights.SemiBold), Background = Theme.B(0x0B0A10, 225), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 10, 18, 11), IsHitTestVisible = false };
            hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(hint, (mon.Left + mon.Width / 2.0 - vx) / s - hint.DesiredSize.Width / 2);
            Canvas.SetTop(hint, (mon.Top - vy) / s + 40);
            c.Children.Add(hint);
            Content = c;
            Show(new Rect());
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
                Native.SetWindowPos(h, new IntPtr(-1), vx, vy, vw, vh, 0x0010);
            };
            c.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { from = e.GetPosition(c); dragging = true; hint.Visibility = Visibility.Collapsed; c.CaptureMouse(); };
            c.MouseMove += delegate(object o, MouseEventArgs e) { if (dragging) Show(new Rect(from, Limit(e.GetPosition(c)))); };
            c.MouseLeftButtonUp += delegate(object o, MouseButtonEventArgs e)
            {
                if (!dragging) return;
                dragging = false; c.ReleaseMouseCapture();
                var r = Pixels(new Rect(from, Limit(e.GetPosition(c))));
                if (r.Width < 8 || r.Height < 8) { Show(new Rect()); hint.Visibility = Visibility.Visible; return; }
                var cut = new CroppedBitmap(shot, new Int32Rect(r.Left - vx, r.Top - vy, r.Width, r.Height));
                var copy = new WriteableBitmap(cut);   // solta a foto da tela inteira
                copy.Freeze();
                End(r, copy);
            };
            MouseRightButtonUp += delegate { End(new RECT(), null); };
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape) End(new RECT(), null); };
            Deactivated += delegate { End(new RECT(), null); };
        }

        Point Limit(Point p) { return new Point(Math.Max(0, Math.Min(vw / s, p.X)), Math.Max(0, Math.Min(vh / s, p.Y))); }

        RECT Pixels(Rect r)
        {
            return new RECT { Left = vx + (int)Math.Round(r.Left * s), Top = vy + (int)Math.Round(r.Top * s), Right = vx + (int)Math.Round(r.Right * s), Bottom = vy + (int)Math.Round(r.Bottom * s) };
        }

        void Show(Rect r)
        {
            dim.Hole(new Rect(0, 0, vw / s, vh / s), r);
            bool on = r.Width > 1 && r.Height > 1;
            frame.Visibility = tag.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            frame.Width = r.Width; frame.Height = r.Height;
            Canvas.SetLeft(frame, r.X); Canvas.SetTop(frame, r.Y);
            var px = Pixels(r);
            size.Text = px.Width + " × " + px.Height;
            Canvas.SetLeft(tag, r.X); Canvas.SetTop(tag, r.Bottom + 34 < vh / s ? r.Bottom + 8 : r.Bottom - 34);
        }

        void End(RECT r, BitmapSource cut)
        {
            if (finished) return;
            finished = true;
            Close();
            done(r, cut);
        }

        class Path2 : FrameworkElement
        {
            Rect all, hole;
            public Path2() { IsHitTestVisible = false; }
            public void Hole(Rect a, Rect h) { all = a; hole = h; InvalidateVisual(); }
            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawGeometry(Theme.B(0x000000, 125), null, hole.Width > 0 ? (Geometry)new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(hole)) : new RectangleGeometry(all));
            }
        }
    }

    // ------------------------------------------------------------------ gravacao: BitBlt + som do PC -> MP4 (H.264/AAC) pelo Media Foundation
    public static class Recorder
    {
        public static bool Active { get; private set; }
        static volatile bool stop, playable;   // playable: o MP4 foi fechado direito
        static Thread worker;
        static RecordBar bar;
        static AreaFrame ring;

        public static void Start(RECT r, bool area)
        {
            if (Active) return;
            Active = true; stop = false;
            string path;
            try { path = Capture.NewVideo(); }
            catch (Exception ex) { Active = false; Capture.Toast("Não consegui gravar", ex.Message, null); return; }
            bool sound = Config.S.RecordSound;
            if (area) { ring = new AreaFrame(r); ring.Show(); }
            bar = new RecordBar(r, area);
            bar.Show();
            worker = new Thread(delegate()
            {
                string err = Run(r, path, sound, 30);
                App.UI(delegate { Finished(path, err); });
            });
            worker.IsBackground = true;
            worker.Name = "gravacao";
            worker.Start();
            Application.Current.Exit += OnExit;
        }

        public static void Stop() { stop = true; if (bar != null) bar.Saving(); }

        static void OnExit(object s, ExitEventArgs e) { stop = true; if (worker != null) worker.Join(6000); }   // sem fechar o arquivo, o MP4 nao abre

        static void Finished(string path, string err)
        {
            Active = false;
            Application.Current.Exit -= OnExit;
            if (bar != null) { bar.Close(); bar = null; }
            if (ring != null) { ring.Close(); ring = null; }
            if (err != null) Log.Write("gravacao: " + err);
            if (!playable)
            {
                try { File.Delete(path); } catch { }   // sobra de arquivo que nao abre
                Capture.Toast("Não consegui gravar a tela", err ?? "", null);
                return;
            }
            Sounds.Play("done");
            Capture.Toast(err == null ? "Gravação salva" : "A gravação parou antes", err == null ? "Em Vídeos\\Prisma e na bandeja" : "O que deu para gravar está salvo", path);
        }

        [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);

        // grava ate "stop"; devolve null ou o motivo do erro
        internal static string Run(RECT r, string path, bool sound, int fps)
        {
            // o H.264 pede lados pares e o codificador do Windows vai ate 4096 x 2304
            double k = Math.Min(1, Math.Min(4096.0 / r.Width, 2304.0 / r.Height));
            int ow = Math.Max(64, (int)(r.Width * k) & ~1), oh = Math.Max(64, (int)(r.Height * k) & ~1);
            int sw = k == 1 ? ow : r.Width, sh = k == 1 ? oh : r.Height;   // sem escala, so apara o pixel impar
            Mp4Writer mp4 = null; LoopbackSound audio = null; ScreenGrab grab = null;
            playable = false;
            timeBeginPeriod(1);
            try
            {
                Mf.Check(Mf.MFStartup(0x20070, 0));
                grab = new ScreenGrab(r.Left, r.Top, sw, sh, ow, oh, true);
                if (!grab.Take(true)) return "a tela não pôde ser copiada";
                // placa de video primeiro; sem codificador nela, o do Windows
                for (int hw = 1; mp4 == null; hw--)
                {
                    Mp4Writer m = null;
                    try { m = new Mp4Writer(path, ow, oh, fps, sound, hw == 1); m.Video(grab.Bits, 0, 10000000L / fps); mp4 = m; }
                    catch (Exception ex) { if (m != null) m.Dispose(); if (hw == 0) return ex.Message; Log.Write("gravacao sem a placa de video: " + ex.Message); }
                }
                if (sound) audio = new LoopbackSound(mp4);
                var clock = Stopwatch.StartNew();
                double step = 1000.0 / fps, next = step;
                while (!stop)
                {
                    double now = clock.Elapsed.TotalMilliseconds;
                    if (audio != null) audio.Pump(clock.Elapsed);
                    if (now < next) { Thread.Sleep(next - now > 8 ? 5 : 1); continue; }
                    grab.Take(true);   // se falhar (tela de bloqueio, UAC), repete o quadro anterior
                    mp4.Video(grab.Bits, (long)(clock.Elapsed.TotalMilliseconds * 10000), (long)(step * 10000));
                    next += step;
                    if (next < now) next = now + step;   // atrasou: perde quadros em vez de acumular
                }
                if (audio != null) audio.Pump(clock.Elapsed);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
            finally
            {
                if (audio != null) audio.Dispose();
                if (mp4 != null)
                {
                    string late = mp4.Finish();
                    playable = late == null;
                    if (late != null) Log.Write("gravacao, ao fechar o arquivo: " + late);
                }
                if (grab != null) grab.Dispose();
                Mf.MFShutdown();
                timeEndPeriod(1);
            }
        }
    }

    // ------------------------------------------------------------------ Media Foundation (so o que usamos; a ordem dos metodos e a da vtable)
    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        void _GetItem(); void _GetItemType(); void _CompareItem(); void _Compare(); void _GetUINT32(); void _GetUINT64(); void _GetDouble(); void _GetGUID();
        void _GetStringLength(); void _GetString(); void _GetAllocatedString(); void _GetBlobSize(); void _GetBlob(); void _GetAllocatedBlob(); void _GetUnknown();
        void _SetItem(); void _DeleteItem(); void _DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid key, uint value);
        [PreserveSig] int SetUINT64(ref Guid key, ulong value);
        void _SetDouble();
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
        void _SetString(); void _SetBlob(); void _SetUnknown(); void _LockStore(); void _UnlockStore(); void _GetCount(); void _GetItemByIndex(); void _CopyAllItems();
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void a01(); void a02(); void a03(); void a04(); void a05(); void a06(); void a07(); void a08(); void a09(); void a10();
        void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18(); void a19(); void a20();
        void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
        void _GetSampleFlags(); void _SetSampleFlags(); void _GetSampleTime();
        [PreserveSig] int SetSampleTime(long t);
        void _GetSampleDuration();
        [PreserveSig] int SetSampleDuration(long t);
        void _GetBufferCount(); void _GetBufferByIndex(); void _ConvertToContiguousBuffer();
        [PreserveSig] int AddBuffer(IMFMediaBuffer b);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr data, out int max, out int current);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out int n);
        [PreserveSig] int SetCurrentLength(int n);
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IMFAttributes type, out int index);
        [PreserveSig] int SetInputMediaType(int index, IMFAttributes type, IntPtr parameters);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(int index, IMFSample sample);
        void _SendStreamTick(); void _PlaceMarker(); void _NotifyEndOfSegment(); void _Flush();
        [PreserveSig] int Finish();
    }

    static class Mf
    {
        [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFShutdown();
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFAttributes type);
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes a, int size);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IMFSample s);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int size, out IMFMediaBuffer b);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IMFAttributes a, out IMFSinkWriter w);
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void Copy(IntPtr to, IntPtr from, IntPtr n);
        [DllImport("kernel32.dll", EntryPoint = "RtlZeroMemory")] public static extern void Zero(IntPtr to, IntPtr n);

        public static void Check(int hr) { if (hr < 0) throw new COMException("Media Foundation 0x" + hr.ToString("X8"), hr); }

        public static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            VideoType = new Guid("73646976-0000-0010-8000-00AA00389B71"), AudioType = new Guid("73647561-0000-0010-8000-00AA00389B71"),
            H264 = new Guid("34363248-0000-0010-8000-00AA00389B71"), Rgb32 = new Guid("00000016-0000-0010-8000-00AA00389B71"), Aac = new Guid("00001610-0000-0010-8000-00AA00389B71"), Pcm = new Guid("00000001-0000-0010-8000-00AA00389B71"),
            Bitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"),
            FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), Aspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"),
            Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Rate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), BytesPerSec = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"),
            BlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"), BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), Hardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");

        public static void Set(IMFAttributes a, Guid k, uint v) { Check(a.SetUINT32(ref k, v)); }
        public static void Set(IMFAttributes a, Guid k, int hi, int lo) { Check(a.SetUINT64(ref k, (ulong)(uint)hi << 32 | (uint)lo)); }
        public static void Set(IMFAttributes a, Guid k, Guid v) { Check(a.SetGUID(ref k, ref v)); }
        public static IMFAttributes Type(Guid major, Guid sub) { IMFAttributes t; Check(MFCreateMediaType(out t)); Set(t, Major, major); Set(t, Sub, sub); return t; }
    }

    class Mp4Writer : IDisposable
    {
        public const int Hz = 48000;
        readonly int video, audio = -1, frameBytes;
        IMFSinkWriter w;

        public Mp4Writer(string path, int width, int height, int fps, bool sound, bool hardware)
        {
            try
            {
                IMFAttributes a;
                Mf.Check(Mf.MFCreateAttributes(out a, 1));
                Mf.Set(a, Mf.Hardware, hardware ? 1u : 0u);
                Mf.Check(Mf.MFCreateSinkWriterFromURL(path, IntPtr.Zero, a, out w));
                frameBytes = width * height * 4;

                var o = Mf.Type(Mf.VideoType, Mf.H264);
                Mf.Set(o, Mf.Bitrate, (uint)Math.Max(2500000, Math.Min(24000000, width * (double)height * fps * 0.11)));
                foreach (var t in new[] { o, Mf.Type(Mf.VideoType, Mf.Rgb32) })
                {
                    Mf.Set(t, Mf.Interlace, 2);
                    Mf.Set(t, Mf.FrameSize, width, height);
                    Mf.Set(t, Mf.FrameRate, fps, 1);
                    Mf.Set(t, Mf.Aspect, 1, 1);
                    if (t == o) Mf.Check(w.AddStream(t, out video));
                    else Mf.Check(w.SetInputMediaType(video, t, IntPtr.Zero));
                }
                if (sound)
                {
                    var ao = Mf.Type(Mf.AudioType, Mf.Aac); var ai = Mf.Type(Mf.AudioType, Mf.Pcm);
                    foreach (var t in new[] { ao, ai }) { Mf.Set(t, Mf.Channels, 2); Mf.Set(t, Mf.Rate, Hz); Mf.Set(t, Mf.BitsPerSample, 16); }
                    Mf.Set(ao, Mf.BytesPerSec, 20000);
                    Mf.Set(ai, Mf.BlockAlign, 4); Mf.Set(ai, Mf.BytesPerSec, Hz * 4);
                    Mf.Check(w.AddStream(ao, out audio));
                    Mf.Check(w.SetInputMediaType(audio, ai, IntPtr.Zero));
                }
                Mf.Check(w.BeginWriting());
            }
            catch { Dispose(); throw; }
        }

        public void Video(IntPtr bits, long time, long duration) { Write(video, bits, frameBytes, time, duration); }
        public void Audio(IntPtr pcm, int frames, long first) { Write(audio, pcm, frames * 4, first * 10000000L / Hz, frames * 10000000L / Hz); }   // pcm zero = silencio

        void Write(int stream, IntPtr data, int bytes, long time, long duration)
        {
            IMFMediaBuffer b = null; IMFSample s = null;
            try
            {
                Mf.Check(Mf.MFCreateMemoryBuffer(bytes, out b));
                IntPtr p; int max, cur;
                Mf.Check(b.Lock(out p, out max, out cur));
                if (data != IntPtr.Zero) Mf.Copy(p, data, new IntPtr(bytes)); else Mf.Zero(p, new IntPtr(bytes));
                b.Unlock();
                Mf.Check(b.SetCurrentLength(bytes));
                Mf.Check(Mf.MFCreateSample(out s));
                Mf.Check(s.AddBuffer(b));
                Mf.Check(s.SetSampleTime(time));
                Mf.Check(s.SetSampleDuration(duration));
                Mf.Check(w.WriteSample(stream, s));
            }
            finally   // sem esperar o coletor de lixo: cada quadro Full HD tem 8 MB
            {
                if (s != null) Marshal.ReleaseComObject(s);
                if (b != null) Marshal.ReleaseComObject(b);
            }
        }

        public string Finish()
        {
            if (w == null) return null;
            int hr = w.Finish();
            Dispose();
            return hr < 0 ? "0x" + hr.ToString("X8") : null;
        }

        public void Dispose() { if (w != null) { Marshal.FinalReleaseComObject(w); w = null; } }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long buffer, long period, [MarshalAs(UnmanagedType.LPArray)] byte[] format, IntPtr session);
        void _GetBufferSize(); void _GetStreamLatency(); void _GetCurrentPadding(); void _IsFormatSupported(); void _GetMixFormat(); void _GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void _Reset(); void _SetEventHandle();
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long qpc);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    // o que sai nas caixas de som (loopback do WASAPI), convertido pelo Windows para 48 kHz estereo
    class LoopbackSound : IDisposable
    {
        readonly Mp4Writer to;
        IAudioClient client;
        IAudioCaptureClient cap;
        long written;
        TimeSpan retry = TimeSpan.Zero;

        public LoopbackSound(Mp4Writer to) { this.to = to; }

        bool Open()
        {
            try
            {
                var dev = Prisma.Audio.Device();
                if (dev == null) return false;
                object o; Guid iid = typeof(IAudioClient).GUID;
                dev.Activate(ref iid, 0x17, IntPtr.Zero, out o);
                client = (IAudioClient)o;
                var f = new byte[18];   // WAVEFORMATEX: PCM, 2 canais, 48 kHz, 16 bits
                BitConverter.GetBytes((short)1).CopyTo(f, 0); BitConverter.GetBytes((short)2).CopyTo(f, 2); BitConverter.GetBytes(Mp4Writer.Hz).CopyTo(f, 4);
                BitConverter.GetBytes(Mp4Writer.Hz * 4).CopyTo(f, 8); BitConverter.GetBytes((short)4).CopyTo(f, 12); BitConverter.GetBytes((short)16).CopyTo(f, 14);
                Mf.Check(client.Initialize(0, 0x00020000 | 0x80000000 | 0x08000000, 10000000, 0, f, IntPtr.Zero));   // LOOPBACK | AUTOCONVERTPCM | SRC_DEFAULT_QUALITY
                iid = typeof(IAudioCaptureClient).GUID;
                Mf.Check(client.GetService(ref iid, out o));
                cap = (IAudioCaptureClient)o;
                Mf.Check(client.Start());
                return true;
            }
            catch (Exception ex) { Log.Write("gravacao, som: " + ex.Message); Dispose(); return false; }
        }

        public void Pump(TimeSpan elapsed)
        {
            if (cap == null && elapsed >= retry) { retry = elapsed + TimeSpan.FromSeconds(3); Open(); }   // sem saida de som agora, ou ela mudou (fone, HDMI)
            int next;
            while (cap != null)
            {
                if (cap.GetNextPacketSize(out next) < 0) { Dispose(); break; }
                if (next == 0) break;
                IntPtr data; int frames, flags; long pos, qpc;
                if (cap.GetBuffer(out data, out frames, out flags, out pos, out qpc) < 0) { Dispose(); break; }
                try { if (frames > 0) { to.Audio((flags & 2) != 0 ? IntPtr.Zero : data, frames, written); written += frames; } }
                finally { cap.ReleaseBuffer(frames); }
            }
            // nada tocando nao gera pacotes: completa com silencio para o som nao adiantar
            long due = (long)((elapsed.TotalSeconds - 0.08) * Mp4Writer.Hz);
            if (due - written > Mp4Writer.Hz / 10) { int n = (int)Math.Min(Mp4Writer.Hz, due - written); to.Audio(IntPtr.Zero, n, written); written += n; }
        }

        public void Dispose()
        {
            if (client != null) client.Stop();
            cap = null; client = null;
        }
    }

    // ------------------------------------------------------------------ barrinha com o tempo e o botao de parar (nao aparece no video)
    class RecordBar : Window
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        const double BW = 176, BH = 44;
        readonly TextBlock time = Ui.Display("0:00", 15, Theme.TextBrush, FontWeights.SemiBold);
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DateTime start = DateTime.Now;
        readonly Border stopBtn;
        public IntPtr Hwnd;
        bool saving;

        public RecordBar(RECT r, bool area)
        {
            // janela opaca com cantos recortados: a exclusao da captura nao vale para janelas transparentes
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
            Title = "Prisma Gravação"; FontFamily = Theme.Font; Background = Theme.B(Theme.Panel); UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = BW; Height = BH;
            double s = App.Scale;
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            Native.GetMonitorInfo(Native.MonitorFromPoint(new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 }, Native.MONITOR_DEFAULTTONEAREST), ref mi);
            var mon = mi.rcMonitor;
            double x = (r.Left + r.Width / 2.0) / s - BW / 2, y = r.Bottom / s + 12;
            if (!area) y = mon.Bottom / s - BH - 96;
            else if (y + BH > mon.Bottom / s - 8) y = r.Top / s - BH - 12 >= mon.Top / s + 8 ? r.Top / s - BH - 12 : r.Bottom / s - BH - 12;
            Left = Math.Max(mon.Left / s + 8, Math.Min(mon.Right / s - BW - 8, x)); Top = y;

            var dot = new Ellipse { Width = 10, Height = 10, Fill = Theme.B(Theme.Danger), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 10, 0) };
            stopBtn = WPop.Btn("Parar", true, Recorder.Stop);
            stopBtn.Margin = new Thickness(0, 0, 8, 0); stopBtn.HorizontalAlignment = HorizontalAlignment.Right; stopBtn.VerticalAlignment = VerticalAlignment.Center;
            var g = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
            g.Children.Add(Ui.Row(dot, Ui.VCenter(time)));
            g.Children.Add(stopBtn);
            g.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch (InvalidOperationException) { } };
            Content = g;
            tick.Tick += delegate
            {
                if (saving) return;
                var t = DateTime.Now - start;
                time.Text = (t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") : t.Minutes.ToString()) + ":" + t.Seconds.ToString("00");
                dot.Opacity = dot.Opacity < 1 ? 1 : 0.35;
            };
            tick.Start();
            Closed += delegate { tick.Stop(); };
            SourceInitialized += delegate
            {
                Hwnd = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(Hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
                WindowTracker.Own.Add(Hwnd);
                int d = (int)(BH * s);
                SetWindowRgn(Hwnd, CreateRoundRectRgn(0, 0, (int)(BW * s) + 1, d + 1, d, d), true);
                if (!SetWindowDisplayAffinity(Hwnd, 0x11)) Log.Write("gravacao: a barra vai aparecer no video (Windows anterior ao 10 2004)");
            };
        }

        public void Saving() { saving = true; time.Text = "Salvando…"; stopBtn.Visibility = Visibility.Collapsed; }
    }

    // moldura em volta da area gravada: fica do lado de fora, entao nao entra no video
    class AreaFrame : Window
    {
        public AreaFrame(RECT r)
        {
            const double T = 2.5;
            double s = App.Scale;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; Topmost = true; ShowActivated = false; Title = "Prisma Área"; IsHitTestVisible = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            double m = T + 1 / s;
            Left = r.Left / s - m; Top = r.Top / s - m; Width = r.Width / s + m * 2; Height = r.Height / s + m * 2;
            Content = new Border { BorderBrush = Theme.B(Theme.Danger), BorderThickness = new Thickness(T) };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
                WindowTracker.Own.Add(h);
            };
        }
    }
}
