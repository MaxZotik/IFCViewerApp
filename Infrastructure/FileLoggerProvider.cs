using System.IO;
using Microsoft.Extensions.Logging;

namespace IFCViewerApp.Infrastructure;

/// <summary>Провайдер ILogger, записывающий сообщения всех категорий в общий текстовый файл.</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly string _path;
    public FileLoggerProvider(string directory)
    {
        Directory.CreateDirectory(directory);
        // Дата фиксируется при создании: смены файла в полночь внутри одного запуска нет.
        _path = Path.Combine(directory, $"viewer-{DateTime.Now:yyyyMMdd}.log");
    }
    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);
    // Постоянного потока нет: AppendAllText закрывает файл после каждой записи.
    public void Dispose() { }
    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        // Вложенные scope не сохраняются; используются категория, уровень и текст сообщения.
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            // Сериализуем записи UI и фоновых задач для всех категорий этого провайдера.
            lock (owner._gate)
            {
                try { File.AppendAllText(owner._path, $"{DateTimeOffset.Now:O} [{logLevel}] {category}: {formatter(state, exception)} {exception}{Environment.NewLine}"); }
                catch (IOException) { /* Ошибка записи журнала не прерывает просмотр модели. */ }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
