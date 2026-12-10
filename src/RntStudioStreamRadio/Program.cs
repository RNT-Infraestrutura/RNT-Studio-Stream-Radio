using RntStudioStreamRadio.Core;
using RntStudioStreamRadio.UI;

namespace RntStudioStreamRadio;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Uma instância por máquina: duas instâncias usariam o mesmo Stream ID e derrubariam uma à outra.
        using var mutex = new Mutex(true, @"Global\RntStudioStreamRadio", out bool primeira);
        if (!primeira)
        {
            MessageBox.Show("O RNT Studio Stream Radio já está aberto (veja o ícone perto do relógio).",
                "RNT Studio Stream Radio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Logger.Error("Erro não tratado: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Logger.Error("Erro fatal: " + e.ExceptionObject);

        ApplicationConfiguration.Initialize();
        Logger.LimparAntigos();
        bool autostart = args.Contains("--autostart", StringComparer.OrdinalIgnoreCase);
        Application.Run(new MainForm(autostart));
    }
}
