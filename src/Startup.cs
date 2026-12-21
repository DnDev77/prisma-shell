using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Prisma
{
    public class StartupItem
    {
        public string Name, Command, Exe, Source;   // Source: HKCU, HKLM, HKLM32, PastaUsuario, PastaComum
        public bool Enabled, NeedsAdmin;
        public long MemoryMb = -1;
    }

    // Programas que abrem com o Windows: mesmas fontes e o mesmo "liga/desliga" (StartupApproved) do Gerenciador de Tarefas.
    public static class StartupItems
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupItem> Load()
        {
            var list = new List<StartupItem>();
            FromKey(list, Registry.CurrentUser, RunKey, "HKCU", Approved + "Run", false);
            FromKey(list, Registry.LocalMachine, RunKey, "HKLM", Approved + "Run", true);
            FromKey(list, Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM32", Approved + "Run32", true);
            FromFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "PastaUsuario", Registry.CurrentUser, false);
            FromFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "PastaComum", Registry.LocalMachine, true);
            // memoria agora: soma dos processos com o mesmo exe
            var procs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string path = Native.ProcessPath((uint)p.Id);
                    if (path != null) { long v; procs.TryGetValue(path, out v); procs[path] = v + p.WorkingSet64; }
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var it in list)
            {
                long ws;
                if (it.Exe != null && procs.TryGetValue(it.Exe, out ws)) it.MemoryMb = ws / (1024 * 1024);
            }
            return list.OrderByDescending(i => i.Enabled).ThenByDescending(i => i.MemoryMb).ThenBy(i => i.Name).ToList();
        }

        static void FromKey(List<StartupItem> list, RegistryKey hive, string path, string source, string approved, bool admin)
        {
            using (var k = hive.OpenSubKey(path))
            {
                if (k == null) return;
                foreach (var n in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(n)) continue;
                    string cmd = k.GetValue(n) as string;
                    if (cmd == null) continue;
                    list.Add(new StartupItem { Name = n, Command = cmd, Exe = ExeOf(cmd), Source = source, Enabled = IsOn(hive, approved, n), NeedsAdmin = admin });
                }
            }
        }

        static void FromFolder(List<StartupItem> list, string dir, string source, RegistryKey hive, bool admin)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                string target = f;
                if (f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) target = Shortcut(f) ?? f;
                list.Add(new StartupItem { Name = Path.GetFileNameWithoutExtension(f), Command = target, Exe = File.Exists(target) ? target : null, Source = source, Enabled = IsOn(hive, Approved + "StartupFolder", name), NeedsAdmin = admin });
            }
        }

        static string Shortcut(string lnk)
        {
            try
            {
                dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic s = sh.CreateShortcut(lnk);
                string t = s.TargetPath;
                return string.IsNullOrEmpty(t) ? null : t;
            }
            catch { return null; }
        }

        public static string ExeOf(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            string c = Environment.ExpandEnvironmentVariables(cmd.Trim());
            string exe;
            if (c.StartsWith("\"")) { int e = c.IndexOf('"', 1); exe = e > 1 ? c.Substring(1, e - 1) : c.Trim('"'); }
            else
            {
                int i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                exe = i > 0 ? c.Substring(0, i + 4) : c.Split(' ')[0];
            }
            return File.Exists(exe) ? exe : null;
        }

        static bool IsOn(RegistryKey hive, string path, string name)
        {
            try
            {
                using (var k = hive.OpenSubKey(path))
                {
                    var v = k == null ? null : k.GetValue(name) as byte[];
                    if (v == null || v.Length == 0) return true;
                    return (v[0] & 1) == 0;   // 02/06 ligado, 03/07 desligado
                }
            }
            catch { return true; }
        }

        public static bool Set(StartupItem it, bool on)
        {
            string sub = it.Source == "HKLM32" ? "Run32" : (it.Source.StartsWith("Pasta") ? "StartupFolder" : "Run");
            string value = it.Source.StartsWith("Pasta") ? FolderName(it) : it.Name;
            var data = new byte[12];
            data[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            try
            {
                if (!it.NeedsAdmin)
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(Approved + sub)) k.SetValue(value, data, RegistryValueKind.Binary);
                }
                else
                {
                    string hex = BitConverter.ToString(data).Replace("-", "");
                    var psi = new ProcessStartInfo("reg.exe", "add \"HKLM\\" + Approved + sub + "\" /v \"" + value + "\" /t REG_BINARY /d " + hex + " /f") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
                    var p = Process.Start(psi);
                    if (p != null && !p.WaitForExit(30000)) return false;
                    if (p != null && p.ExitCode != 0) return false;
                }
                it.Enabled = on;
                return true;
            }
            catch (Exception ex) { Log.Write("inicializacao: " + ex.Message); return false; }
        }

        static string FolderName(StartupItem it)
        {
            string dir = Environment.GetFolderPath(it.Source == "PastaUsuario" ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup);
            var f = Directory.GetFiles(dir).FirstOrDefault(x => Path.GetFileNameWithoutExtension(x) == it.Name);
            return f != null ? Path.GetFileName(f) : it.Name + ".lnk";
        }
    }
}
