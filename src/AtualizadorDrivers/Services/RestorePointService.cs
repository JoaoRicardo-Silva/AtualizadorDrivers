using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AtualizadorDrivers.Services;

public readonly record struct RestorePointResult(bool Success, string Message, long SequenceNumber);

/// <summary>
/// Cria ponto de restauração do Windows antes de instalar drivers.
/// Usa srclient.dll (SRSetRestorePointW) — a mesma API usada pelo Windows.
/// </summary>
public sealed class RestorePointService
{
    private const int BeginSystemChange = 100;
    private const int EndSystemChange = 101;
    private const int DeviceDriverInstall = 10;
    private const int MaxDesc = 256;

    private const string RestoreKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
    private const string FrequencyValue = "SystemRestorePointCreationFrequency";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RestorePointInfo
    {
        public int EventType;
        public int RestorePointType;
        public long SequenceNumber;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MaxDesc)]
        public string Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StateManagerStatus
    {
        public int Status;
        public long SequenceNumber;
    }

    [DllImport("srclient.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SRSetRestorePointW(ref RestorePointInfo restorePoint, out StateManagerStatus status);

    /// <summary>
    /// Cria o ponto de restauração. Retorna sucesso/falha com uma mensagem legível.
    /// </summary>
    public async Task<RestorePointResult> CreateAsync(string description, CancellationToken cancellationToken = default)
    {
        if (!ElevationHelper.IsAdministrator())
        {
            return new RestorePointResult(false, "É necessário executar como administrador para criar ponto de restauração.", 0);
        }

        await EnsureProtectionEnabledAsync(cancellationToken).ConfigureAwait(false);

        // O Windows limita a criação a 1 ponto a cada 24h por padrão.
        // Zeramos temporariamente essa frequência e restauramos o valor original depois.
        var (hadFrequency, originalFrequency) = ReadFrequency();
        try
        {
            if (hadFrequency || originalFrequency != 0)
            {
                WriteFrequency(0);
            }

            var result = CreatePoint(description);
            return result;
        }
        finally
        {
            if (hadFrequency)
            {
                WriteFrequency(originalFrequency);
            }
            else
            {
                DeleteFrequency();
            }
        }
    }

    private static RestorePointResult CreatePoint(string description)
    {
        var info = new RestorePointInfo
        {
            EventType = BeginSystemChange,
            RestorePointType = DeviceDriverInstall,
            SequenceNumber = 0,
            Description = Truncate(description)
        };

        if (!SRSetRestorePointW(ref info, out var status))
        {
            var error = Marshal.GetLastWin32Error();
            var message = error switch
            {
                1058 => "O Serviço de Configuração de Sistema (VSS/SR) está desativado.",
                5 => "Acesso negado ao criar o ponto de restauração.",
                unchecked((int)0x8007045A) => "Falha no serviço de restauração.",
                _ => $"Falha ao criar o ponto de restauração (código {error})."
            };
            return new RestorePointResult(false, message, 0);
        }

        var sequence = status.SequenceNumber;

        var end = new RestorePointInfo
        {
            EventType = EndSystemChange,
            RestorePointType = DeviceDriverInstall,
            SequenceNumber = sequence,
            Description = Truncate(description)
        };
        SRSetRestorePointW(ref end, out _);

        return new RestorePointResult(true, $"Ponto de restauração criado (sequência {sequence}).", sequence);
    }

    private static async Task EnsureProtectionEnabledAsync(CancellationToken cancellationToken)
    {
        try
        {
            var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            await ProcessRunner.RunPowerShellAsync(
                $"try {{ Enable-ComputerRestore -Drive '{drive.TrimEnd('\\')}\\' -ErrorAction Stop }} catch {{ }}",
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("Não foi possível habilitar a Proteção do Sistema: " + ex.Message);
        }
    }

    private static (bool HadValue, int Value) ReadFrequency()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(RestoreKeyPath);
            if (key?.GetValue(FrequencyValue) is int value)
            {
                return (true, value);
            }
        }
        catch
        {
            // sem acesso: segue o fluxo normal
        }

        return (false, 0);
    }

    private static void WriteFrequency(int value)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(RestoreKeyPath);
            key?.SetValue(FrequencyValue, value, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("Não foi possível ajustar a frequência de pontos de restauração: " + ex.Message);
        }
    }

    private static void DeleteFrequency()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(RestoreKeyPath, writable: true);
            key?.DeleteValue(FrequencyValue, throwOnMissingValue: false);
        }
        catch
        {
            // ignora
        }
    }

    private static string Truncate(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            text = "Atualizador de Drivers";
        }

        return text.Length >= MaxDesc ? text[..(MaxDesc - 1)] : text;
    }
}
