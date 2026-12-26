using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services.Providers;

/// <summary>Resultado da consulta de um provedor.</summary>
public sealed record ProviderSearchResult(
    DriverSource Source,
    IReadOnlyList<DriverUpdate> Updates,
    string? Warning = null,
    bool Available = true)
{
    public static ProviderSearchResult Unavailable(DriverSource source, string warning)
        => new(source, Array.Empty<DriverUpdate>(), warning, Available: false);

    public static ProviderSearchResult Empty(DriverSource source, string? warning = null)
        => new(source, Array.Empty<DriverUpdate>(), warning, Available: true);
}

/// <summary>
/// Contrato de uma fonte de drivers. Cada fabricante (ou o Windows Update)
/// implementa esta interface; a interface gráfica não conhece detalhes de cada um.
/// </summary>
public interface IDriverProvider
{
    DriverSource Source { get; }

    /// <summary>Nome exibido na interface e no log.</summary>
    string DisplayName { get; }

    /// <summary>Consulta atualizações disponíveis. Nunca deve lançar: erros viram Warning.</summary>
    Task<ProviderSearchResult> SearchAsync(CancellationToken cancellationToken = default);
}
