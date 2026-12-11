using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
public sealed class DrawReplayTests
{
    static DrawReplayTests() => TestPlatform.Initialize();

    [Fact]
    public void Replay_Draws_Filled_RoundedRect()
    {
        var node = new ContainerNode();
        node.Modifiers.Add(new Background(Color.FromRgb(0, 128, 64)));
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
            new global::Avalonia.PixelSize(16, 16));

        using (var context = target.CreateDrawingContext())
        {
            new DrawReplay().Replay(context, list);
        }

        Assert.Equal(1, list.Count);

        var pixel = PixelReader.Read(target, 8, 8);

        Assert.InRange(pixel.R, 0, 1);
        Assert.InRange(pixel.G, 127, 129);
        Assert.InRange(pixel.B, 63, 65);
        Assert.InRange(pixel.A, 255, 255);
    }

    [Fact]
    public void Replay_Draws_Core_RectPath()
    {
        var node = new RectPathNode();
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
            new global::Avalonia.PixelSize(16, 16));

        using (var context = target.CreateDrawingContext())
        {
            new DrawReplay().Replay(context, list);
        }

        var inside = PixelReader.Read(target, 4, 8);
        var outside = PixelReader.Read(target, 12, 8);

        Assert.InRange(inside.G, 127, 129);
        Assert.InRange(inside.A, 255, 255);
        Assert.Equal(0, outside.A);
    }

    [Fact]
    public void Replay_Draws_Linear_Gradient()
    {
        var node = new GradientNode();
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
            new global::Avalonia.PixelSize(16, 16));

        using (var context = target.CreateDrawingContext())
        {
            new DrawReplay().Replay(context, list);
        }

        var top = PixelReader.Read(target, 8, 1);
        var bottom = PixelReader.Read(target, 8, 14);
        Assert.True(top.R > top.B, $"顶部应偏红：{top}");
        Assert.True(bottom.B > bottom.R, $"底部应偏蓝：{bottom}");
    }

    private sealed class GradientNode : Node
    {
        public GradientNode()
            : base(NodeKind.Custom)
        {
        }

        protected override void DrawCore(DrawScope scope) =>
            scope.Fill(
                new Rect(0, 0, 16, 16), CornerRadius.Zero,
                Brush.LinearGradient(
                    new[] { Color.FromRgb(255, 0, 0), Color.FromRgb(0, 0, 255) },
                    start: new Point(8, 0),
                    end: new Point(8, 16)));
    }

    private sealed class RectPathNode : Node
    {
        public RectPathNode()
            : base(NodeKind.Path)
        {
        }

        protected override void DrawCore(DrawScope scope) =>
            scope.Path(
                new RectPath(new[] { new Rect(0, 0, 8, 16) }),
                Color.FromRgb(0, 128, 64));
    }
}
