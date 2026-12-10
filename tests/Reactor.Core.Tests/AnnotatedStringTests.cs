using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class AnnotatedStringTests
{
    private static readonly Color Red = Color.FromRgb(255, 0, 0);
    private static readonly Color Blue = Color.FromRgb(0, 0, 255);

    [Fact]
    public void Builder_Records_Style_Ranges()
    {
        var builder = new AnnotatedString.Builder();
        builder.Append("Hi ");
        builder.WithStyle(new SpanStyle(Weight: FontWeight.Bold), b => b.Append("there"));
        builder.Append("!");

        var text = builder.ToAnnotatedString();

        Assert.Equal("Hi there!", text.Text);
        var span = Assert.Single(text.SpanStyles);
        Assert.Equal(3, span.Start);
        Assert.Equal(8, span.End);
        Assert.Equal(FontWeight.Bold, span.Item.Weight);
    }

    [Fact]
    public void Nested_Styles_Are_Recorded_Inside_Out()
    {
        var builder = new AnnotatedString.Builder();
        builder.WithStyle(new SpanStyle(Color: Red), outer =>
        {
            outer.Append("a");
            outer.WithStyle(new SpanStyle(Color: Blue), inner => inner.Append("b"));
            outer.Append("c");
        });

        var text = builder.ToAnnotatedString();

        Assert.Equal("abc", text.Text);
        Assert.Equal(2, text.SpanStyles.Count);

        // 内层先出栈，范围是 [1,2)；外层是 [0,3)。
        Assert.Equal(new AnnotatedRange<SpanStyle>(new SpanStyle(Color: Blue), 1, 2), text.SpanStyles[0]);
        Assert.Equal(new AnnotatedRange<SpanStyle>(new SpanStyle(Color: Red), 0, 3), text.SpanStyles[1]);
    }

    [Fact]
    public void Merge_Prefers_Specified_Fields_From_Other()
    {
        var baseStyle = new SpanStyle(Color: Red, FontSize: 20);
        var overlay = new SpanStyle(Weight: FontWeight.Bold, Color: Blue);

        var merged = baseStyle.Merge(overlay);

        Assert.Equal(Blue, merged.Color);
        Assert.Equal(20, merged.FontSize);
        Assert.Equal(FontWeight.Bold, merged.Weight);
    }

    [Fact]
    public void SubSequence_Clips_And_Shifts_Spans()
    {
        var text = new AnnotatedString("hello")
            .WithStyle(new SpanStyle(Color: Red), 1, 4);

        var sub = text.SubSequence(2, 5);

        Assert.Equal("llo", sub.Text);
        var span = Assert.Single(sub.SpanStyles);
        Assert.Equal(0, span.Start);
        Assert.Equal(2, span.End);
        Assert.Equal(Red, span.Item.Color);
    }

    [Fact]
    public void Out_Of_Range_Style_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AnnotatedString("abc").WithStyle(default, 0, 4));

        var builder = new AnnotatedString.Builder().Append("abc");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.AddStyle(default, 1, 5));
    }

    [Fact]
    public void Unclosed_Builder_Style_Is_Rejected()
    {
        var builder = new AnnotatedString.Builder().Append("abc");
        builder.PushStyle(new SpanStyle(Color: Red));

        Assert.Throws<InvalidOperationException>(() => builder.ToAnnotatedString());
    }

    [Fact]
    public void Equality_Covers_Text_And_Style_Ranges()
    {
        var first = new AnnotatedString("abc").WithStyle(new SpanStyle(Color: Red), 0, 2);
        var same = new AnnotatedString("abc").WithStyle(new SpanStyle(Color: Red), 0, 2);
        var different = new AnnotatedString("abc").WithStyle(new SpanStyle(Color: Blue), 0, 2);

        Assert.Equal(first, same);
        Assert.NotEqual(first, different);
        Assert.NotEqual(first, new AnnotatedString("abd").WithStyle(new SpanStyle(Color: Red), 0, 2));
    }

    [Fact]
    public void Append_AnnotatedString_Offsets_Styles()
    {
        var suffix = new AnnotatedString("bc").WithStyle(new SpanStyle(Color: Blue), 0, 2);

        var text = new AnnotatedString.Builder()
            .Append("a")
            .Append(suffix)
            .ToAnnotatedString();

        Assert.Equal("abc", text.Text);
        var span = Assert.Single(text.SpanStyles);
        Assert.Equal(1, span.Start);
        Assert.Equal(3, span.End);
    }

    [Fact]
    public void TextMeasurer_Caches_Equal_Inputs()
    {
        var shaper = new RecordingAnnotatedShaper();
        var measurer = new TextMeasurer(shaper);
        var text = new AnnotatedString("hello").WithStyle(new SpanStyle(Color: Red), 0, 2);

        var first = measurer.Measure(text, TextStyle.Default, 100);
        var second = measurer.Measure(new AnnotatedString("hello").WithStyle(new SpanStyle(Color: Red), 0, 2), TextStyle.Default, 100);

        Assert.Same(first, second);
        Assert.Equal(1, shaper.AnnotatedCreateCount);
        Assert.Equal(50, first.Size.Width);
        Assert.Equal(16, first.Size.Height);
    }

    [Fact]
    public void TextMeasurer_ReMeasures_On_Width_Change()
    {
        var shaper = new RecordingAnnotatedShaper();
        var measurer = new TextMeasurer(shaper);
        var text = new AnnotatedString("hello").WithStyle(new SpanStyle(Color: Red), 0, 2);

        var first = measurer.Measure(text, TextStyle.Default, 100);
        var second = measurer.Measure(text, TextStyle.Default, 40);

        Assert.NotSame(first, second);
        Assert.Equal(2, shaper.AnnotatedCreateCount);
    }

    [Fact]
    public void TextMeasurer_Rejects_Spans_When_Shaper_Cannot_Style_Runs()
    {
        var measurer = new TextMeasurer(new PlainShaper());
        var text = new AnnotatedString("hello").WithStyle(new SpanStyle(Color: Red), 0, 2);

        var error = Assert.Throws<NotSupportedException>(() =>
            measurer.Measure(text, TextStyle.Default, 100));

        Assert.Contains("不支持带 span", error.Message);
    }

    [Fact]
    public void TextMeasurer_Splits_Partial_Paragraph_Style()
    {
        var shaper = new RecordingAnnotatedShaper();
        var measurer = new TextMeasurer(shaper);
        var text = new AnnotatedString("hello")
            .WithParagraphStyle(new ParagraphStyle(TextAlign: TextAlignment.Center), 1, 3);

        var result = measurer.Measure(text, TextStyle.Default, 100);

        // "h" / "el" / "lo" 三段，各 16 高；最宽 20。
        Assert.Equal(new Size(20, 48), result.Size);
        Assert.Equal(3, shaper.PlainCreateCount);
        Assert.Equal(0, shaper.AnnotatedCreateCount);
    }

    [Fact]
    public void TextNode_Measures_Annotated_Text_And_Resets_Styles_On_Plain_Text()
    {
        var shaper = new RecordingAnnotatedShaper();
        var annotated = new AnnotatedString("hello").WithStyle(new SpanStyle(Color: Red), 0, 2);
        var node = new TextNode(shaper, annotated, TextStyle.Default);

        node.Measure(Constraints.Loose(100, 100), new MeasureContext { TextShaper = shaper });

        Assert.Equal(new Size(50, 16), node.Size);
        Assert.Same(annotated, node.AnnotatedText);
        Assert.Equal(annotated, shaper.LastAnnotated);

        node.Text = "hey";

        Assert.Equal("hey", node.Text);
        Assert.Empty(node.AnnotatedText.SpanStyles);

        node.Measure(Constraints.Loose(100, 100), new MeasureContext { TextShaper = shaper });
        Assert.Equal(1, shaper.PlainCreateCount);
    }

    [Fact]
    public void Span_Merge_Covers_LetterSpacing_And_BaselineShift()
    {
        var merged = new SpanStyle(LetterSpacing: 1, BaselineShift: 2)
            .Merge(new SpanStyle(LetterSpacing: 3));

        Assert.Equal(3, merged.LetterSpacing);
        Assert.Equal(2, merged.BaselineShift);
    }

    [Fact]
    public void Builder_Records_Inline_Content_And_Clipping_Keeps_Alternate_Text_In_Sync()
    {
        var placeholder = new Placeholder(24, 16, PlaceholderVerticalAlign.Center);

        var text = new AnnotatedString.Builder()
            .Append("a")
            .AppendInlineContent("IMG", placeholder)
            .Append("b")
            .ToAnnotatedString();

        Assert.Equal("aIMGb", text.Text);
        var inline = Assert.Single(text.InlineContents);
        Assert.Equal(new TextRange(1, 4), new TextRange(inline.Start, inline.End));
        Assert.Equal("IMG", inline.Item.AlternateText);
        Assert.Equal(placeholder, inline.Item.Placeholder);

        var sub = text.SubSequence(2, 5);

        Assert.Equal("MGb", sub.Text);
        var clipped = Assert.Single(sub.InlineContents);
        Assert.Equal(new TextRange(0, 2), new TextRange(clipped.Start, clipped.End));
        Assert.Equal("MG", clipped.Item.AlternateText);
        Assert.Equal(placeholder, clipped.Item.Placeholder);
    }

    [Fact]
    public void Inline_Content_Range_Must_Match_Alternate_Text_And_Not_Overlap()
    {
        var placeholder = new Placeholder(10, 10);
        var content = new InlineTextContent("X", placeholder);

        var text = new AnnotatedString("abc");
        Assert.Throws<ArgumentException>(() => text.WithInlineContent(content, 0, 2));

        var withInline = text.WithInlineContent(content, 1, 2);
        Assert.Throws<ArgumentException>(() =>
            withInline.WithInlineContent(new InlineTextContent("Y", placeholder), 1, 2));
    }

    [Fact]
    public void Equality_Covers_Inline_Content()
    {
        var placeholder = new Placeholder(10, 10);
        var first = new AnnotatedString("ab").WithInlineContent(
            new InlineTextContent("a", placeholder), 0, 1);
        var same = new AnnotatedString("ab").WithInlineContent(
            new InlineTextContent("a", placeholder), 0, 1);
        var different = new AnnotatedString("ab").WithInlineContent(
            new InlineTextContent("a", new Placeholder(20, 10)), 0, 1);

        Assert.Equal(first, same);
        Assert.NotEqual(first, different);
    }

    [Fact]
    public void TextMeasurer_Passes_Layout_Direction_And_Caches_Per_Direction()
    {
        var shaper = new DirectionRecordingShaper();
        var measurer = new TextMeasurer(shaper);
        var text = new AnnotatedString("abc");

        var rtl = measurer.Measure(text, TextStyle.Default, 100, LayoutDirection.Rtl);
        var ltr = measurer.Measure(text, TextStyle.Default, 100);

        Assert.Equal(LayoutDirection.Rtl, rtl.LayoutDirection);
        Assert.Equal(LayoutDirection.Ltr, ltr.LayoutDirection);
        Assert.Equal(LayoutDirection.Ltr, shaper.LastDirection);
        Assert.Equal(2, shaper.CallCount);
    }

    private sealed class RecordingAnnotatedShaper : AvaloniaTextShaper
    {
        public int AnnotatedCreateCount { get; private set; }

        public int PlainCreateCount { get; private set; }

        public AnnotatedString? LastAnnotated { get; private set; }

        public override ITextLayout Create(string text, TextStyle style, double maxWidth)
        {
            PlainCreateCount++;
            return new TestLayout(text);
        }

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth)
        {
            AnnotatedCreateCount++;
            LastAnnotated = text;
            return new TestLayout(text.Text);
        }

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);
    }

    private sealed class DirectionRecordingShaper : AvaloniaTextShaper
    {
        public int CallCount { get; private set; }

        public LayoutDirection LastDirection { get; private set; }

        public override ITextLayout Create(string text, TextStyle style, double maxWidth)
        {
            CallCount++;
            return new TestLayout(text);
        }

        public override ITextLayout Create(
            string text,
            TextStyle style,
            double maxWidth,
            LayoutDirection layoutDirection)
        {
            CallCount++;
            LastDirection = layoutDirection;
            return new TestLayout(text);
        }
    }

    private sealed class PlainShaper : AvaloniaTextShaper
    {
        public override ITextLayout Create(string text, TextStyle style, double maxWidth) => new TestLayout(text);

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
            throw new NotSupportedException("PlainShaper 不支持带 span 的文本。");

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            throw new NotSupportedException("PlainShaper 不支持带 span 的文本。");
    }

    private sealed class TestLayout : ITextLayout
    {
        public TestLayout(string text)
        {
            Size = new Size(text.Length * 10, 16);
        }

        public Size Size { get; }

        public double Baseline => 12;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }
    }
}
