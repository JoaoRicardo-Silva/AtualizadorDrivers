namespace AtualizadorDrivers.Models;

/// <summary>Driver já instalado no computador (visão de inventário).</summary>
public sealed class InstalledDriver
{
    public string DeviceName { get; init; } = string.Empty;

    public string DeviceClass { get; init; } = string.Empty;

    public string DriverVersion { get; init; } = string.Empty;

    public string DriverDate { get; init; } = string.Empty;

    public string Manufacturer { get; init; } = string.Empty;

    public string Provider { get; init; } = string.Empty;

    public string InfName { get; init; } = string.Empty;

    public string DeviceId { get; init; } = string.Empty;

    public bool IsSigned { get; init; }

    public string DeviceNameText => string.IsNullOrWhiteSpace(DeviceName) ? "(dispositivo sem nome)" : DeviceName;

    public string ClassText => string.IsNullOrWhiteSpace(DeviceClass) ? "—" : DeviceClass;

    public string VersionText => string.IsNullOrWhiteSpace(DriverVersion) ? "—" : DriverVersion;

    public string DateText => string.IsNullOrWhiteSpace(DriverDate) ? "—" : DriverDate;

    public string ProviderText => string.IsNullOrWhiteSpace(Provider)
        ? (string.IsNullOrWhiteSpace(Manufacturer) ? "—" : Manufacturer)
        : Provider;

    public string InfText => string.IsNullOrWhiteSpace(InfName) ? "—" : InfName;

    public string SignedText => IsSigned ? "Assinado" : "Não assinado";

    /// <summary>Texto usado pelo filtro de busca da aba de inventário.</summary>
    public string SearchBlob =>
        $"{DeviceName} {DeviceClass} {DriverVersion} {Manufacturer} {Provider} {InfName} {DeviceId}".ToLowerInvariant();
}
