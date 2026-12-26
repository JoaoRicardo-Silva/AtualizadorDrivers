using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>Resultado agregado de todos os provedores consultados.</summary>
public sealed record AggregatedSearchResult(
    IReadOnlyList<DriverUpdate> Updates,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<DriverSource> QueriedSources);

/// <summary>
/// Executa todos os provedores em paralelo e junta os resultados. Uma falha em um
/// fabricante nunca impede os outros de retornar.
/// </summary>
public sealed class ProviderRegistry
{
    private readonly IReadOnlyList<IDriverProvider> _providers;

    public ProviderRegistry(params IDriverProvider[] providers)
    {
        _providers = providers;
    }

    public IReadOnlyList<IDriverProvider> Providers => _providers;

    public async Task<AggregatedSearchResult> SearchAsync(
        bool includeVendors,
        CancellationToken cancellationToken = default)
    {
        var selected = _providers
            .Where(p => includeVendors || p.Source == DriverSource.WindowsUpdate)
            .ToList();

        var tasks = selected.Select(p => RunSafeAsync(p, cancellationToken)).ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        var updates = new List<DriverUpdate>();
        var warnings = new List<string>();
        var queried = new List<DriverSource>();

        foreach (var result in results)
        {
            queried.Add(result.Source);
            updates.AddRange(result.Updates);

            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                warnings.Add(result.Warning!);
            }
        }

        var ordered = updates
            .OrderBy(u => u.Source)
            .ThenBy(u => u.DriverClass, StringComparer.OrdinalIgnoreCase)
            .ThenBy(u => u.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AggregatedSearchResult(ordered, warnings, queried);
    }

    private static async Task<ProviderSearchResult> RunSafeAsync(
        IDriverProvider provider,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await provider.SearchAsync(cancellationToken).ConfigureAwait(false);
            LogService.Instance.Info(
                $"Provedor {provider.DisplayName}: {result.Updates.Count} atualização(ões)" +
                (result.Available ? "." : " (indisponível)."));
            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Instance.Error($"Provedor {provider.DisplayName} falhou", ex);
            return ProviderSearchResult.Unavailable(provider.Source,
                $"{provider.DisplayName}: {ex.Message}");
        }
    }
}
