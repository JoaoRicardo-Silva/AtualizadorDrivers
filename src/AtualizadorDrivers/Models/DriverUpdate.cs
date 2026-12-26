using System.Runtime.InteropServices;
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
/// Uma atualização de driver encontrada por um provedor (Windows Update ou fabricante).
/// Guarda o objeto COM IUpdate quando a origem é o Windows Update, ou a URL do
/// instalador oficial quando a origem é um fabricante.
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

    /// <summary>Identificador do update no Windows Update (UpdateID) ou chave do provedor.</summary>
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

    /// <summary>Provedor que encontrou esta atualização.</summary>
    public DriverSource Source { get; init; } = DriverSource.WindowsUpdate;

    /// <summary>Forma de obtenção/instalação do pacote.</summary>
    public DriverPackageKind PackageKind { get; init; } = DriverPackageKind.WindowsUpdate;

    /// <summary>Versão do pacote informada pelo provedor (vazio = extrair do título).</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>Versão do driver instalado hoje, para comparação.</summary>
    public string InstalledVersion { get; init; } = string.Empty;

    /// <summary>URL do instalador oficial (apenas provedores de fabricante).</summary>
    public string DownloadUrl { get; init; } = string.Empty;

    /// <summary>Argumentos de instalação silenciosa do instalador do fabricante.</summary>
    public string InstallerArguments { get; init; } = string.Empty;

    /// <summary>Objeto COM IUpdate (somente Windows Update). Não é exibido na interface.</summary>
    public object? ComUpdate { get; set; }

    /// <summary>
    /// Descarta a referência RCW do IUpdate. Deve ser chamado quando a atualização sai da
    /// lista (nova varredura), senão o objeto COM fica vivo até o coletor de lixo agir.
    /// </summary>
    public void ReleaseComUpdate()
    {
        var comUpdate = ComUpdate;
        ComUpdate = null;

        if (comUpdate is null || !Marshal.IsComObject(comUpdate))
        {
            return;
        }

        try
        {
            Marshal.FinalReleaseComObject(comUpdate);
        }
        catch (Exception ex)
        {
            Services.LogService.Instance.Warn(
                "Falha ao liberar o objeto COM da atualização \"" + Title + "\": " + ex.Message);
        }
    }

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
        set => SetProperty(ref _state, value);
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

    /// <summary>Só pode ser instalado automaticamente quando há pacote executável.</summary>
    public bool IsManualOnly => PackageKind == DriverPackageKind.LinkOnly;

    /// <summary>Versão exibida: a informada pelo provedor ou extraída do título.</summary>
    public string VersionText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Version))
            {
                return Version;
            }

            var match = VersionRegex.Match(Title);
            return match.Success ? match.Groups[1].Value : "—";
        }
    }

    public string InstalledVersionText => string.IsNullOrWhiteSpace(InstalledVersion) ? "—" : InstalledVersion;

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

    public string SourceText => Source switch
    {
        DriverSource.Nvidia => "NVIDIA",
        DriverSource.Amd => "AMD",
        DriverSource.Intel => "Intel",
        DriverSource.IntelWireless => "Intel Wi-Fi/Bluetooth",
        _ => "Windows Update"
    };

    public string RebootText => RebootBehavior switch
    {
        1 => "Exige reinício",
        2 => "Pode pedir reinício",
        _ => "Sem reinício"
    };
}
