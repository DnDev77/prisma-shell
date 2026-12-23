using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace Prisma
{
    // Atualizacao automatica: procura a ultima release no GitHub, baixa o instalador, tira dele so os arquivos
    // da shell (num processo separado, sem executar o instalador), troca os arquivos e reinicia.
    //   PrismaShell.exe --stage-update <setup.exe> <pasta>   extrai payload/Shell/* do instalador para a pasta
    //   PrismaShell.exe --restart --updated <versao>          (usado depois de trocar os arquivos)
    //   PrismaShell.exe --restart --update-now                procura e atualiza na hora, sem perguntar
    public static class Updater
    {
        public const string Repo = "DnDev77/prisma-shell";
        const string Ok = ".ok";

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Data, "update"); } }
        static string Target { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }

        static DispatcherTimer timer, idle;
        static bool busy;
        static string staged, stagedVersion, stagedSetup;

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO li);

        static double IdleSeconds()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref li)) return 0;
            return unchecked((uint)Environment.TickCount - li.dwTime) / 1000.0;
        }

        static bool applyNow;

        // now: --update-now, procura em 3 s e aplica sem perguntar
        public static void Start(string updatedTo, bool now)
        {
            applyNow = now;
            if (App.RenderOnly || !App.TakeOver) return;
            Cleanup();
            if (!string.IsNullOrEmpty(updatedTo))
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                t.Tick += delegate
                {
                    t.Stop();
                    if (Island.Instance != null) Island.Instance.ShowToast("Prisma Shell atualizado", "Agora na versão " + updatedTo, "\uE895", true, 6, 420);
                };
                t.Start();
            }
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(now ? 3 : 25) };
            timer.Tick += delegate { timer.Interval = TimeSpan.FromHours(6); Check(applyNow); };
            timer.Start();
        }

        // ------------------------------------------------------------ procurar e baixar
        public static void Check(bool manual)
        {
            if (busy || (!Config.S.AutoUpdate && !manual)) return;
            if (staged != null) { Offer(); return; }
            busy = true;
            var ui = Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string ver = null, dir = null, setup = null, err = null;
                try { dir = Fetch(out ver, out setup); }
                catch (Exception ex) { err = ex.Message; }
                ui.BeginInvoke(new Action(delegate { busy = false; Done(dir, ver, setup, err, manual); }));
            });
        }

        static Version Parse(string v)
        {
            v = (v ?? "").Trim().TrimStart('v', 'V');
            int dash = v.IndexOfAny(new[] { '-', '+', ' ' });
            if (dash > 0) v = v.Substring(0, dash);
            Version r;
            return Version.TryParse(v, out r) ? r : null;
        }

        static string Fetch(out string version, out string setupFile)
        {
            version = null; setupFile = null;
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            string json;
            using (var wc = new WebClient())
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "PrismaShell-Updater";
                wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                wc.Encoding = System.Text.Encoding.UTF8;
                json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest");
            }
            var rel = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            string tag = rel.ContainsKey("tag_name") ? rel["tag_name"] as string : null;
            Version latest = Parse(tag), mine = Parse(Brand.Version);
            if (latest == null || mine == null || latest <= mine) return null;
            if ((rel.ContainsKey("draft") && true.Equals(rel["draft"])) || (rel.ContainsKey("prerelease") && true.Equals(rel["prerelease"]))) return null;

            string url = null; long size = 0;
            var assets = rel.ContainsKey("assets") ? rel["assets"] as System.Collections.ArrayList : null;
            if (assets != null)
                foreach (Dictionary<string, object> a in assets)
                {
                    string name = a["name"] as string ?? "";
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    url = a["browser_download_url"] as string;
                    size = Convert.ToInt64(a["size"]);
                    break;
                }
            if (url == null) throw new Exception("release " + tag + " sem instalador");
            version = latest.ToString();

            string dir = Path.Combine(Dir, version);
            setupFile = Path.Combine(Dir, "Prisma Shell Setup " + version + ".exe");
            if (File.Exists(Path.Combine(dir, Ok)) && File.Exists(setupFile)) return dir;

            Directory.CreateDirectory(Dir);
            if (!File.Exists(setupFile) || new FileInfo(setupFile).Length != size)
            {
                string tmp = setupFile + ".part";
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "PrismaShell-Updater";
                    wc.DownloadFile(url, tmp);
                }
                if (size > 0 && new FileInfo(tmp).Length != size) { File.Delete(tmp); throw new Exception("download incompleto"); }
                if (File.Exists(setupFile)) File.Delete(setupFile);
                File.Move(tmp, setupFile);
            }

            // extrai num processo separado: o instalador nao fica carregado na shell
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--stage-update \"" + setupFile + "\" \"" + dir + "\"") { UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            {
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } throw new Exception("extracao demorou demais"); }
                if (p.ExitCode != 0) throw new Exception("extracao falhou (" + p.ExitCode + ")");
            }
            if (!File.Exists(Path.Combine(dir, Ok))) throw new Exception("extracao incompleta");
            return dir;
        }

        // processo filho: le os recursos do instalador sem executar nada dele
        public static int Stage(string setup, string dir)
        {
            try
            {
                var asm = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(setup));
                const string prefix = "payload/Shell/";
                int n = 0;
                Directory.CreateDirectory(dir);
                foreach (var name in asm.GetManifestResourceNames().Where(x => x.StartsWith(prefix)))
                {
                    string rel = name.Substring(prefix.Length).Replace('/', '\\');
                    if (rel.Contains("..")) continue;
                    string file = Path.Combine(dir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using (var s = asm.GetManifestResourceStream(name))
                    using (var f = File.Create(file)) s.CopyTo(f);
                    n++;
                }
                var exe = new FileInfo(Path.Combine(dir, Brand.ShellExe));
                if (!exe.Exists || exe.Length < 100 * 1024) return 3;
                File.WriteAllText(Path.Combine(dir, Ok), n.ToString());
                return 0;
            }
            catch (Exception ex) { Log.Write("stage-update: " + ex.Message); return 2; }
        }

        static void Done(string dir, string ver, string setup, string err, bool manual)
        {
            if (err != null)
            {
                Log.Write("atualizacao: " + err);
                if (manual && Island.Instance != null) Island.Instance.ShowToast("Não deu para procurar atualização", "Confira a internet e tente de novo", "\uE7BA", false, 5, 420);
                return;
            }
            if (dir == null)
            {
                if (manual && Island.Instance != null) Island.Instance.ShowToast("Prisma Shell em dia", "Versão " + Brand.Version + " é a mais recente", "\uE73E", false, 4, 400);
                return;
            }
            Log.Write("atualizacao: versao " + ver + " pronta em " + dir);
            staged = dir; stagedVersion = ver; stagedSetup = setup;
            if (applyNow) { applyNow = false; Apply(); return; }
            Offer();
            // sem resposta: aplica quando o PC ficar parado alguns minutos (nada em tela cheia)
            if (idle == null)
            {
                idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                idle.Tick += delegate
                {
                    if (staged == null) { idle.Stop(); return; }
                    if (IdleSeconds() < 180 || WindowTracker.IsFullscreen(Native.GetForegroundWindow())) return;
                    idle.Stop();
                    Apply();
                };
            }
            idle.Start();
        }

        static void Offer()
        {
            if (Island.Instance == null || staged == null) return;
            Island.Instance.ShowToast("Atualização " + stagedVersion + " pronta", "A shell reinicia em 2 segundos", "\uE895", true, 15, 470,
                new ToastButton("Atualizar agora", true, Apply),
                new ToastButton("Depois", false, delegate { }));
        }

        // ------------------------------------------------------------ trocar os arquivos
        public static void Apply()
        {
            if (staged == null) return;
            string src = staged, ver = stagedVersion;
            var moved = new List<string>();
            try
            {
                foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(src.Length).TrimStart('\\');
                    if (rel == Ok) continue;
                    string dest = Path.Combine(Target, rel);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        if (File.Exists(dest))
                        {
                            if (Same(file, dest)) continue;
                            string old = dest + ".old";
                            if (File.Exists(old)) File.Delete(old);
                            // um exe em uso pode ser renomeado, nao sobrescrito
                            File.Move(dest, old);
                            moved.Add(dest);
                        }
                        File.Copy(file, dest, true);
                    }
                    catch (Exception ex)
                    {
                        // fonte ou script preso por outro programa nao impede a atualizacao; os exes sim
                        if (ex is UnauthorizedAccessException || rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw;
                        Log.Write("atualizacao: pulou " + rel + ": " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("atualizacao: troca falhou, desfazendo: " + ex.Message);
                foreach (var dest in moved)
                    try { if (File.Exists(dest)) File.Delete(dest); File.Move(dest + ".old", dest); } catch { }
                staged = null;
                // pasta protegida (Program Files sem admin): o instalador resolve
                if (ex is UnauthorizedAccessException && stagedSetup != null && File.Exists(stagedSetup))
                    try { Process.Start(new ProcessStartInfo(stagedSetup) { UseShellExecute = true }); } catch { }
                return;
            }
            staged = null;
            Log.Write("atualizacao: arquivos trocados para " + ver + ", reiniciando");
            if (Island.Instance != null) Island.Instance.ShowToast("Atualizando para " + ver, "Volta em um instante", "\uE895", true, 3, 400);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += delegate { t.Stop(); App.Restart("--updated " + ver); };
            t.Start();
        }

        static bool Same(string a, string b)
        {
            var fa = new FileInfo(a); var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            if (fa.Length > 4 * 1024 * 1024 || fa.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            return File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));
        }

        static void Cleanup()
        {
            try
            {
                foreach (var f in Directory.GetFiles(Target, "*.old", SearchOption.AllDirectories))
                    try { File.Delete(f); } catch { }
            }
            catch { }
            try
            {
                if (!Directory.Exists(Dir)) return;
                Version mine = Parse(Brand.Version);
                foreach (var d in Directory.GetDirectories(Dir))
                {
                    var v = Parse(Path.GetFileName(d));
                    if (v == null || mine == null || v <= mine) try { Directory.Delete(d, true); } catch { }
                }
                foreach (var f in Directory.GetFiles(Dir, "*.exe*"))
                {
                    var v = Parse(Path.GetFileNameWithoutExtension(f).Replace("Prisma Shell Setup ", "").Replace(".exe", ""));
                    if (v == null || mine == null || v <= mine) try { File.Delete(f); } catch { }
                }
            }
            catch { }
        }
    }
}
