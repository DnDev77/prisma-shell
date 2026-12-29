using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Prisma
{
    // Fecha os paineis e menus do Dock ao clicar fora. O Dock nunca vira a janela ativa, entao o Windows nao avisa
    // o WPF quando o clique cai em outro programa: sem isto o painel ficava aberto ate alguem clicar no proprio Dock.
    // So roda enquanto ha algo aberto.
    public static class Popups
    {
        static readonly int[] Buttons = { 0x01, 0x02, 0x04 };
        static readonly bool[] was = new bool[3];
        static DispatcherTimer timer;
        static FrameworkElement content;
        static double margin;
        static Action close;
        static bool leaves, entered;
        static DateTime awayAt;
        static IntPtr front;   // janela ativa ao abrir: se outra tomar o lugar, o painel fecha (cliques em programas de administrador nao aparecem para nos)
        static ContextMenu menu;

        // Form: o painel esta num formulario, nao fecha so porque o mouse saiu. Pinned: fica aberto ate o botao Fechar
        // (os passos da agenda sao seguidos no navegador)
        public static bool Form, Pinned;

        public static bool MenuOpen { get { return menu != null; } }
        public static bool AnyOpen { get { return menu != null || GlassPopup.IsOpen; } }

        // leave: tambem fecha sozinho um tempo depois que o mouse entra e sai do painel
        public static void Watch(FrameworkElement el, double shadow, bool leave, Action onClose)
        {
            content = el; margin = shadow; leaves = leave; close = onClose;
            entered = false; awayAt = DateTime.MaxValue;
            for (int i = 0; i < 3; i++) was[i] = (Native.GetAsyncKeyState(Buttons[i]) & 0x8000) != 0;
            Native.GetAsyncKeyState(0x1B);
            front = Native.GetForegroundWindow();
            if (timer == null)
            {
                timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
                timer.Tick += delegate { Tick(); };
            }
            timer.Start();
        }

        public static void Forget(FrameworkElement el)
        {
            if (content != el) return;
            content = null; close = null;
            if (timer != null) timer.Stop();
        }

        static void Tick()
        {
            if (content == null) { timer.Stop(); return; }
            if (Pinned) { Native.GetAsyncKeyState(0x1B); front = IntPtr.Zero; return; }
            bool pressed = false, held = false;
            for (int i = 0; i < 3; i++)
            {
                int s = Native.GetAsyncKeyState(Buttons[i]);
                bool down = (s & 0x8000) != 0;
                if ((down && !was[i]) || (!down && !was[i] && (s & 1) != 0)) pressed = true;   // o bit 0 pega o clique mais curto que o intervalo
                was[i] = down;
                held |= down;
            }
            if ((Native.GetAsyncKeyState(0x1B) & 0x8001) != 0) { Close(); return; }
            IntPtr now = Native.GetForegroundWindow();
            if (front == IntPtr.Zero) front = now;
            if (now != front && now != IntPtr.Zero)
            {
                uint pid;
                Native.GetWindowThreadProcessId(now, out pid);
                if (pid != (uint)System.Diagnostics.Process.GetCurrentProcess().Id) { Close(); return; }
                front = now;
            }
            POINT p;
            Native.GetCursorPos(out p);
            Check(p, pressed, held);
        }

        // separado do Tick para os testes
        internal static void Check(POINT p, bool pressed, bool held)
        {
            bool inside;
            if (!Contains(p, out inside)) return;
            if (inside) { entered = true; awayAt = DateTime.MaxValue; return; }
            if (pressed) { Close(); return; }
            if (!leaves || Form || !entered || held || content.IsKeyboardFocusWithin || DockWindow.Hovered(p)) { awayAt = DateTime.MaxValue; return; }
            if (awayAt == DateTime.MaxValue) awayAt = DateTime.UtcNow;
            else if ((DateTime.UtcNow - awayAt).TotalMilliseconds > 1500) Close();
        }

        static bool Contains(POINT p, out bool inside)
        {
            inside = false;
            if (PresentationSource.FromVisual(content) == null) return false;   // ainda abrindo
            Point a = content.PointToScreen(new Point(margin, margin)), b = content.PointToScreen(new Point(content.ActualWidth - margin, content.ActualHeight - margin));
            inside = p.X >= a.X && p.X <= b.X && p.Y >= a.Y && p.Y <= b.Y;
            return true;
        }

        static void Close()
        {
            var c = close;
            Forget(content);
            if (c != null) c();
        }

        // Menu do Dock no ponto (DIP) ja calculado por quem chama; "place" recebe o tamanho do menu
        public static void OpenMenu(ContextMenu m, Func<Size, Point> place)
        {
            GlassPopup.CloseAll();
            if (menu != null) menu.IsOpen = false;
            m.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var at = place(m.DesiredSize);
            m.Placement = PlacementMode.AbsolutePoint;
            m.HorizontalOffset = at.X;
            m.VerticalOffset = at.Y;
            menu = m;
            m.Closed += delegate { Forget(m); if (menu == m) menu = null; };
            m.IsOpen = true;
            Watch(m, 14, false, delegate { m.IsOpen = false; });
        }
    }
}
