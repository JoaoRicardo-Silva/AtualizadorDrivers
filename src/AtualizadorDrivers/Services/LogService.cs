using System.IO;
using System.Text;

namespace AtualizadorDrivers.Services;

/// <summary>
/// Log em memória (para a interface) e em arquivo, em
/// %ProgramData%\AtualizadorDrivers\logs\.
/// </summary>
public sealed class LogService
{
    private static readonly Lazy<LogService> LazyInstance = new(() => new LogService());
    private readonly object _sync = new();

    private LogService()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AtualizadorDrivers",
            "logs");
        Directory.CreateDirectory(folder);
        LogFilePath = Path.Combine(folder, $"atualizador-{DateTime.Now:yyyyMMdd}.log");
    }

    public static LogService Instance => LazyInstance.Value;

    public string LogFilePath { get; }

    public event EventHandler<string>? LineAdded;

    public void Info(string message) => Write("INFO ", message);

    public void Warn(string message) => Write("AVISO", message);

    public void Error(string message, Exception? exception = null)
        => Write("ERRO ", exception is null ? message : $"{message} :: {exception.GetType().Name}: {exception.Message}");

    private void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {level} {message}";

        lock (_sync)
        {
            try
            {
                File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Falha ao gravar log nunca deve derrubar o app.
            }
        }

        LineAdded?.Invoke(this, line);
    }
}
