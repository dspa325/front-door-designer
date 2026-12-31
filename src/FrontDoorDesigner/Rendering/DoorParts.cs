using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Model;

namespace FrontDoorDesigner.Rendering;

/// <summary>Деталь двери, к которой на главном экране подводится линия.</summary>
public enum DoorPart
{
    MainLock, ExtraLock, Latch, MainPlate, ExtraPlate, Handle,
    HingeTop, HingeMiddle, HingeBottom,
    OuterMdf, InnerMdf, Leaf,
    PostLock, PostHinge, PostTop, Sill,
    TrimTop, TrimLock, TrimHinge,
}

/// <summary>Деталь в сцене: имя её компонента в модели, габарит (м, оси сцены) и сетки — по ним рисуется контур.</summary>
public sealed record PartBox(string Component, Rect3D Box, IReadOnlyList<RawMesh> Meshes)
{
    public Point3D Center => new(Box.X + Box.SizeX / 2, Box.Y + Box.SizeY / 2, Box.Z + Box.SizeZ / 2);

    /// <summary>Готовый контур вместо сеток (<see cref="LockShapes"/>); null — снять с сеток.</summary>
    public PartOutline.Drawing? Drawing { get; init; }

    /// <summary>Сетки, что стоят снаружи: у комплекта накладок — наружная половина, без внутренней и стяжных винтов.</summary>
    public IReadOnlyList<RawMesh> FrontHalf => Meshes.Where(m => m.Triangles.Count > 0 && (m.Triangles.Min(p => p.Z) + m.Triangles.Max(p => p.Z)) / 2 > Center.Z + 0.005).ToList();
}

/// <summary>Где на двери стоят детали — по самой модели из SolidWorks, а не по таблице размеров: имена компонентов «Дизайнера»
/// и габариты их сеток. Поэтому линии верны для любой двери и любого замка; детали, которой в двери нет, нет и здесь.</summary>
public sealed class DoorParts
{
    private readonly Dictionary<DoorPart, PartBox> _parts = new();

    public static DoorParts Empty { get; } = new();

    /// <summary>Замок у левого края (как смотрим снаружи).</summary>
    public bool LockOnLeft { get; private init; } = true;

    public int HingeCount { get; private init; }

    public PartBox? this[DoorPart part] => _parts.GetValueOrDefault(part);

    /// <summary>То же, но с другой деталью на этом месте; null — детали нет.</summary>
    public DoorParts With(DoorPart part, PartBox? box)
    {
        var copy = new DoorParts { LockOnLeft = LockOnLeft, HingeCount = HingeCount };
        foreach (var (key, value) in _parts) copy._parts[key] = value;
        if (box is null) copy._parts.Remove(part);
        else copy._parts[part] = box;
        return copy;
    }

    public static DoorParts Of(FittedModel? model)
    {
        if (model is null) return Empty;
        var groups = new Dictionary<DoorPart, List<RawMesh>>();
        var names = new Dictionary<DoorPart, string>();
        void Put(DoorPart part, string name, RawMesh mesh)
        {
            if (!groups.TryGetValue(part, out var list)) groups[part] = list = new List<RawMesh>();
            list.Add(mesh);
            names.TryAdd(part, name);
        }
        var plates = new Dictionary<string, List<RawMesh>>(StringComparer.Ordinal);
        List<RawMesh> hinges = new(), leaf = new(), trims = new();
        foreach (var mesh in model.Meshes)
        {
            if (mesh.Triangles.Count == 0) continue;
            string[] path = mesh.Name.Split('/');
            string top = path[0], own = path.Length > 1 ? path[1] : "";
            bool Starts(string name, string start) => name.StartsWith(start, StringComparison.OrdinalIgnoreCase);
            if (Starts(top, LockChoice.MainComponent)) { if (Starts(own, "Замок")) Put(DoorPart.MainLock, own, mesh); }
            else if (Starts(top, LockChoice.ExtraComponent)) { if (Starts(own, "Замок")) Put(DoorPart.ExtraLock, own, mesh); }
            else if (Starts(top, "Засувка")) { if (Starts(own, "Корпус") || Starts(own, "Ригель") || Starts(own, "Поводок")) Put(DoorPart.Latch, top, mesh); }
            else if (Starts(top, "Комплект-ручок")) Put(DoorPart.Handle, top, mesh);
            else if (Starts(top, "Комплект-SAP") || Starts(top, "S.A.P."))
            {
                if (!plates.TryGetValue(top, out var list)) plates[top] = list = new List<RawMesh>();
                list.Add(mesh);
            }
            else if (Starts(top, "Накладки"))
            {
                if (Starts(own, "Зовнішня")) Put(DoorPart.OuterMdf, own, mesh);
                else if (Starts(own, "Внутрішня")) Put(DoorPart.InnerMdf, own, mesh);
            }
            else if (Starts(top, "Лиштва")) trims.Add(mesh);
            else if (path.Any(p => Starts(p, "Петля"))) hinges.Add(mesh);
            else if (path.Any(p => Starts(p, "Рама")))
            {
                string last = path[^1];
                if (Starts(last, "Стійка-замкова")) Put(DoorPart.PostLock, last, mesh);
                else if (Starts(last, "Стійка-петльова")) Put(DoorPart.PostHinge, last, mesh);
                else if (Starts(last, "Стійка-верхня")) Put(DoorPart.PostTop, last, mesh);
                else if (Starts(last, "Поріг") || Starts(last, "Стійка-нижня")) Put(DoorPart.Sill, last, mesh);
            }
            else if (path.Any(p => p.Contains("Полотно", StringComparison.OrdinalIgnoreCase))) leaf.Add(mesh);
        }

        double? lockX = groups.GetValueOrDefault(DoorPart.MainLock) is { } mainLock ? Center(BoxOf(mainLock)).X
                      : groups.GetValueOrDefault(DoorPart.Handle) is { } handle ? Center(BoxOf(handle)).X
                      : hinges.Count > 0 ? -Center(BoxOf(hinges)).X : null;
        bool lockLeft = lockX is not > 0;

        // металл полотна — самая большая деталь его сборки
        if (leaf.GroupBy(m => m.Name).Select(g => (Name: g.Key, Meshes: g.ToList())).OrderByDescending(g => Face(BoxOf(g.Meshes))).FirstOrDefault() is { Meshes: not null } skin)
            foreach (var mesh in skin.Meshes) Put(DoorPart.Leaf, skin.Name.Split('/')[^1], mesh);

        // лиштва: лежачая — верхняя, стоячие — по сторонам
        foreach (var mesh in trims)
        {
            var box = BoxOf(new[] { mesh });
            Put(box.SizeX > box.SizeY ? DoorPart.TrimTop : Center(box).X < 0 == lockLeft ? DoorPart.TrimLock : DoorPart.TrimHinge, mesh.Name.Split('/')[^1], mesh);
        }

        // накладка — у того замка, чья планка ближе по высоте
        double? mainY = groups.GetValueOrDefault(DoorPart.MainLock) is { } m1 ? Center(BoxOf(m1)).Y : null,
                extraY = groups.GetValueOrDefault(DoorPart.ExtraLock) is { } m2 ? Center(BoxOf(m2)).Y : null;
        foreach (var (name, meshes) in plates)
        {
            double y = Center(BoxOf(meshes)).Y;
            bool extra = extraY is double e && (mainY is not double m || Math.Abs(y - e) < Math.Abs(y - m));
            foreach (var mesh in meshes) Put(extra ? DoorPart.ExtraPlate : DoorPart.MainPlate, name, mesh);
        }

        // петли — по высоте, сверху вниз: просвет больше 8 см — другая петля
        var stacks = new List<List<RawMesh>>();
        double bottom = double.NaN;
        foreach (var mesh in hinges.OrderByDescending(m => BoxOf(new[] { m }) is var b ? b.Y + b.SizeY : 0))
        {
            var box = BoxOf(new[] { mesh });
            if (stacks.Count == 0 || box.Y + box.SizeY < bottom - 0.08) { stacks.Add(new List<RawMesh>()); bottom = box.Y; }
            stacks[^1].Add(mesh);
            bottom = Math.Min(bottom, box.Y);
        }
        for (int i = 0; i < stacks.Count; i++)
        {
            var part = i == 0 ? DoorPart.HingeTop : i == stacks.Count - 1 ? DoorPart.HingeBottom : DoorPart.HingeMiddle;
            foreach (var mesh in stacks[i]) Put(part, "Петля", mesh);
        }

        var result = new DoorParts { LockOnLeft = lockLeft, HingeCount = stacks.Count };
        foreach (var (part, meshes) in groups) result._parts[part] = new PartBox(names[part], BoxOf(meshes), meshes);
        return result;
    }

    /// <summary>Точка детали, от которой идёт линия, м. side — сторона подписи: −1 слева, +1 справа.</summary>
    public Point3D? Anchor(DoorPart part)
    {
        if (this[part] is not { } p) return null;
        var c = p.Center;
        double lockSide = LockOnLeft ? -1 : 1, front = p.Box.Z + p.Box.SizeZ;
        double Edge(double side, double inset) => side < 0 ? p.Box.X + inset : p.Box.X + p.Box.SizeX - inset;
        return part switch
        {
            // замок: торец с планкой — там, где он выходит к раме; ось накладки — её край
            DoorPart.MainLock or DoorPart.ExtraLock or DoorPart.Latch => new Point3D(Edge(lockSide, 0.02), c.Y, c.Z),
            DoorPart.MainPlate or DoorPart.ExtraPlate or DoorPart.Handle => new Point3D(Edge(lockSide, 0.008), c.Y, front),
            DoorPart.OuterMdf => new Point3D(c.X - lockSide * p.Box.SizeX * 0.2, p.Box.Y + p.Box.SizeY * 0.52, front),
            DoorPart.InnerMdf => new Point3D(c.X - lockSide * p.Box.SizeX * 0.2, p.Box.Y + p.Box.SizeY * 0.36, front),
            DoorPart.Leaf => new Point3D(c.X - lockSide * p.Box.SizeX * 0.33, p.Box.Y + p.Box.SizeY * 0.3, front),
            DoorPart.TrimTop or DoorPart.PostTop => new Point3D(c.X - lockSide * p.Box.SizeX * 0.25, c.Y, front),
            DoorPart.TrimHinge => new Point3D(c.X, p.Box.Y + p.Box.SizeY * 0.93, front),
            DoorPart.PostHinge => new Point3D(c.X, p.Box.Y + p.Box.SizeY * 0.4, front),
            DoorPart.Sill => new Point3D(c.X - lockSide * p.Box.SizeX * 0.3, c.Y, front),
            _ => new Point3D(c.X, c.Y, front),
        };
    }

    /// <summary>Подпись со стороны замка: замки, накладки, ручка, замковая стойка; остальное — со стороны петель.</summary>
    public static bool IsLockSide(DoorPart part) => part is DoorPart.MainLock or DoorPart.ExtraLock or DoorPart.Latch or DoorPart.MainPlate or DoorPart.ExtraPlate
        or DoorPart.Handle or DoorPart.PostLock or DoorPart.TrimLock;

    private static Point3D Center(Rect3D box) => new(box.X + box.SizeX / 2, box.Y + box.SizeY / 2, box.Z + box.SizeZ / 2);

    private static double Face(Rect3D box) => box.SizeX * box.SizeY;

    private static Rect3D BoxOf(IEnumerable<RawMesh> meshes)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
        foreach (var mesh in meshes)
            foreach (var p in mesh.Triangles)
            {
                if (p.X < x0) x0 = p.X; if (p.X > x1) x1 = p.X;
                if (p.Y < y0) y0 = p.Y; if (p.Y > y1) y1 = p.Y;
                if (p.Z < z0) z0 = p.Z; if (p.Z > z1) z1 = p.Z;
            }
        return x0 > x1 ? Rect3D.Empty : new Rect3D(x0, y0, z0, x1 - x0, y1 - y0, z1 - z0);
    }
}
