using System.Text.Json;

namespace AtualizadorDrivers.Services;

/// <summary>Tipo de adaptador sem fio.</summary>
public enum WirelessKind
{
    Wifi,
    Bluetooth
}

/// <summary>Adaptador Wi-Fi ou Bluetooth detectado no computador.</summary>
public sealed record WirelessAdapterInfo(string Name, string DriverVersion, string DeviceId, WirelessKind Kind)
{
    public override string ToString() => $"{Name} ({Kind}) {DriverVersion}";
}

/// <summary>
/// Detecta adaptadores Wi-Fi e Bluetooth via WMI (Win32_PnPSignedDriver) e mantém
/// apenas os da Intel, identificados pelo Vendor ID 8086 (PCI) ou 8087 (USB).
/// </summary>
public class WirelessDetectionService
{
    private const string Script = """
        Get-CimInstance -ClassName Win32_PnPSignedDriver -ErrorAction Stop |
            Where-Object { $_.DeviceClass -eq 'Net' -or $_.DeviceClass -eq 'Bluetooth' } |
            ForEach-Object {
                [pscustomobject]@{
                    Name          = $_.DeviceName
                    DeviceClass   = $_.DeviceClass
                    DriverVersion = $_.DriverVersion
                    DeviceID      = $_.DeviceID
                }
            } | ConvertTo-Json -Compress -Depth 3
        """;

    public virtual async Task<List<WirelessAdapterInfo>> GetAdaptersAsync(CancellationToken cancellationToken = default)
    {
        var result = await ProcessRunner.RunPowerShellAsync(Script, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            LogService.Instance.Warn("Falha ao detectar adaptadores Wi-Fi/Bluetooth: " + result.Combined.Trim());
            return new List<WirelessAdapterInfo>();
        }

        var json = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<WirelessAdapterInfo>();
        }

        var list = new List<WirelessAdapterInfo>();

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                {
                    AddAdapter(element, list);
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                AddAdapter(root, list);
            }
        }
        catch (JsonException ex)
        {
            LogService.Instance.Warn("Lista de adaptadores sem fio em formato inesperado: " + ex.Message);
        }

        return list;
    }

    private static void AddAdapter(JsonElement element, List<WirelessAdapterInfo> list)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var name = Read(element, "Name");
        var deviceClass = Read(element, "DeviceClass");
        var version = Read(element, "DriverVersion");
        var deviceId = Read(element, "DeviceID");

        if (string.IsNullOrWhiteSpace(name) || !IsIntelWireless(name, deviceId))
        {
            return;
        }

        var kind = IsBluetooth(name, deviceClass) ? WirelessKind.Bluetooth : WirelessKind.Wifi;
        list.Add(new WirelessAdapterInfo(name, version, deviceId, kind));
    }

    /// <summary>Intel Wi-Fi usa Vendor ID PCI 8086; o Bluetooth integrado usa USB VID 8087.</summary>
    public static bool IsIntelWireless(string name, string deviceId)
    {
        var id = deviceId.ToUpperInvariant();
        if (id.Contains("VEN_8086", StringComparison.Ordinal) || id.Contains("VID_8087", StringComparison.Ordinal))
        {
            return true;
        }

        var upper = name.ToUpperInvariant();
        return upper.Contains("INTEL", StringComparison.Ordinal) &&
               (upper.Contains("WIRELESS", StringComparison.Ordinal) ||
                upper.Contains("WI-FI", StringComparison.Ordinal) ||
                upper.Contains("WIFI", StringComparison.Ordinal) ||
                upper.Contains("BLUETOOTH", StringComparison.Ordinal));
    }

    private static bool IsBluetooth(string name, string deviceClass)
        => string.Equals(deviceClass, "Bluetooth", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("BLUETOOTH", StringComparison.OrdinalIgnoreCase);

    private static string Read(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.ToString(),
            _ => string.Empty
        };
    }
}
