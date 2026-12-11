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
public sealed record UpdateInfo(Version Versao, string Arquivo, string Url, long Tamanho, string Sha256, string Pagina)
{
    /// <summary>Dono/repositório de onde veio a Release (ex.: RNT-Infraestrutura/RNT-Studio-Stream-Radio), tirado da página.</summary>
    public string Origem =>
        Uri.TryCreate(Pagina, UriKind.Absolute, out var u) && u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 2 } p
            ? $"{p[0]}/{p[1]}" : "desconhecida";
}

public sealed class UpdateException(string msg) : Exception(msg);

/// <summary>
/// Atualização pelo GitHub Releases (repositório público, sem token):
/// consulta a última Release, baixa o Setup.exe, confere o SHA-256 e roda o instalador em modo silencioso.
/// Nunca instala sozinho: quem chama decide quando.
/// </summary>
public static class Updater
{
    /// <summary>
    /// Onde procurar as Releases, em ordem. O repositório vai da conta infraestruturaNT para a organização
    /// RNT-Infraestrutura: até a transferência o endereço novo responde 404 e vale o antigo; depois, o novo.
    /// (O GitHub também redireciona o antigo, mas não dependemos disso.)
    /// </summary>
    public static readonly string[] Repos = { "RNT-Infraestrutura/RNT-Studio-Stream-Radio", "infraestruturaNT/RNT-Studio-Stream-Radio" };

    /// <summary>Endereço da API (só os testes trocam, apontando para um servidor local).</summary>
    internal static string ApiBase { get; set; } = "https://api.github.com";

    /// <summary>Versão em execução (vem da tag no build do GitHub Actions).</summary>
    public static Version Atual { get; } = Normalizar(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Pasta do próprio usuário: outro usuário da máquina não consegue trocar o instalador baixado.</summary>
    /// <remarks>O modo agendado (SYSTEM) troca para a pasta do app em Program Files: veja <see cref="AtualizacaoAgendada"/>.</remarks>
    public static string Pasta { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RNT Studio Stream Radio", "updates");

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

        HttpResponseMessage resp = null!;
        for (int i = 0; i < Repos.Length; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/repos/{Repos[i]}/releases/latest");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            try { resp = await Http.SendAsync(req, cts.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new UpdateException("o GitHub não respondeu (sem internet?)."); }
            catch (HttpRequestException ex) { throw new UpdateException($"sem acesso ao GitHub ({ex.Message})."); }
            if (resp.StatusCode != HttpStatusCode.NotFound || i == Repos.Length - 1) break;
            resp.Dispose();   // ainda não existe neste endereço: tenta o próximo
        }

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
    /// Confere o hash de novo com o arquivo travado contra escrita e abre o instalador em modo silencioso.
    /// Sem "runas" e sem script auxiliar: o próprio instalador pede a confirmação do Windows (UAC), pede ao app
    /// para fechar (ver <see cref="PedidoDeFechamento"/>) e, no fim, reabre o app como o usuário logado.
    /// Retorna o processo do instalador: se ele terminar com o app ainda aberto, a instalação não aconteceu
    /// (confirmação cancelada ou falha).
    /// </summary>
    public static Process Instalar(string setup, string sha256, bool agendada = false)
    {
        using var trava = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(trava)).ToLowerInvariant() != sha256)
            throw new UpdateException("o instalador foi alterado depois do download; atualização cancelada.");

        Directory.CreateDirectory(AppConfig.LogDir);
        var log = Path.Combine(AppConfig.LogDir, $"atualizacao-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        return Process.Start(new ProcessStartInfo(setup)
        {
            UseShellExecute = true,
            // /AGENDADO=1: o instalador roda como SYSTEM e reabre o app pela tarefa "Reabrir" (sessão do usuário logado)
            Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS{(agendada ? " /AGENDADO=1" : "")} \"/LOG={log}\"",
        }) ?? throw new UpdateException("o Windows não abriu o instalador.");
    }

    // ---- Combinado com o instalador ([Code] do installer/RntStudioStreamRadio.iss) ----
    private static string ArquivoPedido => Path.Combine(AppConfig.DataDir, "atualizando");
    private static string ArquivoFechou => Path.Combine(AppConfig.DataDir, "atualizando.ok");

    /// <summary>
    /// O instalador (já como administrador) grava "atualizando" antes de trocar os arquivos.
    /// Pedido com mais de 2 minutos é resto de instalação interrompida e é ignorado: nunca fecha o app à toa.
    /// </summary>
    public static bool PedidoDeFechamento()
    {
        try { return File.Exists(ArquivoPedido) && DateTime.Now - File.GetLastWriteTime(ArquivoPedido) < TimeSpan.FromMinutes(2); }
        catch { return false; }
    }

    /// <summary>Avisa o instalador que a transmissão já parou e o app está saindo.</summary>
    public static void ConfirmarFechamento()
    {
        try { File.WriteAllText(ArquivoFechou, DateTime.Now.ToString("O")); }
        catch (Exception ex) { Logger.Warn("Não foi possível avisar o instalador (ele fecha o app por conta própria): " + ex.Message); }
    }

    /// <summary>Marca para o app novo voltar a transmitir ao abrir (válida por 30 min).</summary>
    public static void MarcarRetomar()
    {
        try { Directory.CreateDirectory(Pasta); File.WriteAllText(MarcaRetomar, DateTime.Now.ToString("O")); }
        catch (Exception ex) { Logger.Warn("Não foi possível marcar a volta ao ar após a atualização: " + ex.Message); }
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
