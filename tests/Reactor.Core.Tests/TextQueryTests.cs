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

    private sealed class StubShaper : ITextShaper
    {
        private readonly ITextLayout _layout;

        public StubShaper(ITextLayout layout) => _layout = layout;

        public ITextLayout Create(string text, TextStyle style, double maxWidth) => _layout;
    }

    /// <summary>
    /// 固定 10px 字符、20px 行高、15px 基线的查询布局。
    /// 行数据由构造参数给出，所有坐标都按字符宽度线性计算，便于断言。
    /// </summary>
    private sealed class QueryTextLayout : ITextLayout, ITextLayoutQuery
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
