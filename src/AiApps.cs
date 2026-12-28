using System;
using System.Collections.Generic;
using System.Linq;

namespace Prisma
{
    // Apps de desktop de IA (Claude e ChatGPT), diferentes das CLIs de AiTools: aqui o Prisma sabe se o app esta
    // instalado e aberto, traz a janela para a frente e abre uma conversa com a pergunta ja escrita, pelos links
    // oficiais de cada app. Os apps nao avisam se estao respondendo, entao a Ilha mostra so que estao abertos.
    public class AiApp
    {
        public string Id, Name, Glyph;
        public string[] Ids;      // comeco do AUMID no menu Iniciar, do mais novo para o mais antigo
        public string[] Paths;    // trechos do caminho do exe
        public string[] LinkIds;  // instalacoes que aceitam o link
        public string Link;       // + pergunta codificada
        public bool Running;
    }

    public static class AiApps
    {
        public static readonly List<AiApp> All = new List<AiApp>
        {
            new AiApp
            {
                Id = "claude", Name = "Claude", Glyph = "\uE99A",
                Ids = new[] { "Claude_pzs8sxrjxfjjc!", "com.squirrel.AnthropicClaude" },
                LinkIds = new[] { "Claude_pzs8sxrjxfjjc!", "com.squirrel.AnthropicClaude" },
                Paths = new[] { "\\windowsapps\\claude_", "\\anthropicclaude\\" },
                Link = "claude://claude.ai/new?q="
            },
            new AiApp
            {
                // o app atual do ChatGPT saiu do app do Codex: o pacote e os links ainda usam esse nome.
                // O antigo (ChatGPT Classic) so abre: nao tem link para comecar uma conversa.
                Id = "chatgpt", Name = "ChatGPT", Glyph = "\uE8BD",
                Ids = new[] { "OpenAI.Codex_2p2nqsd0c76g0!", "OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0!" },
                LinkIds = new[] { "OpenAI.Codex_2p2nqsd0c76g0!" },
                Paths = new[] { "\\windowsapps\\openai.codex_", "\\windowsapps\\openai.chatgpt" },
                Link = "codex://threads/new?prompt="
            }
        };

        public static AiApp Get(string id) { return All.FirstOrDefault(a => a.Id == id); }
        public static IEnumerable<AiApp> Open { get { return All.Where(a => a.Running); } }
        public static IEnumerable<AiApp> InstalledApps { get { return All.Where(Installed); } }

        static bool Starts(string s, string[] ids) { return s != null && ids.Any(i => s.StartsWith(i, StringComparison.OrdinalIgnoreCase)); }

        static AppEntry Entry(AiApp a)
        {
            var apps = AppIndex.Apps;
            return a.Ids.Select(i => apps.FirstOrDefault(x => x.Parsing != null && x.Parsing.StartsWith(i, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(x => x != null);
        }

        public static bool Installed(AiApp a) { return a != null && Entry(a) != null; }

        // caminho de um processo -> app dono dele (null = nenhum)
        public static AiApp FromPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            path = path.ToLowerInvariant();
            return All.FirstOrDefault(a => a.Paths.Any(p => path.Contains(p)));
        }

        // link que abre o app com a pergunta escrita; null se o app nao esta instalado ou nao aceita
        public static string Url(AiApp a, string question)
        {
            if (a == null) return null;
            var e = Entry(a);
            return e != null && Starts(e.Parsing, a.LinkIds) ? a.Link + Uri.EscapeDataString(question ?? "") : null;
        }

        public static AppWindow Window(AiApp a)
        {
            return WindowTracker.Windows.FirstOrDefault(w => Starts(w.Aumid, a.Ids) || FromPath(w.Exe) == a);
        }

        // janela aberta vem para a frente; senao abre o app
        public static void Show(AiApp a)
        {
            var w = Window(a);
            if (w != null) { WindowTracker.Activate(w.Hwnd); return; }
            var e = Entry(a);
            if (e != null) AppIndex.Launch(e.Target);
        }
    }
}
