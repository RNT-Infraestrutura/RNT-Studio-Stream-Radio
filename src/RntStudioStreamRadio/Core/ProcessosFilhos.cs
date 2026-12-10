using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RntStudioStreamRadio.Core;

/// <summary>
/// Garante que o FFmpeg não fique rodando sozinho quando o app morre (fechado à força, travou, Gerenciador de
/// Tarefas, desinstalação). Usa um Job Object do Windows com JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE: o handle do job
/// pertence a este processo; quando ele termina, de qualquer jeito, o Windows fecha o handle e encerra todo
/// processo que está no job. Só o FFmpeg entra no job (o instalador da atualização NÃO pode entrar: ele fecha o app).
/// https://learn.microsoft.com/windows/win32/procthread/job-objects
/// </summary>
public static class ProcessosFilhos
{
    public const string ArgumentoEncerrarFfmpeg = "--encerrar-ffmpeg";

    private static readonly Lazy<IntPtr> Job = new(CriarJob);

    /// <summary>Põe o processo no job. Falha só é registrada: a transmissão segue mesmo sem a proteção.</summary>
    public static void Vincular(Process p)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var job = Job.Value;
            if (job == IntPtr.Zero || (!AssignProcessToJobObject(job, p.Handle) && !p.HasExited))
                Logger.Warn($"Não foi possível vincular o FFmpeg ao app (erro {Marshal.GetLastWin32Error()}); se o app for fechado à força, ele pode continuar rodando.");
        }
        catch (Exception ex) { Logger.Warn("Não foi possível vincular o FFmpeg ao app: " + ex.Message); }
    }

    private static IntPtr CriarJob()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return IntPtr.Zero;
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        int tamanho = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var ptr = Marshal.AllocHGlobal(tamanho);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ptr, (uint)tamanho))
            {
                Logger.Warn($"Não foi possível configurar o vínculo do FFmpeg com o app (erro {Marshal.GetLastWin32Error()}).");
                CloseHandle(job);
                return IntPtr.Zero;
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
        return job;   // nunca fechado de propósito: fecha quando o processo do app termina
    }

    /// <summary>
    /// Usado pela desinstalação (administrador): encerra os ffmpeg.exe que rodam da pasta deste app, em qualquer
    /// sessão, sem tocar em outros ffmpeg da máquina. Substitui o PowerShell que fazia isso.
    /// </summary>
    public static int EncerrarFfmpegDoApp()
    {
        Logger.Prefixo = "instalacao";
        var pasta = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "ffmpeg")) + Path.DirectorySeparatorChar;
        int encerrados = 0, falhas = 0;
        foreach (var p in Process.GetProcessesByName("ffmpeg"))
        {
            using (p)
            {
                var caminho = CaminhoDoExecutavel(p.Id);
                if (caminho is null || !caminho.StartsWith(pasta, StringComparison.OrdinalIgnoreCase)) continue;
                try { p.Kill(); p.WaitForExit(5000); encerrados++; }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    if (!p.HasExited) { falhas++; Logger.Warn($"Não foi possível encerrar o FFmpeg (PID {p.Id}): {ex.Message}"); }
                }
            }
        }
        Logger.Info($"Desinstalação: {encerrados} FFmpeg do app encerrado(s).");
        return falhas == 0 ? 0 : 1;
    }

    /// <summary>Caminho completo do exe de um processo (funciona para processos de outras sessões, como administrador).</summary>
    public static string? CaminhoDoExecutavel(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString(0, n) : null;
        }
        finally { CloseHandle(h); }
    }

    // ---------------------------------------------------------------- Win32

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpInfo, uint cbInfo);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr h);
}
