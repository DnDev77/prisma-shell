using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Prisma
{
    // Peças comuns dos widgets novos: cabeçalho de popup, linhas e botões.
    static class WPop
    {
        public static StackPanel Root() { return new StackPanel { Margin = new Thickness(18, 16, 18, 14) }; }

        public static TextBlock Caps(string s) { return Ui.M(Ui.Text(s.ToUpperInvariant(), 10.5, Theme.WeakBrush, FontWeights.Bold), 2, 0, 0, 8); }

        public static UIElement Line(string left, string right, Brush rightBrush)
        {
            var g = new Grid { Margin = new Thickness(2, 5, 2, 5) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(Ui.Text(left, 13, Theme.TextBrush, FontWeights.Medium));
            var r = Ui.Text(right, 13, rightBrush ?? Theme.SubBrush, FontWeights.SemiBold);
            Grid.SetColumn(r, 1);
            g.Children.Add(r);
            return g;
        }

        public static Border Btn(string text, bool primary, Action click)
        {
            var b = Ui.Button(Ui.M(Ui.Text(text, 12, Theme.TextBrush, primary ? FontWeights.SemiBold : FontWeights.Medium), 12, 6, 12, 7), 12,
                primary ? Theme.AccentBrush : Theme.B(0xFFFFFF, 24), primary ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, 48), delegate { click(); });
            b.Margin = new Thickness(0, 0, 6, 0);
            return b;
        }

        public static UIElement Buttons(params Border[] bs)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            foreach (var b in bs) row.Children.Add(b);
            return row;
        }

        public static void Settings() { GlassPopup.CloseAll(); CustomizeWindow.Open("Ajustes"); }
    }

    // ------------------------------------------------------------------ Clima (Open-Meteo, sem chave)
    public static class Weather
    {
        public static double Temp = double.NaN;
        public static int Code = -1;
        public static bool Day = true;
        public static string Place;
        public static double Feels = double.NaN, Humidity = double.NaN, Wind = double.NaN;
        public static readonly List<double[]> Daily = new List<double[]>();   // [codigo, max, min, chance de chuva %]
        public static readonly List<double[]> Hourly = new List<double[]>();  // [hora, temperatura, codigo, dia 0/1], de 3 em 3 horas a partir de agora
        public static DateTime Fetched = DateTime.MinValue;
        public static string Error;
        public static event Action Updated;
        static bool busy;
        static string forCity;
        static readonly JavaScriptSerializer Js = new JavaScriptSerializer();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static bool Configured { get { return !string.IsNullOrWhiteSpace(Config.S.WeatherCity); } }

        public static void Refresh(bool force)
        {
            if (App.RenderOnly) return;
            string city = (Config.S.WeatherCity ?? "").Trim();
            if (city.Length == 0 || busy) return;
            if (!force && forCity == city && (DateTime.Now - Fetched).TotalMinutes < 20) return;
            if (!force && forCity == city && Error != null && (DateTime.Now - Fetched).TotalMinutes < 5) return;
            busy = true;
            Task.Factory.StartNew(delegate
            {
                string err = null, place = null;
                double temp = double.NaN; int code = -1; bool day = true;
                double feels = double.NaN, humidity = double.NaN, wind = double.NaN;
                var daily = new List<double[]>(); var hourly = new List<double[]>();
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new WebClient { Encoding = Encoding.UTF8 })
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "PrismaShell";
                        var geo = Js.DeserializeObject(wc.DownloadString("https://geocoding-api.open-meteo.com/v1/search?count=1&language=pt&format=json&name=" + Uri.EscapeDataString(city))) as Dictionary<string, object>;
                        var results = geo != null && geo.ContainsKey("results") ? geo["results"] as object[] : null;
                        var first = results != null && results.Length > 0 ? results[0] as Dictionary<string, object> : null;
                        if (first == null) throw new Exception("cidade não encontrada");
                        double lat = Convert.ToDouble(first["latitude"], Inv), lon = Convert.ToDouble(first["longitude"], Inv);
                        place = first.ContainsKey("name") ? Convert.ToString(first["name"]) : city;
                        string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString(Inv) + "&longitude=" + lon.ToString(Inv) +
                            "&current=temperature_2m,weather_code,is_day,apparent_temperature,relative_humidity_2m,wind_speed_10m&hourly=temperature_2m,weather_code,is_day&forecast_hours=19" +
                            "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=7";
                        var fc = Js.DeserializeObject(wc.DownloadString(url)) as Dictionary<string, object>;
                        var cur = fc["current"] as Dictionary<string, object>;
                        temp = Convert.ToDouble(cur["temperature_2m"], Inv);
                        code = Convert.ToInt32(cur["weather_code"], Inv);
                        day = Convert.ToInt32(cur["is_day"], Inv) == 1;
                        feels = Num(cur, "apparent_temperature"); humidity = Num(cur, "relative_humidity_2m"); wind = Num(cur, "wind_speed_10m");
                        var hs = fc["hourly"] as Dictionary<string, object>;
                        var ht = hs["time"] as object[]; var hc = hs["temperature_2m"] as object[]; var hw = hs["weather_code"] as object[]; var hd = hs["is_day"] as object[];
                        for (int i = 0; i < ht.Length && hourly.Count < 6; i += 3)
                            hourly.Add(new[] { (double)DateTime.Parse((string)ht[i], Inv).Hour, Convert.ToDouble(hc[i], Inv), Convert.ToDouble(hw[i], Inv), Convert.ToDouble(hd[i], Inv) });
                        var d = fc["daily"] as Dictionary<string, object>;
                        var codes = d["weather_code"] as object[];
                        var max = d["temperature_2m_max"] as object[];
                        var min = d["temperature_2m_min"] as object[];
                        var rain = d["precipitation_probability_max"] as object[];
                        for (int i = 0; codes != null && i < codes.Length; i++)
                            daily.Add(new[] { Convert.ToDouble(codes[i], Inv), Convert.ToDouble(max[i], Inv), Convert.ToDouble(min[i], Inv), rain != null && rain[i] != null ? Convert.ToDouble(rain[i], Inv) : 0 });
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                App.UI(delegate
                {
                    busy = false;
                    forCity = city;
                    Fetched = DateTime.Now;
                    Error = err;
                    if (err == null)
                    {
                        Temp = temp; Code = code; Day = day; Place = place;
                        Feels = feels; Humidity = humidity; Wind = wind;
                        Daily.Clear(); Daily.AddRange(daily);
                        Hourly.Clear(); Hourly.AddRange(hourly);
                    }
                    else Log.Write("clima: " + err);
                    var h = Updated; if (h != null) h();
                });
            });
        }

        static double Num(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToDouble(v, Inv) : double.NaN; }

        public static string Text(int c)
        {
            if (c == 0) return "Céu limpo";
            if (c == 1) return "Quase limpo";
            if (c == 2) return "Algumas nuvens";
            if (c == 3) return "Nublado";
            if (c == 45 || c == 48) return "Neblina";
            if (c >= 51 && c <= 57) return "Garoa";
            if (c == 61 || c == 80) return "Chuva fraca";
            if (c == 65 || c == 82) return "Chuva forte";
            if ((c >= 61 && c <= 67) || c == 81) return "Chuva";
            if ((c >= 71 && c <= 77) || c == 85 || c == 86) return "Neve";
            if (c >= 95) return "Trovoadas";
            return "Tempo";
        }

        public static string Glyph(int c, bool day)
        {
            if (c <= 1) return day ? "\uE706" : "\uE708";
            return "\uE753";
        }
    }

    public class WeatherWidget : DockWidget
    {
        readonly TextBlock glyph, temp, line1, line2;
        public WeatherWidget(double h) : base("weather", h * 2.9, h)
        {
            var g = new Grid { Margin = new Thickness(h * 0.2, 0, h * 0.2, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            glyph = Ui.Glyph("\uE753", h * 0.22, Theme.AccentLightBrush);
            temp = Ui.Display("", h * 0.4, Theme.TextBrush, FontWeights.SemiBold);
            var left = Ui.Row(Ui.VCenter(glyph), Ui.M(Ui.VCenter(temp), h * 0.08, 0, 0, 0));
            left.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(left);
            line1 = Ui.Text("", h * 0.17, Theme.TextBrush, FontWeights.SemiBold);
            line2 = Ui.Text("", h * 0.16, Theme.SubBrush, FontWeights.Medium);
            var right = Ui.Col(line1, line2);
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(h * 0.14, 0, 0, 0);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            Child = g;
            Loaded += delegate { Weather.Updated -= Draw; Weather.Updated += Draw; Draw(); };
            Unloaded += delegate { Weather.Updated -= Draw; };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Weather.Refresh(false);
                ShowPopup(new WeatherPanel(), WeatherPanel.W, WeatherPanel.H);
            };
            Draw();
            Weather.Refresh(false);
        }

        public override void Tick() { Weather.Refresh(false); }
        protected override string MiniGlyph { get { return glyph.Text; } }
        protected override string MiniText { get { return temp.Text; } }

        void Draw()
        {
            if (!Weather.Configured) { glyph.Text = "\uE753"; temp.Text = ""; line1.Text = "Clima"; line2.Text = "defina a cidade"; return; }
            if (double.IsNaN(Weather.Temp)) { temp.Text = "--"; line1.Text = Weather.Error != null ? "Sem conexão" : "Carregando"; line2.Text = Config.S.WeatherCity; return; }
            glyph.Text = Weather.Glyph(Weather.Code, Weather.Day);
            temp.Text = Math.Round(Weather.Temp).ToString("0", Br) + "°";
            line1.Text = Weather.Text(Weather.Code);
            line2.Text = Weather.Place ?? Config.S.WeatherCity;
        }
    }

    // painel do Clima: agora, proximas horas, a semana e a cidade
    class WeatherPanel : Grid
    {
        public const double W = 340, H = 470;
        static readonly CultureInfo Br = new CultureInfo("pt-BR");
        bool editing;

        public WeatherPanel()
        {
            editing = !Weather.Configured;
            Action refresh = delegate { if (!editing) Draw(); };
            Loaded += delegate { Weather.Updated += refresh; Popups.Form = editing; };
            Unloaded += delegate { Weather.Updated -= refresh; };
            Draw();
        }

        void Draw()
        {
            Popups.Form = editing && IsLoaded;
            Children.Clear();
            Children.Add(editing ? City() : Forecast());
        }

        static string Deg(double v) { return double.IsNaN(v) ? "--" : Math.Round(v).ToString("0", Br) + "°"; }

        UIElement City()
        {
            var root = WPop.Root();
            root.Children.Add(Ui.Display("Clima", 16, Theme.TextBrush, FontWeights.SemiBold));
            root.Children.Add(Ui.M(Ui.Text("De qual cidade?", 13, Theme.SubBrush, FontWeights.Medium), 0, 6, 0, 12));
            TextBox box = null;
            Action save = delegate
            {
                string c = box.Text.Trim();
                if (c.Length == 0) return;
                Config.S.WeatherCity = c; Config.Save();
                Weather.Temp = double.NaN; Weather.Error = null; Weather.Place = null; Weather.Daily.Clear(); Weather.Hourly.Clear();
                Weather.Refresh(true);
                editing = false; Draw();
            };
            root.Children.Add(GlassPopup.Field(Config.S.WeatherCity ?? "", "ex.: São Paulo", delegate { save(); }, out box));
            var bs = new List<Border> { WPop.Btn("Salvar", true, delegate { save(); }) };
            if (Weather.Configured) bs.Add(WPop.Btn("Voltar", false, delegate { editing = false; Draw(); }));
            root.Children.Add(WPop.Buttons(bs.ToArray()));
            return root;
        }

        UIElement Forecast()
        {
            var root = WPop.Root();
            root.Children.Add(WPop.Caps(Weather.Place ?? Config.S.WeatherCity));
            if (double.IsNaN(Weather.Temp))
            {
                var t = Ui.Text(Weather.Error == null ? "Buscando a previsão…" : Weather.Error.StartsWith("cidade") ? "Não achei essa cidade. Confira o nome." : "Sem conexão com a previsão do tempo.", 13, Theme.SubBrush, FontWeights.Medium);
                t.TextWrapping = TextWrapping.Wrap;
                root.Children.Add(t);
            }
            else
            {
                var side = Ui.Col(Ui.Text(Weather.Text(Weather.Code), 14, Theme.TextBrush, FontWeights.SemiBold),
                    Ui.M(Ui.Text("Sensação " + Deg(Weather.Feels) + "  ·  Umidade " + Math.Round(Weather.Humidity) + "%", 11.5, Theme.SubBrush, FontWeights.Medium), 0, 3, 0, 0),
                    Ui.Text("Vento " + Math.Round(Weather.Wind) + " km/h", 11.5, Theme.SubBrush, FontWeights.Medium));
                side.VerticalAlignment = VerticalAlignment.Center;
                root.Children.Add(Ui.Row(Ui.Display(Deg(Weather.Temp), 46, Theme.TextBrush, FontWeights.SemiBold), Ui.M(side, 14, 0, 0, 0)));

                var hours = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 6) };
                for (int i = 0; i < Weather.Hourly.Count; i++)
                {
                    var h = Weather.Hourly[i];
                    var col = Ui.Col(Ui.Text(i == 0 ? "agora" : h[0].ToString("0") + "h", 11, Theme.WeakBrush, FontWeights.SemiBold),
                        Ui.M(Ui.Glyph(Weather.Glyph((int)h[2], h[3] > 0), 15, Theme.AccentLightBrush), 0, 6, 0, 6), Ui.Text(Deg(h[1]), 12.5, Theme.TextBrush, FontWeights.SemiBold));
                    foreach (FrameworkElement e in col.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
                    hours.Children.Add(col);
                }
                root.Children.Add(new Border { Height = 1, Background = Theme.B(0xFFFFFF, 20), Margin = new Thickness(0, 10, 0, 0) });
                root.Children.Add(hours);
                root.Children.Add(new Border { Height = 1, Background = Theme.B(0xFFFFFF, 20), Margin = new Thickness(0, 0, 0, 6) });
                for (int i = 0; i < Weather.Daily.Count; i++)
                {
                    var d = Weather.Daily[i];
                    string name = i == 0 ? "Hoje" : DateTime.Today.AddDays(i).ToString("dddd", Br).Replace("-feira", "");
                    var g = new Grid { Height = 28 };
                    foreach (double cw in new[] { 74.0, 28, 0, 46, 72 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = cw > 0 ? new GridLength(cw) : new GridLength(1, GridUnitType.Star) });
                    var cells = new[]
                    {
                        Ui.Text(char.ToUpper(name[0], Br) + name.Substring(1), 12.5, Theme.TextBrush, FontWeights.SemiBold), Ui.Glyph(Weather.Glyph((int)d[0], true), 13, Theme.AccentLightBrush),
                        Ui.Text(Weather.Text((int)d[0]), 12, Theme.SubBrush, FontWeights.Medium), Ui.Text(d[3] >= 10 ? Math.Round(d[3]) + "%" : "", 11.5, Theme.B(0x6CC4FF, 255), FontWeights.SemiBold),
                        Ui.Text(Deg(d[1]) + " / " + Deg(d[2]), 12.5, Theme.TextBrush, FontWeights.SemiBold)
                    };
                    cells[4].HorizontalAlignment = HorizontalAlignment.Right;
                    for (int k = 0; k < cells.Length; k++) { cells[k].VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(cells[k], k); g.Children.Add(cells[k]); }
                    root.Children.Add(g);
                }
            }
            root.Children.Add(WPop.Buttons(WPop.Btn("Trocar cidade", false, delegate { editing = true; Draw(); }), WPop.Btn("Atualizar", false, delegate { Weather.Refresh(true); })));
            return root;
        }
    }

    // ------------------------------------------------------------------ Rede (download e upload)
    public class NetWidget : DockWidget
    {
        readonly TextBlock down, up;
        long lastRx = -1, lastTx;
        DateTime lastAt;
        int n;

        public NetWidget(double h) : base("network", h * 2.5, h)
        {
            down = Ui.Text("", h * 0.2, Theme.TextBrush, FontWeights.SemiBold);
            up = Ui.Text("", h * 0.2, Theme.SubBrush, FontWeights.SemiBold);
            var col = Ui.Col(Ui.Row(Ui.VCenter(Ui.Glyph("\uE896", h * 0.17, Theme.AccentLightBrush)), Ui.M(down, h * 0.08, 0, 0, 0)),
                Ui.M(Ui.Row(Ui.VCenter(Ui.Glyph("\uE898", h * 0.17, Theme.WeakBrush)), Ui.M(up, h * 0.08, 0, 0, 0)), 0, h * 0.05, 0, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            col.Margin = new Thickness(h * 0.22, 0, h * 0.18, 0);
            Child = col;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; AppIndex.Open("ms-settings:network-status", null); };
            Tick();
        }

        public override void Tick()
        {
            if (n++ % 2 != 0) return;
            long rx = 0, tx = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (ni.Name.StartsWith("vEthernet", StringComparison.OrdinalIgnoreCase)) continue;
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                }
            }
            catch { return; }
            var now = DateTime.Now;
            if (lastRx >= 0)
            {
                double secs = Math.Max(0.5, (now - lastAt).TotalSeconds);
                down.Text = Speed(Math.Max(0, rx - lastRx) / secs);
                up.Text = Speed(Math.Max(0, tx - lastTx) / secs);
            }
            else { down.Text = "0 KB/s"; up.Text = "0 KB/s"; }
            lastRx = rx; lastTx = tx; lastAt = now;
        }

        protected override string MiniText { get { return down.Text.Replace("/s", ""); } }

        static string Speed(double bps)
        {
            var br = new CultureInfo("pt-BR");
            if (bps >= 1000 * 1000) return (bps / 1000 / 1000).ToString("0.0", br) + " MB/s";
            return Math.Round(bps / 1000).ToString("0", br) + " KB/s";
        }
    }

    // ------------------------------------------------------------------ Disco
    public class DiskWidget : DockWidget
    {
        readonly StackPanel col;
        int n;

        public DiskWidget(double h) : base("disk", h * 2.7, h)
        {
            col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(h * 0.22, 0, h * 0.22, 0) };
            Child = col;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(Details(), 320, Math.Min(380, 110 + Drives().Count * 58)); };
            Draw();
        }

        static List<DriveInfo> Drives()
        {
            try { return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0).ToList(); }
            catch { return new List<DriveInfo>(); }
        }

        public override void Tick() { if (++n % 30 == 0) Draw(); }

        string main = "";
        protected override string MiniText { get { return main; } }

        void Draw()
        {
            col.Children.Clear();
            bool first = true;
            foreach (var d in Drives().Take(2))
            {
                double used = 1 - (double)d.TotalFreeSpace / d.TotalSize;
                if (first) main = Math.Round(used * 100) + "%";
                var t = Ui.Text(d.Name.TrimEnd('\\') + " " + Math.Round(used * 100) + "%", H * 0.18, first ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold);
                if (!first) t.Margin = new Thickness(0, 3, 0, 0);
                col.Children.Add(t);
                col.Children.Add(Bar(used, Width - H * 0.44, H));
                first = false;
            }
        }

        static Border Bar(double f, double w, double h)
        {
            var bar = new Border { Height = h * 0.09, CornerRadius = new CornerRadius(2), Background = f > 0.9 ? Theme.B(0xF0566A, 255) : Theme.AccentLightBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(2, w * f) };
            return new Border { Height = h * 0.09, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 30), Child = bar, Margin = new Thickness(0, 2, 0, 0) };
        }

        static string Gb(long b) { return (b / 1024.0 / 1024 / 1024).ToString(b > 100L * 1024 * 1024 * 1024 ? "0" : "0.0", new CultureInfo("pt-BR")) + " GB"; }

        static FrameworkElement Details()
        {
            var root = WPop.Root();
            root.Children.Add(WPop.Caps("Discos"));
            foreach (var d in Drives())
            {
                string label = "";
                try { label = d.VolumeLabel; } catch { }
                double used = 1 - (double)d.TotalFreeSpace / d.TotalSize;
                root.Children.Add(WPop.Line(d.Name.TrimEnd('\\') + (label.Length > 0 ? "  " + label : ""), Gb(d.TotalFreeSpace) + " livres de " + Gb(d.TotalSize), null));
                root.Children.Add(Ui.M(Bar(used, 280, 40), 2, 0, 2, 6));
            }
            root.Children.Add(WPop.Buttons(WPop.Btn("Abrir Este Computador", false, delegate { GlassPopup.CloseAll(); AppIndex.Open("explorer.exe", "shell:MyComputerFolder"); }),
                WPop.Btn("Limpeza", false, delegate { GlassPopup.CloseAll(); AppIndex.Open("ms-settings:storagesense", null); })));
            return root;
        }
    }

    // ------------------------------------------------------------------ Bateria (só aparece em notebooks)
    public class BatteryWidget : DockWidget
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus { public byte AC, Flag, Percent, Saver; public int LifeTime, FullLifeTime; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);

        readonly TextBlock glyph, pct, sub;

        public BatteryWidget(double h) : base("battery", h * 2.4, h)
        {
            glyph = Ui.Glyph("\uEBA5", h * 0.3, Theme.TextBrush);
            pct = Ui.Display("", h * 0.34, Theme.TextBrush, FontWeights.SemiBold);
            sub = Ui.Text("", h * 0.16, Theme.SubBrush, FontWeights.Medium);
            var col = Ui.Col(pct, sub);
            col.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Row(Ui.VCenter(glyph), Ui.M(col, h * 0.14, 0, 0, 0));
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(h * 0.22, 0, h * 0.18, 0);
            Child = row;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; AppIndex.Open("ms-settings:batterysaver", null); };
            Tick();
        }

        static bool Read(out PowerStatus s) { return GetSystemPowerStatus(out s) && s.Flag != 128 && s.Flag != 255 && s.Percent <= 100; }

        public override bool Wanted { get { PowerStatus s; return Read(out s); } }
        protected override string MiniGlyph { get { return glyph.Text; } }
        protected override string MiniText { get { return pct.Text; } }

        public override void Tick()
        {
            PowerStatus s;
            if (!Read(out s)) { pct.Text = "--"; sub.Text = "sem bateria"; return; }
            bool charging = (s.Flag & 8) != 0;
            int level = Math.Min(10, s.Percent / 10);
            glyph.Text = ((char)((charging ? 0xEBAB : 0xEBA0) + level)).ToString();
            glyph.Foreground = s.Percent <= 15 && !charging ? Theme.B(0xF0566A, 255) : Theme.TextBrush;
            pct.Text = s.Percent + "%";
            if (charging) sub.Text = "carregando";
            else if (s.AC == 1) sub.Text = "na tomada";
            else if (s.LifeTime > 0) sub.Text = (s.LifeTime / 3600) + " h " + (s.LifeTime % 3600 / 60).ToString("00") + " min";
            else sub.Text = "na bateria";
        }
    }

    // ------------------------------------------------------------------ Relógio mundial
    public class WorldClockWidget : DockWidget
    {
        public static readonly string[][] Cities =
        {
            new[] { "São Paulo", "E. South America Standard Time" }, new[] { "Lisboa", "GMT Standard Time" }, new[] { "Berlim", "W. Europe Standard Time" },
            new[] { "Nova York", "Eastern Standard Time" }, new[] { "São Francisco", "Pacific Standard Time" }, new[] { "Cidade do México", "Central Standard Time (Mexico)" },
            new[] { "Buenos Aires", "Argentina Standard Time" }, new[] { "Dubai", "Arabian Standard Time" }, new[] { "Bangalore", "India Standard Time" },
            new[] { "Xangai", "China Standard Time" }, new[] { "Tóquio", "Tokyo Standard Time" }, new[] { "Sydney", "AUS Eastern Standard Time" }
        };

        readonly Grid grid;
        string lastKey;

        public WorldClockWidget(double h) : base("world", h * 3.3, h)
        {
            grid = new Grid { Margin = new Thickness(h * 0.16, 0, h * 0.16, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Child = grid;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(Details(), 340, 404); };
            Tick();
        }

        protected override string MiniText
        {
            get
            {
                var c = Clocks();
                return c.Count == 0 ? "" : TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.Utc, c[0].Value).ToString("H:mm", Br);
            }
        }

        public static List<KeyValuePair<string, TimeZoneInfo>> Clocks()
        {
            var list = new List<KeyValuePair<string, TimeZoneInfo>>();
            foreach (var c in Config.S.WorldClocks ?? new List<string>())
            {
                var parts = c.Split('|');
                if (parts.Length != 2) continue;
                try { list.Add(new KeyValuePair<string, TimeZoneInfo>(parts[0], TimeZoneInfo.FindSystemTimeZoneById(parts[1]))); } catch { }
            }
            return list;
        }

        public override void Tick()
        {
            var cl = Clocks().Take(2).ToList();
            var now = DateTime.UtcNow;
            string key = string.Join(",", cl.Select(c => c.Key + TimeZoneInfo.ConvertTimeFromUtc(now, c.Value).ToString("H:mm")).ToArray());
            if (key == lastKey) return;
            lastKey = key;
            grid.Children.Clear();
            if (cl.Count == 0)
            {
                var t = Ui.Text("Relógio mundial", H * 0.18, Theme.SubBrush, FontWeights.SemiBold);
                t.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumnSpan(t, 2);
                grid.Children.Add(t);
                return;
            }
            for (int i = 0; i < cl.Count; i++)
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(now, cl[i].Value);
                var col = Ui.Col(Ui.Text(cl[i].Key.ToUpperInvariant(), H * 0.13, Theme.WeakBrush, FontWeights.Bold), Ui.Display(local.ToString("H:mm", Br), H * 0.32, Theme.TextBrush, FontWeights.SemiBold));
                col.VerticalAlignment = VerticalAlignment.Center;
                col.Margin = new Thickness(H * 0.06, 0, 0, 0);
                Grid.SetColumn(col, i);
                grid.Children.Add(col);
            }
        }

        FrameworkElement Details()
        {
            var root = WPop.Root();
            root.Children.Add(WPop.Caps("Agora em"));
            var now = DateTime.UtcNow;
            var here = TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.Local);
            foreach (var c in Clocks())
            {
                var t = TimeZoneInfo.ConvertTimeFromUtc(now, c.Value);
                double diff = Math.Round((t - here).TotalHours, 1);
                string d = diff == 0 ? "mesmo horário" : (diff > 0 ? "+" : "") + diff.ToString("0.#", Br) + " h";
                root.Children.Add(WPop.Line(c.Key + "   " + t.ToString("H:mm", Br), d, null));
            }
            root.Children.Add(Ui.M(WPop.Caps("Cidades"), 0, 12, 0, 0));
            var wrap = new WrapPanel();
            var on = Config.S.WorldClocks ?? new List<string>();
            foreach (var c in Cities)
            {
                string entry = c[0] + "|" + c[1];
                bool active = on.Contains(entry);
                var chip = Ui.Button(Ui.M(Ui.Text(c[0], 11.5, active ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold), 9, 3, 9, 4), 9,
                    active ? Theme.AccentBrush : Theme.B(0xFFFFFF, 16), active ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, 34), delegate
                    {
                        if (Config.S.WorldClocks == null) Config.S.WorldClocks = new List<string>();
                        if (!Config.S.WorldClocks.Remove(entry)) Config.S.WorldClocks.Add(entry);
                        Config.Save();
                        lastKey = null;
                        Tick();
                        ShowPopup(Details(), 340, 404);
                    });
                chip.Margin = new Thickness(0, 0, 5, 5);
                wrap.Children.Add(chip);
            }
            root.Children.Add(wrap);
            return root;
        }
    }

    // ------------------------------------------------------------------ Contagem regressiva
    public class CountdownWidget : DockWidget
    {
        readonly TextBlock big, unit, label;
        string lastKey;

        public CountdownWidget(double h) : base("countdown", h * 2.6, h)
        {
            big = Ui.Display("", h * 0.42, Theme.TextBrush, FontWeights.SemiBold);
            unit = Ui.Text("", h * 0.16, Theme.AccentLightBrush, FontWeights.SemiBold);
            label = Ui.Text("", h * 0.16, Theme.SubBrush, FontWeights.Medium);
            var right = Ui.Col(unit, label);
            right.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Row(Ui.VCenter(big), Ui.M(right, h * 0.12, 0, 0, 0));
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(h * 0.22, 0, h * 0.18, 0);
            Child = row;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(Details(), 300, 190); };
            Tick();
        }

        protected override string MiniText { get { string b, u; Parts(out b, out u); return b == "--" ? "" : u == "chegou" ? u : b + " " + u; } }

        public static bool Target(out DateTime when)
        {
            when = DateTime.MinValue;
            string s = (Config.S.CountdownDate ?? "").Trim();
            if (s.Length == 0) return false;
            var br = new CultureInfo("pt-BR");
            string[] fmts = { "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "dd/MM/yyyy HH:mm", "dd/MM/yyyy", "d/M/yyyy", "d/M/yyyy H:mm", "dd/MM HH:mm", "dd/MM" };
            if (DateTime.TryParseExact(s, fmts, br, DateTimeStyles.AllowWhiteSpaces, out when))
            {
                if (!s.Contains("/20") && !s.Contains("-") && when < DateTime.Now) when = when.AddYears(1);
                return true;
            }
            return DateTime.TryParse(s, br, DateTimeStyles.AllowWhiteSpaces, out when);
        }

        public static void Parts(out string big, out string unit)
        {
            DateTime when;
            if (!Target(out when)) { big = "--"; unit = "defina"; return; }
            var left = when - DateTime.Now;
            if (left.TotalSeconds <= 0) { big = "0"; unit = "chegou"; return; }
            if (left.TotalDays >= 2) { big = Math.Floor(left.TotalDays).ToString("0"); unit = "dias"; return; }
            if (left.TotalHours >= 1) { big = Math.Floor(left.TotalHours).ToString("0"); unit = Math.Floor(left.TotalHours) == 1 ? "hora" : "horas"; return; }
            big = Math.Max(1, Math.Ceiling(left.TotalMinutes)).ToString("0"); unit = "min";
        }

        public override void Tick()
        {
            string b, u;
            Parts(out b, out u);
            string l = string.IsNullOrWhiteSpace(Config.S.CountdownLabel) ? (u == "defina" ? "a data em Ajustes" : "até a data") : Config.S.CountdownLabel.Trim();
            string key = b + u + l;
            if (key == lastKey) return;
            lastKey = key;
            big.Text = b; unit.Text = u; label.Text = l;
        }

        static FrameworkElement Details()
        {
            var root = WPop.Root();
            root.Children.Add(WPop.Caps(string.IsNullOrWhiteSpace(Config.S.CountdownLabel) ? "Contagem regressiva" : Config.S.CountdownLabel));
            DateTime when;
            if (Target(out when))
            {
                var br = new CultureInfo("pt-BR");
                root.Children.Add(Ui.Text(when.ToString("dddd, d 'de' MMMM 'de' yyyy", br), 14, Theme.TextBrush, FontWeights.SemiBold));
                var left = when - DateTime.Now;
                root.Children.Add(Ui.M(Ui.Text(left.TotalSeconds <= 0 ? "Já chegou" : "Faltam " + (int)left.TotalDays + " d " + left.Hours + " h " + left.Minutes + " min", 12.5, Theme.SubBrush, FontWeights.Medium), 0, 4, 0, 0));
            }
            else root.Children.Add(Ui.Text("Escolha um nome e uma data em Ajustes.", 13, Theme.SubBrush, FontWeights.Medium));
            root.Children.Add(WPop.Buttons(WPop.Btn("Ajustar", true, WPop.Settings)));
            return root;
        }
    }

    // ------------------------------------------------------------------ Git do projeto atual
    public static class GitStatus
    {
        public static string Repo, Branch, Track;
        public static readonly List<string> Files = new List<string>();
        public static DateTime At = DateTime.MinValue;
        public static event Action Updated;
        static bool busy;

        public static string RepoRoot(string dir)
        {
            try
            {
                var d = new DirectoryInfo(dir);
                while (d != null)
                {
                    string g = Path.Combine(d.FullName, ".git");
                    if (Directory.Exists(g) || File.Exists(g)) return d.FullName;
                    d = d.Parent;
                }
            }
            catch { }
            return null;
        }

        public static string Dir
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Config.S.GitRepo) && Directory.Exists(Config.S.GitRepo)) return RepoRoot(Config.S.GitRepo);
                try { return RepoRoot(Agents.LastProjectPath()); } catch { return null; }
            }
        }

        static string GitExe()
        {
            string g = AiTools.FindCached("git");
            if (g != null) return g;
            string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe");
            return File.Exists(pf) ? pf : null;
        }

        public static void Refresh(bool force)
        {
            if (App.RenderOnly) return;
            if (busy || (!force && (DateTime.Now - At).TotalSeconds < 30)) return;
            string dir = Dir, git = GitExe();
            At = DateTime.Now;
            if (dir == null || git == null)
            {
                bool changed = Repo != null;
                Repo = null; Branch = null; Track = null; Files.Clear();
                if (changed) { var h = Updated; if (h != null) h(); }
                return;
            }
            busy = true;
            Task.Factory.StartNew(delegate
            {
                string branch = null, track = null;
                var files = new List<string>();
                try
                {
                    var psi = new ProcessStartInfo(git, "-C \"" + dir + "\" status --porcelain=v1 -b")
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        StandardOutputEncoding = new UTF8Encoding(false)
                    };
                    psi.EnvironmentVariables["GIT_OPTIONAL_LOCKS"] = "0";
                    using (var p = Process.Start(psi))
                    {
                        string all = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(5000);
                        foreach (var line in all.Split('\n'))
                        {
                            string l = line.TrimEnd('\r');
                            if (l.StartsWith("## "))
                            {
                                string b = l.Substring(3);
                                int br = b.IndexOf('[');
                                if (br >= 0) { track = b.Substring(br + 1).TrimEnd(']').Replace("ahead", "à frente").Replace("behind", "atrás"); b = b.Substring(0, br).Trim(); }
                                int dots = b.IndexOf("...");
                                branch = dots >= 0 ? b.Substring(0, dots) : b.Replace("No commits yet on ", "");
                            }
                            else if (l.Length > 3) files.Add(l);
                        }
                    }
                }
                catch (Exception ex) { Log.Write("git widget: " + ex.Message); }
                App.UI(delegate
                {
                    busy = false;
                    Repo = dir; Branch = branch; Track = track;
                    Files.Clear(); Files.AddRange(files);
                    var h = Updated; if (h != null) h();
                });
            });
        }
    }

    public class GitWidget : DockWidget
    {
        readonly TextBlock name, line;
        public GitWidget(double h) : base("git", h * 3.0, h)
        {
            name = Ui.Text("", h * 0.18, Theme.TextBrush, FontWeights.SemiBold);
            line = Ui.Text("", h * 0.16, Theme.SubBrush, FontWeights.Medium);
            var col = Ui.Col(name, Ui.M(line, 0, 1, 0, 0));
            col.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Row(Ui.VCenter(Ui.Glyph("\uE943", h * 0.24, Theme.AccentLightBrush)), Ui.M(col, h * 0.14, 0, 0, 0));
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(h * 0.22, 0, h * 0.16, 0);
            Child = row;
            GitStatus.Updated += Draw;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ShowPopup(Details(), 380, Math.Min(440, 200 + Math.Min(8, GitStatus.Files.Count) * 22)); };
            Draw();
            GitStatus.Refresh(true);
        }

        public override void Tick() { GitStatus.Refresh(false); }
        protected override string MiniText { get { return GitStatus.Repo != null && GitStatus.Files.Count > 0 ? GitStatus.Files.Count.ToString() : ""; } }

        void Draw()
        {
            if (GitStatus.Repo == null) { name.Text = "Git"; line.Text = "nenhum repositório"; return; }
            name.Text = Path.GetFileName(GitStatus.Repo.TrimEnd('\\')) + (GitStatus.Branch != null ? " · " + GitStatus.Branch : "");
            int n = GitStatus.Files.Count;
            line.Text = n == 0 ? "tudo commitado" : n == 1 ? "1 alteração" : n + " alterações";
            line.Foreground = n == 0 ? Theme.SubBrush : Theme.AccentLightBrush;
        }

        static FrameworkElement Details()
        {
            var root = WPop.Root();
            if (GitStatus.Repo == null)
            {
                root.Children.Add(WPop.Caps("Git"));
                root.Children.Add(Ui.Text("Nenhum repositório no projeto recente. Escolha um abaixo.", 13, Theme.SubBrush, FontWeights.Medium));
            }
            else
            {
                string dir = GitStatus.Repo;
                root.Children.Add(WPop.Caps(Path.GetFileName(dir.TrimEnd('\\'))));
                root.Children.Add(WPop.Line("Branch " + (GitStatus.Branch ?? "?"), GitStatus.Track ?? "em dia", null));
                var mono = new FontFamily("Cascadia Mono, Consolas");
                foreach (var f in GitStatus.Files.Take(8))
                {
                    var t = Ui.Text(f, 11.5, Theme.SubBrush, FontWeights.Normal);
                    t.FontFamily = mono;
                    t.Margin = new Thickness(2, 2, 2, 2);
                    root.Children.Add(t);
                }
                if (GitStatus.Files.Count > 8) root.Children.Add(Ui.M(Ui.Text("e mais " + (GitStatus.Files.Count - 8), 11.5, Theme.WeakBrush, FontWeights.Medium), 2, 2, 0, 0));
                root.Children.Add(WPop.Buttons(WPop.Btn("Terminal", true, delegate { GlassPopup.CloseAll(); AppIndex.Terminal(dir, null); }),
                    WPop.Btn("Pasta", false, delegate { GlassPopup.CloseAll(); AppIndex.Open("explorer.exe", "\"" + dir + "\""); })));
            }
            var repos = AppIndex.Projects.Where(p => GitStatus.RepoRoot(p.Path) != null).OrderByDescending(p => p.Modified).Take(6).ToList();
            if (repos.Count > 0)
            {
                root.Children.Add(Ui.M(WPop.Caps("Acompanhar"), 0, 12, 0, 0));
                var wrap = new WrapPanel();
                foreach (var r in repos)
                {
                    string path = r.Path;
                    bool on = GitStatus.Repo != null && string.Equals(GitStatus.RepoRoot(path), GitStatus.Repo, StringComparison.OrdinalIgnoreCase);
                    var chip = Ui.Button(Ui.M(Ui.Text(r.Name, 11.5, on ? Theme.TextBrush : Theme.SubBrush, FontWeights.SemiBold), 9, 3, 9, 4), 9,
                        on ? Theme.AccentBrush : Theme.B(0xFFFFFF, 16), on ? Theme.AccentLightBrush : Theme.B(0xFFFFFF, 34),
                        delegate { Config.S.GitRepo = path; Config.Save(); GlassPopup.CloseAll(); GitStatus.Refresh(true); });
                    chip.Margin = new Thickness(0, 0, 5, 5);
                    wrap.Children.Add(chip);
                }
                root.Children.Add(wrap);
            }
            return root;
        }
    }
}
