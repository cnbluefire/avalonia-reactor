using System.Numerics;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class VisualPropertiesTests
{
    [Fact]
    public void Multiple_Declarations_Merge_By_Field_Later_Wins()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(
            Modifier.Empty
                .Opacity(0.5)
                .Scale(2)
                .Opacity(0.8));

        var props = node.VisualProperties;
        Assert.NotNull(props);
        Assert.Equal(0.8, props!.Opacity, 3);
        Assert.Equal(2, props.ScaleX, 3);
        Assert.Equal(2, props.ScaleY, 3);
        Assert.Equal(0, props.TranslationX, 3);
        Assert.Equal(PivotFraction.Center, props.ScalePivot);
    }

    [Fact]
    public void Unset_VisualProperties_Is_Null()
    {
        var node = new ContainerNode(new BoxLayout());
        Assert.Null(node.VisualProperties);
    }

    [Fact]
    public void TransformMatrix_Scale_About_Default_Center()
    {
        var props = new VisualProperties { ScaleX = 2, ScaleY = 2 };
        var matrix = props.GetTransformMatrix(new Size(20, 10));

        // 中心 (10,5) 不动，左上角 (-10,-5)，右下角 (30,15)。
        AssertPoint(10, 5, Vector2.Transform(new Vector2(10, 5), matrix));
        AssertPoint(-10, -5, Vector2.Transform(new Vector2(0, 0), matrix));
        AssertPoint(30, 15, Vector2.Transform(new Vector2(20, 10), matrix));
    }

    [Fact]
    public void TransformMatrix_Rotation_About_TopLeft()
    {
        var props = new VisualProperties
        {
            Rotation = System.Math.PI / 2,
            RotationPivot = PivotFraction.TopLeft,
        };
        var matrix = props.GetTransformMatrix(new Size(40, 20));

        // 行向量约定下 CreateRotation(π/2)：(x,y) -> (-y, x)。
        AssertPoint(0, 10, Vector2.Transform(new Vector2(10, 0), matrix));
        AssertPoint(0, 0, Vector2.Transform(Vector2.Zero, matrix));
    }

    [Fact]
    public void TransformMatrix_Dual_Pivots_Scale_Then_Rotation()
    {
        var props = new VisualProperties
        {
            ScaleX = 2,
            ScaleY = 2,
            ScalePivot = PivotFraction.Center,
            Rotation = System.Math.PI / 2,
            RotationPivot = PivotFraction.TopLeft,
        };
        var matrix = props.GetTransformMatrix(new Size(20, 10));

        // 中心 (10,5)：缩放绕中心不动，再绕左上角转 90° -> (-5,10)。
        AssertPoint(-5, 10, Vector2.Transform(new Vector2(10, 5), matrix));
    }

    static void AssertPoint(float expectedX, float expectedY, Vector2 actual)
    {
        Assert.Equal(expectedX, actual.X, 3);
        Assert.Equal(expectedY, actual.Y, 3);
    }
}
