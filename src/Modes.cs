using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;

namespace Prisma
{
    // Modos de trabalho:
    //   Dev  - abre (ou reaproveita) VS Code, terminal e navegador no projeto atual e arruma lado a lado.
    //   Jogo - minimiza as janelas de trabalho (nao fecha nada: sessoes do Claude Code continuam vivas),
    //          silencia avisos e sons, troca para um papel de parede estatico e abre a biblioteca de jogos.
    public static class Modes
    {
        public static string Current { get { return Config.S.Mode ?? ""; } }
        public static event Action Changed;

        static readonly string[] Editors = { "code.exe", "cursor.exe", "windsurf.exe", "devenv.exe", "rider64.exe", "idea64.exe", "zed.exe", "sublime_text.exe" };
        static readonly string[] Terminals = { "windowsterminal.exe", "wezterm-gui.exe", "alacritty.exe", "mintty.exe", "warp.exe", "powershell.exe", "pwsh.exe", "cmd.exe" };
        static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe", "arc.exe", "zen.exe" };

        static void Set(string m)
        {
            Config.S.Mode = m;
            Config.Save();
            var h = Changed;
            if (h != null) h();
        }

        // ------------------------------------------------------------ Dev
        public static void Dev()
        {
            if (Current == "game") RestoreWallpaper();
            Set("dev");
            string dir = Agents.LastProjectPath();
            var proj = AppIndex.Projects.FirstOrDefault(p => string.Equals(p.Path, dir, StringComparison.OrdinalIgnoreCase));
            if (Find(Editors) == null) { if (proj != null) AppIndex.OpenProject(proj); else { var code = AppIndex.FindByName("Visual Studio Code", "Cursor"); if (code != null) AppIndex.Open(code.Target, "\"" + dir + "\""); } }
            if (Find(Terminals) == null) AppIndex.Terminal(dir, null);
            if (Find(Browsers) == null)
            {
                var pin = Config.S.Pins.FirstOrDefault(p => p.Exe != null && Browsers.Contains(Path.GetFileName(p.Exe).ToLowerInvariant()));
                var br = pin != null ? null : AppIndex.FindByName("Google Chrome", "Brave", "Firefox", "Microsoft Edge", "Opera GX Browser", "Arc", "Vivaldi");
                if (pin != null) AppIndex.Launch(pin.Target); else if (br != null) AppIndex.Launch(br.Target);
            }
            if (Island.Instance != null) Island.Instance.ShowToast("Modo Dev", Agents.ProjectName(dir) ?? "Projeto atual", "\uE943", false, 4, 420);
            // espera as janelas aparecerem (ate 15 s) e arruma
            int tries = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += delegate
            {
                tries++;
                WindowTracker.Refresh();
                var ed = Find(Editors); var te = Find(Terminals); var bw = Find(Browsers);
                if ((ed != null && te != null && bw != null) || tries > 21)
                {
                    t.Stop();
                    Arrange(ed, te, bw);
                }
            };
            t.Start();
        }

        static AppWindow Find(string[] exes)
        {
            return WindowTracker.Windows.FirstOrDefault(w => w.Exe != null && exes.Contains(Path.GetFileName(w.Exe).ToLowerInvariant()));
        }

        // editor a esquerda (60%), navegador em cima a direita, terminal embaixo a direita
        static void Arrange(AppWindow editor, AppWindow term, AppWindow browser)
        {
            RECT work;
            Native.PrimaryMonitor(out work);
            int gap = 8;
            int x = work.Left + gap, y = work.Top + gap, w = work.Width - gap * 2, h = work.Height - gap * 2;
            int lw = (int)(w * 0.6) - gap / 2, rw = w - lw - gap, th = (int)(h * 0.42), bh = h - th - gap;
            var rects = new List<KeyValuePair<AppWindow, RECT>>();
            if (editor != null) rects.Add(Pair(editor, x, y, browser == null && term == null ? w : lw, h));
            if (browser != null) rects.Add(Pair(browser, editor == null ? x : x + lw + gap, y, editor == null ? w : rw, term == null ? h : bh));
            if (term != null) rects.Add(Pair(term, editor == null ? x : x + lw + gap, browser == null ? y : y + bh + gap, editor == null ? w : rw, browser == null ? h : th));
            foreach (var r in rects) Place(r.Key.Hwnd, r.Value);
            if (editor != null) WindowTracker.Activate(editor.Hwnd);
        }

        static KeyValuePair<AppWindow, RECT> Pair(AppWindow w, int x, int y, int cw, int ch)
        {
            return new KeyValuePair<AppWindow, RECT>(w, new RECT { Left = x, Top = y, Right = x + cw, Bottom = y + ch });
        }

        // compensa a borda invisivel das janelas do Windows 10/11
        public static void Place(IntPtr h, RECT r)
        {
            if (Native.IsIconic(h) || Native.IsZoomed(h)) Native.ShowWindow(h, Native.SW_RESTORE);
            RECT win, vis;
            int dl = 0, dt = 0, dr = 0, db = 0;
            if (Native.GetWindowRect(h, out win) && Native.DwmGetWindowAttributeRect(h, 9, out vis, System.Runtime.InteropServices.Marshal.SizeOf(typeof(RECT))) == 0)
            {
                dl = vis.Left - win.Left; dt = vis.Top - win.Top; dr = win.Right - vis.Right; db = win.Bottom - vis.Bottom;
            }
            Native.SetWindowPos(h, IntPtr.Zero, r.Left - dl, r.Top - dt, r.Width + dl + dr, r.Height + dt + db, 0x0004 | 0x0010 | 0x0200);
        }

        // ------------------------------------------------------------ Jogo
        public static void Game()
        {
            if (Current != "game")
            {
                Config.S.PrevWallKind = Config.S.WallpaperKind;
                Config.S.PrevWall = Config.S.Wallpaper;
            }
            Set("game");
            var work = Editors.Concat(Terminals).Concat(Browsers).ToArray();
            foreach (var w in WindowTracker.Windows.ToList())
                if (w.Exe != null && work.Contains(Path.GetFileName(w.Exe).ToLowerInvariant())) WindowTracker.Minimize(w.Hwnd);
            if (Config.S.WallpaperKind == "video" || Config.S.WallpaperKind == "live")
            {
                var still = Wallpapers.BuiltIn().FirstOrDefault(x => x.Kind == "image" && x.File != null && x.File.IndexOf("graphite", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? Wallpapers.BuiltIn().FirstOrDefault(x => x.Kind == "image");
                if (still != null) Wallpapers.Apply(still.Kind, still.File);
            }
            GC.Collect(2, GCCollectionMode.Optimized);
            Native.TrimMemory();
            if (Island.Instance != null) Island.Instance.ShowToast("Modo Jogo", "Avisos em silêncio · janelas de trabalho minimizadas", "\uE7FC", false, 4, 470);
            GamesWindow.Open();
        }

        public static void Normal()
        {
            if (Current == "game") RestoreWallpaper();
            Set("");
            if (Island.Instance != null) Island.Instance.ShowToast("Modo normal", "Avisos e sons de volta", "\uE80F", false, 3, 400);
        }

        static void RestoreWallpaper()
        {
            if (Config.S.PrevWallKind != null && (Config.S.PrevWallKind == "video" || Config.S.PrevWallKind == "live"))
                Wallpapers.Apply(Config.S.PrevWallKind, Config.S.PrevWall);
            Config.S.PrevWallKind = null;
            Config.S.PrevWall = null;
        }

        public static bool Quiet { get { return Current == "game"; } }
    }
}
