using System.Text.Json;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services;

/// <summary>
/// Inventário dos drivers já instalados na máquina (WMI Win32_PnPSignedDriver).
/// Serve para o usuário ver "tudo que existe no PC", não só o que tem atualização.
/// </summary>
public sealed class DriverInventoryService
{
    private const string Script = """
        Get-CimInstance -ClassName Win32_PnPSignedDriver -ErrorAction Stop | ForEach-Object {
            [pscustomobject]@{
                DeviceName         = $_.DeviceName
                DeviceClass        = $_.DeviceClass
                DriverVersion      = $_.DriverVersion
                DriverDate         = $(if ($_.DriverDate) { $_.DriverDate.ToString('yyyy-MM-dd') } else { '' })
                Manufacturer       = $_.Manufacturer
                DriverProviderName = $_.DriverProviderName
                InfName            = $_.InfName
                DeviceID           = $_.DeviceID
                IsSigned           = [bool]$_.IsSigned
            }
        } | ConvertTo-Json -Compress -Depth 3
        """;

    public async Task<List<InstalledDriver>> GetInstalledDriversAsync(CancellationToken cancellationToken = default)
    {
        var result = await ProcessRunner.RunPowerShellAsync(Script, cancellationToken).ConfigureAwait(false);

        if (!result.Success)
        {
            LogService.Instance.Warn("Falha ao ler o inventário de drivers: " + result.Combined.Trim());
            return new List<InstalledDriver>();
        }

        var json = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<InstalledDriver>();
        }

        var list = new List<InstalledDriver>();

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                {
                    AddDriver(element, list);
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                AddDriver(root, list);
            }
        }
        catch (JsonException ex)
        {
            LogService.Instance.Warn("Inventário de drivers em formato inesperado: " + ex.Message);
            return list;
        }

        LogService.Instance.Info($"Inventário: {list.Count} driver(s) instalado(s) encontrado(s).");

        return list
            .OrderBy(d => d.DeviceClass, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddDriver(JsonElement element, List<InstalledDriver> list)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        list.Add(new InstalledDriver
        {
            DeviceName = ReadString(element, "DeviceName"),
            DeviceClass = ReadString(element, "DeviceClass"),
            DriverVersion = ReadString(element, "DriverVersion"),
            DriverDate = ReadString(element, "DriverDate"),
            Manufacturer = ReadString(element, "Manufacturer"),
            Provider = ReadString(element, "DriverProviderName"),
            InfName = ReadString(element, "InfName"),
            DeviceId = ReadString(element, "DeviceID"),
            IsSigned = ReadBool(element, "IsSigned")
        });
    }

    private static string ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static bool ReadBool(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var parsed) && parsed,
            _ => false
        };
    }
}
