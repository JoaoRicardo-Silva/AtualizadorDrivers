using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>
/// Provedor NVIDIA: usa a API oficial de consulta do site de drivers da NVIDIA
/// (AjaxDriverService + lookupValueSearch), a mesma que alimenta a página
/// "Baixar drivers" da NVIDIA. Não faz scraping de HTML.
/// </summary>
public sealed class NvidiaProvider : IDriverProvider
{
    private const string LookupSeriesUrl = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=2";
    private const string LookupFamilyUrl = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3";

    private const string DriverLookupUrl =
        "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php" +
        "?func=DriverManualLookup&psid={0}&pfid={1}&osID={2}&languageCode=1046&beta=0&isWHQL=1" +
        "&dltype=-1&dch=1&upCRD=0&qnf=0&sort1=0&numberOfResults=5";

    private readonly GpuDetectionService _gpuDetection;

    public NvidiaProvider(GpuDetectionService gpuDetection)
    {
        _gpuDetection = gpuDetection;
    }

    public DriverSource Source => DriverSource.Nvidia;

    public string DisplayName => "NVIDIA (site oficial)";

    public async Task<ProviderSearchResult> SearchAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var gpus = (await _gpuDetection.GetGpusAsync(cancellationToken).ConfigureAwait(false))
                .Where(g => g.Vendor == DriverVendor.Nvidia)
                .ToList();

            if (gpus.Count == 0)
            {
                return ProviderSearchResult.Unavailable(Source, "Nenhuma GPU NVIDIA detectada neste computador.");
            }

            var families = await LoadFamiliesAsync(cancellationToken).ConfigureAwait(false);
            if (families.Count == 0)
            {
                return ProviderSearchResult.Unavailable(Source, "Catálogo de produtos NVIDIA não pôde ser lido.");
            }

            var osId = ResolveOsId();
            var updates = new List<DriverUpdate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var warnings = new List<string>();

            foreach (var gpu in gpus)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var family = MatchFamily(gpu.Name, families);
                if (family is null)
                {
                    warnings.Add($"Modelo não encontrado no catálogo NVIDIA: {gpu.Name}");
                    LogService.Instance.Warn($"NVIDIA: modelo não mapeado no catálogo: {gpu.Name}");
                    continue;
                }

                if (!seen.Add(family.Pfid))
                {
                    continue;
                }

                var update = await QueryLatestAsync(gpu, family, osId, cancellationToken).ConfigureAwait(false);
                if (update is not null)
                {
                    updates.Add(update);
                }
            }

            var warning = warnings.Count == 0 ? null : string.Join(" ", warnings);
            return new ProviderSearchResult(Source, updates, warning);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Error("Provedor NVIDIA falhou", ex);
            return ProviderSearchResult.Unavailable(Source, "NVIDIA indisponível: " + ex.Message);
        }
    }

    private static async Task<List<NvidiaFamily>> LoadFamiliesAsync(CancellationToken cancellationToken)
    {
        var seriesXml = await Http.GetStringAsync(LookupSeriesUrl, cancellationToken).ConfigureAwait(false);
        var familyXml = await Http.GetStringAsync(LookupFamilyUrl, cancellationToken).ConfigureAwait(false);

        var series = ParseLookup(seriesXml);
        var families = ParseLookup(familyXml);

        var list = new List<NvidiaFamily>(families.Count);
        foreach (var family in families)
        {
            if (string.IsNullOrWhiteSpace(family.ParentId))
            {
                continue;
            }

            var seriesName = series.FirstOrDefault(s => s.Value == family.ParentId)?.Name ?? string.Empty;
            list.Add(new NvidiaFamily(family.Name, family.Value, family.ParentId, seriesName));
        }

        return list;
    }

    private static List<LookupEntry> ParseLookup(string xml)
    {
        var list = new List<LookupEntry>();

        try
        {
            var document = XDocument.Parse(xml);
            foreach (var element in document.Descendants("LookupValue"))
            {
                var name = element.Element("Name")?.Value?.Trim();
                var value = element.Element("Value")?.Value?.Trim();
                var parent = element.Attribute("ParentID")?.Value?.Trim();

                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(value))
                {
                    list.Add(new LookupEntry(name, value, parent ?? string.Empty));
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("Catálogo NVIDIA em formato inesperado: " + ex.Message);
        }

        return list;
    }

    /// <summary>
    /// Casa o nome da GPU com a família do catálogo. Prefere o nome mais longo que
    /// seja prefixo/contido, para "RTX 4070 Ti SUPER" não cair em "RTX 4070".
    /// </summary>
    private static NvidiaFamily? MatchFamily(string gpuName, List<NvidiaFamily> families)
    {
        var normalized = Normalize(gpuName);
        if (normalized.Length == 0)
        {
            return null;
        }

        NvidiaFamily? best = null;
        var bestLength = 0;

        foreach (var family in families)
        {
            var candidate = Normalize(family.Name);
            if (candidate.Length == 0)
            {
                continue;
            }

            var matches = normalized.Contains(candidate, StringComparison.Ordinal)
                          || candidate.Contains(normalized, StringComparison.Ordinal);

            if (matches && candidate.Length > bestLength)
            {
                best = family;
                bestLength = candidate.Length;
            }
        }

        return best;
    }

    private static string Normalize(string value)
    {
        var text = value.ToUpperInvariant()
            .Replace("NVIDIA", " ", StringComparison.Ordinal)
            .Replace("GEFORCE", " ", StringComparison.Ordinal)
            .Replace("LAPTOP GPU", " ", StringComparison.Ordinal)
            .Replace("NOTEBOOK", " ", StringComparison.Ordinal)
            .Replace("(R)", " ", StringComparison.Ordinal)
            .Replace("(TM)", " ", StringComparison.Ordinal);

        text = Regex.Replace(text, @"[^A-Z0-9 ]", " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text;
    }

    private static int ResolveOsId()
    {
        var version = Environment.OSVersion.Version;
        if (version.Build >= 22000)
        {
            return 135; // Windows 11
        }

        return Environment.Is64BitOperatingSystem ? 57 : 56; // Windows 10 64/32 bits
    }

    private static async Task<DriverUpdate?> QueryLatestAsync(
        GpuInfo gpu,
        NvidiaFamily family,
        int osId,
        CancellationToken cancellationToken)
    {
        var url = string.Format(CultureInfo.InvariantCulture, DriverLookupUrl, family.Psid, family.Pfid, osId);
        var json = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("IDS", out var ids) || ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0)
        {
            LogService.Instance.Info($"NVIDIA: nenhum driver publicado para {gpu.Name} ({family.Name}).");
            return null;
        }

        var info = ids[0].TryGetProperty("downloadInfo", out var downloadInfo) ? downloadInfo : default;
        if (info.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var version = ReadString(info, "Version");
        var downloadUrl = ReadString(info, "DownloadURL");
        if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(downloadUrl))
        {
            return null;
        }

        var installed = NvidiaVersion.FromWindowsDriverVersion(gpu.DriverVersion);
        var latest = NvidiaVersion.Parse(version);

        if (installed is not null && latest is not null && installed >= latest)
        {
            LogService.Instance.Info($"NVIDIA: {gpu.Name} já está atualizado ({installed} >= {latest}).");
            return null;
        }

        var packageName = Uri.UnescapeDataString(ReadString(info, "Name"));
        var releaseDate = ParseReleaseDate(ReadString(info, "ReleaseDateTime"));
        var size = await TryGetSizeAsync(downloadUrl, cancellationToken).ConfigureAwait(false);

        return new DriverUpdate
        {
            Id = $"nvidia:{family.Pfid}:{version}",
            Title = $"{gpu.Name} — {packageName} {version}",
            Description = $"Driver oficial NVIDIA ({family.SeriesName} / {family.Name}), WHQL, publicado em " +
                          $"{releaseDate?.ToString("dd/MM/yyyy") ?? "data não informada"}.",
            DriverClass = "Display",
            Manufacturer = "NVIDIA",
            Provider = "NVIDIA",
            Model = gpu.Name,
            HardwareId = gpu.PnpDeviceId,
            DriverDate = releaseDate,
            MaxDownloadSize = size,
            Version = version,
            InstalledVersion = gpu.DriverVersion,
            DownloadUrl = downloadUrl,
            InstallerArguments = "-s -clean -noreboot -noeula",
            RebootBehavior = 2,
            Source = DriverSource.Nvidia,
            PackageKind = DriverPackageKind.VendorInstaller
        };
    }

    private static async Task<long> TryGetSizeAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await Http.Client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            return response.IsSuccessStatusCode
                ? response.Content.Headers.ContentLength ?? 0
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static DateTime? ParseReleaseDate(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var cultures = new[] { "en-US", "pt-BR" };
        foreach (var culture in cultures)
        {
            if (DateTime.TryParse(value, CultureInfo.GetCultureInfo(culture),
                    DateTimeStyles.None, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static string ReadString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            _ => string.Empty
        };
    }

    private sealed record LookupEntry(string Name, string Value, string ParentId);

    private sealed record NvidiaFamily(string Name, string Pfid, string Psid, string SeriesName);
}

/// <summary>
/// Converte a versão do driver que o Windows reporta (ex.: 32.0.15.7283) para a
/// versão comercial da NVIDIA (572.83). Os dois últimos componentes formam os
/// cinco dígitos da versão do pacote.
/// </summary>
public static class NvidiaVersion
{
    public static Version? FromWindowsDriverVersion(string? windowsVersion)
    {
        if (string.IsNullOrWhiteSpace(windowsVersion))
        {
            return null;
        }

        var parts = windowsVersion.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 4)
        {
            return null;
        }

        var third = parts[^2];
        var fourth = parts[^1];

        if (!int.TryParse(third, out _) || !int.TryParse(fourth, out _))
        {
            return null;
        }

        var digits = third + fourth.PadLeft(4, '0');
        if (digits.Length < 5)
        {
            return null;
        }

        var tail = digits[^5..];
        var major = int.Parse(tail[..3], CultureInfo.InvariantCulture);
        var minor = int.Parse(tail[3..], CultureInfo.InvariantCulture);
        return new Version(major, minor);
    }

    public static Version? Parse(string? packageVersion)
    {
        if (string.IsNullOrWhiteSpace(packageVersion))
        {
            return null;
        }

        var match = Regex.Match(packageVersion, @"(\d+)\.(\d+)");
        if (!match.Success)
        {
            return null;
        }

        return new Version(
            int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }
}
