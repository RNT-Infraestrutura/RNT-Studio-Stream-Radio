namespace RntStudioStreamRadio.Core;

/// <summary>Calcula pico e RMS (dBFS) de blocos PCM s16le estéreo.</summary>
public sealed class AudioMeter
{
    public const double Piso = -90.0;

    public static double ToDb(double lin) => lin <= 0 ? Piso : Math.Max(Piso, 20.0 * Math.Log10(lin));

    /// <summary>Processa bytes s16le intercalados (L,R). Retorna (picoL, picoR, rmsL, rmsR) em dBFS.</summary>
    public static (double pL, double pR, double rL, double rR) Medir(ReadOnlySpan<byte> pcm)
    {
        int frames = pcm.Length / 4;
        if (frames == 0) return (Piso, Piso, Piso, Piso);
        double pkL = 0, pkR = 0, sqL = 0, sqR = 0;
        for (int i = 0; i < frames; i++)
        {
            short l = (short)(pcm[i * 4] | (pcm[i * 4 + 1] << 8));
            short r = (short)(pcm[i * 4 + 2] | (pcm[i * 4 + 3] << 8));
            double fl = l / 32768.0, fr = r / 32768.0;
            pkL = Math.Max(pkL, Math.Abs(fl));
            pkR = Math.Max(pkR, Math.Abs(fr));
            sqL += fl * fl;
            sqR += fr * fr;
        }
        return (ToDb(pkL), ToDb(pkR), ToDb(Math.Sqrt(sqL / frames)), ToDb(Math.Sqrt(sqR / frames)));
    }
}
