using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using AtualizadorDrivers.Models;

namespace AtualizadorDrivers.Converters;

/// <summary>Cor do texto de status conforme o estado da atualização.</summary>
public sealed class StateToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Pending = Freeze("#8FA0BC");
    private static readonly SolidColorBrush Running = Freeze("#2F81F7");
    private static readonly SolidColorBrush Done = Freeze("#2ECC71");
    private static readonly SolidColorBrush Failed = Freeze("#EF5350");
    private static readonly SolidColorBrush Warning = Freeze("#F5A623");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is UpdateState state
            ? state switch
            {
                UpdateState.Installed => Done,
                UpdateState.Failed => Failed,
                UpdateState.RebootPending => Warning,
                UpdateState.Downloading or UpdateState.Installing or UpdateState.Downloaded => Running,
                UpdateState.Skipped => Pending,
                _ => Pending
            }
            : Pending;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Freeze(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
