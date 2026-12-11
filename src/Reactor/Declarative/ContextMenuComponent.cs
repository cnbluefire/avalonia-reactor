using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 右键菜单参数（对应 WinUI3 <c>MenuFlyout</c> 的右键形）：被右键的内容元素 +
/// 菜单项元素列表 + 放置模式（默认 Top：点击点下方展开、空间不足翻面钳位）。
/// 开闭由组件内部持有：右键（Secondary 按键按下）打开并以点击点为锚，
/// 点菜单外/Escape 收起（经浮层既有模态机制）。
/// </summary>
public sealed record ContextMenuProps(
    Element Content,
    IReadOnlyList<Element> Items,
    FlyoutPlacementMode PlacementMode = FlyoutPlacementMode.Top,
    bool Enabled = true);

/// <summary>
/// 右键菜单组件（浮层能力件，不进控件注册表）：内容元素自带布局，右键点击处即锚点，
/// 菜单面板与下拉菜单同形（卡片底色/描边竖排）。锚点坐标取指针事件的节点本地坐标，
/// 与本容器内的浮层本地系一致，故滚动/移动容器后仍贴合点击处。
/// </summary>
public class ContextMenuComponent : Component<ContextMenuProps>
{
    // 开合动画：淡入淡出 + 自锚点（面板左上=点击点）轻微缩放，对应 WinUI PopupThemeAnimation 的近似（250ms 同源）。
    private static readonly TweenSpec<float> PanelAnimationSpec = new(250);
    private Action<PointerEvent, PointerEventPass, Size>? _handler;
    private Action<bool>? _setOpen;
    private Action<Point>? _setPoint;

    void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Props.Enabled ||
            pass != PointerEventPass.Main ||
            pointerEvent.Type != PointerEventType.Press ||
            !pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            return;
        }

        _setPoint?.Invoke(pointerEvent.Position);
        _setOpen?.Invoke(true);
    }

    public override Element Render()
    {
        var (open, setOpen) = UseState(false);
        var (point, setPoint) = UseState(Point.Zero);
        _setOpen = setOpen;
        _setPoint = setPoint;
        _handler ??= OnPointer;

        var theme = ThemeAmbient.Current;

        // WinUI MenuFlyout 语义：点任何菜单项即收起浮层——每项外包一层观察者：
        // 项自身的 Clickable 在 Main 趟激活并消费变更，外层 Clickable 会跳过已消费变更，
        // 故用原始指针处理器在 Final 趟（项已激活后）收主按钮释放来关闭。
        Element[] wrappedItems = new Element[Props.Items.Count];
        for (var i = 0; i < Props.Items.Count; i++)
        {
            wrappedItems[i] = new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new PointerHandlerElement((pointerEvent, pass, size) =>
                {
                    if (pass == PointerEventPass.Final &&
                        pointerEvent.Type == PointerEventType.Release &&
                        pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    {
                        setOpen(false);
                    }
                }),
                Children = new[] { Props.Items[i] },
            };
        }

        // 面板自带装饰空间：外层 Padding 让量测尺寸含阴影扩散范围，阴影由内层 DropShadow 画在该空间内；
        // 入场/离场过渡挂在最外层（保留期按直接子节点判定时认得着）。
        var panel = new ContainerElement
        {
            Layout = LayoutKind.Column,
            Padding = new Thickness(4, 4, 4, 4),
            Modifier = new DropShadowElement(CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark))
                // 菜单浮层圆角 8（FlyoutPresenter 默认 CornerRadius）
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = wrappedItems,
        };
        var decorated = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Padding = PopupShadow.Insets,
            Modifier = new TransitionElement(Transition.Fade + Transition.Scale(0.9f), PanelAnimationSpec),
            Children = new Element[] { panel },
        };

        // 浮层定义以 anchor modifier 挂在被右键的内容元素上（锚点=该元素，点锚取右键点）。
        var anchoredContent = Props.Content with
        {
            Modifier = Props.Content.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = open,
                IsLightDismissEnabled = true,
                OnDismissRequest = () => setOpen(false),
                PlacementMode = Props.PlacementMode,
                AnchorPoint = point,
                DecorationInsets = PopupShadow.Insets,
            }),
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new PointerHandlerElement(_handler),
            Children = new Element[] { anchoredContent },
        };
    }
}
