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
    private static readonly Thickness TabPadding = new(16, 12, 16, 12);
    private const double TabMinHeight = 32;
    private const double IndicatorHeight = 3;

    internal static ContainerNode Create(bool selected, Action? onClick, bool enabled)
    {
        var container = new ContainerNode(
            new BoxLayout
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            NodeKind.Tab);

        var source = new InteractionSource();
        var focusable = new Focusable { InteractionSource = source };
        var state = new TabState
        {
            Selected = selected,
            Enabled = enabled,
            OnClick = onClick,
        };

        var clickable = new Clickable
        {
            Enabled = enabled,
            InteractionSource = source,
            OnClick = state.Activate,
        };
        var semantics = new Semantics { Role = SemanticsRole.Tab };
        semantics.Configuration.Set(SemanticsProperties.Selected, selected);
        var key = new KeyActivateModifierNode
        {
            Enabled = enabled,
            Callback = state.Activate,
            Holder = state,
        };

        container.Modifiers.AddPinned(new StatefulBackgroundModifierNode
        {
            Source = source,
            Enabled = enabled,
            Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
            ColorResolver = s => !s.Enabled ? null
                : s.Pressed ? s.Theme.SubtleFillColorTertiary
                : s.Hovered ? s.Theme.SubtleFillColorSecondary
                : null,
        });
        container.Modifiers.AddPinned(new StatefulBackgroundModifierNode
        {
            Source = source,
            Enabled = enabled,
            Radius = CornerRadius.All(IndicatorHeight / 2),
            BoundsSelector = bounds => new Rect(bounds.X, bounds.Bottom - IndicatorHeight, bounds.Width, IndicatorHeight),
            ColorResolver = s => !state.Selected ? null
                : s.Enabled ? s.Theme.AccentFillColorDefault
                : s.Theme.AccentFillColorDisabled,
        });
        container.Modifiers.AddPinned(new FocusRingModifierNode { Source = source });
        container.Modifiers.AddPinned(clickable);
        container.Modifiers.AddPinned(focusable);
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(key);
        container.Modifiers.AddPinned(new MinSizeModifierNode(null, TabMinHeight));
        container.Modifiers.AddPinned(new PaddingModifierNode(TabPadding));
        return container;
    }

    /// <summary>声明层更新路径：新参数写入状态对象与节点属性（选中态同步语义配置）。</summary>
    internal static void Update(ContainerNode container, bool selected, Action? onClick, bool enabled)
    {
        var state = StateOf(container);
        state.Selected = selected;
        state.OnClick = onClick;
        state.Enabled = enabled;

        container.Modifiers.Find<Clickable>()!.Enabled = enabled;
        container.Modifiers.Find<KeyActivateModifierNode>()!.Enabled = enabled;
        foreach (var background in container.Modifiers.FindAll<StatefulBackgroundModifierNode>())
            background.Enabled = enabled;

        var semantics = container.Modifiers.Find<Semantics>()!;
        semantics.Configuration.Set(SemanticsProperties.Selected, selected);
    }

    internal static TabState StateOf(ContainerNode container) =>
        (TabState)container.Modifiers.Find<KeyActivateModifierNode>()!.Holder!;
}

/// <summary>
/// 组合式标签行组装工厂（对应 WinUI3 <c>SelectorBar</c>）：通用容器（RowLayout 行排，种类 TabRow），
/// 仅钉一个 SelectableGroup 语义节点；指示条由各标签的背景件自绘（无行级滑动指示动画）。
/// </summary>
internal static class TabRowControl
{
    internal static ContainerNode Create(double spacing)
    {
        var container = new ContainerNode(new RowLayout(spacing), NodeKind.TabRow);
        container.Modifiers.AddPinned(new Semantics { SelectableGroup = true });
        return container;
    }

    /// <summary>声明层更新路径：更换行排策略并失效量测。</summary>
    internal static void Update(ContainerNode container, double spacing)
    {
        container.MeasurePolicy = new RowLayout(spacing);
        container.InvalidateMeasure();
    }
}
