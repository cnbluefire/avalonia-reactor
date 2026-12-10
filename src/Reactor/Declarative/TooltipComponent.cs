using System;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 工具提示参数（对应 WinUI3 <c>ToolTip</c>）：被提示内容 + 提示文本 +
/// 悬停延迟（首显，毫秒）+ 放置模式（默认 Top：目标下方）。
/// 显隐由组件内部持有：进入悬停满延迟后显示，离开/按下立即隐藏。
/// </summary>
public sealed record TooltipProps(
    Element Content,
    string Text,
    int InitialDelayMillis = 500,
    FlyoutPlacementMode PlacementMode = FlyoutPlacementMode.Top,
    bool Enabled = true);

/// <summary>
/// 工具提示组件（浮层能力件，不进控件注册表）：悬停延迟经绑定帧钟的 Animatable 等待
///（TweenSpec 延迟段），离开即取消——不设常驻定时器。面板为主题卡片底 + 内边距文本，
/// 锚点/翻面/钳位走 PopupNode 统一放置计算。
/// </summary>
public class TooltipComponent : Component<TooltipProps>
{
    private Action<PointerEvent, PointerEventPass, Size>? _handler;
    private Action<bool>? _setVisible;
    private Animatable<float, AnimationVector1D>? _delayAnimatable;
    private int _generation;

    void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Props.Enabled || pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                BeginShow();
                break;
            case PointerEventType.Exit:
            case PointerEventType.Press:
                CancelShow();
                _setVisible?.Invoke(false);
                break;
        }
    }

    void BeginShow()
    {
        var generation = ++_generation;
        _ = ShowAfterDelay(generation);
    }

    void CancelShow()
    {
        _generation++;
        _delayAnimatable?.Stop();
    }

    async Task ShowAfterDelay(int generation)
    {
        var animatable = _delayAnimatable;
        if (animatable is null)
            return;

        var delay = Math.Max(0, Props.InitialDelayMillis);
        animatable.SnapTo(0f);
        await animatable.AnimateTo(1f, new TweenSpec<float>(1, delay, EasingFunctions.Linear));

        // 离开/重入已推进代次：过期等待直接丢弃。
        if (generation == _generation)
            _setVisible?.Invoke(true);
    }

    public override Element Render()
    {
        var (visible, setVisible) = UseState(false);
        _setVisible = setVisible;
        _delayAnimatable = UseAnimatable(0f, TwoWayConverters.Float);
        _handler ??= OnPointer;

        var theme = ThemeAmbient.Current;
        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new PointerHandlerElement(_handler),
            Children = new Element[]
            {
                Props.Content,
                new PopupElement
                {
                    IsOpen = visible,
                    // 工具提示不参与外点关闭链（显隐由悬停状态驱动，失焦/离开即隐）；
                    // 但须拦截误触穿透到下层控件——DismissOnOutsideClick 只影响是否请求关闭，
                    // 模态拦截本身由 PopupNode 负责。
                    DismissOnOutsideClick = false,
                    PlacementMode = Props.PlacementMode,
                    Content = new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new ClipElement(radius: CornerRadius.All(UiTheme.ControlCornerRadius))
                            .Then(new BackgroundElement(theme.SolidBackgroundFillColorTertiary))
                            .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                            .Then(new PaddingElement(new Thickness(8, 4, 8, 4))),
                        Children = new Element[] { new TextElement { Text = Props.Text } },
                    },
                },
            },
        };
    }
}
