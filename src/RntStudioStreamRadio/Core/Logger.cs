namespace RntStudioStreamRadio.Core;

public enum LogLevel { Info, Ok, Warn, Error, Ffmpeg }

/// <summary>Log em arquivo diário (%ProgramData%\RNT Studio Stream Radio\logs) + evento para a janela.</summary>
public static class Logger
{
    private static readonly object Lock = new();
    private const int DiasRetencao = 30;

    public static event Action<DateTime, LogLevel, string>? Message;

    /// <summary>Início do nome do arquivo diário. O modo agendado usa outro arquivo para não disputar o do app aberto.</summary>
    public static string Prefixo { get; set; } = "stream";

    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Ok(string msg) => Write(LogLevel.Ok, msg);
    public static void Warn(string msg) => Write(LogLevel.Warn, msg);
    public static void Error(string msg) => Write(LogLevel.Error, msg);
    public static void Ffmpeg(string msg) => Write(LogLevel.Ffmpeg, msg);

    public static void Write(LogLevel level, string msg)
    {
        var now = DateTime.Now;
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(AppConfig.LogDir);
                var file = Path.Combine(AppConfig.LogDir, $"{Prefixo}-{now:yyyyMMdd}.log");
                // UTF-8 com BOM (gravado só quando o arquivo é novo): o PowerShell 5.1 e o Bloco de Notas leem os acentos certo
                File.AppendAllText(file, $"{now:yyyy-MM-dd HH:mm:ss} [{level.ToString().ToUpperInvariant()}] {msg}{Environment.NewLine}", System.Text.Encoding.UTF8);
            }
        }
        catch { /* log nunca derruba o app */ }
        Message?.Invoke(now, level, msg);
    }

    public static void LimparAntigos()
    {
        try
        {
            if (!Directory.Exists(AppConfig.LogDir)) return;
            foreach (var f in Directory.GetFiles(AppConfig.LogDir, "*-*.log"))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-DiasRetencao)) File.Delete(f);
        }
        catch { }
    }
}
