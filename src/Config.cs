using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace Prisma
{
    public class PinItem
    {
        public string Name { get; set; }
        public string Target { get; set; }   // caminho (exe/lnk/pasta) ou "shell:AppsFolder\<id>"
        public string Exe { get; set; }      // exe resolvido, para casar com janelas abertas
        public string Aumid { get; set; }
    }

    public class Reminder
    {
        public string Label { get; set; }
        public string Emoji { get; set; }
        public int Minutes { get; set; }
        public bool Enabled { get; set; }
    }

    public class Settings
    {
        public const int CurrentVersion = 4;
        public List<PinItem> Pins { get; set; }
        public List<string> Widgets { get; set; }
        public List<Reminder> Reminders { get; set; }
        public List<string> ProjectRoots { get; set; }
        public Dictionary<string, int> Launches { get; set; }
        public List<string> AutoPinSeen { get; set; }
        public int IconSize { get; set; }
        public bool Magnify { get; set; }
        public bool AutoHide { get; set; }
        public bool AutoUpdate { get; set; }   // procura versao nova no GitHub e atualiza sozinho
        public bool ReserveDockSpace { get; set; }   // janelas maximizadas param acima do Dock (padrao: ligado)
        public int SettingsVersion { get; set; }     // migracoes de padroes antigos
        public bool Island { get; set; }
        public bool WinKeySearch { get; set; }
        public bool ShowRunning { get; set; }
        public bool HideTaskbar { get; set; }
        public bool FirstRunDone { get; set; }
        public string GitHubUser { get; set; }
        public string Notes { get; set; }
        public int TimerMinutes { get; set; }
        public string WallpaperKind { get; set; }   // system, image, video, live
        public string Wallpaper { get; set; }
        public bool Greeting { get; set; }
        public bool AgentHooks { get; set; }
        public string Assistant { get; set; }       // claude, chatgpt
        public string DisplayName { get; set; }
        public bool PrismaNotify { get; set; }
        public List<string> MutedBanners { get; set; }
        public bool AltTab { get; set; }
        public bool ClipHistory { get; set; }
        public List<string> Snippets { get; set; }
        public bool UiSounds { get; set; }
        public bool GameHud { get; set; }
        public bool CommandNotify { get; set; }
        public string AskModel { get; set; }       // "" (padrao do Claude Code) ou "haiku" (rapido)
        public bool GamesInDock { get; set; }
        public string Mode { get; set; }           // "", dev, game
        public string PrevWallKind { get; set; }
        public string PrevWall { get; set; }
        public string AccentColor { get; set; }    // hex RRGGBB da cor de destaque
        public string OllamaModel { get; set; }    // modelo local quando o assistente e o Ollama
        public bool HomeFull { get; set; }         // Home cobre a tela inteira
        public bool HomeStats { get; set; }        // coluna de numeros na Home
        public List<string> HomeWidgets { get; set; }
        public string WeatherCity { get; set; }
        public double WeatherLat { get; set; }
        public double WeatherLon { get; set; }
        public List<string> WorldClocks { get; set; }  // "Rótulo|TimeZoneId"
        public string CountdownLabel { get; set; }
        public string CountdownDate { get; set; }  // yyyy-MM-dd HH:mm
        public string GitRepo { get; set; }        // pasta do projeto do widget Git
        public bool ControlCenter { get; set; }    // Central de controle (Win+A)
        public bool SnapZones { get; set; }        // layouts ao arrastar a janela para o topo
        public bool PinTop { get; set; }           // Win+Ctrl+T fixa a janela no topo
        public bool DoNotDisturb { get; set; }     // silencia avisos e sons do Prisma
        public bool NightLight { get; set; }       // luz noturna (rampa de gama do Prisma)
        public int NightLightLevel { get; set; }   // 0..100, intensidade do tom quente
        public bool NightLightAuto { get; set; }   // liga sozinha das 19h as 7h
        public string IslandStyle { get; set; }    // notch, pill, glass, neon, minimal, tint (IslandStyles.cs)
        public string IslandSize { get; set; }     // compact, normal, large
        public bool IslandHover { get; set; }
        public string IslandPos { get; set; }      // "" = centro do topo; "cx,top" em pixels depois de arrastar      // abre ao passar o mouse (desligado: so ao clicar)
        public string IslandToastTime { get; set; } // short, normal, long
        public List<string> IslandOff { get; set; } // atividades ao vivo desligadas (volume, battery, audio, caps...)
        public string DockStyle { get; set; }      // glass, compact, floating, solid, light, accent
        public string DockIndicator { get; set; }  // dot, bar, none (app aberto)
        public string DockCorners { get; set; }    // "" (o estilo decide), pill, soft, square
        public string DockMonitors { get; set; }   // all (um Dock por monitor), primary, mouse (segue o mouse)
        public bool RecordSound { get; set; }      // gravacao de tela com o som do PC
        public List<Alarm> Alarms { get; set; }
        public List<string> Agendas { get; set; }  // enderecos iCal, cifrados com a conta do Windows (Agenda.cs)
        public Dictionary<string, string> DockPlaces { get; set; } // por monitor: bottom (padrao), left, right, off

        public Settings()
        {
            Pins = new List<PinItem>();
            Widgets = new List<string> { "clock", "week", "reminder", "agents", "media", "volume", "weather" };
            Reminders = new List<Reminder>
            {
                new Reminder { Label = "Beber água", Emoji = "💧", Minutes = 30, Enabled = true },
                new Reminder { Label = "Descansar a vista", Emoji = "👀", Minutes = 20, Enabled = false },
                new Reminder { Label = "Alongar", Emoji = "🧘", Minutes = 60, Enabled = false }
            };
            ProjectRoots = new List<string>();
            Launches = new Dictionary<string, int>();
            AutoPinSeen = new List<string>();
            IconSize = 52;
            Magnify = true;
            AutoUpdate = true;
            AutoHide = true;   // escondido por padrao: aparece ao passar o mouse embaixo
            ReserveDockSpace = true;
            SettingsVersion = CurrentVersion;
            Island = true;
            WinKeySearch = true;
            ShowRunning = true;
            HideTaskbar = true;
            TimerMinutes = 25;
            WallpaperKind = "system";
            Greeting = true;
            AgentHooks = true;
            Assistant = "claude";
            Notes = "";
            PrismaNotify = true;
            MutedBanners = new List<string>();
            AltTab = true;
            ClipHistory = true;
            Snippets = new List<string>();
            UiSounds = true;
            GameHud = true;
            CommandNotify = true;
            AskModel = "";
            GamesInDock = true;
            Mode = "";
            AccentColor = "7C4DFF";
            OllamaModel = "llama3.2";
            HomeFull = true;
            HomeStats = true;
            HomeWidgets = new List<string> { "weather", "agents", "system", "media" };
            WeatherCity = "";
            WorldClocks = new List<string> { "Lisboa|GMT Standard Time", "Nova York|Eastern Standard Time", "Tóquio|Tokyo Standard Time" };
            CountdownLabel = "";
            CountdownDate = "";
            GitRepo = "";
            ControlCenter = true;
            SnapZones = true;
            PinTop = true;
            DoNotDisturb = false;
            NightLight = false;
            NightLightLevel = 45;
            NightLightAuto = false;
            IslandStyle = "notch";
            IslandSize = "normal";
            IslandHover = true;
            IslandToastTime = "normal";
            IslandOff = new List<string>();
            DockStyle = "glass";
            DockIndicator = "dot";
            DockCorners = "";
            DockMonitors = "all";
            DockPlaces = new Dictionary<string, string>();
            RecordSound = true;
            Alarms = new List<Alarm>();
            Agendas = new List<string>();
        }
    }

    public static class Config
    {
        public static Settings S = new Settings();
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Brand.Data);
        static string FilePath { get { return Path.Combine(Dir, "shell.json"); } }
        public static event Action Changed;

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var js = new JavaScriptSerializer();
                    string raw = File.ReadAllText(FilePath);
                    var s = js.Deserialize<Settings>(raw);
                    if (s != null)
                    {
                        // arquivo antigo (sem versao): antes o Dock flutuava sobre as janelas e cobria o fim dos apps maximizados
                        if (!raw.Contains("\"SettingsVersion\"")) s.SettingsVersion = 1;
                        if (s.SettingsVersion < Settings.CurrentVersion)
                        {
                            if (s.SettingsVersion < 2) s.ReserveDockSpace = true;
                            // v3: mixer de volume no Dock, logo depois de "Tocando agora"
                            if (s.SettingsVersion < 3 && s.Widgets != null && !s.Widgets.Contains("volume"))
                            {
                                int at = s.Widgets.IndexOf("media");
                                s.Widgets.Insert(at >= 0 ? at + 1 : s.Widgets.Count, "volume");
                            }
                            // v4: Dock escondido por padrao (sobe por cima das janelas ao passar o mouse)
                            if (s.SettingsVersion < 4) s.AutoHide = true;
                            s.SettingsVersion = Settings.CurrentVersion;
                            Save(s);
                        }
                        if (s.Pins == null) s.Pins = new List<PinItem>();
                        if (s.Widgets == null) s.Widgets = new Settings().Widgets;
                        if (s.Reminders == null || s.Reminders.Count == 0) s.Reminders = new Settings().Reminders;
                        if (s.ProjectRoots == null) s.ProjectRoots = new List<string>();
                        if (s.Launches == null) s.Launches = new Dictionary<string, int>();
                        if (s.AutoPinSeen == null) s.AutoPinSeen = new List<string>();
                        if (s.MutedBanners == null) s.MutedBanners = new List<string>();
                        if (s.Snippets == null) s.Snippets = new List<string>();
                        if (s.DockPlaces == null) s.DockPlaces = new Dictionary<string, string>();
                        if (s.Alarms == null) s.Alarms = new List<Alarm>();
                        if (s.Agendas == null) s.Agendas = new List<string>();
                        if (s.IslandOff == null) s.IslandOff = new List<string>();
                        if (s.HomeWidgets == null) s.HomeWidgets = new Settings().HomeWidgets;
                        if (s.WorldClocks == null) s.WorldClocks = new Settings().WorldClocks;
                        if (string.IsNullOrEmpty(s.OllamaModel)) s.OllamaModel = "llama3.2";
                        if (s.IconSize < 36 || s.IconSize > 72) s.IconSize = 52;
                        S = s;
                    }
                }
            }
            catch (Exception ex) { Log.Write("config load: " + ex.Message); }
        }

        public static void Save() { if (App.RenderOnly) return; Save(S); }  // --render-ui nunca grava (usa ajustes de exemplo)

        static void Save(Settings s)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var js = new JavaScriptSerializer();
                File.WriteAllText(FilePath + ".tmp", js.Serialize(s));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(FilePath + ".tmp", FilePath);
            }
            catch (Exception ex) { Log.Write("config save: " + ex.Message); }
        }

        public static void Touch()
        {
            Save();
            var h = Changed;
            if (h != null) h();
        }

        public static void CountLaunch(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            key = key.ToLowerInvariant();
            int n;
            S.Launches.TryGetValue(key, out n);
            S.Launches[key] = n + 1;
            Save();
        }

        public static int Launches(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            int n;
            S.Launches.TryGetValue(key.ToLowerInvariant(), out n);
            return n;
        }
    }

    public static class Log
    {
        static readonly object gate = new object();
        public static void Write(string s)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Config.Dir);
                    string p = Path.Combine(Config.Dir, "shell.log");
                    if (File.Exists(p) && new FileInfo(p).Length > 512 * 1024) File.Delete(p);
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
