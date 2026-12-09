using System;
using Reactor.Core;

namespace Reactor.Demo;

/// <summary>
/// 确定性文本整形：不依赖字体、平台或 Avalonia，供 <c>--selftest</c> 在无 UI 环境里跑通。
/// 每个字符固定 8×16，换行只用来验证布局确实调用了整形结果。
/// </summary>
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
