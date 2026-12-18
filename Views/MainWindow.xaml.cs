using System.Windows;
using System.Windows.Controls;
using IFCViewerApp.ViewModels;

namespace IFCViewerApp.Views;

/// <summary>
/// Адаптер событий WPF к ViewModel. Содержит только задачи представления:
/// начальный размер окна, передачу выбора и прокрутку к выбранному узлу дерева.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        // Ограничиваем начальный размер рабочей областью экрана с небольшим запасом.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.95);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.95);
        DataContext = _viewModel = viewModel;
        // Оба источника выбора используют один метод ViewModel.
        Viewport.EntityPicked += viewModel.Select;
        Closed += (_, _) => viewModel.CancelLoad();
    }
    private void TreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // Группирующая ветка без Entity не является IFC-объектом и не меняет инспектор.
        if (e.NewValue is TreeNodeViewModel { Entity: { } entity }) _viewModel.Select(entity.Label);
    }
    private void TreeItemSelected(object sender, RoutedEventArgs e)
    {
        // Событие Selected всплывает к предкам. Прокручиваем только исходный элемент,
        // иначе обработчик родителя мог бы увести прокрутку от выбранного потомка.
        if (ReferenceEquals(sender, e.OriginalSource) && sender is TreeViewItem item)
            item.BringIntoView();
    }
}
