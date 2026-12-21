using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Prisma
{
    public class ClipEntry
    {
        public string Text;
        public DateTime At = DateTime.Now;
        public bool Code;
    }

    // Historico da area de transferencia (so texto, so na memoria). Trechos fixados ficam salvos na config.
    // Respeita os formatos que gerenciadores de senha usam para pedir "nao guarde isto".
    public static class ClipHistory
    {
        public static readonly List<ClipEntry> Items = new List<ClipEntry>();
        public static event Action Changed;
        const int Max = 30;
        static bool selfSet;
        static DispatcherTimer retry;
        static int tries;

        [DllImport("user32.dll", SetLastError = true)] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)] static extern bool RemoveClipboardFormatListener(IntPtr h);
        const int WM_CLIPBOARDUPDATE = 0x031D;

        public static void Attach(HwndSource sink)
        {
            if (!AddClipboardFormatListener(sink.Handle)) { Log.Write("clipboard listener: " + Marshal.GetLastWin32Error()); return; }
            sink.AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
            {
                if (msg == WM_CLIPBOARDUPDATE) { tries = 0; Schedule(60); }
                return IntPtr.Zero;
            });
        }

        static void Schedule(int ms)
        {
            if (retry == null)
            {
                retry = new DispatcherTimer();
                retry.Tick += delegate { retry.Stop(); Capture(); };
            }
            retry.Stop();
            retry.Interval = TimeSpan.FromMilliseconds(ms);
            retry.Start();
        }

        static void Capture()
        {
            if (!Config.S.ClipHistory) return;
            if (selfSet) { selfSet = false; return; }
            string text;
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null) return;
                if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return;
                if (Flag(data, "CanIncludeInClipboardHistory") == 0) return;
                if (!data.GetDataPresent(DataFormats.UnicodeText)) return;
                text = data.GetData(DataFormats.UnicodeText) as string;
            }
            catch (Exception)
            {
                if (++tries < 4) Schedule(150);
                return;
            }
            Add(text);
        }

        static int Flag(IDataObject d, string fmt)
        {
            try
            {
                if (!d.GetDataPresent(fmt)) return -1;
                var ms = d.GetData(fmt) as MemoryStream;
                if (ms == null || ms.Length < 4) return -1;
                var b = ms.ToArray();
                return BitConverter.ToInt32(b, 0);
            }
            catch { return -1; }
        }

        static void Add(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (text.Length > 20000) text = text.Substring(0, 20000);
            Items.RemoveAll(x => x.Text == text);
            Items.Insert(0, new ClipEntry { Text = text, Code = LooksLikeCode(text) });
            if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
            Raise();
        }

        static void Raise() { var h = Changed; if (h != null) h(); }

        public static bool LooksLikeCode(string t)
        {
            if (Regex.IsMatch(t, @"^\s*(\$ |> |PS |npm |pnpm |yarn |git |cd |dotnet |cargo |docker |kubectl |python |pip |winget |curl |ssh )", RegexOptions.Multiline)) return true;
            int sym = t.Count(c => "{}();=<>[]$|&".IndexOf(c) >= 0);
            if (t.Contains("\n") && (sym >= 3 || Regex.IsMatch(t, @"\n(\t|    )\S"))) return true;
            return sym >= 4 && sym > t.Length / 25;
        }

        public static void Copy(string text)
        {
            try
            {
                selfSet = true;
                Clipboard.SetText(text);
                Items.RemoveAll(x => x.Text == text);
                Items.Insert(0, new ClipEntry { Text = text, Code = LooksLikeCode(text) });
                Raise();
            }
            catch (Exception ex) { selfSet = false; Log.Write("copiar: " + ex.Message); }
        }

        public static bool Pinned(string text) { return Config.S.Snippets.Contains(text); }

        public static void TogglePin(string text)
        {
            if (Config.S.Snippets.Contains(text)) Config.S.Snippets.Remove(text);
            else { Config.S.Snippets.Insert(0, text); if (Config.S.Snippets.Count > 40) Config.S.Snippets.RemoveAt(Config.S.Snippets.Count - 1); }
            Config.Save();
            Raise();
        }

        public static void Clear() { Items.Clear(); Raise(); }

        public static string OneLine(string t, int max)
        {
            string s = Regex.Replace(t.Trim(), @"\s+", " ");
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        public static string Ago(DateTime at)
        {
            var d = DateTime.Now - at;
            if (d.TotalSeconds < 60) return "agora";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min";
            if (d.TotalHours < 24) return (int)d.TotalHours + " h";
            return (int)d.TotalDays + " d";
        }
    }
}
