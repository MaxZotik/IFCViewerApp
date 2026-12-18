using IFCViewerApp.Models;

namespace IFCViewerApp.Services;

/// <summary>Изолирует ViewModel от IFC-библиотеки и позволяет подменять импорт в тестах.</summary>
public interface IModelLoader
{
    /// <summary>
    /// Возвращает самостоятельный снимок. progress необязателен; отмена кооперативная
    /// и проверяется реализацией в доступных для используемой библиотеки точках.
    /// </summary>
    Task<ModelSnapshot> LoadAsync(string path, IProgress<LoadProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>Контракт выбора файла без зависимости ViewModel от Windows-диалога.</summary>
public interface IFileDialogService
{
    /// <returns>Путь выбранного файла либо null при отмене диалога.</returns>
    string? OpenIfc();
}

