using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>开关三件套的参数（对应 Compose Material3 <c>Switch</c>/<c>Checkbox</c>/<c>RadioButton</c>）。</summary>
public sealed record ToggleProps(
    ToggleKind Kind,
    bool Checked,
    bool Indeterminate,
    bool Enabled,
    Action<bool>? OnCheckedChange);

/// <summary>
/// 开关三件套组件（Switch/Checkbox/RadioButton 共用一个组件、Kind 区分）：受控模型——
/// Checked/Indeterminate 由外部持有，激活只上报期望值。状态住组件自持的 <see cref="ToggleState"/>，
/// 组装声明为普通元素树（尺寸/绘制/点击/焦点/语义/键盘激活全走通用描述符）。
/// </summary>
public class ToggleComponent : Component<ToggleProps>
{
    private ToggleState? _state;
    private InteractionSource? _source;
    private Node? _host;
    private Action<DrawScope>? _draw;
    private Action<DrawScope>? _radioDotDraw;
    private Action<DrawScope>? _pressedDotDraw;
    private Action<DrawScope>? _checkDraw;
    private Action<DrawScope>? _dashDraw;
    private Action? _activate;

    ToggleState State => _state ??= CreateState();

    ToggleState CreateState()
    {
        _source = new InteractionSource();
        var state = new ToggleState(
            Props.Kind, Props.Checked, Props.Indeterminate, Props.Enabled, Context?.FrameClock, _source);
        _draw = scope =>
        {
            _host = scope.Node;
            state.SyncInteraction();
            state.Draw(scope);
        };
        _radioDotDraw = state.DrawRadioDot;
        _pressedDotDraw = state.DrawPressedDot;
        _checkDraw = state.DrawCheckGlyph;
        _dashDraw = state.DrawIndeterminateDash;
        _activate = () => ToggleControl.Activate(state);
        state.InvalidateDraw = () => _host?.InvalidateDraw();
        return state;
    }

    public override Element Render()
    {
        var state = State;
        state.Kind = Props.Kind;
        state.Checked = Props.Checked;
        state.Indeterminate = Props.Indeterminate;
        state.Enabled = Props.Enabled;
        state.OnCheckedChange = Props.OnCheckedChange;
        state.RefreshState();

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, ToggleControl.Role(Props.Kind));
        semantics.Set(
            SemanticsProperties.ToggleableState,
            ToggleControl.State(Props.Kind, Props.Checked, Props.Indeterminate));

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new SizeElement(ToggleControl.Width(Props.Kind), ToggleControl.Height(Props.Kind))
                .CustomDraw(state, _draw)
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(_source))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = state })
                .Then(new FocusRingElement { Source = _source }),
            // 字形拆独立元素（同 Slider 内点形）：外层 wrapper 只定位，内层挂 VisualProperties 缩放/不透明度。
            Children = Props.Kind switch
            {
                ToggleKind.RadioButton => new Element[] { RadioDot(), PressedDot() },
                ToggleKind.Checkbox => new Element[] { CheckGlyph(), Dash() },
                _ => Array.Empty<Element>(),
            },
        };
    }

    /// <summary>RadioButton 中心点（恒 12×12）：缩放目标随悬停/按下，透明度随选中，均由视觉属性补间。</summary>
    ContainerElement RadioDot()
    {
        var state = State;
        var glyphSpec = state.GlyphFast ? ToggleState.GlyphFastSpec : ToggleState.GlyphNormalSpec;
        var scale = state.GlyphScaleTarget;
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new OffsetElement(new Point(4, 4)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    // 平移通道同规格：分解后平移含枢轴补偿项，异速/立即时会中途漂移（播完才居中）。
                    Modifier = new VisualPropertiesElement(
                            scaleX: scale, scaleY: scale,
                            scaleXTransition: glyphSpec, scaleYTransition: glyphSpec,
                            translationXTransition: glyphSpec, translationYTransition: glyphSpec,
                            opacity: state.DotOpacityTarget,
                            opacityTransition: ToggleState.DotFadeSpec)
                        .Then(new CustomDrawElement(state, _radioDotDraw!))
                        .Then(new SizeElement(12, 12)),
                },
            },
        };
    }

    /// <summary>RadioButton 未选按下小圆点（恒 10×10）：缩放随按下状态，绘制由按下门控。</summary>
    ContainerElement PressedDot()
    {
        var state = State;
        var scale = state.PressedDotScaleTarget;
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new OffsetElement(new Point(5, 5)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = new VisualPropertiesElement(
                            scaleX: scale, scaleY: scale,
                            scaleXTransition: ToggleState.PressedGlyphSpec,
                            scaleYTransition: ToggleState.PressedGlyphSpec,
                            translationXTransition: ToggleState.PressedGlyphSpec,
                            translationYTransition: ToggleState.PressedGlyphSpec)
                        .Then(new CustomDrawElement(state, _pressedDotDraw!))
                        .Then(new SizeElement(10, 10)),
                },
            },
        };
    }

    /// <summary>Checkbox 对勾（整盒 20×20）：不透明度随选中状态由视觉属性补间。</summary>
    ContainerElement CheckGlyph()
    {
        var state = State;
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new VisualPropertiesElement(
                    opacity: state.CheckOpacityTarget,
                    opacityTransition: ToggleState.CheckFadeSpec)
                .Then(new CustomDrawElement(state, _checkDraw!))
                .Then(new SizeElement(20, 20)),
        };
    }

    /// <summary>Checkbox 中间态横杠（整盒 20×20）：不透明度随中间态立即切换。</summary>
    ContainerElement Dash()
    {
        var state = State;
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new VisualPropertiesElement(opacity: state.DashOpacityTarget)
                .Then(new CustomDrawElement(state, _dashDraw!))
                .Then(new SizeElement(20, 20)),
        };
    }
}
