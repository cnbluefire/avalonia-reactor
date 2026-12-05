using System;
using Reactor.Core;

namespace Reactor.Declarative.Tests;

internal sealed class FixedTextShaper : ITextShaper
{
    public ITextLayout Create(string text, TextStyle style, double maxWidth) =>
        new FixedTextLayout(new Size(text.Length * 8, 16));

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
