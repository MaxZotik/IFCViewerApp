using System.Windows;
using System.Windows.Controls;

namespace IFCViewerApp.Views;

/// <summary>
/// Присоединённое свойство для скрытия столбца Grid с сохранением ширины,
/// установленной через GridSplitter. Относится только к слою представления.
/// </summary>
public static class ColumnVisibility
{
    public static readonly DependencyProperty IsVisibleProperty = DependencyProperty.RegisterAttached(
        "IsVisible", typeof(bool), typeof(ColumnVisibility), new PropertyMetadata(true, OnVisibilityChanged));

    // Размер хранится на самом столбце: панели восстанавливаются независимо друг от друга.
    private static readonly DependencyProperty SavedSizeProperty = DependencyProperty.RegisterAttached(
        "SavedSize", typeof(ColumnSize), typeof(ColumnVisibility));

    public static bool GetIsVisible(DependencyObject element) => (bool)element.GetValue(IsVisibleProperty);
    public static void SetIsVisible(DependencyObject element, bool value) => element.SetValue(IsVisibleProperty, value);

    private static void OnVisibilityChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not ColumnDefinition column) return;
        if (!(bool)args.NewValue)
        {
            column.SetValue(SavedSizeProperty, new ColumnSize(column.Width, column.MinWidth));
            // Collapsed у панели не убирает фиксированную ширину её столбца.
            // Обнуляем и Width, и MinWidth, иначе свободное место не получит вьюпорт.
            column.MinWidth = 0;
            column.Width = new GridLength(0);
        }
        else if (column.GetValue(SavedSizeProperty) is ColumnSize saved)
        {
            column.Width = saved.Width;
            column.MinWidth = saved.MinWidth;
            // Следующее скрытие запомнит актуальный размер после изменения пользователем.
            column.ClearValue(SavedSizeProperty);
        }
    }

    private sealed record ColumnSize(GridLength Width, double MinWidth);
}
