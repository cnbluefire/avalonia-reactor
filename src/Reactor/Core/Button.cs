using System;

namespace Reactor.Core;

/// <summary>按钮变体（对应 WinUI 的 AccentButtonStyle / 默认 Button / SubtleButton）。</summary>
public enum ButtonVariant
{
    /// <summary>强调按钮（accent 底，对应 WinUI AccentButtonStyle）。</summary>
    Filled,

    /// <summary>标准按钮（描边 + 半透明底，对应 WinUI 默认 Button）。</summary>
    Outlined,

    /// <summary>微妙按钮（透明底 + 悬停/按下底色，对应 WinUI SubtleButton）。</summary>
    Text,
}

/// <summary>
/// 按钮句柄（纯状态对象）：工厂持有并在更新时写入变体/启用/默认态与回调；
/// 浮层默认按钮解析经此句柄拿到焦点目标与激活入口（不依赖任何专用绘制节点）。
/// </summary>
internal sealed class ButtonHandle
{
    internal ButtonHandle(Focusable focusable) => Focusable = focusable;

    internal Focusable Focusable { get; }

    internal ButtonVariant Variant { get; set; }

    internal bool Enabled { get; set; } = true;

    internal bool IsDefault { get; set; }

    internal Action? OnClick { get; set; }

    internal void Activate()
    {
        if (Enabled)
            OnClick?.Invoke();
    }
}

/// <summary>
/// 组合式按钮组装工厂（供声明层工厂与测试共用同一套接线，对应 Compose Button 的组合方式）：
/// 通用容器节点（Box 居中，种类 Button）+ 通用件拼装——状态背景/双层边框（解析委托读交互快照）、
/// 焦点环、Clickable（写交互快照）、Focusable、Semantics、通用键盘激活、最小高与内边距布局节点。
/// 控件的颜色规则活在解析委托里（组装层），视觉节点保持通用；<see cref="ButtonHandle"/> 持有参数状态。
/// </summary>
internal static class ButtonControl
{
    // WinUI Button 模板：Padding 11,5,11,6、MinHeight 32、CornerRadius 4。
    private static readonly Thickness ButtonPadding = new(11, 5, 11, 6);
    private const double ButtonMinHeight = 32;

    internal static ContainerNode Create(
        ButtonVariant variant, Action? onClick, bool enabled, bool isDefault)
    {
        var container = new ContainerNode(
            new BoxLayout
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            NodeKind.Button);

        var source = new InteractionSource();
        var focusable = new Focusable { InteractionSource = source };
        var handle = new ButtonHandle(focusable)
        {
            Variant = variant,
            Enabled = enabled,
            IsDefault = isDefault,
            OnClick = onClick,
        };

        var clickable = new Clickable
        {
            Enabled = enabled,
            InteractionSource = source,
            OnClick = handle.Activate,
        };
        var semantics = new Semantics { Role = SemanticsRole.Button };
        var key = new KeyActivateModifierNode
        {
            Enabled = enabled,
            Callback = handle.Activate,
            Holder = handle,
        };

        container.Modifiers.AddPinned(CreateBackground(handle, source, enabled));
        container.Modifiers.AddPinned(CreateBorder(handle, source, enabled, inset: 0));
        container.Modifiers.AddPinned(CreateDefaultBorder(handle, source, enabled));
        container.Modifiers.AddPinned(new FocusRingModifierNode { Source = source });
        container.Modifiers.AddPinned(clickable);
        container.Modifiers.AddPinned(focusable);
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(key);
        container.Modifiers.AddPinned(new MinSizeModifierNode(null, ButtonMinHeight));
        container.Modifiers.AddPinned(new PaddingModifierNode(ButtonPadding));
        return container;
    }

    /// <summary>声明层更新路径：新参数写入句柄与各节点属性（解析委托读句柄、天然跟随）。</summary>
    internal static void Update(
        ContainerNode container, ButtonVariant variant, Action? onClick, bool enabled, bool isDefault)
    {
        var handle = HandleOf(container);
        handle.Variant = variant;
        handle.OnClick = onClick;
        handle.Enabled = enabled;
        handle.IsDefault = isDefault;

        container.Modifiers.Find<Clickable>()!.Enabled = enabled;
        var key = container.Modifiers.Find<KeyActivateModifierNode>()!;
        key.Enabled = enabled;

        foreach (var background in container.Modifiers.FindAll<StatefulBackgroundModifierNode>())
            background.Enabled = enabled;
        foreach (var border in container.Modifiers.FindAll<StatefulBorderModifierNode>())
            border.Enabled = enabled;
    }

    internal static ButtonHandle HandleOf(ContainerNode container) =>
        (ButtonHandle)container.Modifiers.Find<KeyActivateModifierNode>()!.Holder!;

    static StatefulBackgroundModifierNode CreateBackground(ButtonHandle handle, InteractionSource source, bool enabled) =>
        new()
        {
            Source = source,
            Enabled = enabled,
            Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
            ColorResolver = state => ResolveBackground(handle, state),
        };

    static StatefulBorderModifierNode CreateBorder(ButtonHandle handle, InteractionSource source, bool enabled, double inset) =>
        new()
        {
            Source = source,
            Enabled = enabled,
            Radius = CornerRadius.All(UiTheme.ControlCornerRadius),
            Inset = inset,
            ColorResolver = state => ResolveBorder(handle, state),
        };

    // 默认按钮双描边：内缩 2 的第二层 Accent 边（模板外框在焦点环之下、底色之上）。
    static StatefulBorderModifierNode CreateDefaultBorder(ButtonHandle handle, InteractionSource source, bool enabled) =>
        new()
        {
            Source = source,
            Enabled = enabled,
            Radius = CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 2)),
            Inset = 2,
            ColorResolver = state => handle.IsDefault ? state.Theme.AccentFillColorDefault : null,
        };

    /// <summary>由变体与启用/悬停/按下态决定的底色；无底返回 null（Subtle 常态透明）。</summary>
    static Color? ResolveBackground(ButtonHandle handle, VisualState state)
    {
        var theme = state.Theme;
        var hovered = state.Enabled && state.Hovered;
        var pressed = state.Enabled && state.Pressed;
        if (!state.Enabled)
        {
            return handle.Variant switch
            {
                ButtonVariant.Filled => theme.AccentFillColorDisabled,
                ButtonVariant.Outlined => theme.ControlFillColorDisabled,
                _ => null,
            };
        }

        return handle.Variant switch
        {
            // AccentButton：Default/Secondary(hover)/Tertiary(pressed)。
            ButtonVariant.Filled => pressed ? theme.AccentFillColorTertiary
                : hovered ? theme.AccentFillColorSecondary
                : theme.AccentFillColorDefault,
            // 标准 Button：ControlFill 三级。
            ButtonVariant.Outlined => pressed ? theme.ControlFillColorTertiary
                : hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault,
            // SubtleButton：透明 → Secondary → Tertiary。
            _ => pressed ? theme.SubtleFillColorTertiary
                : hovered ? theme.SubtleFillColorSecondary
                : null,
        };
    }

    /// <summary>由变体决定的边框色（ elevation 渐变近似为纯色描边）。</summary>
    static Color? ResolveBorder(ButtonHandle handle, VisualState state)
    {
        var theme = state.Theme;
        var pressed = state.Enabled && state.Pressed;
        return handle.Variant switch
        {
            ButtonVariant.Filled => pressed || !state.Enabled ? null : theme.ControlStrokeColorOnAccentDefault,
            ButtonVariant.Outlined => theme.ControlStrokeColorDefault,
            _ => null,
        };
    }
}
