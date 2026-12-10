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
    private SliderState? _state;
    private Focusable? _focusable;
    private Semantics? _semantics;
    private Node? _host;
    private Action<DrawScope>? _draw;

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

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new CustomDrawElement(state, _draw)
                .Then(new FocusableElement(existingNode: _focusable))
                .Then(new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled })
                .Then(new KeyHandlerElement(state.OnKey))
                .Then(new SemanticsElement(new SemanticsConfiguration(), _semantics))
                .Then(new SizeElement(200, 24)),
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
        _measure = MeasureRange;
        state.InvalidateDraw = () => _host?.InvalidateDraw();
        return state;

        MeasureResult MeasureRange(MeasureScope scope, Measurable content, Constraints constraints)
        {
            var size = constraints.Constrain(new Size(200, 24));
            return scope.Layout(size.Width, size.Height, place =>
            {
                // 拇指子元素只为语义/焦点定位，放置在其拇指中心处（小且透明，不绘制）。
                var childConstraints = Constraints.Tight(ThumbDiameter, ThumbDiameter);
                var startPlaceable = scope.Measure(place.Owner.Children[0], childConstraints);
                var endPlaceable = scope.Measure(place.Owner.Children[1], childConstraints);
                place.Place(
                    startPlaceable,
                    state.ThumbCenterX(state.StartValue, 0, size.Width) - ThumbDiameter / 2,
                    (size.Height - ThumbDiameter) / 2);
                place.Place(
                    endPlaceable,
                    state.ThumbCenterX(state.EndValue, 0, size.Width) - ThumbDiameter / 2,
                    (size.Height - ThumbDiameter) / 2);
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
                .Then(new CustomDrawElement(state, _draw, _measure))
                .Then(new FocusRingElement { FocusedProbe = HasThumbFocus }),
            Children = new Element[]
            {
                Thumb(_startFocusable!, _startThumbKey!, _startSemantics!),
                Thumb(_endFocusable!, _endThumbKey!, _endSemantics!),
            },
        };
    }

    bool HasThumbFocus() => _startFocusable!.IsFocused || _endFocusable!.IsFocused;

    static ContainerElement Thumb(Focusable focusable, Func<KeyEvent, KeyEventPass, bool> keyHandler, Semantics semantics) => new()
    {
        Layout = LayoutKind.None,
        Modifier = new FocusableElement(existingNode: focusable)
            .Then(new KeyHandlerElement(keyHandler))
            .Then(new SemanticsElement(new SemanticsConfiguration(), semantics)),
    };
}
