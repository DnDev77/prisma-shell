using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;

namespace Prisma
{
    // Leitura de desempenho pelos contadores nativos do Windows (PDH): uso de GPU 3D, VRAM e CPU. So roda enquanto o painel esta na tela.
    public static class Perf
    {
        [StructLayout(LayoutKind.Sequential)] struct FMTVALUE { public uint CStatus; public double Value; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr c, uint fmt, IntPtr type, out FMTVALUE v);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
        const uint DOUBLE = 0x200, NOCAP = 0x8000, MORE = 0x800007D2;

        static IntPtr query, gpu, vram, cpu;
        static DateTime opened;
        public static double Gpu = -1, Cpu = -1, VramGb = -1, RamGb, RamTotalGb;

        public static void Sample()
        {
            try
            {
                if (query == IntPtr.Zero || (DateTime.Now - opened).TotalSeconds > 30) Open();
                PdhCollectQueryData(query);
                FMTVALUE v;
                if (cpu != IntPtr.Zero && PdhGetFormattedCounterValue(cpu, DOUBLE | NOCAP, IntPtr.Zero, out v) == 0) Cpu = Math.Min(100, v.Value);
                var g = Array(gpu);
                if (g != null) Gpu = Math.Min(100, g.GroupBy(x => Luid(x.Key)).Select(x => x.Sum(y => y.Value)).DefaultIfEmpty(0).Max());
                var m = Array(vram);
                if (m != null) VramGb = m.GroupBy(x => Luid(x.Key)).Select(x => x.Sum(y => y.Value)).DefaultIfEmpty(0).Max() / 1073741824.0;
                var ms = new MEMORYSTATUSEX();
                ms.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (Native.GlobalMemoryStatusEx(ref ms)) { RamTotalGb = ms.ullTotalPhys / 1073741824.0; RamGb = (ms.ullTotalPhys - ms.ullAvailPhys) / 1073741824.0; }
            }
            catch (Exception ex) { Log.Write("perf: " + ex.Message); }
        }

        static void Open()
        {
            Close();
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) { query = IntPtr.Zero; return; }
            opened = DateTime.Now;
            PdhAddEnglishCounter(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out gpu);
            PdhAddEnglishCounter(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out vram);
            if (PdhAddEnglishCounter(query, @"\Processor Information(_Total)\% Processor Utility", IntPtr.Zero, out cpu) != 0)
                PdhAddEnglishCounter(query, @"\Processor(_Total)\% Processor Time", IntPtr.Zero, out cpu);
            PdhCollectQueryData(query);
            Thread.Sleep(120);
        }

        public static void Close()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = gpu = vram = cpu = IntPtr.Zero;
        }

        static string Luid(string inst)
        {
            int i = inst.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return inst;
            int j = inst.IndexOf("_phys", i, StringComparison.OrdinalIgnoreCase);
            return j > i ? inst.Substring(i, j - i) : inst.Substring(i);
        }

        static List<KeyValuePair<string, double>> Array(IntPtr counter)
        {
            if (counter == IntPtr.Zero) return null;
            uint size = 0, count;
            uint r = PdhGetFormattedCounterArray(counter, DOUBLE | NOCAP, ref size, out count, IntPtr.Zero);
            if (r != MORE || size == 0) return null;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(counter, DOUBLE | NOCAP, ref size, out count, buf) != 0) return null;
                var list = new List<KeyValuePair<string, double>>();
                int item = IntPtr.Size + 16;
                for (int i = 0; i < count; i++)
                {
                    IntPtr p = new IntPtr(buf.ToInt64() + i * item);
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p));
                    uint status = (uint)Marshal.ReadInt32(p, IntPtr.Size);
                    double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, IntPtr.Size + 8));
                    if (status == 0 || status == 1) list.Add(new KeyValuePair<string, double>(name ?? "", val));
                }
                return list;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }

    // Painel discreto no topo enquanto um jogo esta em tela cheia (janela sem borda). Nao recebe cliques.
    public class GameHud : Window
    {
        static GameHud inst;
        static Thread worker;
        static volatile bool running;
        readonly TextBlock clock, gpu, cpu, ram, vram;
        readonly StackPanel row;

        public static void Update(bool fullscreen)
        {
            bool want = Config.S.GameHud && fullscreen && IsGameForeground();
            if (want)
            {
                if (inst == null) inst = new GameHud();
                if (!inst.IsVisible) { inst.Place(); inst.Show(); Start(); }
            }
            else if (inst != null && inst.IsVisible) { inst.Hide(); running = false; }
        }

        static readonly string[] NotGames = { "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "vlc", "mpc-hc64", "mpc-hc", "mpc-be64", "potplayermini64", "potplayer", "mpv", "wmplayer", "applicationframehost", "code", "cursor", "windowsterminal", "explorer", "obs64", "discord", "spotify", "powerpnt", "acrobat", "sumatrapdf", "msedgewebview2", "teams", "ms-teams", "zoom", "devenv", "rider64", "idea64", "blender", "photoshop", "premiere", "afterfx", "resolve" };

        public static bool IsGameForeground()
        {
            IntPtr fg = Native.GetForegroundWindow();
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            string exe = Native.ProcessPath(pid);
            if (exe == null) return false;
            if (Games.IsGamePath(exe)) return true;
            string n = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            if (NotGames.Contains(n)) return false;
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (exe.StartsWith(win, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        static void Start()
        {
            running = true;
            if (worker != null && worker.IsAlive) return;
            worker = new Thread(delegate()
            {
                while (running)
                {
                    Perf.Sample();
                    App.UI(delegate { if (inst != null && inst.IsVisible) inst.Refresh(); });
                    Thread.Sleep(1000);
                }
                Perf.Close();
            });
            worker.IsBackground = true;
            worker.Priority = ThreadPriority.BelowNormal;
            worker.Start();
        }

        GameHud()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Prisma HUD";
            FontFamily = Theme.Font;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            clock = Value(); gpu = Value(); cpu = Value(); ram = Value(); vram = Value();
            row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 6, 14, 7) };
            row.Children.Add(Dot());
            row.Children.Add(Ui.M(clock, 7, 0, 0, 0));
            row.Children.Add(Sep()); row.Children.Add(Label("GPU")); row.Children.Add(gpu);
            row.Children.Add(Sep()); row.Children.Add(Label("CPU")); row.Children.Add(cpu);
            row.Children.Add(Sep()); row.Children.Add(Label("RAM")); row.Children.Add(ram);
            row.Children.Add(Sep()); row.Children.Add(Label("VRAM")); row.Children.Add(vram);
            Content = new Border { Child = row, CornerRadius = new CornerRadius(13), Background = Theme.B(0x07060B, 200), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1), Margin = new Thickness(0, 8, 0, 0) };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20 /* WS_EX_TRANSPARENT */);
                WindowTracker.Own.Add(h);
            };
            SizeChanged += delegate { if (!IsVisible) return; RECT wk; RECT mn = Native.PrimaryMonitor(out wk); Left = (mn.Left + mn.Width / 2.0) / App.Scale - ActualWidth / 2; };
            Refresh();
        }

        static TextBlock Value()
        {
            var t = Ui.Text("n/d", 12.5, Theme.TextBrush, FontWeights.SemiBold);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        static TextBlock Label(string s) { var t = Ui.Text(s, 10.5, Theme.AccentLightBrush, FontWeights.Bold); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 1, 6, 0); return t; }
        static UIElement Sep() { return new Border { Width = 1, Height = 12, Background = Theme.B(0xFFFFFF, 40), Margin = new Thickness(11, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center }; }
        static UIElement Dot() { return new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Theme.AccentLightBrush, VerticalAlignment = VerticalAlignment.Center }; }

        void Place()
        {
            UpdateLayout();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Left = (mon.Left + mon.Width / 2.0) / s - Math.Max(320, DesiredSize.Width) / 2;
            Top = mon.Top / s;
        }

        void Refresh()
        {
            var br = new CultureInfo("pt-BR");
            clock.Text = DateTime.Now.ToString("HH:mm");
            gpu.Text = Perf.Gpu >= 0 ? Math.Round(Perf.Gpu) + "%" : "n/d";
            cpu.Text = Perf.Cpu >= 0 ? Math.Round(Perf.Cpu) + "%" : "n/d";
            ram.Text = Perf.RamTotalGb > 0 ? Perf.RamGb.ToString("0.0", br) + " GB" : "n/d";
            vram.Text = Perf.VramGb >= 0 ? Perf.VramGb.ToString("0.0", br) + " GB" : "n/d";
        }

        public static FrameworkElement SnapContent()
        {
            Perf.Gpu = 87; Perf.Cpu = 41; Perf.RamGb = 9.1; Perf.RamTotalGb = 16; Perf.VramGb = 5.2;
            var w = new GameHud();
            w.Refresh();
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            return c;
        }
    }
}
