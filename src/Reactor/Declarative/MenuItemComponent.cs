using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>菜单项参数（对应 Compose Material3 <c>DropdownMenuItem</c>）：激活回调 + 项内容。</summary>
public sealed record MenuItemProps(
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children);

/// <summary>
/// 菜单项组件（对应 Compose Material3 <c>DropdownMenuItem</c>）：状态住自持的 <see cref="MenuItemState"/>，
/// 组装声明为普通元素树（状态背景、点击、焦点、语义、键盘激活、最小高与内边距）。
/// </summary>
public class MenuItemComponent : Component<MenuItemProps>
{
    private MenuItemState? _state;
    private InteractionSource? _source;
    private Focusable? _focusable;
    private Func<VisualState, Color?>? _backgroundResolver;
    private Action? _activate;

    MenuItemState State => _state ??= CreateState();

    MenuItemState CreateState()
    {
        _source = new InteractionSource();
        _focusable = new Focusable { InteractionSource = _source };
        var state = new MenuItemState { Enabled = Props.Enabled, OnClick = Props.OnClick };
        _activate = state.Activate;
        _backgroundResolver = s => !s.Enabled ? null
            : s.Pressed ? s.Theme.SubtleFillColorTertiary
            : s.Hovered || s.Focused ? s.Theme.SubtleFillColorSecondary
            : null;
        return state;
    }

    public override Element Render()
    {
        var state = State;
        state.Enabled = Props.Enabled;
        state.OnClick = Props.OnClick;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new ContainerElement
        {
            Layout = LayoutKind.Row,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = new StatefulBackgroundElement(_backgroundResolver)
                {
                    Source = _source, Enabled = Props.Enabled,
                    Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
                }
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = state })
                .Then(new MinSizeElement(null, MenuItemControl.ItemMinHeight))
                .Then(new PaddingElement(MenuItemControl.ItemPadding)),
            Children = Props.Children,
        };
    }
}
