using System.IO;
using System.Windows;
using IFCViewerApp.Infrastructure;
using IFCViewerApp.Services;
using IFCViewerApp.ViewModels;
using IFCViewerApp.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xbim.Common.Configuration;

namespace IFCViewerApp;

/// <summary>
/// Точка сборки приложения (composition root): связывает интерфейсы с реализациями,
/// настраивает журналирование и создаёт главное окно через контейнер зависимостей.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Каталог exe не зависит от рабочей папки, из которой запущено приложение.
        var logPath = Path.Combine(AppContext.BaseDirectory, "Logs");
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(new FileLoggerProvider(logPath)));
        // Одно окно и одна текущая модель: сервисы живут до завершения приложения.
        // Конструкторы получают зависимости через интерфейсы, заменяемые в тестах.
        services.AddSingleton<IModelLoader, XbimModelLoader>();
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();
        // Подключаем Xbim к той же фабрике логгеров, что использует наш код.
        XbimServices.Current.ConfigureServices(s => s.AddXbimToolkit(c => c.AddLoggerFactory(_services.GetRequiredService<ILoggerFactory>())));
        // Последний обработчик ошибок UI; ожидаемые ошибки импорта обрабатывает ViewModel.
        DispatcherUnhandledException += (_, args) =>
        {
            _services.GetRequiredService<ILogger<App>>().LogCritical(args.Exception, "Unhandled UI exception");
            MessageBox.Show(args.Exception.Message, "Ошибка IFC Studio", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
        // Окно уже показано, поэтому при открытии файла из аргумента виден прогресс.
        if (e.Args.FirstOrDefault() is { } file) await _services.GetRequiredService<MainViewModel>().LoadAsync(file);
    }
    protected override void OnExit(ExitEventArgs e)
    {
        // Контейнер освобождает созданные им IDisposable-сервисы и провайдеры логов.
        _services?.Dispose();
        base.OnExit(e);
    }
}
