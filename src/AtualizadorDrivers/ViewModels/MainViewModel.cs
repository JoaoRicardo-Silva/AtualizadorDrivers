using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Data;
using AtualizadorDrivers.Models;
using AtualizadorDrivers.Services;
using AtualizadorDrivers.Services.Providers;

namespace AtualizadorDrivers.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly WindowsUpdateService _windowsUpdate = new();
    private readonly RestorePointService _restorePoint = new();
    private readonly DriverBackupService _backup = new();
    private readonly DriverInventoryService _inventory = new();
    private readonly GpuDetectionService _gpuDetection = new();
    private readonly WirelessDetectionService _wirelessDetection = new();
    private readonly DriverInstallService _install;
    private readonly ProviderRegistry _providers;
    private readonly LogService _log = LogService.Instance;
    private readonly StringBuilder _logBuffer = new();
    private readonly object _logSync = new();

    private CancellationTokenSource? _cts;
    private bool _isBusy;
    private string _statusText = "Pronto. Clique em \"Verificar atualizações\" para começar.";
    private double _progressValue;
    private bool _createRestorePoint = true;
    private bool _backupDrivers = true;
    private bool _autoReboot;
    private bool _includeVendorProviders = true;
    private string _driverFilter = string.Empty;
    private string _sourceFilter = AllSources;
    private string _logText = string.Empty;
    private bool _rebootRequired;
    private int _selectedCount;
    private string _inventorySummary = "Ainda não carregado.";

    public const string AllSources = "Todas as fontes";

    /// <summary>Contagem regressiva antes do reinício automático (cancelável com "shutdown /a").</summary>
    public const int RebootDelaySeconds = 60;

    public MainViewModel()
    {
        Updates = new ObservableCollection<DriverUpdate>();
        InstalledDrivers = new ObservableCollection<InstalledDriver>();

        InstalledView = CollectionViewSource.GetDefaultView(InstalledDrivers);
        InstalledView.Filter = FilterInstalledDriver;

        UpdatesView = new ListCollectionView(Updates);
        UpdatesView.Filter = FilterUpdate;

        _install = new DriverInstallService(_windowsUpdate, new VendorInstallerService());
        _providers = new ProviderRegistry(
            new WindowsUpdateProvider(_windowsUpdate),
            new NvidiaProvider(_gpuDetection),
            new AmdProvider(_gpuDetection),
            new IntelProvider(_gpuDetection),
            new IntelWirelessProvider(_wirelessDetection));

        SourceOptions = new[]
        {
            AllSources,
            "Windows Update",
            "NVIDIA",
            "AMD",
            "Intel",
            "Intel Wi-Fi/Bluetooth"
        };

        Updates.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsUpdatesEmpty));
            OnPropertyChanged(nameof(UpdatesSummary));
            RaiseCommandStates();
        };

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        UpdateAllCommand = new AsyncRelayCommand(() => RunUpdatesAsync(selectAll: true), () => !IsBusy && Updates.Count > 0);
        UpdateSelectedCommand = new AsyncRelayCommand(() => RunUpdatesAsync(selectAll: false), () => !IsBusy && SelectedCount > 0);
        BackupCommand = new AsyncRelayCommand(BackupOnlyAsync, () => !IsBusy);
        RefreshInventoryCommand = new AsyncRelayCommand(RefreshInventoryAsync, () => !IsBusy);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder);

        _log.LineAdded += OnLogLineAdded;
        AppendLog("Pronto.");
    }

    public ObservableCollection<DriverUpdate> Updates { get; }

    public ObservableCollection<InstalledDriver> InstalledDrivers { get; }

    public ICollectionView InstalledView { get; }

    public ICollectionView UpdatesView { get; }

    public IReadOnlyList<string> SourceOptions { get; }

    public AsyncRelayCommand ScanCommand { get; }

    public AsyncRelayCommand UpdateAllCommand { get; }

    public AsyncRelayCommand UpdateSelectedCommand { get; }

    public AsyncRelayCommand BackupCommand { get; }

    public AsyncRelayCommand RefreshInventoryCommand { get; }

    public RelayCommand CancelCommand { get; }

    public RelayCommand OpenLogFolderCommand { get; }

    public RelayCommand OpenBackupFolderCommand { get; }

    public string MachineSummary => ElevationHelper.MachineSummary();

    public string LogFilePath => _log.LogFilePath;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public bool IsUpdatesEmpty => Updates.Count == 0;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set => SetProperty(ref _progressValue, value);
    }

    public bool CreateRestorePoint
    {
        get => _createRestorePoint;
        set => SetProperty(ref _createRestorePoint, value);
    }

    public bool BackupDrivers
    {
        get => _backupDrivers;
        set => SetProperty(ref _backupDrivers, value);
    }

    /// <summary>
    /// Reinicia o computador automaticamente quando alguma atualização instalada exigir
    /// reinício, em vez de perguntar ao final.
    /// </summary>
    public bool AutoReboot
    {
        get => _autoReboot;
        set => SetProperty(ref _autoReboot, value);
    }

    /// <summary>Consulta também os sites oficiais de NVIDIA, AMD e Intel.</summary>
    public bool IncludeVendorProviders
    {
        get => _includeVendorProviders;
        set => SetProperty(ref _includeVendorProviders, value);
    }

    public string SourceFilter
    {
        get => _sourceFilter;
        set
        {
            if (SetProperty(ref _sourceFilter, value))
            {
                UpdatesView.Refresh();
                OnPropertyChanged(nameof(UpdatesSummary));
            }
        }
    }

    public bool RebootRequired
    {
        get => _rebootRequired;
        private set => SetProperty(ref _rebootRequired, value);
    }

    public string DriverFilter
    {
        get => _driverFilter;
        set
        {
            if (SetProperty(ref _driverFilter, value))
            {
                InstalledView.Refresh();
                OnPropertyChanged(nameof(InventorySummary));
            }
        }
    }

    public string LogText
    {
        get => _logText;
        private set => SetProperty(ref _logText, value);
    }

    public int SelectedCount
    {
        get => _selectedCount;
        private set
        {
            if (SetProperty(ref _selectedCount, value))
            {
                OnPropertyChanged(nameof(UpdatesSummary));
                RaiseCommandStates();
            }
        }
    }

    public string UpdatesSummary
    {
        get
        {
            if (Updates.Count == 0)
            {
                return "Nenhuma atualização listada";
            }

            var bySource = Updates
                .GroupBy(u => u.SourceText)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => $"{g.Key}: {g.Count()}");

            return $"{Updates.Count} atualização(ões) · {SelectedCount} selecionada(s) · " +
                   string.Join(" · ", bySource);
        }
    }

    public string InventorySummary
    {
        get
        {
            var visible = InstalledView.Cast<object>().Count();
            return InstalledDrivers.Count == 0
                ? _inventorySummary
                : $"{visible} de {InstalledDrivers.Count} driver(s) instalado(s)";
        }
    }

    // ---------------------------------------------------------------- varredura

    private async Task ScanAsync()
    {
        IsBusy = true;
        RebootRequired = false;
        ProgressValue = 0;
        StatusText = IncludeVendorProviders
            ? "Consultando Windows Update, NVIDIA, AMD, Intel e Intel Wi-Fi/Bluetooth..."
            : "Consultando o Windows Update por drivers...";
        _log.Info($"Iniciando varredura de drivers (fabricantes: {(IncludeVendorProviders ? "sim" : "não")}).");

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        try
        {
            var aggregated = await _providers.SearchAsync(IncludeVendorProviders, token).ConfigureAwait(true);

            foreach (var item in Updates)
            {
                item.PropertyChanged -= OnUpdatePropertyChanged;
                item.ReleaseComUpdate();
            }

            Updates.Clear();
            foreach (var item in aggregated.Updates)
            {
                item.PropertyChanged += OnUpdatePropertyChanged;
                Updates.Add(item);
            }

            UpdatesView.Refresh();
            RecalculateSelection();
            ProgressValue = 100;

            foreach (var warning in aggregated.Warnings)
            {
                _log.Warn(warning);
            }

            StatusText = aggregated.Updates.Count == 0
                ? "Nenhuma atualização de driver disponível nas fontes consultadas."
                : $"{aggregated.Updates.Count} atualização(ões) encontrada(s) em " +
                  $"{aggregated.QueriedSources.Count} fonte(s).";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Varredura cancelada.";
            _log.Warn("Varredura cancelada pelo usuário.");
        }
        catch (Exception ex)
        {
            StatusText = "Falha ao consultar as fontes de drivers.";
            _log.Error("Falha na varredura de drivers", ex);
            MessageBox.Show(
                "Não foi possível concluir a varredura de drivers.\n\n" + ex.Message +
                "\n\nVerifique se o serviço \"Windows Update\" está em execução e se há internet.",
                "Atualizador de Drivers", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    // ---------------------------------------------------------------- atualização

    private async Task RunUpdatesAsync(bool selectAll)
    {
        var targets = Updates
            .Where(u => u.State is UpdateState.Pending or UpdateState.Failed)
            .Where(u => selectAll || u.IsSelected)
            .ToList();

        if (targets.Count == 0)
        {
            StatusText = "Nenhum driver selecionado para atualizar.";
            return;
        }

        IsBusy = true;
        RebootRequired = false;
        ProgressValue = 0;
        _install.ResetDownloads();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        foreach (var item in Updates)
        {
            item.CanSelect = false;
        }

        try
        {
            // 1) Ponto de restauração
            if (CreateRestorePoint)
            {
                StatusText = "Criando ponto de restauração do Windows...";
                _log.Info("Criando ponto de restauração antes de instalar drivers.");
                var restore = await _restorePoint.CreateAsync(
                    $"Atualizador de Drivers — antes de {targets.Count} atualização(ões)", token).ConfigureAwait(true);

                if (restore.Success)
                {
                    _log.Info(restore.Message);
                }
                else
                {
                    _log.Warn("Ponto de restauração não criado: " + restore.Message);
                    var proceed = MessageBox.Show(
                        "Não foi possível criar o ponto de restauração:\n\n" + restore.Message +
                        "\n\nDeseja continuar mesmo assim?",
                        "Atualizador de Drivers", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (proceed != MessageBoxResult.Yes)
                    {
                        StatusText = "Atualização cancelada pelo usuário.";
                        _log.Warn("Usuário cancelou após falha no ponto de restauração.");
                        return;
                    }
                }
            }
            else
            {
                _log.Warn("Ponto de restauração desmarcado pelo usuário — seguindo sem backup do sistema.");
            }

            ProgressValue = 5;

            // 2) Backup dos drivers atuais
            if (BackupDrivers)
            {
                StatusText = "Exportando backup dos drivers atuais...";
                var backup = await _backup.ExportAllAsync(token).ConfigureAwait(true);
                if (backup.Success)
                {
                    _log.Info(backup.Message);
                }
                else
                {
                    _log.Warn("Backup de drivers não concluído: " + backup.Message);
                }
            }

            ProgressValue = 10;

            // 3) Download + instalação, um por vez
            var total = targets.Count;
            var done = 0;
            var failures = 0;
            var skipped = 0;

            foreach (var item in targets)
            {
                token.ThrowIfCancellationRequested();

                if (item.IsManualOnly)
                {
                    item.State = UpdateState.Skipped;
                    item.StatusText = "Requer download manual";
                    item.Progress = 100;
                    skipped++;
                    _log.Warn($"Sem download automático para \"{item.Title}\". Link oficial: {item.DownloadUrl}");
                    done++;
                    ProgressValue = 10 + (90d * done / total);
                    continue;
                }

                item.State = UpdateState.Downloading;
                item.StatusText = "Baixando...";
                item.Progress = 0;
                StatusText = $"Baixando {done + 1}/{total}: {item.Title}";
                _log.Info($"Baixando: {item.Title}");

                try
                {
                    var downloadProgress = new Progress<double>(p => item.Progress = p * 0.5);
                    await _install.DownloadAsync(item, downloadProgress, token).ConfigureAwait(true);
                    item.State = UpdateState.Downloaded;
                    item.StatusText = "Baixado";
                    item.Progress = 50;
                }
                catch (OperationCanceledException)
                {
                    item.State = UpdateState.Pending;
                    item.StatusText = "Cancelado";
                    throw;
                }
                catch (Exception ex)
                {
                    item.State = UpdateState.Failed;
                    item.StatusText = "Falha no download";
                    item.ErrorMessage = ex.Message;
                    failures++;
                    _log.Error($"Falha no download de \"{item.Title}\"", ex);
                    done++;
                    ProgressValue = 10 + (90d * done / total);
                    continue;
                }

                item.State = UpdateState.Installing;
                item.StatusText = "Instalando...";
                item.Progress = 75;
                StatusText = $"Instalando {done + 1}/{total}: {item.Title}";
                _log.Info($"Instalando: {item.Title}");

                try
                {
                    var outcome = await _install.InstallAsync(item, token).ConfigureAwait(true);
                    if (outcome.Success)
                    {
                        item.State = outcome.RebootRequired ? UpdateState.RebootPending : UpdateState.Installed;
                        item.StatusText = outcome.Message;
                        item.Progress = 100;
                        RebootRequired |= outcome.RebootRequired;
                        _log.Info($"OK: {item.Title} — {outcome.Message}");
                    }
                    else
                    {
                        item.State = UpdateState.Failed;
                        item.StatusText = "Falha na instalação";
                        item.ErrorMessage = outcome.Message;
                        failures++;
                        _log.Error($"Falha ao instalar \"{item.Title}\": {outcome.Message}");
                    }
                }
                catch (OperationCanceledException)
                {
                    item.State = UpdateState.Pending;
                    item.StatusText = "Cancelado";
                    throw;
                }
                catch (Exception ex)
                {
                    item.State = UpdateState.Failed;
                    item.StatusText = "Falha na instalação";
                    item.ErrorMessage = ex.Message;
                    failures++;
                    _log.Error($"Falha ao instalar \"{item.Title}\"", ex);
                }

                done++;
                ProgressValue = 10 + (90d * done / total);
            }

            ProgressValue = 100;
            var ok = total - failures - skipped;
            StatusText = failures == 0
                ? $"Concluído: {ok} driver(s) atualizado(s)." +
                  (skipped > 0 ? $" {skipped} exigem download manual." : string.Empty) +
                  (RebootRequired
                      ? (AutoReboot ? " O computador será reiniciado." : " Reinicie o computador.")
                      : string.Empty)
                : $"Concluído com falhas: {ok} sucesso(s), {failures} falha(s), {skipped} manual(is).";
            _log.Info(StatusText);

            if (RebootRequired)
            {
                if (AutoReboot)
                {
                    _log.Info($"Reiniciando o computador automaticamente em {RebootDelaySeconds} segundos " +
                              "(opção \"Reiniciar automaticamente\" marcada). Para cancelar: shutdown /a");
                    StatusText = $"Reiniciando o computador em {RebootDelaySeconds} segundos...";
                    using var rebootProcess = Process.Start(new ProcessStartInfo("shutdown",
                        $"/r /t {RebootDelaySeconds} /c \"Reinício automático solicitado pelo Atualizador de Drivers\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
                else
                {
                    var answer = MessageBox.Show(
                        "Algumas atualizações exigem reiniciar o computador para concluir.\n\nDeseja reiniciar agora?",
                        "Atualizador de Drivers", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (answer == MessageBoxResult.Yes)
                    {
                        _log.Info("Reiniciando o computador a pedido do usuário.");
                        using var rebootProcess = Process.Start(new ProcessStartInfo("shutdown", "/r /t 15 /c \"Reinício solicitado pelo Atualizador de Drivers\"")
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Atualização cancelada.";
            _log.Warn("Atualização cancelada pelo usuário.");
        }
        catch (Exception ex)
        {
            StatusText = "Falha durante a atualização.";
            _log.Error("Falha durante a atualização de drivers", ex);
            MessageBox.Show("Ocorreu uma falha durante a atualização:\n\n" + ex.Message,
                "Atualizador de Drivers", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            foreach (var item in Updates)
            {
                item.CanSelect = true;
            }

            _cts?.Dispose();
            _cts = null;
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    public void Cancel()
    {
        _cts?.Cancel();
        StatusText = "Cancelando... (a etapa atual será concluída antes de parar)";
        _log.Warn("Cancelamento solicitado.");
    }

    // ---------------------------------------------------------------- backup / inventário

    private async Task BackupOnlyAsync()
    {
        IsBusy = true;
        StatusText = "Exportando backup dos drivers atuais...";
        try
        {
            var backup = await _backup.ExportAllAsync().ConfigureAwait(true);
            StatusText = backup.Success ? backup.Message : "Falha no backup: " + backup.Message;
            if (backup.Success)
            {
                _log.Info(backup.Message);
            }
            else
            {
                _log.Warn(backup.Message);
            }
        }
        catch (Exception ex)
        {
            StatusText = "Falha no backup dos drivers.";
            _log.Error("Falha no backup de drivers", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshInventoryAsync()
    {
        IsBusy = true;
        StatusText = "Lendo os drivers instalados no computador...";
        try
        {
            var drivers = await _inventory.GetInstalledDriversAsync().ConfigureAwait(true);
            InstalledDrivers.Clear();
            foreach (var driver in drivers)
            {
                InstalledDrivers.Add(driver);
            }

            _inventorySummary = drivers.Count == 0
                ? "Nenhum driver retornado pelo WMI."
                : $"{drivers.Count} driver(s) instalado(s)";
            OnPropertyChanged(nameof(InventorySummary));
            StatusText = _inventorySummary;
        }
        catch (Exception ex)
        {
            StatusText = "Falha ao ler os drivers instalados.";
            _log.Error("Falha no inventário de drivers", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---------------------------------------------------------------- utilidades

    private bool FilterUpdate(object item)
    {
        if (item is not DriverUpdate update)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(SourceFilter) || SourceFilter == AllSources)
        {
            return true;
        }

        return string.Equals(update.SourceText, SourceFilter, StringComparison.OrdinalIgnoreCase);
    }

    private bool FilterInstalledDriver(object item)
    {
        if (item is not InstalledDriver driver)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(DriverFilter))
        {
            return true;
        }

        return driver.SearchBlob.Contains(DriverFilter.Trim().ToLowerInvariant(), StringComparison.Ordinal);
    }

    private void OnUpdatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DriverUpdate.IsSelected))
        {
            RecalculateSelection();
        }
    }

    private void RecalculateSelection()
    {
        SelectedCount = Updates.Count(u => u.IsSelected && u.State is UpdateState.Pending or UpdateState.Failed);
        OnPropertyChanged(nameof(UpdatesSummary));
    }

    private void RaiseCommandStates()
    {
        ScanCommand.RaiseCanExecuteChanged();
        UpdateAllCommand.RaiseCanExecuteChanged();
        UpdateSelectedCommand.RaiseCanExecuteChanged();
        BackupCommand.RaiseCanExecuteChanged();
        RefreshInventoryCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
    }

    private void OnLogLineAdded(object? sender, string line)
    {
        AppendLog(line);
    }

    private void AppendLog(string line)
    {
        lock (_logSync)
        {
            _logBuffer.AppendLine(line);
            if (_logBuffer.Length > 200_000)
            {
                var cut = _logBuffer.ToString().IndexOf('\n', 100_000);
                _logBuffer.Remove(0, cut >= 0 ? cut + 1 : 100_000);
            }

            var text = _logBuffer.ToString();
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                LogText = text;
            }
            else
            {
                dispatcher.BeginInvoke(new Action(() => LogText = text));
            }
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            var folder = Path.GetDirectoryName(_log.LogFilePath);
            if (!string.IsNullOrEmpty(folder))
            {
                var startInfo = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                startInfo.ArgumentList.Add(folder);
                using var explorer = Process.Start(startInfo);
            }
        }
        catch (Exception ex)
        {
            _log.Warn("Não foi possível abrir a pasta de logs: " + ex.Message);
        }
    }

    private void OpenBackupFolder()
    {
        try
        {
            var folder = _backup.BackupRoot;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn("Não foi possível abrir a pasta de backups: " + ex.Message);
        }
    }
}
