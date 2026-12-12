using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
    bool HasSubmenu = false,
    IReadOnlyList<Element>? SubmenuItems = null);

/// <summary>
/// 下拉菜单项组件（对应 WinUI <c>MenuFlyoutItem</c> 模板，右键菜单与 MenuBar 下拉菜单共用）：
/// LayoutRoot 外边距 (4,2,4,2)、圆角 ControlCornerRadius；内边距取窄档 (11,4,11,5)
/// （模板 NarrowPadding 状态——桌面鼠标/键盘调用口径，触摸宽档待调用来源接线后补）。
/// 与 ComboBoxItem 同模式：Margin 与 Padding 合并为行内边距 (15,6,15,7)，底色由绘制内缩
/// Margin (4,2) 画出——宿主面板须按模板 Presenter 内边距 (0,2,0,2) 组装
///（ContextMenu 与级联子面板已按此，模板文本总内缩 = Presenter 0/2 + Margin 4/2 + Padding 11/4）；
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

    // WinUI MenuFlyoutItem 窄档（鼠标/键盘调用）：Margin(4,2,4,2)+Padding(11,4,11,5) 合并 = (15,6,15,7)
    //（底色由 Draw 内缩 Margin 画出，见 Draw 的 fillBounds）；行高下限对齐 MenuFlyoutThemeMinHeight 32。
    private static readonly Thickness ItemPadding = new(15, 6, 15, 7);
    private const double ItemMinHeight = 32;

    // 占位列宽（MenuFlyoutItemPlaceholderThemeThickness 左值 28）：图标列与勾选列各占一份。
    private const double PlaceholderWidth = 28;

    // 级联子菜单悬停时序（对齐 WinUI MenuFlyout 子菜单：悬停稍候展开、离开宽限后收起；
    // 宽限让指针从项斜移进入子菜单面板，面板入场即取消待关）。
    private const int SubmenuOpenDelayMillis = 200;
    private const int SubmenuCloseDelayMillis = 300;

    private readonly InteractionSource _source = new();
    private readonly Focusable _focusable;
    private Action<DrawScope>? _draw;
    private Action? _activate;
    private Action<PointerEvent, PointerEventPass, Size>? _itemHandler;
    private Action<PointerEvent, PointerEventPass, Size>? _panelHandler;
    private Action<bool>? _setSubmenuOpen;
    private Animatable<float, AnimationVector1D>? _delayAnimatable;
    private int _generation;
    private bool _submenuOpen;

    // 悬停实况（关闭裁决依据）：本组件及后代面板/项的悬停计数。
    // 跨窗事件无全局顺序（面板 Enter 可能先于父项 Exit 到达），代数取消会被后排的
    // 关闭定时覆盖——故关闭触发时必须按实况裁决，而非只看代数；且指针进入后代面板
    // （更深一级子菜单）时对祖先也算在内（沿弹窗锚链向上累加，见 ChangeHover）。
    private int _hoverCount;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        PopupAnchorModifierNode, DropdownMenuItemComponent> AnchorOwners = new();

    public DropdownMenuItemComponent()
    {
        _focusable = new Focusable { InteractionSource = _source };
    }

    private bool HasSubmenuContent => Props.SubmenuItems is { Count: > 0 };

    internal void Activate()
    {
        LogDiag($"activate hasSubmenuContent={HasSubmenuContent} submenuOpen={_submenuOpen}");
        if (!Props.Enabled)
            return;

        // 带子菜单的项：点击切换子菜单展开（不触发项本身的 OnClick，与 WinUI 语义一致）。
        if (HasSubmenuContent)
        {
            BumpGeneration();
            _setSubmenuOpen?.Invoke(!_submenuOpen);
            return;
        }

        Props.OnClick?.Invoke();
    }

    void BumpGeneration()
    {
        _generation++;
        _delayAnimatable?.Stop();
    }

    void BeginOpen()
    {
        var generation = ++_generation;
        LogDiag($"begin-open gen={generation}");
        _ = DelayThen(generation, SubmenuOpenDelayMillis, () =>
        {
            LogDiag($"open-fire gen={generation}");
            _setSubmenuOpen?.Invoke(true);
        });
    }

    void ScheduleClose()
    {
        var generation = ++_generation;
        LogDiag($"schedule-close gen={generation}");
        _ = DelayThen(generation, SubmenuCloseDelayMillis, () =>
        {
            // 触发时按指针实况裁决：Exit 排程后指针已进入面板/后代面板（跨窗事件乱序时
            // Enter 先到、Exit 后排程使代数取消失效）——此时不关，待离场再次排程。
            if (_hoverCount > 0)
            {
                LogDiag($"close-suppressed-by-pointer gen={generation} hoverCount={_hoverCount}");
                return;
            }

            LogDiag($"close-fire gen={generation}");
            _setSubmenuOpen?.Invoke(false);
        });
    }

    /// <summary>本项若带子菜单，其锚点修饰节点（经焦点节点宿主反查；未带子菜单/未挂载时为 null）。</summary>
    private PopupAnchorModifierNode? OwnAnchor =>
        _focusable.Host?.Modifiers.Find<PopupAnchorModifierNode>();

    /// <summary>
    /// 悬停计数沿弹窗锚链累加：自身 +1 后沿「锚点宿主所在树的 PopupNode 配对锚点」逐级向上找
    /// 祖先组件各 +1（delta 为负时对称递减）。指针进入更深一级面板时，祖先项的计数保持 &gt;0，
    /// 其关闭裁决不会误关整链（跨窗事件乱序下单层旗标必被替代出清）。
    /// 锚点→组件登记在首次悬停时建立（彼时焦点节点已挂载）。
    /// </summary>
    private void ChangeHover(int delta)
    {
        _hoverCount += delta;
        if (OwnAnchor is { } own)
        {
            AnchorOwners.GetValue(own, _ => this);
            var visited = new HashSet<PopupAnchorModifierNode> { own };
            var anchor = own;
            while (anchor.Host is { } host)
            {
                Node root = host;
                while (root.Parent is { } parent)
                    root = parent;

                if (root is not PopupNode popupNode || popupNode.AnchorModifier is not { } parentAnchor ||
                    !visited.Add(parentAnchor))
                    break;

                if (AnchorOwners.TryGetValue(parentAnchor, out var owner) &&
                    !ReferenceEquals(owner, this))
                {
                    owner._hoverCount += delta;
                    // 后代退出使祖先计数归零时补排关闭（祖先自身的 Exit 可能在进后代面板时
                    // 已排程并被实况抑制消费，无新排程则会悬空常开）。
                    if (delta < 0 && owner._hoverCount == 0 && owner._submenuOpen)
                        owner.ScheduleClose();
                }

                anchor = parentAnchor;
            }
        }
    }

    private void LogDiag(string message)
    {
        if (ScrollDiagnostics.Enabled)
        {
            ScrollDiagnostics.Log(
                $"[diag-submenu] {message} self={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)} open={_submenuOpen}");
        }
    }

    async Task DelayThen(int generation, int delayMillis, Action action)
    {
        var animatable = _delayAnimatable;
        if (animatable is null)
        {
            action();
            return;
        }

        animatable.SnapTo(0f);
        await animatable.AnimateTo(1f, new TweenSpec<float>(1, delayMillis, EasingFunctions.Linear));
        if (generation == _generation)
            action();
    }

    void OnItemPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Props.Enabled || !HasSubmenuContent || pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                ChangeHover(+1);
                if (_submenuOpen)
                    BumpGeneration();
                else
                    BeginOpen();
                break;
            case PointerEventType.Exit:
                ChangeHover(-1);
                ScheduleClose();
                break;
        }
    }

    void OnPanelPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            // 进入子菜单面板即取消待关（项→面板的斜移宽限在此续命，常驻面板内直至离场）。
            // 注意跨窗事件乱序下这里的取消可能被随后到达的父项 Exit 排程覆盖，
            // 故触发时另有指针实况裁决兜底（见 ScheduleClose）。
            case PointerEventType.Enter:
                ChangeHover(+1);
                BumpGeneration();
                break;
            case PointerEventType.Exit:
                ChangeHover(-1);
                ScheduleClose();
                break;
            case PointerEventType.Release when pointerEvent.Buttons.HasFlag(PointerButtons.Primary):
                // 叶子项激活后收起本级子菜单（整菜单关闭由外层菜单的收尾路径负责）。
                LogDiag("panel-release-close");
                BumpGeneration();
                _setSubmenuOpen?.Invoke(false);
                break;
        }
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

        // 子菜单展开态优先于按下/悬停（对齐 WinUI MenuFlyoutSubItem 的 SubMenuOpened 状态，
        // 背景与 PointerOver 同为 SubtleFillColorSecondary）——指针移入子菜单面板时父项仍保持高亮。
        var submenuOpened = _submenuOpen && HasSubmenuContent;
        Color? background = !state.Enabled ? null
            : submenuOpened ? theme.SubtleFillColorSecondary
            : state.Pressed ? theme.SubtleFillColorTertiary
            : state.Hovered || state.Focused ? theme.SubtleFillColorSecondary
            : null;

        if (background is { } color)
            scope.Fill(fillBounds, CornerRadius.All(UiTheme.ControlCornerRadius), color);

        // 勾选/单选指示：占位列左起 12px 字形盒（Toggle/Radio 模板的 CheckGlyph，FontSize 12）。
        if (Props.Checked == true)
        {
            var glyphColor = !state.Enabled ? theme.TextFillColorDisabled
                : state.Hovered || state.Pressed || submenuOpened ? theme.TextFillColorPrimary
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
        _itemHandler ??= OnItemPointer;
        _panelHandler ??= OnPanelPointer;

        var (submenuOpen, setSubmenuOpen) = UseState(false);
        _setSubmenuOpen = setSubmenuOpen;
        _submenuOpen = submenuOpen;
        if (!submenuOpen)
        {
            // 窗口关闭时面板 Exit 可能收不到（窗口直接销毁），悬停计数随开合复位防粘滞。
            _hoverCount = 0;
        }
        _delayAnimatable = UseAnimatable(0f, TwoWayConverters.Float);

        var theme = ThemeAmbient.Current;
        var hasSubmenu = Props.HasSubmenu || HasSubmenuContent;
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

        if (Props.ShortcutText is not null || hasSubmenu)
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

            if (hasSubmenu)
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

        var item = new ContainerElement
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(this, _draw)
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = this })
                .Then(new MinSizeElement(null, ItemMinHeight))
                // 悬停处理器必须在 Padding 之前：其命中面积按链上布局修饰器累计空间计算，
                // 排在 Padding 后只剩内容区——左内边距区（x<15）可点击却不触发悬停开窗（与 Clickable 同面积才对齐 WinUI 整项悬停）。
                .Then(new PointerHandlerElement(_itemHandler))
                .Then(new PaddingElement(ItemPadding)),
            Children = children,
        };

        if (!HasSubmenuContent)
            return item;

        // 级联子菜单：面板与右键菜单同形（卡片底/描边/真阴影 + 装饰空间），
        // 锚在项本身向右展开（FlyoutPlacementMode.Left = 目标右侧，空间不足翻面由统一摆放负责）。
        var panel = new ContainerElement
        {
            Layout = LayoutKind.Column,
            // 项拉伸填满面板宽（面板宽跟随父项锚宽时行同步顶满，不缩到文字宽）。
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // Presenter 内边距 (0,2,0,2)（MenuFlyoutPresenterThemePadding）；项 Margin 在项内合并（见 ItemPadding）。
            Padding = new Thickness(0, 2, 0, 2),
            Modifier = new DropShadowElement(CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = Props.SubmenuItems!,
        };
        var decorated = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Padding = PopupShadow.Insets,
            // 入场动画与一级 MenuFlyout 同逻辑（PopupThemeTransition：自锚侧滑入，方向由呈现器按最终摆放侧定）。
            // 面板悬停挂在装饰层（含阴影装饰区）：动画期间视觉面板被平移偏离布局位，
            // 鼠标追视觉面板时命中布局面板外框区——挂在面板本体上 Enter 会漏触发。
            Modifier = new VisualPropertiesElement(
                    translationXTransition: PopupShadow.EntranceSlideSpec,
                    translationYTransition: PopupShadow.EntranceSlideSpec)
                .Then(new PointerHandlerElement(_panelHandler)),
            Children = new Element[] { panel },
        };

        return item with
        {
            Modifier = item.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = submenuOpen,
                PlacementMode = FlyoutPlacementMode.Left,
                // 与父项重叠 4px（对齐 WinUI CascadingMenuHelper m_subMenuOverlapPixels），无缝衔接不断开悬停。
                // 子菜单不自带轻Dismiss：外点/失活由链根浮层（右键菜单/下拉菜单）统一关闭并级联终止整链，
                // 父级菜单在子树期间可正常悬停与点击；Escape 由链上开关例外先关本级（见 PopupNode）。
                OffsetX = -4,
                IsLightDismissEnabled = false,
                OnDismissRequest = () => setSubmenuOpen(false),
                DecorationInsets = PopupShadow.Insets,
                // 宽度跟随父项锚宽（级联等宽）；入场滑动与一级菜单同走呈现器 PopupThemeTransition 口径。
                EntranceSlide = true,
                MatchAnchorWidth = true,
            }),
        };
    }
}
