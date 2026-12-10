using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RntStudioStreamRadio.Core;

/// <summary>Versão nova encontrada nas Releases do GitHub.</summary>
public sealed record UpdateInfo(Version Versao, string Arquivo, string Url, long Tamanho, string Sha256, string Pagina);

public sealed class UpdateException(string msg) : Exception(msg);

/// <summary>
/// Atualização pelo GitHub Releases (repositório público, sem token):
/// consulta a última Release, baixa o Setup.exe, confere o SHA-256 e roda o instalador em modo silencioso.
/// Nunca instala sozinho: quem chama decide quando.
/// </summary>
public static class Updater
{
    public const string Repo = "infraestruturaNT/RNT-Studio-Stream-Radio";

    /// <summary>Endereço da API (só os testes trocam, apontando para um servidor local).</summary>
    internal static string ApiBase { get; set; } = "https://api.github.com";

    /// <summary>Versão em execução (vem da tag no build do GitHub Actions).</summary>
    public static Version Atual { get; } = Normalizar(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Pasta do próprio usuário: outro usuário da máquina não consegue trocar o instalador baixado.</summary>
    public static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RNT Studio Stream Radio", "updates");

    /// <summary>Marca deixada antes de atualizar com a rádio no ar: o app novo volta a transmitir ao abrir.</summary>
    public static string MarcaRetomar => Path.Combine(Pasta, "retomar-transmissao");

    private static readonly HttpClient Http = CriarHttp();

    private static HttpClient CriarHttp()
    {
        var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };   // prazos controlados por CancellationToken
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RntStudioStreamRadio", Atual.ToString(3)));
        return h;
    }

    private static Version Normalizar(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Retorna a versão nova, ou null se a instalada já é a mais recente.</summary>
    public static async Task<UpdateInfo?> VerificarAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/repos/{Repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        HttpResponseMessage resp;
        try { resp = await Http.SendAsync(req, cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UpdateException("o GitHub não respondeu (sem internet?)."); }
        catch (HttpRequestException ex) { throw new UpdateException($"sem acesso ao GitHub ({ex.Message})."); }

        using (resp)
        {
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new UpdateException("nenhuma versão publicada encontrada (repositório privado ou sem Release).");
            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateException("limite de consultas do GitHub atingido; tenta de novo mais tarde.");
            if (!resp.IsSuccessStatusCode)
                throw new UpdateException($"o GitHub respondeu {(int)resp.StatusCode}.");

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v))
                throw new UpdateException($"tag da Release sem número de versão: \"{tag}\".");
            v = Normalizar(v);
            if (v <= Atual) return null;

            var notas = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            var pagina = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                var nome = a.GetProperty("name").GetString() ?? "";
                if (!Regex.IsMatch(nome, @"^RntStudioStreamRadio-Setup-[\w.\-]+\.exe$", RegexOptions.IgnoreCase)) continue;

                // SHA-256 calculado pelo GitHub para o arquivo; se faltar, o publicado nas notas da Release.
                string? sha = null;
                if (a.TryGetProperty("digest", out var d) && d.GetString() is { } dg && dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    sha = dg[7..];
                sha ??= Regex.Match(notas, @"SHA-256 do instalador:\s*([0-9a-fA-F]{64})") is { Success: true } m ? m.Groups[1].Value : null;
                if (sha is null || sha.Length != 64)
                    throw new UpdateException($"a versão {v.ToString(3)} não informa o SHA-256 do instalador; atualização bloqueada por segurança.");

                return new UpdateInfo(v, nome, a.GetProperty("browser_download_url").GetString() ?? "",
                    a.GetProperty("size").GetInt64(), sha.ToLowerInvariant(), pagina);
            }
            throw new UpdateException($"a versão {v.ToString(3)} não tem o instalador anexado.");
        }
    }

    /// <summary>Baixa o instalador (reaproveita se já baixado) e confere o SHA-256.</summary>
    public static async Task<string> BaixarAsync(UpdateInfo u, IProgress<double>? progresso, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Pasta);
        var destino = Path.Combine(Pasta, Path.GetFileName(u.Arquivo));

        // limpa instaladores antigos
        foreach (var f in Directory.EnumerateFiles(Pasta, "*.exe").Concat(Directory.EnumerateFiles(Pasta, "*.part")))
            if (!string.Equals(f, destino, StringComparison.OrdinalIgnoreCase)) { try { File.Delete(f); } catch { } }

        if (File.Exists(destino) && await HashAsync(destino, ct) == u.Sha256) return destino;

        var tmp = destino + ".part";
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            cts.CancelAfter(TimeSpan.FromMinutes(15));
            using var resp = await Http.GetAsync(u.Url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) throw new UpdateException($"download falhou ({(int)resp.StatusCode}).");
            var total = resp.Content.Headers.ContentLength ?? u.Tamanho;
            await using var src = await resp.Content.ReadAsStreamAsync(cts.Token);
            await using var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buf = new byte[81920];
            long lido = 0;
            int n;
            while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), cts.Token);
                lido += n;
                if (total > 0) progresso?.Report((double)lido / total);
            }
        }

        var obtido = await HashAsync(tmp, ct);
        if (obtido != u.Sha256)
        {
            try { File.Delete(tmp); } catch { }
            throw new UpdateException("o arquivo baixado não confere com o SHA-256 publicado; foi descartado.");
        }
        File.Move(tmp, destino, true);
        return destino;
    }

    /// <summary>
    /// Confere o hash de novo com o arquivo travado contra escrita e inicia o instalador como administrador (UAC).
    /// Lança Win32Exception 1223 se o operador cancelar a confirmação do Windows.
    /// </summary>
    public static void Instalar(string setup, string sha256, bool retomarTransmissao)
    {
        using var trava = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(trava)).ToLowerInvariant() != sha256)
            throw new UpdateException("o instalador foi alterado depois do download; atualização cancelada.");

        if (retomarTransmissao) File.WriteAllText(MarcaRetomar, DateTime.Now.ToString("O"));
        else File.Delete(MarcaRetomar);

        Directory.CreateDirectory(AppConfig.LogDir);
        var log = Path.Combine(AppConfig.LogDir, $"atualizacao-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        Process? instalador;
        try
        {
            // "runas" pede a confirmação do Windows (UAC) aqui mesmo: se cancelar, nada muda e o app segue no ar.
            instalador = Process.Start(new ProcessStartInfo(setup)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS \"/LOG={log}\"",
            });
        }
        catch
        {
            try { File.Delete(MarcaRetomar); } catch { }
            throw;
        }
        if (instalador != null) IniciarVigia(instalador.Id);
    }

    /// <summary>
    /// Processo pequeno, como o usuário logado (sem privilégio de administrador), que espera o instalador terminar
    /// e reabre o app. Se a instalação falhar, reabre a versão antiga: a rádio volta ao ar de qualquer jeito.
    /// Usa o PowerShell do Windows porque o próprio .exe do app vai ser substituído.
    /// </summary>
    private static void IniciarVigia(int pidInstalador)
    {
        var exe = (Environment.ProcessPath ?? "").Replace("'", "''");
        var script =
            $"$fim = (Get-Date).AddMinutes(15); " +
            $"while ((Get-Process -Id {pidInstalador} -ErrorAction SilentlyContinue) -and ((Get-Date) -lt $fim)) {{ Start-Sleep -Seconds 2 }}; " +
            $"Start-Sleep -Seconds 2; Start-Process -FilePath '{exe}'";
        var cod = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {cod}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    /// <summary>Se o app foi reaberto por uma atualização feita com a rádio no ar, apaga a marca e retorna true.</summary>
    public static bool ConsumirMarcaRetomar()
    {
        try
        {
            if (!File.Exists(MarcaRetomar)) return false;
            var quando = File.GetLastWriteTime(MarcaRetomar);
            File.Delete(MarcaRetomar);
            return DateTime.Now - quando < TimeSpan.FromMinutes(30);   // marca velha (instalação falhou) não religa nada
        }
        catch { return false; }
    }

    private static async Task<string> HashAsync(string arquivo, CancellationToken ct)
    {
        await using var fs = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
    }
}
