using System;
using System.Collections.Generic;
using System.IO;
using System.Media;

namespace Prisma
{
    // Sons sutis da interface, sintetizados na hora (nada de arquivos .wav): abrir, aviso, concluido, erro.
    public static class Sounds
    {
        static readonly Dictionary<string, SoundPlayer> cache = new Dictionary<string, SoundPlayer>();
        static DateTime last = DateTime.MinValue;

        public static void Play(string name)
        {
            if (!Config.S.UiSounds || App.RenderOnly || Modes.Current == "game" || Config.S.DoNotDisturb || Alarms.Ringing != null) return;
            if ((DateTime.Now - last).TotalMilliseconds < 120) return;
            last = DateTime.Now;
            try
            {
                SoundPlayer p;
                if (!cache.TryGetValue(name, out p))
                {
                    var data = Make(name);
                    if (data == null) return;
                    p = new SoundPlayer(new MemoryStream(data));
                    p.Load();
                    cache[name] = p;
                }
                p.Play();
            }
            catch (Exception ex) { Log.Write("som: " + ex.Message); }
        }

        // notas: frequencia (Hz), inicio (s), duracao (s), volume
        static byte[] Make(string name)
        {
            double[][] n;
            switch (name)
            {
                case "open": n = new[] { new[] { 1174.7, 0, 0.09, 0.07 }, new[] { 1568.0, 0.035, 0.12, 0.05 } }; break;
                case "notice": n = new[] { new[] { 880.0, 0, 0.42, 0.09 }, new[] { 1318.5, 0.09, 0.5, 0.075 } }; break;
                case "done": n = new[] { new[] { 1046.5, 0, 0.4, 0.07 }, new[] { 1318.5, 0.075, 0.4, 0.065 }, new[] { 1568.0, 0.15, 0.55, 0.06 } }; break;
                case "error": n = new[] { new[] { 415.3, 0, 0.26, 0.10 }, new[] { 329.6, 0.13, 0.38, 0.10 } }; break;
                default: return null;
            }
            const int rate = 22050;
            double total = 0;
            foreach (var x in n) total = Math.Max(total, x[1] + x[2]);
            int count = (int)(total * rate) + 200;
            var buf = new double[count];
            foreach (var x in n)
            {
                int s0 = (int)(x[1] * rate), len = (int)(x[2] * rate);
                for (int i = 0; i < len && s0 + i < count; i++)
                {
                    double t = i / (double)rate;
                    double env = Math.Min(1, t / 0.006) * Math.Exp(-t * 7.5 / x[2]);
                    double v = Math.Sin(2 * Math.PI * x[0] * t) + 0.18 * Math.Sin(4 * Math.PI * x[0] * t) + 0.05 * Math.Sin(6 * Math.PI * x[0] * t);
                    buf[s0 + i] += v * env * x[3];
                }
            }
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            w.Write(36 + count * 2);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            w.Write(count * 2);
            foreach (var v in buf) w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32000));
            w.Flush();
            return ms.ToArray();
        }
    }
}
