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
/// 换行/硬换行/样式行高/行内容器占位摆放，以及拖选/双击选词/三击选段/全选/复制文本提取。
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
    public void TripleClick_SelectsParagraph_NotVisualLine()
    {
        var node = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("alpha beta gamma delta epsilon\nsecond para here"),
        });
        LayoutAt(node, 120);
        var result = node.LastTextResult!;
        Assert.True(result.LineCount >= 3, $"窄宽应软换行多行，实际 {result.LineCount}");

        var processor = Processor;
        // 三击落在第一段的第二视觉行上：应选整段（含段末换行），不是只选该视觉行。
        var point = PointAtOffset(node, result.GetLineStart(1) + 2);
        Send(processor, node, PointerEventType.Press, point, true, false, 1_000_000_000);
        Send(processor, node, PointerEventType.Release, point, false, true, 1_016_000_000);
        Send(processor, node, PointerEventType.Press, point, true, false, 1_100_000_000);
        Send(processor, node, PointerEventType.Release, point, false, true, 1_116_000_000);
        Send(processor, node, PointerEventType.Press, point, true, false, 1_200_000_000);
        Send(processor, node, PointerEventType.Release, point, false, true, 1_216_000_000);

        Assert.Equal("alpha beta gamma delta epsilon\n", node.GetSelectionText());
    }

    /// <summary>双击选词后不松手拖入下一词：选区应按词扩展（"beta gamma"），不是按 char 到落点。</summary>
    [Fact]
    public void DoubleClickHold_Drag_ExtendsByWord()
    {
        var node = BuildNode(new RichInlineModel[] { new RichTextRun("alpha beta gamma") });
        LayoutAt(node, 1000);
        var processor = Processor;

        var wordPoint = PointAtOffset(node, 7);
        Send(processor, node, PointerEventType.Press, wordPoint, true, false, 1_000_000_000);
        Send(processor, node, PointerEventType.Release, wordPoint, false, true, 1_016_000_000);
        // 第二击不松手直接拖入 "gamma"（offset 14）：按词扩展应选满 "beta gamma"。
        Send(processor, node, PointerEventType.Press, wordPoint, true, false, 1_100_000_000);
        Send(processor, node, PointerEventType.Move, PointAtOffset(node, 14), true, true, 1_116_000_000);

        Assert.Equal("beta gamma", node.GetSelectionText());
    }

    /// <summary>三击选段后不松手拖入第二段：选区应按段（硬换行分隔）扩展到第二段段尾，按 char 则只到落点。</summary>
    [Fact]
    public void TripleClickHold_Drag_ExtendsByParagraph()
    {
        var node = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("alpha beta\ngamma delta\nepsilon zeta"),
        });
        LayoutAt(node, 1000);
        var processor = Processor;

        var point = PointAtOffset(node, 2);
        Send(processor, node, PointerEventType.Press, point, true, false, 1_000_000_000);
        Send(processor, node, PointerEventType.Release, point, false, true, 1_016_000_000);
        Send(processor, node, PointerEventType.Press, point, true, false, 1_100_000_000);
        Send(processor, node, PointerEventType.Release, point, false, true, 1_116_000_000);
        // 第三击不松手拖入第二段（offset 13）：按段扩展应选满前两段。
        Send(processor, node, PointerEventType.Press, point, true, false, 1_200_000_000);
        Send(processor, node, PointerEventType.Move, PointAtOffset(node, 13), true, true, 1_216_000_000);

        Assert.Equal("alpha beta\ngamma delta\n", node.GetSelectionText());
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

    private static RichTextNode BuildLinkNode(Func<bool>? onClick, out Func<string?> launchedUri, TextStyle? style = null)
    {
        var node = BuildNode(new RichInlineModel[]
        {
            new RichTextRun("see "),
            new RichTextHyperlink(default, new RichInlineModel[] { new RichTextRun("example") }, "https://example.com", onClick),
            new RichTextRun(" now"),
        }, style);
        string? captured = null;
        node.UrlLauncher = uri =>
        {
            captured = uri;
            return true;
        };
        launchedUri = () => captured;
        return node;
    }

    private static void ClickAt(PointerInputEventProcessor processor, RichTextNode node, Point point, long timestampNanos)
    {
        Send(processor, node, PointerEventType.Press, point, true, false, timestampNanos);
        Send(processor, node, PointerEventType.Release, point, false, true, timestampNanos + 16_000_000);
    }

    [Fact]
    public void Hyperlink_ClickUnhandled_Navigates()
    {
        var clicked = false;
        var node = BuildLinkNode(() =>
        {
            clicked = true;
            return false;
        }, out var launched);
        LayoutAt(node, 1000);
        var processor = Processor;

        ClickAt(processor, node, PointAtOffset(node, 6), 0);

        Assert.True(clicked, "OnClick 应被调用");
        Assert.Equal("https://example.com", launched());
    }

    [Fact]
    public void Hyperlink_ClickHandled_SkipsNavigation()
    {
        var node = BuildLinkNode(() => true, out var launched);
        LayoutAt(node, 1000);
        var processor = Processor;

        ClickAt(processor, node, PointAtOffset(node, 6), 0);

        Assert.Null(launched());
    }

    [Fact]
    public void Hyperlink_DragBeyondThreshold_SelectsInsteadOfActivating()
    {
        var clicked = false;
        var node = BuildLinkNode(() =>
        {
            clicked = true;
            return false;
        }, out var launched);
        LayoutAt(node, 1000);
        var processor = Processor;

        var start = PointAtOffset(node, 5);
        var end = PointAtOffset(node, 10);
        Send(processor, node, PointerEventType.Press, start, true, false, 0);
        Send(processor, node, PointerEventType.Move, end, true, true, 16_000_000);
        Send(processor, node, PointerEventType.Release, end, false, true, 32_000_000);

        Assert.False(clicked, "拖动越过阈值不应激活链接");
        Assert.Null(launched());
        Assert.True(node.HasSelection, $"应转为选区拖选，实际选区=[{node.SelectionStart},{node.SelectionEnd})");
        Assert.Contains("mpl", node.GetSelectionText());
    }

    [Fact]
    public void Hyperlink_NonSelectable_StillActivates()
    {
        var clicked = false;
        var node = BuildLinkNode(() =>
        {
            clicked = true;
            return true;
        }, out _);
        node.Selectable = false;
        LayoutAt(node, 1000);
        var processor = Processor;

        ClickAt(processor, node, PointAtOffset(node, 6), 0);

        Assert.True(clicked, "不可选文本里超链接仍应可点");
        Assert.False(node.HasSelection);
    }

    [Fact]
    public void Hyperlink_DefaultStyle_AccentUnderline()
    {
        var node = BuildLinkNode(null, out _);
        LayoutAt(node, 1000);

        var text = node.LastTextResult!.Text;
        var range = Assert.Single(text.SpanStyles, r => text.Text[r.Start..r.End] == "example");
        Assert.Equal(TextDecoration.Underline, range.Item.Decoration);
        Assert.Equal(ThemeAmbient.Current.AccentTextFillColorPrimary, range.Item.Color);
        // 节点树启发打印（纪律）：扁平文本与选区/链接范围自洽。
        Assert.Equal("see example now", text.Text);
    }

    [Fact]
    public void MeasureWide_HeightMatchesArrangeAtMeasuredWidth()
    {
        // 复现量测/排列宽度不一致：宽松量测按可用宽排成单行，按测得宽排列会重排成两行，
        // 槽高必须与重排后布局一致，否则第二行溢出被裁。
        var node = BuildNode(new RichInlineModel[]
        {
            // 尾随空格使单行自然宽恰等于量测宽：排列槽宽重排时 Avalonia 会在临界宽断成两行。
            new RichTextRun("Para with bold text that keeps going and going across the sample area width. "),
        });
        node.Measure(Constraints.Loose(700, double.PositiveInfinity), new MeasureContext());
        var measuredWidth = node.MeasuredSize.Width;
        node.Place(Point.Zero, new PlacementContext());

        var result = node.LastTextResult!;
        Assert.True(Math.Abs(node.ArrangedSize.Height - result.Size.Height) <= 0.5,
            $"排列高度应等于布局高度：arranged={node.ArrangedSize.Height:0.0} layout={result.Size.Height:0.0} lines={result.LineCount} measuredWidth={measuredWidth:0}");
    }

    [Fact]
    public void Hyperlink_HoverPressed_RecolorsSpans()
    {
        var node = BuildLinkNode(null, out _);
        LayoutAt(node, 1000);
        var processor = Processor;
        var theme = ThemeAmbient.Current;

        Color? LinkColor()
        {
            var text = node.LastTextResult!.Text;
            return text.SpanStyles
                .FirstOrDefault(r => text.Text[r.Start..r.End] == "example").Item.Color;
        }

        Assert.Equal(theme.AccentTextFillColorPrimary, LinkColor());

        // 悬停：重排后前景为 Secondary。
        var point = PointAtOffset(node, 6);
        Send(processor, node, PointerEventType.Move, point, false, false, 0);
        LayoutAt(node, 1000);
        Assert.Equal(theme.AccentTextFillColorSecondary, LinkColor());

        // 按下：Tertiary。
        Send(processor, node, PointerEventType.Press, point, true, false, 16_000_000);
        LayoutAt(node, 1000);
        Assert.Equal(theme.AccentTextFillColorTertiary, LinkColor());

        // 松手（仍悬停）：回 Secondary。
        Send(processor, node, PointerEventType.Release, point, false, true, 32_000_000);
        LayoutAt(node, 1000);
        Assert.Equal(theme.AccentTextFillColorSecondary, LinkColor());

        // Exit：回 Primary。
        Send(processor, node, PointerEventType.Exit, point, false, false, 48_000_000);
        LayoutAt(node, 1000);
        Assert.Equal(theme.AccentTextFillColorPrimary, LinkColor());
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
