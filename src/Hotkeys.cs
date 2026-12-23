using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Input;

namespace Prisma
{
    // Gancho de teclado de baixo nivel:
    //   toque na tecla Windows (sozinha)  -> Busca Prisma (Ctrl+Esc ainda abre o Iniciar original)
    //   Alt+Tab (segurando o Alt)         -> visao geral das janelas; soltar o Alt escolhe
    //   Win+Tab                           -> visao geral das janelas (fica aberta)
    public static class WinKey
    {
        public static volatile bool Enabled = true;
        public static event Action Tapped;

        static Native.LowLevelKeyboardProc proc;
        static IntPtr hook;
        static Thread thread;
        static uint threadId;
        static bool winDown, other, winCombo, altDown, altTab, altUsed;

        const uint VK_LWIN = 0x5B, VK_RWIN = 0x5C, MASK = 0xE8, VK_TAB = 0x09, VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_MENU = 0x12;
        const uint VK_ESC = 0x1B, VK_RETURN = 0x0D, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;

        public static void Start()
        {
            if (thread != null) return;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "prisma-winkey";
            // o gancho roda em todas as teclas do sistema: prioridade alta para nunca atrasar a digitacao
            thread.Priority = ThreadPriority.Highest;
            thread.Start();
        }

        // despacha para a UI na frente de layout/render/timers: o atalho reage no mesmo quadro
        static void Fast(Action a)
        {
            var app = System.Windows.Application.Current;
            if (app != null) app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, a);
        }

        public static void Stop()
        {
            if (threadId != 0) Native.PostThreadMessage(threadId, 0x0012, IntPtr.Zero, IntPtr.Zero);
        }

        static void Loop()
        {
            threadId = Native.GetCurrentThreadId();
            proc = Hook;
            hook = Native.SetWindowsHookEx(13, proc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { Log.Write("hook teclado falhou: " + Marshal.GetLastWin32Error()); return; }
            Native.MSG msg;
            while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            Native.UnhookWindowsHookEx(hook);
        }

        // engole o "soltar" fisico e reenvia: mascara + soltar a tecla (injetados, em ordem) para o Windows nao abrir o Iniciar/menu
        static void MaskedRelease(uint vk, bool extended)
        {
            var inputs = new INPUT[3];
            inputs[0].type = 1; inputs[0].u.ki.wVk = (ushort)MASK;
            inputs[1].type = 1; inputs[1].u.ki.wVk = (ushort)MASK; inputs[1].u.ki.dwFlags = 2;
            inputs[2].type = 1; inputs[2].u.ki.wVk = (ushort)vk; inputs[2].u.ki.dwFlags = 2u | (extended ? 1u : 0u);
            Native.SendInput(3, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        static bool Shift { get { return (Native.GetAsyncKeyState(0x10) & 0x8000) != 0; } }
        static bool Ctrl { get { return (Native.GetAsyncKeyState(0x11) & 0x8000) != 0; } }

        static IntPtr Hook(int n, IntPtr w, IntPtr l)
        {
            if (n >= 0)
            {
                // KBDLLHOOKSTRUCT: vkCode no deslocamento 0, flags no 8 (le direto, sem alocar a estrutura a cada tecla)
                uint flags = (uint)Marshal.ReadInt32(l, 8);
                bool injected = (flags & 0x10) != 0;
                uint m = (uint)w.ToInt64();
                bool down = m == Native.WM_KEYDOWN || m == Native.WM_SYSKEYDOWN;
                bool up = m == Native.WM_KEYUP || m == Native.WM_SYSKEYUP;
                if (!injected)
                {
                    uint vk = (uint)Marshal.ReadInt32(l, 0);
                    if (vk == VK_LWIN || vk == VK_RWIN)
                    {
                        if (down && !winDown)
                        {
                            winDown = true; other = false; winCombo = false;
                            // a captura do vidro da busca comeca ja: fica pronta antes de a tecla subir
                            if (Enabled) ThreadPool.QueueUserWorkItem(delegate { SearchWindow.PreCapture(); });
                        }
                        else if (up)
                        {
                            bool tap = winDown && !other;
                            bool combo = winCombo;
                            winDown = false; winCombo = false;
                            if (tap && Enabled)
                            {
                                MaskedRelease(vk, true);
                                var t = Tapped;
                                if (t != null) Fast(t);
                                return new IntPtr(1);
                            }
                            if (combo) { MaskedRelease(vk, true); return new IntPtr(1); }
                        }
                    }
                    else if (vk == VK_LMENU || vk == VK_RMENU || vk == VK_MENU)
                    {
                        if (down) { if (!altDown) altUsed = false; altDown = true; }
                        else if (up)
                        {
                            altDown = false;
                            if (altTab) { altTab = false; Fast(OverviewWindow.HoldRelease); }
                            if (altUsed) { altUsed = false; MaskedRelease(vk, vk == VK_RMENU); return new IntPtr(1); }
                        }
                    }
                    else
                    {
                        if (winDown && down) other = true;
                        if (vk == VK_TAB && Config.S.AltTab)
                        {
                            // Win+Tab
                            if (winDown)
                            {
                                if (down) { winCombo = true; Fast(OverviewWindow.Toggle); }
                                return new IntPtr(1);
                            }
                            // Alt+Tab (sem Ctrl: Ctrl+Alt+Tab continua sendo o do Windows)
                            bool alt = altDown || (flags & 0x20) != 0;
                            if (alt && !Ctrl)
                            {
                                if (down)
                                {
                                    bool back = Shift;
                                    altTab = true; altUsed = true;
                                    Fast(delegate { OverviewWindow.Open(true, back); });
                                }
                                return new IntPtr(1);
                            }
                        }
                        // Alt+Q, Alt+W ou Alt+Delete com o Alt+Tab aberto: fecha a janela escolhida (como o Cmd+Q do Mac)
                        bool closeKey = vk == 0x51 || vk == 0x57 || vk == 0x2E;
                        if (altTab && (vk == VK_ESC || vk == VK_RETURN || vk == VK_LEFT || vk == VK_RIGHT || vk == VK_UP || vk == VK_DOWN || closeKey))
                        {
                            if (down)
                            {
                                Key key = closeKey ? Key.Delete : vk == VK_ESC ? Key.Escape : vk == VK_RETURN ? Key.Enter : vk == VK_LEFT ? Key.Left : vk == VK_RIGHT ? Key.Right : vk == VK_UP ? Key.Up : Key.Down;
                                if (key == Key.Escape || key == Key.Enter) altTab = false;
                                Fast(delegate { OverviewWindow.HoldKey(key, false); });
                            }
                            return new IntPtr(1);
                        }
                    }
                }
            }
            return Native.CallNextHookEx(hook, n, w, l);
        }
    }
}
