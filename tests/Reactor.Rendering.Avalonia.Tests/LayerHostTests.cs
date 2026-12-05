using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class LayerHostTests
{
    static LayerHostTests() => TestPlatform.Initialize();

    [Fact]
    public void Renders_Replayed_DrawList()
    {
        var node = new ContainerNode();
        node.Modifiers.Add(new Background(Color.FromRgb(0, 128, 64)));
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        var host = new LayerHost { Width = 16, Height = 16 };
        host.SetDrawList(list);
        host.Measure(new global::Avalonia.Size(16, 16));
        host.Arrange(new global::Avalonia.Rect(0, 0, 16, 16));

        using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
            new global::Avalonia.PixelSize(16, 16));
        target.Render(host);

        var pixel = PixelReader.Read(target, 8, 8);

        Assert.InRange(pixel.R, 0, 1);
        Assert.InRange(pixel.G, 127, 129);
        Assert.InRange(pixel.B, 63, 65);
        Assert.InRange(pixel.A, 255, 255);
    }
}
