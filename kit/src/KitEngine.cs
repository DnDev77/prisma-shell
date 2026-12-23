using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Prisma
{
    public static class Log
    {
        static readonly object gate = new object();
        public static string FilePath;
        public static void Write(string s)
        {
            try { lock (gate) { if (FilePath != null) File.AppendAllText(FilePath, DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine); } }
            catch { }
        }
    }

    public static class Native
    {
        public const uint SPI_GETDESKWALLPAPER = 0x0073;
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
        public static extern bool SystemParametersInfoStr(uint action, uint param, StringBuilder sb, uint ini);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SystemParametersInfoW")]
        public static extern bool SystemParametersInfoSet(uint action, uint param, string value, uint ini);
    }

    // Cada mudanca guarda o estado anterior: o desinstalador volta exatamente ao que era.
    public class JournalEntry
    {
        public string Type;                  // reg, task, power, file, dir
        public string Hive, Key, Name, Kind, Old;
        public bool Existed, Enabled;
    }

    public class Journal
    {
        public List<JournalEntry> Entries = new List<JournalEntry>();

        public bool Has(string type, string hive, string key, string name)
        {
            return Entries.Any(e => e.Type == type && string.Equals(e.Hive, hive, StringComparison.OrdinalIgnoreCase) && string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase) && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public static Journal Load(string path)
        {
            try { if (File.Exists(path)) return new JavaScriptSerializer().Deserialize<Journal>(File.ReadAllText(path)) ?? new Journal(); }
            catch (Exception ex) { Log.Write("diario " + path + ": " + ex.Message); }
            return new Journal();
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
        }
    }

    public static class Kit
    {
        public const string Version = Brand.Version;
        public const string Publisher = "DnDev77";
        public const string RepoUrl = "https://github.com/DnDev77/prisma-shell";
        public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PrismaShell";
        public static readonly string[] Groups = { "visual", "dev", "games", "privacy", "debloat" };

        public static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Prisma Shell");
        public static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Prisma Shell");
        public static readonly string WorkDir = Path.Combine(Path.GetTempPath(), "PrismaShell-Setup");
        public static string ShellExe { get { return Path.Combine(InstallDir, @"Shell\PrismaShell.exe"); } }
        public static string SetupCopy { get { return Path.Combine(InstallDir, "Prisma Shell Setup.exe"); } }
        public static string MachineJournal { get { return Path.Combine(InstallDir, "journal-machine.json"); } }
        public static string UserJournal { get { return Path.Combine(UserDir, "journal-user.json"); } }
        public static string Wallpaper { get { return Path.Combine(InstallDir, @"Wallpapers\prisma-dark.jpg"); } }
        public static string LockImage { get { return Path.Combine(InstallDir, @"Wallpapers\prisma-lock.jpg"); } }

        public static bool DryRun;
        public static readonly List<string> Plan = new List<string>();

        public static bool Installed { get { return File.Exists(ShellExe); } }

        public static bool Elevated()
        {
            using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        // ------------------------------------------------------------ requisitos
        public static int Build()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) return int.Parse((k.GetValue("CurrentBuild") ?? "0").ToString()); }
            catch { return 0; }
        }

        public static bool NetOk()
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full")) return k != null && Convert.ToInt32(k.GetValue("Release") ?? 0) >= 528040; }
            catch { return false; }
        }

        // null = pode instalar; texto = motivo do bloqueio
        public static string Blocker()
        {
            if (!Environment.Is64BitOperatingSystem) return "Precisa do Windows de 64 bits.";
            int b = Build();
            if (b > 0 && b < 17763) return "Precisa do Windows 10 versão 1809 ou mais novo.";
            if (!NetOk()) return "Precisa do .NET Framework 4.8 (vem no Windows Update).";
            return null;
        }

        public static string OsNote()
        {
            return Build() >= 22000 ? "Feito para o Windows 10. No Windows 11 funciona, mas ainda é experimental." : null;
        }

        // ------------------------------------------------------------ registro
        static RegistryKey Base(string hive)
        {
            return RegistryKey.OpenBaseKey(hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
        }

        static string Encode(object v, RegistryValueKind k)
        {
            if (v == null) return null;
            switch (k)
            {
                case RegistryValueKind.Binary: return Convert.ToBase64String((byte[])v);
                case RegistryValueKind.MultiString: return string.Join("\u0001", (string[])v);
                case RegistryValueKind.DWord: return Convert.ToInt32(v).ToString();
                case RegistryValueKind.QWord: return Convert.ToInt64(v).ToString();
                default: return v.ToString();
            }
        }

        static object Decode(string s, RegistryValueKind k)
        {
            switch (k)
            {
                case RegistryValueKind.Binary: return Convert.FromBase64String(s);
                case RegistryValueKind.MultiString: return s.Split('\u0001');
                case RegistryValueKind.DWord: return int.Parse(s);
                case RegistryValueKind.QWord: return long.Parse(s);
                default: return s;
            }
        }

        static string Show(object v)
        {
            if (v == null) return "(nada)";
            if (v is byte[]) return "(binário)";
            if (v is int && (int)v < 0) return "0x" + unchecked((uint)(int)v).ToString("X8");
            return v.ToString();
        }

        static bool Same(object a, object b)
        {
            if (a == null || b == null) return false;
            var x = a as byte[]; var y = b as byte[];
            if (x != null || y != null) return x != null && y != null && x.SequenceEqual(y);
            if (a is int || b is int) { try { return Convert.ToInt64(a) == Convert.ToInt64(b); } catch { return false; } }
            return string.Equals(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // when: so muda se o valor atual passar no teste (ex.: nunca religar um servico desligado)
        public static void Set(Journal j, string hive, string key, string name, object value, RegistryValueKind kind, Func<object, bool> when = null)
        {
            try
            {
                using (var b = Base(hive))
                {
                    bool existed = false; object old = null; var oldKind = RegistryValueKind.String;
                    using (var k = b.OpenSubKey(key))
                    {
                        if (k != null && k.GetValueNames().Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                        {
                            existed = true;
                            old = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                            oldKind = k.GetValueKind(name);
                        }
                    }
                    if (existed && (Same(old, value) || (when != null && !when(old)))) return;
                    if (DryRun) { Plan.Add(hive + "\\" + key + " : " + name + "  " + Show(old) + " -> " + Show(value)); return; }
                    if (!j.Has("reg", hive, key, name))
                        j.Entries.Add(new JournalEntry { Type = "reg", Hive = hive, Key = key, Name = name, Existed = existed, Kind = existed ? oldKind.ToString() : null, Old = existed ? Encode(old, oldKind) : null });
                    using (var k = b.CreateSubKey(key)) k.SetValue(name, value, kind);
                }
            }
            catch (Exception ex) { Log.Write("reg " + hive + "\\" + key + "!" + name + ": " + ex.Message); }
        }

        static void D(Journal j, string hive, string key, string name, int v) { Set(j, hive, key, name, v, RegistryValueKind.DWord); }
        static void D(Journal j, string hive, string key, string name, uint v) { Set(j, hive, key, name, unchecked((int)v), RegistryValueKind.DWord); }
        static void S(Journal j, string hive, string key, string name, string v) { Set(j, hive, key, name, v, RegistryValueKind.String); }

        static void Service(Journal j, string svc, int start)
        {
            using (var k = Base("HKLM").OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + svc))
                if (k == null || k.GetValue("Start") == null) return;
            // so desliga mais: um servico que ja esta mais desligado fica como esta
            Set(j, "HKLM", @"SYSTEM\CurrentControlSet\Services\" + svc, "Start", start, RegistryValueKind.DWord, old => Convert.ToInt32(old) < start);
        }

        static bool Above(object old, int limit)
        {
            int v;
            return old == null || !int.TryParse(old.ToString(), out v) || v > limit;
        }

        // ------------------------------------------------------------ tarefas agendadas (COM do Agendador)
        static void DisableTask(Journal j, string path)
        {
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                int cut = path.LastIndexOf('\\');
                dynamic task = svc.GetFolder(cut <= 0 ? "\\" : path.Substring(0, cut)).GetTask(path.Substring(cut + 1));
                bool en = task.Enabled;
                if (!en) return;
                if (DryRun) { Plan.Add("tarefa " + path + "  " + (en ? "ligada" : "desligada") + " -> desligada"); return; }
                if (!j.Has("task", null, path, null)) j.Entries.Add(new JournalEntry { Type = "task", Key = path, Enabled = en });
                task.Enabled = false;
            }
            catch (Exception ex) { Log.Write("tarefa " + path + ": " + ex.Message); }
        }

        static void RestoreTask(JournalEntry e)
        {
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                int cut = e.Key.LastIndexOf('\\');
                dynamic task = svc.GetFolder(cut <= 0 ? "\\" : e.Key.Substring(0, cut)).GetTask(e.Key.Substring(cut + 1));
                task.Enabled = e.Enabled;
            }
            catch (Exception ex) { Log.Write("tarefa " + e.Key + ": " + ex.Message); }
        }

        // ------------------------------------------------------------ energia
        const string OurPlan = "7c4dff00-a57a-4a57-a05d-a57a05000001";

        public static int Run(string exe, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -2; }
        }

        static string ActiveScheme()
        {
            string o;
            Run("powercfg.exe", "/getactivescheme", 15000, out o);
            var m = Regex.Match(o, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value : null;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus { public byte AC, BatteryFlag, BatteryPercent, Saver; public int LifeTime, FullLifeTime; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out PowerStatus s);

        public static bool HasBattery()
        {
            PowerStatus s;
            return GetSystemPowerStatus(out s) && (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255;
        }

        static void PowerPlan(Journal j)
        {
            if (HasBattery()) { Log.Write("energia: notebook, plano mantido"); return; }
            string old = ActiveScheme();
            if (DryRun) { Plan.Add("plano de energia " + old + " -> Desempenho Máximo (desktop)"); return; }
            string o;
            string target = OurPlan;
            if (Run("powercfg.exe", "-duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61 " + OurPlan, 15000, out o) != 0 && !o.Contains(OurPlan))
            {
                string list; Run("powercfg.exe", "/list", 15000, out list);
                if (!list.Contains(OurPlan)) target = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
            }
            if (target == OurPlan) Run("powercfg.exe", "-changename " + OurPlan + " \"Prisma Desempenho Maximo\"", 15000, out o);
            if (Run("powercfg.exe", "-setactive " + target, 15000, out o) == 0 && old != null && !j.Entries.Any(e => e.Type == "power"))
                j.Entries.Add(new JournalEntry { Type = "power", Old = old });
        }

        // ------------------------------------------------------------ pacotes: sistema (HKLM, precisa de admin)
        public static void ApplyMachine(Journal j, ICollection<string> groups)
        {
            const string P = @"SOFTWARE\Policies\Microsoft\Windows\";
            if (groups.Contains("visual"))
            {
                const string csp = @"SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP";
                S(j, "HKLM", csp, "LockScreenImagePath", LockImage);
                S(j, "HKLM", csp, "LockScreenImageUrl", LockImage);
                D(j, "HKLM", csp, "LockScreenImageStatus", 1);
            }
            if (groups.Contains("dev"))
            {
                D(j, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", "AllowDevelopmentWithoutDevLicense", 1);
                D(j, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", "AllowAllTrustedApps", 1);
                D(j, "HKLM", @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1);
                S(j, "HKLM", @"SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy", "RemoteSigned");
                S(j, "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell", "ExecutionPolicy", "RemoteSigned");
            }
            if (groups.Contains("games"))
            {
                D(j, "HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2);
                const string mm = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
                Set(j, "HKLM", mm, "SystemResponsiveness", 10, RegistryValueKind.DWord, old => Above(old, 10));
                D(j, "HKLM", mm + @"\Tasks\Games", "GPU Priority", 8);
                D(j, "HKLM", mm + @"\Tasks\Games", "Priority", 6);
                S(j, "HKLM", mm + @"\Tasks\Games", "Scheduling Category", "High");
                S(j, "HKLM", mm + @"\Tasks\Games", "SFIO Priority", "High");
                PowerPlan(j);
            }
            if (groups.Contains("privacy"))
            {
                D(j, "HKLM", P + "Windows Search", "DisableWebSearch", 1);
                D(j, "HKLM", P + "Windows Search", "ConnectedSearchUseWeb", 0);
                D(j, "HKLM", P + "Windows Search", "ConnectedSearchUseWebOverMeteredConnections", 0);
                D(j, "HKLM", P + "Windows Search", "AllowCloudSearch", 0);
                D(j, "HKLM", P + "Windows Search", "AllowCortana", 0);
                D(j, "HKLM", P + "Explorer", "DisableSearchBoxSuggestions", 1);
                D(j, "HKLM", P + "DataCollection", "AllowTelemetry", 0);
                D(j, "HKLM", P + "DataCollection", "DoNotShowFeedbackNotifications", 1);
                D(j, "HKLM", P + "AdvertisingInfo", "DisabledByGroupPolicy", 1);
                D(j, "HKLM", P + "CloudContent", "DisableWindowsConsumerFeatures", 1);
                D(j, "HKLM", P + "CloudContent", "DisableSoftLanding", 1);
                D(j, "HKLM", P + "System", "PublishUserActivities", 0);
                D(j, "HKLM", P + "System", "UploadUserActivities", 0);
                D(j, "HKLM", P + "System", "EnableActivityFeed", 0);
                D(j, "HKLM", P + "Windows Feeds", "EnableFeeds", 0);
                D(j, "HKLM", P + "Windows Error Reporting", "Disabled", 1);
                D(j, "HKLM", P + "DeliveryOptimization", "DODownloadMode", 0);
                D(j, "HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0);
                D(j, "HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0);
                D(j, "HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "HideFirstRunExperience", 1);
                D(j, "HKLM", @"SOFTWARE\Policies\Microsoft\MicrosoftEdge\Main", "AllowPrelaunch", 0);
                D(j, "HKLM", @"SOFTWARE\Policies\Microsoft\MicrosoftEdge\TabPreloader", "AllowTabPreloading", 0);
                foreach (var s in new[] { "DiagTrack", "dmwappushservice", "diagnosticshub.standardcollector.service", "MapsBroker", "RetailDemo", "WMPNetworkSvc", "Fax", "PcaSvc" }) Service(j, s, 4);
                foreach (var s in new[] { "WerSvc", "lfsvc", "TrkWks" }) Service(j, s, 3);
                foreach (var t in new[] {
                    @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
                    @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator", @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
                    @"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask", @"\Microsoft\Windows\Feedback\Siuf\DmClient",
                    @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload", @"\Microsoft\Windows\Windows Error Reporting\QueueReporting",
                    @"\Microsoft\Windows\Maps\MapsUpdateTask", @"\Microsoft\Windows\Maps\MapsToastTask",
                    @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector", @"\Microsoft\Windows\Autochk\Proxy" }) DisableTask(j, t);
            }
        }

        // ------------------------------------------------------------ pacotes: conta do usuario (HKCU, sem admin)
        public static void ApplyUser(Journal j, ICollection<string> groups)
        {
            const string CV = @"Software\Microsoft\Windows\CurrentVersion\";
            S(j, "HKCU", CV + "Run", "PrismaShell", "\"" + ShellExe + "\"");
            if (groups.Contains("visual"))
            {
                D(j, "HKCU", CV + @"Themes\Personalize", "AppsUseLightTheme", 0);
                D(j, "HKCU", CV + @"Themes\Personalize", "SystemUsesLightTheme", 0);
                D(j, "HKCU", CV + @"Themes\Personalize", "EnableTransparency", 1);
                D(j, "HKCU", CV + @"Themes\Personalize", "ColorPrevalence", 0);
                S(j, "HKCU", @"Control Panel\Desktop", "AutoColorization", "0");
                D(j, "HKCU", @"Software\Microsoft\Windows\DWM", "AccentColor", 0xFF1F1517u);
                D(j, "HKCU", @"Software\Microsoft\Windows\DWM", "AccentColorInactive", 0xFF181112u);
                D(j, "HKCU", @"Software\Microsoft\Windows\DWM", "ColorizationColor", 0xC417151Fu);
                D(j, "HKCU", @"Software\Microsoft\Windows\DWM", "ColorizationAfterglow", 0xC417151Fu);
                D(j, "HKCU", @"Software\Microsoft\Windows\DWM", "ColorPrevalence", 1);
                D(j, "HKCU", CV + @"Explorer\Accent", "AccentColorMenu", 0xFFFF4D7Cu);
                D(j, "HKCU", CV + @"Explorer\Accent", "StartColorMenu", 0xFFA8284Au);
                Set(j, "HKCU", CV + @"Explorer\Accent", "AccentPalette", Hex("D4C4FF00B69CFF009D6BFF007C4DFF005F35D6004A28A80033197A001F1B2E00"), RegistryValueKind.Binary);
                S(j, "HKCU", @"Control Panel\Desktop", "Wallpaper", Wallpaper);
                S(j, "HKCU", @"Control Panel\Desktop", "WallpaperStyle", "10");
                S(j, "HKCU", @"Control Panel\Desktop", "TileWallpaper", "0");
                if (!DryRun) { ApplyWallpaper(Wallpaper); TerminalFragment(j); VsCode(j); }
                else { Plan.Add("Windows Terminal: esquema Prisma (fragmento)"); Plan.Add("VS Code: cores Prisma, só se ainda não houver settings.json"); }
            }
            if (groups.Contains("dev"))
            {
                D(j, "HKCU", CV + @"Explorer\Advanced", "HideFileExt", 0);
                D(j, "HKCU", CV + @"Explorer\Advanced", "Hidden", 1);
                D(j, "HKCU", CV + @"Explorer\Advanced", "LaunchTo", 1);
                D(j, "HKCU", CV + @"Explorer\CabinetState", "FullPath", 1);
            }
            if (groups.Contains("games"))
            {
                D(j, "HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1);
                D(j, "HKCU", @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1);
                D(j, "HKCU", CV + "GameDVR", "AppCaptureEnabled", 0);
                D(j, "HKCU", @"System\GameConfigStore", "GameDVR_Enabled", 0);
                S(j, "HKCU", @"Control Panel\Mouse", "MouseSpeed", "0");
                S(j, "HKCU", @"Control Panel\Mouse", "MouseThreshold1", "0");
                S(j, "HKCU", @"Control Panel\Mouse", "MouseThreshold2", "0");
            }
            if (groups.Contains("privacy"))
            {
                foreach (var v in new[] { "ContentDeliveryAllowed", "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled", "PreInstalledAppsEnabled", "PreInstalledAppsEverEnabled", "OemPreInstalledAppsEnabled", "RotatingLockScreenEnabled", "RotatingLockScreenOverlayEnabled", "SubscribedContentEnabled", "SubscribedContent-310093Enabled", "SubscribedContent-338387Enabled", "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled", "SubscribedContent-353698Enabled" })
                    D(j, "HKCU", CV + "ContentDeliveryManager", v, 0);
                D(j, "HKCU", CV + "Search", "BingSearchEnabled", 0);
                D(j, "HKCU", CV + "Search", "CortanaConsent", 0);
                D(j, "HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1);
                D(j, "HKCU", CV + "BackgroundAccessApplications", "GlobalUserDisabled", 1);
                D(j, "HKCU", CV + "Search", "BackgroundAppGlobalToggle", 0);
                D(j, "HKCU", CV + @"Explorer\Serialize", "StartupDelayInMSec", 0);
                Set(j, "HKCU", @"Control Panel\Desktop", "MenuShowDelay", "120", RegistryValueKind.String, old => Above(old, 120));
                D(j, "HKCU", CV + "Feeds", "ShellFeedsTaskbarViewMode", 2);
                D(j, "HKCU", CV + @"Notifications\Settings\Windows.SystemToast.Suggested", "Enabled", 0);
                D(j, "HKCU", CV + "UserProfileEngagement", "ScoobeSystemSettingEnabled", 0);
                D(j, "HKCU", @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0);
            }
        }

        static byte[] Hex(string h)
        {
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
            return b;
        }

        public static void ApplyWallpaper(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            Native.SystemParametersInfoSet(0x14, 0, path, 3); // SPI_SETDESKWALLPAPER, grava e avisa
        }

        static string Sha(string file)
        {
            using (var s = SHA256.Create()) return Convert.ToBase64String(s.ComputeHash(File.ReadAllBytes(file)));
        }

        static void TerminalFragment(Journal j)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows Terminal\Fragments\Prisma Shell");
                Directory.CreateDirectory(dir);
                string look = "\"colorScheme\": \"Prisma\", \"useAcrylic\": true, \"opacity\": 86, \"font\": { \"face\": \"Cascadia Code\", \"size\": 11 }, \"padding\": \"14\", \"cursorShape\": \"bar\"";
                string json = "{\n  \"schemes\": [\n    {\n      \"name\": \"Prisma\",\n" +
                    "      \"background\": \"#0B0A10\", \"foreground\": \"#E6E1F0\", \"cursorColor\": \"#9D6BFF\", \"selectionBackground\": \"#3A2B6B\",\n" +
                    "      \"black\": \"#16141D\", \"red\": \"#F0566A\", \"green\": \"#6BD49A\", \"yellow\": \"#E8C46A\",\n" +
                    "      \"blue\": \"#7AA2F7\", \"purple\": \"#9D6BFF\", \"cyan\": \"#6CCFD9\", \"white\": \"#D9D4E6\",\n" +
                    "      \"brightBlack\": \"#76718A\", \"brightRed\": \"#FF7A8A\", \"brightGreen\": \"#8BE6B2\", \"brightYellow\": \"#F2D68E\",\n" +
                    "      \"brightBlue\": \"#9DBBFF\", \"brightPurple\": \"#B69CFF\", \"brightCyan\": \"#93E1EA\", \"brightWhite\": \"#FFFFFF\"\n    }\n  ],\n" +
                    "  \"profiles\": [\n    { \"updates\": \"{61c54bbd-c2c6-5271-96e7-009a87ff44bf}\", " + look + " },\n" +
                    "    { \"updates\": \"{574e775e-4f2a-5b96-ac1e-a2962a402336}\", " + look + " },\n" +
                    "    { \"updates\": \"{0caa0dad-35be-5f56-a8ff-afceeeaa6101}\", " + look + " }\n  ]\n}\n";
                File.WriteAllText(Path.Combine(dir, "prisma.json"), json, new UTF8Encoding(false));
                if (!j.Entries.Any(e => e.Type == "dir" && e.Name == dir)) j.Entries.Add(new JournalEntry { Type = "dir", Name = dir });
            }
            catch (Exception ex) { Log.Write("terminal: " + ex.Message); }
        }

        static void VsCode(Journal j)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Code\User");
                string file = Path.Combine(dir, "settings.json");
                if (File.Exists(file)) return; // nunca mexe em configuracoes que ja existem
                Directory.CreateDirectory(dir);
                string vs = "{\n  \"workbench.colorTheme\": \"Default Dark Modern\",\n  \"workbench.startupEditor\": \"none\",\n  \"window.titleBarStyle\": \"custom\",\n" +
                    "  \"editor.fontFamily\": \"'Cascadia Code', Consolas, monospace\",\n  \"editor.fontLigatures\": true,\n  \"editor.fontSize\": 14,\n  \"editor.smoothScrolling\": true,\n" +
                    "  \"editor.cursorSmoothCaretAnimation\": \"on\",\n  \"terminal.integrated.fontFamily\": \"'Cascadia Code'\",\n  \"workbench.colorCustomizations\": {\n" +
                    "    \"editor.background\": \"#0B0A10\", \"sideBar.background\": \"#0E0D14\", \"activityBar.background\": \"#0B0A10\",\n" +
                    "    \"titleBar.activeBackground\": \"#0B0A10\", \"titleBar.inactiveBackground\": \"#0B0A10\", \"statusBar.background\": \"#0E0D14\",\n" +
                    "    \"statusBar.noFolderBackground\": \"#0E0D14\", \"panel.background\": \"#0B0A10\", \"terminal.background\": \"#0B0A10\",\n" +
                    "    \"tab.activeBackground\": \"#0B0A10\", \"tab.inactiveBackground\": \"#0E0D14\", \"editorGroupHeader.tabsBackground\": \"#0E0D14\",\n" +
                    "    \"focusBorder\": \"#7C4DFF80\", \"button.background\": \"#7C4DFF\", \"button.hoverBackground\": \"#9D6BFF\",\n" +
                    "    \"activityBarBadge.background\": \"#7C4DFF\", \"progressBar.background\": \"#7C4DFF\", \"textLink.foreground\": \"#B69CFF\",\n" +
                    "    \"tab.activeBorderTop\": \"#7C4DFF\", \"list.activeSelectionBackground\": \"#2A2142\", \"editorCursor.foreground\": \"#9D6BFF\"\n  }\n}\n";
                File.WriteAllText(file, vs, new UTF8Encoding(false));
                j.Entries.Add(new JournalEntry { Type = "file", Name = file, Old = Sha(file) });
            }
            catch (Exception ex) { Log.Write("vscode: " + ex.Message); }
        }

        // ------------------------------------------------------------ desfazer
        public static void Revert(Journal j)
        {
            for (int i = j.Entries.Count - 1; i >= 0; i--)
            {
                var e = j.Entries[i];
                try
                {
                    if (e.Type == "reg")
                    {
                        using (var b = Base(e.Hive))
                        {
                            if (e.Existed)
                            {
                                var kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), e.Kind);
                                using (var k = b.CreateSubKey(e.Key)) k.SetValue(e.Name, Decode(e.Old, kind), kind);
                            }
                            else using (var k = b.OpenSubKey(e.Key, true)) if (k != null) k.DeleteValue(e.Name, false);
                        }
                    }
                    else if (e.Type == "task") RestoreTask(e);
                    else if (e.Type == "power")
                    {
                        string o;
                        Run("powercfg.exe", "-setactive " + e.Old, 15000, out o);
                        Run("powercfg.exe", "-delete " + OurPlan, 15000, out o);
                    }
                    else if (e.Type == "file") { if (File.Exists(e.Name) && Sha(e.Name) == e.Old) File.Delete(e.Name); }
                    else if (e.Type == "dir") { if (Directory.Exists(e.Name)) Directory.Delete(e.Name, true); }
                }
                catch (Exception ex) { Log.Write("desfazer " + e.Type + " " + e.Key + "!" + e.Name + ": " + ex.Message); }
            }
        }

        // ------------------------------------------------------------ arquivos
        public static void ExtractPayload(string dir)
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("payload/")))
            {
                string to = Path.Combine(dir, name.Substring(8).Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                using (var s = asm.GetManifestResourceStream(name))
                using (var f = File.Create(to)) s.CopyTo(f);
            }
            Directory.CreateDirectory(Path.Combine(dir, "Logs"));
        }

        public static string ExtractFonts()
        {
            string dir = Path.Combine(WorkDir, "fonts");
            try
            {
                Directory.CreateDirectory(dir);
                var asm = Assembly.GetExecutingAssembly();
                foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("payload/Shell/fonts/")))
                {
                    string file = Path.Combine(dir, name.Substring(20));
                    using (var s = asm.GetManifestResourceStream(name))
                    {
                        if (File.Exists(file) && new FileInfo(file).Length == s.Length) continue;
                        using (var f = File.Create(file)) s.CopyTo(f);
                    }
                }
            }
            catch (Exception ex) { Log.Write("fontes: " + ex.Message); }
            return dir;
        }

        static long DirSizeKb(string dir)
        {
            try { return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / 1024; } catch { return 0; }
        }

        static void RegisterUninstall()
        {
            using (var k = Base("HKLM").CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Prisma Shell");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", Publisher);
                k.SetValue("URLInfoAbout", RepoUrl);
                k.SetValue("DisplayIcon", ShellExe);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + SetupCopy + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)DirSizeKb(InstallDir), RegistryValueKind.DWord);
            }
        }

        // ------------------------------------------------------------ etapas elevadas (--machine)
        public static int MachineInstall(ICollection<string> groups)
        {
            Log.Write("sistema: instalar " + string.Join(",", groups));
            ExtractPayload(InstallDir);
            string self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(SetupCopy), StringComparison.OrdinalIgnoreCase)) File.Copy(self, SetupCopy, true);
            var j = Journal.Load(MachineJournal);
            ApplyMachine(j, groups);
            j.Save(MachineJournal);
            RegisterUninstall();
            if (groups.Contains("debloat"))
            {
                string o;
                int r = Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + Path.Combine(InstallDir, @"Setup\debloat.ps1") + "\"", 20 * 60 * 1000, out o);
                Log.Write("debloat: saiu com " + r);
            }
            return 0;
        }

        public static int MachineUninstall()
        {
            Log.Write("sistema: desinstalar");
            Revert(Journal.Load(MachineJournal));
            try { Base("HKLM").DeleteSubKeyTree(UninstallKey, false); } catch (Exception ex) { Log.Write("uninstall key: " + ex.Message); }
            for (int i = 0; i < 5 && Directory.Exists(InstallDir); i++)
            {
                try { Directory.Delete(InstallDir, true); }
                catch (Exception ex) { Log.Write("apagar pasta: " + ex.Message); System.Threading.Thread.Sleep(1500); }
            }
            return 0;
        }

        // ------------------------------------------------------------ orquestracao (processo do usuario)
        public static void StopShell()
        {
            if (!Installed) return;
            string o;
            Run(ShellExe, "--exit", 15000, out o);
            for (int i = 0; i < 40 && Process.GetProcessesByName("PrismaShell").Length > 0; i++) System.Threading.Thread.Sleep(250);
            foreach (var p in Process.GetProcessesByName("PrismaShell")) { try { p.Kill(); } catch { } }
        }

        // roda a parte de sistema: direto se ja for admin, senao num processo elevado (um pedido de UAC)
        public static void Machine(string args)
        {
            string self = Assembly.GetExecutingAssembly().Location;
            if (Elevated())
            {
                Log.Write("sistema (mesmo processo): " + args);
                int r = args.StartsWith("uninstall") ? MachineUninstall() : MachineInstall(ParseGroups(args.Substring(8)));
                if (r != 0) throw new Exception("A parte de sistema falhou (" + r + ").");
                return;
            }
            var psi = new ProcessStartInfo(self, "--machine " + args) { UseShellExecute = true, Verb = "runas" };
            Process p;
            try { p = Process.Start(psi); }
            catch (System.ComponentModel.Win32Exception) { throw new Exception("É preciso permitir o acesso de administrador."); }
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception("A parte de sistema falhou (código " + p.ExitCode + "). Veja o log em " + Log.FilePath);
        }

        public static HashSet<string> ParseGroups(string csv)
        {
            return new HashSet<string>((csv ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(g => g.Trim().ToLowerInvariant()).Where(g => Groups.Contains(g)));
        }

        public static void StartShell(bool hub)
        {
            if (!File.Exists(ShellExe)) return;
            // se este processo estiver elevado, o Explorer abre o shell sem elevacao
            if (Elevated()) Process.Start("explorer.exe", "\"" + ShellExe + "\"");
            else Process.Start(new ProcessStartInfo(ShellExe, hub ? "--hub" : "") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(ShellExe) });
        }

        public static void UserInstall(ICollection<string> groups)
        {
            var j = Journal.Load(UserJournal);
            ApplyUser(j, groups);
            j.Save(UserJournal);
            string o;
            Run("rundll32.exe", "user32.dll,UpdatePerUserSystemParameters", 10000, out o);
        }

        public static void UserUninstall()
        {
            string o;
            if (File.Exists(ShellExe)) Run(ShellExe, "--unintegrate", 20000, out o);
            var j = Journal.Load(UserJournal);
            Revert(j);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) { if (k != null) ApplyWallpaper((k.GetValue("Wallpaper") ?? "").ToString()); }
            Run("rundll32.exe", "user32.dll,UpdatePerUserSystemParameters", 10000, out o);
            foreach (var d in new[] { UserDir, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Prisma Shell") })
                try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception ex) { Log.Write("apagar " + d + ": " + ex.Message); }
        }

        // simulacao: so le o registro e lista o que mudaria
        public static List<string> DryRunPlan(ICollection<string> groups)
        {
            DryRun = true;
            Plan.Clear();
            Plan.Add("Prisma Shell " + Version + " (simulação, nada é alterado)");
            Plan.Add("Arquivos: " + InstallDir);
            Plan.Add("Pacotes: " + (groups.Count == 0 ? "só o shell" : string.Join(", ", groups)));
            Plan.Add("");
            ApplyMachine(new Journal(), groups);
            ApplyUser(new Journal(), groups);
            if (groups.Contains("debloat")) Plan.Add("debloat.ps1: remove apps pré-instalados (não é desfeito ao desinstalar)");
            DryRun = false;
            return Plan.ToList();
        }
    }
}
