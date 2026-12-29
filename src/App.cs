using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Prisma
{
    // Prisma Shell - Dock + Busca + Ilha para a Prisma Shell.
    //   PrismaShell.exe                 inicia a shell (esconde a barra de tarefas do Windows)
    //   PrismaShell.exe --preview       inicia sem mexer na barra do Windows (para testar)
    //   PrismaShell.exe --exit          fecha a shell em execucao e devolve a barra
    //   PrismaShell.exe --search        abre a busca na instancia em execucao
    //   PrismaShell.exe --hub           Prisma Hub (instalador de ferramentas)
    //   PrismaShell.exe --render-assets <pasta>   gera icone/logo/papeis de parede
    public class App : Application
    {
        public static double Scale = 1;
        public static bool TakeOver = true, RenderOnly;
        static Mutex mutex;
        static string[] Args;
        static EventWaitHandle quitEvt, searchEvt;
        static HwndSource hotkeySink;

        [STAThread]
        public static int Main(string[] args)
        {
            Args = args;
            var app = new App();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96.0;

            if (Has("--render-assets"))
            {
                Theme.Init();
                string dir = args.SkipWhile(a => a != "--render-assets").Skip(1).FirstOrDefault() ?? "assets";
                Assets.RenderAll(dir);
                return 0;
            }
            if (Has("--render-ui"))
            {
                TakeOver = false; RenderOnly = true;
                Config.Load();
                string acc = args.SkipWhile(a => a != "--accent").Skip(1).FirstOrDefault();
                if (acc != null) Theme.SetAccent(Theme.ParseHex(acc, Theme.DefaultAccent));
                Theme.Init();
                string dir = args.SkipWhile(a => a != "--render-ui").Skip(1).FirstOrDefault() ?? "ui";
                try { Snap.Run(dir); } catch (Exception ex) { Log.Write("render-ui: " + ex); return 1; }
                return 0;
            }
            if (Has("--bench"))
            {
                // medicoes de desempenho (nao toma a area de trabalho nem os atalhos)
                TakeOver = false; RenderOnly = true;
                Config.Load();
                Theme.Init();
                string dir = args.SkipWhile(a => a != "--bench").Skip(1).FirstOrDefault() ?? "bench";
                try { Bench.Run(dir); } catch (Exception ex) { Log.Write("bench: " + ex); return 1; }
                return 0;
            }
            if (Has("--test-glass"))
            {
                string dir = args.SkipWhile(a => a != "--test-glass").Skip(1).FirstOrDefault() ?? "glass";
                Log.Write("test-glass: " + Backdrop.SelfTest(dir));
                return 0;
            }
            if (Has("--test-sistemas")) { File.WriteAllText(args.SkipWhile(a => a != "--test-sistemas").Skip(1).FirstOrDefault() ?? "sistemas.txt", Systems.SelfTest()); return 0; }
            if (Has("--test-notify")) { Config.Load(); Log.Write("test-notify: " + Notify.SelfTest()); return 0; }
            if (Has("--exit")) { Signal("PrismaShell.Quit"); return 0; }
            if (Has("--stage-update"))
            {
                var rest = args.SkipWhile(a => a != "--stage-update").Skip(1).ToList();
                return rest.Count < 2 ? 1 : Updater.Stage(rest[0], rest[1]);
            }
            if (Has("--unintegrate"))
            {
                // usado pelo desinstalador: tira os hooks do Claude Code/Codex e a linha do perfil do PowerShell
                Config.Load();
                try { Agents.Integrate(false); } catch (Exception ex) { Log.Write("unintegrate agentes: " + ex.Message); }
                try { ShellHooks.Install(false); } catch (Exception ex) { Log.Write("unintegrate comandos: " + ex.Message); }
                return 0;
            }
            if (Has("--hub")) return RunHubMode(app);

            bool fresh;
            mutex = new Mutex(true, "PrismaShell", out fresh);
            if (!fresh && Has("--restart")) fresh = WaitMutex(12000);
            if (!fresh)
            {
                Signal("PrismaShell.Search");
                return 0;
            }
            TakeOver = !Has("--preview");
            Config.Load();
            Theme.SetAccent(Theme.ParseHex(Config.S.AccentColor, Theme.DefaultAccent));
            Theme.Init();
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log.Write("UI: " + e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.Write("FATAL: " + e.ExceptionObject);
                try { ExplorerTaskbar.Restore(); } catch { }
            };
            SystemEvents.SessionEnding += delegate { try { ExplorerTaskbar.Restore(); } catch { } };
            app.Startup += delegate { Start(); };
            app.Run();
            return 0;
        }

        static bool Has(string a) { return Args.Any(x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase)); }

        static bool WaitMutex(int ms)
        {
            try { return mutex.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; }
        }

        static void Signal(string name)
        {
            try
            {
                EventWaitHandle h;
                if (EventWaitHandle.TryOpenExisting(name, out h)) { h.Set(); h.Dispose(); }
            }
            catch { }
        }

        static int RunHubMode(App app)
        {
            bool fresh;
            var hubMutex = new Mutex(true, "PrismaShell.Hub", out fresh);
            if (!fresh && !Has("--install")) return 0;
            Config.Load();
            Theme.SetAccent(Theme.ParseHex(Config.S.AccentColor, Theme.DefaultAccent));
            Theme.Init();
            string[] ids = null;
            if (Has("--install")) ids = (Args.SkipWhile(a => a != "--install").Skip(1).FirstOrDefault() ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var w = new HubWindow(ids);
            app.Run(w);
            GC.KeepAlive(hubMutex);
            return 0;
        }

        static void Start()
        {
            var boot = Stopwatch.StartNew();
            AppIndex.Ready += OnIndexReady;
            AppIndex.Refresh();
            WindowTracker.Start();
            try { Media.Start(); } catch (Exception ex) { Log.Write("media: " + ex.Message); }
            try { Alarms.Start(); Agenda.Start(); } catch (Exception ex) { Log.Write("alarmes: " + ex.Message); }

            Agents.Start();
            Usage.Start();
            var island = new Island();
            var dock = new DockWindow();
            WindowTracker.Changed += delegate { dock.OnWindowsChanged(); };
            Config.Changed += delegate { dock.Configure(); };
            if (TakeOver && Config.S.HideTaskbar) ExplorerTaskbar.Hide();
            dock.Show();
            island.ApplyConfig();
            Wallpapers.Restore();
            if (TakeOver) Wallpapers.EnsureAccent();
            if (Has("--customize"))
            {
                var reopen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                reopen.Tick += delegate { reopen.Stop(); CustomizeWindow.Open("Ajustes"); };
                reopen.Start();
            }
            Notify.Start();
            HomeWindow.Watch();
            if (TakeOver && Config.S.AgentHooks && !Agents.Integrated()) Agents.Integrate(true);
            if (TakeOver && Config.S.CommandNotify && !ShellHooks.Installed()) ShellHooks.Install(true);
            var gamesScan = new DispatcherTimer { Interval = TimeSpan.FromSeconds(25) };
            gamesScan.Tick += delegate { gamesScan.Stop(); Games.Refresh(); };
            gamesScan.Start();

            WinKey.Enabled = Config.S.WinKeySearch;
            if (TakeOver) WinKey.Start();
            WinKey.Tapped += delegate { SearchWindow.Toggle(); };

            // Alt+Espaco tambem abre a busca
            var p = new HwndSourceParameters("PrismaHotkeys") { Width = 0, Height = 0, ParentWindow = new IntPtr(-3) };
            hotkeySink = new HwndSource(p);
            hotkeySink.AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
            {
                if (msg == Native.WM_HOTKEY && w.ToInt32() == 1) { handled = true; SearchWindow.Toggle(); }
                if (msg == Native.WM_HOTKEY && w.ToInt32() == 2) { handled = true; SearchWindow.AskScreen(); }
                return IntPtr.Zero;
            });
            Native.RegisterHotKey(hotkeySink.Handle, 1, 0x0001 | 0x4000, 0x20);
            // Win+Shift+A: pergunte ao Claude sobre a janela em primeiro plano
            if (!Native.RegisterHotKey(hotkeySink.Handle, 2, 0x0008 | 0x0004 | 0x4000, 0x41)) Log.Write("atalho Win+Shift+A em uso");
            ClipHistory.Attach(hotkeySink);
            Systems.Start();

            quitEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "PrismaShell.Quit");
            searchEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "PrismaShell.Search");
            var listener = new Thread(delegate()
            {
                var handles = new WaitHandle[] { quitEvt, searchEvt };
                while (true)
                {
                    int i = WaitHandle.WaitAny(handles);
                    if (i == 0) { UI(Quit); return; }
                    UI(delegate { SearchWindow.Toggle(); });
                }
            });
            listener.IsBackground = true;
            listener.Start();

            // coletas de geracao 2 em segundo plano, sem pausar a UI no meio de uma animacao
            try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; } catch { }

            // pre-aquece busca e Alt+Tab logo depois de a shell assentar: a primeira tecla Win ja abre na hora
            var warm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            warm.Tick += delegate { warm.Stop(); Prewarm(); };
            warm.Start();

            // devolve ao Windows a memoria que a shell nao esta usando (comeca 40 s apos iniciar, depois a cada 5 min).
            // Esvaziar o working set faz a proxima abertura pagar falta de pagina: so esvazia de verdade a cada
            // 30 min e, logo depois, aquece de novo a busca e o Alt+Tab.
            var trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
            DateTime lastTrim = DateTime.MinValue;
            trim.Tick += delegate
            {
                trim.Interval = TimeSpan.FromMinutes(5);
                if (SearchWindow.IsOpen || OverviewWindow.IsOpen) return;
                GC.Collect(2, GCCollectionMode.Optimized);
                if ((DateTime.Now - lastTrim).TotalMinutes < 30) return;
                lastTrim = DateTime.Now;
                Native.TrimMemory();
                var rewarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                rewarm.Tick += delegate { rewarm.Stop(); Prewarm(); };
                rewarm.Start();
            };
            trim.Start();

            var reindex = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            reindex.Tick += delegate { AppIndex.Refresh(); };
            reindex.Start();
            double sinceLaunch = 0;
            try { sinceLaunch = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds; } catch { }
            try { Updater.Start(Args.SkipWhile(x => x != "--updated").Skip(1).FirstOrDefault(), Has("--update-now")); } catch (Exception ex) { Log.Write("atualizacao: " + ex.Message); }
            Log.Write("Prisma Shell iniciada (takeover=" + TakeOver + ", escala=" + Scale + ", Start " + boot.ElapsedMilliseconds + " ms, desde o processo " + (int)sinceLaunch + " ms)");
        }

        static void Prewarm()
        {
            if (SearchWindow.IsOpen || OverviewWindow.IsOpen) return;
            try { SearchWindow.Prewarm(); } catch (Exception ex) { Log.Write("pre-aquecer busca: " + ex.Message); }
            // o Alt+Tab no proximo ciclo ocioso, para nao somar as duas montagens no mesmo quadro
            Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate
            {
                if (OverviewWindow.IsOpen) return;
                try { OverviewWindow.Prewarm(); } catch (Exception ex) { Log.Write("pre-aquecer alt+tab: " + ex.Message); }
            }));
        }

        // Fixa automaticamente apps conhecidos quando aparecem instalados (uma vez cada).
        static readonly string[][] AutoPins =
        {
            new[] { "Explorador de Arquivos", "File Explorer" },
            new[] { "Google Chrome", "Brave", "Firefox", "Microsoft Edge", "Opera GX Browser" },
            new[] { "Visual Studio Code", "Cursor" },
            new[] { "Terminal", "Windows Terminal", "Windows PowerShell" },
            new[] { "Discord" }, new[] { "Steam" }, new[] { "Spotify" }, new[] { "Xbox" },
            new[] { "Unity Hub" }, new[] { "Godot Engine", "Godot" }, new[] { "Epic Games Launcher" }, new[] { "Blender" },
            new[] { "WhatsApp" }, new[] { "ChatGPT" }, new[] { "Claude" },
            new[] { "Configurações", "Settings" }
        };

        static void OnIndexReady()
        {
            bool changed = false;
            foreach (var group in AutoPins)
            {
                string key = group[0];
                if (Config.S.AutoPinSeen.Contains(key)) continue;
                var app = AppIndex.FindByName(group);
                if (app == null) continue;
                Config.S.AutoPinSeen.Add(key);
                if (Config.S.Pins.Count >= 14) continue;
                if (Config.S.Pins.Any(p => p.Target == app.Target)) continue;
                var pin = new PinItem { Name = app.Name, Target = app.Target, Exe = app.Exe, Aumid = app.Aumid };
                if (key == "Explorador de Arquivos") { pin.Exe = @"C:\Windows\explorer.exe"; }
                int at = Config.S.Pins.FindIndex(p => p.Target != null && Directory.Exists(p.Target));
                if (key == "Configurações" || at < 0) Config.S.Pins.Add(pin); else Config.S.Pins.Insert(at, pin);
                changed = true;
            }
            if (!Config.S.FirstRunDone)
            {
                Config.S.FirstRunDone = true;
                string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(dl) && !Config.S.Pins.Any(p => p.Target == dl)) Config.S.Pins.Add(new PinItem { Name = "Downloads", Target = dl });
                changed = true;
            }
            if (changed) Config.Touch();
            else if (DockWindow.Instance != null) DockWindow.Instance.OnWindowsChanged();
        }

        public static void UI(Action a)
        {
            var c = Current;
            if (c != null) c.Dispatcher.BeginInvoke(a);
        }

        public static void RunHub()
        {
            try { Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--hub") { UseShellExecute = false }); }
            catch (Exception ex) { Log.Write("hub: " + ex.Message); }
        }

        public static void Restart() { Restart(""); }

        public static void Restart(string extra)
        {
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string args = (TakeOver ? "" : "--preview ") + "--restart" + (string.IsNullOrEmpty(extra) ? "" : " " + extra);
            try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false }); } catch { }
            Quit();
        }

        public static void Quit()
        {
            try
            {
                WinKey.Stop();
                WindowTracker.Stop();
                Systems.Stop();
                if (DockWindow.Instance != null) DockWindow.Instance.Close();
                WallpaperHost.Stop();
                if (TakeOver) Notify.RestoreBanners();
                ExplorerTaskbar.Restore();
                if (hotkeySink != null) Native.UnregisterHotKey(hotkeySink.Handle, 1);
                if (hotkeySink != null) Native.UnregisterHotKey(hotkeySink.Handle, 2);
                Log.Write("Prisma Shell encerrada");
            }
            catch (Exception ex) { Log.Write("quit: " + ex.Message); }
            try { mutex.ReleaseMutex(); } catch { }
            Current.Shutdown();
        }
    }
}


