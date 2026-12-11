using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>下拉菜单项参数（对应 WinUI <c>MenuFlyoutItem</c> 家族，含 Toggle/Radio 变体）：
/// 激活回调 + 项内容 + 前置图标位 + 右侧快捷键文本 + 勾选/单选指示 + 子菜单箭头。</summary>
public sealed record DropdownMenuItemProps(
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children,
    Element? LeadingIcon = null,
    string? ShortcutText = null,
    bool? Checked = null,
    bool Radio = false,
    bool HasSubmenu = false);

/// <summary>
/// 下拉菜单项组件（对应 WinUI <c>MenuFlyoutItem</c> 模板，右键菜单与 MenuBar 下拉菜单共用）：
/// LayoutRoot 外边距 (4,2,4,2)、圆角 ControlCornerRadius；内边距取窄档 (11,4,11,5)
/// （模板 NarrowPadding 状态——桌面鼠标/键盘调用口径，触摸宽档待调用来源接线后补）；
/// 状态底色 PointerOver=Secondary、Pressed=Tertiary、Disabled=Transparent。
/// 前置占位按模板状态机：勾选/单选指示列与图标列各占 28（MenuFlyoutItemPlaceholderThemeThickness），
/// 指示字形 12px（勾选多段线 / 单选实心点），颜色常态 TextFillColorSecondary、
/// 悬停/按下 TextFillColorPrimary、禁用 TextFillColorDisabled；
/// 快捷键文本右对齐（Caption 字号、TextFillColorSecondary、左间隔 24）；
/// 子菜单箭头居最右（左间隔 24、TextFillColorSecondary）。
/// 与 <see cref="ComboBoxItemComponent"/> 的分工：本组件只服务菜单语义（图标/勾选/快捷键/子菜单），
/// 选择器弹出层的选中项归 ComboBoxItemComponent（只有选中药丸，无菜单能力）。
/// </summary>
public class DropdownMenuItemComponent : Component<DropdownMenuItemProps>
{
    // 菜单行语义：面板列拉伸时整行同宽（命中区/底色拉满），须把最小宽传到行根。
    internal override bool PropagateMinConstraints => true;

    // WinUI MenuFlyoutItem 窄档（鼠标/键盘调用）：Padding 11,4,11,5；行高下限对齐 MenuFlyoutThemeMinHeight 32。
    private static readonly Thickness ItemPadding = new(11, 4, 11, 5);
    private const double ItemMinHeight = 32;

    // 占位列宽（MenuFlyoutItemPlaceholderThemeThickness 左值 28）：图标列与勾选列各占一份。
    private const double PlaceholderWidth = 28;

    private readonly InteractionSource _source = new();
    private readonly Focusable _focusable;
    private Action<DrawScope>? _draw;
    private Action? _activate;

    public DropdownMenuItemComponent()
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

        // LayoutRoot 外边距 (4,2,4,2) 内缩底色。
        var fillBounds = new Rect(
            bounds.X + 4,
            bounds.Y + 2,
            Math.Max(0, bounds.Width - 8),
            Math.Max(0, bounds.Height - 4));

        Color? background = !state.Enabled ? null
            : state.Pressed ? theme.SubtleFillColorTertiary
            : state.Hovered || state.Focused ? theme.SubtleFillColorSecondary
            : null;

        if (background is { } color)
            scope.Fill(fillBounds, CornerRadius.All(UiTheme.ControlCornerRadius), color);

        // 勾选/单选指示：占位列左起 12px 字形盒（Toggle/Radio 模板的 CheckGlyph，FontSize 12）。
        if (Props.Checked == true)
        {
            var glyphColor = !state.Enabled ? theme.TextFillColorDisabled
                : state.Hovered || state.Pressed ? theme.TextFillColorPrimary
                : theme.TextFillColorSecondary;
            var slotX = bounds.X + ItemPadding.Left;
            var centerY = bounds.Y + bounds.Height / 2;
            if (Props.Radio)
            {
                // 单选字形（E915）：实心圆点。
                var dot = new Rect(slotX + 1, centerY - 5, 10, 10);
                scope.Fill(dot, CornerRadius.All(5), glyphColor);
            }
            else
            {
                var path = new PathNode[]
                {
                    new PathNode.MoveTo(slotX + 1.5, centerY),
                    new PathNode.LineTo(slotX + 5, centerY + 3.5),
                    new PathNode.LineTo(slotX + 11, centerY - 4),
                };
                scope.StrokePath(path, glyphColor, 1.6, StrokeLineCap.Round, StrokeLineJoin.Round);
            }
        }
    }

    public override Element Render()
    {
        _draw ??= Draw;
        _activate ??= Activate;

        var theme = ThemeAmbient.Current;
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        if (Props.Checked is { } checkedState)
            semantics.Set(SemanticsProperties.ToggleableState, checkedState ? ToggleableState.On : ToggleableState.Off);
        if (Props.Radio && Props.Checked == true)
            semantics.Set(SemanticsProperties.Selected, true);

        var children = new List<Element>();
        if (Props.Checked is not null || Props.Radio)
        {
            // 指示占位列（28 宽）：字形由根 CustomDraw 在列内左起绘制（12px 字形盒）。
            children.Add(new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new MinSizeElement(PlaceholderWidth, 16),
            });
        }

        if (Props.LeadingIcon is not null)
        {
            children.Add(new ContainerElement
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = new MinSizeElement(PlaceholderWidth, 16),
                Children = new Element[] { Props.LeadingIcon },
            });
        }

        children.AddRange(Props.Children);

        if (Props.ShortcutText is not null || Props.HasSubmenu)
        {
            // 弹性间隔把尾随件推到右内边距沿；快捷键文本左间隔 24（模板 Margin 24,4,0,0 的横向部分）。
            children.Add(new ContainerElement { HorizontalAlignment = HorizontalAlignment.Stretch });
            if (Props.ShortcutText is not null)
            {
                children.Add(new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = new PaddingElement(new Thickness(24, 0, 0, 0)),
                    Children = new Element[]
                    {
                        new TextElement
                        {
                            Text = Props.ShortcutText,
                            Style = TextStyle.Default with { FontSize = 12, Color = theme.TextFillColorSecondary },
                        },
                    },
                });
            }

            if (Props.HasSubmenu)
            {
                children.Add(new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = new PaddingElement(new Thickness(24, 0, 0, 0)),
                    Children = new Element[]
                    {
                        // 子菜单箭头（模板 FontIcon E76C，12px）：以单字形文本近似。
                        new TextElement
                        {
                            Text = "›",
                            Style = TextStyle.Default with { FontSize = 14, Color = theme.TextFillColorSecondary },
                        },
                    },
                });
            }
        }

        return new ContainerElement
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(this, _draw)
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = this })
                .Then(new MinSizeElement(null, ItemMinHeight))
                .Then(new PaddingElement(ItemPadding)),
            Children = children,
        };
    }
}
