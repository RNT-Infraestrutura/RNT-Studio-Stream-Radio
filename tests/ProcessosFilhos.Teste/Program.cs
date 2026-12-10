// Uso: ProcessosFilhos.Teste <job|sem-job> <caminho do ffmpeg.exe>
// Inicia um FFmpeg que roda sem parar (silêncio gerado, saída descartada), imprime o PID dele e fica vigiando.
// O CI mata este processo à força e confere: com "job" o FFmpeg tem de morrer junto; com "sem-job" (controle) não.
// Se o FFmpeg sair sozinho antes disso, imprime o código e as mensagens dele (diagnóstico).
using System.Diagnostics;
using System.Text;
using RntStudioStreamRadio.Core;

var psi = new ProcessStartInfo(args[1])
{
    UseShellExecute = false,
    CreateNoWindow = true,
    RedirectStandardInput = true,    // entrada própria e aberta: o FFmpeg não recebe EOF
    RedirectStandardError = true,
};
foreach (var a in new[] { "-hide_banner", "-nostdin", "-loglevel", "warning", "-re", "-f", "lavfi", "-i", "anullsrc", "-f", "null", "-" })
    psi.ArgumentList.Add(a);
var erros = new StringBuilder();
var p = new Process { StartInfo = psi };
p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (erros) erros.AppendLine(e.Data); };
p.Start();
p.BeginErrorReadLine();
if (args[0] == "job") ProcessosFilhos.Vincular(p);
Console.WriteLine(p.Id);
p.WaitForExit();
lock (erros) Console.WriteLine($"ffmpeg saiu sozinho com código {p.ExitCode}: {erros}");
Thread.Sleep(Timeout.Infinite);
