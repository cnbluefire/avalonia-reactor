using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>导航项数据（对应 WinUI <c>NavigationViewItem</c>）：标签 + Tag + 图标 + 内容 + 子项（组）。
/// Tag 为空时以 Label 作选择键。IsHeader 为 true 时是分组头（Label 空为分隔线）。</summary>
public sealed record NavigationItem(
    string Label,
    string? Tag = null,
    Element? Icon = null,
    Element? Content = null,
    IReadOnlyList<NavigationItem>? Children = null,
    bool IsHeader = false,
    bool IsEnabled = true)
{
    /// <summary>有效选择键（Tag 缺省回落 Label）。</summary>
    public string EffectiveTag => Tag ?? Label;
}

/// <summary>导航窗格显示模式（对应 WinUI <c>NavigationViewPaneDisplayMode</c>；Left 家族 + Auto）。</summary>
