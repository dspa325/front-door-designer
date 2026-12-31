using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Контуры броненакладок двери 100 — сняты с самой модели (Assets/hardware/plates.json): накладка на экране меняется сразу,
/// пока SolidWorks перестраивает дверь. Комплект стоит на оси замка, поэтому контур хранится от неё, а ось — у каждого замка своя.
/// В 3 ПК — те же контуры со сдвигом замков этой двери (<see cref="LockShapes.Shift(DoorParts, LockPlace)"/>).</summary>
public static class PlateShapes
{
    /// <summary>Kits — накладки по ключу <see cref="PlateOption"/>: X (к петлям) и Y (вверх) — от оси замка, мм. Axes — ось замка по его
    /// конфигурации: от замкового края накладки МДФ и от низа двери, мм.</summary>
    public sealed record Store(IReadOnlyDictionary<string, LockShapes.Shape> Kits, IReadOnlyDictionary<string, double[]> Axes);

    private static readonly Lazy<Store?> Stored = new(Load);

    private static Store? Load()
    {
        try
        {
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/FrontDoorDesigner;component/Assets/hardware/plates.json"))?.Stream;
            return stream is null ? null : JsonSerializer.Deserialize<Store>(stream);
        }
        catch (Exception ex) when (ex is System.IO.IOException or JsonException or UriFormatException or NotSupportedException) { return null; }
    }

    /// <summary>Детали двери с выбранной накладкой. Контура нет или замок незнаком — как есть.</summary>
    public static DoorParts With(DoorParts parts, PlateOption option, LockOption? on) => With(parts, option, on, Stored.Value);

    public static DoorParts With(DoorParts parts, PlateOption option, LockOption? on, Store? store)
    {
        var part = option.Place == LockPlace.Main ? DoorPart.MainPlate : DoorPart.ExtraPlate;
        if (option.Component is not { } component) return parts.With(part, null);
        if (store is null || on is null || parts[DoorPart.OuterMdf] is not { } leaf || !store.Kits.TryGetValue(option.Key, out var kit) ||
            !store.Axes.TryGetValue(on.Configuration, out var axis) || axis.Length < 2) return parts;
        var shift = LockShapes.Shift(parts, option.Place);
        return parts.With(part, LockShapes.Stand(parts, leaf, kit with { Component = component, Z = kit.Z + shift.Z }, axis[0] + kit.X + shift.X, axis[1] + kit.Y + shift.Y));
    }
}

/// <summary>Лиштва в выбранном стиле: наружный размер и ширина планок те же, меняется только, кто на кого заходит в углу.</summary>
public static class TrimShapes
{
    private static (PartBox Top, PartBox Lock, PartBox Hinge, Rect3D Outer)? Of(DoorParts parts)
    {
        if (parts[DoorPart.TrimTop] is not { } top || parts[DoorPart.TrimLock] is not { } a || parts[DoorPart.TrimHinge] is not { } b) return null;
        return (top, a, b, Rect3D.Union(Rect3D.Union(top.Box, a.Box), b.Box));
    }

    public static TrimOption? StyleOf(DoorParts parts) => Of(parts) is not var (top, a, b, outer) ? null
        : TrimChoice.Installed(outer.SizeX * 1000, top.Box.SizeX * 1000, (outer.Y + outer.SizeY) * 1000, Math.Min(a.Box.Y + a.Box.SizeY, b.Box.Y + b.Box.SizeY) * 1000);

    public static DoorParts With(DoorParts parts, TrimOption option)
    {
        if (Of(parts) is not var (top, a, b, outer)) return parts;
        double wide = Math.Min(a.Box.SizeX, b.Box.SizeX), high = top.Box.SizeY, up = outer.Y + outer.SizeY;
        bool mitre = option.Configuration == TrimChoice.Mitre, between = option.Configuration == TrimChoice.Between;
        PartBox Make(PartBox was, double x, double width, double top1, params (double X, double Y)[] corners)
        {
            var box = new Rect3D(x, was == top ? up - high : was.Box.Y, was.Box.Z, width, was == top ? high : top1 - was.Box.Y, was.Box.SizeZ);
            var next = new PartBox(was.Component, box, Array.Empty<RawMesh>());
            return mitre ? next with { Drawing = Outline(next, corners) } : next;
        }
        double sideTop = option.Configuration == TrimChoice.OnTop ? up - high : up, right = outer.X + outer.SizeX;
        double topX = between ? outer.X + wide : outer.X, topW = between ? outer.SizeX - 2 * wide : outer.SizeX;
        PartBox Side(PartBox was)
        {
            bool left = was.Center.X < outer.X + outer.SizeX / 2;
            double x = left ? outer.X : right - wide, low = was.Box.Y;
            return left ? Make(was, x, wide, sideTop, (x, up), (x + wide, up - high), (x + wide, low), (x, low))
                        : Make(was, x, wide, sideTop, (right, up), (right - wide, up - high), (right - wide, low), (right, low));
        }
        return parts.With(DoorPart.TrimTop, Make(top, topX, topW, up, (outer.X, up), (right, up), (right - wide, up - high), (outer.X + wide, up - high)))
                    .With(DoorPart.TrimLock, Side(a)).With(DoorPart.TrimHinge, Side(b));
    }

    // срез под 45° рамкой по габариту не показать
    private static PartOutline.Drawing Outline(PartBox part, (double X, double Y)[] corners)
    {
        var c = part.Center;
        var shape = new StreamGeometry();
        using (var g = shape.Open())
            for (int i = 0; i < corners.Length; i++)
            {
                var p = new Point((corners[i].X - c.X) * 1000, (c.Y - corners[i].Y) * 1000);
                if (i == 0) g.BeginFigure(p, true, true);
                else g.LineTo(p, true, true);
            }
        shape.Freeze();
        return new PartOutline.Drawing(shape, shape);
    }
}
