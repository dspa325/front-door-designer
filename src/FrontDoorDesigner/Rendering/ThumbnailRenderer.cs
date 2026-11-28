using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace FrontDoorDesigner.Rendering;

/// <summary>Миниатюра модели для карточки типа: тот же меш, что в сцене, строго вид спереди (снаружи),
/// светлый фон карточки. Рендерится вне экрана (RenderTargetBitmap), вызывать из UI-потока.</summary>
public static class ThumbnailRenderer
{
    public static BitmapSource Render(FittedModel model, int width = 300, int height = 300)
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(90, 90, 88)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(225, 218, 205), new Vector3D(0.4, -0.5, -1)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(90, 96, 104), new Vector3D(-0.6, -0.2, -0.5)));
        foreach (var mesh in model.Meshes)
        {
            var builder = new MeshBuilder();
            builder.AddTriangles(mesh.Triangles);
            if (builder.TriangleCount == 0) continue;
            var material = new DiffuseMaterial(new SolidColorBrush(mesh.Color) { Opacity = mesh.Opacity });
            group.Children.Add(new GeometryModel3D(builder.ToMesh(), material) { BackMaterial = material });
        }

        double h = model.HeightMm / 1000, w = model.WidthMm / 1000;
        const double fov = 30;
        double tan = Math.Tan(fov / 2 * Math.PI / 180);
        double distance = Math.Max(h * 0.62 / tan, w * 0.75 / tan);
        var target = new Point3D(0, h / 2, 0);
        var position = new Point3D(0, h / 2, distance);

        var viewport = new Viewport3D
        {
            Camera = new PerspectiveCamera(position, target - position, new Vector3D(0, 1, 0), fov),
        };
        viewport.Children.Add(new ModelVisual3D { Content = group });
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF1, 0xEF)), Child = viewport };
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        bitmap.Freeze();
        return bitmap;
    }
}
