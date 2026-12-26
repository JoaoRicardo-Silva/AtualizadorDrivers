using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>Provedor do Windows Update / Microsoft Update (WUAPI).</summary>
public sealed class WindowsUpdateProvider : IDriverProvider
{
    private readonly WindowsUpdateService _service;

    public WindowsUpdateProvider(WindowsUpdateService service)
    {
        _service = service;
    }

    public DriverSource Source => DriverSource.WindowsUpdate;

    public string DisplayName => "Windows Update / Microsoft Update";

    public async Task<ProviderSearchResult> SearchAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var updates = await _service.SearchDriverUpdatesAsync(cancellationToken).ConfigureAwait(false);
            return new ProviderSearchResult(Source, updates);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Error("Provedor Windows Update falhou", ex);
            return ProviderSearchResult.Unavailable(Source,
                "Windows Update indisponível: " + ex.Message);
        }
    }
}
