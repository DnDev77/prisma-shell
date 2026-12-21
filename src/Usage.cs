using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Prisma
{
    // Consumo do Claude Code e do Codex lendo os registros locais de cada um (incremental: so os bytes novos).
    //   Claude Code: ~/.claude/projects/<projeto>/<sessao>.jsonl  (campo message.usage de cada resposta)
    //   Codex:       ~/.codex/sessions/AAAA/MM/DD/rollout-*.jsonl (eventos token_count, com rate_limits)
    public static class Usage
    {
        public class Sample { public DateTime At; public long Tokens; }

        public static long ClaudeToday, Claude5h, CodexToday;
        public static int ClaudeMessagesToday;
        public static double CodexPrimary = -1, CodexSecondary = -1;     // % usado das janelas de limite do Codex
        public static int CodexPrimaryWindow, CodexSecondaryWindow;     // minutos
        public static DateTime CodexPrimaryReset, CodexSecondaryReset;
        public static bool HasClaude, HasCodex;
        public static event Action Updated;
        public static readonly long[] ClaudeWeek = new long[7], CodexWeek = new long[7];   // [0] = 6 dias atras ... [6] = hoje
        static readonly Dictionary<DateTime, long> cDays = new Dictionary<DateTime, long>(), xDays = new Dictionary<DateTime, long>();

        static readonly Dictionary<string, long> offsets = new Dictionary<string, long>();
        static readonly List<Sample> claude = new List<Sample>(), codex = new List<Sample>();
        static readonly HashSet<string> seen = new HashSet<string>();
        static DateTime codexLimitAt = DateTime.MinValue;
        static Thread worker;
        static bool logged;

        static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        public static void Start()
        {
            if (worker != null) return;
            worker = new Thread(delegate()
            {
                Thread.Sleep(8000);
                while (true)
                {
                    try { Scan(); } catch (Exception ex) { Log.Write("usage: " + ex.Message); }
                    Thread.Sleep(Agents.Busy ? 20000 : 60000);
                }
            });
            worker.IsBackground = true;
            worker.Priority = ThreadPriority.Lowest;
            worker.Start();
        }

        static void Scan()
        {
            var since = DateTime.Now.AddHours(-26);
            var weekStart = DateTime.Today.AddDays(-6);
            string cdir = Path.Combine(Home, ".claude", "projects");
            HasClaude = Directory.Exists(cdir);
            if (HasClaude)
                foreach (var d in Directory.GetDirectories(cdir))
                    foreach (var f in Directory.GetFiles(d, "*.jsonl"))
                        if (File.GetLastWriteTime(f) >= weekStart) ReadNew(f, "\"usage\"", ClaudeLine);

            string xdir = Path.Combine(Home, ".codex", "sessions");
            HasCodex = Directory.Exists(xdir);
            if (HasCodex)
                for (int back = 0; back <= 6; back++)
                {
                    var day = DateTime.Today.AddDays(-back);
                    string dd = Path.Combine(xdir, day.ToString("yyyy"), day.ToString("MM"), day.ToString("dd"));
                    if (!Directory.Exists(dd)) continue;
                    foreach (var f in Directory.GetFiles(dd, "*.jsonl"))
                        if (File.GetLastWriteTime(f) >= weekStart) ReadNew(f, "token_count", CodexLine);
                }

            var now = DateTime.Now;
            lock (claude)
            {
                claude.RemoveAll(x => x.At < since);
                codex.RemoveAll(x => x.At < since);
                ClaudeToday = claude.Where(x => x.At >= DateTime.Today).Sum(x => x.Tokens);
                ClaudeMessagesToday = claude.Count(x => x.At >= DateTime.Today);
                Claude5h = claude.Where(x => x.At >= now.AddHours(-5)).Sum(x => x.Tokens);
                CodexToday = codex.Where(x => x.At >= DateTime.Today).Sum(x => x.Tokens);
                foreach (var k in cDays.Keys.Where(q => q < weekStart).ToList()) cDays.Remove(k);
                foreach (var k in xDays.Keys.Where(q => q < weekStart).ToList()) xDays.Remove(k);
                for (int i = 0; i < 7; i++)
                {
                    long v; var d = weekStart.AddDays(i);
                    ClaudeWeek[i] = cDays.TryGetValue(d, out v) ? v : 0;
                    CodexWeek[i] = xDays.TryGetValue(d, out v) ? v : 0;
                }
            }
            if (!logged) { logged = true; Log.Write("consumo: claude hoje=" + ClaudeToday + " 5h=" + Claude5h + " respostas=" + ClaudeMessagesToday + " | codex hoje=" + CodexToday + " limite=" + CodexPrimary); }
            if (seen.Count > 50000) seen.Clear();
            App.UI(delegate { var h = Updated; if (h != null) h(); });
        }

        // Le so os bytes novos, em blocos de 1 MB, decodificando apenas as linhas que contem o marcador.
        static void ReadNew(string file, string marker, Action<string> handle)
        {
            long off;
            offsets.TryGetValue(file, out off);
            var fi = new FileInfo(file);
            if (fi.Length < off) off = 0;               // arquivo recriado
            if (fi.Length == off) return;
            byte[] mk = Encoding.UTF8.GetBytes(marker);
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                fs.Seek(off, SeekOrigin.Begin);
                var buf = new byte[1 << 20];
                var carry = new MemoryStream();
                bool skipping = false;
                long pos = off, done = off;
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    int s = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (buf[i] != (byte)'\n') continue;
                        if (!skipping)
                        {
                            byte[] lb; int ls, ll;
                            if (carry.Length > 0) { carry.Write(buf, s, i - s); lb = carry.GetBuffer(); ls = 0; ll = (int)carry.Length; }
                            else { lb = buf; ls = s; ll = i - s; }
                            if (ll > 10)
                            {
                                int at = LastAt(lb, ls, ll, mk);
                                if (at >= 0)
                                {
                                    // linhas enormes (mensagens com arquivos inteiros): so o comeco (id, role) e o fim
                                    // (usage, requestId, timestamp) interessam; nada de decodificar megabytes de conteudo
                                    string line = ll <= 16384 ? Encoding.UTF8.GetString(lb, ls, ll)
                                        : Encoding.UTF8.GetString(lb, ls, 4096) + " " + Encoding.UTF8.GetString(lb, Math.Max(at, ls + 4096), ls + ll - Math.Max(at, ls + 4096));
                                    try { handle(line); } catch { }
                                }
                            }
                        }
                        carry.SetLength(0);
                        skipping = false;
                        s = i + 1;
                        done = pos + i + 1;
                    }
                    if (s < n && !skipping)
                    {
                        carry.Write(buf, s, n - s);
                        if (carry.Length > 8 * 1024 * 1024) { carry.SetLength(0); skipping = true; } // linha gigante (saida de ferramenta): ignora
                    }
                    pos += n;
                }
                offsets[file] = done;
            }
        }

        static int LastAt(byte[] b, int start, int len, byte[] m)
        {
            for (int i = start + len - m.Length; i >= start; i--)
            {
                if (b[i] != m[0]) continue;
                int k = 1;
                while (k < m.Length && b[i + k] == m[k]) k++;
                if (k == m.Length) return i;
            }
            return -1;
        }

        static bool Has(byte[] b, int start, int len, byte[] m)
        {
            int end = start + len - m.Length;
            for (int i = start; i <= end; i++)
            {
                if (b[i] != m[0]) continue;
                int k = 1;
                while (k < m.Length && b[i + k] == m[k]) k++;
                if (k == m.Length) return true;
            }
            return false;
        }

        static readonly Regex Ts = new Regex("\"timestamp\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        static DateTime Stamp(string line)
        {
            var m = Ts.Match(line);
            DateTime t;
            if (m.Success && DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t.ToLocalTime();
            return DateTime.Now;
        }

        static long Num(string s, int from, string key)
        {
            int i = s.IndexOf("\"" + key + "\"", from, StringComparison.Ordinal);
            if (i < 0 || i - from > 900) return 0;
            int c = s.IndexOf(':', i);
            if (c < 0) return 0;
            int j = c + 1;
            while (j < s.Length && (s[j] == ' ')) j++;
            int k = j;
            while (k < s.Length && (char.IsDigit(s[k]) || s[k] == '.')) k++;
            double v;
            return double.TryParse(s.Substring(j, k - j), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? (long)v : 0;
        }

        static void ClaudeLine(string line)
        {
            if (line.IndexOf("\"assistant\"", StringComparison.Ordinal) < 0) return;
            int u = line.IndexOf("\"usage\"", StringComparison.Ordinal);
            if (u < 0) return;
            var id = Regex.Match(line, "\"id\"\\s*:\\s*\"(msg_[^\"]+)\"");
            var req = Regex.Match(line, "\"requestId\"\\s*:\\s*\"([^\"]+)\"");
            string key = (id.Success ? id.Groups[1].Value : "") + "|" + (req.Success ? req.Groups[1].Value : "");
            if (key != "|" && !seen.Add(key)) return;
            long t = Num(line, u, "input_tokens") + Num(line, u, "output_tokens") + Num(line, u, "cache_creation_input_tokens") + Num(line, u, "cache_read_input_tokens");
            if (t <= 0) return;
            var at = Stamp(line);
            lock (claude) { claude.Add(new Sample { At = at, Tokens = t }); Bump(cDays, at, t); }
        }

        static void CodexLine(string line)
        {
            if (line.IndexOf("\"token_count\"", StringComparison.Ordinal) < 0) return;
            var at = Stamp(line);
            int last = line.IndexOf("\"last_token_usage\"", StringComparison.Ordinal);
            if (last >= 0)
            {
                long t = Num(line, last, "total_tokens");
                if (t <= 0) t = Num(line, last, "input_tokens") + Num(line, last, "output_tokens");
                if (t > 0) lock (claude) { codex.Add(new Sample { At = at, Tokens = t }); Bump(xDays, at, t); }
            }
            int rl = line.IndexOf("\"rate_limits\"", StringComparison.Ordinal);
            if (rl < 0 || at < codexLimitAt) return;
            codexLimitAt = at;
            int p = line.IndexOf("\"primary\"", rl, StringComparison.Ordinal), s = line.IndexOf("\"secondary\"", rl, StringComparison.Ordinal);
            if (p >= 0) { CodexPrimary = Pct(line, p); CodexPrimaryWindow = (int)Num(line, p, "window_minutes"); CodexPrimaryReset = Reset(line, p, at); }
            if (s >= 0) { CodexSecondary = Pct(line, s); CodexSecondaryWindow = (int)Num(line, s, "window_minutes"); CodexSecondaryReset = Reset(line, s, at); }
        }

        static void Bump(Dictionary<DateTime, long> days, DateTime at, long t)
        {
            if (at < DateTime.Today.AddDays(-6)) return;
            long v; days.TryGetValue(at.Date, out v); days[at.Date] = v + t;
        }

        static double Pct(string line, int from)
        {
            int i = line.IndexOf("\"used_percent\"", from, StringComparison.Ordinal);
            if (i < 0 || i - from > 200) return -1;
            var m = Regex.Match(line.Substring(i, Math.Min(60, line.Length - i)), "\"used_percent\"\\s*:\\s*([\\d\\.]+)");
            double v;
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : -1;
        }

        static DateTime Reset(string line, int from, DateTime at)
        {
            long secs = Num(line, from, "resets_in_seconds");
            if (secs > 0) return at.AddSeconds(secs);
            long epoch = Num(line, from, "resets_at");
            if (epoch > 1000000000) return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(epoch).ToLocalTime();
            return DateTime.MinValue;
        }

        public static string Tokens(long n)
        {
            var br = new CultureInfo("pt-BR");
            if (n >= 1000000) return (n / 1000000.0).ToString(n >= 10000000 ? "0" : "0.0", br) + " mi";
            if (n >= 1000) return (n / 1000.0).ToString(n >= 100000 ? "0" : "0.0", br) + " mil";
            return n.ToString(br);
        }

        public static string Window(int minutes)
        {
            if (minutes <= 0) return "";
            if (minutes % 10080 == 0) return "semana";
            if (minutes % 1440 == 0) return (minutes / 1440) + "d";
            if (minutes % 60 == 0) return (minutes / 60) + "h";
            return minutes + "min";
        }

        public static string ClaudeLineText()
        {
            if (!HasClaude) return "não instalado";
            if (ClaudeToday == 0) return "sem uso hoje";
            return Tokens(ClaudeToday) + " tokens hoje";
        }

        public static string CodexLineText()
        {
            if (!HasCodex) return "não instalado";
            if (CodexPrimary >= 0) return Window(CodexPrimaryWindow) + " " + Math.Round(CodexPrimary) + "%" + (CodexSecondary >= 0 ? " · " + Window(CodexSecondaryWindow) + " " + Math.Round(CodexSecondary) + "%" : "");
            if (CodexToday == 0) return "sem uso hoje";
            return Tokens(CodexToday) + " tokens hoje";
        }
    }

    // mini grafico de barras dos ultimos 7 dias (hoje em destaque)
    public static class UsageChart
    {
        public static System.Windows.FrameworkElement Bars(long[] v, double w, double h)
        {
            var c = new System.Windows.Controls.Canvas { Width = w, Height = h, IsHitTestVisible = false };
            long max = 1;
            foreach (var x in v) if (x > max) max = x;
            int n = v.Length;
            double gap = Math.Max(1.5, w / n * 0.32), bw = (w - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
            {
                double bh = v[i] <= 0 ? 2 : Math.Max(3, h * v[i] / max);
                var r = new System.Windows.Shapes.Rectangle { Width = bw, Height = bh, RadiusX = Math.Min(1.5, bw / 2), RadiusY = Math.Min(1.5, bw / 2) };
                r.Fill = i == n - 1 ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, (byte)(v[i] <= 0 ? 26 : 70));
                System.Windows.Controls.Canvas.SetLeft(r, i * (bw + gap));
                System.Windows.Controls.Canvas.SetTop(r, h - bh);
                c.Children.Add(r);
            }
            return c;
        }

        public static string Days(long[] v)
        {
            long sum = 0; foreach (var x in v) sum += x;
            return Usage.Tokens(sum) + " em 7 dias";
        }
    }
}
