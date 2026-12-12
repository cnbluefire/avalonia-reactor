using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 右键菜单参数（对应 WinUI3 <c>MenuFlyout</c> 的右键形）：被右键的内容元素 +
/// 菜单项元素列表 + 放置模式（默认 Top：点击点下方展开、空间不足翻面钳位）。
/// 开闭由组件内部持有（Win32 口径）：右键弹起打开并以弹起点为锚（拖动轨迹不影响）；
/// 菜单开着时在元素上再次右键按下立刻关旧菜单、弹起再开新菜单；
/// 点菜单外/Escape/窗口失活收起（经浮层既有模态机制）。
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
    private Action<PointerEvent, PointerEventPass, Size>? _handler;
    private Action<bool>? _setOpen;
    private Action<Point>? _setPoint;
    private bool _open;

    void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Props.Enabled || pass != PointerEventPass.Main)
            return;

        if (pointerEvent.Type == PointerEventType.Press &&
            pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            // 按下只关旧菜单（松手才开新）；宿主守卫在按下时已请求关闭最上层，这里是同元素情形的直达关。
            if (_open)
                _setOpen?.Invoke(false);
            return;
        }

        if (pointerEvent.Type == PointerEventType.Release &&
            pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            // Win32 口径：右键弹起即开（不看按下位置与拖动轨迹）。松手沿按下捕获路径到达本处理器，
            // 位置已在本元素本地系：拖出元素外弹起时坐标出界，不开（对应元素的菜单归释放点命中，
            // 跨元素拖放需释放点命中路由，另行设计）。
            var point = pointerEvent.Position;
            if (point.X < 0 || point.Y < 0 || point.X >= size.Width || point.Y >= size.Height)
                return;

            _setPoint?.Invoke(point);
            _setOpen?.Invoke(true);
        }
    }

    public override Element Render()
    {
        var (open, setOpen) = UseState(false);
        var (point, setPoint) = UseState(Point.Zero);
        _setOpen = setOpen;
        _setPoint = setPoint;
        _open = open;
        _handler ??= OnPointer;

        var theme = ThemeAmbient.Current;

        // WinUI MenuFlyout 语义：点任何菜单项即收起浮层——每项外包一层观察者：
        // 项自身的 Clickable 在 Main 趟激活并消费变更，外层 Clickable 会跳过已消费变更，
        // 故用原始指针处理器在 Final 趟（项已激活后）收主按钮释放来关闭。
        Element[] wrappedItems = new Element[Props.Items.Count];
        for (var i = 0; i < Props.Items.Count; i++)
        {
            // 带级联子菜单的项：点击只展开/收起子菜单，不关整菜单（项激活在 Main 趟已切换子菜单，
            // 本观察者若照常关闭会把刚开的子菜单一并关掉）。检测限于直接的 DropdownMenuItem 元素，
            // 外包自定义容器时回落旧语义（点任何项关整菜单）。
            var hasSubmenu = Props.Items[i] is ComponentElement<DropdownMenuItemProps> itemElement &&
                             itemElement.Props.SubmenuItems is { Count: > 0 };
            wrappedItems[i] = new ContainerElement
            {
                Layout = LayoutKind.Box,
                // 拉伸透传：面板列排列给的槽宽全额传给项根（行背景/命中区顶满面板宽）；
                // PropagateMinConstraints 保留量测期最小宽传播（期望宽计算）。
                HorizontalAlignment = HorizontalAlignment.Stretch,
                PropagateMinConstraints = true,
                Modifier = new PointerHandlerElement((pointerEvent, pass, size) =>
                {
                    if (!hasSubmenu &&
                        pass == PointerEventPass.Final &&
                        pointerEvent.Type == PointerEventType.Release &&
                        pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    {
                        setOpen(false);
                    }
                }),
                Children = new[] { Props.Items[i] },
            };
        }

        // 面板自带装饰空间：外层 Padding 让量测尺寸含阴影扩散范围，阴影由内层 DropShadow 画在该空间内。
        // 入场走元素滑动（EntranceSlide，WinUI PopupThemeTransition 口径），无离场动画、关闭直接消失。
        var panel = new ContainerElement
        {
            Layout = LayoutKind.Column,
            // 项拉伸填满面板宽（对齐模板 HorizontalContentAlignment=Stretch：行宽一致、快捷键右对齐同线、
            // 子菜单锚宽取面板内宽而非行内容宽）。
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // Presenter 内边距 (0,2,0,2)（MenuFlyoutPresenterThemePadding）；项 Margin (4,2,4,2) 在项内合并。
            Padding = new Thickness(0, 2, 0, 2),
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
            // 入场滑动走 VisualProperties 平移通道（声明式）：挂载值由呈现器在首帧布局前按最终摆放侧写入偏移、
            // 视觉就位后归零，过渡插值即滑动动画。无离场动画：关闭直接消失。
            Modifier = new VisualPropertiesElement(
                translationX: 0, translationY: 0,
                translationXTransition: PopupShadow.EntranceSlideSpec,
                translationYTransition: PopupShadow.EntranceSlideSpec),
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
                EntranceSlide = true,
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
