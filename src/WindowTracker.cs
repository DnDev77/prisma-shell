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

        public static bool FullscreenForeground()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || Own.Contains(fg) || fg == Native.GetShellWindow()) return false;
            // janela maximizada passa uns pixels da borda do monitor, mas nao e tela cheia: o Dock fica por cima dela
            if (Native.IsZoomed(fg) || Native.IsIconic(fg) || !Native.IsWindowVisible(fg)) return false;
            string cls = Native.ClassName(fg);
            if (Array.IndexOf(SystemOverlays, cls) >= 0) return false;
            // janela com barra de titulo e borda de redimensionar e janela comum, mesmo do tamanho da tela
            long style = Native.GetWindowLongPtr(fg, Native.GWL_STYLE).ToInt64();
            if ((style & 0x00C00000L) == 0x00C00000L && (style & 0x00040000L) != 0) return false;
            RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            IntPtr mon = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO));
            Native.GetMonitorInfo(mon, ref mi);
            // so conta tela cheia no monitor onde o Dock e a Ilha ficam
            RECT work;
            RECT prim = Native.PrimaryMonitor(out work);
            if (mi.rcMonitor.Left != prim.Left || mi.rcMonitor.Top != prim.Top || mi.rcMonitor.Right != prim.Right || mi.rcMonitor.Bottom != prim.Bottom) return false;
            return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        }
    }
}
