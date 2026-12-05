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
        var layer = new GraphicsLayer
        {
            Opacity = 0.5,
            Transform = Matrix3x2.CreateTranslation(10, 20),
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
        CompositionPresenter.Present(visual, new GraphicsLayer
        {
            Transform = Matrix3x2.CreateTranslation(5, 5),
        });

        CompositionPresenter.Present(visual, new GraphicsLayer());

        Assert.Null(visual.RenderTransform);
    }
}
