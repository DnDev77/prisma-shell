using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

namespace Prisma
{
    // Uma atividade ao vivo na Ilha: pilula com icone, texto e um valor a direita (barra, numero, anel...).
    // Rapidas (volume, caps lock, copiado) somem sozinhas; persistentes (timer, download, evento) ficam enquanto durarem.
    public class IslandActivity
    {
        public string Key;
        public FrameworkElement Icon, Center, Right;
        public string Title, Sub;
        public Brush SubBrush;
        public double Width = 300;
        public int Ms = 1800;
        public Action Refresh;   // persistentes: atualiza os textos (1x por segundo)
    }

    // Sensores das atividades. Tudo leve: volume e saida de audio numa thread propria (sem COM na thread da interface),
    // downloads por FileSystemWatcher, bateria/caps lock/eventos no poll que a Ilha ja tem.
    public static class IslandActivities
    {
        static bool started;
        static Dispatcher ui;

        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus { public byte AC, Flag, Percent, Saver; public int LifeTime, FullLifeTime; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);

        static readonly Brush Green = Theme.B(0x34C759, 255), Red = Theme.B(0xFF453A, 255);

        public static void Start()
        {
            if (started || App.RenderOnly) return;
            started = true;
            ui = Dispatcher.CurrentDispatcher;
            capsState = (GetKeyState(0x14) & 1) != 0;
            ClipHistory.Changed += OnClip;
            // na thread da interface, nao numa thread MTA: o Windows devolve o mesmo objeto do endpoint para o
            // processo todo e o .NET reaproveita o RCW; criado numa MTA, ele falhava quando usado pela UI
            // (o widget de volume do Dock passava a mostrar "mudo"). As chamadas custam microssegundos.
            var t = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(120) };
            t.Tick += delegate { AudioTick(); };
            t.Start();
            try { StartDownloads(); } catch (Exception ex) { Log.Write("ilha downloads: " + ex.Message); }
        }

        static void Post(Action a) { if (ui != null) ui.BeginInvoke(a); }

        static void Flash(IslandActivity a) { if (Island.Instance != null) Island.Instance.Flash(a); }

        // chamado pelo poll da Ilha (70 ms). n = contador de ticks
        static bool capsDown, capsState;
        static int capsAt = -1;
        public static void Tick(int n)
        {
            if (!started) return;
            bool down = (Native.GetAsyncKeyState(0x14) & 0x8000) != 0;
            if (down && !capsDown) capsAt = n + 1;   // o estado do toggle muda no keydown: confere no proximo tick
            capsDown = down;
            if (capsAt >= 0 && n >= capsAt)
            {
                capsAt = -1;
                bool st = (GetKeyState(0x14) & 1) != 0;
                // thread sem foco pode ver o estado antigo: ai so inverte o que sabiamos
                capsState = st != capsState ? st : !capsState;
                if (IslandLook.On("caps")) Flash(Caps(capsState));
            }
            if (n % 28 == 0) Battery();
            if (n % 14 == 0) Events();
        }

        // ------------------------------------------------------------ persistentes (a Ilha mostra quando nao ha nada mais importante)
        public static IslandActivity Persistent()
        {
            if (IslandLook.On("timer") && TimerWidget.Running && TimerWidget.EndsAt > DateTime.Now) return TimerAct();
            if (IslandLook.On("events") && evLeft > TimeSpan.Zero && evLeft <= TimeSpan.FromMinutes(10)) return EventAct();
            if (IslandLook.On("downloads") && dlCount > 0 && (DateTime.Now - dlGrewAt).TotalSeconds < 20) return DownloadAct();
            return null;
        }

        // ------------------------------------------------------------ pecas visuais
        static TextBlock Tab(string s, double size, Brush fg)
        {
            var t = Ui.Display(s, size, fg, FontWeights.SemiBold);
            System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        static FrameworkElement Badge(string glyph, Brush bg, Brush fg)
        {
            return new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = bg, Child = Ui.Glyph(glyph, 11.5, fg) };
        }

        // pilha desenhada (os glifos de bateria variam entre versoes do Windows)
        public static FrameworkElement BatteryIcon(int pct, Brush color, bool bolt)
        {
            var g = new Grid { Width = 26, Height = 13, VerticalAlignment = VerticalAlignment.Center };
            var body = new Border { Width = 23, Height = 12, CornerRadius = new CornerRadius(3.5), BorderBrush = Theme.B(0xFFFFFF, 130), BorderThickness = new Thickness(1.1), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(1.6) };
            var fill = new Border { CornerRadius = new CornerRadius(1.8), Background = color, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, 17.6 * Math.Max(0, Math.Min(100, pct)) / 100.0) };
            body.Child = fill;
            g.Children.Add(body);
            g.Children.Add(new Border { Width = 2, Height = 4.5, CornerRadius = new CornerRadius(0, 1, 1, 0), Background = Theme.B(0xFFFFFF, 130), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 1, 0) });
            if (bolt)
            {
                var b = Ui.Glyph("\uE945", 9, Brushes.White);
                b.Margin = new Thickness(0, 0, 3, 0);
                g.Children.Add(b);
            }
            return g;
        }

        public static Geometry Arc(double size, double frac, double thick)
        {
            double r = size / 2 - thick / 2, c = size / 2;
            frac = Math.Max(0.001, Math.Min(0.999, frac));
            double a = frac * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(c, c - r), false, false);
                x.ArcTo(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        // ------------------------------------------------------------ volume
        static IslandActivity volAct;
        static Border volFill;
        static TextBlock volGlyph, volPct;
        const double VolBar = 132;

        public static IslandActivity Volume(float level, bool muted)
        {
            if (volAct == null)
            {
                volGlyph = Ui.Glyph("", 15, Theme.TextBrush);
                volGlyph.Width = 22;
                volFill = new Border { Width = 0, Height = 5, CornerRadius = new CornerRadius(2.5), Background = Theme.TextBrush, HorizontalAlignment = HorizontalAlignment.Left };
                var track = new Border { Width = VolBar, Height = 5, CornerRadius = new CornerRadius(2.5), Background = Theme.B(0xFFFFFF, 46), Child = volFill, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
                volPct = Tab("", 12.5, Theme.TextBrush);
                volPct.MinWidth = 26;
                volPct.TextAlignment = TextAlignment.Right;
                volAct = new IslandActivity { Key = "volume", Icon = volGlyph, Center = track, Right = volPct, Width = 262, Ms = 1500 };
            }
            int pct = (int)Math.Round(level * 100);
            volGlyph.Text = Audio.Glyph(level, muted);
            volPct.Text = muted ? "mudo" : pct.ToString();
            volPct.FontSize = muted ? 11.5 : 12.5;
            volPct.Foreground = muted ? Theme.SubBrush : Theme.TextBrush;
            double w = muted ? 0 : Math.Max(0, Math.Min(1, level)) * VolBar;
            volFill.BeginAnimation(FrameworkElement.WidthProperty, Ui.Anim(w, 120, Ui.EaseOut));
            volFill.Background = muted ? Theme.B(0xFFFFFF, 90) : Theme.TextBrush;
            return volAct;
        }

        // ------------------------------------------------------------ caps lock
        public static IslandActivity Caps(bool on)
        {
            var key = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 30) };
            var arrow = new TextBlock { Text = "\u21EA", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 13, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) };
            key.Child = arrow;
            var state = Ui.Text(on ? "ativado" : "desativado", 11.5, on ? Theme.AccentLightBrush : Theme.SubBrush, FontWeights.SemiBold);
            state.VerticalAlignment = VerticalAlignment.Center;
            return new IslandActivity { Key = "caps", Icon = key, Title = "Caps Lock", Right = state, Width = 236, Ms = 1300 };
        }

        // ------------------------------------------------------------ copiado
        static object lastClip;
        static void OnClip()
        {
            if (!IslandLook.On("copied") || ClipHistory.Items.Count == 0) return;
            var top = ClipHistory.Items[0];
            if (ReferenceEquals(top, lastClip)) return;
            lastClip = top;
            if ((DateTime.Now - top.At).TotalSeconds > 3) return;
            Flash(Copied(top.Text, top.Code));
        }

        public static IslandActivity Copied(string text, bool code)
        {
            var sub = ClipHistory.OneLine(text ?? "", 38);
            var a = new IslandActivity { Key = "copied", Icon = Badge("\uE73E", Theme.AccentBrush, Brushes.White), Title = "Copiado", Sub = sub, Width = 360, Ms = 1500 };
            return a;
        }

        // ------------------------------------------------------------ saida de audio (fone bluetooth, headset, HDMI...)
        public static IslandActivity AudioDevice(string name)
        {
            string n = name ?? "Saída de áudio";
            string kind = n;
            int p = n.IndexOf('(');
            if (p > 0 && n.EndsWith(")")) { kind = n.Substring(0, p).Trim(); n = n.Substring(p + 1, n.Length - p - 2).Trim(); }
            string low = (name ?? "").ToLowerInvariant();
            bool phones = low.Contains("fone") || low.Contains("headphone") || low.Contains("headset") || low.Contains("airpods") || low.Contains("buds") || low.Contains("hands-free") || low.Contains("wh-") || low.Contains("wf-");
            var icon = Badge(phones ? "\uE7F6" : "\uE7F5", Theme.B(0xFFFFFF, 34), Theme.TextBrush);
            var state = Ui.Text("conectado", 11.5, Theme.AccentLightBrush, FontWeights.SemiBold);
            state.VerticalAlignment = VerticalAlignment.Center;
            return new IslandActivity { Key = "audio", Icon = icon, Title = n, Sub = kind != n ? kind : null, Right = state, Width = 380, Ms = 2600 };
        }

        // ------------------------------------------------------------ bateria
        static bool batInit, batAc;
        static int batPct;
        static void Battery()
        {
            if (!IslandLook.On("battery")) return;
            PowerStatus ps;
            if (!GetSystemPowerStatus(out ps) || ps.Flag == 128 || ps.Flag == 255 || ps.Percent > 100) return;   // desktop sem bateria
            bool ac = ps.AC == 1;
            int pct = ps.Percent;
            if (!batInit) { batInit = true; batAc = ac; batPct = pct; return; }
            if (ac && !batAc) Flash(BatteryAct(pct, true, "Carregando"));
            else if (!ac && batAc) Flash(BatteryAct(pct, false, "Na bateria"));
            else if (!ac && pct <= 10 && batPct > 10 && Island.Instance != null)
            {
                Sounds.Play("notice");
                Island.Instance.ShowToast("Bateria em " + pct + "%", "Conecte o carregador para não desligar", "\uE850", false, 10, 440);
            }
            else if (!ac && pct <= 20 && batPct > 20) Flash(BatteryAct(pct, false, "Bateria fraca"));
            batAc = ac; batPct = pct;
        }

        public static IslandActivity BatteryAct(int pct, bool charging, string title)
        {
            Brush c = charging ? Green : pct <= 20 ? Red : Theme.TextBrush;
            var val = Tab(pct + "%", 12.5, charging ? Green : pct <= 20 ? Red : Theme.TextBrush);
            return new IslandActivity { Key = "battery", Icon = BatteryIcon(pct, c, charging), Title = title, Right = val, Width = 262, Ms = pct <= 20 && !charging ? 4200 : 2600 };
        }

        // ------------------------------------------------------------ timer de foco
        static IslandActivity timerAct;
        public static IslandActivity TimerAct()
        {
            if (timerAct == null)
            {
                const double rs = 18;
                var host = new Grid { Width = 22, Height = 22 };
                host.Children.Add(new Ellipse { Width = rs, Height = rs, Stroke = Theme.B(0xFFFFFF, 40), StrokeThickness = 2.4 });
                var ring = new Path { Width = rs, Height = rs, Stroke = Theme.AccentLightBrush, StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                host.Children.Add(ring);
                var time = Tab("", 13.5, Theme.AccentLightBrush);
                var a = new IslandActivity { Key = "timer", Icon = host, Title = "Foco", Right = time, Width = 232 };
                a.Refresh = delegate
                {
                    var left = TimerWidget.EndsAt - DateTime.Now;
                    if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                    time.Text = ((int)left.TotalMinutes).ToString("00") + ":" + left.Seconds.ToString("00");
                    double tot = TimerWidget.Total.TotalSeconds;
                    ring.Data = Arc(rs, tot > 0 ? left.TotalSeconds / tot : 0, 2.4);
                    a.Sub = null;
                };
                timerAct = a;
            }
            timerAct.Refresh();
            return timerAct;
        }

        // ------------------------------------------------------------ proximo evento (contagem regressiva do Personalizar)
        static TimeSpan evLeft = TimeSpan.MinValue;
        static string evNotified15, evNotifiedNow;
        static IslandActivity evAct;
        static TextBlock evRight;

        static void Events()
        {
            DateTime when;
            if (!IslandLook.On("events") || !CountdownWidget.Target(out when)) { evLeft = TimeSpan.MinValue; return; }
            var prev = evLeft;
            evLeft = when - DateTime.Now;
            string id = (Config.S.CountdownLabel ?? "") + "|" + when.ToString("o");
            if (evLeft > TimeSpan.Zero && evLeft <= TimeSpan.FromMinutes(15) && evLeft > TimeSpan.FromMinutes(10) && evNotified15 != id)
            {
                evNotified15 = id;
                Flash(EventAct());
            }
            if (evLeft <= TimeSpan.Zero && prev > TimeSpan.Zero && evNotifiedNow != id && Island.Instance != null)
            {
                evNotifiedNow = id;
                Sounds.Play("notice");
                Island.Instance.ShowToast("Chegou a hora: " + EventLabel(), when.ToString("HH:mm") + " · contagem regressiva", "\uE787", false, 12, 460);
            }
        }

        static string EventLabel() { string l = (Config.S.CountdownLabel ?? "").Trim(); return l.Length > 0 ? l : "Evento"; }

        public static IslandActivity EventAct()
        {
            if (evAct == null)
            {
                evRight = Ui.Text("", 12, Theme.AccentLightBrush, FontWeights.SemiBold);
                evRight.VerticalAlignment = VerticalAlignment.Center;
                var a = new IslandActivity { Key = "event", Icon = Badge("\uE787", Theme.B(Theme.AccentRgb, 200), Brushes.White), Right = evRight, Width = 300, Ms = 4000 };
                a.Refresh = delegate
                {
                    a.Title = EventLabel();
                    int min = (int)Math.Max(1, Math.Ceiling(evLeft.TotalMinutes));
                    evRight.Text = "em " + min + " min";
                };
                evAct = a;
            }
            evAct.Refresh();
            return evAct;
        }

        // usado pelo --render-ui
        public static void FakeEvent(TimeSpan left) { evLeft = left; }
        public static void Fresh() { volAct = null; timerAct = null; evAct = null; dlAct = null; }

        // ------------------------------------------------------------ downloads
        static readonly string[] TempExt = { ".crdownload", ".part", ".partial", ".download", ".opdownload" };
        static readonly object dlGate = new object();
        static readonly Dictionary<string, long[]> dl = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);   // caminho -> [bytes, ticks do ultimo crescimento]
        static readonly Dictionary<string, DateTime> done = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static FileSystemWatcher watcher;
        static System.Threading.Timer dlTimer;
        static volatile int dlCount;
        static string dlName;
        static long dlBytes;
        static double dlSpeed;
        static DateTime dlGrewAt = DateTime.MinValue;
        static IslandActivity dlAct;

        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        static string DownloadsDir()
        {
            try
            {
                IntPtr p;
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0)
                {
                    string s = Marshal.PtrToStringUni(p);
                    Marshal.FreeCoTaskMem(p);
                    if (Directory.Exists(s)) return s;
                }
            }
            catch { }
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        static bool IsTemp(string path)
        {
            string e = System.IO.Path.GetExtension(path ?? "").ToLowerInvariant();
            return TempExt.Contains(e);
        }

        static void StartDownloads()
        {
            string dir = DownloadsDir();
            if (!Directory.Exists(dir)) return;
            watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 16384 };
            watcher.Created += delegate(object s, FileSystemEventArgs e) { if (IsTemp(e.FullPath)) Track(e.FullPath); };
            watcher.Renamed += delegate(object s, RenamedEventArgs e)
            {
                bool was = IsTemp(e.OldFullPath), now = IsTemp(e.FullPath);
                if (was) Untrack(e.OldFullPath);
                if (now) Track(e.FullPath);
                else if (was) Completed(e.FullPath);
            };
            watcher.Deleted += delegate(object s, FileSystemEventArgs e)
            {
                if (!IsTemp(e.FullPath)) return;
                bool had = Untrack(e.FullPath);
                if (!had) return;
                // Firefox apaga o .part e deixa o arquivo final no lugar
                string final = e.FullPath.Substring(0, e.FullPath.Length - System.IO.Path.GetExtension(e.FullPath).Length);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(800);
                    try { if (File.Exists(final) && new FileInfo(final).Length > 0) Completed(final); } catch { }
                });
            };
            watcher.EnableRaisingEvents = true;
            dlTimer = new System.Threading.Timer(delegate { Measure(); }, null, Timeout.Infinite, Timeout.Infinite);
        }

        static void Track(string path)
        {
            lock (dlGate)
            {
                if (!dl.ContainsKey(path)) dl[path] = new long[] { 0, DateTime.Now.Ticks };
                dlTimer.Change(300, 1000);
            }
        }

        static bool Untrack(string path)
        {
            lock (dlGate)
            {
                bool had = dl.Remove(path);
                if (dl.Count == 0) { dlTimer.Change(Timeout.Infinite, Timeout.Infinite); dlCount = 0; }
                return had;
            }
        }

        // roda no pool: so le o tamanho dos arquivos parciais
        static void Measure()
        {
            string name = null; long total = 0; double speed = 0; int count = 0; DateTime grew = DateTime.MinValue;
            lock (dlGate)
            {
                foreach (var kv in dl.ToList())
                {
                    long size;
                    try { var fi = new FileInfo(kv.Key); if (!fi.Exists) { dl.Remove(kv.Key); continue; } size = fi.Length; }
                    catch { continue; }
                    var st = kv.Value;
                    if (size > st[0])
                    {
                        speed += (size - st[0]);   // ~1 s entre medidas
                        st[0] = size;
                        st[1] = DateTime.Now.Ticks;
                    }
                    var at = new DateTime(st[1]);
                    if ((DateTime.Now - at).TotalSeconds > 20) continue;   // pausado ou abandonado: nao ocupa a Ilha
                    count++;
                    total += size;
                    if (at > grew) grew = at;
                    if (name == null) name = Clean(kv.Key);
                }
                if (dl.Count == 0) dlTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            dlName = name; dlBytes = total; dlSpeed = speed; dlGrewAt = grew; dlCount = count;
        }

        static string Clean(string path)
        {
            string n = System.IO.Path.GetFileName(path);
            if (IsTemp(n)) n = n.Substring(0, n.Length - System.IO.Path.GetExtension(n).Length);
            if (n.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Não confirmado", StringComparison.OrdinalIgnoreCase)) n = "Baixando arquivo";
            return n;
        }

        static void Completed(string path)
        {
            lock (dlGate)
            {
                DateTime t;
                if (done.TryGetValue(path, out t) && (DateTime.Now - t).TotalSeconds < 10) return;
                done[path] = DateTime.Now;
            }
            string f = path;
            Post(delegate
            {
                if (!IslandLook.On("downloads") || Island.Instance == null || Modes.Quiet) return;
                Sounds.Play("done");
                Island.Instance.ShowToast("Download concluído", System.IO.Path.GetFileName(f), "\uE896", false, 7, 470,
                    new ToastButton("Mostrar", false, delegate { try { Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch { } }),
                    new ToastButton("Abrir", true, delegate { AppIndex.Open(f, null); }));
            });
        }

        public static string Bytes(long b)
        {
            var br = new System.Globalization.CultureInfo("pt-BR");
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0", br) + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString(b >= 100L << 20 ? "0" : "0.0", br) + " MB";
            return Math.Max(1, b >> 10) + " KB";
        }

        public static IslandActivity DownloadAct()
        {
            if (dlAct == null)
            {
                var right = Ui.Text("", 11.5, Theme.SubBrush, FontWeights.SemiBold);
                right.VerticalAlignment = VerticalAlignment.Center;
                System.Windows.Documents.Typography.SetNumeralAlignment(right, FontNumeralAlignment.Tabular);
                var icon = Badge("\uE896", Theme.B(Theme.AccentRgb, 200), Brushes.White);
                var a = new IslandActivity { Key = "download", Icon = icon, Right = right, Width = 360 };
                a.Refresh = delegate
                {
                    int n = dlCount;
                    a.Title = n > 1 ? n + " downloads" : (dlName ?? "Baixando");
                    right.Text = Bytes(dlBytes) + (dlSpeed > 0 ? " · " + Bytes((long)dlSpeed) + "/s" : "");
                };
                dlAct = a;
            }
            dlAct.Refresh();
            return dlAct;
        }

        // usado pelo --render-ui
        public static void FakeDownload(string name, long bytes, double speed)
        {
            dlName = name; dlBytes = bytes; dlSpeed = speed; dlCount = 1; dlGrewAt = DateTime.Now;
        }

        // ------------------------------------------------------------ thread de audio: volume e dispositivo padrao
        static IIlhaEnum aEn;
        static IIlhaVolume aEp;
        static string aDevId;
        static float aLastLv = -1;
        static bool aLastMute;
        static int aK, aWait;

        // um passo do antigo laco de audio: volume a cada 120 ms, dispositivo padrao a cada ~1,8 s
        static void AudioTick()
        {
            if (aWait > 0) { aWait--; return; }
            try
            {
                bool wantVol = IslandLook.On("volume"), wantDev = IslandLook.On("audio");
                if (!wantVol && !wantDev) { aWait = 12; return; }
                if (aEn == null) aEn = (IIlhaEnum)new MMDeviceEnumeratorCo();
                if (aEp == null || aK % 15 == 0)
                {
                    IIlhaDevice dev;
                    if (aEn.GetDefaultAudioEndpoint(0, 1, out dev) == 0 && dev != null)
                    {
                        string id;
                        dev.GetId(out id);
                        if (id != aDevId || aEp == null)
                        {
                            Guid iid = typeof(IIlhaVolume).GUID;
                            object o;
                            aEp = dev.Activate(ref iid, 0x17, IntPtr.Zero, out o) == 0 ? (IIlhaVolume)o : null;
                            if (aDevId != null && id != aDevId && wantDev)
                            {
                                string name = FriendlyName(dev);
                                Post(delegate { Flash(AudioDevice(name)); });
                            }
                            aDevId = id;
                            aLastLv = -1;
                        }
                    }
                }
                aK++;
                if (aEp != null)
                {
                    float lv; bool mu;
                    aEp.GetMasterVolumeLevelScalar(out lv);
                    aEp.GetMute(out mu);
                    if (aLastLv >= 0 && wantVol && (Math.Abs(lv - aLastLv) > 0.004 || mu != aLastMute))
                    {
                        float l = lv; bool m = mu;
                        Post(delegate { OnVolume(l, m); });
                    }
                    aLastLv = lv; aLastMute = mu;
                }
            }
            catch (Exception)
            {
                // sem ReleaseComObject: o RCW e compartilhado com o resto do processo
                aEp = null; aEn = null; aLastLv = -1;
                aWait = 16;   // ~2 s
            }
        }

        static void OnVolume(float level, bool muted)
        {
            // mudou pelo mixer do Dock: o proprio Dock ja mostra, nao repete aqui em cima
            if (GlassPopup.IsOpen) return;
            try { if (DockWindow.Instance != null && DockWindow.Instance.IsMouseOver) return; } catch { }
            Flash(Volume(level, muted));
        }

        static string FriendlyName(IIlhaDevice dev)
        {
            IIlhaProps store = null;
            try
            {
                if (dev.OpenPropertyStore(0, out store) != 0 || store == null) return null;
                var key = new IlhaPropKey { Fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
                var pv = new IlhaPropVariant();
                if (store.GetValue(ref key, out pv) != 0) return null;
                string s = pv.Vt == 31 && pv.P != IntPtr.Zero ? Marshal.PtrToStringUni(pv.P) : null;
                PropVariantClear(ref pv);
                return s;
            }
            catch { return null; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref IlhaPropVariant pv);
    }

    // ------------------------------------------------------------ Core Audio (copia minima so da Ilha, para nao depender do Volume.cs)
    // o enumerador usa a classe MMDeviceEnumeratorCo de Volume.cs: duas classes [ComImport] com o mesmo CLSID
    // fazem o .NET devolver o tipo errado e quebram a outra (o widget de volume ficava "mudo")

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IIlhaEnum
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IIlhaDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IIlhaDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        int OpenPropertyStore(int access, out IIlhaProps store);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IIlhaProps
    {
        int GetCount(out int n);
        int GetAt(int i, out IlhaPropKey key);
        int GetValue(ref IlhaPropKey key, out IlhaPropVariant pv);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IlhaPropKey { public Guid Fmt; public int Pid; }

    [StructLayout(LayoutKind.Sequential)]
    struct IlhaPropVariant { public ushort Vt, R1, R2, R3; public IntPtr P; public IntPtr P2; }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IIlhaVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float db, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float db);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        int GetChannelVolumeLevel(uint ch, out float db);
        int GetChannelVolumeLevelScalar(uint ch, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
