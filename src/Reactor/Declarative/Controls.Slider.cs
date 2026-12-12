using System;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
    // 内点缩放规格两档（模板时长：常态/禁用 Fast 167ms，悬停/按下 Normal 250ms；缓动同为 FastOutSlowIn）。
    private static readonly TweenSpec<float> SliderInnerFastSpec = new(167, easing: EasingFunctions.FastOutSlowIn);
    private static readonly TweenSpec<float> SliderInnerNormalSpec = new(250, easing: EasingFunctions.FastOutSlowIn);

    private sealed class SliderSlot
    {
        public required SliderState State { get; init; }
        public required Focusable Focusable { get; init; }
        public required Semantics Semantics { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> DotDraw { get; set; } = _ => { };
    }

    [Composable]
    public static Element Slider_Render(
        RenderContext ctx, float value, Action<float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() =>
        {
            var focusable = new Focusable();
            var semantics = new Semantics();
            var state = new SliderState(
                value, onValueChange, min, max, steps,
                onValueChangeFinished, enabled, ctx.FrameClock, focusable, semantics);
            var s = new SliderSlot { State = state, Focusable = focusable, Semantics = semantics };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.Draw(scope);
            };
            s.DotDraw = state.DrawDot;
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();
            return s;
        });
        var state = slot.State;
        state.Min = min;
        state.Max = max;
        state.Steps = steps;
        state.OnValueChange = onValueChange;
        state.OnValueChangeFinished = onValueChangeFinished;
        state.Enabled = enabled;
        state.Value = value;

        var range = max - min;
        var fraction = range > 0 ? (state.Value - min) / range : 0f;
        var dotOffsetX = 11 + 178 * fraction - 6;
        var innerSpec = state.InnerThumbFast ? SliderInnerFastSpec : SliderInnerNormalSpec;

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = Modifier.Empty.CustomDraw(state, slot.Draw)
                        .Then(new FocusableElement(existingNode: slot.Focusable))
                        .Then(new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled })
                        .Then(new KeyHandlerElement(state.OnKey))
                        .Then(new SemanticsElement(new SemanticsConfiguration(), slot.Semantics))
                        .Then(new SizeElement(200, 24)),
                },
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
                                .Then(new CustomDrawElement(state, slot.DotDraw))
                                .Then(new SizeElement(12, 12)),
                        },
                    },
                },
            },
        };
    }

    private sealed class RangeSliderSlot
    {
        public required RangeSliderState State { get; init; }
        public required Focusable StartFocusable { get; init; }
        public required Focusable EndFocusable { get; init; }
        public required Semantics StartSemantics { get; init; }
        public required Semantics EndSemantics { get; init; }
        public required Func<KeyEvent, KeyEventPass, bool> StartThumbKey { get; init; }
        public required Func<KeyEvent, KeyEventPass, bool> EndThumbKey { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> StartDotDraw { get; set; } = _ => { };
        public Action<DrawScope> EndDotDraw { get; set; } = _ => { };
        public Func<MeasureScope, Measurable, Constraints, MeasureResult> Measure { get; set; } =
            static (scope, content, constraints) => scope.Layout(0, 0, _ => { });
    }

    [Composable]
    public static Element RangeSlider_Render(
        RenderContext ctx, float startValue, float endValue, Action<float, float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() =>
        {
            var startFocusable = new Focusable();
            var endFocusable = new Focusable();
            var startSemantics = new Semantics();
            var endSemantics = new Semantics();
            var state = new RangeSliderState(
                startValue, endValue, onValueChange, min, max, steps,
                onValueChangeFinished, enabled, ctx.FrameClock,
                startFocusable, endFocusable, startSemantics, endSemantics);
            var s = new RangeSliderSlot
            {
                State = state,
                StartFocusable = startFocusable,
                EndFocusable = endFocusable,
                StartSemantics = startSemantics,
                EndSemantics = endSemantics,
                StartThumbKey = (keyEvent, pass) => state.OnThumbKey(isEnd: false, keyEvent, pass),
                EndThumbKey = (keyEvent, pass) => state.OnThumbKey(isEnd: true, keyEvent, pass),
            };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.Draw(scope);
            };
            s.StartDotDraw = scope => state.DrawDot(scope, 0);
            s.EndDotDraw = scope => state.DrawDot(scope, 1);
            s.Measure = MeasureRange;
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();
            return s;

            MeasureResult MeasureRange(MeasureScope scope, Measurable content, Constraints constraints)
            {
                const double thumbDiameter = 22;
                var size = constraints.Constrain(new Size(200, 24));
                return scope.Layout(size.Width, size.Height, place =>
                {
                    var childConstraints = Constraints.Tight(thumbDiameter, thumbDiameter);
                    var startPlaceable = scope.Measure(place.Owner.Children[0], childConstraints);
                    var endPlaceable = scope.Measure(place.Owner.Children[1], childConstraints);
                    var startCenter = state.ThumbCenterX(state.StartValue, 0, size.Width);
                    var endCenter = state.ThumbCenterX(state.EndValue, 0, size.Width);
                    place.Arrange(startPlaceable, startCenter - thumbDiameter / 2, (size.Height - thumbDiameter) / 2, startPlaceable.MeasuredSize);
                    place.Arrange(endPlaceable, endCenter - thumbDiameter / 2, (size.Height - thumbDiameter) / 2, endPlaceable.MeasuredSize);
                    var dotConstraints = Constraints.Tight(12, 12);
                    var startDot = scope.Measure(place.Owner.Children[2], dotConstraints);
                    var endDot = scope.Measure(place.Owner.Children[3], dotConstraints);
                    place.Arrange(startDot, startCenter - 6, (size.Height - 12) / 2, startDot.MeasuredSize);
                    place.Arrange(endDot, endCenter - 6, (size.Height - 12) / 2, endDot.MeasuredSize);
                });
            }
        });
        var state = slot.State;
        state.Min = min;
        state.Max = max;
        state.Steps = steps;
        state.OnValueChange = onValueChange;
        state.OnValueChangeFinished = onValueChangeFinished;
        state.Enabled = enabled;
        state.StartValue = startValue;
        state.EndValue = endValue;

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled }
                .CustomDraw(state, slot.Draw, slot.Measure)
                .Then(new FocusRingElement { FocusedProbe = () => slot.StartFocusable.IsKeyboardFocused || slot.EndFocusable.IsKeyboardFocused }),
            Children = new Element[]
            {
                Thumb(slot.StartFocusable, slot.StartThumbKey, slot.StartSemantics),
                Thumb(slot.EndFocusable, slot.EndThumbKey, slot.EndSemantics),
                Dot(slot, 0, slot.StartDotDraw),
                Dot(slot, 1, slot.EndDotDraw),
            },
        };
    }

    static ContainerElement Thumb(Focusable focusable, Func<KeyEvent, KeyEventPass, bool> keyHandler, Semantics semantics) => new()
    {
        Layout = LayoutKind.None,
        Modifier = new FocusableElement(existingNode: focusable)
            .Then(new KeyHandlerElement(keyHandler))
            .Then(new SemanticsElement(new SemanticsConfiguration(), semantics)),
    };

    static ContainerElement Dot(RangeSliderSlot slot, int thumb, Action<DrawScope> draw)
    {
        var state = slot.State;
        var spec = state.InnerFastFor(thumb) ? SliderInnerFastSpec : SliderInnerNormalSpec;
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

    private sealed class ScrollbarSlot
    {
        public required ScrollbarState State { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Func<MeasureScope, Measurable, Constraints, MeasureResult> Measure { get; set; } =
            static (scope, content, constraints) => scope.Layout(0, 0, _ => { });
    }

    [Composable]
    public static Element Scrollbar_Render(
        RenderContext ctx, ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical,
        double thickness = 12, Color? thumbColor = null, Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
    {
        var slot = ctx.UseMemo(() =>
        {
            var s = new ScrollbarSlot
            {
                State = new ScrollbarState(
                    state, orientation, ctx.FrameClock, thickness, thumbColor, trackColor, visibility),
            };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                s.State.Draw(scope);
            };
            s.Measure = s.State.Measure;
            s.State.InvalidateDraw = () => s.Host?.InvalidateDraw();
            s.State.InvalidateMeasure = () => s.Host?.InvalidateMeasure();
            return s;
        });

        slot.State.ApplyConfig(state, orientation, thickness, thumbColor, trackColor, visibility);

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = Modifier.Empty.CustomDraw(slot.State, slot.Draw, slot.Measure)
                .Then(new PointerHandlerElement(slot.State.OnPointer) { Cancelled = slot.State.OnPointerCancelled }),
        };
    }
}
