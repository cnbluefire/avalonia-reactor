using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>标签参数（对应 Compose Material3 <c>Tab</c>）：受控选中态 + 点击激活回调 + 标签内容。</summary>
public sealed record TabProps(
    bool Selected,
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children);

/// <summary>标签行参数（对应 Compose Material3 <c>TabRow</c>）：行排标签并组成选择组，Children 应为标签组件元素。</summary>
public sealed record TabRowProps(
    double Spacing,
    IReadOnlyList<Element> Children);

/// <summary>
/// 标签组件（对应 Compose Material3 <c>Tab</c>）：状态住自持的 <see cref="TabState"/>，
/// 组装声明为普通元素树（双层状态背景含底部指示条、焦点环、点击、焦点、语义、键盘激活）。
/// </summary>
public class TabComponent : Component<TabProps>
{
    private TabState? _state;
    private InteractionSource? _source;
    private Focusable? _focusable;
    private Func<VisualState, Color?>? _backgroundResolver;
    private Func<VisualState, Color?>? _indicatorResolver;
    private Action? _activate;

    TabState State => _state ??= CreateState();

    TabState CreateState()
    {
        _source = new InteractionSource();
        _focusable = new Focusable { InteractionSource = _source };
        var state = new TabState
        {
            Selected = Props.Selected,
            Enabled = Props.Enabled,
            OnClick = Props.OnClick,
        };
        _activate = state.Activate;
        _backgroundResolver = s => !s.Enabled ? null
            : s.Pressed ? s.Theme.SubtleFillColorTertiary
            : s.Hovered ? s.Theme.SubtleFillColorSecondary
            : null;
        _indicatorResolver = s => !state.Selected ? null
            : s.Enabled ? s.Theme.AccentFillColorDefault
            : s.Theme.AccentFillColorDisabled;
        return state;
    }

    public override Element Render()
    {
        var state = State;
        state.Selected = Props.Selected;
        state.Enabled = Props.Enabled;
        state.OnClick = Props.OnClick;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
        semantics.Set(SemanticsProperties.Selected, Props.Selected);

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = new StatefulBackgroundElement(_backgroundResolver)
                {
                    Source = _source, Enabled = Props.Enabled,
                    Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
                }
                .Then(new StatefulBackgroundElement(_indicatorResolver)
                {
                    Source = _source, Enabled = Props.Enabled,
                    Radius = CornerRadius.All(TabControl.IndicatorHeight / 2),
                    BoundsSelector = IndicatorBounds,
                })
                .Then(new FocusRingElement { Source = _source })
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = state })
                .Then(new MinSizeElement(null, TabControl.TabMinHeight))
                .Then(new PaddingElement(TabControl.TabPadding)),
            Children = Props.Children,
        };
    }

    static Rect IndicatorBounds(Rect bounds) =>
        new(bounds.X, bounds.Bottom - TabControl.IndicatorHeight, bounds.Width, TabControl.IndicatorHeight);
}

/// <summary>
/// 标签行组件（对应 Compose Material3 <c>TabRow</c>）：仅行容器与选择组语义，
/// 标签子元素由协调器照常管理。
/// </summary>
public class TabRowComponent : Component<TabRowProps>
{
    public override Element Render()
    {
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.SelectableGroup, true);
        return new ContainerElement
        {
            Layout = LayoutKind.Row,
            Spacing = Props.Spacing,
            Modifier = new SemanticsElement(semantics),
            Children = Props.Children,
        };
    }
}
