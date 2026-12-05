using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class GeometryTests
{
    [Fact]
    public void Rect_Contains_And_Intersects()
    {
        var outer = new Rect(10, 20, 100, 50);
        var inner = new Rect(20, 30, 20, 10);
        var overlapping = new Rect(90, 60, 30, 30);
        var outside = new Rect(200, 200, 10, 10);

        Assert.True(outer.Contains(new Point(10, 20)));
        Assert.True(outer.Contains(inner));
        Assert.False(outer.Contains(overlapping));
        Assert.True(outer.Intersects(overlapping));
        Assert.False(outer.Intersects(outside));

        var clipped = outer.Intersect(overlapping);
        Assert.Equal(90, clipped.X);
        Assert.Equal(60, clipped.Y);
        Assert.Equal(20, clipped.Width);
        Assert.Equal(10, clipped.Height);
    }

    [Fact]
    public void Rect_Contains_Is_Half_Open_On_Right_And_Bottom()
    {
        var rect = new Rect(10, 20, 100, 50);

        Assert.True(rect.Contains(new Point(10, 20)));
        Assert.True(rect.Contains(new Point(109.999, 69.999)));
        Assert.False(rect.Contains(new Point(110, 30)));
        Assert.False(rect.Contains(new Point(20, 70)));
    }

    [Fact]
    public void Constraints_Deflate_And_Constrain()
    {
        var constraints = Constraints.Loose(100, 80);
        var deflated = constraints.Deflate(Thickness.All(10));

        Assert.Equal(0, deflated.MinWidth);
        Assert.Equal(80, deflated.MaxWidth);
        Assert.Equal(60, deflated.MaxHeight);

        var size = deflated.Constrain(new Size(200, 200));
        Assert.Equal(80, size.Width);
        Assert.Equal(60, size.Height);
    }

    [Fact]
    public void Thickness_Horizontal_And_Vertical()
    {
        var t = new Thickness(1, 2, 3, 4);

        Assert.Equal(4, t.Horizontal);
        Assert.Equal(6, t.Vertical);
    }
}
