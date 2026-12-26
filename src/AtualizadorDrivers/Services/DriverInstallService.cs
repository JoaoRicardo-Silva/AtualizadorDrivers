using System.Diagnostics;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services;

/// <summary>
/// Roteia download e instalação conforme o tipo de pacote:
/// Windows Update (WUAPI), instalador de fabricante (.exe) ou apenas link.
/// </summary>
public sealed class DriverInstallService
{
    private readonly WindowsUpdateService _windowsUpdate;
    private readonly VendorInstallerService _vendor;
    private readonly Dictionary<string, string> _downloaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    /// <summary>Descarta os caminhos baixados na sessão anterior antes de um novo lote.</summary>
    public void ResetDownloads()
    {
        lock (_sync)
        {
            _downloaded.Clear();
        }
    }

    public DriverInstallService(WindowsUpdateService windowsUpdate, VendorInstallerService vendor)
    {
        _windowsUpdate = windowsUpdate;
        _vendor = vendor;
    }

    public async Task DownloadAsync(
        DriverUpdate item,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        switch (item.PackageKind)
        {
            case DriverPackageKind.WindowsUpdate:
                await _windowsUpdate.DownloadAsync(item, cancellationToken).ConfigureAwait(false);
                return;

            case DriverPackageKind.VendorInstaller:
                var path = await _vendor.DownloadAsync(item, progress, cancellationToken).ConfigureAwait(false);
                lock (_sync)
                {
                    _downloaded[item.Id] = path;
                }

                return;

            case DriverPackageKind.LinkOnly:
                return;

            default:
                throw new InvalidOperationException("Tipo de pacote desconhecido.");
        }
    }

    public async Task<InstallOutcome> InstallAsync(
        DriverUpdate item,
        CancellationToken cancellationToken = default)
    {
        switch (item.PackageKind)
        {
            case DriverPackageKind.WindowsUpdate:
                return await _windowsUpdate.InstallAsync(item, cancellationToken).ConfigureAwait(false);

            case DriverPackageKind.VendorInstaller:
                string? path;
                lock (_sync)
                {
                    _downloaded.TryGetValue(item.Id, out path);
                }

                if (string.IsNullOrWhiteSpace(path))
                {
                    return new InstallOutcome(false, false,
                        "O instalador não foi baixado nesta sessão. Baixe novamente.");
                }

                return await _vendor.InstallAsync(item, path, cancellationToken).ConfigureAwait(false);

            case DriverPackageKind.LinkOnly:
                OpenInBrowser(item.DownloadUrl);
                return new InstallOutcome(false, false,
                    "Sem download automático: a página oficial do fabricante foi aberta no navegador.");

            default:
                return new InstallOutcome(false, false, "Tipo de pacote desconhecido.");
        }
    }

    private static void OpenInBrowser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            LogService.Instance.Warn("Link inválido para abrir no navegador: " + url);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            LogService.Instance.Info("Página oficial aberta no navegador: " + uri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("Não foi possível abrir o navegador: " + ex.Message);
        }
    }
}
