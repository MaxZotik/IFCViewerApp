using System.Windows.Media.Media3D;

namespace IFCViewerApp.Models;

/// <summary>Строка инспектора с отформатированным значением; пустая Unit означает отсутствие единицы.</summary>
public sealed record PropertyRow(string Name, string Value, string Unit = "");
/// <summary>Набор свойств или количеств, отображаемый отдельной раскрывающейся группой.</summary>
public sealed record PropertyGroup(string Name, IReadOnlyList<PropertyRow> Properties);
/// <summary>
/// Данные объекта без ссылки на IfcStore. Label — локальный номер сущности в файле;
/// GlobalId имеет другое назначение и хранится среди Attributes.
/// </summary>
public sealed record EntityInfo(int Label, string Name, string Type,
    IReadOnlyList<PropertyRow> Attributes, IReadOnlyList<PropertyGroup> PropertySets,
    IReadOnlyList<string> Materials);
/// <summary>Меш и номер его владельца. Один IFC-объект может иметь несколько фрагментов геометрии.</summary>
public sealed record MeshPart(int EntityLabel, MeshGeometry3D Geometry);
/// <summary>Связь родитель → потомок по локальным номерам сущностей.</summary>
public sealed record StructureLink(int Parent, int Child);
/// <summary>
/// Снимок для UI после закрытия IfcStore. Коллекции предназначены для чтения, меши
/// заморожены через Freeze для передачи между потоками. Schema — схема, выбранная Xbim,
/// которая может отличаться от строки схемы в заголовке исходного файла.
/// </summary>
public sealed record ModelSnapshot(string FilePath, string Schema,
    IReadOnlyDictionary<int, EntityInfo> Entities, IReadOnlyList<StructureLink> Links,
    IReadOnlyList<MeshPart> Meshes, IReadOnlyList<string> Warnings);
/// <summary>Текст этапа и оценочный процент выполнения для индикатора загрузки.</summary>
public sealed record LoadProgress(string Message, int Percent);
