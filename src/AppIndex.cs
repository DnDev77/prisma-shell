using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Prisma
{
    public class AppEntry
    {
        public string Name;
        public string Parsing;   // id no shell:AppsFolder
        public string Exe;       // exe resolvido (quando houver)
        public string Aumid;
        public string Target { get { return "shell:AppsFolder\\" + Parsing; } }
    }

    public class Project
    {
        public string Name, Path, Kind;
        public DateTime Modified;
    }

    public static class AppIndex
    {
        public static List<AppEntry> Apps = new List<AppEntry>();
        public static List<Project> Projects = new List<Project>();
        public static DateTime Loaded = DateTime.MinValue;
        public static event Action Ready;
        static int loading;

        static readonly string[] junk = { "uninstall", "desinstalar", "readme", "leia-me", "leiame", "help", "ajuda", "documentation", "website", "release notes", "license", "licença", "manual", "faq", "support" };

        public static void Refresh()
        {
            // primeira vez: a lista salva da ultima execucao entra na hora (a busca ja acha apps logo ao iniciar),
            // e o indice de verdade e refeito em segundo plano logo em seguida
            if (Apps.Count == 0 && Loaded == DateTime.MinValue) LoadCache();
            if (Interlocked.Exchange(ref loading, 1) == 1) return;
            var t = new Thread(delegate()
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    var apps = LoadApps();
                    var projects = LoadProjects();
                    Apps = apps;
                    Projects = projects;
                    Loaded = DateTime.Now;
                    Log.Write("indice: " + apps.Count + " apps, " + projects.Count + " projetos em " + sw.ElapsedMilliseconds + " ms");
                    SaveCache(apps, projects);
                    var h = Ready;
                    if (h != null) App.UI(h);
                }
                catch (Exception ex) { Log.Write("index: " + ex); }
                finally { loading = 0; }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // ---------------------------------------------------------------- cache em disco (apps.cache, texto separado por tab)
        static string CachePath { get { return Path.Combine(Config.Dir, "apps.cache"); } }

        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
        static string OrNull(string s) { return string.IsNullOrEmpty(s) ? null : s; }

        static void LoadCache()
        {
            try
            {
                var sw = Stopwatch.StartNew();
                string p = CachePath;
                if (!File.Exists(p)) return;
                var apps = new List<AppEntry>();
                var projects = new List<Project>();
                foreach (var line in File.ReadAllLines(p))
                {
                    var f = line.Split('\t');
                    if (f.Length == 5 && f[0] == "A" && f[1].Length > 0 && f[2].Length > 0)
                        apps.Add(new AppEntry { Name = f[1], Parsing = f[2], Exe = OrNull(f[3]), Aumid = OrNull(f[4]) });
                    else if (f.Length == 5 && f[0] == "P" && f[2].Length > 0)
                    {
                        long ticks;
                        long.TryParse(f[4], out ticks);
                        projects.Add(new Project { Name = f[1], Path = f[2], Kind = f[3], Modified = ticks > 0 ? new DateTime(ticks) : DateTime.MinValue });
                    }
                }
                if (Apps.Count == 0) Apps = apps;
                if (Projects.Count == 0) Projects = projects;
                Log.Write("indice: cache com " + apps.Count + " apps em " + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            }
            catch (Exception ex) { Log.Write("indice cache: " + ex.Message); }
        }

        static void SaveCache(List<AppEntry> apps, List<Project> projects)
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var a in apps) sb.Append("A\t").Append(Clean(a.Name)).Append('\t').Append(Clean(a.Parsing)).Append('\t').Append(Clean(a.Exe)).Append('\t').Append(Clean(a.Aumid)).Append('\n');
                foreach (var p in projects) sb.Append("P\t").Append(Clean(p.Name)).Append('\t').Append(Clean(p.Path)).Append('\t').Append(Clean(p.Kind)).Append('\t').Append(p.Modified.Ticks).Append('\n');
                Directory.CreateDirectory(Config.Dir);
                string tmp = CachePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString());
                if (File.Exists(CachePath)) File.Delete(CachePath);
                File.Move(tmp, CachePath);
            }
            catch (Exception ex) { Log.Write("indice cache salvar: " + ex.Message); }
        }

        static List<AppEntry> LoadApps()
        {
            var list = new List<AppEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Type t = Type.GetTypeFromProgID("Shell.Application");
            dynamic shell = Activator.CreateInstance(t);
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                try
                {
                    string name = item.Name;
                    string path = item.Path;
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) continue;
                    string low = name.ToLowerInvariant();
                    if (junk.Any(j => low.Contains(j))) continue;
                    if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(name + "|" + path)) continue;
                    var e = new AppEntry { Name = name, Parsing = path };
                    e.Exe = ResolveExe(path);
                    if (e.Exe == null)
                    {
                        try
                        {
                            string target = item.ExtendedProperty("System.Link.TargetParsingPath");
                            if (!string.IsNullOrEmpty(target) && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) e.Exe = target;
                        }
                        catch { }
                    }
                    if (e.Exe == null && !path.Contains("\\")) e.Aumid = path;
                    else if (path.Contains("!")) e.Aumid = path;
                    list.Add(e);
                }
                catch { }
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        // "{GUID-de-pasta-conhecida}\Pasta\app.exe" -> caminho real
        public static string ResolveExe(string parsing)
        {
            if (string.IsNullOrEmpty(parsing)) return null;
            string p = parsing;
            if (p.StartsWith("{") && p.IndexOf('}') > 0)
            {
                int i = p.IndexOf('}');
                Guid g;
                if (Guid.TryParse(p.Substring(0, i + 1), out g))
                {
                    string root = Native.KnownFolder(g);
                    if (root != null) p = root + p.Substring(i + 1);
                }
            }
            if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && p.Contains(":\\")) return p;
            return null;
        }

        public static AppEntry FindByExe(string exe)
        {
            if (exe == null) return null;
            foreach (var a in Apps) if (a.Exe != null && string.Equals(a.Exe, exe, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        public static AppEntry FindByAumid(string aumid)
        {
            if (aumid == null) return null;
            foreach (var a in Apps) if (string.Equals(a.Parsing, aumid, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        public static AppEntry FindByName(params string[] names)
        {
            foreach (var n in names)
                foreach (var a in Apps)
                    if (string.Equals(a.Name, n, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        // ---------------------------------------------------------------- projetos de dev
        public static List<string> DefaultRoots()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var roots = new List<string>
            {
                Path.Combine(home, "source", "repos"), Path.Combine(home, "projects"), Path.Combine(home, "Projetos"),
                Path.Combine(home, "dev"), Path.Combine(home, "Documents", "GitHub"), Path.Combine(home, "Documents", "Unity Projects"),
                Path.Combine(home, "Documents", "Unreal Projects"), Path.Combine(home, "Desktop")
            };
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    foreach (var n in new[] { "projects", "Projetos", "dev", "code", "repos", "src", "games", "GameDev" })
                        roots.Add(Path.Combine(d.RootDirectory.FullName, n));
                }
                catch { }
            }
            return roots;
        }

        static List<Project> LoadProjects()
        {
            var list = new List<Project>();
            var roots = Config.S.ProjectRoots.Count > 0 ? Config.S.ProjectRoots : DefaultRoots();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(root))
                    {
                        if (list.Count > 600) break;
                        string kind = Kind(dir);
                        if (kind != null) { if (seen.Add(dir)) list.Add(Make(dir, kind)); continue; }
                        try
                        {
                            foreach (var sub in Directory.EnumerateDirectories(dir))
                            {
                                string k2 = Kind(sub);
                                if (k2 != null && seen.Add(sub)) list.Add(Make(sub, k2));
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return list.OrderByDescending(p => p.Modified).ToList();
        }

        static Project Make(string dir, string kind)
        {
            DateTime m = DateTime.MinValue;
            try { m = Directory.GetLastWriteTime(dir); } catch { }
            return new Project { Name = Path.GetFileName(dir), Path = dir, Kind = kind, Modified = m };
        }

        public static string Kind(string dir)
        {
            try
            {
                var names = new HashSet<string>(Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
                if (names.Contains("Assets") && names.Contains("ProjectSettings")) return "Unity";
                if (names.Any(n => n.EndsWith(".uproject", StringComparison.OrdinalIgnoreCase))) return "Unreal";
                if (names.Contains("project.godot")) return "Godot";
                if (names.Contains("pubspec.yaml")) return "Flutter";
                if (names.Contains("package.json")) return "Node";
                if (names.Contains("Cargo.toml")) return "Rust";
                if (names.Contains("go.mod")) return "Go";
                if (names.Any(n => n.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))) return ".NET";
                if (names.Contains("pyproject.toml") || names.Contains("requirements.txt") || names.Contains("setup.py")) return "Python";
                if (names.Contains("pom.xml") || names.Contains("build.gradle") || names.Contains("build.gradle.kts")) return "Java";
                if (names.Contains("CMakeLists.txt")) return "C++";
                if (names.Contains(".git")) return "Git";
            }
            catch { }
            return null;
        }

        // ---------------------------------------------------------------- arquivos (indice do Windows Search)
        static bool searchBroken;

        // O indice tem dois caminhos: o de exibicao vem traduzido ("C:\Usuários\x\Área de Trabalho") e nao existe no disco;
        // o endereco ("file:C:/Users/x/Desktop/a.txt") e o de verdade.
        static string RealPath(string url)
        {
            if (url == null || !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return null;
            string p = url.Substring(5).Replace('/', '\\');
            return File.Exists(p) || Directory.Exists(p) ? p : null;
        }

        public static List<string> Files(string q, int max)
        {
            var res = new List<string>();
            if (searchBroken || string.IsNullOrWhiteSpace(q) || q.Length < 2) return res;
            try
            {
                string safe = q.Replace("'", "''").Replace("\"", "");
                string sql = "SELECT TOP " + max + " System.ItemUrl FROM SystemIndex WHERE SCOPE='file:' AND CONTAINS(System.FileName, '\"" + safe + "*\"') ORDER BY System.DateModified DESC";
                var task = Task.Factory.StartNew(delegate()
                {
                    using (var cn = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';"))
                    {
                        cn.Open();
                        using (var cmd = new OleDbCommand(sql, cn))
                        using (var r = cmd.ExecuteReader())
                            while (r.Read()) { var s = RealPath(r[0] as string); if (s != null) lock (res) res.Add(s); }
                    }
                });
                if (!task.Wait(1500)) return new List<string>();
            }
            catch (Exception ex)
            {
                searchBroken = true;
                Log.Write("windows search indisponivel: " + ex.GetBaseException().Message);
            }
            lock (res) return new List<string>(res);
        }

        // ---------------------------------------------------------------- abrir coisas
        public static void Open(string target, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(target);
                psi.UseShellExecute = true;
                if (!string.IsNullOrEmpty(args)) psi.Arguments = args;
                if (File.Exists(target)) psi.WorkingDirectory = Path.GetDirectoryName(target);
                Process.Start(psi);
            }
            catch (Exception ex) { Log.Write("open " + target + ": " + ex.Message); }
        }

        public static void Launch(string target)
        {
            if (target.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
            {
                try { Process.Start("explorer.exe", "\"" + target + "\""); } catch (Exception ex) { Log.Write("launch: " + ex.Message); }
            }
            else Open(target, null);
            Config.CountLaunch(target);
        }

        public static string CodeEditor()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] c =
            {
                Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"),
                @"C:\Program Files\Microsoft VS Code\Code.exe",
                Path.Combine(local, @"Programs\cursor\Cursor.exe"),
                Path.Combine(local, @"Programs\Zed\Zed.exe")
            };
            foreach (var p in c) if (File.Exists(p)) return p;
            return null;
        }

        public static void OpenProject(Project p)
        {
            string code = CodeEditor();
            if (code != null) Open(code, "\"" + p.Path + "\"");
            else Open(p.Path, null);
            Config.CountLaunch(p.Path);
        }

        public static void Terminal(string dir, string command)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string wt = Path.Combine(local, @"Microsoft\WindowsApps\wt.exe");
            string pwsh = @"C:\Program Files\PowerShell\7\pwsh.exe";
            string shell = File.Exists(pwsh) ? pwsh : "powershell.exe";
            string cmdArgs = string.IsNullOrEmpty(command) ? "-NoLogo" : "-NoLogo -NoExit -Command " + command.Replace("\"", "\\\"");
            try
            {
                if (File.Exists(wt))
                {
                    string a = "-d \"" + dir + "\" " + "\"" + shell + "\" " + cmdArgs;
                    Process.Start(new ProcessStartInfo(wt, a) { UseShellExecute = true });
                }
                else
                {
                    var psi = new ProcessStartInfo(shell, cmdArgs) { UseShellExecute = true, WorkingDirectory = dir };
                    Process.Start(psi);
                }
            }
            catch (Exception ex) { Log.Write("terminal: " + ex.Message); }
        }
    }
}
