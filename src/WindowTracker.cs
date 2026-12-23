using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace Prisma
{
    public class AppWindow
    {
        public IntPtr Hwnd;
        public string Title, Exe, Aumid;
        public uint Pid;
        public string Key { get { return (Aumid ?? Exe ?? "").ToLowerInvariant(); } }
    }

    // Acompanha as janelas "de app" (as que apareceriam na barra de tarefas) e avisa quando mudam.
    public static class WindowTracker
    {
        public static List<AppWindow> Windows = new List<AppWindow>();
        public static IntPtr Foreground;
        public static event Action Changed;
        public static readonly HashSet<IntPtr> Own = new HashSet<IntPtr>();

        static Native.WinEventDelegate proc;
        static readonly List<IntPtr> hooks = new List<IntPtr>();
        static DispatcherTimer debounce, safety;
        static readonly Dictionary<uint, string> exeCache = new Dictionary<uint, string>();
        static readonly Dictionary<uint, string> pkgCache = new Dictionary<uint, string>();
        static readonly Dictionary<IntPtr, string> aumidCache = new Dictionary<IntPtr, string>();
        static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;

        public static void Start()
        {
            proc = OnEvent;
            hooks.Add(Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS));
            hooks.Add(Native.SetWinEventHook(Native.EVENT_SYSTEM_MINIMIZESTART, Native.EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS));
            hooks.Add(Native.SetWinEventHook(Native.EVENT_OBJECT_CREATE, Native.EVENT_OBJECT_HIDE, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS));
            debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            debounce.Tick += delegate { debounce.Stop(); Refresh(); };
            safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            safety.Tick += delegate { Refresh(); };
            safety.Start();
            Refresh();
        }

        public static void Stop()
        {
            foreach (var h in hooks) if (h != IntPtr.Zero) Native.UnhookWinEvent(h);
            hooks.Clear();
        }

        static void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (evt != Native.EVENT_SYSTEM_FOREGROUND && Native.GetAncestor(hwnd, 2) != hwnd) return;
            debounce.Stop();
            debounce.Start();
        }

        public static void Refresh()
        {
            var list = new List<AppWindow>();
            var seen = new HashSet<IntPtr>();
            IntPtr shellWin = Native.GetShellWindow();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (h == shellWin || Own.Contains(h)) return true;
                if (!IsAppWindow(h)) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == selfPid) return true;
                var w = new AppWindow { Hwnd = h, Pid = pid, Title = Native.WindowText(h) };
                string exe;
                if (!exeCache.TryGetValue(pid, out exe)) { exe = Native.ProcessPath(pid); exeCache[pid] = exe; }
                w.Exe = exe;
                // o AUMID da janela vem por COM e quase nunca muda: guarda por janela
                string am;
                if (!aumidCache.TryGetValue(h, out am)) { am = Native.WindowAumid(h); aumidCache[h] = am; }
                seen.Add(h);
                w.Aumid = am;
                if (w.Aumid == null)
                {
                    string pk;
                    if (!pkgCache.TryGetValue(pid, out pk)) { pk = Native.PackagedAumid(pid); pkgCache[pid] = pk; }
                    w.Aumid = pk;
                }
                if (w.Exe != null && Path.GetFileName(w.Exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) && w.Aumid == null) return true;
                list.Add(w);
                return true;
            }, IntPtr.Zero);
            if (exeCache.Count > 400) { exeCache.Clear(); pkgCache.Clear(); }
            foreach (var dead in aumidCache.Keys.Where(k => !seen.Contains(k)).ToList()) aumidCache.Remove(dead);
            Windows = list;
            Foreground = Native.GetForegroundWindow();
            var c = Changed;
            if (c != null) c();
        }

        public static bool IsAppWindow(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) return false;
            long ex = Native.GetExStyle(h);
            IntPtr owner = Native.GetWindow(h, Native.GW_OWNER);
            if ((ex & Native.WS_EX_APPWINDOW) == 0)
            {
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return false;
                if (owner != IntPtr.Zero) return false;
                if ((ex & Native.WS_EX_NOACTIVATE) != 0) return false;
            }
            if (Native.IsCloaked(h)) return false;
            if (Native.GetWindowTextLength(h) == 0) return false;
            string cls = Native.ClassName(h);
            if (cls == "Windows.UI.Core.CoreWindow" || cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
            return true;
        }

        public static List<AppWindow> For(string exe, string aumid)
        {
            var r = new List<AppWindow>();
            foreach (var w in Windows)
            {
                if (aumid != null && w.Aumid != null && string.Equals(w.Aumid, aumid, StringComparison.OrdinalIgnoreCase)) r.Add(w);
                else if (exe != null && w.Exe != null && string.Equals(w.Exe, exe, StringComparison.OrdinalIgnoreCase) && (aumid == null || w.Aumid == null)) r.Add(w);
            }
            return r;
        }

        public static void Activate(IntPtr h)
        {
            if (Native.IsIconic(h)) Native.ShowWindowAsync(h, Native.SW_RESTORE);
            // truque do Alt: libera SetForegroundWindow mesmo vindo de uma janela que nao ativa
            Native.SendKeys(0x12, 0x12 | 0x8000);
            Native.SetForegroundWindow(h);
            Native.BringWindowToTop(h);
        }

        public static void Minimize(IntPtr h) { Native.ShowWindowAsync(h, Native.SW_MINIMIZE); }
        public static void Close(IntPtr h) { Native.PostMessage(h, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); }

        // Clique no icone: abre, traz para frente, minimiza ou alterna entre janelas do app.
        public static void Toggle(List<AppWindow> wins)
        {
            if (wins.Count == 0) return;
            IntPtr fg = Native.GetForegroundWindow();
            int idx = wins.FindIndex(w => w.Hwnd == fg);
            if (idx < 0) { Activate(wins[0].Hwnd); return; }
            if (wins.Count == 1) { Minimize(fg); return; }
            Activate(wins[(idx + 1) % wins.Count].Hwnd);
        }

        // Jogo/video em tela cheia no primeiro plano?
        // telas do proprio Windows que cobrem o monitor mas nao sao "app em tela cheia" (Alt+Tab, Win+Tab, Iniciar, area de trabalho)
        static readonly string[] SystemOverlays = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "Windows.UI.Core.CoreWindow", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow", "LockScreenControllerProxyWindow" };

        // tela cheia no monitor principal (Ilha, avisos, papel de parede)
        public static bool FullscreenForeground()
        {
            RECT work;
            return IsFullscreen(Native.GetForegroundWindow(), Native.PrimaryMonitor(out work));
        }

        public static bool IsFullscreen(IntPtr h)
        {
            RECT work;
            return IsFullscreen(h, Native.PrimaryMonitor(out work));
        }

        // Tela cheia no monitor 'mon' (um Dock por monitor). Se a janela em foco esta nesse monitor, ela decide
        // (como antes). Se o foco esta em outro monitor, decide a janela de cima nesse monitor: video em tela
        // cheia no monitor 2 continua escondendo o Dock 2 enquanto se trabalha no monitor 1.
        public static bool FullscreenOn(RECT mon)
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && Same(MonitorOf(fg), mon, 0)) return IsFullscreen(fg, mon);
            IntPtr top = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                // camadas transparentes/flutuantes (overlay da NVIDIA, Discord, Game Bar) nao sao "a janela de cima"
                long ex = Native.GetExStyle(h);
                if ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE)) != 0) return true;
                RECT r;
                if (!Native.GetWindowRect(h, out r) || r.Width < 200 || r.Height < 200) return true;
                if (Native.IsCloaked(h) || !Same(MonitorOf(h), mon, 0)) return true;
                top = h;
                return false;
            }, IntPtr.Zero);
            return IsFullscreen(top, mon);
        }

        static RECT MonitorOf(IntPtr h)
        {
            IntPtr m = Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO));
            Native.GetMonitorInfo(m, ref mi);
            return mi.rcMonitor;
        }

        const long WS_CAPTION = 0x00C00000L, WS_THICKFRAME = 0x00040000L;
        const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

        // A janela h esta em tela cheia no monitor 'target'?
        public static bool IsFullscreen(IntPtr h, RECT target)
        {
            if (h == IntPtr.Zero || Own.Contains(h) || h == Native.GetShellWindow()) return false;
            if (Native.IsIconic(h) || !Native.IsWindowVisible(h) || Native.IsCloaked(h)) return false;
            // telas do proprio Prisma (Home, visao de janelas, busca) nunca contam
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid == selfPid) return false;
            string cls = Native.ClassName(h);
            if (Array.IndexOf(SystemOverlays, cls) >= 0) return false;
            IntPtr mon = Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO));
            if (!Native.GetMonitorInfo(mon, ref mi)) return false;
            if (!Same(mi.rcMonitor, target, 0)) return false;
            // jogo em tela cheia exclusiva: o Windows ja sabe
            int q;
            if (h == Native.GetForegroundWindow())
                try { if (Native.SHQueryUserNotificationState(out q) == 0 && q == QUNS_RUNNING_D3D_FULL_SCREEN) return true; } catch { }
            RECT r;
            if (!Native.GetWindowRect(h, out r)) return false;
            var m = mi.rcMonitor;
            if (!(r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom)) return false;
            long style = Native.GetWindowLongPtr(h, Native.GWL_STYLE).ToInt64();
            bool caption = (style & WS_CAPTION) == WS_CAPTION, thick = (style & WS_THICKFRAME) != 0;
            return Verdict(Native.IsZoomed(h), caption, thick, r, m);
        }

        // Regra pura (testavel): a janela ja cobre o monitor inteiro.
        public static bool Verdict(bool zoomed, bool caption, bool thick, RECT r, RECT m)
        {
            if (zoomed)
            {
                // navegador maximizado que entra em tela cheia (video do YouTube, F11) continua "maximizado",
                // mas tira a barra de titulo e a borda e fica exatamente do tamanho do monitor.
                // maximizada comum tem barra/borda e passa uns pixels da borda do monitor: o Dock fica por cima dela
                if (caption || thick) return false;
                return Same(r, m, 1);
            }
            // janela com barra de titulo e borda de redimensionar e janela comum, mesmo do tamanho da tela
            return !(caption && thick);
        }

        static bool Same(RECT a, RECT b, int tol)
        {
            return Math.Abs(a.Left - b.Left) <= tol && Math.Abs(a.Top - b.Top) <= tol && Math.Abs(a.Right - b.Right) <= tol && Math.Abs(a.Bottom - b.Bottom) <= tol;
        }
    }

    // Avisa (quase na hora) quando a janela em primeiro plano pode ter entrado ou saido da tela cheia:
    // troca de janela em primeiro plano e mudanca de tamanho/posicao da janela em foco.
    // O gancho de posicao fica restrito ao processo em foco, para nao receber eventos do sistema todo.
    public static class FullscreenWatch
    {
        public static event Action Changed;
        const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        static Native.WinEventDelegate proc;
        static IntPtr fgHook, locHook;
        static uint locPid;
        static DispatcherTimer debounce;
        static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;

        public static void Start()
        {
            if (proc != null) return;
            proc = OnEvent;
            debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            debounce.Tick += delegate { debounce.Stop(); var c = Changed; if (c != null) c(); };
            fgHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
            Follow(Native.GetForegroundWindow());
        }

        public static void Stop()
        {
            if (fgHook != IntPtr.Zero) Native.UnhookWinEvent(fgHook);
            if (locHook != IntPtr.Zero) Native.UnhookWinEvent(locHook);
            fgHook = locHook = IntPtr.Zero; locPid = 0;
        }

        static void Follow(IntPtr fg)
        {
            uint pid = 0;
            if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == locPid) return;
            if (locHook != IntPtr.Zero) { Native.UnhookWinEvent(locHook); locHook = IntPtr.Zero; }
            locPid = pid;
            if (pid == 0 || pid == selfPid) return;
            locHook = Native.SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, proc, pid, 0, Native.WINEVENT_OUTOFCONTEXT);
        }

        static void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (evt == Native.EVENT_SYSTEM_FOREGROUND) Follow(hwnd);
            else if (hwnd != Native.GetForegroundWindow()) return;
            debounce.Stop();
            debounce.Start();
        }
    }
}
