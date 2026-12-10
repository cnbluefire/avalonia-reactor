using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>进度指示器参数（对应 Compose Material3 <c>LinearProgressIndicator</c>/<c>CircularProgressIndicator</c>）：Progress 为 0..1 确定型分数，null 为不确定型动画。</summary>
public sealed record ProgressProps(ProgressKind Kind, float? Progress);

/// <summary>
/// 进度指示器组件（线性/圆形共用，Kind 在首次渲染时定型）：本体只画轨道（线性不确定态留白），
/// 指示器/前景弧是普通子元素（量测走绘制件的 MeasureAction，定位由本体量测委托安排）。
/// 不确定型动画全部在 composition 服务端（子树视觉平移/旋转），状态住自持的 <see cref="ProgressState"/>。
/// </summary>
public class ProgressComponent : Component<ProgressProps>
{
    private ProgressState? _state;
    private Node? _host;
    private Action<DrawScope>? _draw;
    private Action<DrawScope>? _indicatorDraw;

    ProgressState State => _state ??= CreateState();

    ProgressState CreateState()
    {
        var state = new ProgressState(Props.Kind, Props.Progress);
        _draw = scope =>
        {
            _host = scope.Node;
            state.Draw(scope);
        };
        _indicatorDraw = scope =>
        {
            // 子节点恒常驻：未启动平移（未绑定/已转确定）时此处不画，画与不画由状态决定。
            if (!state.IndicatorsActive)
                return;

            var bounds = scope.SpaceBounds;
            scope.Fill(
                bounds,
                CornerRadius.All(bounds.Height / 2),
                ThemeAmbient.Current.AccentFillColorDefault);
        };
        state.InvalidateDraw = () => _host?.InvalidateDraw();

        if (state.Kind == ProgressKind.Linear)
        {
            state.Indicator1Ref = new CompositionRef();
            state.Indicator2Ref = new CompositionRef();
        }
        else
        {
            // 绑定/尺寸变化时启动旋转（幂等，尺寸无关的枢轴由比例声明兑现）、解绑停播；
            // 模式切换时启停由状态同步负责。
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

        return state;
    }

    public override Element Render()
    {
        var state = State;
        state.Progress = Props.Progress;

        var semantics = new SemanticsConfiguration();
        if (state.Progress is { } fraction)
            semantics.Set(SemanticsProperties.ProgressBarRangeInfo, new ProgressBarRangeInfo(fraction, 0f, 1f));

        Modifier chain = new SemanticsElement(semantics);
        if (state.Kind == ProgressKind.Linear)
            // 模板以 ClipRect 裁剪滑出条外的指示器段。必须排在 CustomDraw（布局件）之前：
            // 裁剪空间按链上在先的布局件收窄到内容测量尺寸（120）会误裁到半条外。
            chain = chain.Then(new ClipElement());

        chain = chain.Then(new CustomDrawElement(state, _draw, state.Measure));

        Element[] children = state.Kind == ProgressKind.Linear
            ? new Element[]
            {
                Indicator(ProgressState.LinearIndicator1WidthFraction, state.Indicator1Ref!),
                Indicator(ProgressState.LinearIndicator2WidthFraction, state.Indicator2Ref!),
            }
            : new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = new CustomDrawElement(state, state.DrawForegroundArc, MeasureForeground)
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

    /// <summary>线性指示器子元素：量测定比例宽/3 高（委托与旧量测策略同逻辑），绘制整段圆角填充。</summary>
    ContainerElement Indicator(double widthFraction, CompositionRef reference) => new()
    {
        Layout = LayoutKind.None,
        Modifier = new CustomDrawElement(
                State, _indicatorDraw,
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

    /// <summary>圆形前景弧子元素量测：填满包装给定的可用尺寸（包装已按期望尺寸定后）。</summary>
    static MeasureResult MeasureForeground(MeasureScope scope, Measurable content, Constraints constraints)
    {
        var width = double.IsFinite(constraints.MaxWidth) ? constraints.MaxWidth : 40;
        var height = double.IsFinite(constraints.MaxHeight) ? constraints.MaxHeight : 40;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}
