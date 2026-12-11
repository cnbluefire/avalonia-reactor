using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>菜单项参数（对应 WinUI <c>MenuFlyoutItem</c>）：激活回调 + 项内容。
/// 选择器弹出层的选中项归 <see cref="ComboBoxItemComponent"/>，本类型只服务菜单语义。</summary>
public sealed record MenuItemProps(
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children);

/// <summary>
/// 菜单项组件（对应 WinUI <c>MenuFlyoutItem</c> 模板）：底色绘制就在本组件
/// （读交互快照决定三态底），参数全在 props 里，没有额外的状态对象。
/// </summary>
public class MenuItemComponent : Component<MenuItemProps>
{
    // 菜单行语义：面板列拉伸时整行同宽（命中区/底色拉满），须把最小宽传到行根。
    internal override bool PropagateMinConstraints => true;

    // WinUI MenuFlyoutItem：Padding 12,8、MinHeight 36、项间间距 8。
    private static readonly Thickness ItemPadding = new(12, 8, 12, 8);
    private const double ItemMinHeight = 36;

    private readonly InteractionSource _source = new();
    private readonly Focusable _focusable;
    private Action<DrawScope>? _draw;
    private Action? _activate;

    public MenuItemComponent()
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

        // MenuFlyoutItem 三态底（MenuFlyoutItemBackground*）：PointerOver=Secondary、Pressed=Tertiary、Disabled=Transparent。
        Color? background;
        if (!state.Enabled)
        {
            background = null;
        }
        else
        {
            background = state.Pressed ? theme.SubtleFillColorTertiary
                : state.Hovered || state.Focused ? theme.SubtleFillColorSecondary
                : null;
        }

        if (background is { } color)
            scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), color);
    }

    public override Element Render()
    {
        _draw ??= Draw;
        _activate ??= Activate;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new ContainerElement
        {
            Layout = LayoutKind.Row,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(this, _draw)
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = this })
                .Then(new MinSizeElement(null, ItemMinHeight))
                .Then(new PaddingElement(ItemPadding)),
            Children = Props.Children,
        };
    }
}
