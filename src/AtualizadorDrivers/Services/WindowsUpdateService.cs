using System.Runtime.InteropServices;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Services;

public readonly record struct InstallOutcome(bool Success, bool RebootRequired, string Message);

/// <summary>
/// Fonte de drivers: Windows Update / Microsoft Update (catálogo oficial da Microsoft,
/// drivers assinados). Usa a API COM do Windows Update Agent (WUAPI), a mesma que o
/// Windows usa em "Configurações &gt; Windows Update".
/// </summary>
public sealed class WindowsUpdateService
{
    /// <summary>GUID do serviço Microsoft Update (inclui drivers de fabricantes publicados na Microsoft).</summary>
    private const string MicrosoftUpdateServiceId = "7971f918-a847-4430-9279-4a52d1efe18d";

    private const int SsOthers = 3;
    private const int ScopeMachineOnly = 1;

    private const int ResultSucceeded = 2;
    private const int ResultSucceededWithErrors = 3;

    /// <summary>Consulta os drivers disponíveis para este computador.</summary>
    public Task<List<DriverUpdate>> SearchDriverUpdatesAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => SearchDriverUpdates(cancellationToken), cancellationToken);

    private static List<DriverUpdate> SearchDriverUpdates(CancellationToken cancellationToken)
    {
        var log = LogService.Instance;
        const string query = "IsInstalled=0 and IsHidden=0 and Type='Driver'";

        dynamic session = CreateComObject("Microsoft.Update.Session");
        dynamic? result = null;
        var usedMicrosoftUpdate = false;

        try
        {
            try
            {
                result = Search(session, query, useMicrosoftUpdate: true);
                usedMicrosoftUpdate = true;
                log.Info("Consulta de drivers feita no Microsoft Update.");
            }
            catch (Exception ex)
            {
                log.Warn("Microsoft Update indisponível (" + ex.Message + "). Usando o Windows Update padrão.");
                result = Search(session, query, useMicrosoftUpdate: false);
                log.Info("Consulta de drivers feita no Windows Update padrão.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            var list = new List<DriverUpdate>();
            dynamic updates = result.Updates;

            try
            {
                var count = (int)updates.Count;

                for (var i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    dynamic update = updates.Item(i);
                    var item = MapUpdate(update);
                    if (item is not null)
                    {
                        list.Add(item);
                    }
                    else
                    {
                        ReleaseComObject((object)update);
                    }
                }
            }
            finally
            {
                ReleaseComObject((object)updates);
            }

            log.Info($"Varredura concluída: {list.Count} driver(s) com atualização disponível " +
                     $"(fonte: {(usedMicrosoftUpdate ? "Microsoft Update" : "Windows Update")}).");

            return list.OrderBy(x => x.DriverClass, StringComparer.OrdinalIgnoreCase)
                       .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                       .ToList();
        }
        finally
        {
            ReleaseComObject((object?)result);
            ReleaseComObject((object)session);
        }
    }

    /// <summary>
    /// Executa a busca em um searcher novo. O ServiceID só pode ser definido junto com
    /// ServerSelection = ssOthers; por isso o fallback usa outra instância em vez de
    /// limpar a propriedade (limpar gera 0x800706A9 - UUID inválido).
    /// </summary>
    private static dynamic Search(dynamic session, string query, bool useMicrosoftUpdate)
    {
        dynamic searcher = session.CreateUpdateSearcher();

        try
        {
            searcher.SearchScope = ScopeMachineOnly;
            searcher.Online = true;

            if (useMicrosoftUpdate)
            {
                searcher.ServerSelection = SsOthers;
                searcher.ServiceID = MicrosoftUpdateServiceId;
            }

            return searcher.Search(query);
        }
        finally
        {
            ReleaseComObject((object)searcher);
        }
    }

    private static DriverUpdate? MapUpdate(dynamic update)
    {
        try
        {
            var title = SafeString(() => update.Title);
            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            var rebootBehavior = 0;
            try
            {
                rebootBehavior = (int)update.InstallationBehavior.RebootBehavior;
            }
            catch
            {
                // alguns updates não expõem InstallationBehavior
            }

            DateTime? driverDate = null;
            try
            {
                var raw = update.DriverVerDate;
                if (raw is DateTime dt && dt.Year > 1900)
                {
                    driverDate = dt;
                }
            }
            catch
            {
                // update sem data de driver
            }

            return new DriverUpdate
            {
                Id = SafeString(() => update.Identity.UpdateID),
                Title = title,
                Description = SafeString(() => update.Description),
                DriverClass = SafeString(() => update.DriverClass),
                Manufacturer = SafeString(() => update.DriverManufacturer),
                Provider = SafeString(() => update.DriverProvider),
                Model = SafeString(() => update.DriverModel),
                HardwareId = SafeString(() => update.DriverHardwareID),
                DriverDate = driverDate,
                MaxDownloadSize = SafeLong(() => update.MaxDownloadSize),
                KbArticleIds = SafeKbIds(update),
                EulaAccepted = SafeBool(() => update.EulaAccepted),
                RebootBehavior = rebootBehavior,
                ComUpdate = update
            };
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("Ignorando um update que não pôde ser lido: " + ex.Message);
            return null;
        }
    }

    /// <summary>Baixa um driver específico.</summary>
    public Task DownloadAsync(DriverUpdate item, CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            if (item.ComUpdate is null)
            {
                throw new InvalidOperationException("Objeto de atualização indisponível para download.");
            }

            dynamic session = CreateComObject("Microsoft.Update.Session");
            dynamic? collection = null;
            dynamic? downloader = null;
            dynamic? result = null;

            try
            {
                collection = CreateComObject("Microsoft.Update.UpdateColl");
                collection.Add(item.ComUpdate);

                downloader = session.CreateUpdateDownloader();
                downloader.Updates = collection;

                result = downloader.Download();
                var code = (int)result.ResultCode;
                var hresult = (int)result.HResult;

                if (code is not (ResultSucceeded or ResultSucceededWithErrors))
                {
                    throw new InvalidOperationException(
                        $"Falha no download (código {code}, HRESULT 0x{hresult:X8}).");
                }

                cancellationToken.ThrowIfCancellationRequested();
            }
            finally
            {
                ReleaseComObject((object?)result);
                ReleaseComObject((object?)downloader);
                ReleaseComObject((object?)collection);
                ReleaseComObject((object)session);
            }
        }, cancellationToken);

    /// <summary>Instala um driver já baixado.</summary>
    public Task<InstallOutcome> InstallAsync(DriverUpdate item, CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            if (item.ComUpdate is null)
            {
                return new InstallOutcome(false, false, "Objeto de atualização indisponível para instalação.");
            }

            dynamic update = item.ComUpdate;

            try
            {
                if (!(bool)update.EulaAccepted)
                {
                    update.AcceptEula();
                }
            }
            catch
            {
                // alguns drivers não têm EULA
            }

            dynamic session = CreateComObject("Microsoft.Update.Session");
            dynamic? collection = null;
            dynamic? installer = null;
            dynamic? result = null;

            try
            {
                collection = CreateComObject("Microsoft.Update.UpdateColl");
                collection.Add(update);

                installer = session.CreateUpdateInstaller();
                installer.Updates = collection;
                installer.ForceQuiet = true;
                installer.IsForced = false;

                result = installer.Install();
                var code = (int)result.ResultCode;
                var reboot = (bool)result.RebootRequired;

                var hresult = 0;
                try
                {
                    dynamic updateResult = result.GetUpdateResult(0);
                    try
                    {
                        hresult = (int)updateResult.HResult;
                    }
                    finally
                    {
                        ReleaseComObject((object)updateResult);
                    }
                }
                catch
                {
                    // resultado por update nem sempre disponível
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (code is ResultSucceeded or ResultSucceededWithErrors)
                {
                    var message = reboot ? "Instalado — reinício necessário." : "Instalado com sucesso.";
                    return new InstallOutcome(true, reboot, message);
                }

                return new InstallOutcome(false, reboot,
                    $"Falha na instalação (código {code}, HRESULT 0x{hresult:X8}).");
            }
            finally
            {
                ReleaseComObject((object?)result);
                ReleaseComObject((object?)installer);
                ReleaseComObject((object?)collection);
                ReleaseComObject((object)session);
            }
        }, cancellationToken);

    private static dynamic CreateComObject(string progId)
    {
        var type = Type.GetTypeFromProgID(progId, throwOnError: false)
                   ?? throw new InvalidOperationException(
                       $"Componente do Windows não encontrado: {progId}. " +
                       "O serviço Windows Update pode estar desativado nesta máquina.");
        return Activator.CreateInstance(type)
               ?? throw new InvalidOperationException($"Não foi possível criar o componente {progId}.");
    }

    /// <summary>
    /// Libera uma referência RCW do COM. O WUAPI não libera sozinho, e sem isso os objetos
    /// ficam vivos até o GC passar (o que mantém o serviço Windows Update preso ao processo).
    /// </summary>
    private static void ReleaseComObject(object? comObject)
    {
        if (comObject is null || !Marshal.IsComObject(comObject))
        {
            return;
        }

        try
        {
            Marshal.FinalReleaseComObject(comObject);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn("Falha ao liberar um objeto COM do Windows Update: " + ex.Message);
        }
    }

    private static string SafeString(Func<object?> getter)
    {
        try
        {
            var value = getter();
            return value is null ? string.Empty : Convert.ToString(value) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static long SafeLong(Func<object?> getter)
    {
        try
        {
            var value = getter();
            return value is null ? 0 : Convert.ToInt64(value);
        }
        catch
        {
            return 0;
        }
    }

    private static bool SafeBool(Func<object?> getter)
    {
        try
        {
            var value = getter();
            return value is not null && Convert.ToBoolean(value);
        }
        catch
        {
            return false;
        }
    }

    private static string SafeKbIds(dynamic update)
    {
        try
        {
            dynamic ids = update.KBArticleIDs;
            var count = (int)ids.Count;
            var parts = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                parts.Add("KB" + ids.Item(i));
            }

            return string.Join(", ", parts);
        }
        catch
        {
            return string.Empty;
        }
    }
}
