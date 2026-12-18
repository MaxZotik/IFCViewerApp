using System.Collections;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using IFCViewerApp.Models;
using Microsoft.Extensions.Logging;
using Xbim.Common;
using Xbim.Common.Geometry;
using Xbim.Common.XbimExtensions;
using Xbim.Ifc;
using Xbim.Ifc4.Interfaces;
using Xbim.ModelGeometry.Scene;

namespace IFCViewerApp.Services;

/// <summary>
/// Преобразует IFC в самостоятельный снимок для UI. Чтение файла, извлечение атрибутов
/// и триангуляция выполняются в фоновой задаче; открытый IfcStore наружу не передаётся.
/// </summary>
public sealed class XbimModelLoader(ILogger<XbimModelLoader> logger, ILoggerFactory loggerFactory) : IModelLoader
{
    // API Xbim здесь синхронный и вычислительно тяжёлый. Task.Run освобождает UI-поток,
    // но токен сам по себе не прерывает уже выполняющийся нативный код Xbim.
    public Task<ModelSnapshot> LoadAsync(string path, IProgress<LoadProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => Load(path, progress, cancellationToken), cancellationToken);

    private ModelSnapshot Load(string path, IProgress<LoadProgress>? progress, CancellationToken token)
    {
        logger.LogInformation("Opening {Path}", path);
        token.ThrowIfCancellationRequested();
        progress?.Report(new("Чтение IFC…", 0));
        // using закрывает хранилище также при ошибке или отмене. Все необходимые UI
        // данные копируются в строки, связи и меши до выхода из этого метода.
        using var model = IfcStore.Open(path);
        token.ThrowIfCancellationRequested();
        var warnings = new List<string>();
        var metadata = new IfcMetadataReader(model);
        var entities = new Dictionary<int, EntityInfo>();
        foreach (var entity in model.Instances.OfType<IIfcObjectDefinition>())
        {
            token.ThrowIfCancellationRequested();
            entities[entity.EntityLabel] = metadata.Read(entity);
        }
        // IFC хранит иерархию отношениями: агрегирование пространственных узлов,
        // вложенные составные объекты и размещение элементов в пространственной структуре.
        // На этом этапе собираем граф; защиту от циклов при построении дерева делает ViewModel.
        var links = new List<StructureLink>();
        foreach (var rel in model.Instances.OfType<IIfcRelAggregates>())
            links.AddRange(rel.RelatedObjects.Select(child => new StructureLink(rel.RelatingObject.EntityLabel, child.EntityLabel)));
        foreach (var rel in model.Instances.OfType<IIfcRelNests>())
            links.AddRange(rel.RelatedObjects.Select(child => new StructureLink(rel.RelatingObject.EntityLabel, child.EntityLabel)));
        foreach (var rel in model.Instances.OfType<IIfcRelContainedInSpatialStructure>())
            links.AddRange(rel.RelatedElements.Select(child => new StructureLink(rel.RelatingStructure.EntityLabel, child.EntityLabel)));

        progress?.Report(new("Построение геометрии Xbim…", 15));
        var context = new Xbim3DModelContext(model, loggerFactory: loggerFactory);
        // Нативная генерация не прерывается нашим токеном; отмену проверяем после неё.
        // Диапазон 15–75% отведён этому этапу, остаток — преобразованию мешей для WPF.
        context.CreateContext((percent, state) => progress?.Report(new("Построение геометрии Xbim…", 15 + percent * 60 / 100)));
        token.ThrowIfCancellationRequested();
        var parts = new List<MeshPart>();
        // Берём итоговую геометрию с учётом отверстий и добавлений, чтобы не рисовать
        // одновременно исходные тела и результат их обработки.
        var instances = context.ShapeInstances().Where(x => x.RepresentationType == XbimGeometryRepresentationType.OpeningsAndAdditionsIncluded).ToArray();
        // OneMetre — число единиц исходной модели в метре. Сцена использует метры.
        var scale = 1.0 / model.ModelFactors.OneMetre;
        for (var i = 0; i < instances.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var instance = instances[i];
            try
            {
                // Геометрическое описание может использоваться несколькими экземплярами.
                // ShapeGeometryLabel выбирает форму, IfcProductLabel связывает её с объектом,
                // а Transformation задаёт размещение конкретного экземпляра в модели.
                var shape = context.ShapeGeometry(instance.ShapeGeometryLabel);
                using var stream = new MemoryStream(((IXbimShapeGeometryData)shape).ShapeData);
                using var reader = new BinaryReader(stream);
                var triangulation = reader.ReadShapeTriangulation();
                var mesh = new MeshGeometry3D();
                foreach (var face in triangulation.Faces)
                {
                    // Дублируем вершины треугольников, чтобы WPF не сглаживал нормали
                    // через архитектурные рёбра. Это увеличивает расход памяти.
                    for (var j = 0; j + 2 < face.Indices.Count; j += 3)
                    {
                        var start = mesh.Positions.Count;
                        for (var k = 0; k < 3; k++)
                        {
                            // Сначала локальные координаты переводятся в координаты модели,
                            // затем масштабируются вместе с переносом в метры.
                            var p = instance.Transformation.Transform(triangulation.Vertices[face.Indices[j + k]]);
                            mesh.Positions.Add(new Point3D(p.X * scale, p.Y * scale, p.Z * scale));
                            mesh.TriangleIndices.Add(start + k);
                        }
                    }
                }
                if (mesh.Positions.Count == 0) continue;
                mesh.Freeze(); // Замороженный Freezable безопасно передавать в UI-поток.
                parts.Add(new(instance.IfcProductLabel, mesh));
            }
            // Ошибка одного фрагмента не скрывает остальные. Нехватку памяти и отмену
            // не превращаем в предупреждение: они должны завершить весь импорт.
            catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Cannot read mesh for #{Label}", instance.IfcProductLabel);
                warnings.Add($"Не удалось прочитать геометрию #{instance.IfcProductLabel}.");
            }
            // Ограничиваем частоту уведомлений, чтобы не переполнять очередь UI.
            if (i % 100 == 0) progress?.Report(new("Подготовка сцены…", 75 + i * 24 / Math.Max(1, instances.Length)));
        }
        if (parts.Count == 0) warnings.Add("В файле не найдена доступная для отображения геометрия.");
        logger.LogInformation("Loaded {Entities} objects, {Meshes} meshes, {Warnings} warnings", entities.Count, parts.Count, warnings.Count);
        progress?.Report(new("Готово", 100));
        return new(path, model.SchemaVersion.ToString(), entities, links.Distinct().ToArray(), parts, warnings);
    }
}

/// <summary>
/// Индексирует атрибутивные связи один раз для всей модели. При чтении каждого объекта
/// использует словари по EntityLabel вместо повторного обхода всех отношений IFC.
/// </summary>
internal sealed class IfcMetadataReader
{
    private readonly Dictionary<int, List<PropertyGroup>> _groups = new();
    private readonly Dictionary<int, List<string>> _materials = new();
    private readonly Dictionary<string, string> _units;

    public IfcMetadataReader(IfcStore model)
    {
        // Единицы первого проекта служат значениями по умолчанию для мер без явной Unit.
        _units = model.Instances.OfType<IIfcProject>().FirstOrDefault()?.UnitsInContext?.Units
            .OfType<IIfcNamedUnit>().GroupBy(x => x.UnitType.ToString())
            .ToDictionary(x => x.Key, x => UnitText(x.First())) ?? new();
        // Сначала свойства, назначенные непосредственно экземплярам объектов.
        foreach (var rel in model.Instances.OfType<IIfcRelDefinesByProperties>())
        {
            var group = ReadSet(rel.RelatingPropertyDefinition);
            if (group is null) continue;
            foreach (var obj in rel.RelatedObjects) Add(_groups, obj.EntityLabel, group);
        }
        // Затем наборы из определения типа. Суффикс сохраняет происхождение свойств;
        // одноимённые свойства экземпляра и типа не сливаются и не перезаписываются.
        foreach (var rel in model.Instances.OfType<IIfcRelDefinesByType>())
        {
            foreach (var set in rel.RelatingType.HasPropertySets)
            {
                var group = ReadSet(set);
                if (group is null) continue;
                foreach (var obj in rel.RelatedObjects) Add(_groups, obj.EntityLabel, group with { Name = group.Name + " · тип" });
            }
        }
        // Назначение может указывать на отдельный материал, слои, профили или состав.
        foreach (var rel in model.Instances.OfType<IIfcRelAssociatesMaterial>())
        {
            var names = new List<string>();
            CollectMaterials(rel.RelatingMaterial, names, new HashSet<object>(), 0);
            foreach (var obj in rel.RelatedObjects)
                foreach (var name in names.Distinct()) Add(_materials, obj.EntityLabel, name);
        }
        foreach (var rel in model.Instances.OfType<IIfcRelDefinesByType>())
            if (_materials.TryGetValue(rel.RelatingType.EntityLabel, out var names))
                foreach (var obj in rel.RelatedObjects)
                    // Материал типа наследуется только при отсутствии назначения экземпляра.
                    if (!_materials.ContainsKey(obj.EntityLabel)) _materials[obj.EntityLabel] = names;
    }

    /// <summary>Собирает данные инспектора; необязательные атрибуты читаются только при наличии.</summary>
    public EntityInfo Read(IIfcObjectDefinition entity)
    {
        var attributes = new List<PropertyRow>
        {
            new("Entity label", $"#{entity.EntityLabel}"), new("IFC type", entity.GetType().Name),
            new("GlobalId", entity.GlobalId.ToString()), new("Name", entity.Name?.ToString() ?? "—"),
            new("Description", entity.Description?.ToString() ?? "—")
        };
        foreach (var name in new[] { "ObjectType", "Tag", "PredefinedType", "LongName", "Elevation", "CompositionType" })
        {
            var value = Get(entity, name);
            if (value is not null) attributes.Add(new(name, Text(value)));
        }
        return new(entity.EntityLabel, entity.Name?.ToString() is { Length: > 0 } nameText ? nameText : entity.GetType().Name,
            entity.GetType().Name, attributes, _groups.GetValueOrDefault(entity.EntityLabel) ?? [],
            (_materials.GetValueOrDefault(entity.EntityLabel) ?? []).Distinct().ToArray());
    }

    // Обычные свойства и измеряемые количества представлены разными сущностями IFC,
    // но для UI преобразуются в одинаковый формат группы строк.
    private PropertyGroup? ReadSet(object definition)
    {
        if (definition is IIfcPropertySet set)
            return new(set.Name?.ToString() ?? "Набор свойств", set.HasProperties.SelectMany(p => ReadProperty(p, "")).ToArray());
        if (definition is IIfcElementQuantity quantities)
            return new(quantities.Name?.ToString() ?? "Количества", quantities.Quantities.SelectMany(q => ReadQuantity(q, "")).ToArray());
        return null;
    }

    /// <summary>
    /// Разворачивает сложные свойства в строки с путём «родитель / потомок».
    /// Списки, перечисления, границы и ссылки отображаются текстовым представлением.
    /// </summary>
    private IEnumerable<PropertyRow> ReadProperty(IIfcProperty property, string prefix)
    {
        var name = prefix + property.Name;
        if (property is IIfcComplexProperty complex)
        {
            foreach (var child in complex.HasProperties)
                foreach (var row in ReadProperty(child, name + " / ")) yield return row;
            yield break;
        }
        if (property is IIfcPropertySingleValue single)
        {
            yield return new(name, Text(single.NominalValue), ResolveUnit(single.Unit, single.NominalValue));
            yield break;
        }
        var values = new List<string>();
        foreach (var field in new[] { "EnumerationValues", "ListValues", "LowerBoundValue", "UpperBoundValue", "SetPointValue", "DefiningValues", "DefinedValues", "PropertyReference" })
        {
            var value = Get(property, field);
            if (value is not null) values.Add($"{field}: {Text(value)}");
        }
        var unit = Get(property, "Unit") ?? Get(Get(property, "EnumerationReference"), "Unit");
        yield return new(name, values.Count > 0 ? string.Join("; ", values) : "—", UnitText(unit));
    }

    // Для количества ищем специализированное поле *Value (LengthValue, AreaValue и т. п.).
    // Составные количества предварительно разворачиваются рекурсивно.
    private IEnumerable<PropertyRow> ReadQuantity(IIfcPhysicalQuantity quantity, string prefix)
    {
        var children = Get(quantity, "HasQuantities") as IEnumerable;
        if (children is not null)
        {
            foreach (var child in children.OfType<IIfcPhysicalQuantity>())
                foreach (var row in ReadQuantity(child, prefix + quantity.Name + " / ")) yield return row;
            yield break;
        }
        var prop = quantity.GetType().GetProperties().FirstOrDefault(p => p.Name.EndsWith("Value") && p.GetIndexParameters().Length == 0);
        var value = prop?.GetValue(quantity);
        yield return new(prefix + quantity.Name, Text(value), ResolveUnit(Get(quantity, "Unit"), value));
    }

    /// <summary>
    /// Явная единица имеет приоритет. Иначе тип IFC-меры сопоставляется с единицей проекта.
    /// Это определение подписи, а не конвертация численного значения; неизвестные типы
    /// оставляются без автоматически назначенной единицы.
    /// </summary>
    private string ResolveUnit(object? explicitUnit, object? value)
    {
        if (explicitUnit is not null) return UnitText(explicitUnit);
        var type = value?.GetType().Name ?? "";
        var key = type.Contains("Length") ? "LENGTHUNIT" : type.Contains("Area") ? "AREAUNIT" :
            type.Contains("Volume") ? "VOLUMEUNIT" : type.Contains("Mass") ? "MASSUNIT" :
            type.Contains("Time") ? "TIMEUNIT" : type.Contains("PlaneAngle") ? "PLANEANGLEUNIT" :
            type.Contains("ThermodynamicTemperature") ? "THERMODYNAMICTEMPERATUREUNIT" : "";
        return _units.GetValueOrDefault(key, "");
    }

    // Для SI-единицы выводим префикс и имя, для производной — произведение единиц
    // со степенями. Числовые коэффициенты пересчёта здесь не применяются.
    private static string UnitText(object? unit)
    {
        if (unit is null) return "";
        var name = Get(unit, "Name");
        if (name is not null) return ((Get(unit, "Prefix") is { } prefix ? prefix + " " : "") + name).Trim();
        if (Get(unit, "Elements") is IEnumerable elements)
            return string.Join(" · ", elements.Cast<object>().Select(e => $"{UnitText(Get(e, "Unit"))}^{Get(e, "Exponent")}"));
        return Text(Get(unit, "UserDefinedType") ?? Get(unit, "UnitType"));
    }

    /// <summary>
    /// Обходит только известные прямые ссылки на материалы. visited и предел глубины
    /// защищают от повторных ссылок и чрезмерной вложенности; обратные IFC-связи не обходятся.
    /// </summary>
    private static void CollectMaterials(object? value, List<string> result, HashSet<object> visited, int depth)
    {
        if (value is null || depth > 10 || !visited.Add(value)) return;
        if (value is IIfcMaterial material) { result.Add(material.Name.ToString()); return; }
        if (value is IEnumerable items && value is not string)
        {
            foreach (var item in items) CollectMaterials(item, result, visited, depth + 1);
            return;
        }
        foreach (var key in new[] { "Material", "Materials", "MaterialLayers", "ForLayerSet", "MaterialProfiles", "ForProfileSet", "MaterialConstituents" })
            CollectMaterials(Get(value, key), result, visited, depth + 1);
    }

    // Reflection позволяет читать необязательные поля разных конкретных IFC-типов.
    // Отсутствующее свойство возвращает null, исключение самого getter не подавляется.
    private static object? Get(object? value, string name) => value?.GetType().GetProperty(name)?.GetValue(value);
    // Ссылку на сущность представляем типом и номером, не разворачивая весь граф IFC.
    private static string Text(object? value) => value switch
    {
        null => "—", string s => s,
        IEnumerable values => string.Join(", ", values.Cast<object>().Select(Text)),
        IPersistEntity entity => $"{entity.GetType().Name} #{entity.EntityLabel}",
        _ => value.ToString() ?? "—"
    };
    // Несколько наборов или материалов могут относиться к одному объекту.
    private static void Add<T>(Dictionary<int, List<T>> map, int key, T value)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new();
        list.Add(value);
    }
}
