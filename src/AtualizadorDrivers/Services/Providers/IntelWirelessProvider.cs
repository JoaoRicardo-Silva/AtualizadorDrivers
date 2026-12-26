using System.Globalization;
using System.Text.RegularExpressions;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>
/// Provedor Intel para Wi-Fi e Bluetooth: detecta os adaptadores Intel sem fio e lê as
/// páginas oficiais do Centro de Download da Intel para obter a versão publicada e o
/// link do instalador em downloadmirror.intel.com. Quando a página não responde ou muda
/// de formato, devolve apenas o link oficial (LinkOnly) em vez de inventar dados.
/// </summary>
public sealed class IntelWirelessProvider : IDriverProvider
{
    private const string WifiPageUrl =
        "https://www.intel.com/content/www/us/en/download/19351/intel-wireless-wi-fi-drivers-for-windows-10-and-windows-11.html";

    private const string BluetoothPageUrl =
        "https://www.intel.com/content/www/us/en/download/18649/intel-wireless-bluetooth-for-windows-10-and-windows-11.html";

    private static readonly Regex WifiInstallerRegex = new(
        @"https?://downloadmirror\.intel\.com/\d+/WiFi-(\d+(?:\.\d+)+)-[A-Za-z0-9_.-]*\.exe",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BluetoothInstallerRegex = new(
        @"https?://downloadmirror\.intel\.com/\d+/BT-(\d+(?:\.\d+)+)-[A-Za-z0-9_.-]*\.exe",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly WirelessDetectionService _detection;

    public IntelWirelessProvider(WirelessDetectionService detection)
    {
        _detection = detection;
    }

    public DriverSource Source => DriverSource.IntelWireless;

    public string DisplayName => "Intel Wi-Fi/Bluetooth (site oficial)";

    public async Task<ProviderSearchResult> SearchAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var adapters = (await _detection.GetAdaptersAsync(cancellationToken).ConfigureAwait(false))
                .GroupBy(a => a.DeviceId + "|" + a.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            if (adapters.Count == 0)
            {
                return ProviderSearchResult.Unavailable(
                    Source, "Nenhum adaptador Intel Wi-Fi/Bluetooth detectado neste computador.");
            }

            var updates = new List<DriverUpdate>();
            var warnings = new List<string>();

            var wifi = adapters.Where(a => a.Kind == WirelessKind.Wifi).ToList();
            if (wifi.Count > 0)
            {
                await AddPackageAsync(updates, warnings, wifi, WirelessKind.Wifi,
                    WifiPageUrl, WifiInstallerRegex, cancellationToken).ConfigureAwait(false);
            }

            var bluetooth = adapters.Where(a => a.Kind == WirelessKind.Bluetooth).ToList();
            if (bluetooth.Count > 0)
            {
                await AddPackageAsync(updates, warnings, bluetooth, WirelessKind.Bluetooth,
                    BluetoothPageUrl, BluetoothInstallerRegex, cancellationToken).ConfigureAwait(false);
            }

            return new ProviderSearchResult(
                Source,
                updates,
                warnings.Count == 0 ? null : string.Join(" ", warnings));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Error("Provedor Intel Wi-Fi/Bluetooth falhou", ex);
            return ProviderSearchResult.Unavailable(Source, "Intel Wi-Fi/Bluetooth indisponível: " + ex.Message);
        }
    }

    private async Task AddPackageAsync(
        List<DriverUpdate> updates,
        List<string> warnings,
        List<WirelessAdapterInfo> adapters,
        WirelessKind kind,
        string pageUrl,
        Regex installerRegex,
        CancellationToken cancellationToken)
    {
        var label = kind == WirelessKind.Wifi ? "Wi-Fi" : "Bluetooth";
        string? packageVersion = null;
        string? downloadUrl = null;

        try
        {
            var html = await Http.GetStringAsync(pageUrl, cancellationToken).ConfigureAwait(false);
            var match = installerRegex.Match(html);

            if (match.Success)
            {
                packageVersion = match.Groups[1].Value;
                downloadUrl = match.Value;
            }
            else
            {
                LogService.Instance.Warn($"Intel {label}: link do instalador não encontrado na página oficial.");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn($"Intel {label}: falha ao ler a página oficial: {ex.Message}");
        }

        if (packageVersion is null || downloadUrl is null)
        {
            warnings.Add($"Intel {label}: não foi possível localizar o instalador na página oficial; " +
                         "use o link manual.");

            updates.Add(new DriverUpdate
            {
                Id = $"intel:{(kind == WirelessKind.Wifi ? "wifi" : "bt")}:manual",
                Title = $"Intel {label} Driver (download manual)",
                Description = $"Página oficial do driver Intel Wireless {label}. Abra o link e baixe o instalador.",
                DriverClass = kind == WirelessKind.Wifi ? "Net" : "Bluetooth",
                Manufacturer = "Intel",
                Provider = "Intel",
                Model = JoinNames(adapters),
                HardwareId = adapters[0].DeviceId,
                MaxDownloadSize = 0,
                Version = string.Empty,
                InstalledVersion = adapters[0].DriverVersion,
                DownloadUrl = pageUrl,
                InstallerArguments = string.Empty,
                RebootBehavior = 2,
                Source = DriverSource.IntelWireless,
                PackageKind = DriverPackageKind.LinkOnly
            });

            return;
        }

        var outdated = adapters.Where(a => !IsUpToDate(a.DriverVersion, packageVersion)).ToList();
        if (outdated.Count == 0)
        {
            LogService.Instance.Info($"Intel {label}: já está atualizado ({packageVersion}).");
            return;
        }

        updates.Add(new DriverUpdate
        {
            Id = $"intel:{(kind == WirelessKind.Wifi ? "wifi" : "bt")}:{packageVersion}",
            Title = $"Intel {label} Driver {packageVersion}",
            Description = $"Pacote oficial Intel Wireless {label} {packageVersion} para Windows 10/11 64 bits.",
            DriverClass = kind == WirelessKind.Wifi ? "Net" : "Bluetooth",
            Manufacturer = "Intel",
            Provider = "Intel",
            Model = JoinNames(outdated),
            HardwareId = outdated[0].DeviceId,
            MaxDownloadSize = 0,
            Version = packageVersion,
            InstalledVersion = outdated[0].DriverVersion,
            DownloadUrl = downloadUrl,
            InstallerArguments = "-s",
            RebootBehavior = 2,
            Source = DriverSource.IntelWireless,
            PackageKind = DriverPackageKind.VendorInstaller
        });
    }

    private static string JoinNames(IEnumerable<WirelessAdapterInfo> adapters)
        => string.Join(", ", adapters
            .Select(a => a.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Compara a versão instalada (ex.: 24.90.0.3) com a do pacote (ex.: 24.90.0)
    /// usando apenas os componentes que o pacote informa.
    /// </summary>
    public static bool IsUpToDate(string? installedVersion, string packageVersion)
    {
        var installed = ParseParts(installedVersion);
        var package = ParseParts(packageVersion);

        if (installed.Count == 0 || package.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < package.Count; i++)
        {
            var value = i < installed.Count ? installed[i] : 0;
            if (value != package[i])
            {
                return value > package[i];
            }
        }

        return true;
    }

    private static List<int> ParseParts(string? version)
    {
        var parts = new List<int>();
        if (string.IsNullOrWhiteSpace(version))
        {
            return parts;
        }

        foreach (var part in version.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                break;
            }

            parts.Add(value);
        }

        return parts;
    }
}
