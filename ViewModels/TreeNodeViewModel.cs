using System.Collections.ObjectModel;
using IFCViewerApp.Infrastructure;
using IFCViewerApp.Models;

namespace IFCViewerApp.ViewModels;

/// <summary>
/// Узел дерева с признаками выбора и раскрытия для двухсторонних привязок.
/// Для синтетической группы entity равен null, а заголовок передаётся через title.
/// </summary>
public sealed class TreeNodeViewModel(EntityInfo? entity, string? title = null) : ObservableObject
{
    private bool _isExpanded;
    private bool _isSelected;
    public EntityInfo? Entity { get; } = entity;
    public string Title => title ?? $"{Entity!.Name}  ·  #{Entity.Label}";
    public string Type => Entity?.Type ?? "";
    // Обратная ссылка позволяет раскрыть всех предков объекта, выбранного в 3D.
    public TreeNodeViewModel? Parent { get; set; }
    public ObservableCollection<TreeNodeViewModel> Children { get; } = [];
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}
