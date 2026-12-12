using System;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
    /// <summary>开关三件套的槽位状态（ToggleState 本体 + 绘制委托 + 宿主节点）。</summary>
    private sealed class ToggleSlot
    {
        public required ToggleState State { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> RadioDotDraw { get; set; } = _ => { };
        public Action<DrawScope> PressedDotDraw { get; set; } = _ => { };
        public Action<DrawScope> CheckDraw { get; set; } = _ => { };
        public Action<DrawScope> DashDraw { get; set; } = _ => { };
        public Action Activate { get; set; } = () => { };
    }

    [Composable]
    public static Element Toggle_Render(
        RenderContext ctx, ToggleKind toggleKind, bool isChecked, bool indeterminate,
        bool enabled, Action<bool>? onCheckedChange)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() =>
        {
            var state = new ToggleState(toggleKind, isChecked, indeterminate, enabled, ctx.FrameClock, interaction.Source);
            var s = new ToggleSlot { State = state };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.SyncInteraction();
                state.Draw(scope);
            };
            s.RadioDotDraw = state.DrawRadioDot;
            s.PressedDotDraw = state.DrawPressedDot;
            s.CheckDraw = state.DrawCheckGlyph;
            s.DashDraw = state.DrawIndeterminateDash;
            s.Activate = () => ToggleControl.Activate(state);
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();
            return s;
        });
        var state = slot.State;
        state.Kind = toggleKind;
        state.Checked = isChecked;
        state.Indeterminate = indeterminate;
        state.Enabled = enabled;
        state.OnCheckedChange = onCheckedChange;
        state.RefreshState();

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, ToggleControl.Role(toggleKind));
        semantics.Set(
            SemanticsProperties.ToggleableState,
            ToggleControl.State(toggleKind, isChecked, indeterminate));

        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new SizeElement(ToggleControl.Width(toggleKind), ToggleControl.Height(toggleKind))
                .CustomDraw(state, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(interaction.Source))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = state })
                .Then(new FocusRingElement { Source = interaction.Source }),
            Children = toggleKind switch
            {
                ToggleKind.RadioButton => new Element[] { RadioDot(slot), PressedDot(slot) },
                ToggleKind.Checkbox => new Element[] { CheckGlyph(slot), Dash(slot) },
                _ => Array.Empty<Element>(),
            },
        };
    }

    static ContainerElement RadioDot(ToggleSlot slot)
    {
        var state = slot.State;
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
                    Modifier = new VisualPropertiesElement(
                            scaleX: scale, scaleY: scale,
                            scaleXTransition: glyphSpec, scaleYTransition: glyphSpec,
                            translationXTransition: glyphSpec, translationYTransition: glyphSpec,
                            opacity: state.DotOpacityTarget,
                            opacityTransition: ToggleState.DotFadeSpec)
                        .Then(new CustomDrawElement(state, slot.RadioDotDraw))
                        .Then(new SizeElement(12, 12)),
                },
            },
        };
    }

    static ContainerElement PressedDot(ToggleSlot slot)
    {
        var state = slot.State;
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
                        .Then(new CustomDrawElement(state, slot.PressedDotDraw))
                        .Then(new SizeElement(10, 10)),
                },
            },
        };
    }

    static ContainerElement CheckGlyph(ToggleSlot slot)
    {
        var state = slot.State;
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new VisualPropertiesElement(
                    opacity: state.CheckOpacityTarget,
                    opacityTransition: ToggleState.CheckFadeSpec)
                .Then(new CustomDrawElement(state, slot.CheckDraw))
                .Then(new SizeElement(20, 20)),
        };
    }

    static ContainerElement Dash(ToggleSlot slot)
    {
        var state = slot.State;
        return new ContainerElement
        {
            Layout = LayoutKind.None,
            Modifier = new VisualPropertiesElement(opacity: state.DashOpacityTarget)
                .Then(new CustomDrawElement(state, slot.DashDraw))
                .Then(new SizeElement(20, 20)),
        };
    }
}
