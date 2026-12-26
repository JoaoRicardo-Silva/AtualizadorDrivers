namespace AtualizadorDrivers.Models;

/// <summary>Origem de uma atualização de driver.</summary>
public enum DriverSource
{
    WindowsUpdate,
    Nvidia,
    Amd,
    Intel,
    IntelWireless
}

/// <summary>
/// Como o pacote é obtido e instalado.
/// </summary>
public enum DriverPackageKind
{
    /// <summary>Pacote gerenciado pelo Windows Update Agent (download + instalação via WUAPI).</summary>
    WindowsUpdate,

    /// <summary>Instalador oficial do fabricante (.exe), baixado por HTTP e executado em modo silencioso.</summary>
    VendorInstaller,

    /// <summary>Sem download automático: apenas o link oficial para o usuário baixar manualmente.</summary>
    LinkOnly
}
