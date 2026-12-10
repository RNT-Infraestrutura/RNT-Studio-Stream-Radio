using System.Diagnostics;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using RntStudioStreamRadio.Core;

namespace RntStudioStreamRadio.UI;

public sealed class MainForm : Form
{
    private readonly AppConfig _cfg = AppConfig.Load();
    private readonly List<RadioPreset> _presets = RadioPreset.CarregarEmbutidos();
    private readonly StreamEngine _engine = new();
    private readonly bool _autostart;
    private bool _saindo;

    // Configuração
    private readonly ComboBox cbPreset = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox cbDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button btnRefresh = new() { Text = "Atualizar", AutoSize = true };
    private readonly TextBox txtServidor = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown numPorta = new() { Minimum = 1, Maximum = 65535, Width = 90 };
    private readonly TextBox txtStreamId = new() { Dock = DockStyle.Fill };
    private readonly TextBox txtPass = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly CheckBox chkMostrar = new() { Text = "mostrar", AutoSize = true };
    private readonly ComboBox cbBitrate = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly NumericUpDown numLatencia = new() { Minimum = 20, Maximum = 8000, Increment = 100, Width = 90 };
    private readonly CheckBox chkWindows = new() { Text = "Abrir com o Windows", AutoSize = true };
    private readonly CheckBox chkAuto = new() { Text = "Transmitir automaticamente ao abrir", AutoSize = true };
    private readonly Button btnSalvar = new() { Text = "Salvar configuração", AutoSize = true };

    // Status
    private readonly Label lblStatus = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 16f, FontStyle.Bold), ForeColor = Color.White };
    private readonly Label lblDetalhe = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
    private readonly Button btnIniciar = new() { Text = "▶  Iniciar transmissão", AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
    private readonly Button btnParar = new() { Text = "■  Parar", AutoSize = true, Font = new Font("Segoe UI", 10f) };
    private readonly Button btnMonitor = new() { Text = "Testar entrada (sem enviar)", AutoSize = true };
    private readonly Dictionary<string, Label> _q = new();
    private readonly VuMeter vu = new() { Dock = DockStyle.Fill };

    // Log
    private readonly RichTextBox rtbLog = new() { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(20, 20, 24), ForeColor = Color.Gainsboro, Font = new Font("Consolas", 9f), WordWrap = false, BorderStyle = BorderStyle.None };
    private readonly CheckBox chkFfmpegLog = new() { Text = "Mostrar mensagens do FFmpeg", AutoSize = true, Checked = true };

    private readonly NotifyIcon tray = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly Ping _ping = new();
    private string _rtt = "-";
    private int _tick;
    private const int MaxLogLines = 3000;

    public MainForm(bool autostart)
    {
        _autostart = autostart;
        Text = $"RNT Studio Stream Radio {Application.ProductVersion}";
        Font = new Font("Segoe UI", 9f);
        MinimumSize = new Size(980, 700);
        Size = new Size(1100, 780);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = SystemIcons.Application;

        BuildLayout();
        BuildTray();
        WireEvents();
        CarregarNaTela();
        SetStatusVisual(EngineState.Parado, "Pronto.");
    }

    // ------------------------------------------------------------------ layout

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(8) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 360));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 95));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        // --- Configuração
        var gCfg = new GroupBox { Text = "Configuração da rádio", Dock = DockStyle.Fill };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) });
            t.Controls.Add(c);
        }
        Row("Rádio (modelo):", cbPreset);
        var devRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Height = 30, Margin = Padding.Empty };
        devRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        devRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        devRow.Controls.Add(cbDevice, 0, 0);
        devRow.Controls.Add(btnRefresh, 1, 0);
        Row("Entrada de áudio:", devRow);
        Row("Servidor:", txtServidor);
        Row("Porta:", numPorta);
        Row("Stream ID:", txtStreamId);
        var passRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Height = 28, Margin = Padding.Empty };
        passRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        passRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        passRow.Controls.Add(txtPass, 0, 0);
        passRow.Controls.Add(chkMostrar, 1, 0);
        Row("Passphrase SRT:", passRow);
        cbBitrate.Items.AddRange(new object[] { "64k", "96k", "128k", "160k", "192k", "256k" });
        Row("Bitrate AAC:", cbBitrate);
        Row("Latência SRT (ms):", numLatencia);
        var flags = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };
        flags.Controls.Add(chkWindows);
        flags.Controls.Add(chkAuto);
        flags.Controls.Add(btnSalvar);
        Row("", flags);
        gCfg.Controls.Add(t);
        root.Controls.Add(gCfg, 0, 0);

        // --- Status e qualidade
        var gSt = new GroupBox { Text = "Status do stream", Dock = DockStyle.Fill };
        var s = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        s.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        s.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        s.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        s.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        s.Controls.Add(lblStatus, 0, 0);
        s.Controls.Add(lblDetalhe, 0, 1);
        var btns = new FlowLayoutPanel { Dock = DockStyle.Fill };
        btns.Controls.AddRange(new Control[] { btnIniciar, btnParar, btnMonitor });
        s.Controls.Add(btns, 0, 2);

        var q = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
        q.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        q.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        q.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        q.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        foreach (var k in new[] { "No ar há", "Sessão", "Quedas", "Última queda", "Bitrate real", "Enviado", "Velocidade", "Ping servidor", "Nível L / R", "Alerta" })
        {
            q.Controls.Add(new Label { Text = k + ":", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 2) });
            var v = new Label { Text = "-", AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(3, 4, 3, 2) };
            _q[k] = v;
            q.Controls.Add(v);
        }
        s.Controls.Add(q, 0, 3);
        gSt.Controls.Add(s);
        root.Controls.Add(gSt, 1, 0);

        // --- Modulação
        var gVu = new GroupBox { Text = "Modulação (dBFS) — pico com retenção; faixa clara = RMS", Dock = DockStyle.Fill };
        gVu.Controls.Add(vu);
        root.Controls.Add(gVu, 0, 1);
        root.SetColumnSpan(gVu, 2);

        // --- Log
        var gLog = new GroupBox { Text = "Log", Dock = DockStyle.Fill };
        var logBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32 };
        var btnPasta = new Button { Text = "Abrir pasta de logs", AutoSize = true };
        var btnLimpar = new Button { Text = "Limpar janela", AutoSize = true };
        btnPasta.Click += (_, _) => { Directory.CreateDirectory(AppConfig.LogDir); Process.Start("explorer.exe", AppConfig.LogDir); };
        btnLimpar.Click += (_, _) => rtbLog.Clear();
        logBar.Controls.AddRange(new Control[] { btnPasta, btnLimpar, chkFfmpegLog });
        gLog.Controls.Add(rtbLog);
        gLog.Controls.Add(logBar);
        root.Controls.Add(gLog, 0, 2);
        root.SetColumnSpan(gLog, 2);
    }

    private void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, (_, _) => MostrarJanela());
        menu.Items.Add("Iniciar transmissão", null, (_, _) => Iniciar(false));
        menu.Items.Add("Parar", null, async (_, _) => await Parar());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => Sair());
        tray.ContextMenuStrip = menu;
        tray.Icon = SystemIcons.Application;
        tray.Text = "RNT Studio Stream Radio";
        tray.Visible = true;
        tray.DoubleClick += (_, _) => MostrarJanela();
    }

    // ------------------------------------------------------------------ eventos

    private void WireEvents()
    {
        Logger.Message += OnLog;
        _engine.StateChanged += (st, msg) => Ui(() => SetStatusVisual(st, msg));
        _engine.Levels += (pL, pR, rL, rR) => Ui(() =>
        {
            vu.SetLevels(pL, pR, rL, rR);
            if (++_tick % 4 == 0) _q["Nível L / R"].Text = $"{pL:0.0} / {pR:0.0} dB";
        });

        btnRefresh.Click += async (_, _) => await AtualizarDispositivos();
        btnSalvar.Click += (_, _) => { if (LerDaTela(true)) Logger.Info("Configuração salva."); };
        btnIniciar.Click += (_, _) => Iniciar(false);
        btnMonitor.Click += (_, _) => Iniciar(true);
        btnParar.Click += async (_, _) => await Parar();
        chkMostrar.CheckedChanged += (_, _) => txtPass.UseSystemPasswordChar = !chkMostrar.Checked;
        cbPreset.SelectionChangeCommitted += (_, _) => AplicarPreset();
        timer.Tick += async (_, _) => await TickAsync();
        timer.Start();

        Shown += async (_, _) =>
        {
            Logger.Info($"Aplicativo iniciado. FFmpeg: {Ffmpeg.Versao()}");
            Logger.Info($"Configuração: {AppConfig.ConfigPath}");
            StreamEngine.MatarOrfaos();
            await AtualizarDispositivos();
            if (_autostart) Hide();
            if (_cfg.TransmitirAoAbrir) Iniciar(false);
        };
        FormClosing += OnClosing;
    }

    private void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }

    private void OnLog(DateTime t, LogLevel lvl, string msg) => Ui(() =>
    {
        if (lvl == LogLevel.Ffmpeg && !chkFfmpegLog.Checked) return;
        if (rtbLog.Lines.Length > MaxLogLines)
        {
            rtbLog.Select(0, rtbLog.GetFirstCharIndexFromLine(MaxLogLines / 3));
            rtbLog.SelectedText = "";
        }
        rtbLog.SelectionStart = rtbLog.TextLength;
        rtbLog.SelectionColor = lvl switch
        {
            LogLevel.Error => Color.FromArgb(255, 110, 100),
            LogLevel.Warn => Color.FromArgb(255, 205, 90),
            LogLevel.Ffmpeg => Color.FromArgb(140, 170, 200),
            _ => Color.Gainsboro,
        };
        rtbLog.AppendText($"{t:HH:mm:ss} {lvl,-6} {msg}{Environment.NewLine}");
        rtbLog.ScrollToCaret();
    });

    // ------------------------------------------------------------------ config <-> tela

    private void CarregarNaTela()
    {
        cbPreset.Items.Add("(personalizado)");
        foreach (var p in _presets) cbPreset.Items.Add(p);
        var atual = _presets.FirstOrDefault(p => p.Codigo == _cfg.Codigo);
        cbPreset.SelectedItem = (object?)atual ?? cbPreset.Items[0];

        txtServidor.Text = _cfg.Servidor;
        numPorta.Value = Math.Clamp(_cfg.Porta, 1, 65535);
        txtStreamId.Text = _cfg.StreamId;
        txtPass.Text = "";
        txtPass.PlaceholderText = string.IsNullOrEmpty(_cfg.PassphraseProtegida)
            ? "(digite a passphrase)" : "(salva com segurança — deixe vazio para manter)";
        cbBitrate.SelectedItem = cbBitrate.Items.Contains(_cfg.Bitrate) ? _cfg.Bitrate : "128k";
        numLatencia.Value = Math.Clamp(_cfg.LatenciaMs, 20, 8000);
        chkAuto.Checked = _cfg.TransmitirAoAbrir;
        chkWindows.Checked = IniciarComWindows;
    }

    private void AplicarPreset()
    {
        if (cbPreset.SelectedItem is not RadioPreset p) return;
        txtServidor.Text = p.Servidor;
        numPorta.Value = p.Porta;
        txtStreamId.Text = p.StreamId;
        cbBitrate.SelectedItem = p.Bitrate;
        numLatencia.Value = Math.Clamp(p.LatenciaMs, 20, 8000);
        if (!string.IsNullOrEmpty(p.Observacao)) Logger.Warn($"{p.Nome}: {p.Observacao}");
        // Sugere o dispositivo do .bat antigo, se existir nesta máquina
        var idx = cbDevice.Items.IndexOf(p.DispositivoAudio);
        if (idx >= 0) cbDevice.SelectedIndex = idx;
        Logger.Info($"Modelo aplicado: {p.Nome}. Informe a passphrase e salve.");
    }

    private bool LerDaTela(bool salvar)
    {
        if (cbPreset.SelectedItem is RadioPreset p) { _cfg.Codigo = p.Codigo; _cfg.Nome = p.Nome; _cfg.AudioBufferMs = p.AudioBufferMs; }
        else { _cfg.Codigo = ""; }
        _cfg.DispositivoAudio = cbDevice.SelectedItem as string ?? "";
        _cfg.Servidor = txtServidor.Text.Trim();
        _cfg.Porta = (int)numPorta.Value;
        _cfg.StreamId = txtStreamId.Text.Trim();
        if (txtPass.Text.Length > 0) _cfg.SetPassphrase(txtPass.Text);
        _cfg.Bitrate = cbBitrate.SelectedItem as string ?? "128k";
        _cfg.LatenciaMs = (int)numLatencia.Value;
        _cfg.TransmitirAoAbrir = chkAuto.Checked;

        var erros = _cfg.Validar();
        if (erros.Count > 0)
        {
            MessageBox.Show(string.Join(Environment.NewLine, erros), "Verifique a configuração", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (salvar)
        {
            try
            {
                _cfg.Save();
                IniciarComWindows = chkWindows.Checked;
                txtPass.Text = "";
                txtPass.PlaceholderText = string.IsNullOrEmpty(_cfg.PassphraseProtegida)
                    ? "(sem passphrase)" : "(salva com segurança — deixe vazio para manter)";
            }
            catch (Exception ex)
            {
                Logger.Error($"Não foi possível salvar a configuração: {ex.Message}");
                return false;
            }
        }
        return true;
    }

    private async Task AtualizarDispositivos()
    {
        btnRefresh.Enabled = false;
        Logger.Info("Procurando entradas de áudio...");
        List<string> lista;
        try { lista = await Task.Run(Ffmpeg.ListarDispositivosAudio); }
        catch (Exception ex) { Logger.Error($"Falha ao listar dispositivos: {ex.Message}"); lista = new(); }

        cbDevice.Items.Clear();
        foreach (var d in lista) cbDevice.Items.Add(d);
        if (!string.IsNullOrEmpty(_cfg.DispositivoAudio))
        {
            if (!lista.Contains(_cfg.DispositivoAudio))
            {
                Logger.Warn($"Dispositivo configurado não encontrado: \"{_cfg.DispositivoAudio}\". Verifique o cabo/USB ou escolha outro.");
                cbDevice.Items.Insert(0, _cfg.DispositivoAudio);
            }
            cbDevice.SelectedItem = _cfg.DispositivoAudio;
        }
        else if (cbDevice.Items.Count > 0) cbDevice.SelectedIndex = 0;
        Logger.Info($"{lista.Count} entrada(s) de áudio encontrada(s): {string.Join(" | ", lista)}");
        btnRefresh.Enabled = !_engine.Rodando;
    }

    // ------------------------------------------------------------------ ações

    private void Iniciar(bool monitor)
    {
        if (_engine.Rodando) return;
        if (!LerDaTela(salvar: !monitor)) return;
        if (!monitor && string.IsNullOrEmpty(_cfg.GetPassphrase()))
        {
            if (MessageBox.Show("Nenhuma passphrase configurada. O Titan normalmente exige criptografia. Continuar mesmo assim?",
                    "Passphrase", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        }
        Logger.Info(monitor ? $"Testando entrada \"{_cfg.DispositivoAudio}\"." : $"Iniciando transmissão: {_cfg.Nome} -> {_cfg.Servidor}:{_cfg.Porta} ({_cfg.StreamId}), AAC {_cfg.Bitrate}, latência {_cfg.LatenciaMs} ms.");
        HabilitarEdicao(false);
        _engine.Start(_cfg, monitor);
    }

    private async Task Parar()
    {
        if (!_engine.Rodando) return;
        btnParar.Enabled = false;
        await _engine.StopAsync();
        vu.Reset();
        HabilitarEdicao(true);
    }

    private void HabilitarEdicao(bool on)
    {
        foreach (Control c in new Control[] { cbPreset, cbDevice, btnRefresh, txtServidor, numPorta, txtStreamId, txtPass, cbBitrate, numLatencia, btnSalvar, btnIniciar, btnMonitor })
            c.Enabled = on;
        btnParar.Enabled = !on;
    }

    private void SetStatusVisual(EngineState st, string msg)
    {
        (string txt, Color cor) = st switch
        {
            EngineState.NoAr => ("● NO AR", Color.FromArgb(30, 150, 70)),
            EngineState.Conectando => ("CONECTANDO...", Color.FromArgb(40, 110, 190)),
            EngineState.Reconectando => ("RECONECTANDO", Color.FromArgb(220, 130, 20)),
            EngineState.Monitorando => ("TESTE DE ENTRADA", Color.FromArgb(110, 80, 170)),
            _ => ("PARADO", Color.FromArgb(90, 90, 95)),
        };
        lblStatus.Text = txt;
        lblStatus.BackColor = cor;
        lblDetalhe.Text = msg;
        tray.Text = ("RNT Studio Stream Radio - " + txt).Length > 63 ? txt : "RNT Studio Stream Radio - " + txt;
        if (st == EngineState.Reconectando && !Visible)
            tray.ShowBalloonTip(3000, "RNT Studio Stream Radio", msg, ToolTipIcon.Warning);
        if (st == EngineState.Parado) HabilitarEdicao(true);
    }

    private async Task TickAsync()
    {
        var s = _engine.Stats;
        var agora = DateTime.Now;
        static string Dur(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m {t.Seconds:00}s" : $"{t.Minutes:00}m {t.Seconds:00}s";
        bool rodando = _engine.Rodando;

        _q["No ar há"].Text = s.NoArDesde is { } n && rodando ? Dur(agora - n) : "-";
        _q["Sessão"].Text = s.SessaoDesde is { } ss && rodando ? Dur(agora - ss) : "-";
        _q["Quedas"].Text = s.Quedas.ToString();
        _q["Quedas"].ForeColor = s.Quedas > 0 ? Color.DarkOrange : SystemColors.ControlText;
        _q["Última queda"].Text = s.UltimaQueda?.ToString("dd/MM HH:mm:ss") ?? "-";
        _q["Bitrate real"].Text = rodando ? s.Bitrate : "-";
        _q["Enviado"].Text = s.BytesEnviados > 0 ? $"{s.BytesEnviados / 1048576.0:0.0} MB" : "-";
        _q["Velocidade"].Text = rodando ? s.Velocidade : "-";
        var alerta = !rodando ? "-" : s.Silencio ? "SILÊNCIO" : s.Clipping ? "CLIPPING" : "OK";
        _q["Alerta"].Text = alerta;
        _q["Alerta"].ForeColor = alerta is "SILÊNCIO" or "CLIPPING" ? Color.Red : Color.SeaGreen;

        // Velocidade < 0.98x por muito tempo indica que a máquina/rede não acompanha o tempo real.
        if (rodando && _engine.State == EngineState.NoAr && agora.Second % 5 == 0)
        {
            try
            {
                var r = await _ping.SendPingAsync(_cfg.Servidor, 1500);
                _rtt = r.Status == IPStatus.Success ? $"{r.RoundtripTime} ms" : $"sem resposta ({r.Status})";
            }
            catch { _rtt = "bloqueado/sem DNS"; }
        }
        _q["Ping servidor"].Text = rodando ? _rtt : "-";
    }

    // ------------------------------------------------------------------ janela/bandeja

    private void MostrarJanela()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_saindo && e.CloseReason == CloseReason.UserClosing)
        {
            // Fechar no X apenas esconde: a transmissão continua.
            e.Cancel = true;
            Hide();
            tray.ShowBalloonTip(2500, "RNT Studio Stream Radio", "Continua rodando aqui. Para encerrar, clique com o botão direito e escolha Sair.", ToolTipIcon.Info);
        }
    }

    private async void Sair()
    {
        if (_engine.Rodando &&
            MessageBox.Show("A transmissão está ativa. Encerrar vai tirar a rádio do ar. Confirmar?", "Sair",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _saindo = true;
        await _engine.StopAsync();
        Logger.Info("Aplicativo encerrado pelo operador.");
        tray.Visible = false;
        Close();
        Application.Exit();
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static bool IniciarComWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("RntStudioStreamRadio") != null;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("RntStudioStreamRadio", $"\"{Environment.ProcessPath}\" --autostart");
            else k.DeleteValue("RntStudioStreamRadio", false);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Logger.Message -= OnLog;
            tray.Dispose();
            timer.Dispose();
            _ping.Dispose();
        }
        base.Dispose(disposing);
    }
}
