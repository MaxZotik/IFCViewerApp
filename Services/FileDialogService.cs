using Microsoft.Win32;

namespace IFCViewerApp.Services;

/// <summary>Windows-диалог выбора IFC; вызывается из команды окна в UI-потоке.</summary>
public sealed class FileDialogService : IFileDialogService
{
    public string? OpenIfc()
    {
        var dialog = new OpenFileDialog { Title = "Открыть строительную модель", Filter = "IFC модель (*.ifc;*.ifczip;*.ifcxml)|*.ifc;*.ifczip;*.ifcxml", CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
