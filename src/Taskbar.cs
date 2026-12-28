using System;
using System.Runtime.InteropServices;

namespace Prisma
{
    // Esconde a barra de tarefas do Explorer (e devolve ao sair, mesmo em caso de erro).
    public static class ExplorerTaskbar
    {
        static int savedState = -1;
        public static bool Hidden;

        static IntPtr Tray() { return Native.FindWindow("Shell_TrayWnd", null); }

        public static void Hide()
        {
            IntPtr tray = Tray();
            if (tray == IntPtr.Zero) return;
            var abd = new APPBARDATA();
            abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
            abd.hWnd = tray;
            if (savedState < 0) savedState = (int)Native.SHAppBarMessage(Native.ABM_GETSTATE, ref abd);
            abd.lParam = new IntPtr(Native.ABS_AUTOHIDE | Native.ABS_ALWAYSONTOP);
            Native.SHAppBarMessage(Native.ABM_SETSTATE, ref abd);
            Native.ShowWindow(tray, Native.SW_HIDE);
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                Native.ShowWindow(h, Native.SW_HIDE);
            Hidden = true;
        }

        // Chamado periodicamente: o Explorer as vezes reexibe a barra (ex.: ao abrir o Iniciar).
        public static void Enforce()
        {
            if (!Hidden) return;
            IntPtr tray = Tray();
            if (tray != IntPtr.Zero && Native.IsWindowVisible(tray)) { Hide(); return; }
            // barras dos outros monitores: no modo auto-ocultar elas voltam quando o mouse encosta embaixo
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                if (Native.IsWindowVisible(h)) Native.ShowWindow(h, Native.SW_HIDE);
        }

        public static void Restore()
        {
            if (!Hidden) return;
            Hidden = false;
            IntPtr tray = Tray();
            if (tray == IntPtr.Zero) return;
            var abd = new APPBARDATA();
            abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
            abd.hWnd = tray;
            abd.lParam = new IntPtr(savedState < 0 ? (int)Native.ABS_ALWAYSONTOP : savedState);
            Native.SHAppBarMessage(Native.ABM_SETSTATE, ref abd);
            Native.ShowWindow(tray, Native.SW_SHOW);
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                Native.ShowWindow(h, Native.SW_SHOW);
        }
    }

    // Registra o Dock como "app bar" para as janelas maximizadas pararem acima dele (como no macOS).
    public class AppBar
    {
        readonly IntPtr hwnd;
        public readonly uint CallbackMessage;
        bool registered;
        public event Action<bool> FullscreenChanged;
        public event Action PositionChanged;
        public int ReservedPx;

        public AppBar(IntPtr h)
        {
            hwnd = h;
            CallbackMessage = Native.RegisterWindowMessage("PrismaDockAppBarMessage");
        }

        APPBARDATA Data()
        {
            var abd = new APPBARDATA();
            abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
            abd.hWnd = hwnd;
            return abd;
        }

        public void Register()
        {
            if (registered) return;
            var abd = Data();
            abd.uCallbackMessage = CallbackMessage;
            registered = Native.SHAppBarMessage(Native.ABM_NEW, ref abd) != 0;
        }

        RECT reservedOn;
        uint reservedEdge = Native.ABE_BOTTOM;

        // reserva a faixa do Dock numa borda do monitor 'mon' (cada Dock reserva no seu monitor)
        public void Reserve(int px, RECT mon, uint edge)
        {
            ReservedPx = px;
            reservedOn = mon;
            reservedEdge = edge;
            if (!registered) Register();
            if (!registered) return;
            var abd = Data();
            abd.uEdge = edge;
            abd.rc = mon;
            Cut(ref abd.rc, px, edge);
            Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref abd);
            Cut(ref abd.rc, px, edge);
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref abd);
        }

        static void Cut(ref RECT r, int px, uint edge)
        {
            if (edge == Native.ABE_LEFT) r.Right = r.Left + px;
            else if (edge == Native.ABE_RIGHT) r.Left = r.Right - px;
            else r.Top = r.Bottom - px;
        }

        public void Remove()
        {
            if (!registered) return;
            var abd = Data();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref abd);
            registered = false;
            ReservedPx = 0;
        }

        public void Handle(IntPtr wParam, IntPtr lParam)
        {
            uint code = (uint)wParam.ToInt64();
            if (code == Native.ABN_POSCHANGED)
            {
                if (ReservedPx > 0) Reserve(ReservedPx, reservedOn, reservedEdge);
                var p = PositionChanged;
                if (p != null) p();
            }
            else if (code == Native.ABN_FULLSCREENAPP)
            {
                var f = FullscreenChanged;
                if (f != null) f(lParam != IntPtr.Zero);
            }
        }
    }
}
