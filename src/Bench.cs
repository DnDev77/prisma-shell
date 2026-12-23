using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Prisma
{
    // Medicoes no log: as 3 primeiras de cada ponto e depois so as lentas (o log e escrito na thread da UI).
    public static class PerfLog
    {
        static readonly Dictionary<string, int> seen = new Dictionary<string, int>();

        public static void Write(string name, double ms, string detail)
        {
            int n;
            lock (seen) { seen.TryGetValue(name, out n); seen[name] = n + 1; }
            if (n >= 3 && ms < 60) return;
            Log.Write("perf " + name + ": " + ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " ms" + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"));
        }
    }

    // --bench <pasta>: mede os pontos caros (captura da tela, indice, busca por tecla, primeira montagem das janelas)
    // sem tomar a area de trabalho e sem roubar o foco: as janelas so aparecem fora da tela, sem ativar.
    public static class Bench
    {
        static readonly StringBuilder report = new StringBuilder();

        static void Pump(int ms)
        {
            var until = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < until)
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
                Dispatcher.PushFrame(frame);
                System.Threading.Thread.Sleep(10);
            }
        }

        static void Line(string s)
        {
            report.AppendLine(s);
            Log.Write("bench: " + s);
        }

        // roda a acao n vezes: primeira chamada (fria) e media das demais
        static void Time(string name, int n, Action a)
        {
            var sw = Stopwatch.StartNew();
            a();
            double first = sw.Elapsed.TotalMilliseconds;
            double rest = 0;
            for (int i = 1; i < n; i++)
            {
                sw.Restart();
                a();
                rest += sw.Elapsed.TotalMilliseconds;
            }
            Line(name.PadRight(42) + " fria " + first.ToString("0.0").PadLeft(7) + " ms" + (n > 1 ? "   quente " + (rest / (n - 1)).ToString("0.00").PadLeft(7) + " ms" : ""));
        }

        public static void Run(string dir)
        {
            Directory.CreateDirectory(dir);
            var total = Stopwatch.StartNew();
            RECT work;
            RECT mon = Native.PrimaryMonitor(out work);
            Line("monitor " + mon.Width + "x" + mon.Height + " escala " + App.Scale);

            var sw = Stopwatch.StartNew();
            AppIndex.Refresh();
            Line("indice: em cache " + AppIndex.Apps.Count + " apps em " + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            var until = DateTime.Now.AddSeconds(30);
            DateTime before = AppIndex.Loaded;
            while (AppIndex.Loaded == before && DateTime.Now < until) Pump(20);
            Line("indice: completo " + AppIndex.Apps.Count + " apps, " + AppIndex.Projects.Count + " projetos em " + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms");

            // primeira exibicao (fora da tela, sem ativar): paga HWND, JIT do layout e do render
            sw.Restart();
            SearchWindow.Prewarm();
            Line("SearchWindow.Prewarm (sincrono)".PadRight(42) + " " + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            Pump(300);            sw.Restart();
            OverviewWindow.Prewarm();
            Line("OverviewWindow.Prewarm (sincrono)".PadRight(42) + " " + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            Pump(300);
            // depois de aquecidas: o que a primeira tecla Win / Alt+Tab de verdade ainda paga para mostrar a janela
            sw.Restart();
            SearchWindow.Prewarm();
            Line("SearchWindow: exibir de novo (aquecida)".PadRight(42) + " " + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            Pump(300);
            sw.Restart();
            OverviewWindow.Prewarm();
            Line("OverviewWindow: exibir de novo (aquecida)".PadRight(42) + " " + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            Pump(300);
            WindowTracker.Refresh();
            Time("WindowTracker.Refresh (" + WindowTracker.Windows.Count + " janelas)", 20, delegate { WindowTracker.Refresh(); });
            Time("Overview: lista rapida (ordem Z)", 20, delegate { OverviewWindow.BenchList(); });

            Time("Glass.Snapshot tela cheia + nitida", 8, delegate { BitmapSource s; Glass.Snapshot(mon.Left, mon.Top, mon.Width, mon.Height, out s); });
            int sw2 = (int)(720 * App.Scale), sh2 = (int)(530 * App.Scale);
            Time("Glass.Snapshot regiao da busca", 8, delegate { Glass.Snapshot(mon.Left + 100, mon.Top + 100, sw2, sh2); });

            string[] keys = { "v", "vs", "vsc", "visu", "visual", "visual s", "visual st", "configura", "1+2*3", "term" };
            foreach (var k in keys)
            {
                var kk = k;
                Time("Providers.Run(\"" + k + "\")", 10, delegate { Providers.Run(kk); });
            }

            Time("SearchWindow: montar conteudo vazio", 3, delegate { SearchWindow.SnapContent(""); });
            Time("SearchWindow: montar conteudo \"vs\"", 3, delegate { SearchWindow.SnapContent("vs"); });


            Time("SearchWindow: digitar (Query) apos aquecer", 10, delegate { SearchWindow.BenchType("visual"); });


            Time("Overview: montar grade apos aquecer", 5, delegate { OverviewWindow.BenchBuild(); });

            for (int i = 0; i < 3; i++) Line("Overview Alt segurado: espera da captura na UI " + OverviewWindow.BenchHold().ToString("0.00") + " ms");

            // abertura da busca: captura feita na hora (sem pre-captura) x pre-captura ao descer a tecla Win (~80 ms antes)
            Time("busca: captura sem pre-captura (UI)", 5, delegate { SearchWindow.BenchShot(); });
            Time("busca: captura c/ pre-captura (UI)", 5, delegate
            {
                SearchWindow.PreCapture();
                System.Threading.Thread.Sleep(80);
                var t = Stopwatch.StartNew();
                SearchWindow.BenchShot();
                Line("   espera na UI " + t.Elapsed.TotalMilliseconds.ToString("0.00") + " ms");
            });

            Time("AppIndex.Files(\"rel\")", 3, delegate { AppIndex.Files("rel", 5); });

            Line("total " + total.Elapsed.TotalMilliseconds.ToString("0") + " ms");
            File.WriteAllText(Path.Combine(dir, "bench.txt"), report.ToString());
        }
    }
}
