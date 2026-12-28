using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Prisma
{
    public class Pkg { public string Name, Id, Special, Override; }

    public class Pack
    {
        public string Key, Title, Desc, Glyph;
        public bool Default;
        public List<Pkg> Items = new List<Pkg>();
        public Pack Add(string name, string id) { Items.Add(new Pkg { Name = name, Id = id }); return this; }
    }

    // Prisma Hub: escolhe pacotes de dev/jogos e instala tudo via winget, com progresso.
    public class HubWindow : Window
    {
        static readonly string Log = Path.Combine(Brand.Logs, "hub.log");
        readonly List<Pack> packs = Catalog();
        readonly HashSet<string> chosen = new HashSet<string>();
        readonly Grid page = new Grid();
        readonly TextBlock footInfo, countBig, countLabel;
        readonly Border installBtn;
        Border progressTrack;
        static readonly Brush RimBrush = Glass.Rim(), AccentRimBrush = Glass.AccentRim();
        readonly Dictionary<string, Tuple<TextBlock, TextBlock>> statusRows = new Dictionary<string, Tuple<TextBlock, TextBlock>>();
        Border progressFill;
        TextBlock progressText;
        readonly string[] preselect;

        public static List<Pack> Catalog()
        {
            var l = new List<Pack>();
            l.Add(new Pack { Key = "base", Title = "Essenciais de dev", Desc = "Git, editor, terminal moderno e compactador", Glyph = "\uE943", Default = true }
                .Add("Git", "Git.Git").Add("Visual Studio Code", "Microsoft.VisualStudioCode").Add("Windows Terminal", "Microsoft.WindowsTerminal").Add("PowerShell 7", "Microsoft.PowerShell").Add("7-Zip", "7zip.7zip"));
            l.Add(new Pack { Key = "runtimes", Title = "Runtimes de jogos", Desc = "Evita o erro de DLL faltando em jogos", Glyph = "\uE7FC", Default = true }
                .Add("Visual C++ 2015-2022 x64", "Microsoft.VCRedist.2015+.x64").Add("Visual C++ 2015-2022 x86", "Microsoft.VCRedist.2015+.x86").Add("DirectX (legado)", "Microsoft.DirectX").Add(".NET Desktop Runtime 8", "Microsoft.DotNet.DesktopRuntime.8"));
            l.Add(new Pack { Key = "web", Title = "Web & JavaScript", Desc = "Node.js LTS e Bun", Glyph = "\uE774" }
                .Add("Node.js LTS", "OpenJS.NodeJS.LTS").Add("Bun", "Oven-sh.Bun"));
            l.Add(new Pack { Key = "python", Title = "Python", Desc = "Python 3.12 e o gerenciador uv", Glyph = "\uE943" }
                .Add("Python 3.12", "Python.Python.3.12").Add("uv", "astral-sh.uv"));
            l.Add(new Pack { Key = "dotnet", Title = "C# / .NET", Desc = "SDK do .NET 8", Glyph = "\uE943" }
                .Add(".NET SDK 8", "Microsoft.DotNet.SDK.8"));
            var cpp = new Pack { Key = "cpp", Title = "C++ e jogos nativos", Desc = "Visual Studio 2022 com C++ para jogos + CMake (download grande)", Glyph = "\uE7FC" };
            cpp.Items.Add(new Pkg { Name = "Visual Studio 2022 Community", Id = "Microsoft.VisualStudio.2022.Community", Override = "--wait --quiet --norestart --add Microsoft.VisualStudio.Workload.NativeGame --add Microsoft.VisualStudio.Workload.NativeDesktop --includeRecommended" });
            cpp.Add("CMake", "Kitware.CMake");
            l.Add(cpp);
            l.Add(new Pack { Key = "unity", Title = "Unity", Desc = "Unity Hub (instale a versão do editor por ele)", Glyph = "\uE7FC" }.Add("Unity Hub", "Unity.UnityHub"));
            l.Add(new Pack { Key = "godot", Title = "Godot", Desc = "Engine open source, leve", Glyph = "\uE7FC" }.Add("Godot Engine", "GodotEngine.GodotEngine"));
            l.Add(new Pack { Key = "unreal", Title = "Unreal Engine", Desc = "Epic Games Launcher (a Unreal é baixada por ele)", Glyph = "\uE7FC" }.Add("Epic Games Launcher", "EpicGames.EpicGamesLauncher"));
            l.Add(new Pack { Key = "art", Title = "Arte 3D", Desc = "Blender", Glyph = "\uE790" }.Add("Blender", "BlenderFoundation.Blender"));
            l.Add(new Pack { Key = "games", Title = "Jogos e comunidade", Desc = "Steam, Discord e OBS para gravar/streamar", Glyph = "\uE7FC" }
                .Add("Steam", "Valve.Steam").Add("Discord", "Discord.Discord").Add("OBS Studio", "OBSProject.OBSStudio"));
            var linux = new Pack { Key = "linux", Title = "Containers & Linux", Desc = "WSL com Ubuntu e Docker Desktop (pede reinício)", Glyph = "\uE756" };
            linux.Items.Add(new Pkg { Name = "WSL + Ubuntu", Special = "wsl" });
            linux.Add("Docker Desktop", "Docker.DockerDesktop");
            l.Add(linux);
            var ai = new Pack { Key = "ai", Title = "IA para devs", Desc = "Claude Code, Codex, Gemini, Copilot e Qwen no terminal, modelos locais com Ollama", Glyph = "\uE945" };
            ai.Items.Add(new Pkg { Name = "Claude Code (CLI)", Special = "claude" });
            ai.Items.Add(new Pkg { Name = "Codex CLI", Special = "npm:@openai/codex" });
            ai.Items.Add(new Pkg { Name = "Gemini CLI", Special = "npm:@google/gemini-cli" });
            ai.Items.Add(new Pkg { Name = "Copilot CLI", Special = "npm:@github/copilot" });
            ai.Items.Add(new Pkg { Name = "Qwen Code", Special = "npm:@qwen-code/qwen-code" });
            ai.Add("Ollama", "Ollama.Ollama");
            l.Add(ai);
            l.Add(new Pack { Key = "aiapps", Title = "Apps de IA", Desc = "Claude e ChatGPT no desktop, também na busca e na Ilha", Glyph = "\uE8BD" }
                .Add("Claude", "Anthropic.Claude").Add("ChatGPT", "9PLM9XGG6VKS"));
            l.Add(new Pack { Key = "mobile", Title = "Mobile", Desc = "Android Studio", Glyph = "\uE8EA" }.Add("Android Studio", "Google.AndroidStudio"));
            l.Add(new Pack { Key = "browsers", Title = "Navegadores", Desc = "Chrome e Firefox para testar", Glyph = "\uE774" }.Add("Google Chrome", "Google.Chrome").Add("Firefox", "Mozilla.Firefox"));
            return l;
        }

        public HubWindow(string[] install)
        {
            preselect = install;
            Title = "Prisma Hub";
            Width = 980; Height = 680;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            try { Icon = Assets.Render(Assets.Logo(), 64); } catch { }

            foreach (var p in packs) if (p.Default) chosen.Add(p.Key);

            var shell = new DockPanel();
            // topo editorial: rotulo, titulo em duas linhas (a segunda no acento) e o total em numeral fino
            var top = new Grid { Margin = new Thickness(46, 40, 28, 6), Background = Brushes.Transparent };
            var head = new StackPanel();
            head.Children.Add(Ui.M(Ui.Caps("Prisma Hub", 10.5, Theme.SubBrush), 2, 0, 0, 12));
            head.Children.Add(Ui.Display("Monte seu setup,", 34, Theme.TextBrush, FontWeights.SemiBold));
            var q = Ui.Display("dev, jogos ou os dois?", 34, Theme.AccentLightBrush, FontWeights.SemiBold);
            q.Margin = new Thickness(0, -2, 0, 0);
            head.Children.Add(q);
            top.Children.Add(head);
            countBig = Ui.Display("0", 76, Theme.TextBrush, FontWeights.ExtraLight);
            countBig.TextTrimming = TextTrimming.None;
            countBig.HorizontalAlignment = HorizontalAlignment.Right;
            countBig.Margin = new Thickness(0, -12, 0, -10);
            System.Windows.Documents.Typography.SetNumeralAlignment(countBig, FontNumeralAlignment.Tabular);
            countLabel = Ui.Caps("ferramentas", 10.5, Theme.SubBrush);
            countLabel.HorizontalAlignment = HorizontalAlignment.Right;
            var stat = Ui.Col(countBig, countLabel);
            stat.HorizontalAlignment = HorizontalAlignment.Right;
            stat.VerticalAlignment = VerticalAlignment.Bottom;
            stat.Margin = new Thickness(0, 0, 18, 4);
            top.Children.Add(stat);
            var close = Ui.Button(Ui.Glyph("\uE8BB", 11, Theme.SubBrush), 15, Brushes.Transparent, Theme.B(0xFFFFFF, 26), delegate { Close(); });
            close.Width = close.Height = 30;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(0, -14, 0, 0);
            top.Children.Add(close);
            top.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) try { DragMove(); } catch { } };
            DockPanel.SetDock(top, System.Windows.Controls.Dock.Top);
            shell.Children.Add(top);

            // rodape
            var foot = new Grid { Height = 84, Margin = new Thickness(46, 0, 34, 0) };
            footInfo = Ui.Text("", 13, Theme.SubBrush, FontWeights.Medium);
            footInfo.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(footInfo);
            var later = Ui.Button(Ui.M(Ui.Text("Agora não", 14, Theme.TextBrush, FontWeights.Medium), 20, 10, 20, 11), 21, Theme.B(0xFFFFFF, 18), Theme.B(0xFFFFFF, 34), delegate { Close(); });
            later.BorderBrush = Glass.Rim(); later.BorderThickness = new Thickness(1);
            installBtn = Ui.Button(Ui.M(Ui.Text("Instalar", 14, Theme.TextBrush, FontWeights.SemiBold), 28, 10, 28, 11), 21, Theme.AccentBrush, Theme.AccentLightBrush, delegate { StartInstall(); });
            installBtn.BorderBrush = Glass.Rim(); installBtn.BorderThickness = new Thickness(1);
            var btns = Ui.Row(later, Ui.M(installBtn, 10, 0, 0, 0));
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            btns.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(btns);
            DockPanel.SetDock(foot, System.Windows.Controls.Dock.Bottom);
            shell.Children.Add(foot);
            shell.Children.Add(page);

            // painel de vidro grafite com marca d'agua cortada e borda Liquid Glass
            const double R = 28;
            var panel = new Grid();
            panel.SizeChanged += delegate(object s, SizeChangedEventArgs e) { panel.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), R, R); };
            panel.Children.Add(new Border { Background = new LinearGradientBrush(Theme.C(0x15141A), Theme.C(0x08070B), 90) });
            panel.Children.Add(new Border { Background = Glass.Sheen() });
            panel.Children.Add(new Border { Background = Glass.NoiseBrush() });
            var wm = Ui.Display("SETUP", 230, Theme.B(Theme.AccentRgb, 30), FontWeights.Bold);
            wm.TextTrimming = TextTrimming.None;
            wm.HorizontalAlignment = HorizontalAlignment.Right;
            wm.VerticalAlignment = VerticalAlignment.Bottom;
            wm.Margin = new Thickness(0, 0, -24, -56);
            wm.IsHitTestVisible = false;
            panel.Children.Add(wm);
            panel.Children.Add(shell);
            panel.Children.Add(Glass.Liquid(R));
            Content = new Border { CornerRadius = new CornerRadius(R), Background = Theme.B(0x0A090E, 255), Child = panel, Margin = new Thickness(20), Effect = Ui.Shadow(40, 12, 0.5) };

            if (preselect != null && preselect.Length > 0) Loaded += delegate { RunInstall(packs.SelectMany(p => p.Items).Where(i => preselect.Contains(i.Id ?? i.Special)).ToList()); };
            else RenderPicker();
        }

        void RenderPicker()
        {
            page.Children.Clear();
            var wrap = new WrapPanel { Margin = new Thickness(46, 14, 16, 0) };
            foreach (var p in packs) wrap.Children.Add(PackCard(p));
            page.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            UpdateFoot();
        }

        FrameworkElement PackCard(Pack p)
        {
            bool on = chosen.Contains(p.Key);
            var g = new Grid { Margin = new Thickness(16, 14, 14, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = on ? Theme.B(Theme.AccentRgb, 70) : Theme.B(0xFFFFFF, 13), Child = Ui.Glyph(p.Glyph, 17, on ? Theme.TextBrush : Theme.SubBrush), VerticalAlignment = VerticalAlignment.Top };
            g.Children.Add(ic);
            var col = new StackPanel { Margin = new Thickness(12, 0, 8, 0) };
            col.Children.Add(Ui.Text(p.Title, 15, Theme.TextBrush, FontWeights.SemiBold));
            var d = Ui.Text(p.Desc, 12, Theme.SubBrush, FontWeights.Normal);
            d.TextWrapping = TextWrapping.Wrap;
            col.Children.Add(d);
            var items = Ui.Text(string.Join(" · ", p.Items.Select(i => i.Name)), 11.5, Theme.WeakBrush, FontWeights.Medium);
            items.TextWrapping = TextWrapping.Wrap;
            items.Margin = new Thickness(0, 6, 0, 0);
            col.Children.Add(items);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);
            var check = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Top, Background = on ? Theme.AccentBrush : Brushes.Transparent, BorderBrush = on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 60), BorderThickness = new Thickness(1.5) };
            if (on) check.Child = Ui.Glyph("\uE73E", 11, Theme.TextBrush);
            Grid.SetColumn(check, 2);
            g.Children.Add(check);
            Brush rest = on ? Theme.B(Theme.AccentRgb, 26) : Theme.B(0xFFFFFF, 8), hover = on ? Theme.B(Theme.AccentRgb, 34) : Theme.B(0xFFFFFF, 14);
            var card = new Border
            {
                Width = 420, MinHeight = 112, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 14, 14), Cursor = Cursors.Hand,
                Background = rest, BorderBrush = on ? AccentRimBrush : RimBrush, BorderThickness = new Thickness(1), Child = g
            };
            card.MouseEnter += delegate { card.Background = hover; };
            card.MouseLeave += delegate { card.Background = rest; };
            card.MouseLeftButtonUp += delegate { if (!chosen.Remove(p.Key)) chosen.Add(p.Key); RenderPicker(); };
            return card;
        }

        void UpdateFoot()
        {
            int n = packs.Where(p => chosen.Contains(p.Key)).Sum(p => p.Items.Count);
            countBig.Text = n.ToString();
            countLabel.Text = Ui.Caps(n == 1 ? "ferramenta" : "ferramentas", 10.5, Theme.SubBrush).Text;
            footInfo.Text = n == 0 ? "Escolha pelo menos um pacote." : "Tudo pelo winget, direto das fontes oficiais.";
            installBtn.Opacity = n == 0 ? 0.4 : 1;
        }

        static bool Elevated()
        {
            using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        bool finished;

        void StartInstall()
        {
            if (finished) { Close(); return; }
            var list = packs.Where(p => chosen.Contains(p.Key)).SelectMany(p => p.Items).ToList();
            if (list.Count == 0) return;
            if (!Elevated())
            {
                // um unico pedido de UAC para tudo
                try
                {
                    string ids = string.Join(",", list.Select(i => i.Id ?? i.Special));
                    var psi = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--hub --install " + ids) { UseShellExecute = true, Verb = "runas" };
                    Process.Start(psi);
                    Close();
                }
                catch { footInfo.Text = "É preciso permitir o acesso de administrador para instalar."; }
                return;
            }
            RunInstall(list);
        }

        void RunInstall(List<Pkg> list)
        {
            page.Children.Clear();
            installBtn.Visibility = Visibility.Collapsed;
            countBig.Text = list.Count.ToString();
            countLabel.Text = Ui.Caps("na fila", 10.5, Theme.SubBrush).Text;
            var col = new StackPanel { Margin = new Thickness(46, 14, 46, 0) };
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 22), Margin = new Thickness(0, 8, 0, 10) };
            progressFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            track.Child = progressFill;
            progressTrack = track;
            progressText = Ui.Text("Preparando o winget…", 13, Theme.SubBrush, FontWeights.Medium);
            col.Children.Add(progressText);
            col.Children.Add(track);
            var rowsPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var p in list)
            {
                var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var st = Ui.Glyph("\uEA3A", 12, Theme.WeakBrush);
                st.HorizontalAlignment = HorizontalAlignment.Left;
                g.Children.Add(st);
                var name = Ui.Text(p.Name, 14, Theme.TextBrush, FontWeights.Medium);
                Grid.SetColumn(name, 1);
                g.Children.Add(name);
                var info = Ui.Text("na fila", 12, Theme.WeakBrush, FontWeights.Normal);
                Grid.SetColumn(info, 2);
                g.Children.Add(info);
                rowsPanel.Children.Add(g);
                statusRows[p.Id ?? p.Special] = Tuple.Create(st, info);
            }
            col.Children.Add(rowsPanel);
            page.Children.Add(new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            footInfo.Text = "Pode continuar usando o PC. Logs em " + Log;

            var t = new Thread(delegate() { Worker(list); });
            t.IsBackground = true;
            t.Start();
        }

        void Set(string key, string glyph, Brush color, string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                Tuple<TextBlock, TextBlock> r;
                if (!statusRows.TryGetValue(key, out r)) return;
                r.Item1.Text = glyph; r.Item1.Foreground = color;
                r.Item2.Text = text;
            }));
        }

        void Progress(int done, int total, string text)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                progressText.Text = text;
                progressFill.Width = Math.Max(4, progressTrack.ActualWidth * done / Math.Max(1, total));
                countBig.Text = (total - done).ToString();
                if (done >= total) countLabel.Text = Ui.Caps("prontas", 10.5, Theme.SubBrush).Text;
            }));
        }

        static void Write(string s)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(Log)); File.AppendAllText(Log, DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine); } catch { }
        }

        static int Run(string exe, string args, int timeoutMin)
        {
            Write("> " + exe + " " + args);
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (!string.IsNullOrWhiteSpace(e.Data) && e.Data.Trim().Length > 2) Write("  " + e.Data.Trim()); };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (!string.IsNullOrWhiteSpace(e.Data)) Write("  ! " + e.Data.Trim()); };
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMin * 60 * 1000)) { try { p.Kill(); } catch { } return -999; }
                    Write("  exit " + p.ExitCode);
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { Write("  erro: " + ex.Message); return -998; }
        }

        static string Winget()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string alias = Path.Combine(local, @"Microsoft\WindowsApps\winget.exe");
            if (File.Exists(alias)) return alias;
            try
            {
                var dirs = Directory.GetDirectories(@"C:\Program Files\WindowsApps", "Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe");
                foreach (var d in dirs.OrderByDescending(x => x)) if (File.Exists(Path.Combine(d, "winget.exe"))) return Path.Combine(d, "winget.exe");
            }
            catch { }
            return "winget.exe";
        }

        void Worker(List<Pkg> list)
        {
            Write("==== Prisma Hub: " + list.Count + " itens");
            string ensure = Path.Combine(Brand.Root, @"Setup\ensure-winget.ps1");
            if (File.Exists(ensure)) Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + ensure + "\" -LogPath \"" + Path.Combine(Brand.Logs, "winget.log") + "\"", 10);
            string wg = Winget();
            int done = 0, ok = 0;
            foreach (var p in list)
            {
                string key = p.Id ?? p.Special;
                Progress(done, list.Count, "Instalando " + p.Name + "…  (" + (done + 1) + " de " + list.Count + ")");
                Set(key, "\uE895", Theme.AccentLightBrush, "instalando…");
                int code;
                if (p.Special == "wsl") code = Run("wsl.exe", "--install -d Ubuntu", 30);
                else if (p.Special == "claude" || (p.Special ?? "").StartsWith("npm:"))
                {
                    string pkg = p.Special == "claude" ? "@anthropic-ai/claude-code" : p.Special.Substring(4);
                    string npm = @"C:\Program Files\nodejs\npm.cmd";
                    if (!File.Exists(npm)) { Run(wg, "install -e --id OpenJS.NodeJS.LTS --silent --accept-package-agreements --accept-source-agreements", 20); }
                    code = File.Exists(npm) ? Run("cmd.exe", "/c \"\"" + npm + "\" install -g " + pkg + "\"", 15) : -997;
                }
                else
                {
                    string args = "install -e --id " + p.Id + " --silent --accept-package-agreements --accept-source-agreements";
                    if (p.Override != null) args += " --override \"" + p.Override + "\"";
                    code = Run(wg, args, 90);
                }
                bool success = code == 0 || code == -1978335189 || code == -1978335135 || code == 3010;
                if (success) { ok++; Set(key, "\uE73E", Theme.AccentLightBrush, code == 0 || code == 3010 ? "instalado" : "já estava instalado"); }
                else Set(key, "\uE711", Theme.B(0xF0566A, 255), "falhou (código " + code + ")");
                done++;
            }
            Progress(done, list.Count, ok == list.Count ? "Tudo pronto. Alguns itens pedem reiniciar o PC." : ok + " de " + list.Count + " instalados. Veja o log para os que falharam.");
            Write("==== fim: " + ok + "/" + list.Count);
            Dispatcher.BeginInvoke(new Action(delegate
            {
                finished = true;
                installBtn.Visibility = Visibility.Visible;
                ((TextBlock)installBtn.Child).Text = "Concluir";
            }));
        }
    }
}
