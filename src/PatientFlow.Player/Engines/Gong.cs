using System.Media;

namespace PatientFlow.Player.Engines;

/// <summary>Gong pri vyvolaní: dva tóny vygenerované do WAV v pamäti (bez súboru).</summary>
public static class Gong
{
    private static readonly Lazy<byte[]> Wav = new(Build);

    public static void Play()
    {
        try
        {
            using var ms = new MemoryStream(Wav.Value);
            using var p = new SoundPlayer(ms);
            p.Play();
        }
        catch { /* bez zvukovej karty */ }
    }

    private static byte[] Build()
    {
        const int rate = 22050;
        var tones = new[] { (659.0, 0.0), (523.0, 0.45) };
        var samples = new short[(int)(rate * 2.0)];
        foreach (var (f, start) in tones)
        {
            var s0 = (int)(start * rate);
            for (var i = 0; i < rate * 1.4 && s0 + i < samples.Length; i++)
            {
                var t = i / (double)rate;
                var env = Math.Exp(-3 * t) * Math.Min(1, t * 50);
                samples[s0 + i] += (short)(Math.Sin(2 * Math.PI * f * t) * env * 9000);
            }
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }
}
