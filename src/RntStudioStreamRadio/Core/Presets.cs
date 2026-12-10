using System.Reflection;
using System.Text.Json;

namespace RntStudioStreamRadio.Core;

/// <summary>Presets das rádios, embutidos no executável a partir de Assets/presets.json.
/// Sem passphrase e sem servidor: os dois são digitados no app e ficam só no config.json da máquina.</summary>
public sealed class RadioPreset
{
    public string Codigo { get; set; } = "";
    public string Nome { get; set; } = "";
    public string DispositivoAudio { get; set; } = "";
    public int Porta { get; set; }
    public string StreamId { get; set; } = "";
    public string Bitrate { get; set; } = "128k";
    public int SampleRate { get; set; } = 48000;
    public int Canais { get; set; } = 2;
    public int LatenciaMs { get; set; } = 2000;
    public int AudioBufferMs { get; set; } = 200;
    public string? Observacao { get; set; }

    public override string ToString() => $"{Nome} ({Codigo})";

    public void AplicarEm(AppConfig c)
    {
        c.Codigo = Codigo;
        c.Nome = Nome;
        c.Porta = Porta;
        c.StreamId = StreamId;
        c.Bitrate = Bitrate;
        c.SampleRate = SampleRate;
        c.Canais = Canais;
        c.LatenciaMs = LatenciaMs;
        c.AudioBufferMs = AudioBufferMs;
        // Dispositivo do preset é só sugestão; o real é escolhido na lista.
        if (string.IsNullOrWhiteSpace(c.DispositivoAudio)) c.DispositivoAudio = DispositivoAudio;
    }

    public static List<RadioPreset> CarregarEmbutidos()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("presets.json");
        if (s == null) return new();
        return JsonSerializer.Deserialize<List<RadioPreset>>(s) ?? new();
    }
}
