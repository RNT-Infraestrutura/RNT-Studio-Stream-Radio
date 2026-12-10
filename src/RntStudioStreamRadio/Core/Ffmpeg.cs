using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RntStudioStreamRadio.Core;

public static class Ffmpeg
{
    /// <summary>ffmpeg.exe embutido na pasta do app (ffmpeg\ffmpeg.exe); se não existir, usa o do PATH.</summary>
    public static string ExePath
    {
        get
        {
            var local = Path.Combine(AppContext.BaseDirectory, "ffmpeg", OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            return File.Exists(local) ? local : "ffmpeg";
        }
    }

    public static string Versao()
    {
        try
        {
            var (_, so, _) = Run(new[] { "-hide_banner", "-version" }, 5000);
            return so.Split('\n').FirstOrDefault()?.Trim() ?? "desconhecida";
        }
        catch (Exception ex) { return $"não encontrado ({ex.Message})"; }
    }

    /// <summary>Lista as entradas de áudio DirectShow, como em: ffmpeg -list_devices true -f dshow -i dummy</summary>
    public static List<string> ListarDispositivosAudio()
    {
        var (_, _, se) = Run(new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" }, 15000);
        return ParseDispositivos(se);
    }

    // Formato atual: [dshow @ 000001] "Microphone (USB Audio CODEC )" (audio)
    private static readonly Regex DevRegex = new("\"(?<n>[^\"]+)\"\\s+\\(audio\\)", RegexOptions.Compiled);

    public static List<string> ParseDispositivos(string saida) =>
        DevRegex.Matches(saida).Select(m => m.Groups["n"].Value).Distinct().ToList();

    private static (int code, string stdout, string stderr) Run(IEnumerable<string> args, int timeoutMs)
    {
        var psi = new ProcessStartInfo(ExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        ProcessosFilhos.Vincular(p);
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } }
        return (p.HasExited ? p.ExitCode : -1, so.Result, se.Result);
    }

    // ------------------------------------------------------------------

    public const int MeterSampleRate = 16000;

    /// <summary>URL SRT. Atenção: no FFmpeg o parâmetro latency é em MICROSSEGUNDOS.</summary>
    public static string MontarUrlSrt(AppConfig c, bool mascararSenha = false)
    {
        var pass = c.GetPassphrase();
        var q = new List<string>
        {
            "mode=caller",
            "streamid=" + Uri.EscapeDataString(c.StreamId),
            "latency=" + (c.LatenciaMs * 1000L).ToString(CultureInfo.InvariantCulture),
            "connect_timeout=5000",              // ms
            "timeout=5000000",                   // µs: erro se a rede travar por 5 s
        };
        if (pass.Length > 0)
        {
            q.Add("passphrase=" + (mascararSenha ? "******" : Uri.EscapeDataString(pass)));
            q.Add("pbkeylen=16");
        }
        return $"srt://{c.Servidor}:{c.Porta}?{string.Join("&", q)}";
    }

    /// <summary>
    /// Monta os argumentos. Uma captura alimenta duas saídas:
    ///  - [enc]: AAC em MPEG-TS para o Titan via SRT (omitida no modo "monitorar");
    ///  - [vu] : PCM 16 kHz no stdout, usado pelo medidor de modulação.
    /// O progresso (-progress) sai no stderr em linhas chave=valor.
    /// </summary>
    public static List<string> MontarArgs(AppConfig c, bool somenteMonitor, string inputFormat = "dshow", string? inputOverride = null)
    {
        var a = new List<string>
        {
            "-hide_banner", "-nostdin", "-nostats", "-loglevel", "warning",
            "-progress", "pipe:2", "-stats_period", "1",
        };

        if (inputFormat == "dshow")
        {
            // Sem -thread_queue_size: desde o FFmpeg 9 ele é só opção de saída e, na entrada, o FFmpeg recusa abrir o dispositivo.
            a.AddRange(new[] { "-f", "dshow", "-audio_buffer_size", c.AudioBufferMs.ToString(CultureInfo.InvariantCulture),
                               "-rtbufsize", "32M", "-i", "audio=" + c.DispositivoAudio });
        }
        else
        {
            // usado em testes (ex.: -f lavfi -i sine)
            a.AddRange(new[] { "-re", "-f", inputFormat, "-i", inputOverride ?? "" });
        }

        var vu = $"aresample={MeterSampleRate},aformat=sample_fmts=s16:channel_layouts=stereo";
        if (somenteMonitor)
        {
            a.AddRange(new[] { "-filter_complex", $"[0:a]{vu}[vu]" });
        }
        else
        {
            a.AddRange(new[] { "-filter_complex", $"[0:a]aresample=async=1,asplit=2[enc][m];[m]{vu}[vu]" });
            a.AddRange(new[]
            {
                "-map", "[enc]", "-c:a", "aac", "-b:a", c.Bitrate, "-ar", c.SampleRate.ToString(CultureInfo.InvariantCulture),
                "-ac", c.Canais.ToString(CultureInfo.InvariantCulture), "-aac_coder", "twoloop",
                "-max_muxing_queue_size", "4096", "-f", "mpegts", MontarUrlSrt(c),
            });
        }
        a.AddRange(new[] { "-map", "[vu]", "-f", "s16le", "pipe:1" });
        return a;
    }

    /// <summary>Linha de comando para exibir no log, com a senha mascarada.</summary>
    public static string ParaLog(IEnumerable<string> args, AppConfig c)
    {
        var real = MontarUrlSrt(c);
        var mask = MontarUrlSrt(c, true);
        return string.Join(" ", args.Select(x => x == real ? mask : x).Select(x => x.Contains(' ') ? $"\"{x}\"" : x));
    }
}
