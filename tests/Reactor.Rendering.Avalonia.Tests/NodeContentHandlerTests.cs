using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
public sealed class NodeContentHandlerTests
{
    static NodeContentHandlerTests() => TestPlatform.Initialize();

    [Fact]
    public void OnRender_Replays_Snapshot_Translated_Back_To_Local_Space()
    {
        TestComposition.Run(() => {
        var node = new ContainerNode(new FixedSize(16, 16));
        node.Modifiers.Add(new Background(Color.FromRgb(0, 128, 64)));
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.PlaceAt(12, 0);

        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());

        var handler = new NodeContentHandler();
        handler.SetSnapshot(new NodeDrawSnapshot(list, node.Position, node.Size));

        using var target = TestComposition.RenderImmediate(
            16, 16, context => handler.OnRender(context));

        var pixel = PixelReader.Read(target, 8, 8);

        Assert.InRange(pixel.R, 0, 1);
        Assert.InRange(pixel.G, 127, 129);
        Assert.InRange(pixel.B, 63, 65);
        Assert.Equal(255, pixel.A);
        });
    }

    [Fact]
    public void GetRenderBounds_Returns_Snapshot_Size()
    {
        TestComposition.Run(() => {
        var node = new ContainerNode(new FixedSize(16, 20));
        node.Measure(Constraints.Tight(16, 20), new MeasureContext());
        node.PlaceAt(3, 4);

        var handler = new NodeContentHandler();
        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());
        handler.SetSnapshot(new NodeDrawSnapshot(list, node.Position, node.Size));

        var bounds = handler.GetRenderBounds();

        Assert.Equal(0, bounds.X, 3);
        Assert.Equal(0, bounds.Y, 3);
        Assert.Equal(16, bounds.Width, 3);
        Assert.Equal(20, bounds.Height, 3);
        });
    }

    [Fact]
    public void OnRender_With_Empty_Snapshot_Does_Not_Throw()
    {
        TestComposition.Run(() => {
        var handler = new NodeContentHandler();

        using var target = TestComposition.RenderImmediate(
            16, 16, context => handler.OnRender(context));

        var pixel = PixelReader.Read(target, 8, 8);
        Assert.Equal(0, pixel.A);
        });
    }
}
