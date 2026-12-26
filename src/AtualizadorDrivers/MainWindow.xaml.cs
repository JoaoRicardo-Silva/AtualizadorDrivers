using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AtualizadorDrivers.ViewModels;

namespace AtualizadorDrivers;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.LogText))
        {
            LogBox.ScrollToEnd();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsBusy)
        {
            var answer = MessageBox.Show(
                "Uma operação está em andamento. Fechar agora pode interromper a instalação de um driver.\n\nDeseja fechar mesmo assim?",
                "Atualizador de Drivers", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _viewModel.Cancel();
        }

        base.OnClosing(e);
    }
}
