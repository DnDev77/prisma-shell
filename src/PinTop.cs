using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Prisma
{
    // Sempre no topo (como o Always on Top do PowerToys): Win+Ctrl+T fixa a janela em foco acima das outras,
    // com uma moldura fina no acento. A moldura sao quatro janelinhas opacas (nada de janela transparente
    // do tamanho da tela) que seguem a janela pelo evento de posicao do proprio processo dela.
    public static class PinTop
    {
        static readonly Dictionary<IntPtr, PinFrame> pinned = new Dictionary<IntPtr, PinFrame>();
        static IntPtr lastApp;
        static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;

        public static int Count { get { return pinned.Count; } }

        public static void Start()
        {
            WindowTracker.Changed += delegate
            {
                IntPtr fg = WindowTracker.Foreground;
                if (IsCandidate(fg)) lastApp = fg;
                foreach (var dead in pinned.Keys.Where(h => !Native.IsWindow(h)).ToList()) Unpin(dead, false);
            };
        }

        static bool IsCandidate(IntPtr h)
        {
            if (h == IntPtr.Zero || WindowTracker.Own.Contains(h)) return false;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == selfPid) return false;
            return WindowTracker.IsAppWindow(h);
        }

        // janela de app mais recente em primeiro plano (a busca e a Central de controle nao contam)
        public static IntPtr LastApp()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (IsCandidate(fg)) return fg;
            return lastApp != IntPtr.Zero && Native.IsWindow(lastApp) ? lastApp : IntPtr.Zero;
        }

        public static bool IsPinned(IntPtr h) { return pinned.ContainsKey(h); }

        public static void ToggleForeground()
        {
            if (!Config.S.PinTop) return;
            IntPtr h = LastApp();
            if (h == IntPtr.Zero)
            {
                if (Island.Instance != null) Island.Instance.ShowToast("Sempre no topo", "Clique numa janela antes", "\uE718", false, 2, 380);
                return;
            }
            if (pinned.ContainsKey(h)) Unpin(h, true); else Pin(h);
        }

        public static void Pin(IntPtr h)
        {
            if (pinned.ContainsKey(h)) return;
            Native.SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            var f = new PinFrame(h);
            pinned[h] = f;
            f.Update();
            if (Island.Instance != null) Island.Instance.ShowToast("Fixada no topo", Short(Native.WindowText(h)), "\uE718", false, 2, 400);
            Sounds.Play("open");
        }

        public static void Unpin(IntPtr h, bool toast)
        {
            PinFrame f;
            if (!pinned.TryGetValue(h, out f)) return;
            pinned.Remove(h);
            f.Dispose();
            if (Native.IsWindow(h)) Native.SetWindowPos(h, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            if (toast && Island.Instance != null) Island.Instance.ShowToast("Solta do topo", Short(Native.WindowText(h)), "\uE77A", false, 2, 400);
        }

        public static void UnpinAll() { foreach (var h in pinned.Keys.ToList()) Unpin(h, false); }

        static string Short(string t)
        {
            if (string.IsNullOrEmpty(t)) return "Janela";
            return t.Length > 48 ? t.Substring(0, 47) + "…" : t;
        }
    }

    // Moldura de 2 px em volta da janela fixada.
    class PinFrame : IDisposable
    {
        const uint EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        readonly IntPtr target;
        readonly HwndSource[] sides = new HwndSource[4];
        readonly Native.WinEventDelegate proc;
        readonly IntPtr hook;
        bool shown;

        public PinFrame(IntPtr h)
        {
            target = h;
            var brush = Theme.B(Theme.AccentLightRgb, 255);
            for (int i = 0; i < 4; i++)
            {
                var p = new HwndSourceParameters("PrismaPin")
                {
                    WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                    ExtendedWindowStyle = (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST),
                    Width = 1, Height = 1, PositionX = -32000, PositionY = -32000
                };
                var src = new HwndSource(p);
                src.RootVisual = new Border { Background = brush };
                WindowTracker.Own.Add(src.Handle);
                sides[i] = src;
            }
            uint pid;
            uint tid = Native.GetWindowThreadProcessId(h, out pid);
            proc = OnEvent;
            hook = Native.SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, proc, pid, tid, Native.WINEVENT_OUTOFCONTEXT);
        }

        void OnEvent(IntPtr h, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hwnd != target || idObject != 0) return;
            if (evt == EVENT_OBJECT_DESTROY) { PinTop.Unpin(target, false); return; }
            Update();
        }

        public void Update()
        {
            bool visible = Native.IsWindow(target) && Native.IsWindowVisible(target) && !Native.IsIconic(target) && !Native.IsCloaked(target);
            RECT r = new RECT();
            if (visible && Native.DwmGetWindowAttributeRect(target, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf(typeof(RECT))) != 0 && !Native.GetWindowRect(target, out r)) visible = false;
            if (!visible)
            {
                if (shown) foreach (var s in sides) Native.ShowWindow(s.Handle, Native.SW_HIDE);
                shown = false;
                return;
            }
            int t = Math.Max(2, (int)Math.Round(2 * App.Scale));
            if (Native.IsZoomed(target))
            {
                // maximizada: a moldura fica por dentro da borda do monitor
                var mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                Native.GetMonitorInfo(Native.MonitorFromWindow(target, Native.MONITOR_DEFAULTTONEAREST), ref mi);
                r = mi.rcWork;
                r.Left += t; r.Top += t; r.Right -= t; r.Bottom -= t;
            }
            Place(0, r.Left - t, r.Top - t, r.Width + t * 2, t);
            Place(1, r.Left - t, r.Bottom, r.Width + t * 2, t);
            Place(2, r.Left - t, r.Top, t, r.Height);
            Place(3, r.Right, r.Top, t, r.Height);
            shown = true;
        }

        void Place(int i, int x, int y, int w, int h)
        {
            // HWND_TOPMOST de novo: a janela fixada tambem e topmost e nao pode cobrir a moldura
            Native.SetWindowPos(sides[i].Handle, new IntPtr(-1), x, y, w, h, 0x0010 /* NOACTIVATE */ | 0x0040 /* SHOWWINDOW */);
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
            foreach (var s in sides)
            {
                if (s == null) continue;
                WindowTracker.Own.Remove(s.Handle);
                s.Dispose();
            }
        }
    }
}
