using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Контуры замков двери 100 — снятые с самой модели (Assets/hardware/locks.json). По щелчку на карточке замок на экране
/// меняется сразу, пока SolidWorks перестраивает дверь; дверь перечитана — контур снова по её геометрии.</summary>
public static class LockShapes
{
    /// <summary>Контур замка: Component — имя детали в модели; X — от замкового края накладки МДФ к петлям, Y — от низа двери, Z — глубина
    /// в сцене, до середины замка; Width × Height — габарит; мм. Lines и Fill — фигуры WPF от середины замка; Color — цвет накладки.</summary>
    public sealed record Shape(string Component, double X, double Y, double Z, double Width, double Height, string Lines, string Fill, string? Color = null);

    private static readonly Lazy<IReadOnlyDictionary<string, Shape>> Stored = new(Load);

    private static IReadOnlyDictionary<string, Shape> Load()
    {
        try
        {
            var file = Application.GetResourceStream(new Uri("pack://application:,,,/FrontDoorDesigner;component/Assets/hardware/locks.json"));
            using var stream = file?.Stream;
            return stream is null ? new Dictionary<string, Shape>() : JsonSerializer.Deserialize<Dictionary<string, Shape>>(stream) ?? new();
        }
        catch (Exception ex) when (ex is System.IO.IOException or JsonException or UriFormatException or NotSupportedException) { return new Dictionary<string, Shape>(); }
    }

    /// <summary>Детали двери с выбранным замком на месте нынешнего. Контура нет или край полотна неизвестен — как есть.</summary>
    public static DoorParts With(DoorParts parts, LockOption option) => With(parts, option, Stored.Value.GetValueOrDefault(option.Configuration));

    public static DoorParts With(DoorParts parts, LockOption option, Shape? shape)
    {
        var part = option.Place == LockPlace.Main ? DoorPart.MainLock : DoorPart.ExtraLock;
        if (option.Kind == LockKind.None) return parts.With(part, null);
        if (shape is null || parts[DoorPart.OuterMdf] is not { } leaf) return parts;
        return parts.With(part, Stand(parts, leaf, shape, shape.X, shape.Y));
    }

    /// <summary>Контур на двери: x — от замкового края накладки МДФ к петлям, y — от низа двери, мм.</summary>
    internal static PartBox Stand(DoorParts parts, PartBox leaf, Shape shape, double x, double y)
    {
        double side = parts.LockOnLeft ? 1 : -1, at = (parts.LockOnLeft ? leaf.Box.X : leaf.Box.X + leaf.Box.SizeX) + side * x / 1000;
        var box = new Rect3D(at - shape.Width / 2000, (y - shape.Height / 2) / 1000, shape.Z / 1000, shape.Width / 1000, shape.Height / 1000, 0);
        Brush? body = null;
        if (shape.Color is { } color)
        {
            body = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            body.Freeze();
        }
        return new PartBox(shape.Component, box, Array.Empty<RawMesh>()) { Drawing = new PartOutline.Drawing(Read(shape.Lines, side), Read(shape.Fill, side)) { Body = body } };
    }

    private static Geometry Read(string figures, double side)
    {
        var geometry = Geometry.Parse(figures).Clone();   // Parse отдаёт замороженную
        if (side < 0) geometry.Transform = new ScaleTransform(-1, 1);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Снять контур замка с показанной двери — для locks.json.</summary>
    public static Shape? Take(DoorParts parts, LockPlace place)
    {
        return Take(parts, place == LockPlace.Main ? DoorPart.MainLock : DoorPart.ExtraLock);
    }

    /// <summary>То же для любой детали; у накладки — только наружная половина (внутренней спереди не видно).</summary>
    public static Shape? Take(DoorParts parts, DoorPart which)
    {
        if (parts[which] is not { Meshes.Count: > 0 } part || parts[DoorPart.OuterMdf] is not { } leaf) return null;
        var c = part.Center;
        var drawing = PartOutline.Of(which is DoorPart.MainPlate or DoorPart.ExtraPlate ? part.FrontHalf : part.Meshes, c);
        static string Text(Geometry g) => PathGeometry.CreateFromGeometry(g).ToString(System.Globalization.CultureInfo.InvariantCulture);
        double x = parts.LockOnLeft ? c.X - leaf.Box.X : leaf.Box.X + leaf.Box.SizeX - c.X;
        return new Shape(part.Component, Math.Round(x * 1000, 2), Math.Round(c.Y * 1000, 2), Math.Round(c.Z * 1000, 2),
                         Math.Round(part.Box.SizeX * 1000, 2), Math.Round(part.Box.SizeY * 1000, 2),
                         Text(drawing.Lines), Text(drawing.Fill.GetOutlinedPathGeometry()));
    }
}
