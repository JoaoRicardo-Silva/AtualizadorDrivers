using System.Windows;
using System.Windows.Threading;
using AtualizadorDrivers.Services;

namespace AtualizadorDrivers;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogService.Instance.Error("Falha não tratada", ex);
            }
        };

        LogService.Instance.Info($"Atualizador de Drivers iniciado. Windows: {Environment.OSVersion.VersionString} | " +
                                 $"64 bits: {Environment.Is64BitOperatingSystem} | Admin: {ElevationHelper.IsAdministrator()}");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogService.Instance.Error("Erro inesperado na interface", e.Exception);
        MessageBox.Show(
            "Ocorreu um erro inesperado:\n\n" + e.Exception.Message +
            "\n\nO detalhe foi gravado no log em:\n" + LogService.Instance.LogFilePath,
            "Atualizador de Drivers",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
