using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Prisma
{
    // --render-ui <pasta>: desenha as telas em PNG sem abrir janelas (para revisao visual). Usa dados de exemplo.
    public static class Snap
    {
        static void Pump(int ms)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < until)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
                Dispatcher.PushFrame(frame);
                System.Threading.Thread.Sleep(15);
            }
        }

        static void Save(FrameworkElement e, double w, double h, string path)
        {
            e.Measure(new Size(w, h));
            e.Arrange(new Rect(0, 0, w, h));
            e.UpdateLayout();
            Pump(1200);
            e.UpdateLayout();
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(40, 38, 48)), null, new Rect(0, 0, w, h));
                var vb = new VisualBrush(e) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, w, h), AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                dc.DrawRectangle(vb, null, new Rect(0, 0, w, h));
            }
            var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            using (var fs = File.Create(path))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                enc.Save(fs);
            }
        }

        static void Fake()
        {
            Config.S.DisplayName = "Alex"; // capturas nunca mostram o nome real do Windows
            Agents.Sessions.Add(new AgentSession { Id = "a", Source = "claude", Cwd = @"D:\projects\orbit-api", State = "working", Detail = "Refatorando o módulo de autenticação e rodando os testes" });
            Agents.Sessions.Add(new AgentSession { Id = "b", Source = "codex", Cwd = @"D:\projects\game-jam", State = "done", Detail = "Adicionei o sistema de inventário e os testes passaram" });
            Agents.ClaudeProcs = 1; Agents.CodexProcs = 1;
            AiTools.Get("claude").Running = 1; AiTools.Get("codex").Running = 1; AiTools.Get("gemini").Running = 1;
            foreach (var a in AiApps.All) a.Running = true;
            Config.S.HomeWidgets = new List<string> { "weather", "world", "countdown", "agents", "system" };
            Config.S.HomeStats = true;
            Config.S.WeatherCity = "Lisboa";
            Weather.Temp = 19; Weather.Code = 2; Weather.Day = true; Weather.Place = "Lisboa";
            Config.S.WorldClocks = new List<string> { "Nova York|Eastern Standard Time", "Tóquio|Tokyo Standard Time" };
            Config.S.CountdownLabel = "Lançamento";
            Config.S.CountdownDate = DateTime.Today.AddDays(12).ToString("dd/MM/yyyy");
            Usage.HasClaude = Usage.HasCodex = true;
            Usage.ClaudeToday = 2480000; Usage.Claude5h = 910000; Usage.ClaudeMessagesToday = 143;
            Usage.CodexPrimary = 37; Usage.CodexPrimaryWindow = 300; Usage.CodexSecondary = 12; Usage.CodexSecondaryWindow = 10080; Usage.CodexToday = 640000;
            long[] cw = { 1200000, 3400000, 800000, 0, 4100000, 2900000, 2480000 }, xw = { 0, 500000, 200000, 0, 900000, 300000, 640000 };
            Array.Copy(cw, Usage.ClaudeWeek, 7); Array.Copy(xw, Usage.CodexWeek, 7);
            ClipHistory.Items.Add(new ClipEntry { Text = "git push origin feat/auth --force-with-lease", Code = true, At = DateTime.Now.AddMinutes(-2) });
            ClipHistory.Items.Add(new ClipEntry { Text = "https://github.com/DnDev77/prisma-shell/pull/42", At = DateTime.Now.AddMinutes(-9) });
            ClipHistory.Items.Add(new ClipEntry { Text = "const user = await db.users.findUnique({ where: { id } });", Code = true, At = DateTime.Now.AddMinutes(-31) });
            ClipHistory.Items.Add(new ClipEntry { Text = "Reunião movida para quinta, 15h. Levar o protótipo.", At = DateTime.Now.AddHours(-2) });
            if (Config.S.Snippets.Count == 0) { Config.S.Snippets.Add("npm run dev -- --host"); Config.S.Snippets.Add("docker compose up -d"); }
        }

        const string SampleMd = "O erro vem do **`await` fora de uma função `async`** na linha 12.\n\n## Como corrigir\n\n1. Marque o handler como `async`\n2. Trate a falha com `try/catch`\n\n```ts\napp.get(\"/users/:id\", async (req, res) => {\n  const user = await db.users.findUnique({ where: { id: req.params.id } });\n  res.json(user);\n});\n```\n\n> Dica: rode `npm run lint` para achar outros casos.";

        // estilos do Dock: um PNG por estilo, mais variacoes de indicador, cantos e ampliacao
        static void SnapDock(string dir)
        {
            double w, h;
            foreach (var s in DockLook.All)
            {
                var e = DockWindow.SnapContent(s[0], "dot", "", -1, out w, out h);
                Save(e, w, h, Path.Combine(dir, "dock-" + s[0] + ".png"));
            }
            var m = DockWindow.SnapContent("glass", "bar", "pill", 4, out w, out h);
            Save(m, w, h, Path.Combine(dir, "dock-glass-bar-pill-hover.png"));
            m = DockWindow.SnapContent("compact", "none", "square", -1, out w, out h);
            Save(m, w, h, Path.Combine(dir, "dock-compact-none-square.png"));
            m = DockWindow.SnapContent("floating", "bar", "", 3, out w, out h);
            Save(m, w, h, Path.Combine(dir, "dock-floating-bar-hover.png"));
            // cada monitor, em cada borda, normal e lotado (todos os widgets): nada pode sair cortado
            int k = 1;
            var widgets = Config.S.Widgets;
            var places = Config.S.DockPlaces;
            Config.S.DockPlaces = new Dictionary<string, string>();
            foreach (var mon in DockMonitors.All().OrderByDescending(x => x.Primary))
            {
                foreach (var edge in new[] { "bottom", "left", "right" })
                    foreach (bool full in new[] { false, true })
                    {
                        DockMonitors.SetPlace(mon, edge);
                        Config.S.Widgets = full ? DockWidget.All.ToList() : widgets;
                        m = DockWindow.SnapContent("glass", "dot", "", full ? -1 : 2, mon.Device, out w, out h);
                        Save(m, w, h, Path.Combine(dir, "dock-monitor-" + k + "-" + edge + (full ? "-cheio" : "") + ".png"));
                    }
                k++;
            }
            Config.S.Widgets = widgets;
            Config.S.DockPlaces = places;
        }

        public static void Run(string dir)
        {
            if (Environment.GetCommandLineArgs().Any(a => a == "--only-dock")) { Directory.CreateDirectory(dir); AppIndex.Refresh(); Pump(1500); try { WindowTracker.Refresh(); } catch { } SnapDock(dir); Save(CustomizeWindow.SnapContent("Ajustes"), 1152, 900, Path.Combine(dir, "customize-settings.png")); Save(CustomizeWindow.SnapContent("Ajustes", "dock"), 1152, 900, Path.Combine(dir, "customize-dock.png")); Save(CustomizeWindow.SnapContent("Ajustes", "posicao do dock"), 1152, 900, Path.Combine(dir, "customize-dock-posicao.png")); return; }
            Directory.CreateDirectory(dir);
            AppIndex.Refresh();
            var until = DateTime.Now.AddSeconds(20);
            while (AppIndex.Loaded == DateTime.MinValue && DateTime.Now < until) Pump(200);
            Pump(1200);
            Fake();
            if (IslandShots.Only) { IslandShots.Run(dir, Save); return; }
            Save(SearchWindow.SnapContent(""), 800, 600, Path.Combine(dir, "search-empty.png"));
            Save(SearchWindow.SnapContent("vs"), 800, 600, Path.Combine(dir, "search-vs.png"));
            Save(new Island().SnapContent(0), 780, 250, Path.Combine(dir, "island.png"));
            Save(new Island().SnapContent(1), 780, 250, Path.Combine(dir, "island-ai.png"));
            Save(new Island().SnapAgentLive(), 780, 80, Path.Combine(dir, "island-agent-live.png"));
            var req = new AgentRequest { Id = "x", SessionId = "a", Source = "claude", Tool = "Bash", Summary = "npm run test -- --coverage", Cwd = @"D:\projects\orbit-api" };
            Save(new Island().SnapToast(req), 780, 120, Path.Combine(dir, "island-permission.png"));
            Save(CustomizeWindow.SnapContent("Todos"), 1152, 732, Path.Combine(dir, "customize.png"));
            Save(CustomizeWindow.SnapContent("Ajustes"), 1152, 732, Path.Combine(dir, "customize-settings.png"));
            Save(CustomizeWindow.SnapContent("Ajustes", "claude"), 1152, 732, Path.Combine(dir, "customize-ai.png"));
            Save(CustomizeWindow.SnapContent("Papel de parede"), 1152, 732, Path.Combine(dir, "customize-wallpaper.png"));
            Save(HomeWindow.SnapContent(true, 1600, 900), 1600, 900, Path.Combine(dir, "home.png"));
            Save(SearchWindow.SnapAnswer("por que meu endpoint dá erro de await?", SampleMd, false), 800, 600, Path.Combine(dir, "search-answer.png"));
            Save(SearchWindow.SnapAnswer("O que tem nesta tela?", "Você está no **VS Code** com o arquivo `auth.ts` aberto e **3 erros** no painel de problemas.\n\n- O import de `jsonwebtoken` não foi encontrado\n- Rode `npm i jsonwebtoken @types/jsonwebtoken`", true), 800, 600, Path.Combine(dir, "search-screen.png"));
            Save(SearchWindow.SnapContent("modo"), 800, 600, Path.Combine(dir, "search-modo.png"));
            Save(new Island().SnapContent(3), 780, 250, Path.Combine(dir, "island-clip.png"));
            Save(new Island().SnapCommand(new CommandResult { Command = "npm run build", Dir = @"D:\projects\orbit-api", Exit = 0, Seconds = 94 }), 780, 120, Path.Combine(dir, "island-command.png"));
            Save(new Island().SnapCommand(new CommandResult { Command = "dotnet test", Dir = @"D:\projects\game-jam", Exit = 1, Seconds = 41 }), 780, 120, Path.Combine(dir, "island-command-fail.png"));
            Save(CustomizeWindow.SnapContent("Inicialização"), 1152, 732, Path.Combine(dir, "customize-startup.png"));
            IslandShots.Run(dir, Save);
            try { WindowTracker.Refresh(); } catch { }
            RECT wk; RECT mn = Native.PrimaryMonitor(out wk);
            Save(OverviewWindow.SnapContent(), mn.Width / App.Scale, mn.Height / App.Scale, Path.Combine(dir, "overview.png"));
            SnapDock(dir);
            bool gamesReady = false;
            Games.Ready += delegate { gamesReady = true; };
            Games.Refresh(true);
            var gUntil = DateTime.Now.AddSeconds(15);
            while (!gamesReady && DateTime.Now < gUntil) Pump(200);
            Save(GamesWindow.SnapContent(), 1160, 760, Path.Combine(dir, "games.png"));
            Save(GameHud.SnapContent(), 520, 60, Path.Combine(dir, "gamehud.png"));
            var aw = DockWidget.Create("agents", 52) as AgentsWidget;
            if (aw != null) { var al = aw.SnapList(); var ab = new Border { Width = 330, Padding = new Thickness(14), Background = new SolidColorBrush(Color.FromRgb(20, 18, 26)), Child = al }; Save(ab, 330, 600, Path.Combine(dir, "agents-popup.png")); }
            Save(ControlCenter.SnapContent(), 420, 560, Path.Combine(dir, "control-center.png"));
            Save(SnapBar.SnapContent(), 520, 110, Path.Combine(dir, "snap-layouts.png"));
            Save(CustomizeWindow.SnapContent("Ajustes", "janelas e sistema"), 1152, 732, Path.Combine(dir, "customize-sistemas.png"));
            Save(SearchWindow.SnapContent("central"), 800, 600, Path.Combine(dir, "search-central.png"));
            Save(NoticeWindow.Snap(new AppNotice { App = "Discord", Aumid = "com.squirrel.Discord.Discord", Title = "joao_dev", Body = "bora testar o build novo hoje à noite?" }), 440, 150, Path.Combine(dir, "notice.png"));

            var strip = new WrapPanel { Margin = new Thickness(20), Background = new SolidColorBrush(Color.FromRgb(22, 20, 29)) };
            foreach (var id in DockWidget.All)
            {
                var w = DockWidget.Create(id, 52);
                if (w == null) continue;
                w.Margin = new Thickness(8);
                strip.Children.Add(w);
            }
            Save(strip, 1300, 200, Path.Combine(dir, "widgets.png"));

            var hub = new HubWindow(null);
            var hc = (FrameworkElement)hub.Content;
            hub.Content = null;
            Save(hc, 980, 680, Path.Combine(dir, "hub.png"));
        }
    }
}
