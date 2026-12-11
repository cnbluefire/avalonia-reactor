using System.Numerics;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class CompositionPresenterTests
{
    [Fact]
    public void Present_Writes_Opacity_Transform_And_Cache()
    {
        var visual = new global::Avalonia.Controls.Control();
        var layer = new VisualProperties
        {
            Opacity = 0.5,
            TranslationX = 10, TranslationY = 20,
            CachePolicy = LayerCachePolicy.Bitmap,
        };

        CompositionPresenter.Present(visual, layer);

        Assert.Equal(0.5, visual.Opacity);
        Assert.NotNull(visual.RenderTransform);
        Assert.Equal(10, visual.RenderTransform!.Value.M31);
        Assert.Equal(20, visual.RenderTransform.Value.M32);
        Assert.NotNull(visual.CacheMode);
    }

    [Fact]
    public void Present_Identity_Clears_Transform()
    {
        var visual = new global::Avalonia.Controls.Control();
        CompositionPresenter.Present(visual, new VisualProperties
        {
            TranslationX = 5, TranslationY = 5,
        });

        CompositionPresenter.Present(visual, new VisualProperties());

        Assert.Null(visual.RenderTransform);
    }

    [Fact]
    public void Present_Maps_ScalePivot_To_Relative_Point()
    {
        var visual = new global::Avalonia.Controls.Control();
        CompositionPresenter.Present(visual, new VisualProperties
        {
            ScaleX = 2, ScaleY = 2,
            ScalePivot = new PivotFraction(0.25, 0.75),
        });

        Assert.Equal(0.25, visual.RenderTransformOrigin.Point.X, 3);
        Assert.Equal(0.75, visual.RenderTransformOrigin.Point.Y, 3);
        Assert.Equal(
            global::Avalonia.RelativeUnit.Relative,
            visual.RenderTransformOrigin.Unit);
    }
}
