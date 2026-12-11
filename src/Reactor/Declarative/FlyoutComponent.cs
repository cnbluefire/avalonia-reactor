using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 通用浮层参数（对应 WinUI3 <c>Flyout</c>）：锚点元素 + 浮层内容 + 放置模式/偏移。
/// 开闭由组件内部持有：点击锚点（主按钮释放）切换，外点/Escape 收起。
/// </summary>
public sealed record FlyoutProps(
    Element Anchor,
    Element Content,
    FlyoutPlacementMode PlacementMode = FlyoutPlacementMode.Top,
    double OffsetX = 0,
    double OffsetY = 0,
    bool Enabled = true);

/// <summary>
/// 通用浮层组件（浮层能力件，不进控件注册表）：锚点点击开关、内容任意元素，
/// 摆放/翻面/钳位走 PopupNode 统一放置计算。锚点自身的点击回调照常触发
///（切换在 Final 趟观察锚点子树的主按钮释放完成，不与锚点逻辑争抢）。
/// </summary>
public class FlyoutComponent : Component<FlyoutProps>
{
    private Action<PointerEvent, PointerEventPass, Size>? _toggleHandler;
    private Action<bool>? _setOpenState;
    private bool _openState;

    void ObserveAnchorRelease(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Props.Enabled ||
            pass != PointerEventPass.Final ||
            pointerEvent.Type != PointerEventType.Release ||
            !pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
        {
            return;
        }

        _openState = !_openState;
        _setOpenState?.Invoke(_openState);
    }

    public override Element Render()
    {
        var (open, setOpen) = UseState(false);
        _openState = open;
        _setOpenState = setOpen;
        _toggleHandler ??= ObserveAnchorRelease;

        // 浮层定义以 anchor modifier 挂在锚点元素上；外包一层观察容器只负责监听释放切换开闭。
        var anchored = Props.Anchor with
        {
            Modifier = Props.Anchor.Modifier.Then(new PopupAnchorElement
            {
                Content = Props.Content,
                IsOpen = open,
                IsLightDismissEnabled = true,
                OnDismissRequest = () => setOpen(false),
                PlacementMode = Props.PlacementMode,
                OffsetX = Props.OffsetX,
                OffsetY = Props.OffsetY,
            }),
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new PointerHandlerElement(_toggleHandler),
                    Children = new[] { anchored },
                },
            },
        };
    }
}
