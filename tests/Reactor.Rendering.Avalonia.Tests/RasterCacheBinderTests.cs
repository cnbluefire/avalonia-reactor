using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class RasterCacheBinderTests
{
    [Fact]
    public void Bitmap_Policy_Sets_BitmapCache()
    {
        var visual = new global::Avalonia.Controls.Control();

        RasterCacheBinder.Bind(visual, LayerCachePolicy.Bitmap);

        Assert.NotNull(visual.CacheMode);
    }

    [Fact]
    public void None_Policy_Clears_Cache()
    {
        var visual = new global::Avalonia.Controls.Control();
        RasterCacheBinder.Bind(visual, LayerCachePolicy.Bitmap);

        RasterCacheBinder.Bind(visual, LayerCachePolicy.None);

        Assert.Null(visual.CacheMode);
    }
}
