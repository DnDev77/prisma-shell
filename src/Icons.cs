using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Prisma
{
    public static class Icons
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant; }

        [StructLayout(LayoutKind.Sequential)]
        struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint b0, b1, b2; public IntPtr dshSection; public uint dsOffset; }

        [DllImport("gdi32.dll", EntryPoint = "GetObject")] static extern int GetObjectDib(IntPtr h, int size, ref DIBSECTION ds);

        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        static Thread worker;

        public const int ICONONLY = 0x4, BIGGEROK = 0x1, THUMB = 0x0;

        // Sincrono (thread STA). Use para poucos itens (dock).
        public static ImageSource Get(string parsing, int size, int flags)
        {
            if (string.IsNullOrEmpty(parsing)) return null;
            string key = parsing + "|" + size + "|" + flags;
            lock (cache)
            {
                ImageSource hit;
                if (cache.TryGetValue(key, out hit)) return hit;
            }
            var img = Extract(parsing, size, flags);
            lock (cache) cache[key] = img;
            return img;
        }

        // Assincrono, para listas grandes (busca, galeria).
        public static void GetAsync(string parsing, int size, int flags, Action<ImageSource> done)
        {
            if (string.IsNullOrEmpty(parsing)) return;
            string key = parsing + "|" + size + "|" + flags;
            lock (cache)
            {
                ImageSource hit;
                if (cache.TryGetValue(key, out hit)) { done(hit); return; }
            }
            EnsureWorker();
            var disp = Dispatcher.CurrentDispatcher;
            queue.Add(delegate
            {
                ImageSource img = null;
                lock (cache) { cache.TryGetValue(key, out img); }
                if (img == null)
                {
                    img = Extract(parsing, size, flags);
                    lock (cache) cache[key] = img;
                }
                var result = img;
                disp.BeginInvoke(new Action(delegate { done(result); }));
            });
        }

        static void EnsureWorker()
        {
            if (worker != null) return;
            worker = new Thread(delegate()
            {
                foreach (var job in queue.GetConsumingEnumerable())
                {
                    try { job(); } catch (Exception ex) { Log.Write("icon job: " + ex.Message); }
                }
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        static ImageSource Extract(string parsing, int size, int flags)
        {
            IShellItemImageFactory f = null;
            try
            {
                Guid iid = typeof(IShellItemImageFactory).GUID;
                if (Native.SHCreateItemFromParsingName(parsing, IntPtr.Zero, ref iid, out f) != 0 || f == null) return null;
                IntPtr hbm;
                if (f.GetImage(new SIZE(size, size), flags, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                try { return FromHBitmap(hbm); }
                finally { Native.DeleteObject(hbm); }
            }
            catch (Exception ex) { Log.Write("icon " + parsing + ": " + ex.Message); return null; }
            finally { if (f != null) Marshal.ReleaseComObject(f); }
        }

        static BitmapSource FromHBitmap(IntPtr hbm)
        {
            var ds = new DIBSECTION();
            int got = GetObjectDib(hbm, Marshal.SizeOf(typeof(DIBSECTION)), ref ds);
            if (got == 0 || ds.dsBm.bmBits == IntPtr.Zero || ds.dsBm.bmBitsPixel != 32)
            {
                var s = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                s.Freeze();
                return s;
            }
            int w = ds.dsBm.bmWidth, h = Math.Abs(ds.dsBm.bmHeight), stride = ds.dsBm.bmWidthBytes;
            var raw = new byte[stride * h];
            Marshal.Copy(ds.dsBm.bmBits, raw, 0, raw.Length);
            bool bottomUp = ds.dsBmih.biHeight > 0;
            var px = raw;
            if (bottomUp)
            {
                px = new byte[raw.Length];
                for (int y = 0; y < h; y++) Buffer.BlockCopy(raw, (h - 1 - y) * stride, px, y * stride, stride);
            }
            // descobre se o alfa e pre-multiplicado (canal de cor nunca maior que o alfa)
            bool premul = true, anyAlpha = false;
            for (int i = 0; i < px.Length; i += 4)
            {
                byte a = px[i + 3];
                if (a != 0) anyAlpha = true;
                if (px[i] > a || px[i + 1] > a || px[i + 2] > a) { premul = false; break; }
            }
            if (!anyAlpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            var bs = BitmapSource.Create(w, h, 96, 96, premul && anyAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, px, stride);
            bs.Freeze();
            return bs;
        }
    }
}
