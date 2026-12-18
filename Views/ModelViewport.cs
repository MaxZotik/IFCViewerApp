using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using IFCViewerApp.Models;

namespace IFCViewerApp.Views;

/// <summary>
/// Компонент представления: рисует подготовленные Xbim-меши, управляет камерой и hit test.
/// Не открывает IFC и не меняет ViewModel напрямую: входные данные получает через
/// DependencyProperty, а номер выбранного мышью объекта возвращает событием EntityPicked.
/// </summary>
public sealed class ModelViewport : Grid
{
    // Callback каждой привязки обновляет только соответствующую часть представления.
    // FitRevision — счётчик запросов: его изменение запускает Fit даже для прежней модели.
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(nameof(Model), typeof(ModelSnapshot), typeof(ModelViewport), new PropertyMetadata(null, (d, _) => ((ModelViewport)d).BuildScene()));
    public static readonly DependencyProperty SelectedLabelProperty = DependencyProperty.Register(nameof(SelectedLabel), typeof(int), typeof(ModelViewport), new PropertyMetadata(0, (d, _) => ((ModelViewport)d).UpdateSelection()));
    public static readonly DependencyProperty IsIsolatedProperty = DependencyProperty.Register(nameof(IsIsolated), typeof(bool), typeof(ModelViewport), new PropertyMetadata(false, (d, _) => ((ModelViewport)d).UpdateVisibility()));
    public static readonly DependencyProperty FitRevisionProperty = DependencyProperty.Register(nameof(FitRevision), typeof(int), typeof(ModelViewport), new PropertyMetadata(0, (d, _) => ((ModelViewport)d).Fit()));
    public ModelSnapshot? Model { get => (ModelSnapshot?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public int SelectedLabel { get => (int)GetValue(SelectedLabelProperty); set => SetValue(SelectedLabelProperty, value); }
    public bool IsIsolated { get => (bool)GetValue(IsIsolatedProperty); set => SetValue(IsIsolatedProperty, value); }
    public int FitRevision { get => (int)GetValue(FitRevisionProperty); set => SetValue(FitRevisionProperty, value); }
    public event Action<int>? EntityPicked;

    private readonly Viewport3D _viewport = new();
    private readonly PerspectiveCamera _camera = new() { FieldOfView = 45, NearPlaneDistance = 0.01 };
    private readonly Model3DGroup _content = new();
    // Прямой индекс нужен для hit test, обратный — для подсветки всех мешей объекта.
    // Исходные материалы сохраняются отдельно, чтобы убрать подсветку без перестроения геометрии.
    private readonly Dictionary<GeometryModel3D, int> _labels = new();
    private readonly Dictionary<int, List<GeometryModel3D>> _byLabel = new();
    private readonly Dictionary<int, Material> _materials = new();
    private readonly Material _highlight = CreateMaterial(Color.FromRgb(255, 175, 53));
    // Орбитальная камера: target — центр вращения, distance — расстояние до него,
    // yaw и pitch — азимут и угол возвышения в радианах. Вертикальная ось модели — Z.
    private Point3D _target;
    private double _distance = 30, _yaw = -0.85, _pitch = 0.4;
    private Point _last, _down;
    private MouseButton? _drag;
    private int _previousSelection;
    private bool _moved;

    public ModelViewport()
    {
        ClipToBounds = true; Focusable = true;
        Background = new LinearGradientBrush(Color.FromRgb(230, 238, 245), Color.FromRgb(249, 251, 253), 90);
        _viewport.Camera = _camera;
        // Свет хранится отдельно от геометрии и не исчезает при изоляции объекта.
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(130, 130, 130)));
        lights.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-1, 1, -2)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(160, 178, 195), new Vector3D(1, -1, 0.5)));
        _viewport.Children.Add(new ModelVisual3D { Content = lights });
        _viewport.Children.Add(new ModelVisual3D { Content = _content });
        Children.Add(_viewport);
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
        LostMouseCapture += (_, _) => _drag = null;
        // Экспоненциальный зум меняет расстояние пропорционально текущему масштабу.
        MouseWheel += (_, e) => { _distance = Math.Clamp(_distance * Math.Exp(-e.Delta / 900.0), 0.01, 1e9); UpdateCamera(); e.Handled = true; };
        KeyDown += (_, e) => { if (e.Key == Key.F) { Fit(); e.Handled = true; } };
        SizeChanged += (_, _) => { if (Model is not null) UpdateCamera(); };
        UpdateCamera();
    }

    /// <summary>Создаёт WPF-оболочки мешей и индексы выбора при замене снимка модели.</summary>
    private void BuildScene()
    {
        _content.Children.Clear(); _labels.Clear(); _byLabel.Clear(); _materials.Clear(); _previousSelection = 0;
        if (Model is null) return;
        foreach (var part in Model.Meshes)
        {
            if (!_materials.TryGetValue(part.EntityLabel, out var material))
            {
                // Палитра зависит от IFC-типа; исходные стили поверхностей IFC здесь не читаются.
                var type = Model.Entities.GetValueOrDefault(part.EntityLabel)?.Type ?? "";
                material = CreateMaterial(type.Contains("Window") ? Color.FromRgb(113, 170, 195) :
                    type.Contains("Door") ? Color.FromRgb(169, 139, 106) :
                    type.Contains("Slab") ? Color.FromRgb(174, 188, 202) :
                    type.Contains("Space") ? Color.FromRgb(199, 213, 200) : Color.FromRgb(205, 214, 223));
                _materials[part.EntityLabel] = material;
            }
            // BackMaterial делает видимой и обратную сторону треугольника.
            // Меш заморожен загрузчиком, но оболочка остаётся изменяемой для подсветки.
            var geometry = new GeometryModel3D(part.Geometry, material) { BackMaterial = material };
            _labels[geometry] = part.EntityLabel;
            if (!_byLabel.TryGetValue(part.EntityLabel, out var list)) _byLabel[part.EntityLabel] = list = [];
            list.Add(geometry);
            _content.Children.Add(geometry);
        }
        UpdateSelection(); Fit();
    }

    // Снимаем предыдущую подсветку и применяем новую. Если включена изоляция,
    // смена выбранного объекта одновременно меняет состав видимой сцены.
    private void UpdateSelection()
    {
        ApplyMaterial(_previousSelection, false);
        ApplyMaterial(SelectedLabel, true);
        _previousSelection = SelectedLabel;
        if (IsIsolated) UpdateVisibility();
    }

    // Пространственный узел может не иметь геометрии: в таком случае менять нечего.
    private void ApplyMaterial(int label, bool selected)
    {
        if (!_byLabel.TryGetValue(label, out var meshes)) return;
        foreach (var mesh in meshes) mesh.Material = mesh.BackMaterial = selected ? _highlight : _materials[label];
    }

    // Изоляция удаляет оболочки только из видимой группы, сохраняя их в индексах.
    // Поэтому возврат всей модели не требует повторного импорта или триангуляции.
    private void UpdateVisibility()
    {
        _content.Children.Clear();
        foreach (var (geometry, label) in _labels)
            if (!IsIsolated || label == SelectedLabel) _content.Children.Add(geometry);
        Fit();
    }

    /// <summary>Вписывает видимые объекты в перспективную камеру, сохраняя направление обзора.</summary>
    public void Fit()
    {
        var bounds = _content.Bounds;
        if (bounds.IsEmpty) return;
        _target = new(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ / 2);
        // Половина диагонали AABB задаёт радиус охватывающей сферы.
        // FieldOfView в WPF — горизонтальный угол; вертикальный зависит от пропорций окна.
        var radius = Math.Max(0.1, new Vector3D(bounds.SizeX, bounds.SizeY, bounds.SizeZ).Length / 2);
        var aspect = Math.Max(0.1, ActualWidth / Math.Max(1, ActualHeight));
        var halfHorizontal = _camera.FieldOfView * Math.PI / 360;
        var halfVertical = Math.Atan(Math.Tan(halfHorizontal) / aspect);
        // Используем меньший полуугол, чтобы сфера помещалась по обеим осям; 15% — запас.
        _distance = radius / Math.Sin(Math.Min(halfHorizontal, halfVertical)) * 1.15;
        UpdateCamera();
    }

    // Переводим сферические координаты в позицию камеры. Плоскости отсечения
    // адаптируются к расстоянию, чтобы поддерживать разные размеры строительных моделей.
    private void UpdateCamera()
    {
        var direction = new Vector3D(Math.Cos(_pitch) * Math.Cos(_yaw), Math.Cos(_pitch) * Math.Sin(_yaw), Math.Sin(_pitch));
        _camera.Position = _target + direction * _distance;
        _camera.LookDirection = -direction * _distance;
        _camera.UpDirection = new(0, 0, 1);
        _camera.NearPlaneDistance = Math.Max(0.0001, _distance / 10000);
        _camera.FarPlaneDistance = Math.Max(1000, _distance * 10000);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle)) return;
        _drag = e.ChangedButton; _down = _last = e.GetPosition(this); _moved = false;
        // Захват сохраняет управление при выходе курсора за границы вьюпорта.
        CaptureMouse(); e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_drag is null) return;
        var point = e.GetPosition(this);
        var delta = point - _last; _last = point;
        // Небольшое дрожание мыши не должно превращать выбор объекта во вращение.
        if ((point - _down).Length > 4) _moved = true;
        if (!_moved) return;
        if (_drag == MouseButton.Left && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            _yaw -= delta.X * 0.008;
            // Не достигаем полюсов ±π/2: направление взгляда не должно совпасть с осью Z,
            // иначе векторное произведение для панорамирования станет вырожденным.
            _pitch = Math.Clamp(_pitch + delta.Y * 0.008, -1.52, 1.52);
        }
        else
        {
            // Строим базис экранной плоскости. Размер шага в мировых координатах
            // зависит от расстояния, угла обзора и ширины окна в единицах WPF.
            var forward = _camera.LookDirection; forward.Normalize();
            var right = Vector3D.CrossProduct(forward, new Vector3D(0, 0, 1)); right.Normalize();
            var up = Vector3D.CrossProduct(right, forward); up.Normalize();
            var scale = 2 * _distance * Math.Tan(_camera.FieldOfView * Math.PI / 360) / Math.Max(1, ActualWidth);
            _target += (-right * delta.X + up * delta.Y) * scale;
        }
        UpdateCamera();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag != e.ChangedButton) return;
        var pick = !_moved && _drag == MouseButton.Left;
        _drag = null; ReleaseMouseCapture();
        if (!pick) return;
        // Клик может пересечь много треугольников. Выбираем ближайший к камере,
        // не полагаясь на порядок результатов обхода визуального дерева.
        var nearest = double.PositiveInfinity; var label = 0;
        VisualTreeHelper.HitTest(_viewport, null, result =>
        {
            if (result is RayMeshGeometry3DHitTestResult hit && hit.DistanceToRayOrigin < nearest &&
                hit.ModelHit is GeometryModel3D geometry && _labels.TryGetValue(geometry, out var id))
            { nearest = hit.DistanceToRayOrigin; label = id; }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(e.GetPosition(_viewport)));
        // Попадание в фон сохраняет текущий выбор; в бизнес-логику передаём только IFC label.
        if (label != 0) EntityPicked?.Invoke(label);
    }

    // Материалы общие для мешей одного объекта; Freeze запрещает случайное изменение цвета.
    private static Material CreateMaterial(Color color)
    {
        var material = new DiffuseMaterial(new SolidColorBrush(color)); material.Freeze(); return material;
    }
}
