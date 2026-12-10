using System;

namespace Reactor.Core;

/// <summary>
/// 标签状态持有者（纯状态对象，对应 WinUI3 <c>SelectorBarItem</c>/<c>TabViewItem</c> 的参数面）：
/// 工厂持有并在更新时写入选中/启用/回调；颜色规则在工厂的解析委托里，节点本身通用。
/// </summary>
internal sealed class TabState
{
    internal bool Selected { get; set; }

    internal bool Enabled { get; set; } = true;

    internal Action? OnClick { get; set; }

    internal void Activate()
    {
        if (Enabled)
            OnClick?.Invoke();
    }
}

/// <summary>
/// 组合式标签组装工厂（供声明层工厂与测试共用同一套接线，对应 Compose 的可选行项组合方式）：
/// 通用容器节点（Box 居中，种类 Tab）+ 通用件拼装——状态背景（悬停/按下 Subtle 底）、
/// 指示条背景（边界选择器收成底部 3px、选中显 Accent）、焦点环、Clickable（写交互快照）、
/// Focusable、Semantics（角色 Tab + Selected）、通用键盘激活、最小高与内边距布局节点。
/// </summary>
internal static class TabControl
{
    // WinUI SelectorBarItem：Padding 16,12、MinHeight 32、指示条高 3。
    internal static readonly Thickness TabPadding = new(16, 12, 16, 12);
    internal const double TabMinHeight = 32;
    internal const double IndicatorHeight = 3;

    internal static TabState StateOf(ContainerNode container) =>
        (TabState)container.Modifiers.Find<KeyActivateModifierNode>()!.Holder!;
}

