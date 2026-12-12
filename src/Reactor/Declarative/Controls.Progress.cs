using System;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
    /// <summary>进度指示器的槽位状态（ProgressState 本体 + 绘制委托 + 宿主节点）。</summary>
    private sealed class ProgressSlot
    {
        public required ProgressState State { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> IndicatorDraw { get; set; } = _ => { };
    }

    [Composable]
    public static Element Progress_Render(RenderContext ctx, ProgressKind progressKind, float? fraction)
    {
        var slot = ctx.UseMemo(() =>
        {
            var state = new ProgressState(progressKind, fraction);
            var s = new ProgressSlot { State = state };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.Draw(scope);
            };
            s.IndicatorDraw = scope =>
            {
                if (!state.IndicatorsActive)
                    return;

                var bounds = scope.SpaceBounds;
                scope.Fill(
                    bounds,
                    CornerRadius.All(bounds.Height / 2),
                    ThemeAmbient.Current.AccentFillColorDefault);
            };
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();

            if (state.Kind == ProgressKind.Linear)
            {
                state.Indicator1Ref = new CompositionRef();
                state.Indicator2Ref = new CompositionRef();
            }
            else
            {
                state.ForegroundRef = new CompositionRef(change =>
                {
                    if (change.Type == CompositionRefUpdateType.Unmounted)
                    {
                        if (change.OldVisual is { } old)
                            state.StopRotation(old);
                    }
                    else if (change.NewVisual is { } visual)
                    {
                        state.StartRotation(visual);
                    }
                });
            }

            return s;
        });
        var state = slot.State;
        state.Progress = fraction;

        var semantics = new SemanticsConfiguration();
        if (state.Progress is { } value)
            semantics.Set(SemanticsProperties.ProgressBarRangeInfo, new ProgressBarRangeInfo(value, 0f, 1f));

        Modifier chain = new SemanticsElement(semantics);
        if (state.Kind == ProgressKind.Linear)
            chain = chain.Then(new ClipElement());

        chain = chain.CustomDraw(state, slot.Draw, state.Measure);

        Element[] children = state.Kind == ProgressKind.Linear
            ? new Element[]
            {
                Indicator(slot, ProgressState.LinearIndicator1WidthFraction, state.Indicator1Ref!),
                Indicator(slot, ProgressState.LinearIndicator2WidthFraction, state.Indicator2Ref!),
            }
            : new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = Modifier.Empty.CustomDraw(state, state.DrawForegroundArc, MeasureForeground)
                        .Then(new CompositionRefElement(state.ForegroundRef!)),
                },
            };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = chain,
            Children = children,
        };
    }

    static ContainerElement Indicator(ProgressSlot slot, double widthFraction, CompositionRef reference) => new()
    {
        Layout = LayoutKind.None,
        Modifier = Modifier.Empty.CustomDraw(
                slot.State, slot.IndicatorDraw,
                (scope, content, constraints) => MeasureIndicator(scope, constraints, widthFraction))
            .Then(new CompositionRefElement(reference)),
    };

    static MeasureResult MeasureIndicator(MeasureScope scope, Constraints constraints, double widthFraction)
    {
        var width = double.IsFinite(constraints.MaxWidth)
            ? constraints.MaxWidth * widthFraction
            : 200 * widthFraction;
        var height = double.IsFinite(constraints.MaxHeight)
            ? Math.Min(3.0, constraints.MaxHeight)
            : 3.0;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    static MeasureResult MeasureForeground(MeasureScope scope, Measurable content, Constraints constraints)
    {
        var width = double.IsFinite(constraints.MaxWidth) ? constraints.MaxWidth : 40;
        var height = double.IsFinite(constraints.MaxHeight) ? constraints.MaxHeight : 40;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}
