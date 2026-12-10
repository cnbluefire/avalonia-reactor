using System;
using Reactor.Core;

namespace Reactor.Declarative.Tests;

internal sealed class FixedTextShaper : AvaloniaTextShaper
{
    public override ITextLayout Create(string text, TextStyle style, double maxWidth) =>
        new FixedTextLayout(new Size(text.Length * 8, 16));

    public override ITextLayout Create(
        string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
        Create(text, style, maxWidth);

    public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
        throw new NotSupportedException("FixedTextShaper 不支持带 span 的文本。");

    public override ITextLayout Create(
        AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
        throw new NotSupportedException("FixedTextShaper 不支持带 span 的文本。");

    private sealed class FixedTextLayout : ITextLayout
    {
        public FixedTextLayout(Size size)
        {
            Size = size;
        }

        public Size Size { get; }

        public double Baseline => 12;

        public void Draw(ITextDrawingContext context, Point origin, Color color) =>
            context.DrawTextLayout(this, origin, color);
    }
}
