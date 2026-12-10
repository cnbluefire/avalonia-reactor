using System;

namespace Reactor.Core;

/// <summary>
/// 占位内容在行内的垂直对齐方式。对应 Compose 的 <c>PlaceholderVerticalAlign</c>。
///
/// 名字里的 “Text” 前缀表示“相对相邻文字”，而不是相对整行；
/// 例如 <see cref="TextTop"/> 对齐相邻文字的顶边，<see cref="Top"/> 对齐整行顶边。
/// </summary>
public enum PlaceholderVerticalAlign
{
    /// <summary>占位框底边对齐基线。</summary>
    AboveBaseline,

    /// <summary>占位框顶边对齐整行顶边。</summary>
    Top,

    /// <summary>占位框底边对齐整行底边。</summary>
    Bottom,

    /// <summary>占位框中心对齐整行中心。</summary>
    Center,

    /// <summary>占位框顶边对齐相邻文字顶边。</summary>
    TextTop,

    /// <summary>占位框底边对齐相邻文字底边。</summary>
    TextBottom,

    /// <summary>占位框中心对齐相邻文字中心。</summary>
    TextCenter,
}

/// <summary>
/// 文本行内预留的矩形框。对应 Compose 的 <c>Placeholder</c>。
///
/// 文本布局只负责“按宽高预留空间并回答它的包围盒”；框里画什么由上层决定。
/// 尺寸单位是布局像素（DIP），不是 Compose 的 sp/em；调用方需要自己换算。
/// </summary>
public readonly record struct Placeholder(
    double Width,
    double Height,
    PlaceholderVerticalAlign VerticalAlign = PlaceholderVerticalAlign.AboveBaseline)
{
    public Size Size => new(Width, Height);

    public void Validate()
    {
        if (double.IsNaN(Width) || double.IsInfinity(Width) || Width < 0)
            throw new ArgumentOutOfRangeException(nameof(Width), Width, "占位宽度必须是非负有限值。");

        if (double.IsNaN(Height) || double.IsInfinity(Height) || Height < 0)
            throw new ArgumentOutOfRangeException(nameof(Height), Height, "占位高度必须是非负有限值。");
    }
}

/// <summary>
/// 一段被行内内容替换的文本。对应 Compose foundation 层的 <c>InlineTextContent</c>：
/// 文本里先放 <see cref="AlternateText"/>，布局时用 <see cref="Placeholder"/> 的尺寸
/// 替换这一段的宽度。
///
/// 本层不组合 UI，所以不携带 Compose 的 <c>children</c> 可组合函数；
/// 渲染方从 <see cref="AnnotatedString.InlineContents"/> 拿到范围和尺寸后自行绘制。
/// </summary>
public sealed record InlineTextContent
{
    public InlineTextContent(string alternateText, Placeholder placeholder)
    {
        if (string.IsNullOrEmpty(alternateText))
            throw new ArgumentException("行内内容必须有非空的替代文本。", nameof(alternateText));

        placeholder.Validate();

        AlternateText = alternateText;
        Placeholder = placeholder;
    }

    public string AlternateText { get; init; }

    public Placeholder Placeholder { get; init; }
}
