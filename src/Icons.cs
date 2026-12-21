using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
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
            // app da Store: o Windows devolve o logo "com placa" (quadrado na cor do app); usa o PNG sem placa do pacote
            if (flags == ICONONLY && parsing.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase) && parsing.IndexOf('!') > 0)
            {
                try
                {
                    var pk = Packaged(parsing.Substring("shell:AppsFolder\\".Length), size);
                    if (pk != null) return pk;
                }
                catch (Exception ex) { Log.Write("icone pacote " + parsing + ": " + ex.Message); }
            }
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

        // ------------------------------------------------------------ apps empacotados (Store / MSIX)
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr[] fullNames, ref uint bufferLength, char[] buffer);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagePathByFullName(string fullName, ref uint length, StringBuilder path);

        // Pasta(s) instaladas da familia: o pacote principal e os de recursos (escalas/idiomas).
        static List<string> PackageDirs(string family)
        {
            var dirs = new List<string>();
            uint count = 0, len = 0;
            GetPackagesByPackageFamily(family, ref count, null, ref len, null);
            if (count == 0 || len == 0) return dirs;
            var names = new IntPtr[count];
            var buf = new char[len];
            if (GetPackagesByPackageFamily(family, ref count, names, ref len, buf) != 0) return dirs;
            var full = new List<string>();
            int start = 0;
            for (int i = 0; i < buf.Length; i++) if (buf[i] == '\0') { if (i > start) full.Add(new string(buf, start, i - start)); start = i + 1; }
            foreach (var fn in full)
            {
                uint pl = 0;
                GetPackagePathByFullName(fn, ref pl, null);
                if (pl == 0) continue;
                var sb = new StringBuilder((int)pl);
                if (GetPackagePathByFullName(fn, ref pl, sb) == 0 && Directory.Exists(sb.ToString())) dirs.Add(sb.ToString());
            }
            // pacotes de recursos ficam ao lado do principal, com o mesmo nome e "split" no meio
            foreach (var d in dirs.ToList())
            {
                try
                {
                    string parent = Path.GetDirectoryName(d), leaf = Path.GetFileName(d);
                    string name = leaf.Split('_')[0], pub = leaf.Substring(leaf.LastIndexOf('_') + 1);
                    foreach (var o in Directory.GetDirectories(parent, name + "_*_" + pub))
                        if (!dirs.Contains(o, StringComparer.OrdinalIgnoreCase)) dirs.Add(o);
                }
                catch { }
            }
            return dirs;
        }

        static ImageSource Packaged(string aumid, int size)
        {
            int bang = aumid.IndexOf('!');
            string family = aumid.Substring(0, bang), appId = aumid.Substring(bang + 1);
            var dirs = PackageDirs(family);
            string root = dirs.FirstOrDefault(d => File.Exists(Path.Combine(d, "AppxManifest.xml")));
            if (root == null) return null;

            // Square44x44Logo do <Application Id=...> (o prefixo do namespace varia: uap, m2...)
            var doc = System.Xml.Linq.XDocument.Load(Path.Combine(root, "AppxManifest.xml"));
            var appEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Application" && (string)e.Attribute("Id") == appId);
            if (appEl == null) return null;
            var ve = appEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
            if (ve == null) return null;
            string logo = (string)ve.Attribute("Square44x44Logo") ?? (string)ve.Attribute("Square30x30Logo");
            if (string.IsNullOrEmpty(logo)) return null;
            string bg = ((string)ve.Attribute("BackgroundColor") ?? "").Trim();
            bool transparentBg = bg.Length == 0 || bg.Equals("transparent", StringComparison.OrdinalIgnoreCase);

            string rel = Path.GetDirectoryName(logo) ?? "", baseName = Path.GetFileNameWithoutExtension(logo), ext = Path.GetExtension(logo);
            var unplated = new List<KeyValuePair<int, string>>();
            var light = new List<KeyValuePair<int, string>>();
            var scaled = new List<KeyValuePair<int, string>>();
            var rxUn = new Regex("^" + Regex.Escape(baseName) + @"\.targetsize-(\d+)_altform-unplated" + Regex.Escape(ext) + "$", RegexOptions.IgnoreCase);
            var rxLight = new Regex("^" + Regex.Escape(baseName) + @"\.targetsize-(\d+)_altform-lightunplated" + Regex.Escape(ext) + "$", RegexOptions.IgnoreCase);
            var rxScale = new Regex("^" + Regex.Escape(baseName) + @"\.(?:targetsize-(\d+)|scale-(\d+))" + Regex.Escape(ext) + "$", RegexOptions.IgnoreCase);
            foreach (var d in dirs)
            {
                string folder = Path.Combine(d, rel);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.GetFiles(folder, baseName + "*" + ext))
                {
                    string fn = Path.GetFileName(file);
                    Match m;
                    if ((m = rxUn.Match(fn)).Success) unplated.Add(new KeyValuePair<int, string>(int.Parse(m.Groups[1].Value), file));
                    else if ((m = rxLight.Match(fn)).Success) light.Add(new KeyValuePair<int, string>(int.Parse(m.Groups[1].Value), file));
                    else if ((m = rxScale.Match(fn)).Success)
                    {
                        // scale-200 de um logo 44x44 = 88 px
                        int px = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 44 * int.Parse(m.Groups[2].Value) / 100;
                        scaled.Add(new KeyValuePair<int, string>(px, file));
                    }
                }
            }
            string pick = Best(unplated, size) ?? Best(light, size);
            // sem versao "sem placa": a normal so serve se o fundo do app e transparente (senao o Windows pinta o quadrado)
            if (pick == null && transparentBg)
            {
                pick = Best(scaled, size);
                if (pick == null && File.Exists(Path.Combine(root, logo))) pick = Path.Combine(root, logo);
            }
            return pick == null ? null : LoadPng(pick, size);
        }

        // menor imagem que ainda cobre o tamanho pedido; senao a maior que existir
        static string Best(List<KeyValuePair<int, string>> c, int size)
        {
            if (c.Count == 0) return null;
            var ok = c.Where(x => x.Key >= size).OrderBy(x => x.Key).FirstOrDefault();
            return ok.Value ?? c.OrderByDescending(x => x.Key).First().Value;
        }

        static ImageSource LoadPng(string path, int size)
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            if (bi.PixelWidth > size * 1.5) { bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = size; bi.UriSource = new Uri(path); bi.EndInit(); }
            bi.Freeze();
            return bi;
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
