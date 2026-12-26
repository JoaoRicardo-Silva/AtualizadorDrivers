using System.Text.Json;

namespace AtualizadorDrivers.Services;

/// <summary>Placa de vídeo detectada no computador.</summary>
public sealed record GpuInfo(string Name, string DriverVersion, string PnpDeviceId, DriverVendor Vendor)
{
    public override string ToString() => $"{Name} ({Vendor}) {DriverVersion}";
}

public enum DriverVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel
}

/// <summary>
/// Detecta as placas de vídeo via WMI (Win32_VideoController) e identifica o
/// fabricante pelo Vendor ID do PCI: 10DE = NVIDIA, 1002/1022 = AMD, 8086 = Intel.
/// </summary>
public class GpuDetectionService
{
    private const string Script = """
        Get-CimInstance -ClassName Win32_VideoController -ErrorAction Stop | ForEach-Object {
            [pscustomobject]@{
                Name          = $_.Name
                DriverVersion = $_.DriverVersion
                PNPDeviceID   = $_.PNPDeviceID
            }
        } | ConvertTo-Json -Compress -Depth 3
        """;

    public virtual async Task<List<GpuInfo>> GetGpusAsync(CancellationToken cancellationToken = default)
    {
        var result = await ProcessRunner.RunPowerShellAsync(Script, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            LogService.Instance.Warn("Falha ao detectar placas de vídeo: " + result.Combined.Trim());
            return new List<GpuInfo>();
        }

        var json = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<GpuInfo>();
        }

        var list = new List<GpuInfo>();

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                {
                    AddGpu(element, list);
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                AddGpu(root, list);
            }
        }
        catch (JsonException ex)
        {
            LogService.Instance.Warn("Lista de placas de vídeo em formato inesperado: " + ex.Message);
        }

        return list;
    }

    private static void AddGpu(JsonElement element, List<GpuInfo> list)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var name = Read(element, "Name");
        var version = Read(element, "DriverVersion");
        var pnp = Read(element, "PNPDeviceID");

        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        list.Add(new GpuInfo(name, version, pnp, DetectVendor(name, pnp)));
    }

    public static DriverVendor DetectVendor(string name, string pnpDeviceId)
    {
        var id = pnpDeviceId.ToUpperInvariant();
        if (id.Contains("VEN_10DE", StringComparison.Ordinal))
        {
            return DriverVendor.Nvidia;
        }

        if (id.Contains("VEN_1002", StringComparison.Ordinal) || id.Contains("VEN_1022", StringComparison.Ordinal))
        {
            return DriverVendor.Amd;
        }

        if (id.Contains("VEN_8086", StringComparison.Ordinal))
        {
            return DriverVendor.Intel;
        }

        var upper = name.ToUpperInvariant();
        if (upper.Contains("NVIDIA", StringComparison.Ordinal))
        {
            return DriverVendor.Nvidia;
        }

        if (upper.Contains("RADEON", StringComparison.Ordinal) || upper.Contains("AMD", StringComparison.Ordinal))
        {
            return DriverVendor.Amd;
        }

        if (upper.Contains("INTEL", StringComparison.Ordinal))
        {
            return DriverVendor.Intel;
        }

        return DriverVendor.Unknown;
    }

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
