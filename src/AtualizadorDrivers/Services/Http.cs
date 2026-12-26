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
    private static readonly Lazy<HttpClient> LazyClient = new(() => Create(TimeSpan.FromSeconds(20)));

    /// <summary>
    /// Cliente para downloads grandes: sem timeout total (o cancelamento vem do
    /// CancellationToken), porque um instalador de driver passa de 900 MB.
    /// </summary>
    private static readonly Lazy<HttpClient> LazyDownloadClient =
        new(() => Create(System.Threading.Timeout.InfiniteTimeSpan));

    private static HttpClient Create(TimeSpan timeout)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 8
        };

        var client = new HttpClient(handler)
        {
            Timeout = timeout
        };

        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AtualizadorDeDrivers", "1.0"));
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(Windows; +https://github.com/)"));
        client.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("pt-BR"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.8));

        return client;
    }

    public static HttpClient Client => LazyClient.Value;

    public static HttpClient DownloadClient => LazyDownloadClient.Value;

    public static async Task<string> GetStringAsync(string url, CancellationToken cancellationToken = default)
    {
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Baixa um arquivo para o destino reportando progresso de 0 a 100.</summary>
    public static async Task<long> DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await DownloadClient
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? -1L;

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var destination = new FileStream(
            destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long received = 0;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;

            if (total > 0)
            {
                progress?.Report(received * 100d / total);
            }
        }

        progress?.Report(100);
        return received;
    }
}
