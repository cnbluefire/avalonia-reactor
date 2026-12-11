using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>下拉选择项参数（对应 WinUI <c>ComboBoxItem</c>）：激活回调 + 项内容 + 是否选中。</summary>
public sealed record ComboBoxItemProps(
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children,
    bool Selected = false);

/// <summary>
/// 下拉选择项组件（对应 WinUI 新版 <c>ComboBoxItem</c> 模板，perf2026 与现行版视觉一致）：
/// 底色内缩 LayoutRoot 外边距 (5,2,5,2)、圆角 3；状态底色按模板映射
/// （Selected=Secondary、SelectedUnfocused/SelectedPointerOver=Tertiary、
/// SelectedPressed/SelectedDisabled=Secondary、PointerOver=Secondary、Pressed=Tertiary）；
/// 选中药丸 3×16 居中于底色行高、按下时缩到 0.625 倍高（模板 ScaleY 动画的静态近似），
/// 填充 AccentFillColorDefault。内容内边距吸收外边距：(16,7,16,9)
/// （Margin 5,2 + 模板 Padding 11,5,11,7），面板边框内边距为 0 时与模板逐项对齐。
/// 与 <see cref="DropdownMenuItemComponent"/> 的分工：本组件只服务选择器弹出层（无子菜单/勾选/快捷键），
/// 菜单语义（图标/勾选/快捷键提示）归 DropdownMenuItemComponent。
/// </summary>
public class ComboBoxItemComponent : Component<ComboBoxItemProps>
{
    // 项横向拉满面板宽（WinUI 组合框项语义）：命中区/底色拉满到项边界。
    internal override bool PropagateMinConstraints => true;

    private static readonly Thickness ItemPadding = new(16, 7, 16, 9);
    private const double ItemMinHeight = 36;

    private readonly InteractionSource _source = new();
    private readonly Focusable _focusable;
    private Action<DrawScope>? _draw;
    private Action? _activate;

    public ComboBoxItemComponent()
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

        var fillBounds = new Rect(
            bounds.X + 5,
            bounds.Y + 2,
            Math.Max(0, bounds.Width - 10),
            Math.Max(0, bounds.Height - 4));

        Color? background;
        if (Props.Selected)
        {
            if (!state.Enabled || state.Pressed)
                background = theme.SubtleFillColorSecondary;
            else if (state.Hovered)
                background = theme.SubtleFillColorTertiary;
            else if (state.Focused)
                background = theme.SubtleFillColorSecondary;
            else
                background = theme.SubtleFillColorTertiary;
        }
        else if (!state.Enabled)
        {
            background = theme.SubtleFillColorDisabled;
        }
        else if (state.Pressed)
        {
            background = theme.SubtleFillColorTertiary;
        }
        else if (state.Hovered || state.Focused)
        {
            background = theme.SubtleFillColorSecondary;
        }
        else
        {
            background = null;
        }

        if (background is { } color)
            scope.Fill(fillBounds, CornerRadius.All(3), color);

        if (Props.Selected)
        {
            var pillHeight = state.Pressed ? 16 * 0.625 : 16;
            var pill = new Rect(
                fillBounds.X,
                fillBounds.Y + (fillBounds.Height - pillHeight) / 2,
                3,
                pillHeight);
            scope.Fill(pill, CornerRadius.All(1.5), theme.AccentFillColorDefault);
        }
    }

    public override Element Render()
    {
        _draw ??= Draw;
        _activate ??= Activate;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, Props.Selected);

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
                // 行自拉满容器宽：虚拟列表横轴松量测（内容宽），底色/命中须由项自身填宽
                //（旧全量面板由列 Stretch 排列拉满，虚拟化后无此排列）。
                .Then(new FillMaxWidthElement())
                .Then(new MinSizeElement(null, ItemMinHeight))
                .Then(new PaddingElement(ItemPadding)),
            Children = Props.Children,
        };
    }
}
