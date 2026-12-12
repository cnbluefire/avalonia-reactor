using System;
using System.Numerics;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class CompositionTransformMapperTests
{
    static CompositionTransformMapperTests() => TestPlatform.Initialize();
    [Fact]
    public void Apply_Maps_Translation()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();

        CompositionTransformMapper.Apply(Matrix3x2.CreateTranslation(10, 20), visual);

        Assert.Equal(10, visual.Translation.X, 3);
        Assert.Equal(20, visual.Translation.Y, 3);
        Assert.Equal(1, visual.Scale.X, 3);
        Assert.Equal(1, visual.Scale.Y, 3);
        Assert.Equal(0, visual.RotationAngle, 3);
        });
    }

    [Fact]
    public void Apply_Maps_Scale()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();

        CompositionTransformMapper.Apply(Matrix3x2.CreateScale(2, 3), visual);

        Assert.Equal(2, visual.Scale.X, 3);
        Assert.Equal(3, visual.Scale.Y, 3);
        Assert.Equal(0, visual.RotationAngle, 3);
        });
    }

    [Fact]
    public void Apply_Maps_Rotation()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();

        CompositionTransformMapper.Apply(Matrix3x2.CreateRotation(MathF.PI / 4), visual);

        Assert.Equal(1, visual.Scale.X, 3);
        Assert.Equal(1, visual.Scale.Y, 3);
        Assert.Equal(Math.PI / 4, visual.RotationAngle, 3);
        });
    }

    [Fact]
    public void Apply_Maps_Combined_Scale_Rotation_Translation()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        var matrix = Matrix3x2.CreateScale(2) *
                     Matrix3x2.CreateRotation(MathF.PI / 4) *
                     Matrix3x2.CreateTranslation(10, 20);

        CompositionTransformMapper.Apply(matrix, visual);

        Assert.Equal(2, visual.Scale.X, 3);
        Assert.Equal(2, visual.Scale.Y, 3);
        Assert.Equal(Math.PI / 4, visual.RotationAngle, 3);
        Assert.Equal(10, visual.Translation.X, 3);
        Assert.Equal(20, visual.Translation.Y, 3);
        });
    }

    [Fact]
    public void Apply_Rejects_Skew()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        var skew = new Matrix3x2(1, 0, 0.5f, 1, 0, 0);

        Assert.Throws<NotSupportedException>(() => CompositionTransformMapper.Apply(skew, visual));
        });
    }

    [Fact]
    public void Apply_Rejects_Zero_X_Scale()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();

        Assert.Throws<NotSupportedException>(
            () => CompositionTransformMapper.Apply(Matrix3x2.CreateScale(0, 1), visual));
        });
    }

    [Fact]
    public void Reset_Clears_All_Transform_Properties()
    {
        TestComposition.Run(() => {
        var visual = TestComposition.Compositor.CreateContainerVisual();
        CompositionTransformMapper.Apply(
            Matrix3x2.CreateScale(2) * Matrix3x2.CreateTranslation(5, 6), visual);

        CompositionTransformMapper.Reset(visual);

        Assert.Equal(1, visual.Scale.X, 3);
        Assert.Equal(1, visual.Scale.Y, 3);
        Assert.Equal(0, visual.RotationAngle, 3);
        Assert.Equal(0, visual.Translation.X, 3);
        Assert.Equal(0, visual.Translation.Y, 3);
        });
    }
}
