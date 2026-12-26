using System.Text.RegularExpressions;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>
/// Provedor AMD: tenta ler a página oficial de drivers da AMD (amd.com) para obter
/// a versão do AMD Software: Adrenalin Edition e o link do instalador.
///
/// A AMD não publica uma API JSON estável e documentada, então quando a página não
/// responde ou o padrão muda, o provedor NÃO inventa dados: devolve uma entrada
/// apenas com link (DriverPackageKind.LinkOnly) para o usuário baixar manualmente.
/// </summary>
public sealed class AmdProvider : IDriverProvider
{
    private const string DriversPageUrl = "https://www.amd.com/en/support/download/drivers.html";
    private const string ManualPageUrl = "https://www.amd.com/en/support/download/drivers.html";

    private static readonly Regex InstallerRegex = new(
        @"https?://(?:drivers|www)\.amd\.com/[^""'\s<>]+\.exe",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VersionRegex = new(
        @"adrenalin[^0-9]{0,40}(\d{2}\.\d{1,2}\.\d{1,2})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly GpuDetectionService _gpuDetection;

    public AmdProvider(GpuDetectionService gpuDetection)
    {
        _gpuDetection = gpuDetection;
    }

    public DriverSource Source => DriverSource.Amd;

    public string DisplayName => "AMD (site oficial)";

    public async Task<ProviderSearchResult> SearchAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var gpus = (await _gpuDetection.GetGpusAsync(cancellationToken).ConfigureAwait(false))
                .Where(g => g.Vendor == DriverVendor.Amd)
                .ToList();

            if (gpus.Count == 0)
            {
                return ProviderSearchResult.Unavailable(Source, "Nenhuma GPU AMD detectada neste computador.");
            }

            var package = await TryFetchOfficialAsync(cancellationToken).ConfigureAwait(false);

            if (package is null)
            {
                LogService.Instance.Warn(
                    "AMD: página oficial não respondeu ou mudou de formato; oferecendo link manual.");

                var manual = gpus
                    .GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(group => BuildManualEntry(group.First()))
                    .ToList();

                return new ProviderSearchResult(
                    Source,
                    manual,
                    "AMD: não foi possível ler a versão publicada no site oficial. " +
                    "Use o link para baixar manualmente.",
                    Available: false);
            }

            var updates = new List<DriverUpdate>();
            foreach (var gpu in gpus.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            {
                cancellationToken.ThrowIfCancellationRequested();

                updates.Add(new DriverUpdate
                {
                    Id = $"amd:adrenalin:{package.Value.Version}",
                    Title = $"{gpu.Name} — AMD Software: Adrenalin Edition {package.Value.Version}",
                    Description = "Driver oficial AMD (Adrenalin Edition) obtido na página de downloads da AMD.",
                    DriverClass = "Display",
                    Manufacturer = "AMD",
                    Provider = "AMD",
                    Model = gpu.Name,
                    HardwareId = gpu.PnpDeviceId,
                    DriverDate = null,
                    MaxDownloadSize = 0,
                    Version = package.Value.Version,
                    InstalledVersion = gpu.DriverVersion,
                    DownloadUrl = package.Value.Url,
                    InstallerArguments = "-INSTALL -SILENT",
                    RebootBehavior = 2,
                    Source = DriverSource.Amd,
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
            LogService.Instance.Error("Provedor AMD falhou", ex);
            return ProviderSearchResult.Unavailable(Source, "AMD indisponível: " + ex.Message);
        }
    }

    private static async Task<(string Version, string Url)?> TryFetchOfficialAsync(CancellationToken cancellationToken)
    {
        try
        {
            var html = await Http.GetStringAsync(DriversPageUrl, cancellationToken).ConfigureAwait(false);

            var versionMatch = VersionRegex.Match(html);
            var urlMatch = InstallerRegex.Match(html);

            if (!versionMatch.Success || !urlMatch.Success)
            {
                return null;
            }

            return (versionMatch.Groups[1].Value, urlMatch.Value);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("AMD: falha ao consultar amd.com: " + ex.Message);
            return null;
        }
    }

    private static DriverUpdate BuildManualEntry(GpuInfo gpu) => new()
    {
        Id = $"amd:manual:{gpu.PnpDeviceId}",
        Title = $"{gpu.Name} — AMD Software: Adrenalin Edition (download manual)",
        Description = "A versão publicada não pôde ser lida automaticamente. " +
                      "Abra a página oficial da AMD para baixar o driver mais recente.",
        DriverClass = "Display",
        Manufacturer = "AMD",
        Provider = "AMD",
        Model = gpu.Name,
        HardwareId = gpu.PnpDeviceId,
        DriverDate = null,
        MaxDownloadSize = 0,
        Version = string.Empty,
        InstalledVersion = gpu.DriverVersion,
        DownloadUrl = ManualPageUrl,
        InstallerArguments = string.Empty,
        RebootBehavior = 2,
        Source = DriverSource.Amd,
        PackageKind = DriverPackageKind.LinkOnly
    };
}
