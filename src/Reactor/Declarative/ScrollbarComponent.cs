using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 滚动条参数（对应 Compose Desktop 的 <c>VerticalScrollbar</c>/<c>HorizontalScrollbar</c>，样式取 WinUI ScrollBar）：
/// 与滚动容器并排放置并共享同一份 <see cref="State"/>。布局约定：沿滚动轴的长度应等于容器视口长度。
/// </summary>
public sealed record ScrollbarProps(
    ScrollState State,
    ScrollOrientation Orientation = ScrollOrientation.Vertical,
    double Thickness = 12,
    Color? ThumbColor = null,
    Color? TrackColor = null,
    ScrollbarVisibility Visibility = ScrollbarVisibility.Visible);

/// <summary>
/// 滚动条组件：状态住自持的 <see cref="ScrollbarState"/>（内嵌共享同一份滚动状态），
/// 组装声明为普通元素树（绘制/量测与指针拖动全走通用描述符）。
/// </summary>
public class ScrollbarComponent : Component<ScrollbarProps>
{
    private ScrollbarState? _state;
    private Node? _host;
    private Action<DrawScope>? _draw;
    private Func<MeasureScope, Measurable, Constraints, MeasureResult>? _measure;

    ScrollbarState State => _state ??= CreateState();

    ScrollbarState CreateState()
    {
        var state = new ScrollbarState(
            Props.State, Props.Orientation, Context?.FrameClock,
            Props.Thickness, Props.ThumbColor, Props.TrackColor, Props.Visibility);
        _draw = scope =>
        {
            _host = scope.Node;
            state.Draw(scope);
        };
        _measure = state.Measure;
        state.InvalidateDraw = () => _host?.InvalidateDraw();
        state.InvalidateMeasure = () => _host?.InvalidateMeasure();
        return state;
    }

    public override Element Render()
    {
        var state = State;
        state.ApplyConfig(
            Props.State, Props.Orientation, Props.Thickness,
            Props.ThumbColor, Props.TrackColor, Props.Visibility);

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = Modifier.Empty.CustomDraw(state, _draw, _measure)
                .Then(new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled }),
        };
    }
}
