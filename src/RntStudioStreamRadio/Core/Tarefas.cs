using System.Diagnostics;
using System.Security;
using System.Text;

namespace RntStudioStreamRadio.Core;

/// <summary>
/// Tarefas do Agendador do Windows usadas pela atualização automática. Chamado pelo instalador (já como administrador):
///   RntStudioStreamRadio.exe --registrar-tarefas
/// "Atualizar": SYSTEM, a cada 15 min, roda este exe com --atualizacao-agendada (sai na hora fora do horário escolhido).
/// "Reabrir":   sem gatilho; abre o app na sessão de quem estiver logado (grupo Usuários, sem privilégio).
/// O XML vai em UTF-16, que é o que o schtasks /XML espera; a saída do schtasks vai para logs\instalacao-AAAAMMDD.log.
/// </summary>
public static class Tarefas
{
    public const string ArgumentoRegistrar = "--registrar-tarefas";
    public const string Pasta = @"RNT Studio Stream Radio\";

    public static int Registrar()
    {
        Logger.Prefixo = "instalacao";
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("caminho do executável desconhecido");
        int falhas = 0;
        falhas += Criar(Pasta + "Atualizar", Xml(
            gatilhos:
                "  <Triggers>\r\n    <CalendarTrigger>\r\n" +
                "      <Repetition><Interval>PT15M</Interval><Duration>P1D</Duration><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>\r\n" +
                "      <StartBoundary>2026-01-01T00:00:00</StartBoundary>\r\n      <Enabled>true</Enabled>\r\n" +
                "      <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>\r\n    </CalendarTrigger>\r\n  </Triggers>\r\n",
            principal: "<UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel>",
            exe: exe, argumentos: AtualizacaoAgendada.Argumento, limite: "PT1H",
            descricao: "Instala a versão nova do RNT Studio Stream Radio no horário escolhido no app (se a opção estiver ligada)."));
        falhas += Criar(Pasta + "Reabrir", Xml(
            gatilhos: "",
            principal: "<GroupId>S-1-5-32-545</GroupId><RunLevel>LeastPrivilege</RunLevel>",
            exe: exe, argumentos: null, limite: "PT0S",   // PT0S: sem limite (senão o Windows encerraria o app depois de 72 h)
            descricao: "Reabre o RNT Studio Stream Radio na sessão do usuário logado depois de uma atualização automática."));
        return falhas == 0 ? 0 : 1;
    }

    private static string Xml(string gatilhos, string principal, string exe, string? argumentos, string limite, string descricao) =>
        "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
        "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
        $"  <RegistrationInfo>\r\n    <Author>RNT Studio Stream Radio</Author>\r\n    <Description>{SecurityElement.Escape(descricao)}</Description>\r\n  </RegistrationInfo>\r\n" +
        gatilhos +
        $"  <Principals>\r\n    <Principal id=\"Author\">{principal}</Principal>\r\n  </Principals>\r\n" +
        "  <Settings>\r\n" +
        "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
        "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
        "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
        "    <StartWhenAvailable>false</StartWhenAvailable>\r\n" +
        "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
        "    <Enabled>true</Enabled>\r\n" +
        $"    <ExecutionTimeLimit>{limite}</ExecutionTimeLimit>\r\n" +
        "  </Settings>\r\n" +
        "  <Actions Context=\"Author\">\r\n    <Exec>\r\n" +
        $"      <Command>{SecurityElement.Escape(exe)}</Command>\r\n" +
        (argumentos is null ? "" : $"      <Arguments>{SecurityElement.Escape(argumentos)}</Arguments>\r\n") +
        "    </Exec>\r\n  </Actions>\r\n</Task>\r\n";

    private static int Criar(string nome, string xml)
    {
        var arquivo = Path.Combine(Path.GetTempPath(), $"rnt-tarefa-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(arquivo, xml, Encoding.Unicode);   // UTF-16 LE com BOM
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                $"/Create /F /TN \"{nome}\" /XML \"{arquivo}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            var erro = p.StandardError.ReadToEndAsync();
            var saida = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            var texto = (saida + " " + erro.Result).Trim();
            if (p.ExitCode == 0) { Logger.Ok($"Tarefa agendada criada: {nome}"); return 0; }
            Logger.Error($"Falha ao criar a tarefa agendada {nome} (código {p.ExitCode}): {texto}");
            return 1;
        }
        catch (Exception ex)
        {
            Logger.Error($"Falha ao criar a tarefa agendada {nome}: {ex.Message}");
            return 1;
        }
        finally
        {
            try { File.Delete(arquivo); } catch { }
        }
    }
}
