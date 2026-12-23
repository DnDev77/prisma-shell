using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Radios = Windows.Devices.Radios;
using WF = Windows.Foundation;

namespace Prisma
{
    // ------------------------------------------------------------------ controles do sistema (sem UI)
    // Wi-Fi e Bluetooth pelos radios do WinRT, brilho por WMI (notebook) ou DDC/CI (monitor externo),
    // luz noturna por rampa de gama, planos de energia pelo powrprof e microfone pelo Core Audio.
    // Tudo que pode demorar (DDC/CI, WMI, WLAN) roda fora da thread da interface.
    public static class SysCtl
    {
        // adaptador IAsyncOperation -> Task (o csc do .NET 4.8 nao acha o GetAwaiter do WinRT)
        static Task<T> W<T>(WF.IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(WF.IAsyncOperation<T> o, WF.AsyncStatus st)
            {
                try
                {
                    if (st == WF.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else tcs.TrySetException(new InvalidOperationException("WinRT " + st));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            };
            return tcs.Task;
        }

        // ------------------------------------------------------------ radios
        static Radios.Radio wifiRadio, btRadio;
        static bool radiosLoaded;

        public static bool HasWifi { get { return wifiRadio != null; } }
        public static bool HasBluetooth { get { return btRadio != null; } }
        public static bool WifiOn { get { try { return wifiRadio != null && wifiRadio.State == Radios.RadioState.On; } catch { return false; } } }
        public static bool BluetoothOn { get { try { return btRadio != null && btRadio.State == Radios.RadioState.On; } catch { return false; } } }

        public static async Task LoadRadios()
        {
            if (radiosLoaded) return;
            try
            {
                await W(Radios.Radio.RequestAccessAsync());
                var list = await W(Radios.Radio.GetRadiosAsync());
                foreach (var r in list)
                {
                    if (r.Kind == Radios.RadioKind.WiFi && wifiRadio == null) wifiRadio = r;
                    else if (r.Kind == Radios.RadioKind.Bluetooth && btRadio == null) btRadio = r;
                }
                radiosLoaded = true;
            }
            catch (Exception ex) { Log.Write("radios: " + ex.Message); radiosLoaded = true; }
        }

        public static async Task<bool> SetRadio(bool wifi, bool on)
        {
            var r = wifi ? wifiRadio : btRadio;
            if (r == null) return false;
            try
            {
                var st = await W(r.SetStateAsync(on ? Radios.RadioState.On : Radios.RadioState.Off));
                return st == Radios.RadioAccessStatus.Allowed;
            }
            catch (Exception ex) { Log.Write("radio: " + ex.Message); return false; }
        }

        // ------------------------------------------------------------ rede (nome da Wi-Fi ou cabo)
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint ver, IntPtr res, out uint negotiated, out IntPtr h);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h, IntPtr res);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr h, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr h, ref Guid iface, int opcode, IntPtr res, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        // devolve "nome da rede", "Cabo conectado" ou null; signal 0..100 (so Wi-Fi)
        public static string Network(out int signal)
        {
            signal = -1;
            IntPtr h = IntPtr.Zero;
            try
            {
                uint ver;
                if (WlanOpenHandle(2, IntPtr.Zero, out ver, out h) == 0)
                {
                    IntPtr list;
                    if (WlanEnumInterfaces(h, IntPtr.Zero, out list) == 0)
                    {
                        try
                        {
                            int n = Marshal.ReadInt32(list);
                            for (int i = 0; i < n; i++)
                            {
                                // WLAN_INTERFACE_INFO: GUID (16) + nome (512) + estado (4)
                                IntPtr item = new IntPtr(list.ToInt64() + 8 + i * 532);
                                var g = (Guid)Marshal.PtrToStructure(item, typeof(Guid));
                                int state = Marshal.ReadInt32(item, 16 + 512);
                                if (state != 1) continue; // wlan_interface_state_connected
                                int size; IntPtr data;
                                if (WlanQueryInterface(h, ref g, 7, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) continue;
                                try
                                {
                                    // WLAN_CONNECTION_ATTRIBUTES: estado, modo, perfil (WCHAR[256]), associacao...
                                    string name = Marshal.PtrToStringUni(new IntPtr(data.ToInt64() + 8));
                                    if (size >= 576) signal = Marshal.ReadInt32(data, 572);
                                    if (!string.IsNullOrEmpty(name)) return name;
                                }
                                finally { WlanFreeMemory(data); }
                            }
                        }
                        finally { WlanFreeMemory(list); }
                    }
                }
            }
            catch (Exception ex) { Log.Write("wlan: " + ex.Message); }
            finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                    if (ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet && ni.Description.IndexOf("virtual", StringComparison.OrdinalIgnoreCase) < 0 && ni.Description.IndexOf("hyper-v", StringComparison.OrdinalIgnoreCase) < 0)
                        return "Cabo conectado";
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------ brilho
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc; }
        delegate bool MonitorEnumProc(IntPtr mon, IntPtr hdc, ref RECT r, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc fn, IntPtr data);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr mon, out uint n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr mon, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint v);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PHYSICAL_MONITOR[] arr);

        static int brightKind = -1;            // -1 nao testado, 0 sem suporte, 1 WMI, 2 DDC/CI
        public static int Brightness = -1;     // 0..100
        static readonly object brightGate = new object();
        static int pendingBright = -1;
        static AutoResetEvent brightWake;

        public static bool BrightnessKnown { get { return brightKind >= 0; } }
        public static bool HasBrightness { get { return brightKind > 0; } }

        // le o brilho atual (pode levar ~100 ms por monitor com DDC/CI): chame fora da thread da interface
        public static void ReadBrightness()
        {
            lock (brightGate)
            {
                if (brightKind == -1 || brightKind == 1)
                {
                    try
                    {
                        using (var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                            foreach (ManagementObject o in s.Get()) { Brightness = Convert.ToInt32(o["CurrentBrightness"]); brightKind = 1; return; }
                    }
                    catch { }
                }
                int found = -1;
                ForEachPhysical(delegate(IntPtr h)
                {
                    uint min, cur, max;
                    if (found < 0 && GetMonitorBrightness(h, out min, out cur, out max) && max > min)
                        found = (int)Math.Round((cur - min) * 100.0 / (max - min));
                });
                if (found >= 0) { Brightness = found; brightKind = 2; }
                else brightKind = 0;
            }
        }

        static void ForEachPhysical(Action<IntPtr> fn)
        {
            var mons = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr m, IntPtr dc, ref RECT r, IntPtr d) { mons.Add(m); return true; }, IntPtr.Zero);
            foreach (var m in mons)
            {
                uint n;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m, out n) || n == 0) continue;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(m, n, arr)) continue;
                try { foreach (var p in arr) fn(p.h); }
                finally { DestroyPhysicalMonitors(n, arr); }
            }
        }

        // pede um novo brilho; um trabalhador aplica so o ultimo valor (arrastar o controle nao enfileira)
        public static void SetBrightness(int v)
        {
            v = Math.Max(0, Math.Min(100, v));
            Brightness = v;
            pendingBright = v;
            if (brightWake == null)
            {
                brightWake = new AutoResetEvent(false);
                var t = new Thread(BrightLoop) { IsBackground = true, Name = "prisma-brilho", Priority = ThreadPriority.BelowNormal };
                t.Start();
            }
            brightWake.Set();
        }

        static void BrightLoop()
        {
            while (true)
            {
                brightWake.WaitOne();
                int v = Interlocked.Exchange(ref pendingBright, -1);
                if (v < 0) continue;
                lock (brightGate)
                {
                    try
                    {
                        if (brightKind == 1)
                        {
                            using (var c = new ManagementClass(@"root\WMI", "WmiMonitorBrightnessMethods", null))
                                foreach (ManagementObject o in c.GetInstances()) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v });
                        }
                        else if (brightKind == 2)
                        {
                            ForEachPhysical(delegate(IntPtr h)
                            {
                                uint min, cur, max;
                                if (GetMonitorBrightness(h, out min, out cur, out max) && max > min) SetMonitorBrightness(h, (uint)(min + (max - min) * v / 100.0));
                            });
                        }
                    }
                    catch (Exception ex) { Log.Write("brilho: " + ex.Message); }
                }
            }
        }

        // ------------------------------------------------------------ planos de energia
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr sub, IntPtr setting, uint flags, uint index, ref Guid buf, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, byte[] buf, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        public class PowerPlan { public Guid Id; public string Name, Short; }

        static readonly Dictionary<string, string> KnownPlans = new Dictionary<string, string>
        {
            { "a1841308-3541-4fab-bc81-f71556f20b4a", "Economia" },
            { "381b4222-f694-41f0-9685-ff5bb260df2e", "Equilibrado" },
            { "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "Desempenho" },
            { "e9a42b02-d5df-448d-aa00-03f14749eb61", "Máximo" }
        };

        public static List<PowerPlan> PowerPlans()
        {
            var res = new List<PowerPlan>();
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    var g = Guid.Empty; uint size = 16;
                    if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /* ACCESS_SCHEME */, i, ref g, ref size) != 0) break;
                    uint n = 0;
                    PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref n);
                    string name = "";
                    if (n > 0) { var b = new byte[n]; if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref n) == 0) name = Encoding.Unicode.GetString(b).TrimEnd('\0'); }
                    string sh;
                    if (!KnownPlans.TryGetValue(g.ToString(), out sh))
                    {
                        sh = name;
                        if (name.IndexOf("ximo", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("ultimate", StringComparison.OrdinalIgnoreCase) >= 0) sh = "Máximo";
                    }
                    res.Add(new PowerPlan { Id = g, Name = name, Short = sh });
                }
            }
            catch (Exception ex) { Log.Write("energia: " + ex.Message); }
            // ordem natural: economia -> equilibrado -> desempenho -> outros
            string[] order = { "Economia", "Equilibrado", "Desempenho", "Máximo" };
            return res.OrderBy(p => { int k = Array.IndexOf(order, p.Short); return k < 0 ? 9 : k; }).Take(4).ToList();
        }

        public static Guid ActivePlan()
        {
            try
            {
                IntPtr p;
                if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return Guid.Empty;
                var g = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                LocalFree(p);
                return g;
            }
            catch { return Guid.Empty; }
        }

        public static bool SetPlan(Guid g) { try { return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0; } catch { return false; } }

        // ------------------------------------------------------------ microfone
        static IAudioEndpointVolume Mic()
        {
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(1 /* eCapture */, 0 /* eConsole */, out dev) != 0 || dev == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                return dev.Activate(ref iid, 0x17, IntPtr.Zero, out o) == 0 ? (IAudioEndpointVolume)o : null;
            }
            catch { return null; }
        }

        public static bool HasMic { get { var m = Mic(); if (m == null) return false; Marshal.ReleaseComObject(m); return true; } }

        public static bool MicMuted
        {
            get
            {
                var m = Mic();
                if (m == null) return false;
                try { bool v; m.GetMute(out v); return v; } catch { return false; }
                finally { Marshal.ReleaseComObject(m); }
            }
            set
            {
                var m = Mic();
                if (m == null) return;
                var g = Guid.Empty;
                try { m.SetMute(value, ref g); } catch { }
                finally { Marshal.ReleaseComObject(m); }
            }
        }

        // ------------------------------------------------------------ nao perturbe
        public static event Action Changed;
        public static void Raise() { var h = Changed; if (h != null) h(); }

        public static void SetDoNotDisturb(bool on)
        {
            Config.S.DoNotDisturb = on;
            Config.Save();
            Raise();
        }
    }

    // ------------------------------------------------------------------ luz noturna
    // Rampa de gama em todos os monitores (como o f.lux): funciona em qualquer placa e no Windows 10,
    // sem mexer na luz noturna do Windows. Reaplica a cada 30 s porque jogos, UAC e troca de resolucao zeram a rampa.
    public static class NightLight
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, uint i, ref DISPLAY_DEVICE dd, uint flags);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr init);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] ramp);

        static DispatcherTimer timer;
        static bool applied, lastAutoWanted, autoInit;
        public static bool Failed;

        public static void Start()
        {
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += delegate { Tick(); };
            timer.Start();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { App.UI(Apply); };
            Tick();
        }

        static bool AutoWindow { get { int h = DateTime.Now.Hour; return h >= 19 || h < 7; } }

        static void Tick()
        {
            if (Config.S.NightLightAuto)
            {
                bool want = AutoWindow;
                // so muda nas viradas de horario: ligar/desligar na mao continua valendo ate a proxima virada
                if (!autoInit || want != lastAutoWanted)
                {
                    autoInit = true; lastAutoWanted = want;
                    if (Config.S.NightLight != want) { Config.S.NightLight = want; Config.Save(); SysCtl.Raise(); }
                }
            }
            else autoInit = false;
            Apply();
        }

        public static void Set(bool on)
        {
            Config.S.NightLight = on;
            Config.Save();
            Apply();
            SysCtl.Raise();
        }

        public static void SetLevel(int level)
        {
            Config.S.NightLightLevel = Math.Max(5, Math.Min(100, level));
            if (Config.S.NightLight) Apply();
        }

        public static void Apply()
        {
            if (App.RenderOnly) return;
            if (Config.S.NightLight) { Ramp(Config.S.NightLightLevel / 100.0); applied = true; }
            else if (applied) { Ramp(0); applied = false; }
        }

        // ao sair: devolve a rampa neutra
        public static void Reset() { if (applied) { Ramp(0); applied = false; } }

        static void Ramp(double t)
        {
            // ~6500 K -> ~3400 K no maximo (limite que o Windows aceita sem mexer no registro)
            double g = 1 - 0.20 * t, b = 1 - 0.45 * t;
            var ramp = new ushort[768];
            for (int i = 0; i < 256; i++)
            {
                ramp[i] = (ushort)(i * 257);
                ramp[256 + i] = (ushort)(i * 257 * g);
                ramp[512 + i] = (ushort)(i * 257 * b);
            }
            bool any = false, ok = false;
            var dd = new DISPLAY_DEVICE();
            dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++)
            {
                if ((dd.StateFlags & 1) != 0) // ATTACHED_TO_DESKTOP
                {
                    any = true;
                    IntPtr dc = CreateDC(null, dd.DeviceName, null, IntPtr.Zero);
                    if (dc != IntPtr.Zero) { if (SetDeviceGammaRamp(dc, ramp)) ok = true; DeleteDC(dc); }
                }
                dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            }
            bool failed = any && !ok && t > 0;
            if (failed && !Failed) Log.Write("luz noturna: o driver recusou a rampa de gama");
            Failed = failed;
        }
    }

    // ------------------------------------------------------------------ Central de controle (Win+A)
    public class ControlCenter : Window
    {
        static ControlCenter inst;
        const double W = 372, M = 18;
        readonly bool snap;
        Grid root;
        StackPanel body;
        bool closing;

        public static bool IsOpen { get { return inst != null && inst.IsVisible; } }

        public static void Toggle()
        {
            if (IsOpen) { inst.Dismiss(); return; }
            Open();
        }

        public static void Open()
        {
            if (!Config.S.ControlCenter) return;
            if (inst != null && inst.IsVisible) { inst.Activate(); return; }
            if (inst != null) { try { inst.Close(); } catch { } }
            inst = new ControlCenter(false);
            inst.ShowPanel();
        }

        ControlCenter(bool forSnap)
        {
            snap = forSnap;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
            Title = "Prisma Central de controle"; FontFamily = Theme.Font; UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Width = W + M * 2;
            SizeToContent = SizeToContent.Height;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.AddExStyle(h, Native.WS_EX_TOOLWINDOW);
                WindowTracker.Own.Add(h);
            };
            Deactivated += delegate { if (!closing) Dismiss(); };
            PreviewKeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } };
            SysCtl.Changed += OnChanged;
            Closed += delegate { SysCtl.Changed -= OnChanged; };
        }

        void OnChanged() { if (IsVisible && !closing) Rebuild(); }

        void ShowPanel()
        {
            RECT work;
            Native.PrimaryMonitor(out work);
            double s = App.Scale;
            Left = work.Right / s - Width + 4;
            Top = work.Top / s + 4;
            body = BuildBody();
            root = Frame(body);
            Content = root;
            Show();
            Activate();
            Sounds.Play("open");
            root.Opacity = 0;
            var st = new ScaleTransform(0.96, 0.96, W + M, 0);
            var tt = new TranslateTransform(0, -8);
            var tg = new TransformGroup(); tg.Children.Add(st); tg.Children.Add(tt);
            root.RenderTransform = tg;
            root.BeginAnimation(OpacityProperty, Ui.Anim(1, 160, Ui.EaseOut));
            st.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 260, Ui.Spring));
            st.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 260, Ui.Spring));
            tt.BeginAnimation(TranslateTransform.YProperty, Ui.Anim(0, 260, Ui.EaseOut));
            LoadAsync();
        }

        // fundo de vidro: recorte desfocado da tela atras do painel (medido antes de mostrar)
        Grid Frame(FrameworkElement content)
        {
            content.Measure(new Size(W, double.PositiveInfinity));
            double h = Math.Max(120, content.DesiredSize.Height);
            double s = App.Scale;
            System.Windows.Media.Imaging.BitmapSource shot = snap ? null : Glass.Snapshot((int)((Left + M) * s), (int)((Top + M) * s), (int)(W * s), (int)(h * s));
            var panel = GlassPanel.Build(shot, 24, Theme.C(0x0E0D14, 168), content);
            panel.Width = W;
            var host = new Grid { Margin = new Thickness(M), VerticalAlignment = VerticalAlignment.Top };
            host.Children.Add(new Border { Child = panel, Effect = Ui.Shadow(34, 10, 0.5) });
            return host;
        }

        void Rebuild()
        {
            if (root == null) return;
            var panel = ((Border)root.Children[0]).Child as Grid;
            if (panel == null) return;
            panel.Children.Remove(body);
            body = BuildBody();
            panel.Children.Add(body);
        }

        void Dismiss()
        {
            if (closing) return;
            closing = true;
            var a = Ui.Anim(0, 120, Ui.EaseOut);
            a.Completed += delegate { try { Close(); } catch { } if (inst == this) inst = null; };
            if (root != null) root.BeginAnimation(OpacityProperty, a); else Close();
        }

        // estado lido em segundo plano: rede, brilho; radios pelo WinRT
        string net; int netSignal = -1;
        List<SysCtl.PowerPlan> plans;
        Guid activePlan;
        bool micMuted, hasMic;

        async void LoadAsync()
        {
            plans = SysCtl.PowerPlans();
            activePlan = SysCtl.ActivePlan();
            hasMic = SysCtl.HasMic;
            micMuted = SysCtl.MicMuted;
            Rebuild();
            await SysCtl.LoadRadios();
            if (closing) return;
            Rebuild();
            var t = new Thread(delegate()
            {
                int sig;
                string n = SysCtl.Network(out sig);
                App.UI(delegate { net = n; netSignal = sig; if (!closing) Rebuild(); });
                SysCtl.ReadBrightness();
                App.UI(delegate { if (!closing) Rebuild(); });
            });
            t.IsBackground = true;
            t.Start();
        }

        // ------------------------------------------------------------ conteudo
        StackPanel BuildBody()
        {
            var col = new StackPanel { Margin = new Thickness(14, 14, 14, 12) };

            // radios
            var radios = new Grid();
            radios.ColumnDefinitions.Add(new ColumnDefinition());
            radios.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            radios.ColumnDefinitions.Add(new ColumnDefinition());
            bool wOn = snap || SysCtl.WifiOn;
            string wSub = snap ? "Prisma 5G" : (net ?? (SysCtl.HasWifi ? (wOn ? "Sem conexão" : "Desligado") : "Sem adaptador"));
            var wifi = BigTile(SignalGlyph(snap ? 90 : netSignal, net), "Wi-Fi", wSub, wOn || (net != null && !SysCtl.HasWifi), delegate
            {
                if (!SysCtl.HasWifi) { Settings("ms-availablenetworks:"); return; }
                ToggleRadio(true, !SysCtl.WifiOn);
            }, delegate { Settings("ms-availablenetworks:"); });
            radios.Children.Add(wifi);
            bool bOn = snap || SysCtl.BluetoothOn;
            var bt = BigTile("\uE702", "Bluetooth", snap ? "Ligado" : (SysCtl.HasBluetooth ? (bOn ? "Ligado" : "Desligado") : "Sem adaptador"), bOn, delegate
            {
                if (!SysCtl.HasBluetooth) { Settings("ms-settings:bluetooth"); return; }
                ToggleRadio(false, !SysCtl.BluetoothOn);
            }, delegate { Settings("ms-settings:bluetooth"); });
            Grid.SetColumn(bt, 2);
            radios.Children.Add(bt);
            col.Children.Add(radios);

            // atalhos pequenos
            var small = new UniformGrid { Columns = 4, Margin = new Thickness(0, 10, 0, 0) };
            small.Children.Add(SmallTile("\uE708", "Não perturbe", Config.S.DoNotDisturb, delegate { SysCtl.SetDoNotDisturb(!Config.S.DoNotDisturb); }));
            small.Children.Add(SmallTile("\uE793", "Luz noturna", Config.S.NightLight, delegate { NightLight.Set(!Config.S.NightLight); }));
            bool mm = snap ? false : micMuted;
            small.Children.Add(SmallTile(mm ? "\uEC54" : "\uE720", mm ? "Mic mudo" : "Microfone", snap || (hasMic && !mm), delegate
            {
                if (!hasMic) { Settings("ms-settings:sound"); return; }
                SysCtl.MicMuted = !micMuted; micMuted = SysCtl.MicMuted; Rebuild();
            }));
            small.Children.Add(SmallTile("\uE7FC", "Modo Jogo", Modes.Quiet, delegate { Dismiss(); if (Modes.Quiet) Modes.Normal(); else Modes.Game(); }));
            col.Children.Add(small);

            // brilho (some quando o monitor nao aceita DDC/CI)
            if (snap || SysCtl.HasBrightness || !SysCtl.BrightnessKnown)
            {
                col.Children.Add(Label("Tela"));
                int bv = snap ? 72 : (SysCtl.Brightness < 0 ? 50 : SysCtl.Brightness);
                var sl = Slider("\uE706", bv / 100.0, delegate(double v) { SysCtl.SetBrightness((int)Math.Round(v * 100)); });
                if (!snap && !SysCtl.BrightnessKnown) sl.Opacity = 0.45;
                col.Children.Add(sl);
            }
            if (Config.S.NightLight)
            {
                var warm = Slider("\uE793", Config.S.NightLightLevel / 100.0, delegate(double v) { NightLight.SetLevel((int)Math.Round(v * 100)); }, true);
                warm.Margin = new Thickness(0, 8, 0, 0);
                warm.MouseLeftButtonUp += delegate { Config.Save(); };
                col.Children.Add(warm);
                if (NightLight.Failed) col.Children.Add(Ui.M(Ui.Text("O driver de vídeo recusou o ajuste de cor.", 11, Theme.WeakBrush, FontWeights.Normal), 4, 6, 0, 0));
            }

            // som
            col.Children.Add(Label("Som"));
            float lvl; bool muted;
            if (snap) { lvl = 0.6f; muted = false; } else if (!Audio.Read(out lvl, out muted)) lvl = 0;
            col.Children.Add(Slider(muted ? "\uE74F" : "\uE767", muted ? 0 : lvl, delegate(double v) { Audio.SetLevel((float)v); }));

            // energia
            var pl = snap ? new List<SysCtl.PowerPlan> { new SysCtl.PowerPlan { Short = "Economia" }, new SysCtl.PowerPlan { Short = "Equilibrado", Id = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e") }, new SysCtl.PowerPlan { Short = "Desempenho" } } : plans;
            Guid act = snap ? new Guid("381b4222-f694-41f0-9685-ff5bb260df2e") : activePlan;
            if (pl != null && pl.Count > 1)
            {
                col.Children.Add(Label("Energia"));
                var seg = new UniformGrid { Rows = 1 };
                var segHost = new Border { CornerRadius = new CornerRadius(14), Background = Theme.B(0xFFFFFF, 14), Padding = new Thickness(3), Child = seg };
                foreach (var p in pl)
                {
                    var plan = p;
                    bool on = plan.Id == act;
                    var t = Ui.Text(plan.Short, 12, on ? Theme.TextBrush : Theme.SubBrush, on ? FontWeights.SemiBold : FontWeights.Medium);
                    t.HorizontalAlignment = HorizontalAlignment.Center;
                    t.ToolTip = plan.Name;
                    var b = Ui.Button(t, 11, on ? Theme.B(Theme.AccentRgb, 200) : Brushes.Transparent, on ? Theme.B(Theme.AccentRgb, 220) : Theme.B(0xFFFFFF, 16), delegate
                    {
                        if (SysCtl.SetPlan(plan.Id)) { activePlan = plan.Id; Rebuild(); }
                    });
                    b.Height = 30;
                    t.VerticalAlignment = VerticalAlignment.Center;
                    seg.Children.Add(b);
                }
                col.Children.Add(segHost);
            }

            // rodape
            var foot = new Grid { Margin = new Thickness(2, 12, 0, 0) };
            var cfg = Ui.Text("Configurações do Windows", 12, Theme.SubBrush, FontWeights.Medium);
            cfg.Cursor = Cursors.Hand;
            cfg.VerticalAlignment = VerticalAlignment.Center;
            cfg.MouseEnter += delegate { cfg.Foreground = Theme.TextBrush; };
            cfg.MouseLeave += delegate { cfg.Foreground = Theme.SubBrush; };
            cfg.MouseLeftButtonUp += delegate { Settings("ms-settings:"); };
            foot.Children.Add(cfg);
            var gear = Ui.Button(Ui.Glyph("\uE713", 13, Theme.SubBrush), 12, Brushes.Transparent, Theme.B(0xFFFFFF, 20), delegate { Dismiss(); CustomizeWindow.Open("Ajustes"); });
            gear.Width = 30; gear.Height = 30; gear.HorizontalAlignment = HorizontalAlignment.Right;
            gear.ToolTip = "Personalizar o Prisma";
            foot.Children.Add(gear);
            col.Children.Add(foot);
            return col;
        }

        async void ToggleRadio(bool wifi, bool on)
        {
            bool ok = await SysCtl.SetRadio(wifi, on);
            if (!ok) Settings(wifi ? "ms-settings:network-wifi" : "ms-settings:bluetooth");
            else
            {
                // a rede demora uns segundos para reconectar
                var t = new Thread(delegate()
                {
                    Thread.Sleep(wifi && on ? 3500 : 300);
                    int sig; string n = SysCtl.Network(out sig);
                    App.UI(delegate { net = n; netSignal = sig; if (!closing) Rebuild(); });
                });
                t.IsBackground = true; t.Start();
            }
            if (!closing) Rebuild();
        }

        void Settings(string uri) { Dismiss(); AppIndex.Open(uri, null); }

        static string SignalGlyph(int signal, string net)
        {
            if (net == "Cabo conectado") return "\uE839";
            if (signal < 0) return "\uE701";
            if (signal < 30) return "\uE872";
            if (signal < 55) return "\uE873";
            if (signal < 80) return "\uE874";
            return "\uE701";
        }

        static TextBlock Label(string s)
        {
            var t = Ui.Caps(s, 10, Theme.WeakBrush);
            t.Margin = new Thickness(4, 14, 0, 7);
            return t;
        }

        static Border Circle(string glyph, bool on, double size)
        {
            var c = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                Background = on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 30),
                BorderBrush = on ? Theme.B(Theme.AccentLightRgb, 160) : Theme.B(0xFFFFFF, 26),
                BorderThickness = new Thickness(1)
            };
            c.Child = Ui.Glyph(glyph, size * 0.42, on ? Brushes.White : Theme.TextBrush);
            return c;
        }

        // cartao grande: icone redondo + titulo + estado; a seta abre os ajustes do Windows
        FrameworkElement BigTile(string glyph, string title, string sub, bool on, Action click, Action more)
        {
            var g = new Grid { Height = 62 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            var c = Circle(glyph, on, 34);
            c.HorizontalAlignment = HorizontalAlignment.Right;
            g.Children.Add(c);
            var text = Ui.Col(Ui.Text(title, 13, Theme.TextBrush, FontWeights.SemiBold), Ui.M(Ui.Text(sub, 11.5, Theme.SubBrush, FontWeights.Normal), 0, 1, 0, 0));
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var chev = Ui.Glyph("\uE76C", 10, Theme.WeakBrush);
            var chevHit = new Border { Background = Brushes.Transparent, Child = chev, Cursor = Cursors.Hand, ToolTip = "Mais opções" };
            chevHit.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; if (more != null) more(); };
            chevHit.MouseEnter += delegate { chev.Foreground = Theme.TextBrush; };
            chevHit.MouseLeave += delegate { chev.Foreground = Theme.WeakBrush; };
            Grid.SetColumn(chevHit, 2);
            g.Children.Add(chevHit);
            var tile = Tile(g, click);
            return tile;
        }

        FrameworkElement SmallTile(string glyph, string label, bool on, Action click)
        {
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(Circle(glyph, on, 36));
            var t = Ui.Text(label, 10.5, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.Medium);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 6, 0, 0);
            col.Children.Add(t);
            var tile = Tile(col, click);
            tile.Height = 80;
            tile.Margin = new Thickness(3, 0, 3, 0);
            return tile;
        }

        static Border Tile(UIElement child, Action click)
        {
            var bg = Theme.B(0xFFFFFF, 14);
            var hover = Theme.B(0xFFFFFF, 24);
            var b = new Border { CornerRadius = new CornerRadius(18), Background = bg, BorderBrush = Theme.B(0xFFFFFF, 18), BorderThickness = new Thickness(1), Child = child, Cursor = Cursors.Hand };
            var sc = new ScaleTransform(1, 1);
            b.RenderTransform = sc;
            b.RenderTransformOrigin = new Point(0.5, 0.5);
            b.MouseEnter += delegate { b.Background = hover; };
            b.MouseLeave += delegate { b.Background = bg; sc.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 120, Ui.EaseOut)); sc.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 120, Ui.EaseOut)); };
            b.MouseLeftButtonDown += delegate { sc.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(0.96, 90, Ui.EaseOut)); sc.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(0.96, 90, Ui.EaseOut)); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, Ui.Anim(1, 220, Ui.Spring));
                sc.BeginAnimation(ScaleTransform.ScaleYProperty, Ui.Anim(1, 220, Ui.Spring));
                if (click != null) click();
            };
            return b;
        }

        // controle deslizante "pilula" (como no macOS): trilho grosso, preenchimento claro e o icone dentro
        static FrameworkElement Slider(string glyph, double value, Action<double> changed, bool warm = false)
        {
            const double H = 30;
            var g = new Grid { Height = H, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var track = new Border { CornerRadius = new CornerRadius(H / 2), Background = Theme.B(0xFFFFFF, 22), BorderBrush = Theme.B(0xFFFFFF, 18), BorderThickness = new Thickness(1) };
            g.Children.Add(track);
            var fill = new Border { CornerRadius = new CornerRadius(H / 2), HorizontalAlignment = HorizontalAlignment.Left, Background = warm ? Theme.B(0xFFC27A, 235) : Theme.B(0xFFFFFF, 232) };
            g.Children.Add(fill);
            var icon = Ui.Glyph(glyph, 13, Theme.B(0x2A2433, 255));
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(11, 0, 0, 0);
            icon.IsHitTestVisible = false;
            g.Children.Add(icon);
            double v = Math.Max(0, Math.Min(1, value));
            Action layout = delegate
            {
                double w = g.ActualWidth > 0 ? g.ActualWidth : W - 28;
                fill.Width = Math.Max(H, H + (w - H) * v);
                icon.Foreground = Theme.B(0x2A2433, 255);
            };
            g.SizeChanged += delegate { layout(); };
            layout();
            Action<MouseEventArgs> at = delegate(MouseEventArgs e)
            {
                double w = Math.Max(1, g.ActualWidth - H);
                v = Math.Max(0, Math.Min(1, (e.GetPosition(g).X - H / 2) / w));
                layout();
                if (changed != null) changed(v);
            };
            g.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; g.CaptureMouse(); at(e); };
            g.MouseMove += delegate(object s, MouseEventArgs e) { if (g.IsMouseCaptured) at(e); };
            g.MouseLeftButtonUp += delegate { g.ReleaseMouseCapture(); };
            g.MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                v = Math.Max(0, Math.Min(1, v + (e.Delta > 0 ? 0.05 : -0.05)));
                layout();
                if (changed != null) changed(v);
            };
            return g;
        }

        // usado pelo --render-ui
        public static FrameworkElement SnapContent()
        {
            var w = new ControlCenter(true);
            w.Left = 0; w.Top = 0;
            var b = w.BuildBody();
            var f = w.Frame(b);
            return f;
        }
    }
}
