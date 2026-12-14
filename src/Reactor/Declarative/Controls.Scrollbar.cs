using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>滚动条（函数组件）：轨道/滑块/翻页与拖动，状态由 ScrollState 共享。</summary>
public static partial class Controls
{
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

        return new Box {
            Modifier = Modifier.Empty.CustomDraw(slot.State, slot.Draw, slot.Measure)
                .Then(new PointerHandlerElement(slot.State.OnPointer) { Cancelled = slot.State.OnPointerCancelled })};
    }
}
