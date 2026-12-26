using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace AtualizadorDrivers.Services;

/// <summary>
/// Cliente HTTP compartilhado usado pelos provedores de fabricante.
/// Um único HttpClient evita esgotar sockets e mantém o User-Agent identificável.
/// </summary>
public static class Http
{
    private static readonly Lazy<HttpClient> LazyClient = new(() => Create(TimeSpan.FromSeconds(20), allowRedirect: true));

    /// <summary>
    /// Cliente para downloads grandes: sem timeout total (o cancelamento vem do
    /// CancellationToken), porque um instalador de driver passa de 900 MB.
    /// Redirecionamentos são seguidos manualmente para revalidar a allowlist a cada salto.
    /// </summary>
    private static readonly Lazy<HttpClient> LazyDownloadClient =
        new(() => Create(System.Threading.Timeout.InfiniteTimeSpan, allowRedirect: false));

    private static HttpClient Create(TimeSpan timeout, bool allowRedirect)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = allowRedirect,
            MaxAutomaticRedirections = 8
        };

        var client = new HttpClient(handler)
        {
            Timeout = timeout
        };

        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AtualizadorDeDrivers", "1.0"));
        client.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("pt-BR"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.8));

        return client;
    }

    public static HttpClient Client => LazyClient.Value;

    private static HttpClient DownloadClient => LazyDownloadClient.Value;

    public static async Task<string> GetStringAsync(string url, CancellationToken cancellationToken = default)
    {
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Baixa um arquivo para o destino reportando progresso de 0 a 100.
    /// Grava em ".part" e só move no final, para nunca deixar um .exe truncado no destino.
    /// Quando <paramref name="urlValidator"/> é informado, cada redirecionamento é revalidado.
    /// </summary>
    public static async Task<long> DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        Func<string, bool>? urlValidator = null)
    {
        var partialPath = destinationPath + ".part";
        var received = await DownloadToPartialAsync(url, partialPath, progress, cancellationToken, urlValidator)
            .ConfigureAwait(false);

        File.Move(partialPath, destinationPath, overwrite: true);
        return received;
    }

    private static async Task<long> DownloadToPartialAsync(
        string url,
        string partialPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        Func<string, bool>? urlValidator)
    {
        HttpResponseMessage? response = null;

        try
        {
            var current = url;

            for (var hop = 0; hop <= 5; hop++)
            {
                response = await DownloadClient
                    .GetAsync(current, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (!IsRedirect(response.StatusCode) || response.Headers.Location is null)
                {
                    break;
                }

                var next = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location.AbsoluteUri
                    : new Uri(new Uri(current), response.Headers.Location).AbsoluteUri;

                response.Dispose();
                response = null;

                if (urlValidator is not null && !urlValidator(next))
                {
                    throw new InvalidOperationException("Redirecionamento recusado: " + next);
                }

                current = next;
            }

            if (response is null)
            {
                throw new InvalidOperationException("Redirecionamentos demais ao baixar o instalador.");
            }

            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? -1L;

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var destination = new FileStream(
                partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long downloaded = 0;
            var lastReported = -1;
            int read;

            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                downloaded += read;

                if (total > 0)
                {
                    var percent = (int)(downloaded * 100d / total);
                    if (percent != lastReported)
                    {
                        lastReported = percent;
                        progress?.Report(percent);
                    }
                }
            }

            if (total > 0 && downloaded != total)
            {
                throw new IOException(
                    $"Download incompleto: {downloaded} de {total} bytes.");
            }

            progress?.Report(100);
            return downloaded;
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }
        finally
        {
            response?.Dispose();
        }
    }

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // arquivo em uso: fica para a próxima execução
        }
    }
}
