using System;
using System.Numerics;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class LayoutCoordinatesTests
{
    private static void Layout(Node root, double width, double height)
    {
        root.Measure(Constraints.Tight(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void PositionInRoot_Includes_Layer_Transform()
    {
        var child = new FixedNode(new Size(20, 20));
        child.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(5, 7),
        });
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 100, 100);

        Assert.Equal(new Point(0, 0), root.Coordinates.PositionInParent);
        Assert.Equal(new Point(5, 7), child.Coordinates.PositionInRoot);
        Assert.Equal(Point.Zero, child.Coordinates.PositionInParent);
    }

    [Fact]
    public void WindowToLocal_Inverts_Nested_Transforms()
    {
        var child = new FixedNode(new Size(10, 10));
        child.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(20, 0),
        });

        var parent = new ContainerNode(new BoxLayout()).Add(child);
        parent.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(100, 0),
        });

        var root = new ContainerNode(new BoxLayout()).Add(parent);
        Layout(root, 200, 100);

        var local = child.Coordinates.WindowToLocal(new Point(130, 10));

        Assert.NotNull(local);
        Assert.Equal(10, local!.Value.X, 3);
        Assert.Equal(10, local.Value.Y, 3);
    }

    [Fact]
    public void LocalPositionOf_Maps_Between_Coordinate_Systems()
    {
        var first = new FixedNode(new Size(10, 10));
        first.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(50, 20),
        });

        var second = new FixedNode(new Size(10, 10));
        second.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(10, 5),
        });

        var root = new ContainerNode(new BoxLayout()).Add(first, second);
        Layout(root, 100, 100);

        // first 本地 (1,2) 在根坐标里是 (51,22)，再映射到 second 本地。
        var mapped = second.Coordinates.LocalPositionOf(first.Coordinates, new Point(1, 2));

        Assert.NotNull(mapped);
        Assert.Equal(41, mapped!.Value.X, 3);
        Assert.Equal(17, mapped.Value.Y, 3);
    }

    [Fact]
    public void LocalBoundingBoxOf_Rotation_Returns_Axis_Aligned_Box()
    {
        var child = new FixedNode(new Size(40, 20));
        child.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateRotation(MathF.PI / 2),
        });
        var root = new ContainerNode(new PlaceAtPolicy(10, 10)).Add(child);
        Layout(root, 200, 200);

        var bounds = root.Coordinates.LocalBoundingBoxOf(child.Coordinates, clipBounds: false);

        // 围绕中心 (20,10) 旋转 90°，四个角落到 (40,0)、(40,40)、(20,40)、(20,0)。
        Assert.Equal(20, bounds.X, 3);
        Assert.Equal(0, bounds.Y, 3);
        Assert.Equal(20, bounds.Width, 3);
        Assert.Equal(40, bounds.Height, 3);
    }

    [Fact]
    public void LocalBoundingBoxOf_Clips_To_Local_Layout_Bounds()
    {
        var child = new FixedNode(new Size(40, 20));
        child.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateRotation(MathF.PI / 2),
        });
        var root = new ContainerNode(new PlaceAtPolicy(10, 10)).Add(child);
        Layout(root, 200, 200);

        var bounds = root.Coordinates.LocalBoundingBoxOf(child.Coordinates, clipBounds: true);

        Assert.Equal(20, bounds.X, 3);
        Assert.Equal(20, bounds.Width, 3);
    }

    [Fact]
    public void TransformFrom_Maps_Source_Local_To_Target_Local()
    {
        var child = new FixedNode(new Size(10, 10));
        child.Modifiers.Add(new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(20, 30),
        });
        var root = new ContainerNode(new PlaceAtPolicy(5, 7)).Add(child);
        Layout(root, 100, 100);

        var toRoot = root.Coordinates.TransformFrom(child.Coordinates);

        Assert.NotNull(toRoot);
        var origin = Vector2.Transform(Vector2.Zero, toRoot!.Value);
        Assert.Equal(25, origin.X, 3);
        Assert.Equal(37, origin.Y, 3);
    }

    [Fact]
    public void Singular_Transform_Has_No_Root_To_Local_Matrix()
    {
        var node = new FixedNode(new Size(10, 10));
        node.Modifiers.Add(new GraphicsLayer { Transform = Matrix3x2.CreateScale(0, 1) });
        Layout(node, 10, 10);

        Assert.Null(node.Coordinates.RootToLocalMatrix);
        Assert.Null(node.Coordinates.WindowToLocal(new Point(1, 1)));
    }

    [Fact]
    public void Coordinates_From_Different_Roots_Cannot_Be_Mapped()
    {
        var first = new FixedNode(new Size(10, 10));
        var second = new FixedNode(new Size(10, 10));
        Layout(first, 10, 10);
        Layout(second, 10, 10);

        Assert.Null(first.Coordinates.LocalPositionOf(second.Coordinates, Point.Zero));
        Assert.Null(first.Coordinates.TransformFrom(second.Coordinates));
    }
}
