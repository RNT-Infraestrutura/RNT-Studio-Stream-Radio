using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RntStudioStreamRadio.Core;

/// <summary>Configuração da estação. Fica em %ProgramData%\RNT Studio Stream Radio\config.json.</summary>
public sealed class AppConfig
{
    public string Codigo { get; set; } = "";
    public string Nome { get; set; } = "";
    public string DispositivoAudio { get; set; } = "";
    public string Servidor { get; set; } = "";   // digitado no app; não vem nos presets
    public int Porta { get; set; } = 50000;
    public string StreamId { get; set; } = "";

    /// <summary>Passphrase SRT criptografada com DPAPI (escopo da máquina). Nunca em texto puro no disco.</summary>
    public string PassphraseProtegida { get; set; } = "";

    public string Bitrate { get; set; } = "128k";
    public int SampleRate { get; set; } = 48000;
    public int Canais { get; set; } = 2;
    /// <summary>Latência SRT em milissegundos (convertida para microssegundos na URL do FFmpeg).</summary>
    public int LatenciaMs { get; set; } = 2000;
    public int AudioBufferMs { get; set; } = 200;

    public bool TransmitirAoAbrir { get; set; } = false;
    /// <summary>Reconecta sozinho após queda, sem limite de tentativas (espera 1, 2, 5, 10, 15 s).</summary>
    public bool ReconexaoAutomatica { get; set; } = true;
    public bool VerificarAtualizacoes { get; set; } = true;   // consulta o GitHub ao abrir e a cada 6 h; nunca instala sozinho
    /// <summary>"escuro" (padrão) ou "claro". Vale para todos os usuários desta máquina.</summary>
    public string Tema { get; set; } = "escuro";
    /// <summary>Instala sozinho a versão nova no horário abaixo (tarefa agendada "Atualizar", que roda como SYSTEM).</summary>
    public bool InstalarAutomaticamente { get; set; } = false;
    /// <summary>Horário local "HH:mm". A tarefa roda a cada 15 min e só instala na janela [horário, horário + 15 min).</summary>
    public string HorarioAtualizacao { get; set; } = "03:00";
    public int SilencioLimiteDb { get; set; } = -50;
    public int SilencioSegundos { get; set; } = 15;

    // ---------------------------------------------------------------

    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RNT Studio Stream Radio");

    public static string ConfigPath => Path.Combine(DataDir, "config.json");
    public static string LogDir => Path.Combine(DataDir, "logs");

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RntStudioStreamRadio/v1");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath)) ?? new AppConfig();
        }
        catch (Exception ex)
        {
            Logger.Warn($"Falha ao ler configuração ({ex.Message}); usando padrão.");
        }
        return new AppConfig();
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        var tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, ConfigPath, overwrite: true);
    }

    public void SetPassphrase(string plain)
    {
        if (string.IsNullOrEmpty(plain)) { PassphraseProtegida = ""; return; }
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.LocalMachine);
        PassphraseProtegida = Convert.ToBase64String(data);
    }

    public string GetPassphrase()
    {
        if (string.IsNullOrEmpty(PassphraseProtegida)) return "";
        try
        {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(PassphraseProtegida), Entropy, DataProtectionScope.LocalMachine);
            return Encoding.UTF8.GetString(data);
        }
        catch
        {
            Logger.Error("Não foi possível descriptografar a passphrase (config copiada de outra máquina?). Digite novamente.");
            return "";
        }
    }

    /// <summary>Retorna a lista de problemas que impedem iniciar a transmissão.</summary>
    public List<string> Validar()
    {
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(DispositivoAudio)) erros.Add("Selecione o dispositivo de áudio.");
        if (string.IsNullOrWhiteSpace(Servidor)) erros.Add("Informe o servidor.");
        if (Porta is < 1 or > 65535) erros.Add("Porta inválida.");
        if (string.IsNullOrWhiteSpace(StreamId)) erros.Add("Informe o Stream ID.");
        var pass = GetPassphrase();
        if (pass.Length is > 0 and (< 10 or > 79)) erros.Add("A passphrase SRT precisa ter de 10 a 79 caracteres.");
        if (LatenciaMs is < 20 or > 8000) erros.Add("Latência deve ficar entre 20 e 8000 ms.");
        return erros;
    }
}
