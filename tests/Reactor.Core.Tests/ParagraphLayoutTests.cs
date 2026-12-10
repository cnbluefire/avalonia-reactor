using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 逐段 <see cref="ParagraphStyle"/> 测试：范围归一化、部分重叠拒绝、
/// 按段整形、纵向堆叠后的行号/offset 映射，以及逐段绘制的原点平移。
/// 全部用 mock shaper，不依赖真实字体。
/// </summary>
public sealed class ParagraphLayoutTests
{
    private static readonly Color Red = Color.FromRgb(255, 0, 0);

    [Fact]
    public void Normalization_Fills_Gaps_And_Merges_Nested_Styles()
    {
        var text = new AnnotatedString("abcdef")
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Center), 1, 5)
            .WithParagraphStyle(new ParagraphStyle(LineHeight: 30), 2, 4);

        var ranges = text.NormalizedParagraphStyles(new ParagraphStyle());

        Assert.Equal(5, ranges.Count);
        AssertRange(ranges[0], 0, 1, null, null);
        AssertRange(ranges[1], 1, 2, TextAlignment.Center, null);
        AssertRange(ranges[2], 2, 4, TextAlignment.Center, 30);
        AssertRange(ranges[3], 4, 5, TextAlignment.Center, null);
        AssertRange(ranges[4], 5, 6, null, null);
    }

    [Fact]
    public void Fully_Overlapping_Ranges_Merge_Into_One_Paragraph()
    {
        var text = new AnnotatedString("abcd")
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Center), 0, 4)
            .WithParagraphStyle(new ParagraphStyle(LineHeight: 20), 0, 4);

        var range = Assert.Single(text.NormalizedParagraphStyles(new ParagraphStyle()));

        AssertRange(range, 0, 4, TextAlignment.Center, 20);
    }

    [Fact]
    public void Partial_Overlap_Is_Rejected_At_Construction()
    {
        var text = new AnnotatedString("abcdef")
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Center), 0, 4);

        Assert.Throws<ArgumentException>(() =>
            text.WithParagraphStyle(
                new ParagraphStyle(TextAlign: TextAlignment.Right),
                2,
                6));
    }

    [Fact]
    public void Empty_Text_Normalizes_To_One_Empty_Default_Paragraph()
    {
        var range = Assert.Single(AnnotatedString.Empty.NormalizedParagraphStyles(
            new ParagraphStyle(TextAlignment.Center, LineHeight: 0)));

        Assert.Equal(0, range.Start);
        Assert.Equal(0, range.End);
        Assert.Equal(TextAlignment.Center, range.Item.TextAlign);
    }

    [Fact]
    public void TextMeasurer_Splits_Paragraphs_And_Merges_Style()
    {
        var shaper = new RecordingShaper();
        var measurer = new TextMeasurer(shaper);
        var text = new AnnotatedString("abcdef")
            .WithStyle(new SpanStyle(Color: Red), 1, 5)
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Center), 0, 4)
            .WithParagraphStyle(new ParagraphStyle(LineHeight: 30), 2, 3);

        var result = measurer.Measure(text, TextStyle.Default, 100);

        var firstChunk = text.SubSequenceWithoutParagraphStyles(0, 2);
        Assert.Equal("ab", firstChunk.Text);
        Assert.Equal(
            new AnnotatedRange<SpanStyle>(new SpanStyle(Color: Red), 1, 2),
            firstChunk.SpanStyles[0]);

        // 归一化后是 [0,2) / [2,3) / [3,4) / [4,6) 四段。
        Assert.Equal(4, shaper.Calls.Count);

        Assert.Equal("ab", shaper.Calls[0].Text);
        Assert.Equal(TextAlignment.Center, shaper.Calls[0].Style.Alignment);
        Assert.Equal(new AnnotatedRange<SpanStyle>(new SpanStyle(Color: Red), 1, 2), shaper.Calls[0].Spans[0]);

        Assert.Equal("c", shaper.Calls[1].Text);
        Assert.Equal(TextAlignment.Center, shaper.Calls[1].Style.Alignment);
        Assert.Equal(30, shaper.Calls[1].Style.LineHeight);

        Assert.Equal("d", shaper.Calls[2].Text);
        Assert.Equal("ef", shaper.Calls[3].Text);
        Assert.Equal(TextAlignment.Left, shaper.Calls[3].Style.Alignment);

        // 每段一行、16 高；宽度取最宽的一段（两个字符 = 20）。
        Assert.Equal(new Size(20, 64), result.Size);
        Assert.Equal(4, result.LineCount);
    }

    [Fact]
    public void Composite_Query_Maps_Global_Offsets_And_Lines()
    {
        var result = MeasureTwoParagraphs("abcd");

        Assert.Equal(2, result.LineCount);

        Assert.Equal(0, result.GetLineStart(0));
        Assert.Equal(2, result.GetLineEnd(0));
        Assert.Equal(0, result.GetLineTop(0));
        Assert.Equal(16, result.GetLineBottom(0));
        Assert.Equal(12, result.GetLineBaseline(0));

        Assert.Equal(2, result.GetLineStart(1));
        Assert.Equal(4, result.GetLineEnd(1));
        Assert.Equal(16, result.GetLineTop(1));
        Assert.Equal(32, result.GetLineBottom(1));
        Assert.Equal(28, result.GetLineBaseline(1));
        Assert.Equal(28, result.LastBaseline);

        Assert.Equal(0, result.GetLineForOffset(-1));
        Assert.Equal(0, result.GetLineForOffset(1));
        Assert.Equal(1, result.GetLineForOffset(2));
        Assert.Equal(1, result.GetLineForOffset(3));
        Assert.Equal(1, result.GetLineForOffset(4));

        Assert.Equal(0, result.GetLineForVerticalPosition(0));
        Assert.Equal(0, result.GetLineForVerticalPosition(15.9));
        Assert.Equal(1, result.GetLineForVerticalPosition(16));
        Assert.Equal(1, result.GetLineForVerticalPosition(100));

        Assert.Equal(0, result.GetHorizontalPosition(0));
        Assert.Equal(0, result.GetHorizontalPosition(2));
        Assert.Equal(10, result.GetHorizontalPosition(3));
        Assert.Equal(20, result.GetHorizontalPosition(4));

        Assert.Equal(0, result.GetOffsetForPosition(new Point(0, 0)));
        Assert.Equal(2, result.GetOffsetForPosition(new Point(0, 16)));
        Assert.Equal(4, result.GetOffsetForPosition(new Point(99, 99)));

        Assert.Equal(new Rect(0, 16, 10, 16), result.GetBoundingBox(2));
        Assert.Equal(new Rect(0, 16, 0, 16), result.GetCursorRect(2));
    }

    [Fact]
    public void Draw_Translates_Each_Paragraph_By_Its_Top()
    {
        var result = MeasureTwoParagraphs("abcd");
        var context = new RecordingDrawingContext();

        result.Layout.Draw(context, new Point(5, 7), Color.FromRgb(255, 255, 255));

        Assert.Equal(2, context.Origins.Count);
        Assert.Equal(new Point(5, 7), context.Origins[0]);
        Assert.Equal(new Point(5, 23), context.Origins[1]);
    }

    [Fact]
    public void Composite_Range_Query_Maps_Boxes_Across_Paragraphs()
    {
        var result = MeasureTwoParagraphs("abcd");

        Assert.Equal(new TextRange(0, 2), result.GetWordBoundary(0));
        Assert.Equal(new TextRange(2, 4), result.GetWordBoundary(2));

        var boxes = result.GetBoundingBoxesForRange(1, 3, clip: false);

        Assert.Equal(2, boxes.Count);
        Assert.Equal(new Rect(10, 0, 10, 16), boxes[0]);
        Assert.Equal(new Rect(0, 16, 10, 16), boxes[1]);

        var path = Assert.IsType<RectPath>(result.GetPathForRange(1, 3));
        Assert.Equal(2, path.Rects.Count);
        Assert.Equal(new Rect(0, 0, 20, 32), path.Bounds);
    }

    private static TextLayoutResult MeasureTwoParagraphs(string text)
    {
        var shaper = new RecordingShaper();
        var measurer = new TextMeasurer(shaper);
        var annotated = new AnnotatedString(text)
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Left), 0, 2)
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Right), 2, 4);

        return measurer.Measure(annotated, TextStyle.Default, 100);
    }

    private static void AssertRange(
        AnnotatedRange<ParagraphStyle> range,
        int start,
        int end,
        TextAlignment? alignment,
        double? lineHeight)
    {
        Assert.Equal(start, range.Start);
        Assert.Equal(end, range.End);
        Assert.Equal(alignment, range.Item.TextAlign);
        Assert.Equal(lineHeight, range.Item.LineHeight);
    }

    private sealed record Call(
        string Text,
        TextStyle Style,
        IReadOnlyList<AnnotatedRange<SpanStyle>> Spans);

    private sealed class RecordingShaper : AvaloniaTextShaper
    {
        public List<Call> Calls { get; } = new();

        public override ITextLayout Create(string text, TextStyle style, double maxWidth)
        {
            Calls.Add(new Call(text, style, Array.Empty<AnnotatedRange<SpanStyle>>()));
            return new SyntheticLayout(text);
        }

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth)
        {
            Calls.Add(new Call(text.Text, style, text.SpanStyles.ToList()));
            return new SyntheticLayout(text.Text);
        }

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);
    }

    private sealed class RecordingDrawingContext : ITextDrawingContext
    {
        public List<Point> Origins { get; } = new();

        public void DrawTextLayout(ITextLayout layout, Point origin, Color color) =>
            Origins.Add(origin);
    }

    /// <summary>
    /// 固定 10px 字符、16px 行高、12px 基线的单段布局。
    /// 行尾换行会多出一条空行，和 Avalonia 的 TextLayout 行为一致。
    /// </summary>
    private sealed class SyntheticLayout : ITextLayout, ITextLayoutRangeQuery
    {
        private const double CharWidth = 10;
        private const double LineHeight = 16;
        private const double BaselineY = 12;

        private readonly List<Line> _lines = new();
        private readonly int _textLength;

        public SyntheticLayout(string text)
        {
            _textLength = text.Length;

            var start = 0;
            while (start < text.Length)
            {
                var newline = text.IndexOf('\n', start);

                if (newline < 0)
                {
                    _lines.Add(new Line(start, text.Length - start, 0));
                    break;
                }

                _lines.Add(new Line(start, newline - start + 1, 1));
                start = newline + 1;

                if (start == text.Length)
                    _lines.Add(new Line(start, 0, 0));
            }

            if (_lines.Count == 0)
                _lines.Add(new Line(0, 0, 0));

            var width = 0.0;
            foreach (var line in _lines)
                width = Math.Max(width, line.VisibleLength * CharWidth);

            Size = new Size(width, _lines.Count * LineHeight);
        }

        public Size Size { get; }

        public double Baseline => BaselineY;

        public int LineCount => _lines.Count;

        public void Draw(ITextDrawingContext context, Point origin, Color color) =>
            context.DrawTextLayout(this, origin, color);

        public int GetLineStart(int lineIndex) => _lines[lineIndex].Start;

        public int GetLineEnd(int lineIndex, bool visibleEnd = false)
        {
            var line = _lines[lineIndex];
            return line.Start + (visibleEnd ? line.VisibleLength : line.Length);
        }

        public double GetLineTop(int lineIndex) => lineIndex * LineHeight;

        public double GetLineBottom(int lineIndex) => GetLineTop(lineIndex) + LineHeight;

        public double GetLineBaseline(int lineIndex) => GetLineTop(lineIndex) + BaselineY;

        public double GetLineLeft(int lineIndex) => 0;

        public double GetLineRight(int lineIndex) => _lines[lineIndex].VisibleLength * CharWidth;

        public int GetLineForOffset(int offset)
        {
            if (offset <= 0)
                return 0;

            if (offset >= _textLength)
                return _lines.Count - 1;

            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                if (offset < line.Start + line.Length)
                    return i;
            }

            return _lines.Count - 1;
        }

        public int GetLineForVerticalPosition(double vertical)
        {
            if (vertical <= 0)
                return 0;

            var y = 0.0;
            for (var i = 0; i < _lines.Count; i++)
            {
                y += LineHeight;
                if (vertical < y)
                    return i;
            }

            return _lines.Count - 1;
        }

        public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true)
        {
            var line = _lines[GetLineForOffset(offset)];
            var local = Math.Clamp(offset - line.Start, 0, line.VisibleLength);
            return local * CharWidth;
        }

        public int GetOffsetForPosition(Point position)
        {
            if (position.Y >= _lines.Count * LineHeight)
                return _textLength;

            var line = _lines[GetLineForVerticalPosition(position.Y)];
            var local = (int)Math.Floor(
                Math.Clamp(position.X, 0, line.VisibleLength * CharWidth) / CharWidth + 0.5);

            local = Math.Clamp(local, 0, line.VisibleLength);
            return line.Start + local;
        }

        public Rect GetBoundingBox(int offset)
        {
            if (offset >= _textLength)
                return GetCursorRect(offset);

            var lineIndex = GetLineForOffset(offset);
            var line = _lines[lineIndex];
            var local = offset - line.Start;

            return new Rect(
                GetHorizontalPosition(offset),
                GetLineTop(lineIndex),
                local >= line.VisibleLength ? 0 : CharWidth,
                LineHeight);
        }

        public Rect GetCursorRect(int offset)
        {
            var lineIndex = GetLineForOffset(offset);
            return new Rect(
                GetHorizontalPosition(offset),
                GetLineTop(lineIndex),
                0,
                LineHeight);
        }

        // ---- ITextLayoutRangeQuery ---------------------------------------

        public TextRange GetWordBoundary(int offset)
        {
            if (_textLength == 0)
                return TextRange.Zero;

            var probe = Math.Clamp(offset, 0, _textLength - 1);
            var line = _lines[GetLineForOffset(probe)];
            var visibleEnd = line.Start + line.VisibleLength;

            if (probe >= visibleEnd)
                return new TextRange(visibleEnd, line.Start + line.Length);

            return new TextRange(line.Start, visibleEnd);
        }

        public IReadOnlyList<Rect> FillBoundingBoxes(TextRange range, bool clip = true)
        {
            range = range.Normalized;

            if (range.Collapsed)
                return Array.Empty<Rect>();

            var boxes = new List<Rect>();

            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                var from = Math.Max(range.Min, line.Start);
                var to = Math.Min(range.Max, line.Start + line.VisibleLength);

                if (to <= from)
                    continue;

                var left = (from - line.Start) * CharWidth;
                var right = (to - line.Start) * CharWidth;
                boxes.Add(new Rect(left, GetLineTop(i), right - left, LineHeight));
            }

            var merged = TextRangeGeometry.MergeBoundingBoxes(boxes);

            if (!clip)
                return merged;

            var layoutBounds = new Rect(0, 0, Size.Width, Size.Height);
            var clipped = new List<Rect>(merged.Count);

            foreach (var box in merged)
            {
                var intersection = box.Intersect(layoutBounds);
                if (!intersection.IsEmpty)
                    clipped.Add(intersection);
            }

            return clipped;
        }

        private readonly record struct Line(int Start, int Length, int NewLineLength)
        {
            public int VisibleLength => Length - NewLineLength;
        }
    }
}
