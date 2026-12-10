using System.Globalization;

namespace RntStudioStreamRadio.Core;

/// <summary>
/// Modo sem janela, chamado pela tarefa agendada "RNT Studio Stream Radio\Atualizar" (SYSTEM, a cada 15 min):
///   RntStudioStreamRadio.exe --atualizacao-agendada
/// Fora do horário escolhido, ou com a opção desligada, sai na hora, sem acessar a rede.
/// No horário, se houver versão nova no GitHub, baixa, confere o SHA-256 e instala em modo silencioso.
/// O app aberto fecha a pedido do instalador e é reaberto pela tarefa "Reabrir"; se estava no ar, volta a transmitir.
/// </summary>
public static class AtualizacaoAgendada
{
    public const string Argumento = "--atualizacao-agendada";
    public static readonly TimeSpan Janela = TimeSpan.FromMinutes(15);   // igual ao intervalo da tarefa

    public static bool HorarioValido(string? texto, out TimeSpan hora) =>
        TimeSpan.TryParseExact(texto?.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out hora) && hora < TimeSpan.FromDays(1);

    /// <summary>Está dentro de [horário, horário + 15 min)? Considera a virada da meia-noite.</summary>
    public static bool DentroDaJanela(TimeSpan hora, DateTime agora)
    {
        var dif = agora.TimeOfDay - hora;
        if (dif < TimeSpan.Zero) dif += TimeSpan.FromDays(1);
        return dif < Janela;
    }

    public static int Executar()
    {
        Logger.Prefixo = "agendada";
        // Como SYSTEM, o LocalAppData fica em C:\Windows\System32\config\systemprofile. O Setup do Inno é 32 bits e o
        // Windows redireciona o System32 de programas 32 bits para SysWOW64: o Setup não acha o próprio arquivo e sai
        // com código 1 ("falhou ao inicializar"). A pasta do app em Program Files resolve e só administrador altera,
        // o que importa para um processo SYSTEM que vai executar o arquivo baixado.
        Updater.Pasta = Path.Combine(AppContext.BaseDirectory, "updates");
        try
        {
            var cfg = AppConfig.Load();
            if (!cfg.InstalarAutomaticamente || !HorarioValido(cfg.HorarioAtualizacao, out var hora) || !DentroDaJanela(hora, DateTime.Now))
                return 0;

            Logger.Info($"Horário da atualização automática ({cfg.HorarioAtualizacao}). Versão instalada: {Updater.Atual.ToString(3)}.");
            var u = Updater.VerificarAsync().GetAwaiter().GetResult();
            if (u is null) { Logger.Info("Nenhuma versão nova."); return 0; }

            Logger.Info($"Baixando a versão {u.Versao.ToString(3)}…");
            var setup = Updater.BaixarAsync(u, null).GetAwaiter().GetResult();
            Logger.Ok($"Download conferido (SHA-256). Instalando a versão {u.Versao.ToString(3)}.");
            using var instalador = Updater.Instalar(setup, u.Sha256, agendada: true);
            if (!instalador.WaitForExit(TimeSpan.FromMinutes(30)))
            {
                Logger.Warn("O instalador ainda não terminou após 30 min; deixando-o seguir.");
                return 0;
            }
            var codigo = instalador.ExitCode;
            if (codigo == 0) Logger.Ok($"Versão {u.Versao.ToString(3)} instalada.");
            else Logger.Error($"O instalador terminou com código {codigo}. Veja logs\\atualizacao-*.log.");
            return codigo;
        }
        catch (Exception ex)
        {
            Logger.Error("Atualização automática falhou: " + ex.Message);
            return 1;
        }
    }
}
