using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Prisma
{
    //   Prisma Shell Setup.exe                         escolhe os pacotes e instala
    //   Prisma Shell Setup.exe --uninstall             desfaz tudo (usado em Aplicativos)
    //   Prisma Shell Setup.exe --dry-run               simulacao: so le o registro e lista o que mudaria
    //   Prisma Shell Setup.exe --dry-run --headless --groups visual,dev --out <arquivo.txt>
    //   Prisma Shell Setup.exe --render-ui <pasta>     so desenha as telas em PNG
    //   Prisma Shell Setup.exe --machine install <pacotes> | --machine uninstall   (parte elevada, chamada pelo proprio setup)
    public static class Program
    {
        static string Arg(List<string> a, string name)
        {
            int i = a.IndexOf(name);
            return i >= 0 && i + 1 < a.Count ? a[i + 1] : null;
        }

        [STAThread]
        public static int Main(string[] argv)
        {
            var a = new List<string>(argv);
            Directory.CreateDirectory(Kit.WorkDir);
            Log.FilePath = Path.Combine(Kit.WorkDir, "setup.log");
            Log.Write("==== Prisma Shell Setup " + Kit.Version + " " + string.Join(" ", argv));

            string machine = Arg(a, "--machine");
            if (machine != null)
            {
                try
                {
                    if (!Kit.Elevated()) return 5;
                    if (machine == "uninstall") return Kit.MachineUninstall();
                    return Kit.MachineInstall(Kit.ParseGroups(a.Count > a.IndexOf("--machine") + 2 ? a[a.IndexOf("--machine") + 2] : ""));
                }
                catch (Exception ex) { Log.Write("sistema: " + ex); return 1; }
            }

            Kit.DryRun = a.Contains("--dry-run");
            if (Kit.DryRun && a.Contains("--headless"))
            {
                var plan = Kit.DryRunPlan(Kit.ParseGroups(Arg(a, "--groups") ?? "visual,dev,games,privacy"));
                string blocker = Kit.Blocker();
                plan.Insert(1, blocker == null ? "Requisitos: ok" + (Kit.OsNote() != null ? " (" + Kit.OsNote() + ")" : "") : "Requisitos: " + blocker);
                string outFile = Arg(a, "--out") ?? Path.Combine(Kit.WorkDir, "simulacao.txt");
                File.WriteAllLines(outFile, plan, new System.Text.UTF8Encoding(true));
                return blocker == null ? 0 : 2;
            }

            // desinstalar a partir de Program Files: roda de uma copia temporaria para conseguir apagar a pasta
            bool uninstall = a.Contains("--uninstall");
            string self = Assembly.GetExecutingAssembly().Location;
            if (uninstall && self.StartsWith(Kit.InstallDir, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string tmp = Path.Combine(Kit.WorkDir, "Prisma Shell Uninstall.exe");
                    File.Copy(self, tmp, true);
                    Process.Start(new ProcessStartInfo(tmp, "--uninstall") { UseShellExecute = false, WorkingDirectory = Kit.WorkDir });
                    return 0;
                }
                catch (Exception ex) { Log.Write("copia temporaria: " + ex.Message); }
            }

            Theme.FontsOverride = Kit.ExtractFonts();
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Theme.Init();

            string render = Arg(a, "--render-ui");
            if (render != null) { RenderUi(render); return 0; }

            var w = new KitWindow();
            string block = Kit.Blocker();
            if (block != null) w.ShowBlocked(block);
            else if (uninstall) w.ShowUninstall();
            else { w.Warning = Kit.OsNote(); w.ShowPicker(); }
            return app.Run(w);
        }

        static void Save(FrameworkElement e, int w, int h, string path)
        {
            for (int i = 0; i < 2; i++)
            {
                e.Measure(new Size(w, h));
                e.Arrange(new Rect(0, 0, w, h));
                e.UpdateLayout();
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x22, 0x2B)), null, new Rect(0, 0, w, h));
            rtb.Render(dv);
            rtb.Render(e);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(path)) enc.Save(f);
        }

        static void Snap(KitWindow w, string file)
        {
            var c = (FrameworkElement)w.Content;
            w.Content = null;
            Save(c, 980, 720, file);
            w.Content = c;
        }

        static void RenderUi(string dir)
        {
            Directory.CreateDirectory(dir);
            var w = new KitWindow();
            w.ShowPicker();
            Snap(w, Path.Combine(dir, "setup-picker.png"));
            w.ShowRunning(false);
            w.SetProgressForRender(2, 2, 0.46);
            Snap(w, Path.Combine(dir, "setup-running.png"));
            w.ShowDone();
            Snap(w, Path.Combine(dir, "setup-done.png"));
            w.ShowUninstall();
            Snap(w, Path.Combine(dir, "setup-uninstall.png"));
            w.ShowUninstalled();
            Snap(w, Path.Combine(dir, "setup-uninstalled.png"));
            w.ShowBlocked("Precisa do .NET Framework 4.8 (vem no Windows Update).");
            Snap(w, Path.Combine(dir, "setup-blocked.png"));
        }
    }
}
