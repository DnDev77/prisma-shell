using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// prisma-agent.exe: ponte entre Claude Code / Codex e a Ilha da Prisma Shell.
//   Claude Code (hooks):  prisma-agent.exe claude      (JSON do evento chega pelo stdin)
//   Codex (notify):       prisma-agent.exe codex <json> (JSON chega como ultimo argumento)
// Se a Prisma Shell nao estiver rodando, sai na hora sem imprimir nada (o fluxo normal segue).
// Em PermissionRequest espera a resposta da Ilha (Permitir / Negar / Terminal) por ate 90 s.
static class PrismaAgent
{
    static int Main(string[] args)
    {
        try
        {
            // perguntas feitas pela propria busca da Prisma Shell nao viram sessao na Ilha
            if (Environment.GetEnvironmentVariable("PRISMA_ASK") == "1") return 0;
            Mutex m;
            if (!Mutex.TryOpenExisting("PrismaShell", out m)) return 0;
            m.Dispose();

            string source = args.Length > 0 ? args[0].ToLowerInvariant() : "claude";
            string payload;
            if (source == "codex") payload = args.Length > 1 ? args[args.Length - 1] : "{}";
            else if (source == "shell") payload = string.Join("\n", args, 1, Math.Max(0, args.Length - 1));   // saida, segundos, comando(b64), pasta(b64), pid
            else
            {
                using (var stdin = Console.OpenStandardInput())
                using (var r = new StreamReader(stdin, new UTF8Encoding(false)))
                    payload = r.ReadToEnd();
            }
            if (string.IsNullOrWhiteSpace(payload)) return 0;

            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Prisma Shell", "agents");
            string inbox = Path.Combine(root, "in"), outbox = Path.Combine(root, "out");
            Directory.CreateDirectory(inbox);
            Directory.CreateDirectory(outbox);
            string id = DateTime.UtcNow.Ticks.ToString("D19") + "-" + Process.GetCurrentProcess().Id;
            string tmp = Path.Combine(inbox, id + ".tmp");
            File.WriteAllText(tmp, source + "\n" + id + "\n" + payload, new UTF8Encoding(false));
            File.Move(tmp, Path.Combine(inbox, id + ".evt"));
            Signal("PrismaShell.Agent");

            var ev = Regex.Match(payload, "\"hook_event_name\"\\s*:\\s*\"([^\"]+)\"");
            if (source != "claude" || !ev.Success || ev.Groups[1].Value != "PermissionRequest") return 0;

            string answer = Path.Combine(outbox, id + ".txt");
            var until = DateTime.UtcNow.AddSeconds(90);
            while (DateTime.UtcNow < until)
            {
                if (File.Exists(answer))
                {
                    string a;
                    try { a = File.ReadAllText(answer).Trim().ToLowerInvariant(); File.Delete(answer); }
                    catch { Thread.Sleep(60); continue; }
                    var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                    if (a == "allow")
                        stdout.Write("{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":{\"behavior\":\"allow\"}}}");
                    else if (a == "deny")
                        stdout.Write("{\"hookSpecificOutput\":{\"hookEventName\":\"PermissionRequest\",\"decision\":{\"behavior\":\"deny\",\"message\":\"Negado pelo usuario na Ilha da Prisma Shell.\",\"interrupt\":false}}}");
                    stdout.Flush();
                    return 0;
                }
                Mutex alive;
                if (!Mutex.TryOpenExisting("PrismaShell", out alive)) return 0;
                alive.Dispose();
                Thread.Sleep(120);
            }
        }
        catch { }
        return 0;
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
}
