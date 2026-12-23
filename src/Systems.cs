using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Prisma
{
    // Liga os sistemas novos (Central de controle, layouts de janela, sempre no topo, luz noturna)
    // e os atalhos deles, sem mexer no gancho de teclado principal (Hotkeys.cs):
    //   Win+A          Central de controle (no lugar da Central de Acoes do Windows)
    //   Win+Ctrl+T     fixa/solta a janela em foco no topo
    public static class Systems
    {
        static HwndSource sink;
        const int HK_PIN = 0x5101;

        public static void Start()
        {
            try { NightLight.Start(); } catch (Exception ex) { Log.Write("luz noturna: " + ex.Message); }
            try { SnapZones.Start(); } catch (Exception ex) { Log.Write("layouts: " + ex.Message); }
            try { PinTop.Start(); } catch (Exception ex) { Log.Write("topo: " + ex.Message); }

            var p = new HwndSourceParameters("PrismaSistemas") { Width = 0, Height = 0, ParentWindow = new IntPtr(-3) };
            sink = new HwndSource(p);
            sink.AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
            {
                if (msg == Native.WM_HOTKEY && w.ToInt32() == HK_PIN) { handled = true; PinTop.ToggleForeground(); }
                return IntPtr.Zero;
            });
            // MOD_CONTROL | MOD_WIN | MOD_NOREPEAT
            if (!Native.RegisterHotKey(sink.Handle, HK_PIN, 0x0002 | 0x0008 | 0x4000, 0x54)) Log.Write("atalho Win+Ctrl+T em uso");
            if (App.TakeOver) WinA.Start();
        }

        public static void Stop()
        {
            try
            {
                WinA.Stop();
                SnapZones.Stop();
                PinTop.UnpinAll();
                NightLight.Reset();
                if (sink != null) Native.UnregisterHotKey(sink.Handle, HK_PIN);
            }
            catch (Exception ex) { Log.Write("sistemas: " + ex.Message); }
        }

        // --test-sistemas <arquivo>: so leitura (rede, radios, brilho, energia, microfone), para conferir sem abrir a shell
        public static string SelfTest()
        {
            var sb = new System.Text.StringBuilder();
            try { int sig; string n = SysCtl.Network(out sig); sb.AppendLine("rede: " + (n ?? "(nenhuma)") + " sinal=" + sig); } catch (Exception ex) { sb.AppendLine("rede: ERRO " + ex.Message); }
            try { SysCtl.LoadRadios().Wait(5000); sb.AppendLine("wifi: " + SysCtl.HasWifi + " ligado=" + SysCtl.WifiOn + " | bluetooth: " + SysCtl.HasBluetooth + " ligado=" + SysCtl.BluetoothOn); } catch (Exception ex) { sb.AppendLine("radios: ERRO " + ex.Message); }
            try { var t0 = DateTime.Now; SysCtl.ReadBrightness(); sb.AppendLine("brilho: suporte=" + SysCtl.HasBrightness + " valor=" + SysCtl.Brightness + " (" + (int)(DateTime.Now - t0).TotalMilliseconds + " ms)"); } catch (Exception ex) { sb.AppendLine("brilho: ERRO " + ex.Message); }
            try { var act = SysCtl.ActivePlan(); foreach (var p in SysCtl.PowerPlans()) sb.AppendLine("energia: " + p.Short + " | " + p.Name + (p.Id == act ? " (ativo)" : "")); } catch (Exception ex) { sb.AppendLine("energia: ERRO " + ex.Message); }
            try { sb.AppendLine("microfone: " + SysCtl.HasMic + " mudo=" + SysCtl.MicMuted); } catch (Exception ex) { sb.AppendLine("microfone: ERRO " + ex.Message); }
            return sb.ToString();
        }

        static SearchResult A(string title, string keywords, string glyph, Action run)
        {
            return new SearchResult { Title = title, Subtitle = keywords, Badge = "Sistema", Glyph = glyph, Run = run };
        }

        // comandos para a busca (Search.cs junta com as acoes do sistema)
        public static List<SearchResult> SearchActions()
        {
            var list = new List<SearchResult>();
            if (Config.S.ControlCenter)
                list.Add(A("Central de controle", "wifi bluetooth brilho luz noturna energia som microfone win a quick settings", "\uE9E9", Later(ControlCenter.Open)));
            list.Add(A(Config.S.DoNotDisturb ? "Desligar Não perturbe" : "Não perturbe", "silencio foco avisos notificacoes dnd", "\uE708", delegate { SysCtl.SetDoNotDisturb(!Config.S.DoNotDisturb); Toast(Config.S.DoNotDisturb ? "Não perturbe" : "Avisos de volta", Config.S.DoNotDisturb ? "Avisos e sons em silêncio" : "Não perturbe desligado", "\uE708"); }));
            list.Add(A(Config.S.NightLight ? "Desligar luz noturna" : "Luz noturna", "tela quente amarela olhos noite night light", "\uE793", delegate { NightLight.Set(!Config.S.NightLight); }));
            list.Add(A("Microfone mudo", "mutar mic microfone call reuniao", "\uEC54", delegate { bool m = !SysCtl.MicMuted; SysCtl.MicMuted = m; Toast(m ? "Microfone mudo" : "Microfone ligado", "Microfone padrão", m ? "\uEC54" : "\uE720"); }));
            if (Config.S.PinTop)
                list.Add(A("Fixar janela no topo", "sempre no topo always on top pin win ctrl t", "\uE718", Later(PinTop.ToggleForeground)));
            if (Config.S.SnapZones)
            {
                list.Add(A("Janela na metade esquerda", "layout organizar encaixar snap", "\uE89F", delegate { SnapZones.PlaceForeground(0, 0); }));
                list.Add(A("Janela na metade direita", "layout organizar encaixar snap", "\uE89F", delegate { SnapZones.PlaceForeground(0, 1); }));
                list.Add(A("Janela no centro", "layout organizar foco ultrawide snap", "\uE89F", delegate { SnapZones.PlaceForeground(5, 1); }));
            }
            return list;
        }

        // espera a busca fechar e devolver o foco antes de agir
        static Action Later(Action a)
        {
            return delegate
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                t.Tick += delegate { t.Stop(); a(); };
                t.Start();
            };
        }

        static void Toast(string title, string sub, string glyph)
        {
            if (Island.Instance != null) Island.Instance.ShowToast(title, sub, glyph, false, 2, 400);
        }
    }

    // Gancho de teclado so para Win+A. Deixa o gancho principal ver a tecla (assim soltar o Win nao abre a busca)
    // e injeta a tecla-mascara para o Windows nao abrir o Iniciar nem a Central de Acoes.
    static class WinA
    {
        static Native.LowLevelKeyboardProc proc;
        static IntPtr hook;
        static Thread thread;
        static uint threadId;
        static bool swallowUp;

        public static void Start()
        {
            if (thread != null) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "prisma-wina" };
            thread.Start();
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
            if (hook == IntPtr.Zero) { Log.Write("hook Win+A falhou: " + Marshal.GetLastWin32Error()); return; }
            Native.MSG msg;
            while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
            Native.UnhookWindowsHookEx(hook);
        }

        static bool Down(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

        static IntPtr Hook(int n, IntPtr w, IntPtr l)
        {
            if (n >= 0)
            {
                var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(KBDLLHOOKSTRUCT));
                if ((k.flags & 0x10) == 0 && k.vkCode == 0x41)
                {
                    uint m = (uint)w.ToInt64();
                    bool down = m == Native.WM_KEYDOWN || m == Native.WM_SYSKEYDOWN;
                    if (down && Config.S.ControlCenter && (Down(0x5B) || Down(0x5C)) && !Down(0x11) && !Down(0x10) && !Down(0x12))
                    {
                        Native.CallNextHookEx(hook, n, w, l);
                        if (!swallowUp)
                        {
                            swallowUp = true;
                            var inputs = new INPUT[2];
                            inputs[0].type = 1; inputs[0].u.ki.wVk = 0xE8;
                            inputs[1].type = 1; inputs[1].u.ki.wVk = 0xE8; inputs[1].u.ki.dwFlags = 2;
                            Native.SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
                            App.UI(ControlCenter.Toggle);
                        }
                        return new IntPtr(1);
                    }
                    if (!down && swallowUp)
                    {
                        swallowUp = false;
                        Native.CallNextHookEx(hook, n, w, l);
                        return new IntPtr(1);
                    }
                }
            }
            return Native.CallNextHookEx(hook, n, w, l);
        }
    }
}
