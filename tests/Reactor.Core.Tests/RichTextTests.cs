using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Testing;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// RichTextNode 排版与选区（真实字体量测，几何断言以运行时量测为参照、相对比较）：
/// 换行/硬换行/样式行高/行内容器占位摆放，以及拖选/双击选词/三击选行/全选/复制文本提取。
/// </summary>
public sealed class RichTextTests
{
    private static RichTextNode BuildNode(IReadOnlyList<RichInlineModel> inlines, TextStyle? style = null)
    {
        FontTestBootstrap.Ensure();
        var node = new RichTextNode(new AvaloniaTextShaper());
        node.Style = style ?? new TextStyle(FontFamily: "Segoe UI", FontSize: 14, Wrapping: TextWrapping.Wrap);
        node.Inlines = inlines;
        return node;
    }

    private static void LayoutAt(RichTextNode node, double maxWidth)
    {
        node.Measure(Constraints.Loose(maxWidth, double.PositiveInfinity), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void Wrap_BreaksLinesAtWidth_AndLineBreak_ForcesBreak()
    {
        var node = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("alpha beta gamma delta epsilon zeta eta theta"),
        });

        LayoutAt(node, 1000);
        var natural = node.LastTextResult!;
        Assert.Equal(1, natural.LineCount);

        LayoutAt(node, natural.Size.Width / 3);
        var wrapped = node.LastTextResult!;
        Assert.True(wrapped.LineCount > 1, $"窄宽应多行，实际 {wrapped.LineCount}");
        Assert.True(wrapped.Size.Width <= natural.Size.Width / 3 + 2, $"换行后宽应 ≤ 约束，实际 {wrapped.Size.Width}");

        var breaker = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("alpha"),
            RichTextLineBreak.Instance,
            new RichTextRun("beta"),
        });
        LayoutAt(breaker, 1000);
        Assert.Equal(2, breaker.LastTextResult!.LineCount);
    }

    [Fact]
    public void Span_LargerFont_GrowsLineHeight()
    {
        var plain = BuildNode(new RichInlineModel[] { new RichTextRun("sized text here") });
        LayoutAt(plain, 1000);
        var plainHeight = plain.MeasuredSize.Height;

        var sized = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("sized "),
            new RichTextRun("BIG", new SpanStyle(FontSize: 28)),
            new RichTextRun(" text here"),
        });
        LayoutAt(sized, 1000);

        Assert.True(sized.MeasuredSize.Height > plainHeight + 4,
            $"大字号 span 应撑高行：plain={plainHeight:0.0} sized={sized.MeasuredSize.Height:0.0}");
    }

    [Fact]
    public void InlineBox_PlacedAtPlaceholderRect_TextBottomAligned()
    {
        var host = new FixedNode(new Size(30, 20));
        var node = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("ab"),
            new RichInlineBox(PlaceholderVerticalAlign.TextBottom, 0),
            new RichTextRun("cd"),
        });
        node.SetInlineHosts(new Node[] { host });
        LayoutAt(node, 1000);

        var result = node.LastTextResult!;
        var expectedX = result.GetHorizontalPosition(2);
        Assert.True(Math.Abs(host.Position.X - expectedX) <= 1.5,
            $"行内容器 X 应在占位矩形左缘：host={host.Position.X:0.0} expected={expectedX:0.0}");
        var lineBottom = result.GetLineBottom(0);
        Assert.True(Math.Abs(host.Position.Y + host.ArrangedSize.Height - lineBottom) <= 1.5,
            $"TextBottom 对齐：占位底应贴行底：hostBottom={host.Position.Y + host.ArrangedSize.Height:0.0} lineBottom={lineBottom:0.0}");
    }

    private static PointerInputEventProcessor Processor => new();

    private static PointerInputChange Send(
        PointerInputEventProcessor processor, Node root, PointerEventType type, Point position,
        bool pressed, bool previousPressed, long timestampNanos)
    {
        var change = new PointerInputChange(
            7, position, position,
            pressed: pressed,
            previousPressed: previousPressed,
            timestampNanos: timestampNanos);
        processor.Process(root, new PointerEvent(type, new[] { change }));
        return change;
    }

    private static Point PointAtOffset(RichTextNode node, int offset)
    {
        var result = node.LastTextResult!;
        var x = result.GetHorizontalPosition(offset);
        var y = result.GetLineTop(result.GetLineForOffset(offset)) + 4;
        return new Point(x + 1, y);
    }

    [Fact]
    public void DragSelectsRange_AndDoubleClickSelectsWord()
    {
        var node = BuildNode(new RichInlineModel[] { new RichTextRun("alpha beta gamma") });
        LayoutAt(node, 1000);
        var processor = Processor;

        var start = PointAtOffset(node, 2);
        var end = PointAtOffset(node, 9);
        Send(processor, node, PointerEventType.Press, start, true, false, 0);
        Send(processor, node, PointerEventType.Move, end, true, true, 16_000_000);
        Send(processor, node, PointerEventType.Release, end, false, true, 32_000_000);

        Assert.Equal(2, node.SelectionStart);
        Assert.Equal(9, node.SelectionEnd);
        Assert.Equal("pha bet", node.GetSelectionText());

        // 双击 "beta"（offset 6 处起）：单击先点在词内（清选区），紧接第二击同点选词。
        var wordPoint = PointAtOffset(node, 7);
        Send(processor, node, PointerEventType.Press, wordPoint, true, false, 1_000_000_000);
        Send(processor, node, PointerEventType.Release, wordPoint, false, true, 1_016_000_000);
        Send(processor, node, PointerEventType.Press, wordPoint, true, false, 1_100_000_000);
        Send(processor, node, PointerEventType.Release, wordPoint, false, true, 1_116_000_000);

        Assert.Equal("beta", node.GetSelectionText());
    }

    [Fact]
    public void SelectAll_AndCopy_StripsInlinePlaceholders()
    {
        var host = new FixedNode(new Size(10, 10));
        var node = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("ab"),
            new RichInlineBox(PlaceholderVerticalAlign.AboveBaseline, 0),
            new RichTextRun("cd"),
        });
        node.SetInlineHosts(new Node[] { host });
        LayoutAt(node, 1000);

        string? copied = null;
        node.ClipboardProvider = () => new FakeClipboard(t => copied = t);

        node.SelectAll();
        Assert.Equal(5, node.SelectionEnd);
        node.CopySelection();
        Assert.Equal("abcd", copied);
    }

    private sealed class FakeClipboard : IClipboard
    {
        private readonly Action<string> _onSet;

        public FakeClipboard(Action<string> onSet) => _onSet = onSet;

        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);

        public Task SetTextAsync(string text)
        {
            _onSet(text);
            return Task.CompletedTask;
        }
    }
}
