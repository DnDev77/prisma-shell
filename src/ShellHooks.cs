using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Prisma
{
    public class CommandResult
    {
        public string Command, Dir;
        public int Exit, Seconds, Pid;
    }

    // Aviso de comandos longos: o PowerShell (5.1 e 7) chama o prisma-agent quando um comando passa de 10 s.
    // Instala uma linha marcada no $PROFILE do usuario; desligar remove so essa linha.
    public static class ShellHooks
    {
        const string Mark = "# Prisma Shell: aviso de comandos longos";
        public static string Script { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Brand.PromptPs1); } }

        static IEnumerable<string> Profiles()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            yield return Path.Combine(docs, "WindowsPowerShell", "Microsoft.PowerShell_profile.ps1");
            yield return Path.Combine(docs, "PowerShell", "Microsoft.PowerShell_profile.ps1");
        }

        public static bool Installed()
        {
            try { return Profiles().Any(p => File.Exists(p) && Read(p).Contains(Mark)); } catch { return false; }
        }

        public static void Install(bool on)
        {
            if (on && !File.Exists(Script)) { Log.Write("comandos: prisma-prompt.ps1 ausente"); return; }
            foreach (var p in Profiles())
            {
                try
                {
                    Encoding enc = new UTF8Encoding(true);
                    string text = "";
                    if (File.Exists(p)) text = Read(p, out enc);
                    var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => !l.Contains(Mark)).ToList();
                    while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                    if (on) lines.Add("if (Test-Path '" + Script + "') { . '" + Script + "' }  " + Mark);
                    if (!on && !File.Exists(p)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    File.WriteAllText(p, string.Join("\r\n", lines) + "\r\n", enc);
                }
                catch (Exception ex) { Log.Write("comandos perfil: " + ex.Message); }
            }
        }

        static string Read(string p) { Encoding e; return Read(p, out e); }

        // le preservando a codificacao: UTF-16 com BOM, ou bytes "como estao" (UTF-8/ANSI) via Latin-1
        static string Read(string p, out Encoding enc)
        {
            var b = File.ReadAllBytes(p);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { enc = Encoding.Unicode; return Encoding.Unicode.GetString(b, 2, b.Length - 2); }
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { enc = new UTF8Encoding(true); return Encoding.UTF8.GetString(b, 3, b.Length - 3); }
            enc = Encoding.GetEncoding(28591);
            return enc.GetString(b);
        }

        // ------------------------------------------------------------ interpretar o resultado
        static readonly string[] Interactive = { "claude", "codex", "vim", "nvim", "vi", "nano", "ssh", "less", "more", "man", "htop", "top", "btop", "watch", "lazygit", "tig", "mc", "ranger", "fzf", "gemini", "aider", "cursor-agent" };
        static readonly Regex Servers = new Regex(@"\b(npm|pnpm|yarn|bun)\s+(run\s+)?(dev|start|serve|watch|preview)\b|\bvite\b(?!\s+build)|\bnext\s+dev\b|\bnodemon\b|\bdocker(-|\s)compose\s+up\b(?!.*\s-d\b)|\bphp\s+artisan\s+serve\b|\brails\s+s(erver)?\b|\bflask\s+run\b|\buvicorn\b|\bhttp-server\b|\bjupyter\b|Get-Content\b.*-Wait|\btail\s+-f\b|\bdotnet\s+watch\b|\bcargo\s+watch\b|\bngrok\b", RegexOptions.IgnoreCase);

        public static bool Ignore(CommandResult r)
        {
            if (r.Exit == -1073741510 || r.Exit == 130) return true;   // Ctrl+C
            string c = (r.Command ?? "").Trim();
            if (c.Length == 0) return true;
            string first = c.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim('&', '.', '\'', '"').ToLowerInvariant();
            first = Path.GetFileNameWithoutExtension(first);
            if (Interactive.Contains(first)) return true;
            if ((first == "python" || first == "py" || first == "node" || first == "pwsh" || first == "powershell" || first == "cmd" || first == "bash" || first == "wsl" || first == "irb" || first == "ghci") && !c.Contains(" ")) return true;
            if (first == "wsl" || first == "bash") return true;
            if (Servers.IsMatch(c)) return true;
            return false;
        }

        public static string Kind(string cmd)
        {
            string c = (cmd ?? "").ToLowerInvariant();
            if (Regex.IsMatch(c, @"\b(test|tests|jest|vitest|pytest|mocha|playwright|cypress)\b")) return "Testes";
            if (Regex.IsMatch(c, @"\b(install|add|restore|i)\b") && Regex.IsMatch(c, @"\b(npm|pnpm|yarn|bun|pip|pip3|uv|cargo|dotnet|winget|choco|scoop|composer|gem|go)\b")) return "Instalação";
            if (Regex.IsMatch(c, @"\b(build|compile|tsc|webpack|rollup|esbuild|msbuild|make|cmake|gradle|gradlew|mvn|package|publish|bundle|export)\b")) return "Build";
            if (Regex.IsMatch(c, @"\b(deploy|vercel|netlify|fly|railway|firebase)\b")) return "Deploy";
            if (Regex.IsMatch(c, @"\bgit\s+(push|pull|clone|fetch|rebase|merge)\b")) return "Git";
            if (Regex.IsMatch(c, @"\bdocker\b")) return "Docker";
            return "Comando";
        }

        public static string Duration(int s)
        {
            if (s < 60) return s + " s";
            if (s < 3600) return (s / 60) + " min " + (s % 60).ToString("00") + " s";
            return (s / 3600) + " h " + ((s % 3600) / 60).ToString("00") + " min";
        }

        public static CommandResult Parse(string payload)
        {
            var l = payload.Replace("\r", "").Split('\n');
            if (l.Length < 4) return null;
            var r = new CommandResult();
            int v;
            if (int.TryParse(l[0].Trim(), out v)) r.Exit = v;
            if (int.TryParse(l[1].Trim(), out v)) r.Seconds = v;
            try { r.Command = Encoding.UTF8.GetString(Convert.FromBase64String(l[2].Trim())); } catch { r.Command = ""; }
            try { r.Dir = Encoding.UTF8.GetString(Convert.FromBase64String(l[3].Trim())); } catch { r.Dir = null; }
            if (l.Length > 4 && int.TryParse(l[4].Trim(), out v)) r.Pid = v;
            return r;
        }

        // janela do terminal que rodou o comando: sobe pela arvore de processos ate achar uma janela
        public static void Focus(CommandResult r)
        {
            try
            {
                uint pid = (uint)r.Pid;
                for (int i = 0; i < 6 && pid > 4; i++)
                {
                    var w = WindowTracker.Windows.FirstOrDefault(x => x.Pid == pid);
                    if (w != null) { WindowTracker.Activate(w.Hwnd); return; }
                    pid = Parent(pid);
                }
            }
            catch { }
            Agents.Focus(null);
        }

        static uint Parent(uint pid)
        {
            using (var q = new System.Management.ManagementObjectSearcher("SELECT ParentProcessId FROM Win32_Process WHERE ProcessId=" + pid))
            using (var res = q.Get())
                foreach (System.Management.ManagementObject o in res) { uint p = Convert.ToUInt32(o["ParentProcessId"]); o.Dispose(); return p; }
            return 0;
        }
    }
}
