using System;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>固定尺寸文本（字符宽 8、行高 16、基线 12），避免测试依赖 Avalonia 字体系统。</summary>
internal sealed class FixedTextShaper : AvaloniaTextShaper
{
    public override ITextLayout Create(string text, TextStyle style, double maxWidth) =>
        new FixedTextLayout(text, maxWidth);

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
        public FixedTextLayout(string text, double maxWidth)
        {
            var width = text.Length * 8;
            Size = new Size(
                double.IsInfinity(maxWidth) ? width : Math.Min(width, maxWidth),
                16);
        }

        public Size Size { get; }

        public double Baseline => 12;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }
    }
}
