using System.Security.Principal;

namespace AtualizadorDrivers.Services;

public static class ElevationHelper
{
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static string MachineSummary()
    {
        var os = Environment.OSVersion.Version;
        var name = os.Major >= 10 && os.Build >= 22000 ? "Windows 11" : "Windows 10";
        return $"{Environment.MachineName} · {name} (build {os.Build}) · {(Environment.Is64BitOperatingSystem ? "64 bits" : "32 bits")}";
    }
}
