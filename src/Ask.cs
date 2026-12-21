using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WBrush = System.Windows.Media.Brush;
using WFont = System.Windows.Media.FontFamily;

namespace Prisma
{
    // Pergunta ao Claude Code em modo nao interativo (claude -p) e devolve a resposta aos pedacos.
    // Roda numa pasta propria (%LOCALAPPDATA%\Prisma Shell\ask), sem MCP, so com Read/WebSearch/WebFetch.
    public class AskSession
    {
        public event Action<string> Delta;            // texto acumulado
        public event Action<string> Status;           // "pesquisando na web…" etc.
        public event Action<string, bool> Done;       // texto final, erro?
        public bool Running { get { return proc != null; } }
        public DateTime StartedAt;

        Process proc;
        bool viaCmd, cancelled;
        readonly StringBuilder text = new StringBuilder();
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };

        public static string Dir
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Brand.Data, "ask");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static string FindClaude()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var list = new List<string> { Path.Combine(home, ".local", "bin", "claude.exe") };
            foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (p.Trim().Length == 0) continue;
                list.Add(Path.Combine(p.Trim(), "claude.exe"));
                list.Add(Path.Combine(p.Trim(), "claude.cmd"));
            }
            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd"));
            foreach (var c in list) { try { if (File.Exists(c)) return c; } catch { } }
            return null;
        }

        // O assistente escolhido responde aqui dentro (a CLI dele está instalada)?
        public static bool Available { get { return Assistants.Inline; } }

        public string Who = "Claude";            // quem respondeu (rodapé da resposta)
        string prevQ, prevA, curQ;

        public void Start(string question, bool followUp, string image)
        {
            Cancel();
            cancelled = false;
            text.Length = 0;
            StartedAt = DateTime.Now;
            string prompt = question;
            if (image != null)
                prompt += "\n\n[A captura de tela está no arquivo " + Path.GetFileName(image) + " na pasta atual. Abra a imagem com a ferramenta Read antes de responder.]";
            var a = image != null ? Assistants.ForImage() : Assistants.Current;
            if (a == null) { Finish("Nenhuma IA instalada consegue olhar a tela. Instale o Claude Code pelo Prisma Hub.", true); return; }
            Who = a.Name;
            curQ = question;
            if (!followUp) prevQ = prevA = null;
            if (a.Id == "claude") Run(prompt, followUp, true);
            else RunPlain(a, question, followUp, image);
        }

        static readonly string Guide = "Responda em português do Brasil, direto ao ponto e curto, com Markdown simples. Use blocos de código quando houver comandos. Não use travessões; prefira vírgulas ou frases curtas.";

        // Aspas para um argumento de linha de comando do Windows.
        static string Quote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in s)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                if (bs > 0) { sb.Append('\\', bs); bs = 0; }
                sb.Append(c);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        // Texto seguro para passar como argumento por um .cmd (cmd.exe): sem aspas, % nem quebras.
        static string CmdSafe(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Replace('"', '\u201D').Replace('%', '\uFF05').Replace('!', '\uFF01').Replace('\\', '/');
            return s.Length > 6000 ? s.Substring(0, 6000) : s;
        }

        // Codex, Gemini, Copilot, Qwen e Ollama: texto puro no stdout, sem JSON.
        void RunPlain(AssistantDef a, string question, bool followUp, string image)
        {
            string exe = Assistants.Exe(a);
            if (exe == null)
            {
                var tool = AiTools.Get(a.Tool);
                Finish(a.Name + " não está instalado. " + (tool != null ? "Instale pelo Prisma Hub ou com: " + tool.Install : "Instale em ollama.com e baixe um modelo com: ollama pull " + Config.S.OllamaModel), true);
                return;
            }
            var body = new StringBuilder(Guide).Append("\n\n");
            if (followUp && prevQ != null) body.Append("Pergunta anterior: ").Append(prevQ).Append("\nSua resposta: ").Append(prevA ?? "").Append("\n\nNova pergunta: ");
            body.Append(question);
            string args; bool stdin = true;
            switch (a.Id)
            {
                case "codex":
                    args = "exec --skip-git-repo-check --color never" + (image != null ? " -i " + Quote(image) : "") + " -";
                    break;
                case "gemini":
                case "qwen":
                    if (image != null) body.Append("\n\n@").Append(Path.GetFileName(image));
                    args = "";
                    break;
                case "copilot":
                    args = "-p " + Quote(CmdSafe(body.ToString()));
                    stdin = false;
                    break;
                default: // ollama
                    args = "run " + Quote(string.IsNullOrWhiteSpace(Config.S.OllamaModel) ? "llama3.2" : Config.S.OllamaModel.Trim());
                    break;
            }
            viaCmd = exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo
            {
                FileName = viaCmd ? "cmd.exe" : exe,
                Arguments = viaCmd ? "/d /s /c \"\"" + exe + "\" " + args + "\"" : args,
                WorkingDirectory = Dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            psi.EnvironmentVariables["PRISMA_ASK"] = "1";
            psi.EnvironmentVariables["NO_COLOR"] = "1";
            psi.EnvironmentVariables["FORCE_COLOR"] = "0";
            Process p;
            try { p = Process.Start(psi); }
            catch (Exception ex) { Finish("Não consegui abrir o " + a.Name + ": " + ex.Message, true); return; }
            proc = p;
            var err = new StringBuilder();
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (err) { if (err.Length < 8000) err.AppendLine(e.Data); } };
            p.BeginErrorReadLine();
            try
            {
                if (stdin)
                {
                    var bytes = new UTF8Encoding(false).GetBytes(body.ToString());
                    p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    p.StandardInput.BaseStream.Flush();
                }
                p.StandardInput.Close();
            }
            catch { }
            string id = a.Id, name = a.Name;
            var t = new Thread(delegate()
            {
                var buf = new char[512];
                try
                {
                    int n;
                    while ((n = p.StandardOutput.Read(buf, 0, buf.Length)) > 0)
                    {
                        string all;
                        lock (text) { text.Append(buf, 0, n); all = Tidy(id, text.ToString()); }
                        App.UI(delegate { if (proc == p) { var h = Delta; if (h != null) h(all); } });
                    }
                    p.WaitForExit(4000);
                }
                catch { }
                int code = 0;
                try { code = p.HasExited ? p.ExitCode : 0; } catch { }
                string errText;
                lock (err) errText = err.ToString();
                string final;
                lock (text) final = Tidy(id, text.ToString());
                App.UI(delegate
                {
                    if (proc != p) return;
                    proc = null;
                    if (cancelled) return;
                    if (final.Length == 0)
                    {
                        string e = Clean(errText);
                        if (e.Length > 600) e = e.Substring(e.Length - 600);
                        string how = id == "ollama" ? "ollama run " + Config.S.OllamaModel : AiTools.Get(id).Cmd;
                        Finish(e.Length > 0 ? e : "O " + name + " não respondeu. Rode " + how + " uma vez no terminal para entrar na conta.", true);
                        return;
                    }
                    prevQ = curQ; prevA = final;
                    Finish(final, code != 0 && final.Length < 40);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        // Limpa cores ANSI e o rodapé de uso que algumas CLIs imprimem.
        static string Tidy(string id, string s)
        {
            s = Regex.Replace(s ?? "", @"\x1b\[[0-9;?]*[A-Za-z]|\x1b\][^\x07]*\x07", "").Replace("\r", "");
            if (id == "copilot")
            {
                int cut = s.IndexOf("\nTotal usage est", StringComparison.OrdinalIgnoreCase);
                if (cut < 0) cut = s.IndexOf("\nTotal duration", StringComparison.OrdinalIgnoreCase);
                if (cut >= 0) s = s.Substring(0, cut);
            }
            return s.Trim();
        }

        void Run(string prompt, bool followUp, bool full)
        {
            string exe = FindClaude();
            if (exe == null) { Finish("O Claude Code não está instalado. Instale pelo Prisma Hub ou com: npm i -g @anthropic-ai/claude-code", true); return; }
            var args = new StringBuilder("-p --output-format stream-json --verbose");
            if (full) args.Append(" --include-partial-messages --strict-mcp-config --tools Read,WebSearch,WebFetch");
            args.Append(" --allowedTools Read,WebSearch,WebFetch");
            if (followUp) args.Append(" --continue");
            if (Config.S.AskModel == "haiku") args.Append(" --model haiku");
            args.Append(" --append-system-prompt \"Você responde pela busca do Prisma Shell. Responda em português do Brasil, direto ao ponto e curto, com Markdown simples. Use blocos de código quando houver comandos. Não use travessões; prefira vírgulas ou frases curtas.\"");

            viaCmd = exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
            var psi = new ProcessStartInfo
            {
                FileName = viaCmd ? "cmd.exe" : exe,
                Arguments = viaCmd ? "/d /s /c \"\"" + exe + "\" " + args + "\"" : args.ToString(),
                WorkingDirectory = Dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            psi.EnvironmentVariables["PRISMA_ASK"] = "1";
            Process p;
            try { p = Process.Start(psi); }
            catch (Exception ex) { Finish("Não consegui abrir o Claude Code: " + ex.Message, true); return; }
            proc = p;
            var err = new StringBuilder();
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
            p.BeginErrorReadLine();
            try
            {
                var bytes = new UTF8Encoding(false).GetBytes(prompt);
                p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                p.StandardInput.BaseStream.Flush();
                p.StandardInput.Close();
            }
            catch { }

            var t = new Thread(delegate()
            {
                string final = null; bool isError = false;
                try
                {
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] != '{') continue;
                        string r = OnLine(line, ref isError);
                        if (r != null) final = r;
                    }
                    p.WaitForExit(4000);
                }
                catch { }
                string errText;
                lock (err) errText = err.ToString();
                App.UI(delegate
                {
                    if (proc != p) return;
                    proc = null;
                    if (cancelled) return;
                    if (final == null && full && errText.IndexOf("unknown option", StringComparison.OrdinalIgnoreCase) >= 0) { Run(prompt, followUp, false); return; }
                    if (final == null && text.Length > 0) final = text.ToString();
                    if (final == null) { Finish(Clean(errText).Length > 0 ? Clean(errText) : "O Claude não respondeu. Rode claude uma vez no terminal para entrar na conta.", true); return; }
                    Finish(final, isError);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        static string Clean(string s) { return Regex.Replace(s ?? "", @"\x1b\[[0-9;]*m", "").Trim(); }

        // processa uma linha do stream-json; devolve o texto final quando chega o "result"
        string OnLine(string line, ref bool isError)
        {
            Dictionary<string, object> d;
            try { d = Js.DeserializeObject(line) as Dictionary<string, object>; } catch { return null; }
            if (d == null) return null;
            string type = S(d, "type");
            if (type == "stream_event")
            {
                var ev = Obj(d, "event");
                string et = S(ev, "type");
                if (et == "content_block_delta")
                {
                    var delta = Obj(ev, "delta");
                    if (S(delta, "type") == "text_delta")
                    {
                        string piece = S(delta, "text") ?? "";
                        string all;
                        lock (text) { text.Append(piece); all = text.ToString(); }
                        App.UI(delegate { var h = Delta; if (h != null) h(all); });
                    }
                }
                else if (et == "content_block_start")
                {
                    var cb = Obj(ev, "content_block");
                    if (S(cb, "type") == "tool_use")
                    {
                        string st = ToolStatus(S(cb, "name"));
                        lock (text) { if (text.Length > 0 && !text.ToString().EndsWith("\n\n")) text.Append("\n\n"); }
                        App.UI(delegate { var h = Status; if (h != null) h(st); });
                    }
                }
            }
            else if (type == "assistant" && text.Length == 0)
            {
                var msg = Obj(d, "message");
                object content;
                if (msg != null && msg.TryGetValue("content", out content) && content is System.Collections.IEnumerable)
                {
                    var sb = new StringBuilder();
                    foreach (var c in (System.Collections.IEnumerable)content)
                    {
                        var cd = c as Dictionary<string, object>;
                        if (S(cd, "type") == "text") sb.Append(S(cd, "text"));
                    }
                    if (sb.Length > 0)
                    {
                        string all = sb.ToString();
                        App.UI(delegate { var h = Delta; if (h != null) h(all); });
                    }
                }
            }
            else if (type == "result")
            {
                object e;
                isError = d.TryGetValue("is_error", out e) && e is bool && (bool)e;
                return S(d, "result") ?? "";
            }
            return null;
        }

        static string ToolStatus(string tool)
        {
            switch (tool)
            {
                case "WebSearch": return "pesquisando na web…";
                case "WebFetch": return "lendo a página…";
                case "Read": return "olhando a imagem…";
            }
            return "trabalhando…";
        }

        static string S(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return null;
            return v as string ?? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        static Dictionary<string, object> Obj(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v)) return null;
            return v as Dictionary<string, object>;
        }

        void Finish(string s, bool error)
        {
            var h = Done;
            if (h != null) h(s ?? "", error);
        }

        public void Cancel()
        {
            var p = proc;
            proc = null;
            cancelled = true;
            if (p == null) return;
            try
            {
                if (p.HasExited) return;
                if (viaCmd) Process.Start(new ProcessStartInfo("taskkill.exe", "/T /F /PID " + p.Id) { CreateNoWindow = true, UseShellExecute = false });
                else p.Kill();
            }
            catch { }
        }

        // ------------------------------------------------------------ "pergunte sobre a tela"
        public static string CaptureForeground()
        {
            try
            {
                foreach (var old in Directory.GetFiles(Dir, "tela-*.png"))
                    if (File.GetLastWriteTime(old) < DateTime.Now.AddHours(-2)) File.Delete(old);
            }
            catch { }
            IntPtr fg = Native.GetForegroundWindow();
            RECT r;
            bool own = fg == IntPtr.Zero || WindowTracker.Own.Contains(fg) || fg == Native.GetShellWindow() || Native.ClassName(fg) == "WorkerW" || Native.ClassName(fg) == "Progman";
            if (own || !WindowBounds(fg, out r) || r.Width < 80 || r.Height < 60)
            {
                RECT work;
                r = Native.PrimaryMonitor(out work);
            }
            string file = Path.Combine(Dir, "tela-" + DateTime.Now.ToString("HHmmss") + ".png");
            try
            {
                using (var bmp = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(r.Width, r.Height));
                    // reduz telas enormes (menos tokens, resposta mais rapida)
                    double k = Math.Min(1.0, 1600.0 / Math.Max(r.Width, r.Height));
                    if (k < 1)
                    {
                        using (var small = new Bitmap(bmp, (int)(r.Width * k), (int)(r.Height * k))) small.Save(file, ImageFormat.Png);
                    }
                    else bmp.Save(file, ImageFormat.Png);
                }
                return file;
            }
            catch (Exception ex) { Log.Write("captura: " + ex.Message); return null; }
        }

        public static bool WindowBounds(IntPtr h, out RECT r)
        {
            if (Native.DwmGetWindowAttributeRect(h, 9, out r, System.Runtime.InteropServices.Marshal.SizeOf(typeof(RECT))) == 0 && r.Width > 0) return true;
            return Native.GetWindowRect(h, out r);
        }
    }

    // ------------------------------------------------------------------ Markdown simples -> WPF
    public static class Md
    {
        static WFont mono;
        static WFont Mono { get { if (mono == null) mono = new WFont("Cascadia Mono, Cascadia Code, Consolas"); return mono; } }

        public static void Render(StackPanel host, string md, double width)
        {
            host.Children.Clear();
            var lines = (md ?? "").Replace("\r", "").Split('\n');
            var para = new List<string>();
            bool inCode = false;
            var code = new StringBuilder();
            string lang = "";
            Action flush = delegate
            {
                if (para.Count == 0) return;
                host.Children.Add(Paragraph(string.Join(" ", para), 14.5, FontWeights.Normal, Theme.B(0xE9E6F0, 255), new Thickness(0, 0, 0, 10)));
                para.Clear();
            };
            foreach (var raw in lines)
            {
                string l = raw;
                if (l.TrimStart().StartsWith("```"))
                {
                    if (!inCode) { flush(); inCode = true; lang = l.Trim().Substring(3).Trim(); code.Length = 0; }
                    else { inCode = false; host.Children.Add(CodeBlock(code.ToString().TrimEnd('\n'), lang)); }
                    continue;
                }
                if (inCode) { code.Append(l).Append('\n'); continue; }
                string t = l.Trim();
                if (t.Length == 0) { flush(); continue; }
                if (t.StartsWith("#"))
                {
                    flush();
                    string h = t.TrimStart('#').Trim();
                    host.Children.Add(Paragraph(h, 15.5, FontWeights.SemiBold, Theme.TextBrush, new Thickness(0, 4, 0, 6)));
                    continue;
                }
                var bullet = Regex.Match(t, @"^([-*•]|\d+[.)])\s+(.*)$");
                if (bullet.Success)
                {
                    flush();
                    string mark = char.IsDigit(bullet.Groups[1].Value[0]) ? bullet.Groups[1].Value.TrimEnd(')').TrimEnd('.') + "." : "•";
                    int indent = (l.Length - l.TrimStart().Length) >= 2 ? 18 : 0;
                    var g = new Grid { Margin = new Thickness(indent, 0, 0, 5) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                    g.ColumnDefinitions.Add(new ColumnDefinition());
                    var m = Ui.Text(mark, 14.5, Theme.AccentLightBrush, FontWeights.SemiBold);
                    g.Children.Add(m);
                    var body = Paragraph(bullet.Groups[2].Value, 14.5, FontWeights.Normal, Theme.B(0xE9E6F0, 255), new Thickness(0));
                    Grid.SetColumn(body, 1);
                    g.Children.Add(body);
                    host.Children.Add(g);
                    continue;
                }
                if (t.StartsWith(">")) { flush(); host.Children.Add(Paragraph(t.TrimStart('>').Trim(), 14, FontWeights.Normal, Theme.SubBrush, new Thickness(12, 0, 0, 10))); continue; }
                para.Add(t);
            }
            if (inCode && code.Length > 0) host.Children.Add(CodeBlock(code.ToString().TrimEnd('\n'), lang));
            flush();
        }

        static TextBlock Paragraph(string s, double size, FontWeight w, WBrush fg, Thickness margin)
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.Font, FontSize = size, Foreground = fg, FontWeight = w, Margin = margin, LineHeight = size * 1.45 };
            TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
            Inline(tb.Inlines, s);
            return tb;
        }

        // **negrito**, `codigo`, [link](url) -> texto
        static void Inline(InlineCollection into, string s)
        {
            s = Regex.Replace(s, @"\[([^\]]+)\]\(([^)]+)\)", "$1");
            int i = 0;
            var rx = new Regex(@"(\*\*[^*]+\*\*|`[^`]+`)");
            foreach (Match m in rx.Matches(s))
            {
                if (m.Index > i) into.Add(new Run(s.Substring(i, m.Index - i)));
                string tok = m.Value;
                if (tok.StartsWith("**"))
                {
                    var bold = new Span { FontWeight = FontWeights.SemiBold, Foreground = Theme.TextBrush };
                    Inline(bold.Inlines, tok.Substring(2, tok.Length - 4));
                    into.Add(bold);
                }
                else into.Add(new Run(" " + tok.Substring(1, tok.Length - 2) + " ") { FontFamily = Mono, FontSize = 13, Background = Theme.B(0xFFFFFF, 22), Foreground = Theme.B(Theme.Mix(Theme.AccentRgb, 0xFFFFFF, 0.7), 255) });
                i = m.Index + m.Length;
            }
            if (i < s.Length) into.Add(new Run(s.Substring(i)));
        }

        static FrameworkElement CodeBlock(string code, string lang)
        {
            var tb = new TextBlock { Text = code, FontFamily = Mono, FontSize = 13, Foreground = Theme.B(0xE9E6F0, 255), TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
            var g = new Grid();
            g.Children.Add(tb);
            var label = Ui.Text("Copiar", 11, Theme.SubBrush, FontWeights.SemiBold);
            var copy = Ui.Button(Ui.M(label, 8, 3, 8, 4), 8, Theme.B(0xFFFFFF, 16), Theme.B(0xFFFFFF, 36), delegate { try { Clipboard.SetText(code); label.Text = "Copiado"; } catch { } });
            copy.HorizontalAlignment = HorizontalAlignment.Right; copy.VerticalAlignment = VerticalAlignment.Top;
            copy.Visibility = Visibility.Collapsed;
            g.Children.Add(copy);
            var b = new Border { Child = g, CornerRadius = new CornerRadius(10), Background = Theme.B(0x000000, 90), BorderBrush = Theme.B(0xFFFFFF, 20), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 2, 0, 12) };
            b.MouseEnter += delegate { copy.Visibility = Visibility.Visible; };
            b.MouseLeave += delegate { copy.Visibility = Visibility.Collapsed; };
            return b;
        }
    }
}
