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
                .Then(new CustomDrawElement(state, _draw))
                .Then(new ClickableElement(_activate) { Enabled = Props.Enabled, InteractionSource = _source })
                .Then(new FocusableElement(_source))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(_activate) { Enabled = Props.Enabled, Holder = state }),
        };
    }
}
