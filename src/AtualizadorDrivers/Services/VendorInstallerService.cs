using System.Diagnostics;
using System.IO;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services;

/// <summary>
/// Baixa e executa instaladores oficiais de fabricante (.exe) em modo silencioso.
///
/// Duas travas de segurança antes de executar qualquer binário baixado:
///  1. o host da URL precisa estar na lista de domínios oficiais;
///  2. a assinatura Authenticode do arquivo precisa ser válida.
/// </summary>
public sealed class VendorInstallerService
{
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "download.nvidia.com",
        "us.download.nvidia.com",
        "international.download.nvidia.com",
        "downloadmirror.intel.com",
        "drivers.amd.com",
        "www.amd.com"
    };

    private static readonly TimeSpan InstallTimeout = TimeSpan.FromMinutes(45);

    public string DownloadRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "AtualizadorDrivers",
        "Downloads");

    public static bool IsAllowedUrl(string url, out string reason)
    {
        reason = string.Empty;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            reason = "URL inválida.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            reason = "Apenas HTTPS é aceito para download de instaladores.";
            return false;
        }

        if (!AllowedHosts.Contains(uri.Host))
        {
            reason = $"Host não autorizado: {uri.Host}.";
            return false;
        }

        if (!uri.AbsolutePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            reason = "O arquivo não é um instalador .exe.";
            return false;
        }

        return true;
    }

    /// <summary>Baixa o instalador e devolve o caminho local.</summary>
    public async Task<string> DownloadAsync(
        DriverUpdate item,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAllowedUrl(item.DownloadUrl, out var reason))
        {
            throw new InvalidOperationException("Download recusado: " + reason);
        }

        Directory.CreateDirectory(DownloadRoot);

        var fileName = Path.GetFileName(new Uri(item.DownloadUrl).LocalPath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = $"driver-{item.Source}-{item.VersionText}.exe".Replace(' ', '-');
        }

        var destination = Path.Combine(DownloadRoot, fileName);

        LogService.Instance.Info($"Baixando instalador oficial: {item.DownloadUrl}");
        var bytes = await Http.DownloadFileAsync(
                item.DownloadUrl,
                destination,
                progress,
                cancellationToken,
                next => IsAllowedUrl(next, out _))
            .ConfigureAwait(false);

        LogService.Instance.Info($"Download concluído: {destination} ({bytes / 1024d / 1024d:0.#} MB)");
        return destination;
    }

    /// <summary>Verifica a assinatura Authenticode do arquivo baixado.</summary>
    public async Task<(bool Valid, string Detail, string Subject)> VerifySignatureAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        var escaped = filePath.Replace("'", "''");
        var script = $$"""
            $s = Get-AuthenticodeSignature -FilePath '{{escaped}}' -ErrorAction Stop
            [pscustomobject]@{
                Status = [string]$s.Status
                Subject = $(if ($s.SignerCertificate) { $s.SignerCertificate.Subject } else { '' })
            } | ConvertTo-Json -Compress
            """;

        var result = await ProcessRunner.RunPowerShellAsync(script, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            return (false, "Não foi possível verificar a assinatura: " + result.Combined.Trim(), string.Empty);
        }

        var json = result.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(json))
        {
            return (false, "Verificação de assinatura sem resposta.", string.Empty);
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var root = document.RootElement;
            var status = root.TryGetProperty("Status", out var s) ? s.GetString() ?? string.Empty : string.Empty;
            var subject = root.TryGetProperty("Subject", out var sub) ? sub.GetString() ?? string.Empty : string.Empty;

            var valid = string.Equals(status, "Valid", StringComparison.OrdinalIgnoreCase);
            var detail = valid
                ? $"Assinatura válida ({Shorten(subject)})."
                : $"Assinatura não válida (status {status}).";

            return (valid, detail, subject);
        }
        catch (Exception ex)
        {
            return (false, "Assinatura ilegível: " + ex.Message, string.Empty);
        }
    }

    /// <summary>Emissor esperado do instalador, conforme a fonte da atualização.</summary>
    public static string ExpectedPublisher(DriverSource source) => source switch
    {
        DriverSource.Nvidia => "NVIDIA",
        DriverSource.Amd => "Advanced Micro Devices",
        DriverSource.Intel or DriverSource.IntelWireless => "Intel",
        _ => string.Empty
    };

    /// <summary>Executa o instalador silencioso e interpreta o código de saída.</summary>
    public async Task<InstallOutcome> InstallAsync(
        DriverUpdate item,
        string installerPath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(installerPath))
        {
            return new InstallOutcome(false, false, "Instalador não encontrado no disco.");
        }

        var (valid, detail, subject) = await VerifySignatureAsync(installerPath, cancellationToken).ConfigureAwait(false);
        if (!valid)
        {
            LogService.Instance.Warn($"Instalador recusado: {detail} ({installerPath})");
            return new InstallOutcome(false, false,
                "Instalador recusado por falta de assinatura digital válida. " + detail);
        }

        var expected = ExpectedPublisher(item.Source);
        if (!string.IsNullOrEmpty(expected) &&
            !subject.Contains(expected, StringComparison.OrdinalIgnoreCase))
        {
            LogService.Instance.Warn(
                $"Instalador recusado: assinado por \"{Shorten(subject)}\", esperado {expected} ({installerPath})");
            return new InstallOutcome(false, false,
                $"Instalador recusado: assinado por \"{Shorten(subject)}\", mas a atualização é de {expected}.");
        }

        LogService.Instance.Info($"Assinatura do instalador: {detail}");

        var arguments = string.IsNullOrWhiteSpace(item.InstallerArguments)
            ? string.Empty
            : item.InstallerArguments;

        var startInfo = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? DownloadRoot
        };

        LogService.Instance.Info($"Executando instalador: \"{installerPath}\" {arguments}");

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return new InstallOutcome(false, false, "Não foi possível iniciar o instalador: " + ex.Message);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(InstallTimeout);

        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new InstallOutcome(false, false,
                $"O instalador excedeu {InstallTimeout.TotalMinutes:0} minutos e foi abandonado.");
        }

        var code = process.ExitCode;
        LogService.Instance.Info($"Instalador finalizado com código {code}.");

        return code switch
        {
            0 => new InstallOutcome(true, false, "Instalado com sucesso."),
            3010 => new InstallOutcome(true, true, "Instalado — reinício necessário."),
            1641 => new InstallOutcome(true, true, "Instalado — o instalador já solicitou reinício."),
            _ => new InstallOutcome(false, false, $"O instalador retornou o código {code}.")
        };
    }

    private static string Shorten(string subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return "sem titular";
        }

        var index = subject.IndexOf("CN=", StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return subject.Length > 80 ? subject[..80] + "…" : subject;
        }

        var rest = subject[index..];
        var comma = rest.IndexOf(',');
        var cn = comma > 0 ? rest[..comma] : rest;
        return cn.Length > 80 ? cn[..80] + "…" : cn;
    }
}
