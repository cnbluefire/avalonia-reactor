using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>滑杆参数（对应 Compose Material3 <c>Slider</c>）：受控值 + 变化/完成回调，Steps 大于 0 时值吸附到等分档位。</summary>
public sealed record SliderProps(
    float Value,
    Action<float>? OnValueChange,
    float Min = 0f,
    float Max = 1f,
    int Steps = 0,
    Action? OnValueChangeFinished = null,
    bool Enabled = true);

/// <summary>双端滑杆参数（对应 Compose Material3 <c>RangeSlider</c>）：受控区间两端 + 变化/完成回调。</summary>
public sealed record RangeSliderProps(
    float StartValue,
    float EndValue,
    Action<float, float>? OnValueChange,
    float Min = 0f,
    float Max = 1f,
    int Steps = 0,
    Action? OnValueChangeFinished = null,
    bool Enabled = true);

/// <summary>
/// 滑杆组件（对应 Compose Material3 <c>Slider</c>）：状态住自持的 <see cref="SliderState"/>，
/// 组装声明为普通元素树（绘制/焦点/指针/键盘/语义/尺寸全走通用描述符）。
/// 焦点与语义节点由本组件预创建并交给状态对象（拖动中直接写语义），描述符按预置节点模式挂载。
/// </summary>
public class SliderComponent : Component<SliderProps>
{
    // 内点缩放规格两档（模板时长：常态/禁用 Fast 167ms，悬停/按下 Normal 250ms；缓动同为 FastOutSlowIn）。
    internal static readonly TweenSpec<float> InnerFastSpec = new(167, easing: EasingFunctions.FastOutSlowIn);
    internal static readonly TweenSpec<float> InnerNormalSpec = new(250, easing: EasingFunctions.FastOutSlowIn);

    private SliderState? _state;
    private Focusable? _focusable;
    private Semantics? _semantics;
    private Node? _host;
    private Action<DrawScope>? _draw;
    private Action<DrawScope>? _dotDraw;

    SliderState State => _state ??= CreateState();

    SliderState CreateState()
    {
        _focusable = new Focusable();
        _semantics = new Semantics();
        var state = new SliderState(
            Props.Value, Props.OnValueChange, Props.Min, Props.Max, Props.Steps,
            Props.OnValueChangeFinished, Props.Enabled, Context?.FrameClock, _focusable, _semantics);
        _draw = scope =>
        {
            _host = scope.Node;
            state.Draw(scope);
        };
        _dotDraw = state.DrawDot;
        state.InvalidateDraw = () => _host?.InvalidateDraw();
        return state;
    }

    public override Element Render()
    {
        var state = State;
        state.Min = Props.Min;
        state.Max = Props.Max;
        state.Steps = Props.Steps;
        state.OnValueChange = Props.OnValueChange;
        state.OnValueChangeFinished = Props.OnValueChangeFinished;
        state.Enabled = Props.Enabled;
        state.Value = Props.Value;

        // 双层结构（模板原形）：轨道+拇指外圈一层快照，内点独立 element 经视觉属性缩放承接状态动画
        //（值变化时绑定器服务端补间，不再有 UI 线程逐帧状态）。内点恒定 12px 圆，缩放目标由状态派生；
        // 平移通道同规格以保枢轴补偿同步（烘焙分解下平移含枢轴补偿项，异速会漂移约 1px）。
        var range = Props.Max - Props.Min;
        var fraction = range > 0 ? (state.Value - Props.Min) / range : 0f;
        var dotOffsetX = 11 + 178 * fraction - 6;
        var innerSpec = state.InnerThumbFast ? InnerFastSpec : InnerNormalSpec;

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = Modifier.Empty.CustomDraw(state, _draw)
                        .Then(new FocusableElement(existingNode: _focusable))
                        .Then(new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled })
                        .Then(new KeyHandlerElement(state.OnKey))
                        .Then(new SemanticsElement(new SemanticsConfiguration(), _semantics))
                        .Then(new SizeElement(200, 24)),
                },
                // 偏移与缩放分属两层节点：偏移只定位外层 wrapper，缩放/绘制在内层节点（本地 12x12），
                // 否则偏移后绘制坐标会被卷入缩放枢轴、内点随缩放漂移（同 RangeSlider 双内点放置形）。
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = new OffsetElement(new Point(dotOffsetX, 6)),
                    Children = new Element[]
                    {
                        new ContainerElement
                        {
                            Layout = LayoutKind.None,
                            Modifier = new VisualPropertiesElement(
                                    scaleX: state.InnerThumbScale,
                                    scaleY: state.InnerThumbScale,
                                    scaleXTransition: innerSpec,
                                    scaleYTransition: innerSpec,
                                    translationXTransition: innerSpec,
                                    translationYTransition: innerSpec)
                                .Then(new CustomDrawElement(state, _dotDraw))
                                .Then(new SizeElement(12, 12)),
                        },
                    },
                },
            },
        };
    }
}

/// <summary>
/// 双端滑杆组件（对应 Compose Material3 <c>RangeSlider</c>）：本体画轨道与两拇指，
/// 拇指子元素只承载焦点/键盘/语义，量测时按值定位；状态住自持的 <see cref="RangeSliderState"/>。
/// </summary>
public class RangeSliderComponent : Component<RangeSliderProps>
{
    private const double ThumbDiameter = 22;

    private RangeSliderState? _state;
    private Focusable? _startFocusable;
    private Focusable? _endFocusable;
    private Semantics? _startSemantics;
    private Semantics? _endSemantics;
    private Func<KeyEvent, KeyEventPass, bool>? _startThumbKey;
    private Func<KeyEvent, KeyEventPass, bool>? _endThumbKey;
    private Node? _host;
    private Action<DrawScope>? _draw;
    private Action<DrawScope>? _startDotDraw;
    private Action<DrawScope>? _endDotDraw;
    private Func<MeasureScope, Measurable, Constraints, MeasureResult>? _measure;

    RangeSliderState State => _state ??= CreateState();

    RangeSliderState CreateState()
    {
        _startFocusable = new Focusable();
        _endFocusable = new Focusable();
        _startSemantics = new Semantics();
        _endSemantics = new Semantics();
        var state = new RangeSliderState(
            Props.StartValue, Props.EndValue, Props.OnValueChange, Props.Min, Props.Max, Props.Steps,
            Props.OnValueChangeFinished, Props.Enabled, Context?.FrameClock,
            _startFocusable, _endFocusable, _startSemantics, _endSemantics);
        _startThumbKey = (keyEvent, pass) => state.OnThumbKey(isEnd: false, keyEvent, pass);
        _endThumbKey = (keyEvent, pass) => state.OnThumbKey(isEnd: true, keyEvent, pass);
        _draw = scope =>
        {
            _host = scope.Node;
            state.Draw(scope);
        };
        _startDotDraw = scope => state.DrawDot(scope, 0);
        _endDotDraw = scope => state.DrawDot(scope, 1);
        _measure = MeasureRange;
        state.InvalidateDraw = () => _host?.InvalidateDraw();
        return state;

        MeasureResult MeasureRange(MeasureScope scope, Measurable content, Constraints constraints)
        {
            var size = constraints.Constrain(new Size(200, 24));
            return scope.Layout(size.Width, size.Height, place =>
            {
                // 拇指语义子元素与双内点子元素都按拇指中心定位；内点恒 12px 圆由视觉属性缩放承接状态动画。
                var childConstraints = Constraints.Tight(ThumbDiameter, ThumbDiameter);
                var startPlaceable = scope.Measure(place.Owner.Children[0], childConstraints);
                var endPlaceable = scope.Measure(place.Owner.Children[1], childConstraints);
                var startCenter = state.ThumbCenterX(state.StartValue, 0, size.Width);
                var endCenter = state.ThumbCenterX(state.EndValue, 0, size.Width);
                place.Arrange(startPlaceable, startCenter - ThumbDiameter / 2, (size.Height - ThumbDiameter) / 2, startPlaceable.MeasuredSize);
                place.Arrange(endPlaceable, endCenter - ThumbDiameter / 2, (size.Height - ThumbDiameter) / 2, endPlaceable.MeasuredSize);
                var dotConstraints = Constraints.Tight(12, 12);
                var startDot = scope.Measure(place.Owner.Children[2], dotConstraints);
                var endDot = scope.Measure(place.Owner.Children[3], dotConstraints);
                place.Arrange(startDot, startCenter - 6, (size.Height - 12) / 2, startDot.MeasuredSize);
                place.Arrange(endDot, endCenter - 6, (size.Height - 12) / 2, endDot.MeasuredSize);
            });
        }
    }

    public override Element Render()
    {
        var state = State;
        state.Min = Props.Min;
        state.Max = Props.Max;
        state.Steps = Props.Steps;
        state.OnValueChange = Props.OnValueChange;
        state.OnValueChangeFinished = Props.OnValueChangeFinished;
        state.Enabled = Props.Enabled;
        state.StartValue = Props.StartValue;
        state.EndValue = Props.EndValue;

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled }
                .CustomDraw(state, _draw, _measure)
                .Then(new FocusRingElement { FocusedProbe = HasThumbFocus }),
            Children = new Element[]
            {
                Thumb(_startFocusable!, _startThumbKey!, _startSemantics!),
                Thumb(_endFocusable!, _endThumbKey!, _endSemantics!),
                Dot(0, _startDotDraw!),
                Dot(1, _endDotDraw!),
            },
        };
    }

    bool HasThumbFocus() => _startFocusable!.IsKeyboardFocused || _endFocusable!.IsKeyboardFocused;

    static ContainerElement Thumb(Focusable focusable, Func<KeyEvent, KeyEventPass, bool> keyHandler, Semantics semantics) => new()
    {
        Layout = LayoutKind.None,
        Modifier = new FocusableElement(existingNode: focusable)
            .Then(new KeyHandlerElement(keyHandler))
            .Then(new SemanticsElement(new SemanticsConfiguration(), semantics)),
    };

    /// <summary>内点独立元素（同 Slider 模板形）：12px 圆 + 视觉属性缩放（平移通道同规格保枢轴补偿同步）。</summary>
    ContainerElement Dot(int thumb, Action<DrawScope> draw)
    {
        var state = State;
        var spec = state.InnerFastFor(thumb) ? SliderComponent.InnerFastSpec : SliderComponent.InnerNormalSpec;
        var scale = state.InnerScaleFor(thumb);
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new VisualPropertiesElement(
                    scaleX: scale, scaleY: scale,
                    scaleXTransition: spec, scaleYTransition: spec,
                    translationXTransition: spec, translationYTransition: spec)
                .Then(new CustomDrawElement(state, draw))
                .Then(new SizeElement(12, 12)),
        };
    }
}
