using System.Text.RegularExpressions;
using AtualizadorDrivers.ViewModels;

namespace AtualizadorDrivers.Models;

/// <summary>Etapa em que uma atualização de driver se encontra.</summary>
public enum UpdateState
{
    Pending,
    Downloading,
    Downloaded,
    Installing,
    Installed,
    Failed,
    Skipped,
    RebootPending
}

/// <summary>
/// Uma atualização de driver encontrada pelo Windows Update.
/// Guarda também o objeto COM original (IUpdate) para download/instalação.
/// </summary>
public sealed class DriverUpdate : ObservableObject
{
    private static readonly Regex VersionRegex = new(@"\b(\d+\.\d+(?:\.\d+){0,3})\b", RegexOptions.Compiled);

    private bool _isSelected = true;
    private bool _canSelect = true;
    private UpdateState _state = UpdateState.Pending;
    private string _statusText = "Disponível";
    private double _progress;
    private string? _errorMessage;

    /// <summary>Identificador do update no Windows Update (UpdateID).</summary>
    public string Id { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    /// <summary>Classe do driver (Display, Net, Media, USB, HDC...).</summary>
    public string DriverClass { get; init; } = string.Empty;

    public string Manufacturer { get; init; } = string.Empty;

    public string Provider { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public string HardwareId { get; init; } = string.Empty;

    public DateTime? DriverDate { get; init; }

    public long MaxDownloadSize { get; init; }

    public string KbArticleIds { get; init; } = string.Empty;

    public bool EulaAccepted { get; init; }

    /// <summary>0 = nunca reinicia, 1 = sempre exige reinício, 2 = pode pedir reinício.</summary>
    public int RebootBehavior { get; init; }

    /// <summary>Objeto COM IUpdate. Não é exibido na interface.</summary>
    public object? ComUpdate { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool CanSelect
    {
        get => _canSelect;
        set => SetProperty(ref _canSelect, value);
    }

    public UpdateState State
    {
        get => _state;
        set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(IsFinished));
                OnPropertyChanged(nameof(IsFailed));
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public double Progress
    {
        get => _progress;
        set => SetProperty(ref _progress, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public bool IsFinished => State is UpdateState.Installed or UpdateState.Failed or UpdateState.Skipped or UpdateState.RebootPending;

    public bool IsFailed => State == UpdateState.Failed;

    /// <summary>Versão extraída do título (o Windows Update não expõe a versão como campo).</summary>
    public string VersionText
    {
        get
        {
            var match = VersionRegex.Match(Title);
            return match.Success ? match.Groups[1].Value : "—";
        }
    }

    public string DriverDateText => DriverDate?.ToString("dd/MM/yyyy") ?? "—";

    public string SizeText => MaxDownloadSize <= 0
        ? "—"
        : MaxDownloadSize >= 1024L * 1024L
            ? $"{MaxDownloadSize / 1024d / 1024d:0.#} MB"
            : $"{MaxDownloadSize / 1024d:0} KB";

    public string ClassText => string.IsNullOrWhiteSpace(DriverClass) ? "—" : DriverClass;

    public string ManufacturerText => string.IsNullOrWhiteSpace(Manufacturer)
        ? (string.IsNullOrWhiteSpace(Provider) ? "—" : Provider)
        : Manufacturer;

    public string RebootText => RebootBehavior switch
    {
        1 => "Exige reinício",
        2 => "Pode pedir reinício",
        _ => "Sem reinício"
    };
}
