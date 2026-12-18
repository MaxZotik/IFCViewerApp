using System.Collections.ObjectModel;
using System.IO;
using IFCViewerApp.Infrastructure;
using IFCViewerApp.Models;
using IFCViewerApp.Services;
using Microsoft.Extensions.Logging;

namespace IFCViewerApp.ViewModels;

/// <summary>
/// Единый источник состояния окна: текущая модель, выбор, команды и видимость панелей.
/// Не управляет камерой или WPF-контролами напрямую; изменения доставляются привязками.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly IModelLoader _loader;
    private readonly IFileDialogService _dialogs;
    private readonly ILogger<MainViewModel> _logger;
    // Индекс позволяет найти узел по результату 3D-клика без обхода всего дерева.
    private readonly Dictionary<int, TreeNodeViewModel> _nodes = new();
    private CancellationTokenSource? _loadCancellation;
    private ModelSnapshot? _model;
    private EntityInfo? _selected;
    private bool _isBusy, _isIsolated;
    private bool _isStructureVisible = true, _isInspectorVisible = true;
    private int _progress, _fitRevision;
    private string _status = "Откройте IFC-файл, чтобы начать", _error = "";

    public MainViewModel(IModelLoader loader, IFileDialogService dialogs, ILogger<MainViewModel> logger)
    {
        _loader = loader; _dialogs = dialogs; _logger = logger;
        // Диалог открывается на UI-потоке; фактическую фоновую работу выполняет IModelLoader.
        OpenCommand = new AsyncCommand(async () => { if (_dialogs.OpenIfc() is { } path) await LoadAsync(path); }, () => !IsBusy);
        CancelCommand = new RelayCommand(() => { _loadCancellation?.Cancel(); Status = "Отмена после завершения текущей операции Xbim…"; }, () => IsBusy);
        // Пространственные узлы без мешей можно инспектировать, но изолировать нечего.
        IsolateCommand = new RelayCommand(() => IsIsolated = !IsIsolated, () => !IsBusy && Selected is not null && Model?.Meshes.Any(m => m.EntityLabel == Selected.Label) == true);
        ShowAllCommand = new RelayCommand(() => IsIsolated = false, () => IsIsolated);
        FitCommand = new RelayCommand(() => FitRevision++, () => Model is not null);
    }

    public ObservableCollection<TreeNodeViewModel> Roots { get; } = [];
    public AsyncCommand OpenCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand IsolateCommand { get; }
    public RelayCommand ShowAllCommand { get; }
    public RelayCommand FitCommand { get; }
    // Скрытие панелей меняет только представление: модель и выбранный объект сохраняются.
    public bool IsStructureVisible { get => _isStructureVisible; set => Set(ref _isStructureVisible, value); }
    public bool IsInspectorVisible { get => _isInspectorVisible; set => Set(ref _isInspectorVisible, value); }
    // Для вычисляемых подписей и условий команд явно отправляем зависимые уведомления.
    public ModelSnapshot? Model { get => _model; private set { Set(ref _model, value); Raise(nameof(Title)); Raise(nameof(ModelSummary)); } }
    public EntityInfo? Selected { get => _selected; private set { Set(ref _selected, value); Raise(nameof(SelectedLabel)); Raise(nameof(SelectionTitle)); IsolateCommand.Refresh(); } }
    public int SelectedLabel => Selected?.Label ?? 0;
    public string SelectionTitle => Selected is null ? "Выберите объект" : $"{Selected.Name} · #{Selected.Label}";
    public string Title => Model is null ? "IFC Studio" : $"{Path.GetFileName(Model.FilePath)} — IFC Studio";
    public string ModelSummary => Model is null ? "Модель не загружена" : $"{Model.Schema}   /   {Model.Entities.Count:N0} объектов   /   {Model.Meshes.Count:N0} фрагментов";
    public bool IsBusy { get => _isBusy; private set { Set(ref _isBusy, value); OpenCommand.Refresh(); CancelCommand.Refresh(); IsolateCommand.Refresh(); } }
    public bool IsIsolated { get => _isIsolated; private set { Set(ref _isIsolated, value); ShowAllCommand.Refresh(); } }
    public int Progress { get => _progress; private set => Set(ref _progress, value); }
    public int FitRevision { get => _fitRevision; private set => Set(ref _fitRevision, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Error { get => _error; private set => Set(ref _error, value); }

    /// <summary>
    /// Организует загрузку и публикацию результата. Вызывается на UI-потоке;
    /// прежняя модель остаётся доступной до успешного завершения загрузчика.
    /// </summary>
    public async Task LoadAsync(string path)
    {
        if (IsBusy) return;
        _loadCancellation = new();
        IsBusy = true; Error = ""; Progress = 0;
        try
        {
            // Progress захватывает текущий SynchronizationContext: сообщения фонового
            // загрузчика доставляются в UI-поток, где безопасно менять свойства ViewModel.
            var progress = new Progress<LoadProgress>(p => { Progress = p.Percent; Status = p.Message; });
            var result = await _loader.LoadAsync(path, progress, _loadCancellation.Token);
            // Отмена могла поступить уже после последней проверки внутри загрузчика.
            // Не публикуем такой результат и сохраняем ранее открытую модель.
            _loadCancellation.Token.ThrowIfCancellationRequested();
            IsIsolated = false;
            Selected = null;
            BuildTree(result);
            Model = result;
            FitCommand.Refresh();
            Status = $"Загружено: {Path.GetFileName(path)}";
            if (result.Warnings.Count > 0) Error = string.Join(Environment.NewLine, result.Warnings.Take(10));
            FitRevision++;
        }
        catch (OperationCanceledException) { Status = "Загрузка отменена"; }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load {Path}", path);
            Error = "Не удалось открыть модель. " + ex.Message;
            Status = "Ошибка загрузки. Предыдущая модель сохранена.";
        }
        finally { IsBusy = false; _loadCancellation.Dispose(); _loadCancellation = null; }
    }

    /// <summary>Запрашивает отмену, в том числе при закрытии окна; нативный этап завершается сам.</summary>
    public void CancelLoad() => _loadCancellation?.Cancel();

    /// <summary>Общий путь выбора из дерева и вьюпорта, синхронизирующий инспектор и подсветку.</summary>
    public void Select(int label)
    {
        // Программный выбор TreeViewItem вызывает событие дерева повторно.
        // Проверка того же label останавливает обратную связь между UI и ViewModel.
        if (Selected?.Label == label) return;
        if (!_nodes.TryGetValue(label, out var node)) return;
        if (Selected is { } old && _nodes.TryGetValue(old.Label, out var oldNode)) oldNode.IsSelected = false;
        // Сначала меняем общий выбор, затем флаг узла — это важно для защиты от рекурсии.
        Selected = node.Entity;
        for (var parent = node.Parent; parent is not null; parent = parent.Parent) parent.IsExpanded = true;
        node.IsSelected = true;
    }

    /// <summary>
    /// Преобразует граф отношений IFC в дерево с одним узлом на сущность.
    /// При нескольких родителях сохраняется первая подходящая связь из снимка.
    /// </summary>
    private void BuildTree(ModelSnapshot model)
    {
        Roots.Clear(); _nodes.Clear();
        foreach (var info in model.Entities.Values) _nodes[info.Label] = new(info);
        foreach (var link in model.Links)
        {
            if (!_nodes.TryGetValue(link.Parent, out var parent) || !_nodes.TryGetValue(link.Child, out var child) || child.Parent is not null) continue;
            // Не допускаем, чтобы ребёнок оказался собственным предком:
            // иначе раскрытие веток и обход Parent могли бы зациклиться.
            var cycle = false;
            for (var p = parent; p is not null; p = p.Parent) if (p == child) { cycle = true; break; }
            if (cycle) continue;
            child.Parent = parent; parent.Children.Add(child);
        }
        // IFC может содержать типы и другие объекты без пространственного родителя.
        // Оставляем их доступными для инспекции в синтетической ветке без Entity.
        var other = new TreeNodeViewModel(null, "Вне пространственной структуры");
        foreach (var node in _nodes.Values.Where(n => n.Parent is null).OrderBy(n => n.Entity!.Label))
        {
            if (node.Entity!.Type == "IfcProject") { node.IsExpanded = true; Roots.Add(node); }
            else { node.Parent = other; other.Children.Add(node); }
        }
        if (other.Children.Count > 0) Roots.Add(other);
    }
}
