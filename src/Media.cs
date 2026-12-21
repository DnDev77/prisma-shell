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
