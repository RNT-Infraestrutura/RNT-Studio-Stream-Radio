using System.Diagnostics;
using System.Globalization;

namespace RntStudioStreamRadio.Core;

public enum EngineState { Parado, Conectando, NoAr, Reconectando, Monitorando }

public sealed class EngineStats
{
    public string Bitrate = "-";
    public double Kbps;                    // bitrate real enviado ao SRT
    public long BytesEnviados;
    public string Velocidade = "-";
    public int Quedas;                     // perdeu a conexão depois de estar no ar
    public int FalhasConexao;              // tentativas que não chegaram a conectar
    public int Tentativa;                  // tentativa atual de reconexão (0 = conectado)
    public DateTime? ProximaTentativa;     // quando será a próxima tentativa
    public DateTime? SessaoDesde;          // quando clicou em Iniciar
    public DateTime? NoArDesde;            // início da conexão atual
    public DateTime? UltimaQueda;
    public TimeSpan? VoltouEm;             // quanto tempo levou para reconectar após a última queda
    public IReadOnlyList<DateTime> HistoricoQuedas = Array.Empty<DateTime>();   // trocado inteiro (lido pela interface)
    public bool Silencio;
    public bool Clipping;
}

/// <summary>
/// Supervisiona o processo FFmpeg: inicia, lê medidor/progresso, detecta travamento,
/// e reinicia com espera progressiva (1, 2, 5, 10, 15 s) após cada queda.
/// </summary>
public sealed class StreamEngine
{
    public event Action<EngineState, string>? StateChanged;
    public event Action<double, double, double, double>? Levels;   // picoL, picoR, rmsL, rmsR (dBFS)
    public event Action<EngineStats>? StatsUpdated;

    public EngineState State { get; private set; } = EngineState.Parado;
    public EngineStats Stats { get; private set; } = new();
    public bool Rodando => _loop is { IsCompleted: false };

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private Process? _proc;
    private DateTime _ultimoProgresso;
    private long _ultimoTotal;
    private DateTime _ultimoSom;
    private long _srtAnterior;
    private DateTime _tAnterior;
    private bool _conectouNestaExecucao;
    private volatile bool _falhaEntrada;   // FFmpeg não conseguiu abrir o dispositivo de áudio
    private static readonly int[] Espera = { 1, 2, 5, 10, 15 };

    public void Start(AppConfig cfg, bool somenteMonitor)
    {
        if (Rodando) return;
        Stats = new EngineStats { SessaoDesde = DateTime.Now };
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loop = Task.Run(() => Loop(cfg, somenteMonitor, token));
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        Matar();
        if (_loop != null) { try { await _loop.ConfigureAwait(false); } catch { } }
        SetState(EngineState.Parado, "Transmissão parada pelo operador.");
    }

    private void Matar()
    {
        try { if (_proc is { HasExited: false }) _proc.Kill(entireProcessTree: true); } catch { }
    }

    /// <summary>Encerra FFmpeg órfão deste app (ex.: após travamento), evitando duas conexões no mesmo Stream ID.</summary>
    public static void MatarOrfaos()
    {
        var nosso = Ffmpeg.ExePath;
        if (!Path.IsPathRooted(nosso)) return; // só mata o ffmpeg embutido, nunca outro do sistema
        foreach (var p in Process.GetProcessesByName("ffmpeg"))
        {
            try
            {
                if (string.Equals(p.MainModule?.FileName, nosso, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill(true);
                    Logger.Warn($"FFmpeg órfão encerrado (PID {p.Id}).");
                }
            }
            catch { }
        }
    }

    private void SetState(EngineState s, string msg)
    {
        State = s;
        StateChanged?.Invoke(s, msg);
    }

    private async Task Loop(AppConfig cfg, bool monitor, CancellationToken ct)
    {
        int tentativa = 0;
        while (!ct.IsCancellationRequested)
        {
            var inicio = DateTime.Now;
            _conectouNestaExecucao = false;
            _falhaEntrada = false;
            Stats.ProximaTentativa = null;
            if (monitor) SetState(EngineState.Monitorando, "Testando a entrada (sem enviar ao servidor).");
            else if (tentativa == 0) SetState(EngineState.Conectando, $"Conectando a {cfg.Servidor}:{cfg.Porta}...");
            else SetState(EngineState.Reconectando, $"Tentativa {tentativa} de reconexão...");

            int code;
            try { code = await RodarUmaVez(cfg, monitor, ct); }
            catch (Exception ex) { Logger.Error($"Falha ao iniciar FFmpeg: {ex.Message}"); code = -1; }

            if (ct.IsCancellationRequested) break;

            Stats.NoArDesde = null;
            if (_conectouNestaExecucao)
            {
                Stats.Quedas++;
                Stats.UltimaQueda = DateTime.Now;
                Stats.HistoricoQuedas = Stats.HistoricoQuedas.Where(d => d >= DateTime.Now.AddHours(-24)).Append(DateTime.Now).ToArray();
                Logger.Warn($"Queda nº {Stats.Quedas}: FFmpeg encerrou (código {code}).");
            }
            else if (_falhaEntrada)
            {
                if (!monitor) Stats.FalhasConexao++;
                Logger.Error($"O FFmpeg não conseguiu abrir a entrada de áudio \"{cfg.DispositivoAudio}\" (código {code}). Veja as linhas do FFmpeg logo acima.");
            }
            else if (!monitor)
            {
                Stats.FalhasConexao++;
                Logger.Warn($"Não foi possível conectar a {cfg.Servidor}:{cfg.Porta} (código {code}).");
            }
            else
            {
                Logger.Warn($"Teste de entrada encerrou (código {code}). Verifique o dispositivo.");
            }

            if (monitor) break;   // teste de entrada não reconecta: o operador corrige e testa de novo
            if (!cfg.ReconexaoAutomatica)
            {
                Logger.Warn("Reconexão automática desligada: transmissão parada.");
                break;
            }

            // Se ficou no ar mais de 60 s, recomeça a espera progressiva do início.
            if ((DateTime.Now - inicio).TotalSeconds > 60) tentativa = 0;
            var espera = Espera[Math.Min(tentativa, Espera.Length - 1)];
            tentativa++;
            Stats.Tentativa = tentativa;
            Stats.ProximaTentativa = DateTime.Now.AddSeconds(espera);
            Logger.Info($"Nova tentativa em {espera} s (tentativa {tentativa}).");
            SetState(EngineState.Reconectando, $"Reconectando em {espera} s · tentativa {tentativa}");
            StatsUpdated?.Invoke(Stats);
            try { await Task.Delay(TimeSpan.FromSeconds(espera), ct); } catch (TaskCanceledException) { break; }
        }
        if (!ct.IsCancellationRequested) SetState(EngineState.Parado, "Transmissão parada.");
    }

    private async Task<int> RodarUmaVez(AppConfig cfg, bool monitor, CancellationToken ct)
    {
        var args = Ffmpeg.MontarArgs(cfg, monitor);
        Logger.Info("Executando: ffmpeg " + Ffmpeg.ParaLog(args, cfg));

        var psi = new ProcessStartInfo(Ffmpeg.ExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        p.Start();
        ProcessosFilhos.Vincular(p);   // se o app morrer, o Windows encerra este FFmpeg junto
        _proc = p;
        // Se o Parar chegou enquanto o processo subia, mata na hora (o callback roda já, se ct estiver cancelado).
        using var reg = ct.Register(() => { try { p.Kill(true); } catch { } });
        try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }

        _ultimoProgresso = DateTime.Now;
        _ultimoTotal = 0;
        _ultimoSom = DateTime.Now;
        _srtAnterior = 0;
        _tAnterior = DateTime.Now;

        var tOut = LerMedidor(p.StandardOutput.BaseStream, cfg, ct);
        var tErr = LerStderr(p.StandardError, monitor);
        using var fimVigia = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tWatch = Vigiar(p, fimVigia.Token);

        await p.WaitForExitAsync(CancellationToken.None);
        fimVigia.Cancel();
        await Task.WhenAll(tOut, tErr, tWatch);
        _proc = null;
        return p.ExitCode;
    }

    /// <summary>Se o progresso parar por 15 s, o FFmpeg está travado: mata para forçar reconexão.</summary>
    private async Task Vigiar(Process p, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct); } catch { return; }
            if ((DateTime.Now - _ultimoProgresso).TotalSeconds > 15)
            {
                Logger.Warn("Sem progresso há 15 s (FFmpeg travado). Reiniciando.");
                Matar();
                return;
            }
        }
    }

    private async Task LerMedidor(Stream s, AppConfig cfg, CancellationToken ct)
    {
        // 50 ms de áudio: 16000 Hz * 2 canais * 2 bytes * 0,05
        var buf = new byte[Ffmpeg.MeterSampleRate * 4 / 20];
        int filled = 0;
        try
        {
            while (true)
            {
                int n = await s.ReadAsync(buf.AsMemory(filled, buf.Length - filled));
                if (n <= 0) break;
                filled += n;
                if (filled < buf.Length) continue;
                filled = 0;

                var (pL, pR, rL, rR) = AudioMeter.Medir(buf);
                Levels?.Invoke(pL, pR, rL, rR);

                var agora = DateTime.Now;
                if (Math.Max(pL, pR) > cfg.SilencioLimiteDb) _ultimoSom = agora;
                bool silencio = (agora - _ultimoSom).TotalSeconds >= cfg.SilencioSegundos;
                if (silencio != Stats.Silencio)
                {
                    Stats.Silencio = silencio;
                    if (silencio) Logger.Warn($"SILÊNCIO: áudio abaixo de {cfg.SilencioLimiteDb} dBFS há {cfg.SilencioSegundos} s. Verifique a mesa/cabo.");
                    else Logger.Info("Áudio voltou.");
                }
                bool clip = Math.Max(pL, pR) >= -0.1;
                if (clip && !Stats.Clipping) Logger.Warn("CLIPPING: áudio atingiu 0 dBFS. Reduza o nível na mesa.");
                Stats.Clipping = clip;
            }
        }
        catch { /* processo encerrado */ }
    }

    private async Task LerStderr(StreamReader r, bool monitor)
    {
        string? line;
        while ((line = await r.ReadLineAsync()) != null)
        {
            line = line.Trim();
            if (line.Length == 0) continue;
            int eq = line.IndexOf('=');
            // Linhas de -progress: chave=valor, sem espaços na chave
            if (eq > 0 && !line[..eq].Contains(' '))
            {
                TratarProgresso(line[..eq], line[(eq + 1)..], monitor);
                continue;
            }
            if (line.Contains("Error opening input", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("options for input file", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Could not find audio only device", StringComparison.OrdinalIgnoreCase))
                _falhaEntrada = true;
            Logger.Ffmpeg(line);
        }
    }

    private void TratarProgresso(string k, string v, bool monitor)
    {
        switch (k)
        {
            case "speed": Stats.Velocidade = v; break;
            case "total_size":
                // total_size refere-se à PRIMEIRA saída (o SRT, mapeado antes do PCM do medidor).
                // Verificado com FFmpeg 7.1: total_size ~ 128 kbps x tempo, sem incluir o pipe:1.
                if (!monitor && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var total))
                {
                    var srt = total;
                    if (total > _ultimoTotal && State != EngineState.NoAr)
                    {
                        _conectouNestaExecucao = true;
                        Stats.NoArDesde = DateTime.Now;
                        Stats.Tentativa = 0;
                        Stats.ProximaTentativa = null;
                        if (Stats.UltimaQueda is { } uq && Stats.Quedas > 0)
                        {
                            Stats.VoltouEm = DateTime.Now - uq;
                            Logger.Ok($"Reconectado ao servidor em {Stats.VoltouEm.Value.TotalSeconds:0} s. Enviando áudio.");
                        }
                        else Logger.Ok("Conectado ao servidor. Enviando áudio.");
                        SetState(EngineState.NoAr, "No ar.");
                    }
                    var agora = DateTime.Now;
                    var dt = (agora - _tAnterior).TotalSeconds;
                    if (dt >= 0.5)
                    {
                        var kbps = (srt - _srtAnterior) * 8 / 1000.0 / dt;
                        Stats.Kbps = Math.Max(0, kbps);
                        Stats.Bitrate = kbps >= 0 ? $"{kbps:0} kbps" : "-";
                        _srtAnterior = srt;
                        _tAnterior = agora;
                    }
                    _ultimoTotal = total;
                    Stats.BytesEnviados = srt;
                }
                break;
            case "progress":
                _ultimoProgresso = DateTime.Now;
                StatsUpdated?.Invoke(Stats);
                break;
        }
    }
}
