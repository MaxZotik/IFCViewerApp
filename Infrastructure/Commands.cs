using System.Windows.Input;

namespace IFCViewerApp.Infrastructure;

/// <summary>
/// Адаптер действия к ICommand. canExecute управляет доступностью кнопки;
/// после изменения условий ViewModel явно вызывает Refresh.
/// </summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => execute();
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Асинхронная команда с защитой от повторного запуска. Ожидаемые ошибки обрабатывает
/// переданное действие; сама команда гарантирует сброс признака выполнения в finally.
/// </summary>
public sealed class AsyncCommand(Func<Task> execute, Func<bool>? canExecute = null) : ICommand
{
    private bool _running;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !_running && (canExecute?.Invoke() ?? true);
    // async void нужен из-за сигнатуры ICommand.Execute; внутреннее действие возвращает Task.
    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _running = true;
        Refresh();
        try { await execute(); }
        finally { _running = false; Refresh(); }
    }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
