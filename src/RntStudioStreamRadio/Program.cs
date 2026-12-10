using System.Windows;
using RntStudioStreamRadio.Core;
using RntStudioStreamRadio.UI;

namespace RntStudioStreamRadio;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Chamado pela tarefa agendada (SYSTEM, sem janela): não abre interface nem disputa o mutex do app aberto.
        if (args.Contains(AtualizacaoAgendada.Argumento, StringComparer.OrdinalIgnoreCase))
        {
            Environment.ExitCode = AtualizacaoAgendada.Executar();
            return;
        }
        // Chamado pelo instalador (como administrador) para criar as tarefas agendadas.
        if (args.Contains(Tarefas.ArgumentoRegistrar, StringComparer.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Tarefas.Registrar();
            return;
        }

        // Chamado pela desinstalação: encerra só o FFmpeg desta pasta (substitui o PowerShell).
        if (args.Contains(ProcessosFilhos.ArgumentoEncerrarFfmpeg, StringComparer.OrdinalIgnoreCase))
        {
            Environment.ExitCode = ProcessosFilhos.EncerrarFfmpegDoApp();
            return;
        }

        // Uma instância por máquina: duas instâncias usariam o mesmo Stream ID e derrubariam uma à outra.
        Mutex? mutex = null;
        bool primeira;
        try { mutex = new Mutex(true, @"Global\RntStudioStreamRadio", out primeira); }
        catch (UnauthorizedAccessException) { primeira = false; }   // aberto por outro usuário logado
        using var _ = mutex;
        if (!primeira)
        {
            MessageBox.Show("O RNT Studio Stream Radio já está aberto (veja o ícone perto do relógio).",
                "RNT Studio Stream Radio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Logger.Error("Erro fatal: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Logger.Error("Erro em tarefa: " + e.Exception); e.SetObserved(); };

        var app = new App();
        app.InitializeComponent();
        app.DispatcherUnhandledException += (_, e) =>
        {
            // Erro de interface não deve derrubar a transmissão: registra e segue.
            Logger.Error("Erro na interface: " + e.Exception);
            e.Handled = true;
        };

        Logger.LimparAntigos();
        bool autostart = args.Contains("--autostart", StringComparer.OrdinalIgnoreCase);
        var win = new MainWindow();
        if (!autostart) win.Show();
        app.SessionEnding += (_, _) => win.EncerrarPorSessao();
        // Roda já dentro do loop do WPF, para que os "await" voltem para a thread da interface.
        app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => win.Inicializar(autostart));
        app.Run();
    }
}
