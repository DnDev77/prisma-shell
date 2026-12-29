using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Prisma
{
    // uma opcao do menu de um resultado da busca. Text nulo = linha divisoria.
    public class ResultOption
    {
        public string Text, Key, Done;   // Key: atalho mostrado a direita; Done: aviso no rodape (a busca continua aberta)
        public Action Run;
    }

    // As opcoes de cada resultado (botao direito, seta para a direita ou Shift+F10): abrir, administrador, fixar, pasta, caminho...
    public static class SearchMenu
    {
        static readonly string[] Runnable = { ".exe", ".bat", ".cmd", ".msc" };

        public static List<ResultOption> For(SearchResult r)
        {
            var l = new List<ResultOption>();
            if (r == null || r.Run == null) return l;
            if (r.App != null) App_(l, r);
            else if (r.Project != null) Folder(l, r, r.Project.Path, r.Project.Name);
            else if (r.Game != null) Game_(l, r);
            else if (r.File != null && Directory.Exists(r.File)) Folder(l, r, r.File, null);
            else if (r.File != null) File_(l, r);
            else
            {
                Add(l, r.Badge == "Calculadora" ? "Copiar" : "Abrir", "↵", r.Run);
                if (r.AltRun != null) Add(l, r.AltHint, "Ctrl+↵", r.AltRun);
            }
            return l;
        }

        // Ctrl+Shift+Enter, como no menu Iniciar. Nulo quando o resultado nao roda como administrador.
        public static Action Admin(SearchResult r)
        {
            if (r == null) return null;
            if (r.App != null)
            {
                var app = r.App;
                if (!IsRunnable(TargetOf(app))) return null;
                return delegate { Elevate(app.Target, app.Exe); Config.CountLaunch(app.Target); };
            }
            if (r.File != null && IsRunnable(r.File)) { string f = r.File; return delegate { Elevate(f, null); }; }
            return null;
        }

        static void App_(List<ResultOption> l, SearchResult r)
        {
            var app = r.App;
            string file = TargetOf(app);
            var admin = Admin(r);
            Add(l, "Abrir", "↵", r.Run);
            if (admin != null) Add(l, "Executar como administrador", "Ctrl+Shift+↵", admin);
            Line(l);
            Pin(l, new PinItem { Name = app.Name, Target = app.Target, Exe = app.Exe, Aumid = app.Aumid });
            if (file != null) { Line(l); Reveal(l, r, file); CopyPath(l, file); }
            // o que vem com o Windows nao aparece na lista de desinstalar
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (Packaged(app) || (file != null && !file.StartsWith(win, StringComparison.OrdinalIgnoreCase)))
            {
                Line(l);
                Add(l, "Desinstalar…", null, delegate { AppIndex.Open("ms-settings:appsfeatures", null); });
            }
        }

        static void Game_(List<ResultOption> l, SearchResult r)
        {
            var g = r.Game;
            Add(l, "Jogar", "↵", r.Run);
            // sem o exe, um link da loja (steam://) ficaria sem icone no Dock
            if (g.Exe != null || !g.Launch.Contains("://")) { Line(l); Pin(l, new PinItem { Name = g.Name, Target = g.Launch, Exe = g.Exe }); }
            if (g.Dir != null) { Line(l); Add(l, "Abrir pasta", "Ctrl+↵", r.AltRun); CopyPath(l, g.Dir); }
        }

        static void Folder(List<ResultOption> l, SearchResult r, string dir, string project)
        {
            Add(l, "Abrir", "↵", r.Run);
            if (project != null) Add(l, "Abrir pasta", null, delegate { AppIndex.Open(dir, null); });
            Add(l, "Abrir no terminal", project != null ? "Ctrl+↵" : null, delegate { AppIndex.Terminal(dir, null); });
            Line(l);
            Pin(l, new PinItem { Name = project ?? new DirectoryInfo(dir).Name, Target = dir });
            Line(l);
            Reveal(l, project != null ? null : r, dir);
            CopyPath(l, dir);
        }

        static void File_(List<ResultOption> l, SearchResult r)
        {
            string f = r.File, ext = Ext(f);
            var admin = Admin(r);
            Add(l, "Abrir", "↵", r.Run);
            if (admin != null) Add(l, "Executar como administrador", "Ctrl+Shift+↵", admin);
            else if (ext != ".lnk" && ext != ".url") Add(l, "Abrir com…", null, delegate { AppIndex.Open("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + f); });
            Line(l);
            Pin(l, new PinItem { Name = Path.GetFileNameWithoutExtension(f), Target = f, Exe = ext == ".exe" ? f : null });
            Line(l);
            Reveal(l, r, f);
            CopyPath(l, f);
        }

        // ------------------------------------------------------------ opcoes repetidas
        static void Add(List<ResultOption> l, string text, string key, Action run) { l.Add(new ResultOption { Text = text, Key = key, Run = run }); }
        static void Line(List<ResultOption> l) { l.Add(new ResultOption()); }

        static void Pin(List<ResultOption> l, PinItem pin)
        {
            bool on = Config.S.Pins.Any(p => Same(p, pin));
            l.Add(new ResultOption
            {
                Text = on ? "Remover do Dock" : "Fixar no Dock", Done = on ? "Removido do Dock" : "Fixado no Dock",
                Run = delegate
                {
                    Config.S.Pins.RemoveAll(p => Same(p, pin));
                    if (!on) Config.S.Pins.Add(pin);
                    Config.Touch();
                }
            });
        }

        // um app aberto e fixado pelo Dock pode ter ficado com o caminho do exe no lugar do id do menu Iniciar
        static bool Same(PinItem a, PinItem b)
        {
            return string.Equals(a.Target, b.Target, StringComparison.OrdinalIgnoreCase) || (b.Exe != null && string.Equals(a.Target, b.Exe, StringComparison.OrdinalIgnoreCase));
        }

        static void Reveal(List<ResultOption> l, SearchResult r, string path)
        {
            Add(l, "Mostrar no Explorador", r != null && r.AltRun != null ? "Ctrl+↵" : null, delegate { AppIndex.Open("explorer.exe", "/select,\"" + path + "\""); });
        }

        static void CopyPath(List<ResultOption> l, string path)
        {
            l.Add(new ResultOption { Text = "Copiar caminho", Done = "Caminho copiado", Run = delegate { Clipboard.SetText(path); } });
        }

        // ------------------------------------------------------------ apps
        static string Ext(string path) { try { return Path.GetExtension(path).ToLowerInvariant(); } catch { return ""; } }
        static bool IsRunnable(string path) { return path != null && Runnable.Contains(Ext(path)); }
        static bool Packaged(AppEntry a) { return a.Parsing.Contains("!"); }   // app da Loja: nao roda como administrador

        // arquivo por tras do app; os consoles do Windows (.msc) nao tem Exe no indice, entao pergunta ao atalho
        static string TargetOf(AppEntry a)
        {
            if (Packaged(a)) return null;
            string path = a.Exe;
            if (path == null)
            {
                try
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    dynamic item = shell.NameSpace("shell:AppsFolder").ParseName(a.Parsing);
                    if (item != null) path = item.ExtendedProperty("System.Link.TargetParsingPath") as string;
                }
                catch (Exception ex) { Log.Write("atalho de " + a.Name + ": " + ex.Message); }
            }
            return path != null && File.Exists(path) ? path : null;
        }

        // Pelo item do menu Iniciar, e nao direto pelo exe: o atalho pode ter parametros (VALORANT, Git Bash).
        // Em outra thread: a chamada so volta depois da resposta no aviso do Windows, e o Dock congelaria.
        static void Elevate(string target, string exe)
        {
            var t = new Thread(delegate()
            {
                if (!RunAs(target) && exe != null) RunAs(exe);
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static bool RunAs(string target)
        {
            try
            {
                var psi = new ProcessStartInfo(target) { Verb = "runas", UseShellExecute = true };
                if (File.Exists(target)) psi.WorkingDirectory = Path.GetDirectoryName(target);
                Process.Start(psi);
                return true;
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return true;   // a pessoa respondeu "Nao" no aviso
                Log.Write("administrador " + target + ": " + ex.Message);
            }
            catch (Exception ex) { Log.Write("administrador " + target + ": " + ex.Message); }
            return false;
        }

        // ------------------------------------------------------------ visual (o mesmo menu do Dock)
        public static ContextMenu Build(List<ResultOption> options, Action<ResultOption> pick)
        {
            var m = new ContextMenu { FontFamily = Theme.Font, Style = (Style)Application.Current.Resources["PrismaMenu"] };
            foreach (var o in options)
            {
                if (o.Text == null) { m.Items.Add(new Separator()); continue; }
                var opt = o;
                var g = new Grid { MinWidth = 230 };
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(Ui.Text(o.Text, 13, Theme.TextBrush, FontWeights.Medium));
                if (o.Key != null)
                {
                    var k = Ui.Text(o.Key, 11.5, Theme.SubBrush, FontWeights.Medium);
                    k.Margin = new Thickness(26, 0, 0, 0);
                    k.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(k, 1);
                    g.Children.Add(k);
                }
                var mi = new MenuItem { Header = g };
                mi.Click += delegate { pick(opt); };
                m.Items.Add(mi);
            }
            return m;
        }
    }
}
