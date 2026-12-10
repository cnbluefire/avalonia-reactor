using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>按钮参数（对应 Compose Material3 <c>Button</c>）：变体 + 激活回调 + 内容子元素。</summary>
public sealed record ButtonProps(
    ButtonVariant Variant,
    Action? OnClick,
    bool Enabled,
    bool IsDefault,
    IReadOnlyList<Element> Children);

/// <summary>
/// 按钮组件（对应 Compose Material3 <c>Button</c>）：句柄状态住自持的 <see cref="ButtonHandle"/>，
/// 组装声明为普通元素树（状态背景/双层边框的解析委托读交互快照、焦点环、点击、焦点、语义、键盘激活）。
/// </summary>
public class ButtonComponent : Component<ButtonProps>
{
    private ButtonHandle? _handle;
    private InteractionSource? _source;
    private Focusable? _focusable;
    private Func<VisualState, Color?>? _backgroundResolver;
    private Func<VisualState, Color?>? _borderResolver;
    private Func<VisualState, Color?>? _defaultBorderResolver;
    private Action? _activate;

    ButtonHandle Handle => _handle ??= CreateHandle();

    ButtonHandle CreateHandle()
    {
        _source = new InteractionSource();
        _focusable = new Focusable { InteractionSource = _source };
        var handle = new ButtonHandle(_focusable)
        {
            Variant = Props.Variant,
            Enabled = Props.Enabled,
            IsDefault = Props.IsDefault,
            OnClick = Props.OnClick,
        };
        _activate = handle.Activate;
        _backgroundResolver = state => ButtonControl.ResolveBackground(handle, state);
        _borderResolver = state => ButtonControl.ResolveBorder(handle, state);
        _defaultBorderResolver = state => handle.IsDefault ? state.Theme.AccentFillColorDefault : null;
        return handle;
    }

    public override Element Render()
    {
        var handle = Handle;
        handle.Variant = Props.Variant;
        handle.Enabled = Props.Enabled;
        handle.IsDefault = Props.IsDefault;
        handle.OnClick = Props.OnClick;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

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
                .Then(new StatefulBorderElement(_borderResolver)
                {
                    Source = _source, Enabled = Props.Enabled,
                    Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
                })
                .Then(new StatefulBorderElement(_defaultBorderResolver)
                {
                    Source = _source, Enabled = Props.Enabled,
                    Radius = CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 2)),
                    Inset = 2,
                })
                .Then(new FocusRingElement { Source = _source })
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = handle })
                .Then(new MinSizeElement(null, ButtonControl.ButtonMinHeight))
                .Then(new PaddingElement(ButtonControl.ButtonPadding)),
            Children = Props.Children,
        };
    }
}
