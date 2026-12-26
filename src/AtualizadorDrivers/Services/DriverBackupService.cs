using System.IO;

namespace AtualizadorDrivers.Services;

public readonly record struct BackupResult(bool Success, string Folder, string Message, int DriverCount);

/// <summary>
/// Exporta os drivers de terceiros instalados hoje (pnputil /export-driver),
/// criando uma cópia de segurança antes de qualquer atualização.
/// </summary>
public sealed class DriverBackupService
{
    public string BackupRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "AtualizadorDrivers",
        "Backups");

    public async Task<BackupResult> ExportAllAsync(CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(BackupRoot, $"drivers-{DateTime.Now:yyyyMMdd-HHmmss}");

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            return new BackupResult(false, folder, "Não foi possível criar a pasta de backup: " + ex.Message, 0);
        }

        var result = await ProcessRunner.RunAsync(
            "pnputil.exe",
            new[] { "/export-driver", "*", folder },
            outputEncoding: null,
            cancellationToken).ConfigureAwait(false);

        var count = Directory.Exists(folder)
            ? Directory.GetDirectories(folder).Length
            : 0;

        if (!result.Success && count == 0)
        {
            var detail = result.Combined.Trim();
            return new BackupResult(false, folder,
                "Falha ao exportar drivers: " + (string.IsNullOrWhiteSpace(detail) ? $"código {result.ExitCode}" : detail), 0);
        }

        LogService.Instance.Info($"Backup de drivers exportado para {folder} ({count} pacote(s)).");
        return new BackupResult(true, folder, $"{count} pacote(s) de driver exportado(s) para {folder}", count);
    }
}
