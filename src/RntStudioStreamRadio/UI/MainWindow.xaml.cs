using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using RntStudioStreamRadio.Core;

namespace RntStudioStreamRadio.UI;

public sealed class LogItem
{
    public string Time { get; init; } = "";
    public LogLevel Level { get; init; }
    public string Message { get; init; } = "";
}

public partial class MainWindow : Window
{
    private static readonly CultureInfo Br = new("pt-BR");
    private static readonly Color CGray = Color.FromRgb(0x8B, 0x90, 0x99);   // só a cor inicial; depois vem da paleta (C.*)

    private readonly AppConfig _cfg = AppConfig.Load();
    private readonly List<RadioPreset> _presets = RadioPreset.CarregarEmbutidos();
    private readonly RadioPreset _custom = new() { Codigo = "—", Nome = "Personalizado" };
    private readonly StreamEngine _engine = new();
    private readonly ObservableCollection<LogItem> _log = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Ping _ping = new();
    private System.Windows.Forms.NotifyIcon? _tray;

    // Cores animadas do estado (não congeladas, para permitir ColorAnimation)
    private readonly SolidColorBrush _accent = new(CGray), _accentBg = new(Color.FromArgb(26, 0x8B, 0x90, 0x99)), _accentBorder = new(Color.FromArgb(71, 0x8B, 0x90, 0x99));
    private readonly BlurEffect _blur = new() { Radius = 0 };

    private bool _loadingForm, _dirty, _drawerOpen, _saindo, _avisouBandeja, _pingOcupado;
    private int _levelTick, _segundos;
    private double _lastPeakL = -99, _lastPeakR = -99;
    private TimeSpan? _ultimaSessao;
    private EngineState _state = EngineState.Parado;

    private const int MaxLog = 500;

    private UpdateInfo? _update;
    private bool _updOcupado;
    private Version? _updAvisada;
    private readonly DispatcherTimer _updTimer = new() { Interval = TimeSpan.FromHours(6) };
    private readonly DispatcherTimer _pedidoTimer = new() { Interval = TimeSpan.FromSeconds(1) };   // instalador pedindo para fechar

    public MainWindow()
    {
        Tema.Aplicar(_cfg.Tema);   // antes de montar a janela, para não piscar o tema errado
        InitializeComponent();

        Logo.Stroke = _accent;
        Dot.Fill = _accent;
        PulseRing.Fill = _accent;
        PillText.Foreground = _accent;
        Pill.Background = _accentBg;
        Pill.BorderBrush = _accentBorder;

        LogList.ItemsSource = _log;
        CollectionViewSourceFilter();

        WireEvents();
        // Começa já no construtor: não depende do resto da inicialização (que pode estar esperando a conexão).
        _pedidoTimer.Tick += async (_, _) => { if (!_saindo && Updater.PedidoDeFechamento()) await FecharParaAtualizar(); };
        _pedidoTimer.Start();
        CarregarFormulario();
        AtualizarCabecalho();
        AplicarEstado(EngineState.Parado, "");
        AtualizarNumeros();
        AppInfo.Text = $"Versão {Updater.Atual.ToString(3)} · configuração em {AppConfig.ConfigPath}";
        AtualizarUiUpdate();
    }

    /// <summary>Chamado pelo Program depois de criar a janela (também quando inicia oculto na bandeja).</summary>
    public async void Inicializar(bool autostart)
    {
        CriarBandeja();
        var versao = await Task.Run(Ffmpeg.Versao);
        Logger.Info($"Aplicativo iniciado · versão {Updater.Atual.ToString(3)} · {versao}");
        await Task.Run(StreamEngine.MatarOrfaos);
        await AtualizarDispositivos();

        if (string.IsNullOrWhiteSpace(_cfg.StreamId) && !autostart)
        {
            AbrirPainel();
            MostrarNota("Escolha a rádio, a entrada de áudio e a passphrase.", "B.Amber");
        }
        else if (Updater.ConsumirMarcaRetomar())
        {
            Logger.Ok($"Atualizado para a versão {Updater.Atual.ToString(3)}. Voltando ao ar.");
            await Iniciar(false);
        }
        else if (_cfg.TransmitirAoAbrir)
        {
            Logger.Info("Transmitir ao abrir está ligado: iniciando.");
            await Iniciar(false);
        }

        _updTimer.Tick += async (_, _) => { if (_cfg.VerificarAtualizacoes) await VerificarAtualizacao(false); };
        _updTimer.Start();
        if (_cfg.VerificarAtualizacoes)
        {
            await Task.Delay(TimeSpan.FromSeconds(20));   // deixa a transmissão subir antes
            await VerificarAtualizacao(false);
        }
    }

    // =====================================================================
    // Eventos
    // =====================================================================

    private void WireEvents()
    {
        Logger.Message += (t, lvl, msg) => Dispatcher.BeginInvoke(() => AdicionarLog(t, lvl, msg));
        _engine.StateChanged += (st, msg) => Dispatcher.BeginInvoke(() => AplicarEstado(st, msg));
        _engine.Levels += (pL, pR, rL, rR) => Dispatcher.BeginInvoke(DispatcherPriority.Render, () => AtualizarNiveis(pL, pR, rL, rR));

        _timer.Tick += (_, _) => { _segundos++; AtualizarNumeros(); };
        _timer.Start();

        // barra de título
        BtnMin.Click += (_, _) => WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        BtnClose.Click += (_, _) => EsconderNaBandeja();
        BtnGear.Click += (_, _) => { if (_drawerOpen) CancelarPainel(); else AbrirPainel(); };
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        SourceInitialized += (_, _) => AjustarJanelaWin11();

        // ações principais
        BtnMain.Click += async (_, _) => { if (_engine.Rodando) await Parar(); else await Iniciar(false); };
        BtnTest.Click += async (_, _) => await Iniciar(true);

        // log
        BtnLogFolder.Click += (_, _) => { Directory.CreateDirectory(AppConfig.LogDir); Process.Start("explorer.exe", $"\"{AppConfig.LogDir}\""); };
        BtnLogCopy.Click += (_, _) =>
        {
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(_log);
            var linhas = view.Cast<LogItem>().Select(i => $"{i.Time} {i.Level,-6} {i.Message}");
            try { Clipboard.SetText(string.Join(Environment.NewLine, linhas)); Logger.Info("Log copiado para a área de transferência."); } catch { }
        };
        FAll.Checked += (_, _) => RefiltrarLog();
        FWarn.Checked += (_, _) => RefiltrarLog();
        FFf.Checked += (_, _) => RefiltrarLog();

        // painel
        Scrim.MouseLeftButtonDown += (_, _) => CancelarPainel();
        BtnDrawerClose.Click += (_, _) => CancelarPainel();
        BtnCancel.Click += (_, _) => CancelarPainel();
        BtnSave.Click += (_, _) => Salvar();
        BtnRefresh.Click += async (_, _) => await AtualizarDispositivos();
        BtnEye.Click += (_, _) => AlternarSenhaVisivel();
        BtnCheck.Click += async (_, _) => await VerificarAtualizacao(true);
        BtnInstall.Click += async (_, _) => await InstalarAtualizacao();
        BtnNotes.Click += (_, _) => AbrirNoNavegador(_update?.Pagina);
        BtnUpdate.Click += (_, _) => { AbrirPainel(); UpdSection.BringIntoView(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && _drawerOpen) { CancelarPainel(); e.Handled = true; } };

        CbPreset.SelectionChanged += (_, _) => { if (!_loadingForm) AplicarPreset(); MarcarAlterado(); };
        CbDevice.SelectionChanged += (_, _) => MarcarAlterado();
        foreach (var tb in new[] { TbServer, TbPort, TbStreamId, TbLatency }) tb.TextChanged += (_, _) => MarcarAlterado();
        TbPort.PreviewTextInput += SoNumeros;
        TbLatency.PreviewTextInput += SoNumeros;
        PbPass.PasswordChanged += (_, _) => { if (TbPass.Visibility != Visibility.Visible) TbPass.Text = PbPass.Password; AtualizarSenhaUi(); MarcarAlterado(); };
        TbPass.TextChanged += (_, _) => { if (TbPass.Visibility == Visibility.Visible) PbPass.Password = TbPass.Text; };
        foreach (var rb in new[] { Br96, Br128, Br192, Br256 }) rb.Checked += (_, _) => MarcarAlterado();
        SwAutoInstall.Checked += (_, _) => SalvarAutoInstalacao();
        SwAutoInstall.Unchecked += (_, _) => SalvarAutoInstalacao();
        TbAutoHora.LostFocus += (_, _) => SalvarAutoInstalacao();
        TbAutoHora.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SalvarAutoInstalacao(); e.Handled = true; } };
        TbAutoHora.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == ':');
        TemaEscuro.Checked += (_, _) => MudarTema(Tema.Escuro);
        TemaClaro.Checked += (_, _) => MudarTema(Tema.Claro);
        foreach (var sw in new[] { SwWindows, SwAuto, SwReconnect, SwUpdates })
        {
            sw.Checked += (_, _) => MarcarAlterado();
            sw.Unchecked += (_, _) => MarcarAlterado();
        }
    }

    private static void SoNumeros(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);

    // =====================================================================
    // Estado e números
    // =====================================================================

    private void AplicarEstado(EngineState st, string msg)
    {
        var anterior = _state;
        _state = st;
        string txt = st switch
        {
            EngineState.NoAr => "NO AR",
            EngineState.Conectando => "CONECTANDO",
            EngineState.Reconectando => "RECONECTANDO",
            EngineState.Monitorando => "TESTE DE ENTRADA",
            _ => "PARADO",
        };
        PillText.Text = txt;
        PintarEstado();
        Pulsar(st is EngineState.NoAr or EngineState.Monitorando);

        bool rodando = st != EngineState.Parado;
        BtnMain.Style = (Style)FindResource(rodando ? "Btn" : "BtnPrimary");
        BtnMainText.Text = !rodando ? "Iniciar transmissão" : st == EngineState.Monitorando ? "Parar teste" : "Parar";
        IconPlay.Visibility = rodando ? Visibility.Collapsed : Visibility.Visible;
        IconStop.Visibility = rodando ? Visibility.Visible : Visibility.Collapsed;
        BtnTest.IsEnabled = !rodando;
        LockBanner.Visibility = rodando ? Visibility.Visible : Visibility.Collapsed;
        Form.IsEnabled = true;
        foreach (UIElement el in Form.Children) if (el != LockBanner && el != AppInfo && el != UpdSection && el != AparenciaSection) el.IsEnabled = !rodando;
        BtnSave.IsEnabled = !rodando;

        if (st == EngineState.Parado)
        {
            if (anterior != EngineState.Parado && _engine.Stats.SessaoDesde is { } s) _ultimaSessao = DateTime.Now - s;
            MeterL.Reset(); MeterR.Reset(); DevMeter.Set(-99);
            ValL.Text = ValR.Text = "—";
            PeakReadout.Text = "";
            SparkBit.Clear(); SparkPing.Clear();
        }
        if (_tray != null)
        {
            _tray.Text = "RNT Studio Stream Radio · " + txt.ToLowerInvariant();
            if (st == EngineState.Reconectando && anterior == EngineState.NoAr && !IsVisible)
                _tray.ShowBalloonTip(4000, "Queda na transmissão", "Reconectando automaticamente…", System.Windows.Forms.ToolTipIcon.Warning);
        }
        AtualizarNumeros();
    }

    /// <summary>Cor do selo de estado e do logo, lida da paleta ativa (chamado também ao trocar o tema).</summary>
    private void PintarEstado()
    {
        var cor = (Color)FindResource(_state switch
        {
            EngineState.NoAr => "C.Green",
            EngineState.Conectando => "C.Blue",
            EngineState.Reconectando => "C.Amber",
            EngineState.Monitorando => "C.Purple",
            _ => "C.Muted",
        });
        AnimarCor(_accent, cor);
        AnimarCor(_accentBg, Color.FromArgb(26, cor.R, cor.G, cor.B));
        AnimarCor(_accentBorder, Color.FromArgb(71, cor.R, cor.G, cor.B));
    }

    /// <summary>Liga a cor do texto a uma chave da paleta (acompanha a troca de tema).</summary>
    private static T Cor<T>(T el, string chave) where T : FrameworkContentElement
    {
        el.SetResourceReference(TextElement.ForegroundProperty, chave);
        return el;
    }

    private static void AnimarCor(SolidColorBrush b, Color to) =>
        b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

    private void Pulsar(bool on)
    {
        if (!on)
        {
            PulseRing.BeginAnimation(OpacityProperty, null);
            PulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            PulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            PulseRing.Opacity = 0;
            return;
        }
        var dur = TimeSpan.FromSeconds(2);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PulseRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 0, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        var sc = new DoubleAnimation(1, 3, dur) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
        PulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, sc);
        PulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, sc);
    }

    private void AtualizarNiveis(double pL, double pR, double rL, double rR)
    {
        if (_state == EngineState.Parado) return;
        MeterL.Set(pL, rL);
        MeterR.Set(pR, rR);
        DevMeter.Set(Math.Max(rL, rR) + 10);
        if (++_levelTick % 4 != 0) return;     // números a 5 Hz: legíveis e sem "piscar"
        _lastPeakL = MeterL.Peak; _lastPeakR = MeterR.Peak;
        ValL.Text = Db(_lastPeakL);
        ValR.Text = Db(_lastPeakR);
        PeakReadout.Inlines.Clear();
        PeakReadout.Inlines.Add(new Run("Pico  "));
        PeakReadout.Inlines.Add(Cor(new Run($"{Db(_lastPeakL)} / {Db(_lastPeakR)}") { FontWeight = FontWeights.SemiBold }, "B.Text"));
        PeakReadout.Inlines.Add(new Run("  dBFS"));
    }

    private static string Db(double v) => v <= -60 ? "−∞" : (v < 0 ? "−" : "") + Math.Abs(v).ToString("0.0", Br);

    private void AtualizarNumeros()
    {
        var s = _engine.Stats;
        var agora = DateTime.Now;
        bool noAr = _state == EngineState.NoAr;

        // ---- temporizador e detalhe do estado
        switch (_state)
        {
            case EngineState.NoAr:
                TimerLabel.Text = "TEMPO NO AR";
                TimerText.Text = Hms(agora - (s.NoArDesde ?? agora));
                TimerText.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                StatusDetail.Text = "";
                break;
            case EngineState.Reconectando:
                TimerLabel.Text = "FORA DO AR HÁ";
                TimerText.Text = Hms(agora - (s.UltimaQueda ?? s.SessaoDesde ?? agora));
                TimerText.SetResourceReference(TextBlock.ForegroundProperty, "B.Amber");
                var falta = s.ProximaTentativa is { } p ? Math.Max(0, (int)Math.Ceiling((p - agora).TotalSeconds)) : 0;
                StatusDetail.Text = falta > 0 ? $"nova tentativa em {falta} s · tentativa {s.Tentativa}" : $"tentativa {s.Tentativa} em andamento…";
                break;
            case EngineState.Conectando:
                TimerLabel.Text = "CONECTANDO";
                TimerText.Text = Hms(agora - (s.SessaoDesde ?? agora));
                TimerText.SetResourceReference(TextBlock.ForegroundProperty, "B.Faint");
                StatusDetail.Text = $"{_cfg.Servidor}:{_cfg.Porta}";
                break;
            case EngineState.Monitorando:
                TimerLabel.Text = "TESTE DE ENTRADA";
                TimerText.Text = Hms(agora - (s.SessaoDesde ?? agora));
                TimerText.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                StatusDetail.Text = "nada é enviado ao servidor";
                break;
            default:
                TimerLabel.Text = _ultimaSessao is null ? "TEMPO NO AR" : "ÚLTIMA SESSÃO";
                TimerText.Text = Hms(_ultimaSessao ?? TimeSpan.Zero);
                TimerText.SetResourceReference(TextBlock.ForegroundProperty, "B.Faint");
                StatusDetail.Text = "";
                break;
        }

        // ---- sinal
        bool comAudio = _state is EngineState.NoAr or EngineState.Monitorando;
        SignalChip.Visibility = comAudio ? Visibility.Visible : Visibility.Hidden;
        (SignalText.Text, var corSinal) = s.Silencio ? ("Silêncio", "B.Amber")
                                        : s.Clipping ? ("Clipping", "B.Red")
                                        : ("Sinal OK", "B.Green");
        SignalDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, corSinal);

        // ---- bitrate
        if (noAr && s.Kbps > 0)
        {
            SetValor(BitVal, s.Kbps.ToString("0", Br), "kbps");
            SparkBit.Push(s.Kbps);
        }
        else SetValor(BitVal, "—", "");
        BitSub.Text = $"alvo {_cfg.Bitrate.Replace("k", " kbps")}";
        SparkBit.Max = Math.Max(150, KbpsAlvo() * 1.2);
        SparkBit.Min = KbpsAlvo() * 0.75;

        // ---- ping (a cada 5 s, só no ar)
        PingSub.Text = $"até {_cfg.Servidor}";
        if (noAr && _segundos % 5 == 0) _ = MedirPing();
        if (!noAr) SetValor(PingVal, "—", "");

        // ---- quedas
        if (s.Quedas == 0)
        {
            SetValor(DropVal, "0", "", false);
            DropSub.Text = s.FalhasConexao > 0 ? $"{s.FalhasConexao} tentativa(s) sem conectar" : s.SessaoDesde != null ? "nenhuma nesta sessão" : "—";
        }
        else
        {
            SetValor(DropVal, s.Quedas.ToString(Br), "", true);
            var voltou = s.VoltouEm is { } v ? $" · voltou em {v.TotalSeconds:0} s" : "";
            DropSub.Text = $"última às {s.UltimaQueda:HH:mm}{voltou}";
        }
        Strip.Set(s.SessaoDesde, s.HistoricoQuedas);

        // ---- enviado
        if (s.BytesEnviados > 0) SetValor(SentVal, (s.BytesEnviados / 1048576.0).ToString("0.0", Br), "MB");
        else SetValor(SentVal, "—", "");
        var sess = s.SessaoDesde is { } ss && _state != EngineState.Parado ? $"sessão {Hm(agora - ss)}" : "sessão —";
        var vel = noAr && s.Velocidade != "-" ? $" · encoder {s.Velocidade.Trim().Replace(".", ",")}" : "";
        SentSub.Text = sess + vel;
    }

    private double KbpsAlvo() => double.TryParse(_cfg.Bitrate.TrimEnd('k', 'K'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var k) ? k : 128;

    private void SetValor(TextBlock tb, string num, string unidade, bool alerta = false)
    {
        tb.Inlines.Clear();
        var r = new Run(num) { FontSize = 24, FontWeight = FontWeights.Medium };
        if (num == "—") Cor(r, "B.Faint");
        else if (alerta) Cor(r, "B.Amber");
        tb.Inlines.Add(r);
        if (unidade.Length > 0) tb.Inlines.Add(Cor(new Run(" " + unidade) { FontSize = 12.5 }, "B.Muted"));
    }

    private async Task MedirPing()
    {
        if (_pingOcupado) return;
        _pingOcupado = true;
        try
        {
            var r = await _ping.SendPingAsync(_cfg.Servidor, 1500);
            if (r.Status == IPStatus.Success)
            {
                SetValor(PingVal, r.RoundtripTime.ToString(Br), "ms");
                SparkPing.Push(r.RoundtripTime);
                SparkPing.Max = Math.Max(60, r.RoundtripTime * 1.5);
            }
            else SetValor(PingVal, "sem resposta", "");
        }
        catch { SetValor(PingVal, "bloqueado", ""); }
        finally { _pingOcupado = false; }
    }

    private static string Hms(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    private static string Hm(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m {t.Seconds:00}s";

    private void AtualizarCabecalho()
    {
        bool configurada = !string.IsNullOrWhiteSpace(_cfg.StreamId);
        StationName.Text = configurada ? (string.IsNullOrWhiteSpace(_cfg.Nome) ? _cfg.StreamId : _cfg.Nome) : "Nenhuma rádio configurada";
        Meta.Inlines.Clear();
        if (!configurada)
        {
            Meta.Inlines.Add(new Run("Abra as configurações (ícone no topo) para escolher a rádio."));
        }
        else
        {
            void Add(string t, bool mono = false)
            {
                if (Meta.Inlines.Count > 0) Meta.Inlines.Add(Cor(new Run("   ·   "), "B.Faint"));
                var r = new Run(t);
                if (mono) { r.FontFamily = (FontFamily)FindResource("F.Mono"); r.FontSize = 11.5; }
                Meta.Inlines.Add(r);
            }
            Add(_cfg.StreamId, true);
            Add($"{_cfg.Servidor}:{_cfg.Porta}");
            Add($"AAC {_cfg.Bitrate} {(_cfg.Canais == 1 ? "mono" : "estéreo")}");
            Add($"SRT {(_cfg.LatenciaMs / 1000.0).ToString("0.#", Br)} s · {(string.IsNullOrEmpty(_cfg.PassphraseProtegida) ? "sem criptografia" : "AES-128")}");
        }
        BadgeReconnect.Visibility = _cfg.ReconexaoAutomatica ? Visibility.Visible : Visibility.Collapsed;
        BadgeAutostart.Visibility = _cfg.TransmitirAoAbrir && IniciarComWindows ? Visibility.Visible : Visibility.Collapsed;
    }

    // =====================================================================
    // Iniciar / parar
    // =====================================================================

    private async Task Iniciar(bool teste)
    {
        if (_engine.Rodando) return;
        if (_dirty && _drawerOpen)
        {
            MostrarNota("Salve ou cancele as alterações antes de iniciar.", "B.Amber");
            return;
        }
        var erros = _cfg.Validar();
        if (erros.Count > 0)
        {
            AbrirPainel();
            MostrarNota(erros[0], "B.Red");
            Logger.Warn("Não foi possível iniciar: " + string.Join(" ", erros));
            return;
        }
        if (!teste && string.IsNullOrEmpty(_cfg.GetPassphrase()))
        {
            AbrirPainel();
            MostrarNota("Informe a passphrase SRT antes de transmitir.", "B.Red");
            return;
        }
        if (_drawerOpen) FecharPainel();
        _ultimaSessao = null;
        SparkBit.Clear(); SparkPing.Clear();
        Logger.Info(teste
            ? $"Testando a entrada \"{_cfg.DispositivoAudio}\" (nada é enviado)."
            : $"Iniciando transmissão → {_cfg.Servidor}:{_cfg.Porta} · {_cfg.StreamId} · AAC {_cfg.Bitrate} · {_cfg.LatenciaMs} ms");
        _engine.Start(_cfg, teste);
        await Task.CompletedTask;
    }

    private async Task Parar()
    {
        if (!_engine.Rodando) return;
        BtnMain.IsEnabled = false;
        await _engine.StopAsync();
        BtnMain.IsEnabled = true;
    }

    // =====================================================================
    // Painel de configurações
    // =====================================================================

    private void AbrirPainel()
    {
        if (_drawerOpen) return;
        _drawerOpen = true;
        Scrim.Visibility = Drawer.Visibility = Visibility.Visible;
        Main.Effect = _blur;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Scrim.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
        DrawerT.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        _blur.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(4, TimeSpan.FromMilliseconds(250)));
    }

    /// <summary>Fechar sem salvar descarta as edições: o formulário volta a mostrar o que está em uso.</summary>
    private void CancelarPainel()
    {
        if (_dirty) CarregarFormulario();
        FecharPainel();
    }

    private void FecharPainel()
    {
        if (!_drawerOpen) return;
        _drawerOpen = false;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) =>
        {
            if (_drawerOpen) return;
            Scrim.Visibility = Drawer.Visibility = Visibility.Collapsed;
            Main.Effect = null;   // efeito ligado desativa o ClearType e pesa no desenho
        };
        Scrim.BeginAnimation(OpacityProperty, fade);
        DrawerT.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(440, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        _blur.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        Keyboard.ClearFocus();
    }

    private void CarregarFormulario()
    {
        _loadingForm = true;
        CbPreset.Items.Clear();
        CbPreset.Items.Add(_custom);
        foreach (var p in _presets) CbPreset.Items.Add(p);
        CbPreset.SelectedItem = (object?)_presets.FirstOrDefault(p => p.Codigo == _cfg.Codigo) ?? _custom;

        if (!string.IsNullOrEmpty(_cfg.DispositivoAudio) && !CbDevice.Items.Contains(_cfg.DispositivoAudio)) CbDevice.Items.Insert(0, _cfg.DispositivoAudio);
        CbDevice.SelectedItem = string.IsNullOrEmpty(_cfg.DispositivoAudio) ? null : _cfg.DispositivoAudio;

        TbServer.Text = _cfg.Servidor;
        TbPort.Text = _cfg.Porta.ToString(CultureInfo.InvariantCulture);
        TbStreamId.Text = _cfg.StreamId;
        PbPass.Password = "";
        TbPass.Text = "";
        TbLatency.Text = _cfg.LatenciaMs.ToString(CultureInfo.InvariantCulture);
        foreach (var rb in new[] { Br96, Br128, Br192, Br256 }) rb.IsChecked = (string)rb.Tag == _cfg.Bitrate;
        SwWindows.IsChecked = IniciarComWindows;
        SwAuto.IsChecked = _cfg.TransmitirAoAbrir;
        SwReconnect.IsChecked = _cfg.ReconexaoAutomatica;
        SwUpdates.IsChecked = _cfg.VerificarAtualizacoes;
        (Tema.Atual == Tema.Claro ? TemaClaro : TemaEscuro).IsChecked = true;
        SwAutoInstall.IsChecked = _cfg.InstalarAutomaticamente;
        TbAutoHora.Text = _cfg.HorarioAtualizacao;
        AtualizarAutoUi();
        AtualizarSenhaUi();
        _loadingForm = false;
        _dirty = false;
        Note.Visibility = Visibility.Hidden;
    }

    private void AplicarPreset()
    {
        if (CbPreset.SelectedItem is not RadioPreset p || p == _custom) return;
        TbPort.Text = p.Porta.ToString(CultureInfo.InvariantCulture);
        TbStreamId.Text = p.StreamId;
        TbLatency.Text = p.LatenciaMs.ToString(CultureInfo.InvariantCulture);
        foreach (var rb in new[] { Br96, Br128, Br192, Br256 }) rb.IsChecked = (string)rb.Tag == p.Bitrate;
        if (CbDevice.Items.Contains(p.DispositivoAudio)) CbDevice.SelectedItem = p.DispositivoAudio;
        if (!string.IsNullOrEmpty(p.Observacao)) Logger.Warn($"{p.Nome}: {p.Observacao}");
    }

    /// <summary>Troca o tema na hora e grava só esse campo (não mexe no que estiver sendo editado no painel).</summary>
    private void MudarTema(string nome)
    {
        if (Tema.Atual == nome) return;
        Tema.Aplicar(nome);
        PintarEstado();
        _cfg.Tema = nome;
        try { _cfg.Save(); Logger.Info($"Tema {nome} aplicado."); }
        catch (Exception ex) { Logger.Warn($"Tema {nome} aplicado, mas não foi possível salvar a escolha: {ex.Message}"); }
    }

    /// <summary>
    /// Liga/desliga a instalação automática e grava o horário na hora (só esses campos), como o tema.
    /// Quem instala é a tarefa agendada "Atualizar" (SYSTEM), que lê estes campos do config.json.
    /// </summary>
    private void SalvarAutoInstalacao()
    {
        if (_loadingForm) return;
        bool ligar = SwAutoInstall.IsChecked == true;
        var texto = TbAutoHora.Text.Trim();
        if (texto.Length == 4 && !texto.Contains(':')) texto = texto[..2] + ":" + texto[2..];   // "0300" -> "03:00"
        if (texto.Length == 4 && texto[1] == ':') texto = "0" + texto;                          // "3:00" -> "03:00"
        if (!AtualizacaoAgendada.HorarioValido(texto, out var hora))
        {
            AutoHint.Text = "Horário inválido: use HH:mm, por exemplo 03:00.";
            AutoHint.SetResourceReference(TextBlock.ForegroundProperty, "B.Red");
            return;
        }
        texto = hora.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        TbAutoHora.Text = texto;
        if (_cfg.InstalarAutomaticamente == ligar && _cfg.HorarioAtualizacao == texto) { AtualizarAutoUi(); return; }
        _cfg.InstalarAutomaticamente = ligar;
        _cfg.HorarioAtualizacao = texto;
        try
        {
            _cfg.Save();
            Logger.Info(ligar
                ? $"Atualização automática ligada: horário {texto}, verificação às {AtualizacaoAgendada.InicioReal(hora):hh\\:mm}."
                : "Atualização automática desligada.");
        }
        catch (Exception ex) { Logger.Error("Não foi possível salvar a atualização automática: " + ex.Message); }
        AtualizarAutoUi();
    }

    private void AtualizarAutoUi()
    {
        bool ligado = _cfg.InstalarAutomaticamente;
        TbAutoHora.IsEnabled = ligado;
        AutoHint.SetResourceReference(TextBlock.ForegroundProperty, "B.Faint");
        AutoHint.Text = ligado
            ? AtualizacaoAgendada.HorarioValido(_cfg.HorarioAtualizacao, out var hora)
                ? $"A verificação roda todo dia às {AtualizacaoAgendada.InicioReal(hora):hh\\:mm} (a tarefa roda a cada 15 min: :00, :15, :30, :45) e só instala se houver versão nova."
                : $"Horário salvo inválido ({_cfg.HorarioAtualizacao}): digite no formato HH:mm."
            : "Desligado: as atualizações só são instaladas pelo botão \"Atualizar agora\".";
    }

    private void MarcarAlterado()
    {
        if (_loadingForm) return;
        _dirty = true;
        MostrarNota("Alterações não salvas", "B.Amber");
    }

    private void MostrarNota(string texto, string corChave)
    {
        NoteText.Text = texto;
        NoteDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, corChave);
        Note.Visibility = Visibility.Visible;
    }

    private void AtualizarSenhaUi()
    {
        bool vazia = PbPass.Password.Length == 0;
        bool salva = !string.IsNullOrEmpty(_cfg.PassphraseProtegida);
        PassSaved.Visibility = vazia && salva ? Visibility.Visible : Visibility.Collapsed;
        PassPlaceholder.Visibility = vazia && !salva ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AlternarSenhaVisivel()
    {
        bool mostrar = TbPass.Visibility != Visibility.Visible;
        TbPass.Text = PbPass.Password;
        TbPass.Visibility = mostrar ? Visibility.Visible : Visibility.Collapsed;
        PbPass.Visibility = mostrar ? Visibility.Collapsed : Visibility.Visible;
        (mostrar ? (Control)TbPass : PbPass).Focus();
    }

    private void Salvar()
    {
        // monta uma cópia, valida e só então grava
        var novo = new AppConfig
        {
            PassphraseProtegida = _cfg.PassphraseProtegida, Tema = _cfg.Tema,
            SampleRate = _cfg.SampleRate, Canais = _cfg.Canais, AudioBufferMs = _cfg.AudioBufferMs,
            SilencioLimiteDb = _cfg.SilencioLimiteDb, SilencioSegundos = _cfg.SilencioSegundos,
        };
        if (CbPreset.SelectedItem is RadioPreset p && p != _custom)
        {
            novo.Codigo = p.Codigo; novo.Nome = p.Nome; novo.AudioBufferMs = p.AudioBufferMs;
            novo.SampleRate = p.SampleRate; novo.Canais = p.Canais;
        }
        else { novo.Codigo = ""; novo.Nome = string.IsNullOrWhiteSpace(_cfg.Codigo) ? _cfg.Nome : ""; }
        novo.DispositivoAudio = CbDevice.SelectedItem as string ?? "";
        novo.Servidor = TbServer.Text.Trim();
        novo.Porta = int.TryParse(TbPort.Text, out var porta) ? porta : 0;
        novo.StreamId = TbStreamId.Text.Trim();
        novo.LatenciaMs = int.TryParse(TbLatency.Text, out var lat) ? lat : 0;
        novo.Bitrate = new[] { Br96, Br128, Br192, Br256 }.FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? _cfg.Bitrate;
        novo.TransmitirAoAbrir = SwAuto.IsChecked == true;
        novo.ReconexaoAutomatica = SwReconnect.IsChecked == true;
        novo.VerificarAtualizacoes = SwUpdates.IsChecked == true;
        if (PbPass.Password.Length > 0) novo.SetPassphrase(PbPass.Password);

        var erros = novo.Validar();
        if (erros.Count > 0) { MostrarNota(erros[0], "B.Red"); return; }

        try
        {
            CopiarPara(novo, _cfg);
            _cfg.Save();
            IniciarComWindows = SwWindows.IsChecked == true;
        }
        catch (Exception ex)
        {
            MostrarNota("Falha ao salvar: " + ex.Message, "B.Red");
            Logger.Error("Falha ao salvar a configuração: " + ex.Message);
            return;
        }
        Logger.Ok($"Configuração salva · {(_cfg.Nome.Length > 0 ? _cfg.Nome : _cfg.StreamId)} · reconexão automática {(_cfg.ReconexaoAutomatica ? "ligada" : "DESLIGADA")} · " +
                  $"abrir com o Windows {(IniciarComWindows ? "sim" : "não")} · transmitir ao abrir {(_cfg.TransmitirAoAbrir ? "sim" : "não")}");
        CarregarFormulario();
        AtualizarCabecalho();
        AtualizarNumeros();
        FecharPainel();
    }

    private static void CopiarPara(AppConfig de, AppConfig para)
    {
        foreach (var prop in typeof(AppConfig).GetProperties().Where(p => p.CanWrite))
            prop.SetValue(para, prop.GetValue(de));
    }

    private async Task AtualizarDispositivos()
    {
        BtnRefresh.IsEnabled = false;
        DeviceHint.Text = "Procurando entradas de áudio…";
        List<string> lista;
        try { lista = await Task.Run(Ffmpeg.ListarDispositivosAudio); }
        catch (Exception ex) { Logger.Error($"Falha ao listar dispositivos: {ex.Message}"); lista = new(); }

        var selecionado = CbDevice.SelectedItem as string ?? _cfg.DispositivoAudio;
        bool estavaSujo = _dirty;
        _loadingForm = true;
        CbDevice.Items.Clear();
        foreach (var d in lista) CbDevice.Items.Add(d);
        bool faltando = !string.IsNullOrEmpty(selecionado) && !lista.Contains(selecionado);
        if (faltando) CbDevice.Items.Insert(0, selecionado);
        CbDevice.SelectedItem = string.IsNullOrEmpty(selecionado) ? (lista.Count > 0 ? lista[0] : null) : selecionado;
        _loadingForm = false;
        _dirty = estavaSujo;
        if (string.IsNullOrEmpty(selecionado) && lista.Count > 0) MarcarAlterado();   // escolha automática ainda não salva

        DeviceHint.Inlines.Clear();
        DeviceHint.Inlines.Add(new Run($"{lista.Count} entrada(s) encontrada(s)"));
        if (faltando)
        {
            DeviceHint.Inlines.Add(Cor(new Run(" · a entrada salva não foi encontrada (cabo/USB?)"), "B.Amber"));
            Logger.Warn($"Dispositivo configurado não encontrado: \"{selecionado}\".");
        }
        else DeviceHint.Inlines.Add(new Run(" · use Testar entrada para ver o sinal"));
        Logger.Info($"{lista.Count} entrada(s) de áudio: {string.Join(" | ", lista)}");
        BtnRefresh.IsEnabled = true;
    }

    // =====================================================================
    // Log
    // =====================================================================

    private void AdicionarLog(DateTime t, LogLevel lvl, string msg)
    {
        bool noFim = LogScroll.VerticalOffset >= LogScroll.ScrollableHeight - 4;
        _log.Add(new LogItem { Time = t.ToString("HH:mm:ss"), Level = lvl, Message = msg });
        while (_log.Count > MaxLog) _log.RemoveAt(0);
        if (noFim) LogScroll.ScrollToEnd();
    }

    private void CollectionViewSourceFilter()
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(_log);
        view.Filter = o =>
        {
            if (o is not LogItem i) return false;
            if (FWarn.IsChecked == true) return i.Level is LogLevel.Warn or LogLevel.Error;
            if (FFf.IsChecked == true) return i.Level == LogLevel.Ffmpeg;
            return true;
        };
    }

    private void RefiltrarLog()
    {
        System.Windows.Data.CollectionViewSource.GetDefaultView(_log).Refresh();
        LogScroll.ScrollToEnd();
    }

    // =====================================================================
    // Bandeja, janela e saída
    // =====================================================================

    private void CriarBandeja()
    {
        System.Drawing.Icon icon;
        try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application; }
        catch { icon = System.Drawing.SystemIcons.Application; }

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Abrir", null, (_, _) => Dispatcher.Invoke(MostrarJanela));
        menu.Items.Add("Iniciar transmissão", null, (_, _) => Dispatcher.Invoke(async () => await Iniciar(false)));
        menu.Items.Add("Parar", null, (_, _) => Dispatcher.Invoke(async () => await Parar()));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => Dispatcher.Invoke(Sair));

        _tray = new System.Windows.Forms.NotifyIcon { Icon = icon, Text = "RNT Studio Stream Radio", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => Dispatcher.Invoke(MostrarJanela);
    }

    public void MostrarJanela()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void EsconderNaBandeja()
    {
        Hide();
        if (!_avisouBandeja && _tray != null)
        {
            _avisouBandeja = true;
            _tray.ShowBalloonTip(3000, "RNT Studio Stream Radio", "Continua rodando aqui. Para encerrar: botão direito → Sair.", System.Windows.Forms.ToolTipIcon.Info);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_saindo) { e.Cancel = true; EsconderNaBandeja(); }
        base.OnClosing(e);
    }

    private async void Sair()
    {
        if (_engine.Rodando)
        {
            MostrarJanela();
            var r = MessageBox.Show(this, "A transmissão está ativa. Sair vai tirar a rádio do ar.\n\nDeseja sair mesmo assim?",
                "RNT Studio Stream Radio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
        }
        await Encerrar("Aplicativo encerrado pelo operador.");
    }

    private async Task Encerrar(string motivo, Action? antesDeSair = null)
    {
        _saindo = true;
        _updTimer.Stop();
        _pedidoTimer.Stop();
        await _engine.StopAsync();
        Logger.Info(motivo);
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        _ping.Dispose();
        antesDeSair?.Invoke();
        Close();
        Application.Current.Shutdown();
    }

    /// <summary>
    /// O instalador (de uma atualização pelo app ou rodado à mão) pediu para fechar antes de trocar os arquivos.
    /// Para a transmissão com calma, deixa a marca para voltar ao ar e avisa o instalador que pode seguir.
    /// </summary>
    private async Task FecharParaAtualizar()
    {
        _pedidoTimer.Stop();
        bool noAr = _engine.Rodando && _state != EngineState.Monitorando;
        if (noAr) Updater.MarcarRetomar();
        Logger.Warn("O instalador pediu para fechar o app" + (noAr ? ": a rádio volta ao ar sozinha quando o app reabrir." : "."));
        await Encerrar("Fechado para a atualização.", Updater.ConfirmarFechamento);
    }

    // =====================================================================
    // Atualização (GitHub Releases)
    // =====================================================================

    private async Task VerificarAtualizacao(bool manual)
    {
        if (_updOcupado) return;
        _updOcupado = true;
        BtnCheck.IsEnabled = false;
        UpdSub.Text = "Verificando…";
        try
        {
            _update = await Updater.VerificarAsync();
            if (_update is null)
            {
                UpdSub.Text = $"Está em dia · verificado às {DateTime.Now:HH:mm}";
                if (manual) Logger.Info($"Nenhuma atualização: a versão {Updater.Atual.ToString(3)} é a mais recente.");
            }
            else
            {
                UpdSub.Text = $"Instalador de {_update.Tamanho / 1048576.0:0} MB · verificado às {DateTime.Now:HH:mm}";
                if (_updAvisada != _update.Versao)
                {
                    _updAvisada = _update.Versao;
                    Logger.Ok($"Nova versão {_update.Versao.ToString(3)} disponível (instalada: {Updater.Atual.ToString(3)}).");
                    if (!IsVisible) _tray?.ShowBalloonTip(5000, "Atualização disponível",
                        $"Versão {_update.Versao.ToString(3)}. Abra o app para atualizar.", System.Windows.Forms.ToolTipIcon.Info);
                }
            }
        }
        catch (Exception ex)
        {
            UpdSub.Text = "Não foi possível verificar: " + ex.Message;
            if (manual) Logger.Warn("Verificação de atualização: " + ex.Message);
        }
        finally
        {
            _updOcupado = false;
            BtnCheck.IsEnabled = true;
            AtualizarUiUpdate();
        }
    }

    private void AtualizarUiUpdate()
    {
        bool tem = _update is not null;
        UpdTitle.Text = tem ? $"Versão {_update!.Versao.ToString(3)} disponível" : $"Versão {Updater.Atual.ToString(3)} instalada";
        UpdTitle.SetResourceReference(TextBlock.ForegroundProperty, tem ? "B.Green" : "B.Text");
        UpdRow.Visibility = tem ? Visibility.Visible : Visibility.Collapsed;
        BtnUpdate.Visibility = tem ? Visibility.Visible : Visibility.Collapsed;
        if (tem) BtnUpdateText.Text = $"Atualização {_update!.Versao.ToString(3)}";
    }

    private async Task InstalarAtualizacao()
    {
        if (_update is not { } u || _updOcupado) return;
        bool noAr = _engine.Rodando && _state != EngineState.Monitorando;
        var texto = noAr
            ? $"A rádio vai ficar fora do ar por cerca de 30 segundos enquanto a versão {u.Versao.ToString(3)} é instalada.\n\n" +
              "Depois o app abre sozinho e volta a transmitir.\n\nAtualizar agora?"
            : $"Instalar a versão {u.Versao.ToString(3)} agora? O app fecha e abre de novo sozinho.";
        if (MessageBox.Show(this, texto, "Atualizar o RNT Studio Stream Radio", MessageBoxButton.YesNo,
                noAr ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        _updOcupado = true;
        BtnInstall.IsEnabled = BtnCheck.IsEnabled = false;
        try
        {
            Logger.Info($"Baixando a versão {u.Versao.ToString(3)} de {u.Origem}…");
            var prog = new Progress<double>(p => UpdSub.Text = $"Baixando… {p.ToString("P0", Br)}");
            var setup = await Updater.BaixarAsync(u, prog);
            Logger.Ok("Download conferido (SHA-256 confere). Confirme a instalação na janela do Windows.");
            UpdSub.Text = "Confirme a instalação na janela do Windows…";
            Process instalador;
            try { instalador = Updater.Instalar(setup, u.Sha256); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                Logger.Warn("Atualização cancelada na confirmação do Windows. Nada foi alterado.");
                UpdSub.Text = "Cancelada na confirmação do Windows.";
                return;
            }
            // Daqui em diante quem fecha o app é o instalador (FecharParaAtualizar). Se ele terminar e o app
            // continuar aberto, a instalação não aconteceu: a transmissão segue como estava.
            int codigo;
            using (instalador)
            {
                await instalador.WaitForExitAsync();
                codigo = instalador.ExitCode;
            }
            if (_saindo) return;
            Logger.Warn($"O instalador terminou sem atualizar (código {codigo}). A confirmação do Windows pode ter sido cancelada; detalhes em logs\\atualizacao-*.log.");
            UpdSub.Text = "Instalação não concluída. Veja o log.";
        }
        catch (Exception ex)
        {
            Logger.Error("Falha na atualização: " + ex.Message);
            UpdSub.Text = "Falha: " + ex.Message;
        }
        finally
        {
            _updOcupado = false;
            BtnInstall.IsEnabled = BtnCheck.IsEnabled = true;
        }
    }

    private static void AbrirNoNavegador(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Logoff/desligamento do Windows: encerra sem pedir confirmação nem bloquear.</summary>
    public void EncerrarPorSessao()
    {
        _saindo = true;
        Logger.Warn("Windows encerrando a sessão: parando a transmissão.");
        try { _engine.StopAsync().Wait(3000); } catch { }
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool IniciarComWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("RntStudioStreamRadio") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("RntStudioStreamRadio", $"\"{Environment.ProcessPath}\" --autostart");
            else k.DeleteValue("RntStudioStreamRadio", false);
        }
    }

    // Windows 11: cantos arredondados e borda discreta na janela sem moldura padrão.
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    private void AjustarJanelaWin11()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int round = 2;                 // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            int border = 0x00332D2A;       // COLORREF (0x00BBGGRR) = #2A2D33
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
        catch { /* Windows 10: ignora */ }
    }
}
