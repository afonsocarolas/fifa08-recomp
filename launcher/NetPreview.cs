using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Fifa08Launcher;

/// <summary>
/// 3D preview of the goal net and its support poles, built from its width, height
/// ("length" in the database) and depth in centimetres. Three handles drag
/// those values; dragging elsewhere turns the camera and the wheel zooms.
/// The shape is an approximation: the game builds the real net in code.
/// </summary>
public sealed class NetPreview : Border
{
    // Allowed ranges while dragging, in centimetres.
    const double Mesh = 0.15;      // net square size, metres
    const double Thread = 0.012;   // net thread thickness
    const double Post = 0.12;      // post and crossbar thickness
    const double HandleRadius = 0.2;

    const double PoleSpread = 0.61;  // the game spreads the poles 2 ft past each post
    const double PoleThickness = 0.06;

    enum Axis { None, Width, Height, Depth, Roof, PoleHeight, PoleBack, Lift }

    readonly Viewport3D view = new() { ClipToBounds = true };
    readonly PerspectiveCamera camera = new() { FieldOfView = 40 };
    readonly ModelVisual3D world = new();
    readonly ModelVisual3D handles = new();
    readonly GeometryModel3D widthHandle = Sphere(Color.FromRgb(0x3B, 0x82, 0xF6));
    readonly GeometryModel3D heightHandle = Sphere(Color.FromRgb(0xF5, 0x9E, 0x0B));
    readonly GeometryModel3D depthHandle = Sphere(Color.FromRgb(0x22, 0xC5, 0x5E));
    readonly GeometryModel3D roofHandle = Sphere(Color.FromRgb(0xA8, 0x55, 0xF7));
    readonly GeometryModel3D poleHeightHandle = Sphere(Color.FromRgb(0xEF, 0x44, 0x44));
    readonly GeometryModel3D poleBackHandle = Sphere(Color.FromRgb(0x06, 0xB6, 0xD4));
    readonly GeometryModel3D liftHandle = Sphere(Color.FromRgb(0xFA, 0xCC, 0x15));

    GoalNetWindow.NetSize? net;
    double yaw = -40, pitch = 14, distance = 15;
    Axis dragAxis;
    Point dragStart;
    int dragStartValue;
    Vector dragScreenPerMetre;

    public NetPreview()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x14, 0x12));
        BorderBrush = (Brush)Application.Current.Resources["Line"];
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        view.Camera = camera;
        view.Children.Add(new ModelVisual3D
        {
            Content = new Model3DGroup
            {
                Children =
                {
                    new AmbientLight(Color.FromRgb(0x70, 0x70, 0x70)),
                    new DirectionalLight(Colors.White, new Vector3D(-0.4, -1, -0.6)),
                },
            },
        });
        view.Children.Add(world);
        var handleGroup = new Model3DGroup();
        handleGroup.Children.Add(widthHandle);
        handleGroup.Children.Add(heightHandle);
        handleGroup.Children.Add(depthHandle);
        handleGroup.Children.Add(roofHandle);
        handleGroup.Children.Add(poleHeightHandle);
        handleGroup.Children.Add(poleBackHandle);
        handleGroup.Children.Add(liftHandle);
        handles.Content = handleGroup;
        view.Children.Add(handles);
        Child = view;
        Cursor = Cursors.SizeAll;
        UpdateCamera();
        Rebuild();
    }

    /// <summary>Shows a net (null clears the preview) and follows its edits.</summary>
    public void Show(GoalNetWindow.NetSize? size)
    {
        if (net != null)
            net.PropertyChanged -= OnNetChanged;
        net = size;
        // Start far enough back to see the whole goal and its poles.
        distance = Math.Clamp(Math.Max(W + 1.2, D + PoleB) * 1.7, 12, 40);
        if (net != null)
            net.PropertyChanged += OnNetChanged;
        Rebuild();
    }

    void OnNetChanged(object? sender, PropertyChangedEventArgs e) => Rebuild();

    double W => (net?.Width ?? 744) / 100.0;
    double H => (net?.Height ?? 250) / 100.0;
    double D => (net?.Depth ?? 229) / 100.0;
    double R => (net?.Roof ?? 198) / 100.0;
    double PoleH => (net?.PoleHeight ?? 91) / 100.0;
    double PoleB => (net?.PoleBack ?? 61) / 100.0;
    double L => (net?.Lift ?? 0) / 100.0;

    /// <summary>A net point raised like the game's box net: more toward the back and the top.</summary>
    Point3D Lifted(double x, double y, double z) =>
        new(x, y + L * Math.Clamp(1.2 * -z / Math.Max(D, 0.01), 0, 1) * (y / Math.Max(H, 0.01)), z);

    /// <summary>x of support pole i (0-3): spread evenly from 2 ft outside one post to the other.</summary>
    double PoleX(int i) => -(W / 2 + PoleSpread) + i * (W + 2 * PoleSpread) / 3;

    void Rebuild()
    {
        double w = W, h = H, d = D, r = R, x0 = -w / 2;
        var group = new Model3DGroup();

        // Pitch with a goal line.
        var pitch = new MeshGeometry3D();
        AddBox(pitch, new Point3D(-12, -0.02, -14), new Point3D(12, 0, 8));
        group.Children.Add(Solid(pitch, Color.FromRgb(0x1F, 0x4D, 0x2E)));
        var line = new MeshGeometry3D();
        AddBox(line, new Point3D(-12, 0, -0.06), new Point3D(12, 0.005, 0.06));
        group.Children.Add(Solid(line, Color.FromRgb(0xE8, 0xEA, 0xED)));

        // Posts and crossbar.
        var frame = new MeshGeometry3D();
        AddBox(frame, new Point3D(x0 - Post, 0, -Post / 2), new Point3D(x0, h + Post, Post / 2));
        AddBox(frame, new Point3D(-x0, 0, -Post / 2), new Point3D(-x0 + Post, h + Post, Post / 2));
        AddBox(frame, new Point3D(x0 - Post, h, -Post / 2), new Point3D(-x0 + Post, h + Post, Post / 2));
        group.Children.Add(Solid(frame, Colors.White));

        // Net: a flat roof back to the roof depth, then the back slopes down
        // to the ground at the full depth; the sides fill the shape in.
        var mesh = new MeshGeometry3D();
        for (double x = x0; x <= -x0 + 1e-6; x += Mesh)
        {
            AddLine(mesh, Lifted(x, h, 0), Lifted(x, h, -r));   // roof
            AddLine(mesh, Lifted(x, h, -r), Lifted(x, 0, -d));  // back
        }
        for (double z = 0; z <= r + 1e-6; z += Mesh)
            AddLine(mesh, Lifted(x0, h, -z), Lifted(-x0, h, -z));  // roof
        double slope = Math.Sqrt(h * h + (d - r) * (d - r));
        for (double s = Mesh; s <= slope + 1e-6; s += Mesh)
        {
            double t = s / slope;
            double py = h * (1 - t), pz = -(r + (d - r) * t);
            AddLine(mesh, Lifted(x0, py, pz), Lifted(-x0, py, pz));          // back
        }
        foreach (double x in new[] { x0, -x0 })
        {
            for (double z = 0; z <= Math.Max(d, r) + 1e-6; z += Mesh)      // sides, upright threads
            {
                // The side is bounded by the back edge from (r, h) down to (d, 0).
                double edge = Math.Abs(d - r) < 1e-6 ? double.MaxValue : h * (d - z) / (d - r);
                double bottom = r > d && z > d ? h - edge : 0;   // overhang: only the top part
                double top = r < d && z > r ? edge : h;          // sloping back: only the low part
                if (top > bottom)
                    AddLine(mesh, Lifted(x, bottom, -z), Lifted(x, top, -z));
            }
            for (double y = 0; y <= h + 1e-6; y += Mesh)                    // sides, level threads
                AddLine(mesh, Lifted(x, y, 0), Lifted(x, y, -(r + (d - r) * (1 - y / h))));
        }
        group.Children.Add(Solid(mesh, Color.FromRgb(0xD8, 0xDC, 0xE0)));

        // Support poles behind the net, each with a rope to the top of the back.
        var poles = new MeshGeometry3D();
        var ropes = new MeshGeometry3D();
        double poleZ = -(d + PoleB), poleTop = h + PoleH;
        for (int i = 0; i < 4; i++)
        {
            double x = PoleX(i);
            AddBox(poles, new Point3D(x - PoleThickness / 2, 0, poleZ - PoleThickness / 2),
                   new Point3D(x + PoleThickness / 2, poleTop, poleZ + PoleThickness / 2));
            AddLine(ropes, new Point3D(x, poleTop, poleZ), Lifted(Math.Clamp(x, x0, -x0), h, -r), 0.02);
        }
        group.Children.Add(Solid(poles, Color.FromRgb(0x8A, 0x94, 0xA3)));
        group.Children.Add(Solid(ropes, Color.FromRgb(0xB8, 0xC0, 0xCC)));
        world.Content = group;

        widthHandle.Transform = new TranslateTransform3D(-x0 + Post + HandleRadius, h / 2, 0);
        heightHandle.Transform = new TranslateTransform3D(0, h + Post + HandleRadius, 0);
        depthHandle.Transform = new TranslateTransform3D(0, HandleRadius, -d - HandleRadius);
        // The roof's back edge is where the ropes hold the net: the handle sits on a rope's end.
        var attach = Lifted(Math.Clamp(PoleX(1), x0, -x0), h, -r);
        roofHandle.Transform = new TranslateTransform3D(attach.X, attach.Y + HandleRadius, attach.Z);
        var liftTop = Lifted(0, h, -r);
        liftHandle.Transform = new TranslateTransform3D(0, liftTop.Y + HandleRadius * 2, liftTop.Z);
        poleHeightHandle.Transform = new TranslateTransform3D(PoleX(1), poleTop + HandleRadius, poleZ);
        poleBackHandle.Transform = new TranslateTransform3D(PoleX(1), HandleRadius, poleZ - HandleRadius);
        UpdateCamera();
    }

    void UpdateCamera()
    {
        var target = new Point3D(0, H / 2, -D / 2);
        double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
        var offset = new Vector3D(Math.Cos(p) * Math.Sin(y), Math.Sin(p), Math.Cos(p) * Math.Cos(y)) * distance;
        camera.Position = target + offset;
        camera.LookDirection = -offset;
        camera.UpDirection = new Vector3D(0, 1, 0);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        dragStart = e.GetPosition(view);
        dragAxis = Axis.None;
        if (net != null && HandleAt(dragStart) is GeometryModel3D handle)
        {
            var back = new Vector3D(0, 0, -1);
            var up = new Vector3D(0, 1, 0);
            (dragAxis, dragStartValue, Vector3D direction, Point3D origin) =
                handle == widthHandle ? (Axis.Width, net.Width, new Vector3D(1, 0, 0), new Point3D(W / 2, H / 2, 0))
                : handle == heightHandle ? (Axis.Height, net.Height, up, new Point3D(0, H, 0))
                : handle == depthHandle ? (Axis.Depth, net.Depth, back, new Point3D(0, 0, -D))
                : handle == roofHandle ? (Axis.Roof, net.Roof, back, new Point3D(Math.Clamp(PoleX(1), -W / 2, W / 2), H, -R))
                : handle == liftHandle ? (Axis.Lift, net.Lift, up, Lifted(0, H, -R))
                : handle == poleHeightHandle ? (Axis.PoleHeight, net.PoleHeight, up, new Point3D(PoleX(1), H + PoleH, -D - PoleB))
                : (Axis.PoleBack, net.PoleBack, back, new Point3D(PoleX(1), 0, -D - PoleB));
            // How far the mouse moves on screen per metre along the handle's axis.
            if (dragAxis != Axis.None && Project(origin) is Point a && Project(origin + direction) is Point b)
                dragScreenPerMetre = b - a;
            else
                dragAxis = Axis.None;
        }
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured)
            return;
        Point now = e.GetPosition(view);
        Vector delta = now - dragStart;
        if (dragAxis == Axis.None)
        {
            yaw -= delta.X * 0.4;
            pitch = Math.Clamp(pitch + delta.Y * 0.3, 2, 80);
            dragStart = now;
            UpdateCamera();
            return;
        }
        double lengthSquared = dragScreenPerMetre.LengthSquared;
        if (lengthSquared < 1)
            return;
        double metres = Vector.Multiply(delta, dragScreenPerMetre) / lengthSquared;
        // Width grows on both sides, so the handle moves half as far.
        int cm = dragStartValue + (int)Math.Round(metres * (dragAxis == Axis.Width ? 200 : 100));
        switch (dragAxis)
        {
            case Axis.Width: net!.Width = cm; break;      // NetSize keeps each value in range
            case Axis.Height: net!.Height = cm; break;
            case Axis.Depth: net!.Depth = cm; break;
            case Axis.Roof: net!.Roof = cm; break;
            case Axis.PoleHeight: net!.PoleHeight = cm; break;
            case Axis.PoleBack: net!.PoleBack = cm; break;
            case Axis.Lift: net!.Lift = cm; break;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        dragAxis = Axis.None;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        distance = Math.Clamp(distance * (e.Delta > 0 ? 0.9 : 1.1), 5, 40);
        UpdateCamera();
        e.Handled = true;
    }

    /// <summary>The handle under a point, even when net threads are in front of it.</summary>
    GeometryModel3D? HandleAt(Point p)
    {
        GeometryModel3D? found = null;
        VisualTreeHelper.HitTest(view, null, result =>
        {
            if (result is RayMeshGeometry3DHitTestResult hit &&
                hit.ModelHit is GeometryModel3D model && ((Model3DGroup)handles.Content).Children.Contains(model))
            {
                found = (GeometryModel3D)hit.ModelHit;
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        return found;
    }

    Point? Project(Point3D p) =>
        world.TransformToAncestor(view) is GeneralTransform3DTo2D t && t.TryTransform(p, out Point result)
            ? result : null;

    static GeometryModel3D Solid(MeshGeometry3D mesh, Color color)
    {
        mesh.Freeze();
        return new GeometryModel3D(mesh, new DiffuseMaterial(new SolidColorBrush(color)))
        {
            BackMaterial = new DiffuseMaterial(new SolidColorBrush(color)),
        };
    }

    static GeometryModel3D Sphere(Color color)
    {
        var mesh = new MeshGeometry3D();
        const int rings = 10, segments = 16;
        for (int r = 0; r <= rings; r++)
        {
            double phi = Math.PI * r / rings;
            for (int s = 0; s <= segments; s++)
            {
                double theta = 2 * Math.PI * s / segments;
                mesh.Positions.Add(new Point3D(HandleRadius * Math.Sin(phi) * Math.Cos(theta),
                                               HandleRadius * Math.Cos(phi),
                                               HandleRadius * Math.Sin(phi) * Math.Sin(theta)));
            }
        }
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int a = r * (segments + 1) + s, b = a + segments + 1;
                mesh.TriangleIndices.Add(a); mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(a + 1);
                mesh.TriangleIndices.Add(a + 1); mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(b + 1);
            }
        mesh.Freeze();
        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
        material.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(0x60, color.R, color.G, color.B))));
        return new GeometryModel3D(mesh, material);
    }

    /// <summary>A thin square bar between two points (a net thread or a rope), at any angle.</summary>
    static void AddLine(MeshGeometry3D mesh, Point3D a, Point3D b, double thickness = Thread)
    {
        Vector3D along = b - a;
        if (along.Length < 1e-9)
            return;
        along.Normalize();
        Vector3D side = Vector3D.CrossProduct(along, Math.Abs(along.Y) < 0.9 ? new Vector3D(0, 1, 0) : new Vector3D(1, 0, 0));
        side.Normalize();
        Vector3D other = Vector3D.CrossProduct(along, side);
        side *= thickness / 2;
        other *= thickness / 2;
        int i = mesh.Positions.Count;
        for (int c = 0; c < 8; c++)
            mesh.Positions.Add(((c & 1) != 0 ? b : a) + ((c & 2) != 0 ? side : -side) + ((c & 4) != 0 ? other : -other));
        AddFaces(mesh, i);
    }

    static void AddBox(MeshGeometry3D mesh, Point3D min, Point3D max)
    {
        int i = mesh.Positions.Count;
        for (int c = 0; c < 8; c++)
            mesh.Positions.Add(new Point3D((c & 1) != 0 ? max.X : min.X, (c & 2) != 0 ? max.Y : min.Y,
                                           (c & 4) != 0 ? max.Z : min.Z));
        AddFaces(mesh, i);
    }

    /// <summary>The 12 triangles of a box whose 8 corners start at index i (bits 0, 1, 2 pick the x, y, z side).</summary>
    static void AddFaces(MeshGeometry3D mesh, int i)
    {
        int[] faces = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
        for (int f = 0; f < 24; f += 4)
        {
            mesh.TriangleIndices.Add(i + faces[f]); mesh.TriangleIndices.Add(i + faces[f + 1]); mesh.TriangleIndices.Add(i + faces[f + 2]);
            mesh.TriangleIndices.Add(i + faces[f]); mesh.TriangleIndices.Add(i + faces[f + 2]); mesh.TriangleIndices.Add(i + faces[f + 3]);
        }
    }
}
