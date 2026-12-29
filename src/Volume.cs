using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Prisma
{
    // ------------------------------------------------------------------ Core Audio (volume geral e por app)
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float db, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float db);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        int GetChannelVolumeLevel(uint ch, out float db);
        int GetChannelVolumeLevelScalar(uint ch, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl);
        int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
        int GetSessionEnumerator(out IAudioSessionEnumerator list);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        int GetCount(out int count);
        int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        int GetState(out int state);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        int SetDisplayName(string name, ref Guid ctx);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        int SetIconPath(string path, ref Guid ctx);
        int GetGroupingParam(out Guid g);
        int SetGroupingParam(ref Guid g, ref Guid ctx);
        int RegisterAudioSessionNotification(IntPtr n);
        int UnregisterAudioSessionNotification(IntPtr n);
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        int SetMasterVolume(float level, ref Guid ctx);
        int GetMasterVolume(out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // Um app tocando som (todas as sessoes do mesmo processo/exe juntas: o Chrome abre varias).
    public class AudioApp
    {
        public string Key, Name, Icon;
        internal readonly List<ISimpleAudioVolume> Vols = new List<ISimpleAudioVolume>();
        public bool Active;

        public float Level
        {
            get { float v = 0; try { if (Vols.Count > 0) Vols[0].GetMasterVolume(out v); } catch { } return v; }
            set { var g = Guid.Empty; foreach (var x in Vols) try { x.SetMasterVolume(Math.Max(0, Math.Min(1, value)), ref g); } catch { } }
        }

        public bool Muted
        {
            get { bool m = false; try { if (Vols.Count > 0) Vols[0].GetMute(out m); } catch { } return m; }
            set { var g = Guid.Empty; foreach (var x in Vols) try { x.SetMute(value, ref g); } catch { } }
        }
    }

    public static class Audio
    {
        static readonly Guid IID_EndpointVolume = typeof(IAudioEndpointVolume).GUID;
        static readonly Guid IID_SessionManager2 = typeof(IAudioSessionManager2).GUID;
        const int eRender = 0, eMultimedia = 1, CLSCTX_ALL = 0x17;

        internal static IMMDevice Device()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            IMMDevice dev;
            return en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev) == 0 ? dev : null;
        }

        // o dispositivo padrao pode mudar (fone, HDMI): busca de novo a cada uso, e barato.
        // Sem ReleaseComObject: o Windows devolve o mesmo objeto do endpoint para todo o processo e o .NET
        // compartilha o RCW; liberar aqui quebrava quem guarda o endpoint (a Ilha le o volume numa thread propria)
        static IAudioEndpointVolume Endpoint()
        {
            try
            {
                var dev = Device();
                if (dev == null) { LogOnce("audio: sem dispositivo padrao"); return null; }
                Guid iid = IID_EndpointVolume;
                object o;
                int hr = dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o);
                if (hr != 0) { LogOnce("audio: Activate hr=0x" + hr.ToString("X8")); return null; }
                return (IAudioEndpointVolume)o;
            }
            catch (Exception ex) { LogOnce("audio endpoint: " + ex.GetType().Name + " " + ex.Message); return null; }
        }

        static readonly HashSet<string> logged = new HashSet<string>();
        static void LogOnce(string m) { if (logged.Add(m)) Log.Write(m); }

        public static bool Read(out float level, out bool muted)
        {
            level = 0; muted = false;
            var ep = Endpoint();
            if (ep == null) return false;
            try { ep.GetMasterVolumeLevelScalar(out level); ep.GetMute(out muted); return true; }
            catch (Exception ex) { LogOnce("audio ler: " + ex.GetType().Name + " " + ex.Message); return false; }
        }

        public static void SetLevel(float level)
        {
            var ep = Endpoint();
            if (ep == null) return;
            var g = Guid.Empty;
            try
            {
                ep.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(1, level)), ref g);
                bool m; ep.GetMute(out m);
                if (m && level > 0) ep.SetMute(false, ref g);
            }
            catch { }
        }

        public static void SetMuted(bool muted)
        {
            var ep = Endpoint();
            if (ep == null) return;
            var g = Guid.Empty;
            try { ep.SetMute(muted, ref g); } catch { }
        }

        public static List<AudioApp> Apps()
        {
            var res = new List<AudioApp>();
            try
            {
                var dev = Device();
                if (dev == null) return res;
                Guid iid = IID_SessionManager2;
                object o;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0) return res;
                var mgr = (IAudioSessionManager2)o;
                IAudioSessionEnumerator list;
                if (mgr.GetSessionEnumerator(out list) != 0) return res;
                int n; list.GetCount(out n);
                uint self = (uint)Process.GetCurrentProcess().Id;
                for (int i = 0; i < n; i++)
                {
                    IAudioSessionControl2 s;
                    if (list.GetSession(i, out s) != 0 || s == null) continue;
                    int state; s.GetState(out state);
                    if (state == 2) continue;                       // expirada
                    uint pid; s.GetProcessId(out pid);
                    bool system = s.IsSystemSoundsSession() == 0;
                    if (pid == self) continue;
                    string exe = system ? null : Native.ProcessPath(pid);
                    string key = system ? "#system" : (exe ?? ("pid:" + pid)).ToLowerInvariant();
                    var app = res.FirstOrDefault(a => a.Key == key);
                    if (app == null)
                    {
                        app = new AudioApp { Key = key };
                        if (system) app.Name = "Sons do sistema";
                        else
                        {
                            string aumid = Native.PackagedAumid(pid);
                            var entry = aumid != null ? AppIndex.FindByAumid(aumid) : null;
                            if (entry == null && exe != null) entry = AppIndex.FindByExe(exe);
                            app.Name = entry != null ? entry.Name : Friendly(exe, s);
                            app.Icon = aumid != null ? "shell:AppsFolder\\" + aumid : exe;
                        }
                        res.Add(app);
                    }
                    if (state == 1) app.Active = true;
                    var vol = s as ISimpleAudioVolume;
                    if (vol != null) app.Vols.Add(vol);
                }
            }
            catch (Exception ex) { Log.Write("audio apps: " + ex.Message); }
            // tocando agora primeiro; sons do sistema por ultimo
            return res.Where(a => a.Vols.Count > 0)
                      .OrderBy(a => a.Key == "#system").ThenByDescending(a => a.Active).ThenBy(a => a.Name).ToList();
        }

        static string Friendly(string exe, IAudioSessionControl2 s)
        {
            if (exe != null)
            {
                try
                {
                    var d = FileVersionInfo.GetVersionInfo(exe).FileDescription;
                    if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
                }
                catch { }
                return System.IO.Path.GetFileNameWithoutExtension(exe);
            }
            string name;
            if (s.GetDisplayName(out name) == 0 && !string.IsNullOrEmpty(name) && !name.StartsWith("@")) return name;
            return "App";
        }

        public static string Glyph(float level, bool muted)
        {
            if (muted || level <= 0.005) return "\uE74F";
            if (level < 0.34) return "\uE993";
            if (level < 0.67) return "\uE994";
            return "\uE995";
        }
    }

    // ------------------------------------------------------------------ slider fino (trilho + preenchimento + bolinha)
    public class MiniSlider : Grid
    {
        readonly Border fill = new Border();
        readonly Ellipse knob = new Ellipse { Width = 12, Height = 12, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        double value;
        public event Action<double> Changed;

        public MiniSlider(double v)
        {
            Height = 20;
            Background = Brushes.Transparent;   // area de clique maior que o trilho
            Cursor = Cursors.Hand;
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.B(0xFFFFFF, 38), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            fill.Height = 4; fill.CornerRadius = new CornerRadius(2); fill.Background = Theme.AccentLightBrush;
            fill.HorizontalAlignment = HorizontalAlignment.Left; fill.VerticalAlignment = VerticalAlignment.Center; fill.IsHitTestVisible = false;
            knob.Effect = Ui.Shadow(6, 1, 0.35);
            Children.Add(track); Children.Add(fill); Children.Add(knob);
            SizeChanged += delegate { Place(); };
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; CaptureMouse(); FromMouse(e.GetPosition(this).X); };
            MouseMove += delegate(object s, MouseEventArgs e) { if (IsMouseCaptured) FromMouse(e.GetPosition(this).X); };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ReleaseMouseCapture(); };
            MouseWheel += delegate(object s, MouseWheelEventArgs e) { e.Handled = true; Set(value + (e.Delta > 0 ? 0.04 : -0.04), true); };
            value = v;
        }

        public double Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); Place(); } }

        void FromMouse(double x)
        {
            double w = Math.Max(1, ActualWidth - 12);
            Set((x - 6) / w, true);
        }

        void Set(double v, bool notify)
        {
            value = Math.Max(0, Math.Min(1, v));
            Place();
            if (notify && Changed != null) Changed(value);
        }

        void Place()
        {
            double w = Math.Max(0, ActualWidth - 12);
            fill.Width = 6 + w * value;
            knob.Margin = new Thickness(w * value, 0, 0, 0);
        }
    }

    // ------------------------------------------------------------------ widget do Dock: alto-falante + nivel; clique abre o mixer
    public class VolumeWidget : DockWidget
    {
        readonly TextBlock glyph;
        readonly Border level;
        readonly double barW;
        float lastLevel = -1;
        bool lastMuted;

        public VolumeWidget(double h) : base("volume", Math.Round(h * 0.95), h)
        {
            glyph = Ui.Glyph("\uE995", h * 0.32, Theme.TextBrush);
            glyph.Margin = new Thickness(0, 0, 0, h * 0.1);
            barW = Math.Round(h * 0.42);
            var track = new Border { Width = barW, Height = 2.5, CornerRadius = new CornerRadius(1.25), Background = Theme.B(0xFFFFFF, 40), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, h * 0.2) };
            level = new Border { Height = 2.5, CornerRadius = new CornerRadius(1.25), Background = Theme.TextBrush, HorizontalAlignment = HorizontalAlignment.Left };
            track.Child = level;
            var g = new Grid();
            g.Children.Add(glyph);
            g.Children.Add(track);
            Child = g;
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenMixer(); };
            MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                e.Handled = true;
                float v; bool m;
                if (!Audio.Read(out v, out m)) return;
                Audio.SetLevel((float)Math.Round(v + (e.Delta > 0 ? 0.02 : -0.02), 2));
                Tick();
            };
            Tick();
        }

        public override void Compact() { Width = H; }   // ja e quase quadrado

        public override void Tick()
        {
            float v; bool m;
            if (!Audio.Read(out v, out m)) { glyph.Text = "\uE74F"; level.Width = 0; return; }
            if (Math.Abs(v - lastLevel) < 0.001 && m == lastMuted) return;
            lastLevel = v; lastMuted = m;
            glyph.Text = Audio.Glyph(v, m);
            glyph.Foreground = m ? Theme.SubBrush : Theme.TextBrush;
            level.Width = m ? 0 : barW * v;
        }

        void OpenMixer()
        {
            var apps = Audio.Apps();
            const double W = 300, RowH = 46;
            double listH = Math.Min(5, apps.Count) * RowH;
            double h = 104 + (apps.Count > 0 ? listH + 18 : 30);

            var root = new StackPanel { Margin = new Thickness(16, 14, 16, 12) };
            float mv; bool mm;
            Audio.Read(out mv, out mm);

            // geral
            var head = new Grid();
            head.Children.Add(Ui.Text("Volume", 13, Theme.TextBrush, FontWeights.SemiBold));
            var pct = Ui.Text(Pct(mv, mm), 12, Theme.SubBrush, FontWeights.Medium);
            pct.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(pct);
            root.Children.Add(head);
            var masterIcon = Ui.Glyph(Audio.Glyph(mv, mm), 15, Theme.TextBrush);
            var master = new MiniSlider(mv);
            var mrow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            mrow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            mrow.ColumnDefinitions.Add(new ColumnDefinition());
            var mbtn = Ui.Button(masterIcon, 8, Brushes.Transparent, Theme.B(0xFFFFFF, 26), delegate
            {
                float v; bool m; Audio.Read(out v, out m);
                Audio.SetMuted(!m);
                masterIcon.Text = Audio.Glyph(v, !m); pct.Text = Pct(v, !m); Tick();
            });
            mbtn.Width = 26; mbtn.Height = 26; mbtn.HorizontalAlignment = HorizontalAlignment.Left;
            mrow.Children.Add(mbtn);
            Grid.SetColumn(master, 1);
            mrow.Children.Add(master);
            master.Changed += delegate(double v) { Audio.SetLevel((float)v); masterIcon.Text = Audio.Glyph((float)v, false); pct.Text = Pct((float)v, false); Tick(); };
            root.Children.Add(mrow);

            // por app
            root.Children.Add(new Border { Height = 1, Background = Theme.B(0xFFFFFF, 22), Margin = new Thickness(0, 12, 0, 8) });
            if (apps.Count == 0)
                root.Children.Add(Ui.Text("Nenhum app tocando som", 12, Theme.WeakBrush, FontWeights.Normal));
            else
            {
                var list = new StackPanel();
                foreach (var a in apps) list.Children.Add(AppRow(a, RowH));
                root.Children.Add(new ScrollViewer { Content = list, MaxHeight = listH, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            }
            ShowPopup(root, W, h);
        }

        static string Pct(float v, bool m) { return m ? "Mudo" : (int)Math.Round(v * 100) + "%"; }

        static FrameworkElement AppRow(AudioApp a, double rowH)
        {
            var g = new Grid { Height = rowH };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            FrameworkElement iconEl;
            if (a.Icon != null)
            {
                var img = new Image { Width = 20, Height = 20 };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                Icons.GetAsync(a.Icon, 64, Icons.ICONONLY, delegate(ImageSource src) { img.Source = src; });
                iconEl = img;
            }
            else iconEl = Ui.Glyph("\uE7F3", 15, Theme.TextBrush);
            Action toggle = null;
            var btn = Ui.Button(iconEl, 8, Brushes.Transparent, Theme.B(0xFFFFFF, 26), delegate { if (toggle != null) toggle(); });
            btn.Width = 26; btn.Height = 26; btn.HorizontalAlignment = HorizontalAlignment.Left; btn.VerticalAlignment = VerticalAlignment.Center;
            btn.ToolTip = "Silenciar / ativar";
            g.Children.Add(btn);

            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var top = new Grid();
            var name = Ui.Text(a.Name, 11.5, a.Active ? Theme.TextBrush : Theme.SubBrush, FontWeights.Medium);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.Margin = new Thickness(0, 0, 40, 0);
            top.Children.Add(name);
            bool muted = a.Muted;
            float lv = a.Level;
            var pct = Ui.Text(Pct(lv, muted), 11, Theme.WeakBrush, FontWeights.Normal);
            pct.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(pct);
            col.Children.Add(top);
            var slider = new MiniSlider(lv) { Height = 16 };
            col.Children.Add(slider);
            Grid.SetColumn(col, 1);
            g.Children.Add(col);

            iconEl.Opacity = muted ? 0.4 : 1;
            slider.Changed += delegate(double v)
            {
                a.Level = (float)v;
                if (a.Muted && v > 0) { a.Muted = false; iconEl.Opacity = 1; }
                pct.Text = Pct((float)v, false);
            };
            toggle = delegate
            {
                bool m = !a.Muted;
                a.Muted = m;
                iconEl.Opacity = m ? 0.4 : 1;
                pct.Text = Pct(a.Level, m);
            };
            return g;
        }
    }
}
