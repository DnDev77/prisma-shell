using System;
using System.Collections.Generic;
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

        // ------------------------------------------------------------ regras puras (testaveis com monitores falsos)

        // monitores que ganham um Dock extra (alem do Dock principal)
        public static List<string> Extras(string mode, List<MonInfo> mons)
        {
            var r = new List<string>();
            if (mode != "all") return r;
            foreach (var m in mons) if (!m.Primary && m.Device != null) r.Add(m.Device);
            return r;
        }

        // "segue o mouse": para qual monitor o Dock vai quando o cursor encosta na borda de baixo (null = fica onde esta)
        public static MonInfo EdgeTarget(POINT p, List<MonInfo> mons, string current)
        {
            foreach (var m in mons)
            {
                var b = m.Bounds;
                if (p.X < b.Left || p.X >= b.Right || p.Y < b.Top || p.Y >= b.Bottom) continue;
                if (p.Y < b.Bottom - 3) return null;
                if (m.Device == current || (current == null && m.Primary)) return null;
                return m;
            }
            return null;
        }

        public static bool Contains(RECT b, POINT p) { return p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom; }
    }
}
