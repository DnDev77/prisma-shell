using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Prisma
{
    public class MonInfo
    {
        public string Device;   // \\.\DISPLAY2 (estavel enquanto o monitor estiver ligado)
        public RECT Bounds, Work;
        public bool Primary;
    }

    // Monitores para o Dock: um Dock por monitor, so no principal, ou seguindo o mouse.
    // O processo e "system DPI aware": as coordenadas ja vem na escala do sistema e o Windows ajusta
    // a janela em monitores com outra escala, entao uma escala so (App.Scale) vale para todos.
    public static class DockMonitors
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT rc, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfoEx(IntPtr h, ref MONITORINFOEX mi);

        const uint MONITORINFOF_PRIMARY = 1;

        public static string Mode
        {
            get
            {
                string m = Config.S.DockMonitors;
                return m == "primary" || m == "mouse" ? m : "all";
            }
        }

        static MonInfo Info(IntPtr h)
        {
            var mi = new MONITORINFOEX();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
            if (!GetMonitorInfoEx(h, ref mi)) return null;
            return new MonInfo { Device = mi.szDevice, Bounds = mi.rcMonitor, Work = mi.rcWork, Primary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0 };
        }

        public static List<MonInfo> All()
        {
            var list = new List<MonInfo>();
            MonitorEnumProc proc = delegate(IntPtr h, IntPtr hdc, ref RECT rc, IntPtr data)
            {
                var m = Info(h);
                if (m != null) list.Add(m);
                return true;
            };
            try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero); } catch { }
            GC.KeepAlive(proc);
            if (list.Count == 0)
            {
                RECT work;
                RECT mon = Native.PrimaryMonitor(out work);
                list.Add(new MonInfo { Device = null, Bounds = mon, Work = work, Primary = true });
            }
            return list;
        }

        // monitor pelo nome; null ou desconectado = o principal
        public static MonInfo Find(string device)
        {
            var all = All();
            if (device != null) foreach (var m in all) if (m.Device == device) return m;
            foreach (var m in all) if (m.Primary) return m;
            return all[0];
        }

        public static MonInfo At(POINT p)
        {
            IntPtr h = Native.MonitorFromPoint(p, Native.MONITOR_DEFAULTTONEAREST);
            return h == IntPtr.Zero ? null : Info(h);
        }

        // ------------------------------------------------------------ lugar do Dock em cada monitor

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
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplayDevicesW")] static extern bool EnumDisplayDevices(string device, uint i, ref DISPLAY_DEVICE dd, uint flags);

        static readonly Dictionary<string, string> keys = new Dictionary<string, string>();

        // os numeros \\.\DISPLAYn podem trocar ao religar os cabos: o ajuste fica preso ao proprio monitor (id do hardware)
        public static string Key(MonInfo m)
        {
            string dev = m.Device ?? "primary", k;
            if (keys.TryGetValue(dev, out k)) return k;
            k = dev;
            try
            {
                var dd = new DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                if (m.Device != null && EnumDisplayDevices(m.Device, 0, ref dd, 1 /* EDD_GET_DEVICE_INTERFACE_NAME */) && !string.IsNullOrEmpty(dd.DeviceID)) k = dd.DeviceID;
            }
            catch { }
            keys[dev] = k;
            return k;
        }

        // monitor ligado ou desligado: os nomes podem apontar para outro monitor
        public static void Forget() { keys.Clear(); }

        static string Saved(MonInfo m)
        {
            string v;
            return Config.S.DockPlaces.TryGetValue(Key(m), out v) ? v : "bottom";
        }

        // borda do monitor onde o Dock fica: bottom, left ou right
        public static string Edge(MonInfo m)
        {
            string v = Saved(m);
            return v == "left" || v == "right" ? v : "bottom";
        }

        public static bool Off(MonInfo m) { return Saved(m) == "off"; }

        public static string Place(MonInfo m) { return Off(m) ? "off" : Edge(m); }

        public static void SetPlace(MonInfo m, string place)
        {
            if (place == "bottom") Config.S.DockPlaces.Remove(Key(m)); else Config.S.DockPlaces[Key(m)] = place;
            Config.Save();
        }

        public static string Label(MonInfo m, int number)
        {
            string s = m.Primary ? "Principal" : "Monitor " + number;
            if (m.Bounds.Height > m.Bounds.Width) s += " (em pé)";
            return s + "  ·  " + m.Bounds.Width + " × " + m.Bounds.Height;
        }

        // monitor do Dock principal (null = o monitor principal). Com todos desligados, fica no principal:
        // sem Dock nenhum nao haveria como voltar atras.
        public static string MainDevice(string mode, List<MonInfo> mons)
        {
            if (mode == "primary") return null;
            var on = mons.Where(m => !Off(m)).ToList();
            if (on.Count == 0 || on.Any(m => m.Primary)) return null;
            return on[0].Device;
        }

        // monitores que ganham um Dock extra (alem do Dock principal, que esta em 'main')
        public static List<string> Extras(string mode, List<MonInfo> mons, string main)
        {
            if (mode != "all") return new List<string>();
            return mons.Where(m => m.Device != null && !Off(m) && (main == null ? !m.Primary : m.Device != main)).Select(m => m.Device).ToList();
        }

        // distancia em pixels do cursor ate a borda (0 ou 1 = encostado)
        public static int Distance(int edgePx, string edge, POINT p)
        {
            return edge == "left" ? p.X - edgePx : edge == "right" ? edgePx - p.X : edgePx - p.Y;
        }

        public static int EdgeOf(RECT b, string edge) { return edge == "left" ? b.Left : edge == "right" ? b.Right : b.Bottom; }

        // ha outro monitor do outro lado desta borda? Ali o mouse nao "encosta": ele atravessa.
        public static bool Shared(RECT b, string edge, POINT p)
        {
            var q = p;
            if (edge == "left") q.X = b.Left - 2; else if (edge == "right") q.X = b.Right + 1; else q.Y = b.Bottom + 1;
            return Native.MonitorFromPoint(q, 0 /* MONITOR_DEFAULTTONULL */) != IntPtr.Zero;
        }

        public static bool Contains(RECT b, POINT p) { return p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom; }
    }
}
