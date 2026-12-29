using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Prisma
{
    public class AgendaItem
    {
        public string Title, Place;
        public DateTime Start, End;   // hora local
        public bool AllDay;
        public bool On(DateTime day) { return Start < day.AddDays(1) && (End > day || (Start == End && Start >= day)); }
    }

    // Google Agenda (ou qualquer agenda com link iCal), so leitura. O endereco secreto e a chave da agenda:
    // fica cifrado com a conta do Windows (DPAPI), nunca vai para o log e so e enviado ao proprio servidor dele.
    public static class Agenda
    {
        public static event Action Updated;
        public static string Error;
        public static bool Loaded;
        static readonly Dictionary<string, IcsCalendar> cals = new Dictionary<string, IcsCalendar>();   // pelo endereco cifrado
        static readonly HashSet<string> warned = new HashSet<string>();
        static DateTime fetched = DateTime.MinValue;
        static bool busy;
        static DispatcherTimer timer;

        public static bool Connected { get { return Config.S.Agendas.Count > 0; } }

        public static void Start()
        {
            if (App.RenderOnly || timer != null) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += delegate { Refresh(false); Warn(DateTime.Now); };
            timer.Start();
            Refresh(true);
        }

        static string Protect(string url) { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(url), null, DataProtectionScope.CurrentUser)); }

        static string Reveal(string saved)
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved), null, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }

        // mensagem de erro, ou null com o endereco pronto (webcal vira https)
        public static string Check(string text, out string url)
        {
            url = (text ?? "").Trim();
            if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url.Substring(9);
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != "https") return "Cole o endereço completo, começando com https://";
            if (u.Host == "calendar.google.com" && !u.AbsolutePath.EndsWith(".ics")) return "Esse é o link da página. Copie o “Endereço secreto no formato iCal”, que termina em basic.ics.";
            return null;
        }

        static IcsCalendar Download(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "PrismaShell"; req.Timeout = 20000; req.ReadWriteTimeout = 20000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var res = req.GetResponse())
            using (var r = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
            {
                var sb = new StringBuilder();
                var buf = new char[32768];
                int n;
                while ((n = r.Read(buf, 0, buf.Length)) > 0) { sb.Append(buf, 0, n); if (sb.Length > 30 * 1024 * 1024) throw new InvalidDataException("agenda grande demais"); }
                string text = sb.ToString();
                if (text.IndexOf("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) < 0) throw new InvalidDataException("o endereço não devolveu uma agenda");
                return IcsCalendar.Parse(text);
            }
        }

        static string Explain(Exception ex)
        {
            var we = ex as WebException;
            var hr = we != null ? we.Response as HttpWebResponse : null;
            if (hr != null) return (int)hr.StatusCode == 404 || (int)hr.StatusCode == 403 ? "O Google não reconheceu esse endereço. Confira se copiou o secreto, inteiro." : "O servidor da agenda respondeu com erro " + (int)hr.StatusCode + ".";
            return we != null ? "Sem conexão com a agenda." : "Não consegui ler a agenda: " + ex.Message + ".";
        }

        public static void Add(string text, Action<string> done)
        {
            string url, bad = Check(text, out url);
            if (bad != null) { done(bad); return; }
            Task.Factory.StartNew(delegate
            {
                IcsCalendar cal = null; string err = null;
                try { cal = Download(url); } catch (Exception ex) { err = Explain(ex); }
                App.UI(delegate
                {
                    if (err == null)
                    {
                        foreach (var old in Config.S.Agendas.Where(x => Reveal(x) == url).ToList()) { Config.S.Agendas.Remove(old); cals.Remove(old); }
                        string key = Protect(url);
                        Config.S.Agendas.Add(key);
                        Config.Save();
                        cals[key] = cal; Loaded = true; Error = null;
                    }
                    done(err);
                });
            });
        }

        public static void Remove(int at)
        {
            if (at < 0 || at >= Config.S.Agendas.Count) return;
            cals.Remove(Config.S.Agendas[at]);
            Config.S.Agendas.RemoveAt(at);
            Config.Save();
        }

        public static List<string> Names()
        {
            return Config.S.Agendas.Select(k => { IcsCalendar c; return cals.TryGetValue(k, out c) && !string.IsNullOrEmpty(c.Name) ? c.Name : "Agenda"; }).ToList();
        }

        public static void Refresh(bool force)
        {
            if (App.RenderOnly || busy || !Connected) return;
            if (!force && (DateTime.Now - fetched).TotalMinutes < (Error != null ? 2 : 15)) return;
            busy = true;
            var keys = Config.S.Agendas.ToList();
            Task.Factory.StartNew(delegate
            {
                var got = new Dictionary<string, IcsCalendar>(); string err = null;
                foreach (var k in keys)
                {
                    string url = Reveal(k);
                    if (url == null) { err = "Conecte a agenda de novo: o endereço foi salvo em outra conta do Windows."; continue; }
                    try { got[k] = Download(url); } catch (Exception ex) { err = Explain(ex); }
                }
                App.UI(delegate
                {
                    busy = false; fetched = DateTime.Now; Error = err;
                    foreach (var p in got) if (Config.S.Agendas.Contains(p.Key)) cals[p.Key] = p.Value;
                    if (got.Count > 0) Loaded = true;
                    var h = Updated; if (h != null) h();
                });
            });
        }

        public static List<AgendaItem> Between(DateTime from, DateTime to)
        {
            return cals.Values.SelectMany(c => c.Between(from, to)).OrderByDescending(x => x.AllDay).ThenBy(x => x.Start).ThenBy(x => x.Title).ToList();
        }

        // aviso 10 minutos antes, uma vez por evento
        static void Warn(DateTime now)
        {
            if (cals.Count == 0 || Modes.Quiet || Config.S.DoNotDisturb || Island.Instance == null) return;
            foreach (var it in Between(now, now.AddMinutes(10)))
            {
                if (it.AllDay || it.Start <= now || !warned.Add(it.Title + "|" + it.Start.Ticks)) continue;
                int min = Math.Max(1, (int)Math.Round((it.Start - now).TotalMinutes));
                Sounds.Play("notice");
                Island.Instance.ShowToast(it.Title, "Começa às " + it.Start.ToString("HH:mm") + ", em " + min + " min" + (string.IsNullOrEmpty(it.Place) ? "" : " · " + it.Place), "\uE787", false, 20, 470, new ToastButton("Ok", true, null));
                return;
            }
        }
    }

    // ------------------------------------------------------------------ leitor de iCalendar (RFC 5545), o que agendas comuns usam
    public class IcsCalendar
    {
        class Ev
        {
            public string Uid, Title = "", Place, Rule;
            public DateTime Start, End;      // no fuso do evento
            public bool AllDay, HasStart, HasEnd, Cancelled, IsOverride;
            public TimeSpan? Span;
            public TimeZoneInfo Tz = TimeZoneInfo.Local;
            public DateTime Replaces;        // RECURRENCE-ID em UTC (ou a data, se dia todo)
            public readonly HashSet<DateTime> Skip = new HashSet<DateTime>();   // EXDATE, idem
        }

        public string Name;
        readonly List<Ev> evs = new List<Ev>();
        readonly Dictionary<string, TimeZoneInfo> zones = new Dictionary<string, TimeZoneInfo>();

        public static IcsCalendar Parse(string text)
        {
            var cal = new IcsCalendar();
            // linhas longas continuam na de baixo, com um espaco no comeco
            var lines = new List<string>();
            foreach (var raw in text.Split('\n'))
            {
                string l = raw.TrimEnd('\r');
                if (l.Length > 0 && (l[0] == ' ' || l[0] == '\t') && lines.Count > 0) lines[lines.Count - 1] += l.Substring(1);
                else lines.Add(l);
            }
            cal.ReadZones(lines);
            Ev e = null;
            int nested = 0;   // VALARM dentro do evento tem campos com os mesmos nomes
            foreach (var l in lines)
            {
                if (l == "BEGIN:VEVENT") { e = new Ev(); nested = 0; continue; }
                if (l == "END:VEVENT") { if (e != null && e.HasStart) { cal.Finish(e); cal.evs.Add(e); } e = null; continue; }
                if (e != null && l.StartsWith("BEGIN:")) { nested++; continue; }
                if (e != null && l.StartsWith("END:")) { nested--; continue; }
                string name, value; Dictionary<string, string> p;
                if (!Split(l, out name, out p, out value)) continue;
                if (e == null) { if (name == "X-WR-CALNAME") cal.Name = Unescape(value); continue; }
                if (nested > 0) continue;
                try
                {
                    bool day; TimeZoneInfo tz;
                    switch (name)
                    {
                        case "UID": e.Uid = value; break;
                        case "SUMMARY": e.Title = Unescape(value); break;
                        case "LOCATION": e.Place = Unescape(value).Replace("\n", ", "); break;
                        case "STATUS": e.Cancelled = value == "CANCELLED"; break;
                        case "RRULE": e.Rule = value; break;
                        case "DTSTART": e.Start = cal.Date(value, p, out day, out tz); e.AllDay = day; e.Tz = tz; e.HasStart = true; break;
                        case "DTEND": { var t = cal.Date(value, p, out day, out tz); e.End = day ? t : TimeZoneInfo.ConvertTimeToUtc(Safe(t, tz), tz); e.HasEnd = true; break; }
                        case "DURATION": e.Span = System.Xml.XmlConvert.ToTimeSpan(value.Contains("W") ? "P" + int.Parse(new string(value.Where(char.IsDigit).ToArray())) * 7 + "D" : value); break;
                        case "RECURRENCE-ID": { var t = cal.Date(value, p, out day, out tz); e.IsOverride = true; e.Replaces = day ? t : TimeZoneInfo.ConvertTimeToUtc(Safe(t, tz), tz); break; }
                        case "EXDATE": foreach (var v in value.Split(',')) { var t = cal.Date(v, p, out day, out tz); e.Skip.Add(day ? t : TimeZoneInfo.ConvertTimeToUtc(Safe(t, tz), tz)); } break;
                    }
                }
                catch (FormatException) { if (name == "DTSTART") e.HasStart = false; }
            }
            return cal;
        }

        void Finish(Ev e)
        {
            if (e.Title.Length == 0) e.Title = "(sem título)";
            if (!e.Span.HasValue)
                e.Span = !e.HasEnd ? TimeSpan.FromDays(e.AllDay ? 1 : 0) : e.End - (e.AllDay ? e.Start : TimeZoneInfo.ConvertTimeToUtc(Safe(e.Start, e.Tz), e.Tz));
            if (e.Span.Value < TimeSpan.Zero) e.Span = TimeSpan.Zero;
        }

        static bool Split(string l, out string name, out Dictionary<string, string> p, out string value)
        {
            name = value = null; p = null;
            bool quoted = false; int colon = -1;
            for (int i = 0; i < l.Length; i++) { if (l[i] == '"') quoted = !quoted; else if (l[i] == ':' && !quoted) { colon = i; break; } }
            if (colon <= 0) return false;
            var parts = l.Substring(0, colon).Split(';');
            name = parts[0].ToUpperInvariant();
            value = l.Substring(colon + 1);
            p = new Dictionary<string, string>();
            foreach (var x in parts.Skip(1)) { int eq = x.IndexOf('='); if (eq > 0) p[x.Substring(0, eq).ToUpperInvariant()] = x.Substring(eq + 1).Trim('"'); }
            return true;
        }

        static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char c = s[++i];
                sb.Append(c == 'n' || c == 'N' ? '\n' : c);
            }
            return sb.ToString().Trim();
        }

        DateTime Date(string v, Dictionary<string, string> p, out bool day, out TimeZoneInfo tz)
        {
            v = v.Trim(); tz = TimeZoneInfo.Local;
            day = v.Length == 8;
            if (day) return DateTime.ParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture);
            if (v.EndsWith("Z")) { tz = TimeZoneInfo.Utc; v = v.TrimEnd('Z'); }
            else { string id; if (p.TryGetValue("TZID", out id)) tz = Zone(id); }
            return DateTime.ParseExact(v, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        }

        // horario que nao existe (a hora pulada no inicio do horario de verao): empurra uma hora
        static DateTime Safe(DateTime t, TimeZoneInfo tz) { return tz.IsInvalidTime(t) ? t.AddHours(1) : t; }

        // nomes IANA (o que o Google usa) -> Windows; o que faltar usa o deslocamento descrito no proprio arquivo
        static readonly Dictionary<string, string> Iana = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "America/Sao_Paulo", "E. South America Standard Time" }, { "America/Bahia", "Bahia Standard Time" }, { "America/Fortaleza", "SA Eastern Standard Time" },
            { "America/Recife", "SA Eastern Standard Time" }, { "America/Maceio", "SA Eastern Standard Time" }, { "America/Belem", "SA Eastern Standard Time" }, { "America/Araguaina", "Tocantins Standard Time" },
            { "America/Manaus", "SA Western Standard Time" }, { "America/Porto_Velho", "SA Western Standard Time" }, { "America/Boa_Vista", "SA Western Standard Time" },
            { "America/Cuiaba", "Central Brazilian Standard Time" }, { "America/Campo_Grande", "Central Brazilian Standard Time" }, { "America/Rio_Branco", "SA Pacific Standard Time" },
            { "America/Argentina/Buenos_Aires", "Argentina Standard Time" }, { "America/Buenos_Aires", "Argentina Standard Time" }, { "America/Santiago", "Pacific SA Standard Time" },
            { "America/Asuncion", "Paraguay Standard Time" }, { "America/Montevideo", "Montevideo Standard Time" }, { "America/Bogota", "SA Pacific Standard Time" }, { "America/Lima", "SA Pacific Standard Time" },
            { "America/New_York", "Eastern Standard Time" }, { "America/Toronto", "Eastern Standard Time" }, { "America/Chicago", "Central Standard Time" }, { "America/Denver", "Mountain Standard Time" },
            { "America/Phoenix", "US Mountain Standard Time" }, { "America/Los_Angeles", "Pacific Standard Time" }, { "America/Mexico_City", "Central Standard Time (Mexico)" },
            { "Europe/London", "GMT Standard Time" }, { "Europe/Lisbon", "GMT Standard Time" }, { "Europe/Dublin", "GMT Standard Time" }, { "Europe/Paris", "Romance Standard Time" }, { "Europe/Madrid", "Romance Standard Time" },
            { "Europe/Berlin", "W. Europe Standard Time" }, { "Europe/Rome", "W. Europe Standard Time" }, { "Europe/Amsterdam", "W. Europe Standard Time" }, { "Europe/Zurich", "W. Europe Standard Time" },
            { "Europe/Moscow", "Russian Standard Time" }, { "Asia/Dubai", "Arabian Standard Time" }, { "Asia/Kolkata", "India Standard Time" }, { "Asia/Calcutta", "India Standard Time" },
            { "Asia/Shanghai", "China Standard Time" }, { "Asia/Singapore", "Singapore Standard Time" }, { "Asia/Tokyo", "Tokyo Standard Time" }, { "Asia/Seoul", "Korea Standard Time" },
            { "Australia/Sydney", "AUS Eastern Standard Time" }, { "UTC", "UTC" }, { "Etc/UTC", "UTC" }, { "GMT", "UTC" }
        };

        TimeZoneInfo Zone(string id)
        {
            TimeZoneInfo z;
            if (zones.TryGetValue(id, out z) && z != null && !z.Id.StartsWith("ics:")) return z;
            string win;
            if (!Iana.TryGetValue(id, out win)) win = id;
            try { return zones[id] = TimeZoneInfo.FindSystemTimeZoneById(win); }
            catch { return z ?? TimeZoneInfo.Local; }
        }

        void ReadZones(List<string> lines)
        {
            string id = null; bool standard = false;
            foreach (var l in lines)
            {
                if (l == "BEGIN:VTIMEZONE") id = null;
                else if (l.StartsWith("TZID:")) id = l.Substring(5);
                else if (l == "BEGIN:STANDARD") standard = true;
                else if (l == "END:STANDARD") standard = false;
                else if (standard && id != null && l.StartsWith("TZOFFSETTO:"))
                {
                    string v = l.Substring(11).Trim(); int n;
                    if (v.Length < 5 || !int.TryParse(v.Substring(1, 4), out n)) continue;
                    var off = new TimeSpan(n / 100, n % 100, 0);
                    zones[id] = TimeZoneInfo.CreateCustomTimeZone("ics:" + id, v[0] == '-' ? -off : off, id, id);
                }
            }
        }

        // ------------------------------------------------------------ ocorrencias
        public List<AgendaItem> Between(DateTime from, DateTime to)
        {
            var res = new List<AgendaItem>();
            var moved = new HashSet<string>(evs.Where(e => e.IsOverride).Select(e => e.Uid + "|" + e.Replaces.Ticks));
            foreach (var e in evs)
            {
                if (e.Cancelled) continue;
                foreach (var t in e.Rule == null || e.IsOverride ? new[] { e.Start } : Repeat(e, to.AddDays(2)))
                {
                    var utc = e.AllDay ? t : TimeZoneInfo.ConvertTimeToUtc(Safe(t, e.Tz), e.Tz);
                    if (!e.IsOverride && (e.Skip.Contains(utc) || moved.Contains(e.Uid + "|" + utc.Ticks))) continue;
                    var start = e.AllDay ? t : utc.ToLocalTime();
                    var end = start + e.Span.Value;
                    if (start < to && (end > from || start >= from)) res.Add(new AgendaItem { Title = e.Title, Place = e.Place, Start = start, End = end, AllDay = e.AllDay });
                }
            }
            return res;
        }

        static readonly string[] Dow = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

        static IEnumerable<DateTime> Repeat(Ev e, DateTime limit)
        {
            var r = new Dictionary<string, string>();
            foreach (var x in e.Rule.Split(';')) { int eq = x.IndexOf('='); if (eq > 0) r[x.Substring(0, eq).ToUpperInvariant()] = x.Substring(eq + 1).ToUpperInvariant(); }
            string freq = Get(r, "FREQ");
            int every = Math.Max(1, Num(Get(r, "INTERVAL"), 1)), count = Num(Get(r, "COUNT"), int.MaxValue), pos = Num(Get(r, "BYSETPOS"), 0), n = 0;
            DateTime until = DateTime.MaxValue;
            string u = Get(r, "UNTIL");
            if (u != null)
            {
                DateTime t;
                if (u.Length == 8 && DateTime.TryParseExact(u, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) until = t.AddDays(1).AddTicks(-1);
                else if (DateTime.TryParseExact(u.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
                    until = u.EndsWith("Z") && !e.AllDay ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), e.Tz) : t;
            }
            var byDay = List(r, "BYDAY"); var byMonthDay = List(r, "BYMONTHDAY").Select(x => Num(x, 0)).ToList(); var byMonth = List(r, "BYMONTH").Select(x => Num(x, 0)).ToList();
            var s = e.Start;
            for (int p = 0; p < 40000; p++)
            {
                var days = new List<DateTime>();
                DateTime floor;
                if (freq == "DAILY")
                {
                    floor = s.Date.AddDays((double)p * every);
                    if ((byMonth.Count == 0 || byMonth.Contains(floor.Month)) && (byDay.Count == 0 || byDay.Contains(Dow[(int)floor.DayOfWeek])) && (byMonthDay.Count == 0 || byMonthDay.Contains(floor.Day))) days.Add(floor);
                }
                else if (freq == "WEEKLY")
                {
                    bool sunday = Get(r, "WKST") == "SU";
                    floor = s.Date.AddDays(-(sunday ? (int)s.DayOfWeek : ((int)s.DayOfWeek + 6) % 7) + 7.0 * p * every);
                    for (int i = 0; i < 7; i++)
                    {
                        var d = floor.AddDays(i);
                        if ((byDay.Count == 0 ? d.DayOfWeek == s.DayOfWeek : byDay.Contains(Dow[(int)d.DayOfWeek])) && (byMonth.Count == 0 || byMonth.Contains(d.Month))) days.Add(d);
                    }
                }
                else if (freq == "MONTHLY")
                {
                    floor = new DateTime(s.Year, s.Month, 1).AddMonths(p * every);
                    if (byMonth.Count == 0 || byMonth.Contains(floor.Month)) Month(floor, s.Day, byDay, byMonthDay, days);
                }
                else if (freq == "YEARLY")
                {
                    if (s.Year + (long)p * every > 9000) yield break;
                    floor = new DateTime(s.Year + p * every, 1, 1);
                    foreach (int m in byMonth.Count > 0 ? byMonth : new List<int> { s.Month }) if (m >= 1 && m <= 12) Month(new DateTime(floor.Year, m, 1), s.Day, byDay, byMonthDay, days);
                }
                else { yield return s; yield break; }   // regra que nao conhecemos: ao menos a primeira vez
                if (floor > limit) yield break;
                days = days.Distinct().OrderBy(d => d).ToList();
                if (pos != 0) { int k = pos > 0 ? pos - 1 : days.Count + pos; days = k >= 0 && k < days.Count ? new List<DateTime> { days[k] } : new List<DateTime>(); }
                foreach (var d in days)
                {
                    var t = d + s.TimeOfDay;
                    if (t < s) continue;
                    if (t > until || t > limit || ++n > count) yield break;
                    yield return t;
                }
            }
        }

        static void Month(DateTime first, int startDay, List<string> byDay, List<int> byMonthDay, List<DateTime> into)
        {
            int len = DateTime.DaysInMonth(first.Year, first.Month);
            for (int d = 1; d <= len; d++)
            {
                var t = first.AddDays(d - 1);
                bool md = byMonthDay.Count == 0 || byMonthDay.Contains(d) || byMonthDay.Contains(d - len - 1), wd = byDay.Count == 0;
                foreach (var x in byDay)
                {
                    if (x.Length < 2 || !x.EndsWith(Dow[(int)t.DayOfWeek])) continue;
                    int ord = Num(x.Substring(0, x.Length - 2), 0);   // 1MO = primeira segunda, -1FR = ultima sexta
                    if (ord == 0 || ord == (d + 6) / 7 || ord == -((len - d) / 7 + 1)) wd = true;
                }
                if (byDay.Count == 0 && byMonthDay.Count == 0 ? d == startDay : md && wd) into.Add(t);
            }
        }

        static string Get(Dictionary<string, string> r, string k) { string v; return r.TryGetValue(k, out v) ? v : null; }
        static List<string> List(Dictionary<string, string> r, string k) { string v = Get(r, k); return v == null ? new List<string>() : v.Split(',').ToList(); }
        static int Num(string s, int or) { int n; return int.TryParse((s ?? "").TrimStart('+'), out n) ? n : or; }
    }
}
