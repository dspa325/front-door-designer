using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Положение полотна в сетках из SolidWorks. Модель может быть сохранена с открытым полотном, а сцена считает дверь закрытой:
/// по закрытой двери ищутся стороны накладок (линии стыков, дерево), габарит и посадка в проём. Поэтому сетки сразу после чтения
/// приводятся к закрытой двери — полотно и всё, что на нём, доворачивается вокруг оси петель в плоскость рамы (23.12.2026: модель
/// сохранена с полотном на 44° — линии внутренней накладки шли сквозь наружную, дерево ложилось клином, ванночки висели в проёме).</summary>
public static class LeafPose
{
    /// <param name="Meshes">сетки с закрытым полотном</param>
    /// <param name="TurnedDeg">на сколько довернули (0 — полотно и так закрыто или его положение не определить)</param>
    /// <param name="OnLeaf">сколько сеток довернуто вместе с полотном</param>
    /// <param name="BackOnFrame">детали рамы, которые открытое полотно унесло с собой, — возвращены в раму</param>
    public sealed record Result(IReadOnlyList<RawMesh> Meshes, double TurnedDeg, int OnLeaf, IReadOnlyList<string> BackOnFrame);

    /// <param name="knownOpenDeg">угол полотна по модели (предел «Відкривання»), °; NaN — не известен, тогда угол берётся по граням
    /// полотна (за 90° по граням он не различается)</param>
    public static Result Close(IReadOnlyList<RawMesh> meshes, double knownOpenDeg = double.NaN)
    {
        var same = new Result(meshes, 0, 0, Array.Empty<string>());
        if (double.IsFinite(knownOpenDeg) && Math.Abs(knownOpenDeg) < 0.5) return same;
        var plates = meshes.Where(m => m.Triangles.Count > 0 && m.Name.Contains("Полотн", StringComparison.OrdinalIgnoreCase)).ToList();
        var frameParts = meshes.Where(m => m.Triangles.Count > 0 && DoorSceneBuilder.InFrameAssembly(m.Name)).ToList();
        var hinges = DoorSceneBuilder.HingeAxisParts(meshes.Where(m => m.Triangles.Count > 0), m => m.Name).Select(Bounds).ToList();
        if (plates.Count == 0 || frameParts.Count == 0 || hinges.Count == 0) return same;

        var frame = Bounds(frameParts);
        var axis = LeafSwing.From(Bounds(plates), hinges, hingeOnLeft: false, outward: true).Center;
        // закрытое полотно стоит вдоль рамы: рама вдоль X — нормали полотна по Z (угол 0), вдоль Z — по X (90°)
        double target = frame.SizeX >= frame.SizeZ ? 0 : 90;
        double yaw = LeafSwing.YawOf(plates.SelectMany(m => m.Triangles).ToList());
        static double Off(double degrees) => Math.Abs(Math.IEEERemainder(degrees, 180));   // расхождение плоскостей, 0…90°
        double turn = Math.IEEERemainder(target - yaw, 180);
        if (double.IsFinite(knownOpenDeg))
        {
            // угол известен точно, а знак поворота — нет: тот, после которого полотно встаёт вдоль рамы
            double plus = Off(yaw + knownOpenDeg - target), minus = Off(yaw - knownOpenDeg - target);
            if (Math.Min(plus, minus) < 5) turn = plus <= minus ? knownOpenDeg : -knownOpenDeg;
        }
        if (Math.Abs(turn) <= 1) return same;

        var close = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), turn), axis);
        var leaf = Rect3D.Empty;   // закрытое полотно
        foreach (var plate in plates)
            foreach (var p in plate.Triangles) leaf.Union(close.Transform(p));

        // на полотне — то, что после поворота лежит в границах закрытого полотна (накладки, замки, ручка); по глубине — с запасом
        const double tol = 0.02, reach = 0.2;
        bool OnLeaf(RawMesh m)
        {
            if (DoorSceneBuilder.StaysOnFrame(m.Name)) return false;
            if (DoorSceneBuilder.InLeafAssembly(m.Name)) return true;
            var b = Rect3D.Empty;
            foreach (var p in m.Triangles) b.Union(close.Transform(p));
            bool alongX = target == 0;
            double b0 = alongX ? b.X : b.Z, b1 = b0 + (alongX ? b.SizeX : b.SizeZ), l0 = alongX ? leaf.X : leaf.Z, l1 = l0 + (alongX ? leaf.SizeX : leaf.SizeZ);
            double d0 = alongX ? b.Z : b.X, d1 = d0 + (alongX ? b.SizeZ : b.SizeX), t0 = alongX ? leaf.Z : leaf.X, t1 = t0 + (alongX ? leaf.SizeZ : leaf.SizeX);
            return b0 >= l0 - tol && b1 <= l1 + tol && b.Y >= leaf.Y - tol && b.Y + b.SizeY <= leaf.Y + leaf.SizeY + tol &&
                   d1 >= t0 - reach && d0 <= t1 + reach;
        }

        var result = new List<RawMesh>(meshes.Count);
        var back = new List<string>();
        int onLeaf = 0;
        foreach (var m in meshes)
        {
            if (m.Triangles.Count == 0) { result.Add(m); continue; }
            bool turnIt = OnLeaf(m);
            if (turnIt) onLeaf++;
            else if (DoorSceneBuilder.StaysOnFrame(m.Name) && !DoorSceneBuilder.InFrameAssembly(m.Name))
            {
                var c = Center(Bounds(m));
                if (CarriedByOpenLeaf(frame, c, close.Transform(c))) { turnIt = true; back.Add(m.Name); }
            }
            result.Add(turnIt ? m with { Triangles = m.Triangles.Select(close.Transform).ToList() } : m);
        }
        return new Result(result, turn, onLeaf, back);
    }

    /// <summary>Деталь рамы, которую открытое в модели полотно «унесло» с собой: в положении модели она вне рамы, а поворот,
    /// закрывающий полотно, ставит её в раму. Так стоят ванночки и эксцентрик замков: сборка замка в модели жёсткая и едет с полотном,
    /// а их место — в замковой стойке. near — допуск у границ рамы, м.</summary>
    public static bool CarriedByOpenLeaf(Rect3D frame, Point3D inModel, Point3D closed, double near = 0.03)
    {
        bool Inside(Point3D p) => p.X >= frame.X - near && p.X <= frame.X + frame.SizeX + near &&
                                  p.Y >= frame.Y - near && p.Y <= frame.Y + frame.SizeY + near &&
                                  p.Z >= frame.Z - near && p.Z <= frame.Z + frame.SizeZ + near;
        return !frame.IsEmpty && !Inside(inModel) && Inside(closed);
    }

    private static Point3D Center(Rect3D b) => new(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);

    private static Rect3D Bounds(RawMesh mesh)
    {
        var box = Rect3D.Empty;
        foreach (var p in mesh.Triangles) box.Union(p);
        return box;
    }

    private static Rect3D Bounds(IEnumerable<RawMesh> meshes)
    {
        var box = Rect3D.Empty;
        foreach (var mesh in meshes) box.Union(Bounds(mesh));
        return box;
    }
}
