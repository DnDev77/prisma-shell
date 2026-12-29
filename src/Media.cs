using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;

namespace Prisma
{
    public class MediaState
    {
        public string Title, Artist, Source;
        public bool Playing;
        public ImageSource Art;
        public double Position, Duration;
    }

    // "Tocando agora" de qualquer app (Spotify, navegador, etc.) via controles de midia do Windows.
    public static class Media
    {
        public static MediaState Current;
        public static event Action Changed;
        static object manager;
        static string lastKey;
        static DispatcherTimer timer;
        static bool broken, busy;

        public static void Start()
        {
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += delegate { Poll(); };
            timer.Start();
            Poll();
        }

        // adaptador IAsyncOperation -> Task (o csc do .NET 4.8 nao acha o GetAwaiter do WinRT)
        static Task<T> W<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> o, AsyncStatus st)
            {
                try
                {
                    if (st == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else tcs.TrySetException(new InvalidOperationException("WinRT " + st));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            };
            return tcs.Task;
        }

        static async void Poll()
        {
            if (broken || busy) return;
            busy = true;
            try { await PollCore(); }
            catch (Exception ex)
            {
                if (ex is TypeLoadException || ex is MissingMethodException || ex is System.Runtime.InteropServices.COMException) { broken = true; Log.Write("media indisponivel: " + ex.Message); }
            }
            finally { busy = false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task PollCore()
        {
            if (manager == null) manager = await W(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var mgr = (GlobalSystemMediaTransportControlsSessionManager)manager;
            var s = mgr.GetCurrentSession();
            if (s == null)
            {
                if (Current != null) { Current = null; lastKey = null; Raise(); }
                return;
            }
            var props = await W(s.TryGetMediaPropertiesAsync());
            var info = s.GetPlaybackInfo();
            var tl = s.GetTimelineProperties();
            var st = new MediaState();
            st.Title = props.Title ?? "";
            st.Artist = props.Artist ?? "";
            st.Source = s.SourceAppUserModelId;
            st.Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            st.Position = tl.Position.TotalSeconds;
            st.Duration = (tl.EndTime - tl.StartTime).TotalSeconds;
            if (string.IsNullOrEmpty(st.Title)) { if (Current != null) { Current = null; lastKey = null; Raise(); } return; }
            string key = st.Title + "|" + st.Artist;
            if (key == lastKey && Current != null)
            {
                st.Art = Current.Art;
                bool changed = Current.Playing != st.Playing;
                Current = st;
                if (changed) Raise();
                return;
            }
            lastKey = key;
            if (props.Thumbnail != null)
            {
                try
                {
                    var ras = await W(props.Thumbnail.OpenReadAsync());
                    using (ras)
                    {
                        var reader = new Windows.Storage.Streams.DataReader(ras.GetInputStreamAt(0));
                        uint n = await W(reader.LoadAsync((uint)Math.Min(ras.Size, 8 * 1024 * 1024)));
                        var bytes = new byte[n];
                        reader.ReadBytes(bytes);
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.DecodePixelWidth = 160;
                        bi.StreamSource = new MemoryStream(bytes);
                        bi.EndInit();
                        bi.Freeze();
                        st.Art = bi;
                    }
                }
                catch { }
            }
            Current = st;
            Raise();
        }

        static void Raise() { var h = Changed; if (h != null) h(); }

        // ---- o app que esta tocando: Source e o AUMID ("Spotify.exe", "Chrome", "MSEdge", pacote da Store...)
        public static bool Owns(string source, string exe, string aumid)
        {
            if (string.IsNullOrEmpty(source)) return false;
            if (string.Equals(source, aumid, StringComparison.OrdinalIgnoreCase)) return true;
            string name = Path.GetFileNameWithoutExtension(exe ?? "").ToLowerInvariant(), s = source.ToLowerInvariant();
            if (name.Length == 0) return false;
            if (s == "308046b0af4a39cb") return name == "firefox";
            if (s.EndsWith(".exe")) return Path.GetFileNameWithoutExtension(s) == name;
            if (s.Contains("!")) return name.Length > 3 && s.Contains(name);
            return s == name || s.StartsWith(name + ".");   // "Chrome.UserData.Profile1", "Chrome._crx_..." (YouTube Music instalado)
        }

        static AudioApp PlayerAudio()
        {
            if (Current == null) return null;
            string src = Current.Source;
            foreach (var a in Audio.Apps())
                if (Owns(src, a.Key, a.Icon != null && a.Icon.StartsWith("shell:AppsFolder\\") ? a.Icon.Substring(17) : null)) return a;
            return null;
        }

        public static bool Muted
        {
            get
            {
                if (App.RenderOnly) return false;
                var a = PlayerAudio();
                if (a != null) return a.Muted;
                float v; bool m;
                return Audio.Read(out v, out m) && m;
            }
        }

        // silencia so o player; sem achar a sessao dele, o som geral
        public static void ToggleMute()
        {
            var a = PlayerAudio();
            if (a != null) { a.Muted = !a.Muted; return; }
            float v; bool m;
            if (Audio.Read(out v, out m)) Audio.SetMuted(!m);
        }

        // traz a janela do Spotify, do navegador com o YouTube etc.; fechado na bandeja, abre o app de novo
        public static void OpenPlayer()
        {
            if (Current == null) return;
            string src = Current.Source, title = Current.Title;
            var wins = WindowTracker.Windows.FindAll(w => Owns(src, w.Exe, w.Aumid));
            var win = wins.Find(w => !string.IsNullOrEmpty(title) && (w.Title ?? "").IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0);
            if (win == null && wins.Count > 0) win = wins[0];
            if (win != null) { WindowTracker.Activate(win.Hwnd); return; }
            var app = AppIndex.FindByAumid(src);
            if (app != null) { AppIndex.Launch(app.Target); return; }
            var au = PlayerAudio();
            if (au != null && au.Icon != null) AppIndex.Open(au.Icon, null);
        }

        public static void PlayPause() { Do(0); }
        public static void Next() { Do(1); }
        public static void Previous() { Do(2); }

        static async void Do(int what)
        {
            try { await DoCore(what); }
            catch
            {
                // plano B: teclas de midia
                ushort vk = what == 0 ? (ushort)0xB3 : what == 1 ? (ushort)0xB0 : (ushort)0xB1;
                Native.SendKeys(vk, (ushort)(vk | 0x8000));
            }
            await Task.Delay(250);
            Poll();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task DoCore(int what)
        {
            if (manager == null) manager = await W(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var s = ((GlobalSystemMediaTransportControlsSessionManager)manager).GetCurrentSession();
            if (s == null) throw new InvalidOperationException();
            if (what == 0) await W(s.TryTogglePlayPauseAsync());
            else if (what == 1) await W(s.TrySkipNextAsync());
            else await W(s.TrySkipPreviousAsync());
        }
    }
}
