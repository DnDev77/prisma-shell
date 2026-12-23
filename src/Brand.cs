using System;
using System.IO;

namespace Prisma
{
    // Nome do produto, pastas e arquivos num lugar so.
    public static class Brand
    {
        public const string Name = "Prisma";
        public const string Shell = "Prisma Shell";
        public const string Version = "1.2.1";              // o instalador usa a mesma (kit compila este arquivo)
        public const string Hub = "Prisma Hub";
        public const string Data = "Prisma Shell";            // %APPDATA% e %LOCALAPPDATA%
        public const string ShellExe = "PrismaShell.exe";
        public const string AgentExe = "prisma-agent.exe";
        public const string PromptPs1 = "prisma-prompt.ps1";
        public const string WallPrefix = "prisma-";

        // Raiz da instalacao: a pasta acima de \Shell (Program Files\Prisma Shell quando vem do instalador).
        public static string Root
        {
            get
            {
                string exe = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                return string.Equals(Path.GetFileName(exe), "Shell", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(exe) : exe;
            }
        }

        // Root\Logs quando da para gravar (ISO); senao %LOCALAPPDATA%\Prisma Shell\Logs (Program Files sem admin)
        static string logs;
        public static string Logs
        {
            get
            {
                if (logs != null) return logs;
                string d = Path.Combine(Root, "Logs");
                try
                {
                    Directory.CreateDirectory(d);
                    string t = Path.Combine(d, ".w" + System.Diagnostics.Process.GetCurrentProcess().Id);
                    File.WriteAllText(t, "");
                    File.Delete(t);
                    return logs = d;
                }
                catch { }
                d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Data, "Logs");
                try { Directory.CreateDirectory(d); } catch { }
                return logs = d;
            }
        }
    }
}
