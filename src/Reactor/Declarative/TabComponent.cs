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
/// 标签组件（对应 Compose Material3 <c>Tab</c>）：绘制（底色 + 底部指示条 + 焦点环）就在本组件，
/// 读交互快照直接画；参数全在 props 里，没有额外的状态对象。
/// </summary>
public class TabComponent : Component<TabProps>
{
    // WinUI SelectorBarItem：Padding 16,12、MinHeight 32、指示条高 3。
    private static readonly Thickness TabPadding = new(16, 12, 16, 12);
    private const double TabMinHeight = 32;
    private const double IndicatorHeight = 3;

    private readonly InteractionSource _source = new();
    private readonly Focusable _focusable;
    private Action<DrawScope>? _draw;
    private Action? _activate;

    public TabComponent()
    {
        _focusable = new Focusable { InteractionSource = _source };
    }

    internal void Activate()
    {
        if (Props.Enabled)
            Props.OnClick?.Invoke();
    }

    void Draw(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var state = _source.CaptureState(theme, Props.Enabled);
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        Color? background = !state.Enabled ? null
            : state.Pressed ? theme.SubtleFillColorTertiary
            : state.Hovered ? theme.SubtleFillColorSecondary
            : null;
        if (background is { } color)
            scope.Fill(bounds, radius, color);

        if (Props.Selected)
        {
            var indicator = new Rect(bounds.X, bounds.Bottom - IndicatorHeight, bounds.Width, IndicatorHeight);
            scope.Fill(
                indicator,
                CornerRadius.All(IndicatorHeight / 2),
                state.Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled);
        }

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    public override Element Render()
    {
        _draw ??= Draw;
        _activate ??= Activate;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
        semantics.Set(SemanticsProperties.Selected, Props.Selected);

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(this, _draw)
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = this })
                .Then(new MinSizeElement(null, TabMinHeight))
                .Then(new PaddingElement(TabPadding)),
            Children = Props.Children,
        };
    }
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
