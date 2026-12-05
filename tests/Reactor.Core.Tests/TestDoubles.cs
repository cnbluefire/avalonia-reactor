using System;
using Reactor.Core;

namespace Reactor.Core.Tests;

internal sealed class FixedTextShaper : ITextShaper
{
    public double CharacterWidth { get; init; } = 8;

    public double LineHeight { get; init; } = 16;

    public int CreateCount { get; private set; }

    public ITextLayout Create(string text, TextStyle style, double maxWidth)
    {
        CreateCount++;

        var naturalWidth = text.Length * CharacterWidth;
        var lines = 1;
        var width = naturalWidth;

        if (!double.IsInfinity(maxWidth) && maxWidth > 0 && naturalWidth > maxWidth)
        {
            lines = (int)Math.Ceiling(naturalWidth / maxWidth);
            width = maxWidth;
        }

        return new FixedTextLayout(new Size(width, lines * LineHeight));
    }

    private sealed class FixedTextLayout : ITextLayout
    {
        public FixedTextLayout(Size size)
        {
            Size = size;
        }

        public Size Size { get; }

        public double Baseline => Size.Height * 0.8;

        public void Draw(ITextDrawingContext context, Point origin, Color color) =>
            context.DrawTextLayout(this, origin, color);
    }
}

internal sealed class FixedNode : Node
{
    public FixedNode(Size desired) : base(NodeKind.Custom)
    {
        Desired = desired;
    }

    public Size Desired { get; set; }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(Desired);
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}

internal sealed class FakeHitTester : IHitTester
{
    public HitTestResult Result { get; set; } = new();

    public Point? LastPoint { get; private set; }

    public int CallCount { get; private set; }

    public HitTestResult HitTest(Node root, Point point, HitTestContext? context = null)
    {
        CallCount++;
        LastPoint = point;
        return Result;
    }
}

internal sealed class TestPointerSource : IPointerSource
{
    public event Action<PointerEvent>? PointerEvent;

    public void Emit(PointerEvent e) => PointerEvent?.Invoke(e);
}

internal sealed class NoopTextDrawingContext : ITextDrawingContext
{
    public int Count { get; private set; }

    public void DrawTextLayout(ITextLayout layout, Point origin, Color color) => Count++;
}
