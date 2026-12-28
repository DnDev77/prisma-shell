using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace Prisma
{
    public class AgentSession
    {
        public string Id, Source, Cwd, State, Detail;   // State: idle, working, waiting, done
        public DateTime Updated = DateTime.Now, Started = DateTime.Now;
        public string Name { get { return Source == "codex" ? "Codex" : "Claude Code"; } }
        public string Project { get { return Agents.ProjectName(Cwd); } }
    }

    public class AgentRequest
    {
        public string Id, SessionId, Source, Tool, Summary, Cwd;
        public DateTime At = DateTime.Now;
        public string Project { get { return Agents.ProjectName(Cwd); } }
    }

    // Claude Code e Codex na Ilha: sessoes (via hooks), pedidos de permissao e processos rodando.
    public static class Agents
    {
        public static readonly List<AgentSession> Sessions = new List<AgentSession>();
        public static readonly List<AgentRequest> Pending = new List<AgentRequest>();
        public static int ClaudeProcs, CodexProcs;
        public static event Action Changed;
        public static event Action<AgentRequest> Asked;
        public static event Action<AgentSession, string, string> Notice;
        public static event Action<CommandResult> CommandDone;

        static string inbox, outbox;
        static EventWaitHandle evt;
        static DispatcherTimer housekeeping;
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        public static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Data, "agents"); } }
        public static string HelperPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Brand.AgentExe); } }

        public static bool Busy { get { return Sessions.Any(s => s.State == "working" || s.State == "waiting") || Pending.Count > 0; } }
        public static int Working { get { return Sessions.Count(s => s.State == "working"); } }
        public static int Waiting { get { return Sessions.Count(s => s.State == "waiting"); } }
        public static int Running { get { return Math.Max(AiTools.All.Sum(t => t.Running), Sessions.Count); } }
        public static int OtherProcs { get { return AiTools.OthersRunning.Sum(t => t.Running); } }

        public static void Start()
        {
            inbox = Path.Combine(Root, "in");
            outbox = Path.Combine(Root, "out");
            try
            {
                Directory.CreateDirectory(inbox);
                Directory.CreateDirectory(outbox);
                foreach (var f in Directory.GetFiles(inbox).Concat(Directory.GetFiles(outbox)))
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-3)) File.Delete(f);
            }
            catch (Exception ex) { Log.Write("agents dir: " + ex.Message); }

            evt = new EventWaitHandle(false, EventResetMode.AutoReset, "PrismaShell.Agent");
            var t = new Thread(delegate()
            {
                while (true)
                {
                    evt.WaitOne(2500);
                    App.UI(Drain);
                }
            });
            t.IsBackground = true;
            t.Start();

            var scan = new Thread(delegate()
            {
                while (true)
                {
                    Scan();
                    Thread.Sleep(8000);
                }
            });
            scan.IsBackground = true;
            scan.Priority = ThreadPriority.BelowNormal;
            scan.Start();

            housekeeping = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            housekeeping.Tick += delegate { Housekeeping(); };
            housekeeping.Start();
        }

        static void Raise()
        {
            var h = Changed;
            if (h != null) h();
        }

        // ------------------------------------------------------------ eventos vindos do prisma-agent.exe
        static void Drain()
        {
            string[] files;
            try { files = Directory.GetFiles(inbox, "*.evt"); } catch { return; }
            if (files.Length == 0) return;
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var f in files)
            {
                string text = null;
                try { text = File.ReadAllText(f, Encoding.UTF8); File.Delete(f); } catch { continue; }
                try { Handle(text); } catch (Exception ex) { Log.Write("agent event: " + ex.Message); }
            }
            Raise();
        }

        static string S(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return null;
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static AgentSession Get(string id, string source, string cwd)
        {
            if (string.IsNullOrEmpty(id)) id = source;
            var s = Sessions.FirstOrDefault(x => x.Id == id);
            if (s == null) { s = new AgentSession { Id = id, Source = source, State = "idle" }; Sessions.Add(s); }
            if (!string.IsNullOrEmpty(cwd)) s.Cwd = cwd;
            s.Updated = DateTime.Now;
            return s;
        }

        static void Handle(string text)
        {
            int a = text.IndexOf('\n'), b = a < 0 ? -1 : text.IndexOf('\n', a + 1);
            if (b < 0) return;
            string source = text.Substring(0, a).Trim(), id = text.Substring(a + 1, b - a - 1).Trim();
            if (source == "shell")
            {
                var cr = ShellHooks.Parse(text.Substring(b + 1));
                if (cr == null || ShellHooks.Ignore(cr) || !Config.S.CommandNotify) return;
                var ch = CommandDone;
                if (ch != null) ch(cr);
                return;
            }
            var d = Js.DeserializeObject(text.Substring(b + 1)) as Dictionary<string, object>;
            if (d == null) return;

            if (source == "codex")
            {
                string type = S(d, "type");
                var s = Get(S(d, "thread-id") ?? "codex", "codex", S(d, "cwd"));
                if (type == "agent-turn-complete")
                {
                    s.State = "done";
                    s.Detail = Short(S(d, "last-assistant-message"), 120) ?? "Turno concluído";
                    Say(s, "Codex terminou" + (s.Project != null ? " · " + s.Project : ""), s.Detail);
                }
                return;
            }

            string ev = S(d, "hook_event_name"), sid = S(d, "session_id");
            var ses = Get(sid, "claude", S(d, "cwd"));
            switch (ev)
            {
                case "SessionStart":
                    ses.State = "idle"; ses.Detail = "Sessão aberta";
                    break;
                case "UserPromptSubmit":
                    ses.State = "working"; ses.Detail = Short(S(d, "prompt"), 120) ?? "Trabalhando";
                    Clear(sid);
                    break;
                case "Notification":
                {
                    string nt = S(d, "notification_type"), msg = S(d, "message");
                    if (nt == "idle_prompt")
                    {
                        // aviso de ocioso (60 s depois de terminar): nao e um pedido, entao a Ilha nao fica presa nele
                        if (ses.State != "working") ses.State = "done";
                        ses.Detail = "Esperando a próxima tarefa";
                    }
                    else if (nt == "permission_prompt")
                    {
                        ses.State = "waiting";
                        if (!Pending.Any(p => p.SessionId == sid)) { ses.Detail = Short(msg, 120) ?? "Precisa de permissão"; Say(ses, "Claude precisa de permissão", ses.Detail); }
                    }
                    else if (!string.IsNullOrEmpty(msg)) Say(ses, S(d, "title") ?? "Claude Code", Short(msg, 120));
                    break;
                }
                case "Stop":
                    ses.State = "done";
                    ses.Detail = Short(S(d, "last_assistant_message"), 140) ?? "Tarefa concluída";
                    Clear(sid);
                    Say(ses, "Claude terminou" + (ses.Project != null ? " · " + ses.Project : ""), ses.Detail);
                    break;
                case "SessionEnd":
                    Sessions.Remove(ses);
                    Clear(sid);
                    break;
                case "PermissionRequest":
                {
                    var input = d.ContainsKey("tool_input") ? d["tool_input"] as Dictionary<string, object> : null;
                    string tool = S(d, "tool_name") ?? "ferramenta";
                    var req = new AgentRequest { Id = id, SessionId = sid, Source = "claude", Tool = tool, Summary = Describe(tool, input), Cwd = ses.Cwd };
                    ses.State = "waiting";
                    ses.Detail = "Quer usar " + ToolName(tool);
                    if (!Config.S.Island || App.RenderOnly) { Answer(req.Id, "ask"); break; }
                    Pending.Add(req);
                    var h = Asked;
                    if (h != null) h(req);
                    break;
                }
            }
        }

        static void Say(AgentSession s, string title, string sub)
        {
            var h = Notice;
            if (h != null) h(s, title, sub);
        }

        public static string ToolName(string tool)
        {
            if (tool == null) return "ferramenta";
            if (tool.StartsWith("mcp__")) { var parts = tool.Split(new[] { "__" }, StringSplitOptions.None); return parts.Length >= 3 ? parts[1] + " · " + parts[2] : tool; }
            return tool;
        }

        static string Describe(string tool, Dictionary<string, object> input)
        {
            if (input == null) return ToolName(tool);
            foreach (var k in new[] { "command", "file_path", "notebook_path", "url", "query", "pattern", "path", "description", "prompt" })
            {
                string v = S(input, k);
                if (string.IsNullOrEmpty(v)) continue;
                if (k == "file_path" || k == "notebook_path") return Path.GetFileName(v) + "  ·  " + v;
                return Short(v, 220);
            }
            foreach (var kv in input) if (kv.Value is string) return Short((string)kv.Value, 220);
            return ToolName(tool);
        }

        public static string Short(string s, int max)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = Regex.Replace(s, @"\s+", " ").Trim();
            s = s.Replace("**", "").Replace("`", "");
            return s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";
        }

        public static string ProjectName(string cwd)
        {
            if (string.IsNullOrEmpty(cwd)) return null;
            try { return Path.GetFileName(cwd.TrimEnd('\\', '/')); } catch { return cwd; }
        }

        static void Clear(string sid)
        {
            foreach (var p in Pending.Where(x => x.SessionId == sid).ToList()) { Answer(p.Id, "ask"); Pending.Remove(p); }
        }

        static void Answer(string id, string decision)
        {
            try { File.WriteAllText(Path.Combine(outbox, id + ".txt"), decision); } catch (Exception ex) { Log.Write("agent answer: " + ex.Message); }
        }

        // decision: allow | deny | ask (responder no terminal)
        public static void Respond(AgentRequest r, string decision, bool focus = true)
        {
            if (r == null) return;
            Answer(r.Id, decision);
            Pending.Remove(r);
            var s = Sessions.FirstOrDefault(x => x.Id == r.SessionId);
            if (s != null)
            {
                s.State = decision == "ask" ? "waiting" : "working";
                s.Detail = decision == "allow" ? "Permitido: " + ToolName(r.Tool) : decision == "deny" ? "Negado: " + ToolName(r.Tool) : "Responda no terminal";
            }
            if (decision == "ask" && focus) Focus(s);
            Raise();
        }

        static void Housekeeping()
        {
            bool changed = false;
            foreach (var p in Pending.Where(x => (DateTime.Now - x.At).TotalSeconds > 92).ToList()) { Pending.Remove(p); changed = true; }
            foreach (var s in Sessions.Where(x => (x.State == "done" || x.State == "idle") && (DateTime.Now - x.Updated).TotalMinutes > 45).ToList()) { Sessions.Remove(s); changed = true; }
            // sem nenhum processo do agente vivo, a sessao acabou (fechou o terminal sem SessionEnd)
            // estados velhos expiram: "aguardando" sem pedido pendente (respondido no terminal) e "trabalhando" sem nenhum
            // evento por muito tempo (interrompido com Esc, o Claude Code nao avisa que parou)
            foreach (var s in Sessions)
            {
                double idle = (DateTime.Now - s.Updated).TotalMinutes;
                if (s.State == "waiting" && idle > 3 && !Pending.Any(p => p.SessionId == s.Id)) { s.State = "done"; changed = true; }
                else if (s.State == "working" && idle > 20) { s.State = "idle"; s.Detail = "Sem atividade"; changed = true; }
            }
            // (o Claude Code tambem roda dentro do app do Claude: com ele aberto, nao da para concluir isso)
            if (ClaudeProcs == 0 && scanned && !AiApps.Get("claude").Running) foreach (var s in Sessions.Where(x => x.Source == "claude" && (DateTime.Now - x.Updated).TotalSeconds > 20).ToList()) { Sessions.Remove(s); changed = true; }
            if (changed) Raise();
        }

        // ------------------------------------------------------------ processos rodando (WMI, em segundo plano)
        static bool scanned;

        static int lastNodes = -1, scans;
        static int[] nodeHits = new int[0];

        // Barato: lista processos por nome; so consulta a linha de comando (WMI) dos node.exe quando a quantidade muda.
        static void Scan()
        {
            var tools = AiTools.All;
            var counts = new int[tools.Count];
            var open = new HashSet<AiApp>();
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                {
                    string n = p.ProcessName.ToLowerInvariant();
                    int id = p.Id;
                    p.Dispose();
                    if (n == "claude" || n == "chatgpt" || n == "codex")
                    {
                        var app = AiApps.FromPath(Native.ProcessPath((uint)id));
                        if (app != null) { open.Add(app); continue; }   // app de desktop, nao e a CLI
                    }
                    for (int i = 0; i < tools.Count; i++)
                    {
                        var t = tools[i];
                        bool hit = false;
                        foreach (var pn in t.Procs) if (t.Id == "codex" ? n.StartsWith(pn) : n == pn) { hit = true; break; }
                        if (!hit) continue;
                        string path = (Native.ProcessPath((uint)id) ?? "").ToLowerInvariant();
                        if (path.Contains("\\windowsapps\\")) continue; // outros apps de desktop (Copilot)
                        counts[i]++;
                    }
                }
                var nodes = System.Diagnostics.Process.GetProcessesByName("node");
                int nodeCount = nodes.Length;
                foreach (var p in nodes) p.Dispose();
                scans++;
                if (nodeCount == 0) nodeHits = new int[tools.Count];
                else if (nodeCount != lastNodes || scans % 10 == 0 || nodeHits.Length != tools.Count)
                {
                    var hits = new int[tools.Count];
                    using (var q = new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='node.exe'"))
                    using (var res = q.Get())
                        foreach (System.Management.ManagementObject o in res)
                        {
                            string cmd = ((o["CommandLine"] as string) ?? "").ToLowerInvariant();
                            o.Dispose();
                            for (int i = 0; i < tools.Count; i++)
                                if (tools[i].Node.Any(s => cmd.Contains(s))) { hits[i]++; break; }
                        }
                    nodeHits = hits;
                }
                lastNodes = nodeCount;
                for (int i = 0; i < tools.Count; i++)
                {
                    // claude soma (nativo + npm); os outros usam o node so quando nao ha processo proprio (o node costuma ser o pai)
                    if (tools[i].Id == "claude") counts[i] += nodeHits[i];
                    else if (counts[i] == 0) counts[i] = nodeHits[i];
                }
            }
            catch (Exception ex) { Log.Write("agent scan: " + ex.Message); return; }
            var result = counts;
            App.UI(delegate
            {
                scanned = true;
                bool diff = false;
                for (int i = 0; i < tools.Count; i++) if (tools[i].Running != result[i]) { tools[i].Running = result[i]; diff = true; }
                foreach (var a in AiApps.All) if (a.Running != open.Contains(a)) { a.Running = !a.Running; diff = true; }
                if (!diff) return;
                ClaudeProcs = AiTools.Get("claude").Running;
                CodexProcs = AiTools.Get("codex").Running;
                Raise();
            });
        }

        // ------------------------------------------------------------ abrir / focar
        static readonly string[] TerminalExes = { "windowsterminal.exe", "openconsole.exe", "conhost.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "code.exe", "cursor.exe", "wezterm-gui.exe", "alacritty.exe", "mintty.exe", "warp.exe", "windsurf.exe", "idea64.exe", "rider64.exe" };

        public static void Focus(AgentSession s)
        {
            var wins = WindowTracker.Windows.Where(w => w.Exe != null && TerminalExes.Contains(Path.GetFileName(w.Exe).ToLowerInvariant())).ToList();
            AppWindow best = null;
            if (s != null && s.Project != null) best = wins.FirstOrDefault(w => w.Title != null && w.Title.IndexOf(s.Project, StringComparison.OrdinalIgnoreCase) >= 0);
            if (best == null) best = wins.FirstOrDefault(w => w.Title != null && (w.Title.Contains("✳") || w.Title.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0 || w.Title.IndexOf("codex", StringComparison.OrdinalIgnoreCase) >= 0));
            // nenhum terminal com cara de agente: a sessao pode estar no app de desktop
            if (best == null && s != null) best = AiApps.Window(AiApps.Get(s.Source == "codex" ? "chatgpt" : "claude"));
            if (best == null) best = wins.FirstOrDefault();
            if (best == null) return;
            WindowTracker.Activate(best.Hwnd);
        }

        // Foca o terminal de uma CLI rodando (pelo título da janela).
        public static void FocusTool(AiTool t)
        {
            var wins = WindowTracker.Windows.Where(w => w.Exe != null && TerminalExes.Contains(Path.GetFileName(w.Exe).ToLowerInvariant())).ToList();
            var best = wins.FirstOrDefault(w => w.Title != null && (w.Title.IndexOf(t.Cmd, StringComparison.OrdinalIgnoreCase) >= 0 || w.Title.IndexOf(t.Name, StringComparison.OrdinalIgnoreCase) >= 0));
            if (best == null) best = wins.FirstOrDefault();
            if (best != null) WindowTracker.Activate(best.Hwnd);
        }

        public static string LastProjectPath()
        {
            var s = Sessions.Where(x => x.Cwd != null).OrderByDescending(x => x.Updated).FirstOrDefault();
            if (s != null && Directory.Exists(s.Cwd)) return s.Cwd;
            var p = AppIndex.Projects.OrderByDescending(x => Config.Launches(x.Path) * 1000 + x.Modified.Ticks / TimeSpan.TicksPerDay).FirstOrDefault();
            return p != null ? p.Path : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        public static void NewSession(string tool, string prompt)
        {
            string dir = LastProjectPath();
            var t = AiTools.Get(tool);
            string cmd = t != null ? t.Cmd : tool;
            if (!string.IsNullOrWhiteSpace(prompt)) cmd += " '" + prompt.Replace("'", "''") + "'";
            AppIndex.Terminal(dir, cmd);
        }

        // ------------------------------------------------------------ integracao (hooks do Claude Code + notify do Codex)
        static readonly string[] HookEvents = { "SessionStart", "SessionEnd", "UserPromptSubmit", "Notification", "Stop", "PermissionRequest" };

        static string HookCommand(string source)
        {
            string p = HelperPath;
            if (p.Contains(" ")) p = Native.ShortPath(p);
            return p.Replace('\\', '/') + " " + source;
        }

        static string ClaudeSettings { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json"); } }
        static string CodexConfig { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "config.toml"); } }

        public static bool Integrated()
        {
            try { return File.Exists(ClaudeSettings) && File.ReadAllText(ClaudeSettings).Contains("prisma-agent"); } catch { return false; }
        }

        public static void Integrate(bool on)
        {
            if (!File.Exists(HelperPath)) { Log.Write("integracao: prisma-agent.exe ausente"); return; }
            try { IntegrateClaude(on); } catch (Exception ex) { Log.Write("integracao claude: " + ex.Message); }
            try { IntegrateCodex(on); } catch (Exception ex) { Log.Write("integracao codex: " + ex.Message); }
        }

        static bool OursGroup(object g)
        {
            var d = g as Dictionary<string, object>;
            if (d == null || !d.ContainsKey("hooks")) return false;
            var list = d["hooks"] as IEnumerable;
            if (list == null) return false;
            foreach (var h in list)
            {
                var hd = h as Dictionary<string, object>;
                if (hd != null && (S(hd, "command") ?? "").Contains("prisma-agent")) return true;
            }
            return false;
        }

        static void IntegrateClaude(bool on)
        {
            string file = ClaudeSettings;
            Dictionary<string, object> root;
            if (File.Exists(file))
            {
                string text = File.ReadAllText(file);
                root = string.IsNullOrWhiteSpace(text) ? new Dictionary<string, object>() : Js.DeserializeObject(text) as Dictionary<string, object>;
                if (root == null) { Log.Write("integracao: settings.json do Claude ilegivel, nada alterado"); return; }
                string bak = file + ".prisma-backup";
                if (!File.Exists(bak)) File.Copy(file, bak);
            }
            else
            {
                if (!on) return;
                root = new Dictionary<string, object>();
            }
            object hv;
            var hooks = root.TryGetValue("hooks", out hv) ? hv as Dictionary<string, object> : null;
            if (hooks == null) { hooks = new Dictionary<string, object>(); }
            foreach (var ev in HookEvents)
            {
                object cur;
                var groups = new List<object>();
                if (hooks.TryGetValue(ev, out cur) && cur is IEnumerable && !(cur is string)) foreach (var g in (IEnumerable)cur) if (!OursGroup(g)) groups.Add(g);
                if (on)
                {
                    var handler = new Dictionary<string, object> { { "type", "command" }, { "command", HookCommand("claude") } };
                    handler["timeout"] = ev == "PermissionRequest" ? 120 : 10;
                    var group = new Dictionary<string, object>();
                    if (ev == "PermissionRequest") group["matcher"] = "*";
                    group["hooks"] = new object[] { handler };
                    groups.Add(group);
                }
                if (groups.Count > 0) hooks[ev] = groups.ToArray(); else hooks.Remove(ev);
            }
            if (hooks.Count > 0) root["hooks"] = hooks; else root.Remove("hooks");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, Json.Pretty(root) + "\n", new UTF8Encoding(false));
            Log.Write("integracao Claude Code " + (on ? "ativada" : "removida"));
        }

        static void IntegrateCodex(bool on)
        {
            string file = CodexConfig;
            var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
            int idx = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*notify\s*="));
            if (on)
            {
                if (idx >= 0) return; // o usuario ja tem um notify proprio: nao mexe
                string p = HelperPath;
                if (p.Contains(" ")) p = Native.ShortPath(p);
                lines.Insert(0, "notify = [\"" + p.Replace('\\', '/') + "\", \"codex\"]  # Prisma Shell: avisos do Codex na Ilha");
            }
            else
            {
                if (idx < 0 || !lines[idx].Contains("prisma-agent")) return;
                lines.RemoveAt(idx);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (File.Exists(file) && !File.Exists(file + ".prisma-backup")) File.Copy(file, file + ".prisma-backup");
            File.WriteAllText(file, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        }
    }

    // JSON com indentacao (o JavaScriptSerializer so escreve em uma linha).
    public static class Json
    {
        public static string Pretty(object o)
        {
            var sb = new StringBuilder();
            Write(o, sb, 0);
            return sb.ToString();
        }

        static void Write(object o, StringBuilder sb, int ind)
        {
            if (o == null) { sb.Append("null"); return; }
            if (o is string) { Str((string)o, sb); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            if (o is int || o is long || o is decimal || o is double || o is float || o is short || o is byte || o is uint || o is ulong)
            { sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return; }
            var dict = o as IDictionary;
            if (dict != null)
            {
                if (dict.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (DictionaryEntry kv in dict)
                {
                    sb.Append(' ', (ind + 1) * 2);
                    Str(Convert.ToString(kv.Key, CultureInfo.InvariantCulture), sb);
                    sb.Append(": ");
                    Write(kv.Value, sb, ind + 1);
                    if (++i < dict.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', ind * 2).Append('}');
                return;
            }
            var list = o as IEnumerable;
            if (list != null)
            {
                var items = list.Cast<object>().ToList();
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(' ', (ind + 1) * 2);
                    Write(items[i], sb, ind + 1);
                    if (i < items.Count - 1) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', ind * 2).Append(']');
                return;
            }
            Str(o.ToString(), sb);
        }

        static void Str(string s, StringBuilder sb)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
