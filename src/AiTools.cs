using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Prisma
{
    // CLIs de IA que o Prisma reconhece: rodando no terminal (Ilha/widget) e, quando dá, respondendo na busca.
    public class AiTool
    {
        public string Id, Name, Cmd, Install, Glyph;
        public string[] Procs = new string[0];   // nomes de processo (sem .exe)
        public string[] Node = new string[0];    // trechos da linha de comando do node.exe
        public int Running;
    }

    public static class AiTools
    {
        public static readonly List<AiTool> All = new List<AiTool>
        {
            new AiTool { Id = "claude", Name = "Claude Code", Cmd = "claude", Install = "npm i -g @anthropic-ai/claude-code", Glyph = "\uE99A", Procs = new[] { "claude" }, Node = new[] { "claude-code", "@anthropic-ai" } },
            new AiTool { Id = "codex", Name = "Codex", Cmd = "codex", Install = "npm i -g @openai/codex", Glyph = "\uE943", Procs = new[] { "codex" }, Node = new[] { "@openai\\codex", "@openai/codex" } },
            new AiTool { Id = "gemini", Name = "Gemini CLI", Cmd = "gemini", Install = "npm i -g @google/gemini-cli", Glyph = "\uE945", Procs = new[] { "gemini" }, Node = new[] { "@google\\gemini-cli", "@google/gemini-cli" } },
            new AiTool { Id = "copilot", Name = "Copilot CLI", Cmd = "copilot", Install = "npm i -g @github/copilot", Glyph = "\uE8A4", Procs = new string[0], Node = new[] { "@github\\copilot", "@github/copilot" } },
            new AiTool { Id = "qwen", Name = "Qwen Code", Cmd = "qwen", Install = "npm i -g @qwen-code/qwen-code", Glyph = "\uE9D5", Procs = new[] { "qwen" }, Node = new[] { "@qwen-code" } },
            new AiTool { Id = "opencode", Name = "OpenCode", Cmd = "opencode", Install = "npm i -g opencode-ai", Glyph = "\uE756", Procs = new[] { "opencode" }, Node = new[] { "opencode-ai" } },
            new AiTool { Id = "cursor", Name = "Cursor Agent", Cmd = "cursor-agent", Install = "cursor.com/cli", Glyph = "\uE70F", Procs = new[] { "cursor-agent" }, Node = new[] { "cursor-agent" } },
            new AiTool { Id = "aider", Name = "Aider", Cmd = "aider", Install = "pip install aider-install", Glyph = "\uE8F2", Procs = new[] { "aider" }, Node = new string[0] }
        };

        public static AiTool Get(string id) { return All.FirstOrDefault(t => t.Id == id); }

        public static string NameOf(string id)
        {
            var t = Get(id);
            return t != null ? t.Name : (id ?? "");
        }

        // Outras IAs (fora Claude/Codex) rodando agora.
        public static IEnumerable<AiTool> OthersRunning { get { return All.Where(t => t.Id != "claude" && t.Id != "codex" && t.Running > 0); } }

        // Procura o executável no PATH, em ~/.local/bin e na pasta global do npm. .exe/.cmd/.bat.
        public static string Find(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return null;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var dirs = new List<string> { Path.Combine(home, ".local", "bin") };
            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                if (p.Trim().Length > 0) dirs.Add(Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cursor-agent"));
            foreach (var d in dirs)
                foreach (var ext in new[] { ".exe", ".cmd", ".bat" })
                {
                    try
                    {
                        string f = Path.Combine(d, cmd + ext);
                        if (File.Exists(f))
                        {
                            if (ext == ".exe" && f.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0 && cmd != "winget") continue;
                            return f;
                        }
                    }
                    catch { }
                }
            return null;
        }

        static readonly Dictionary<string, KeyValuePair<DateTime, string>> found = new Dictionary<string, KeyValuePair<DateTime, string>>();

        // Igual ao Find, com cache de 60 s (a UI consulta isso a cada render).
        public static string FindCached(string cmd)
        {
            lock (found)
            {
                KeyValuePair<DateTime, string> v;
                if (found.TryGetValue(cmd, out v) && (DateTime.Now - v.Key).TotalSeconds < 60) return v.Value;
            }
            string f = Find(cmd);
            lock (found) found[cmd] = new KeyValuePair<DateTime, string>(DateTime.Now, f);
            return f;
        }

        public static bool Installed(AiTool t) { return t != null && FindCached(t.Cmd) != null; }

        public static IEnumerable<AiTool> InstalledTools { get { return All.Where(Installed); } }
    }

    // Para onde vão as perguntas feitas na busca e na Home.
    public class AssistantDef
    {
        public string Id, Name, Tool, Web, Note, App;   // App: abre no app de desktop (AiApps)
        public bool Vision;   // consegue olhar uma captura de tela
    }

    public static class Assistants
    {
        public static readonly AssistantDef[] All =
        {
            new AssistantDef { Id = "claude", Name = "Claude", Tool = "claude", Web = "https://claude.ai/new?q=", Vision = true, Note = "Claude Code, resposta aqui mesmo" },
            new AssistantDef { Id = "codex", Name = "Codex", Tool = "codex", Web = "https://chatgpt.com/?q=", Vision = true, Note = "Codex CLI, resposta aqui mesmo" },
            new AssistantDef { Id = "gemini", Name = "Gemini", Tool = "gemini", Web = "https://www.google.com/search?udm=50&q=", Vision = true, Note = "Gemini CLI, resposta aqui mesmo" },
            new AssistantDef { Id = "copilot", Name = "Copilot", Tool = "copilot", Web = "https://copilot.microsoft.com/?q=", Note = "Copilot CLI, resposta aqui mesmo" },
            new AssistantDef { Id = "qwen", Name = "Qwen", Tool = "qwen", Web = "https://chat.qwen.ai/?q=", Vision = true, Note = "Qwen Code, resposta aqui mesmo" },
            new AssistantDef { Id = "ollama", Name = "Ollama", Tool = null, Web = null, Note = "Modelo local, sem internet" },
            new AssistantDef { Id = "claude-app", Name = "Claude (app)", App = "claude", Web = "https://claude.ai/new?q=", Note = "Abre no app do Claude, com a pergunta escrita" },
            new AssistantDef { Id = "chatgpt-app", Name = "ChatGPT (app)", App = "chatgpt", Web = "https://chatgpt.com/?q=", Note = "Abre no app do ChatGPT, com a pergunta escrita" },
            new AssistantDef { Id = "chatgpt", Name = "ChatGPT", Tool = null, Web = "https://chatgpt.com/?q=", Note = "Abre no navegador" },
            new AssistantDef { Id = "perplexity", Name = "Perplexity", Tool = null, Web = "https://www.perplexity.ai/search?q=", Note = "Abre no navegador" }
        };

        public static AssistantDef Get(string id) { return All.FirstOrDefault(a => a.Id == id); }

        public static AssistantDef Current { get { return Get(Config.S.Assistant ?? "claude") ?? All[0]; } }

        public static string Exe(AssistantDef a)
        {
            if (a == null) return null;
            if (a.Id == "ollama") return AiTools.FindCached("ollama");
            var t = AiTools.Get(a.Tool);
            return t != null ? AiTools.FindCached(t.Cmd) : null;
        }

        // Responde dentro do Prisma (CLI instalada) ou só abre a página?
        public static bool CanInline(AssistantDef a) { return Exe(a) != null; }
        public static bool Inline { get { return CanInline(Current); } }

        // A pergunta vai para o app de desktop? (instalado e com link)
        public static bool ToApp { get { return Current.App != null && AiApps.Url(AiApps.Get(Current.App), "") != null; } }

        // Quem olha a tela (Win+Shift+A): o atual, se enxerga; senão o Claude Code ou o Codex instalados.
        public static AssistantDef ForImage()
        {
            var c = Current;
            if (c.Vision && CanInline(c)) return c;
            foreach (var id in new[] { "claude", "codex", "gemini" })
            {
                var a = Get(id);
                if (CanInline(a)) return a;
            }
            return null;
        }

        public static string WebUrl(string q)
        {
            var c = Current;
            string app = c.App != null ? AiApps.Url(AiApps.Get(c.App), q) : null;
            if (app != null) return app;
            string w = c.Web ?? "https://claude.ai/new?q=";
            return w + Uri.EscapeDataString(q ?? "");
        }

        // CLI usada no Ctrl+Enter ("continuar no terminal"): a do assistente, se instalada; senão o Claude Code.
        public static string SessionTool
        {
            get
            {
                var t = AiTools.Get(Current.Tool);
                if (t != null && AiTools.Installed(t)) return t.Id;
                var first = AiTools.InstalledTools.FirstOrDefault();
                return first != null ? first.Id : "claude";
            }
        }

        public static string SessionName { get { return AiTools.NameOf(SessionTool); } }
    }
}
