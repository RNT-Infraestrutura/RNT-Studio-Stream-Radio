// Uso: ProcessosFilhos.Teste <job|sem-job> <caminho do ffmpeg.exe>
// Inicia um FFmpeg que roda sem parar (silêncio gerado, saída descartada), imprime o PID dele e fica esperando.
// O CI mata este processo à força e confere: com "job" o FFmpeg tem de morrer junto; com "sem-job" (controle) não.
using System.Diagnostics;
using RntStudioStreamRadio.Core;

var psi = new ProcessStartInfo(args[1]) { UseShellExecute = false, CreateNoWindow = true };
foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-re", "-f", "lavfi", "-i", "anullsrc", "-f", "null", "-" })
    psi.ArgumentList.Add(a);
var p = Process.Start(psi)!;
if (args[0] == "job") ProcessosFilhos.Vincular(p);
Console.WriteLine(p.Id);
Thread.Sleep(Timeout.Infinite);
