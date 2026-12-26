using System.Globalization;
using System.Text.RegularExpressions;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>
/// Provedor Intel: lê a página oficial de download do driver de gráficos Intel
/// (Arc / Iris Xe) em intel.com e extrai a versão publicada e o link do instalador
/// em downloadmirror.intel.com. Só aceita links desse domínio oficial.
/// </summary>
public sealed class IntelProvider : IDriverProvider
{
    /// <summary>Página oficial "Intel Arc Graphics - Windows" no Centro de Download da Intel.</summary>
    private const string GraphicsPageUrl =
        "https://www.intel.com/content/www/us/en/download/785597/intel-arc-graphics-windows.html";

    private static readonly Regex InstallerRegex = new(
        @"https?://downloadmirror\.intel\.com/\d+/gfx_win_(\d+\.\d+)\.exe",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly GpuDetectionService _gpuDetection;

    public IntelProvider(GpuDetectionService gpuDetection)
    {
        _gpuDetection = gpuDetection;
    }

    public DriverSource Source => DriverSource.Intel;

    public string DisplayName => "Intel (site oficial)";

    public async Task<ProviderSearchResult> SearchAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var gpus = (await _gpuDetection.GetGpusAsync(cancellationToken).ConfigureAwait(false))
                .Where(g => g.Vendor == DriverVendor.Intel)
                .ToList();

            if (gpus.Count == 0)
            {
                return ProviderSearchResult.Unavailable(Source, "Nenhuma GPU Intel detectada neste computador.");
            }

            var html = await Http.GetStringAsync(GraphicsPageUrl, cancellationToken).ConfigureAwait(false);
            var match = InstallerRegex.Match(html);

            if (!match.Success)
            {
                LogService.Instance.Warn("Intel: link do instalador não encontrado na página oficial.");
                return ProviderSearchResult.Unavailable(Source,
                    "Não foi possível localizar o instalador na página oficial da Intel.");
            }

            var packageVersion = match.Groups[1].Value;
            var downloadUrl = match.Value;
            var latest = ParseVersion(packageVersion);

            var updates = new List<DriverUpdate>();

            foreach (var gpu in gpus)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var installed = IntelVersion.FromWindowsDriverVersion(gpu.DriverVersion);
                if (installed is not null && latest is not null && installed >= latest)
                {
                    LogService.Instance.Info($"Intel: {gpu.Name} já está atualizado ({installed} >= {latest}).");
                    continue;
                }

                updates.Add(new DriverUpdate
                {
                    Id = $"intel:gfx:{packageVersion}:{gpu.PnpDeviceId}",
                    Title = $"{gpu.Name} — Intel Graphics Driver {packageVersion}",
                    Description = "Driver oficial de gráficos Intel (Arc / Iris Xe) publicado no Centro de Download da Intel.",
                    DriverClass = "Display",
                    Manufacturer = "Intel",
                    Provider = "Intel",
                    Model = gpu.Name,
                    HardwareId = gpu.PnpDeviceId,
                    DriverDate = null,
                    MaxDownloadSize = 0,
                    Version = packageVersion,
                    InstalledVersion = gpu.DriverVersion,
                    DownloadUrl = downloadUrl,
                    InstallerArguments = "-s -overwrite",
                    RebootBehavior = 2,
                    Source = DriverSource.Intel,
                    PackageKind = DriverPackageKind.VendorInstaller
                });
            }

            return new ProviderSearchResult(Source, updates);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Error("Provedor Intel falhou", ex);
            return ProviderSearchResult.Unavailable(Source, "Intel indisponível: " + ex.Message);
        }
    }

    private static Version? ParseVersion(string value)
    {
        var match = Regex.Match(value, @"(\d+)\.(\d+)");
        if (!match.Success)
        {
            return null;
        }

        return new Version(
            int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// A versão do driver Intel no Windows (ex.: 32.0.101.9261) termina com a versão
/// do pacote (101.9261). Comparamos apenas esses dois últimos componentes.
/// </summary>
public static class IntelVersion
{
    public static Version? FromWindowsDriverVersion(string? windowsVersion)
    {
        if (string.IsNullOrWhiteSpace(windowsVersion))
        {
            return null;
        }

        var parts = windowsVersion.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 3)
        {
            return null;
        }

        if (!int.TryParse(parts[^2], out var major) || !int.TryParse(parts[^1], out var minor))
        {
            return null;
        }

        return new Version(major, minor);
    }
}
