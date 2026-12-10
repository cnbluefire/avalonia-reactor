using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 文本查询门面测试。用固定行宽/行高的 mock 布局验证
/// offset ↔ 坐标、行索引和边界夹取语义；真实字体整形由渲染后端负责。
/// </summary>
public sealed class TextQueryTests
{
    private const string Sample = "abcd\nef";

    // 文本 "abcd\nef"：0..3 是 abcd，4 是换行，5..6 是 ef，长度 7。
    private static readonly QueryTextLayout Layout = new(
        Sample,
        new[]
        {
            new QueryLine(Start: 0, Length: 5, NewLineLength: 1, TrailingWhitespace: 0, Width: 40),
            new QueryLine(Start: 5, Length: 2, NewLineLength: 0, TrailingWhitespace: 0, Width: 20),
        },
        charWidth: 10,
        lineHeight: 20,
        baseline: 15);

    [Fact]
    public void Line_Metrics_Use_Cumulative_Heights()
    {
        var result = Measure(Layout);

        Assert.Equal(2, result.LineCount);
        Assert.Equal(0, result.GetLineTop(0));
        Assert.Equal(20, result.GetLineTop(1));
        Assert.Equal(20, result.GetLineBottom(0));
        Assert.Equal(40, result.GetLineBottom(1));
        Assert.Equal(15, result.GetLineBaseline(0));
        Assert.Equal(35, result.GetLineBaseline(1));
        Assert.Equal(35, result.LastBaseline);
    }

    [Fact]
    public void Line_Start_And_End_Include_Logical_NewLine()
    {
        var result = Measure(Layout);

        Assert.Equal(0, result.GetLineStart(0));
        Assert.Equal(5, result.GetLineEnd(0));
        Assert.Equal(4, result.GetLineEnd(0, visibleEnd: true));

        Assert.Equal(5, result.GetLineStart(1));
        Assert.Equal(7, result.GetLineEnd(1));
        Assert.Equal(7, result.GetLineEnd(1, visibleEnd: true));
    }

    [Fact]
    public void Line_For_Offset_Clamps_And_Respects_NewLine_Boundary()
    {
        var result = Measure(Layout);

        Assert.Equal(0, result.GetLineForOffset(-5));
        Assert.Equal(0, result.GetLineForOffset(0));
        Assert.Equal(0, result.GetLineForOffset(3));
        Assert.Equal(0, result.GetLineForOffset(4));
        Assert.Equal(1, result.GetLineForOffset(5));
        Assert.Equal(1, result.GetLineForOffset(7));
        Assert.Equal(1, result.GetLineForOffset(100));
    }

    [Fact]
    public void Line_For_Vertical_Position_Clamps_To_First_And_Last()
    {
        var result = Measure(Layout);

        Assert.Equal(0, result.GetLineForVerticalPosition(-10));
        Assert.Equal(0, result.GetLineForVerticalPosition(0));
        Assert.Equal(0, result.GetLineForVerticalPosition(19.9));
        Assert.Equal(1, result.GetLineForVerticalPosition(20));
        Assert.Equal(1, result.GetLineForVerticalPosition(39.9));
        Assert.Equal(1, result.GetLineForVerticalPosition(40));
        Assert.Equal(1, result.GetLineForVerticalPosition(1000));
    }

    [Fact]
    public void Horizontal_Position_And_Offset_For_Position_Are_Inverse_At_Character_Edges()
    {
        var result = Measure(Layout);

        Assert.Equal(0, result.GetHorizontalPosition(0));
        Assert.Equal(20, result.GetHorizontalPosition(2));
        Assert.Equal(40, result.GetHorizontalPosition(4));
        Assert.Equal(0, result.GetHorizontalPosition(5));
        Assert.Equal(10, result.GetHorizontalPosition(6));
        Assert.Equal(20, result.GetHorizontalPosition(7));

        Assert.Equal(0, result.GetOffsetForPosition(new Point(0, 0)));
        Assert.Equal(2, result.GetOffsetForPosition(new Point(21, 0)));
        Assert.Equal(5, result.GetOffsetForPosition(new Point(0, 20)));
        Assert.Equal(6, result.GetOffsetForPosition(new Point(11, 20)));

        // 纵向超过最后一行时返回文本长度，和 Compose 的 Android 实现一致。
        Assert.Equal(7, result.GetOffsetForPosition(new Point(0, 40)));
        Assert.Equal(7, result.GetOffsetForPosition(new Point(999, 999)));
    }

    [Fact]
    public void Cursor_Rect_Has_Zero_Width_And_Line_Height()
    {
        var result = Measure(Layout);

        Assert.Equal(new Rect(20, 0, 0, 20), result.GetCursorRect(2));
        Assert.Equal(new Rect(0, 20, 0, 20), result.GetCursorRect(5));
        Assert.Equal(new Rect(20, 20, 0, 20), result.GetCursorRect(7));
    }

    [Fact]
    public void Bounding_Box_Uses_Next_Character_And_Handles_Line_End()
    {
        var result = Measure(Layout);

        Assert.Equal(new Rect(20, 0, 10, 20), result.GetBoundingBox(2));
        Assert.Equal(new Rect(30, 0, 10, 20), result.GetBoundingBox(3));

        // 换行符本身宽度为 0。
        Assert.Equal(new Rect(40, 0, 0, 20), result.GetBoundingBox(4));

        // 文本末尾退化为光标矩形。
        Assert.Equal(new Rect(20, 20, 0, 20), result.GetBoundingBox(7));
    }

    [Fact]
    public void Word_Boundary_Uses_Backend_Segmentation()
    {
        var result = Measure(Layout);

        Assert.Equal(new TextRange(0, 4), result.GetWordBoundary(2));
        Assert.Equal(new TextRange(4, 5), result.GetWordBoundary(4));
        Assert.Equal(new TextRange(5, 7), result.GetWordBoundary(5));
        Assert.Equal(new TextRange(5, 7), result.GetWordBoundary(7));
    }

    [Fact]
    public void Range_Boxes_Split_Across_Lines_And_Merge_Same_Line()
    {
        var result = Measure(Layout);

        var boxes = result.GetBoundingBoxesForRange(2, 6, clip: false);

        Assert.Equal(2, boxes.Count);
        Assert.Equal(new Rect(20, 0, 20, 20), boxes[0]);
        Assert.Equal(new Rect(0, 20, 10, 20), boxes[1]);
    }

    [Fact]
    public void Range_Path_Is_A_RectPath_With_Union_Bounds()
    {
        var result = Measure(Layout);

        var path = Assert.IsType<RectPath>(result.GetPathForRange(2, 6));

        Assert.Equal(2, path.Rects.Count);
        Assert.Equal(new Rect(0, 0, 40, 40), path.Bounds);
    }

    [Fact]
    public void Range_For_Rect_Uses_Character_And_Word_Granularity()
    {
        var result = Measure(Layout);

        // 只覆盖第 1、2 个字符的中间区域，相邻字符不应被包含。
        var characters = result.GetRangeForRect(
            new Rect(12, 0, 16, 20),
            TextGranularity.Character,
            TextInclusionStrategy.AnyOverlap);

        Assert.Equal(new TextRange(1, 3), characters);

        // 单词粒度下，覆盖 "abcd" 的矩形返回整个单词。
        var words = result.GetRangeForRect(
            new Rect(0, 0, 40, 20),
            TextGranularity.Word,
            TextInclusionStrategy.AnyOverlap);

        Assert.Equal(new TextRange(0, 4), words);
    }

    [Fact]
    public void Range_Query_Throws_When_Backend_Only_Implements_Point_Query()
    {
        var measurer = new TextMeasurer(new StubShaper(new PlainLayout()));
        var result = measurer.Measure(new AnnotatedString(Sample), TextStyle.Default, 100);

        var error = Assert.Throws<NotSupportedException>(() => result.GetWordBoundary(0));
        Assert.Contains(nameof(ITextLayoutRangeQuery), error.Message);
    }

    [Fact]
    public void Query_Throws_When_Backend_Cannot_Answer()
    {
        var measurer = new TextMeasurer(new StubShaper(new PlainLayout()));
        var result = measurer.Measure(new AnnotatedString(Sample), TextStyle.Default, 100);

        var error = Assert.Throws<NotSupportedException>(() => result.GetLineForOffset(0));
        Assert.Contains(nameof(ITextLayoutQuery), error.Message);
    }

    [Fact]
    public void Rtl_Is_Rejected_Until_Shaper_Receives_Direction()
    {
        var measurer = new TextMeasurer(new StubShaper(Layout));

        var error = Assert.Throws<NotSupportedException>(() =>
            measurer.Measure(
                new AnnotatedString(Sample),
                TextStyle.Default,
                100,
                LayoutDirection.Rtl));

        Assert.Contains("LTR", error.Message);
    }

    [Fact]
    public void TextNode_Exposes_Queryable_Last_Text_Result()
    {
        var shaper = new StubShaper(Layout);
        var node = new TextNode(shaper, Sample, TextStyle.Default, maxWidth: 100);

        node.Measure(Constraints.Loose(100, 100), new MeasureContext { TextShaper = shaper });

        var result = Assert.IsType<TextLayoutResult>(node.LastTextResult);
        Assert.Equal(Sample, result.Text.Text);
        Assert.Equal(2, result.LineCount);
        Assert.Equal(1, result.GetLineForOffset(5));
    }

    private static TextLayoutResult Measure(ITextLayout layout)
    {
        var measurer = new TextMeasurer(new StubShaper(layout));
        return measurer.Measure(new AnnotatedString(Sample), TextStyle.Default, 100);
    }

    private readonly record struct QueryLine(
        int Start,
        int Length,
        int NewLineLength,
        int TrailingWhitespace,
        double Width)
    {
        public int VisibleLength => Length - NewLineLength - TrailingWhitespace;
    }

    private sealed class StubShaper : AvaloniaTextShaper
    {
        private readonly ITextLayout _layout;

        public StubShaper(ITextLayout layout) => _layout = layout;

        public override ITextLayout Create(string text, TextStyle style, double maxWidth) => _layout;

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            layoutDirection == LayoutDirection.Ltr
                ? _layout
                : throw new NotSupportedException("StubShaper 还不支持 RTL/BiDi（默认只支持 LTR）。");

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
            throw new NotSupportedException("StubShaper 不支持带 span 的文本。");

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            throw new NotSupportedException("StubShaper 不支持带 span 的文本。");
    }

    /// <summary>
    /// 固定 10px 字符、20px 行高、15px 基线的查询布局。
    /// 行数据由构造参数给出，所有坐标都按字符宽度线性计算，便于断言。
    /// </summary>
    private sealed class QueryTextLayout : ITextLayout, ITextLayoutRangeQuery
    {
        private readonly IReadOnlyList<QueryLine> _lines;
        private readonly double _charWidth;
        private readonly double _lineHeight;
        private readonly double _baseline;

        public QueryTextLayout(
            string text,
            IReadOnlyList<QueryLine> lines,
            double charWidth,
            double lineHeight,
            double baseline)
        {
            TextLength = text.Length;
            _lines = lines;
            _charWidth = charWidth;
            _lineHeight = lineHeight;
            _baseline = baseline;

            var height = 0.0;
            foreach (var line in lines)
                height += lineHeight;

            Size = new Size(MaxWidth(), height);
        }

        public int TextLength { get; }

        public Size Size { get; }

        public double Baseline => _baseline;

        public int LineCount => _lines.Count;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }

        public int GetLineStart(int lineIndex) => _lines[lineIndex].Start;

        public int GetLineEnd(int lineIndex, bool visibleEnd = false)
        {
            var line = _lines[lineIndex];
            return visibleEnd ? line.Start + line.VisibleLength : line.Start + line.Length;
        }

        public double GetLineTop(int lineIndex) => lineIndex * _lineHeight;

        public double GetLineBottom(int lineIndex) => GetLineTop(lineIndex) + _lineHeight;

        public double GetLineBaseline(int lineIndex) => GetLineTop(lineIndex) + _baseline;

        public double GetLineLeft(int lineIndex) => 0;

        public double GetLineRight(int lineIndex) => _lines[lineIndex].Width;

        public int GetLineForOffset(int offset)
        {
            if (offset <= 0)
                return 0;

            if (offset >= TextLength)
                return _lines.Count - 1;

            for (var i = 0; i < _lines.Count; i++)
            {
                if (offset < _lines[i].Start + _lines[i].Length)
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
                y += _lineHeight;
                if (vertical < y)
                    return i;
            }

            return _lines.Count - 1;
        }

        public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true)
        {
            var line = _lines[GetLineForOffset(offset)];
            var local = Math.Clamp(offset - line.Start, 0, line.VisibleLength);
            return local * _charWidth;
        }

        public int GetOffsetForPosition(Point position)
        {
            if (position.Y >= _lines.Count * _lineHeight)
                return TextLength;

            var line = _lines[GetLineForVerticalPosition(position.Y)];
            var local = (int)Math.Floor(Math.Clamp(position.X, 0, line.Width) / _charWidth + 0.5);
            local = Math.Clamp(local, 0, line.VisibleLength);
            return line.Start + local;
        }

        public Rect GetBoundingBox(int offset)
        {
            if (offset >= TextLength)
                return GetCursorRect(offset);

            var line = _lines[GetLineForOffset(offset)];
            var left = GetHorizontalPosition(offset);
            var local = offset - line.Start;
            var width = local >= line.VisibleLength ? 0 : _charWidth;
            return new Rect(left, GetLineTop(GetLineForOffset(offset)), width, _lineHeight);
        }

        public Rect GetCursorRect(int offset)
        {
            var line = GetLineForOffset(offset);
            return new Rect(GetHorizontalPosition(offset), GetLineTop(line), 0, _lineHeight);
        }

        // ---- ITextLayoutRangeQuery ---------------------------------------

        public TextRange GetWordBoundary(int offset)
        {
            if (TextLength == 0)
                return TextRange.Zero;

            var probe = Math.Clamp(offset, 0, TextLength - 1);
            var line = _lines[GetLineForOffset(probe)];
            var visibleEnd = line.Start + line.VisibleLength;

            // 可见字符当成一个单词；换行符单独成段。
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

                var left = (from - line.Start) * _charWidth;
                var right = (to - line.Start) * _charWidth;
                boxes.Add(new Rect(left, GetLineTop(i), right - left, _lineHeight));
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

        private double MaxWidth()
        {
            var width = 0.0;
            foreach (var line in _lines)
                width = Math.Max(width, line.Width);
            return width;
        }
    }

    private sealed class PlainLayout : ITextLayout
    {
        public Size Size => new(70, 20);

        public double Baseline => 15;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }
    }
}
