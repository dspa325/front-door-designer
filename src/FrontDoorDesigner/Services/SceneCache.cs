using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FrontDoorDesigner.Rendering;

namespace FrontDoorDesigner.Services;

/// <summary>Сохранённая сцена типа двери — для мгновенного показа (24.12.2026): чтение модели из SolidWorks — 8–10 с, а дверь
/// с прошлого раза чаще всего та же. Прочитанная сцена пишется на диск; при следующем открытии типа она показывается сразу,
/// чтение из SolidWorks идёт следом и заменяет её, если модель изменилась (сравнение — по отпечатку сцены).</summary>
public static class SceneCache
{
    private const int Version = 2;   // 2 — с покраской граней рамы

    /// <param name="Model">сцена типа, посаженная в проём (как после ModelFitter.Fit)</param>
    /// <param name="WidthMm">монтажный размер двери в модели</param>
    public sealed record Entry(FittedModel Model, int WidthMm, int HeightMm, bool DoorOpen, string Hash);

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrontDoorDesigner", "scene-cache");

    /// <summary>Файл сцены для типа type документа document.</summary>
    public static string FileFor(string document, string type) =>
        Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(document + "|" + type)))[..20] + ".scene");

    /// <summary>Отпечаток сцены: имена, цвета, картинки и геометрия (каждая 8-я точка, до 0,01 мм) — одинаковый у одинаковых сцен.</summary>
    public static string HashOf(FittedModel model)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[12];
        void Add(double x, double y, double z)
        {
            BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), (int)Math.Round(x * 1e5));
            BitConverter.TryWriteBytes(buffer.AsSpan(4, 4), (int)Math.Round(y * 1e5));
            BitConverter.TryWriteBytes(buffer.AsSpan(8, 4), (int)Math.Round(z * 1e5));
            hash.AppendData(buffer);
        }
        Add(model.WidthMm, model.HeightMm, model.DepthMm);
        foreach (var mesh in model.Meshes)
        {
            hash.AppendData(Encoding.UTF8.GetBytes($"{mesh.Name}|{mesh.Color}|{mesh.Opacity:0.###}|{mesh.Picture}|{mesh.Oriented}|{mesh.Triangles.Count}|{mesh.Bare?.Count(b => b) ?? -1}"));
            for (int i = 0; i < mesh.Triangles.Count; i += 8) Add(mesh.Triangles[i].X, mesh.Triangles[i].Y, mesh.Triangles[i].Z);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static void Save(string file, Entry entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        using (var stream = new GZipStream(File.Create(temp), CompressionLevel.Fastest))
        using (var w = new BinaryWriter(stream, Encoding.UTF8))
        {
            w.Write(Version);
            w.Write(entry.Hash);
            w.Write(entry.WidthMm); w.Write(entry.HeightMm); w.Write(entry.DoorOpen);
            w.Write(entry.Model.WidthMm); w.Write(entry.Model.HeightMm); w.Write(entry.Model.DepthMm);
            w.Write(entry.Model.Meshes.Count);
            foreach (var mesh in entry.Model.Meshes)
            {
                w.Write(mesh.Name);
                w.Write(mesh.Color.A); w.Write(mesh.Color.R); w.Write(mesh.Color.G); w.Write(mesh.Color.B);
                w.Write(mesh.Opacity);
                w.Write(mesh.Oriented);
                w.Write(mesh.Picture ?? "");
                w.Write(mesh.Bare is null ? -1 : mesh.Bare.Count);
                if (mesh.Bare is not null) foreach (bool bare in mesh.Bare) w.Write(bare);
                w.Write(mesh.Triangles.Count);
                foreach (var p in mesh.Triangles) { w.Write((float)p.X); w.Write((float)p.Y); w.Write((float)p.Z); }
                // покраска граней рамы: её расчёт — секунды, поэтому сохраняется готовой
                var painting = DoorSceneBuilder.PaintingOf(mesh);
                w.Write(painting is not null);
                if (painting is { } sides)
                    foreach (var list in new[] { sides.Painted, sides.Bare })
                    {
                        w.Write(list.Count);
                        foreach (var p in list) { w.Write((float)p.X); w.Write((float)p.Y); w.Write((float)p.Z); }
                    }
            }
        }
        File.Move(temp, file, overwrite: true);   // целый файл или прежний — без половины
    }

    /// <summary>Сохранённая сцена; null — её нет, она другой версии или не читается.</summary>
    public static Entry? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
            using var r = new BinaryReader(new BufferedStream(stream, 1 << 16), Encoding.UTF8);
            if (r.ReadInt32() != Version) return null;
            string hash = r.ReadString();
            int width = r.ReadInt32(), height = r.ReadInt32();
            bool open = r.ReadBoolean();
            double modelWidth = r.ReadDouble(), modelHeight = r.ReadDouble(), modelDepth = r.ReadDouble();
            int count = r.ReadInt32();
            var meshes = new List<RawMesh>(count);
            for (int m = 0; m < count; m++)
            {
                string name = r.ReadString();
                var color = Color.FromArgb(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
                double opacity = r.ReadDouble();
                bool oriented = r.ReadBoolean();
                string picture = r.ReadString();
                int bareCount = r.ReadInt32();
                bool[]? bare = bareCount < 0 ? null : new bool[bareCount];
                for (int i = 0; i < bareCount; i++) bare![i] = r.ReadBoolean();
                int points = r.ReadInt32();
                var triangles = new Point3D[points];
                for (int i = 0; i < points; i++) triangles[i] = new Point3D(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var mesh = new RawMesh(name, triangles, color, opacity, bare, oriented, picture.Length > 0 ? picture : null);
                meshes.Add(mesh);
                if (r.ReadBoolean())
                {
                    var sides = new List<Point3D>[2];
                    for (int k = 0; k < 2; k++)
                    {
                        int n = r.ReadInt32();
                        sides[k] = new List<Point3D>(n);
                        for (int i = 0; i < n; i++) sides[k].Add(new Point3D(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                    }
                    DoorSceneBuilder.RememberPainting(mesh, sides[0], sides[1]);
                }
            }
            return new Entry(new FittedModel(meshes, modelWidth, modelHeight, modelDepth), width, height, open, hash);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
