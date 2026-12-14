using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reactor.Declarative.Controls;

namespace Reactor.Core;

/// <summary>
/// 开关类控件种类（组合式开关的尺寸/角色参数）。对应 WinUI 的 ToggleSwitch/CheckBox/RadioButton，
/// 三者共用同一组通用件，仅尺寸、绘制与中间态不同——不再为每个开关维护专属节点类（M55 试点、M56 收敛）。
/// </summary>
public enum ToggleKind
{
    Switch,
    Checkbox,
    RadioButton,
}

/// <summary>
/// 开关状态持有者（纯状态对象）：持有选中弹簧、悬停/中心点动画值与同步逻辑，并提供按种类绘制的方法；
/// 绘制执行由通用 <see cref="CustomDrawModifierNode"/> 的委托承载，指针瞬态经 <see cref="InteractionSource"/>
/// 在绘制期同步（取代旧观察节点）。Switch 画 40×20 轨道与滑块；Checkbox 画方框+对勾/横杠；RadioButton 画圆环+中心点。
/// </summary>
internal sealed class ToggleState
{
    private static readonly SpringSpec<float> ToggleSpec = new(dampingRatio: 1f, stiffness: 400f);
    // WinUI ControlFasterAnimationDuration = 83ms（ToggleSwitch 悬停/按下状态动画时长）。
    private static readonly TweenSpec<float> HoverSpec = new(83, easing: EasingFunctions.FastOutSlowIn);

    // WinUI AnimatedAccept 对勾中心线（48 单位空间三点折线，映射到盒面比例见 DrawCheckbox）。
    private static readonly (double X, double Y)[] CheckPolyline =
    {
        (-15.17, 0.02), (-5.0, 10.19), (15.34, -10.34),
    };

    private readonly Animatable<float, AnimationVector1D> _anim;
    private readonly Animatable<float, AnimationVector1D> _hoverAnim;

    // RadioButton 中心点尺寸（模板 RadioButtonCheckGlyphSize：常态 12 / 悬停 14 / 按下 10 / 禁用 14）：
    // 改独立元素 + VisualProperties 缩放承接（目标由交互快照派生，无 UI 线程逐帧状态）。
    internal static readonly TweenSpec<float> GlyphFastSpec = new(167, easing: EasingFunctions.FastOutSlowIn);
    internal static readonly TweenSpec<float> GlyphNormalSpec = new(250, easing: EasingFunctions.FastOutSlowIn);

    // RadioButton 未选按下小圆点（模板 PressedCheckGlyph：4->10 用 Fast 167ms，松开即回 4 不可见）：同改视觉属性缩放。
    internal static readonly TweenSpec<float> PressedGlyphSpec = new(167, easing: EasingFunctions.FastOutSlowIn);

    // 选中交叉淡入时长近似（原选中弹簧临界阻尼约 250ms 停稳；纯视觉通道只认 Tween 系规格）。
    internal static readonly TweenSpec<float> DotFadeSpec = new(250, easing: EasingFunctions.FastOutSlowIn);
    internal static readonly TweenSpec<float> CheckFadeSpec = new(250, easing: EasingFunctions.FastOutSlowIn);

    // 各动画当前目标值：目标未变化时不重启动画（重组帧会反复走更新路径，重启会让动画永远走不完）。
    private float _animTarget;
    private float _hoverTarget;

    private bool _hovered;
    private bool _pressed;

    internal ToggleState(
        ToggleKind kind, bool isChecked, bool indeterminate, bool enabled,
        MonotonicFrameClock? clock, InteractionSource source)
    {
        Kind = kind;
        Checked = isChecked;
        Indeterminate = indeterminate;
        Enabled = enabled;
        Source = source;
        // 时钟只在创建时绑进各动画对象（执行环境），状态对象本身不存钟。
        _anim = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
        _hoverAnim = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
        _anim.SnapTo(Target());
        _animTarget = Target();
        source.Changed += SyncInteraction;
    }

    internal ToggleKind Kind { get; set; }

    internal bool Checked { get; set; }

    internal bool Indeterminate { get; set; }

    internal bool Enabled { get; set; }

    internal InteractionSource Source { get; }

    /// <summary>选中变化回调（受控回写：调用方据此更新 Checked）。</summary>
    internal Action<bool>? OnCheckedChange { get; set; }

    /// <summary>宿主绘制失效回调（工厂在挂载后接线到绘制节点）。</summary>
    internal Action? InvalidateDraw { get; set; }

    /// <summary>选中动画值（0 未选、0.5 中间态、1 已选；绘制读取，测试断言终点）。</summary>
    internal float AnimValue => _anim.Value;

    /// <summary>悬停动画值（Switch：0 常态、1 悬停、2 按下）。</summary>
    internal float HoverAnimValue => _hoverAnim.Value;

    /// <summary>RadioButton 中心点缩放目标（基准 12px：常态 1、悬停/禁用 14/12、按下 10/12；读交互快照即订阅）。</summary>
    internal double GlyphScaleTarget =>
        !Enabled ? 14.0 / 12 : Source.IsPressed ? 10.0 / 12 : Source.IsHovered ? 14.0 / 12 : 1;

    /// <summary>中心点缩放该走短时长（Fast 167ms：常态/禁用）还是正常时长（Normal 250ms：悬停/按下）。</summary>
    internal bool GlyphFast => !Enabled || (!Source.IsHovered && !Source.IsPressed);

    /// <summary>RadioButton 中心点不透明度目标（选中 1、未选 0）。</summary>
    internal double DotOpacityTarget => Checked ? 1 : 0;

    /// <summary>RadioButton 按下小圆点缩放目标（基准 10px：按下 1、松开 0.4 即直径 4）。</summary>
    internal double PressedDotScaleTarget => Enabled && Source.IsPressed ? 1 : 0.4;

    /// <summary>Checkbox 对勾不透明度目标（已选且非中间态为 1）。</summary>
    internal double CheckOpacityTarget => Checked && !Indeterminate ? 1 : 0;

    /// <summary>Checkbox 中间态横杠不透明度目标（中间态为 1）。</summary>
    internal double DashOpacityTarget => Indeterminate ? 1 : 0;

    float Target() =>
        Kind == ToggleKind.Checkbox && Indeterminate ? 0.5f : Checked ? 1f : 0f;

    /// <summary>参数更新后调用：动画值向新目标补间（无钟直落）并失效绘制。</summary>
    internal void RefreshState()
    {
        var target = Target();
        if (target != _animTarget)
        {
            _animTarget = target;
            _ = AnimateAsync(target);
        }

        SyncInteraction();
        InvalidateDraw?.Invoke();
    }

    /// <summary>从交互快照同步悬停/按下（绘制期调用，变化时驱动悬停动画；读快照即订阅重绘）。</summary>
    internal void SyncInteraction()
    {
        var hovered = Source.IsHovered;
        var pressed = Source.IsPressed;
        if (hovered == _hovered && pressed == _pressed)
            return;

        _hovered = hovered;
        _pressed = pressed;
        OnPointerStateChanged();
    }

    async Task AnimateAsync(float target)
    {
        try
        {
            await _anim.AnimateTo(target, ToggleSpec);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>悬停/按下状态变化时驱动滑块尺寸动画（Switch）；RadioButton/Checkbox 字形目标改视觉属性通道由组件派生。</summary>
    internal void OnPointerStateChanged()
    {
        if (Kind != ToggleKind.Switch)
            return;

        var target = !Enabled ? 0f : _pressed ? 2f : _hovered ? 1f : 0f;
        if (target == _hoverTarget)
            return;

        _hoverTarget = target;
        _ = AnimateHoverAsync(target);
    }

    async Task AnimateHoverAsync(float target)
    {
        try
        {
            await _hoverAnim.AnimateTo(target, HoverSpec);
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal void Draw(DrawScope scope)
    {
        switch (Kind)
        {
            case ToggleKind.Switch:
                DrawSwitch(scope);
                break;
            case ToggleKind.Checkbox:
                DrawCheckbox(scope);
                break;
            default:
                DrawRadio(scope);
                break;
        }
    }

    static Color LerpColor(Color from, Color to, float t)
    {
        byte Ch(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        return Color.FromArgb(
            Ch(from.A, to.A), Ch(from.R, to.R), Ch(from.G, to.G), Ch(from.B, to.B));
    }

    void DrawSwitch(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var t = AnimValue;
        var trackRadius = CornerRadius.All(bounds.Height / 2);
        var hovered = Enabled && _hovered;
        var pressed = Enabled && _pressed;

        var trackOff = !Enabled ? theme.ControlAltFillColorDisabled
            : pressed ? theme.ControlAltFillColorQuarternary
            : hovered ? theme.ControlAltFillColorTertiary
            : theme.ControlAltFillColorSecondary;
        var trackOn = !Enabled ? theme.AccentFillColorDisabled
            : pressed ? theme.AccentFillColorTertiary
            : hovered ? theme.AccentFillColorSecondary
            : theme.AccentFillColorDefault;
        scope.Fill(bounds, trackRadius, LerpColor(trackOff, trackOn, t));

        // 关闭态外描边（开启态透明度交叉淡出，与模板 OuterBorder/SwitchKnobBounds 对位）。
        if (t < 0.99f)
        {
            var stroke = Enabled ? theme.ControlStrongStrokeColorDefault : theme.ControlStrongStrokeColorDisabled;
            var alpha = (byte)Math.Round(stroke.A * (1 - t));
            if (alpha > 0)
                scope.Stroke(bounds, trackRadius, Color.FromArgb(alpha, stroke.R, stroke.G, stroke.B), 1);
        }

        // 滑块尺寸：常态 12×12、悬停 14×14、按下 17×14（hoverAnim 在 0..2 间分段插值）。
        var h = _hoverAnim.Value;
        var knobWidth = Math.Min(bounds.Width, h <= 1 ? 12 + 2 * h : 14 + 3 * (h - 1));
        var knobHeight = Math.Min(bounds.Height, h <= 1 ? 12 + 2 * h : 14);
        var centerFrom = bounds.X + bounds.Height * 0.5;
        var centerTo = bounds.Right - bounds.Height * 0.5;
        var centerX = centerFrom + (centerTo - centerFrom) * t;
        var centerY = bounds.Y + bounds.Height / 2;
        var thumbRect = new Rect(
            centerX - knobWidth / 2,
            centerY - knobHeight / 2,
            knobWidth,
            knobHeight);
        var knobOff = Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled;
        var knobOn = Enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled;
        scope.Fill(
            thumbRect,
            CornerRadius.All(Math.Min(knobWidth, knobHeight) / 2),
            LerpColor(knobOff, knobOn, t));
    }

    void DrawCheckbox(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var t = AnimValue;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        var accent = Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
        var borderOff = Enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongStrokeColorDisabled;

        // 中间态背景为全不透明强调填充（WinUI Indeterminate 状态），不随动画值半透明。
        var fillFactor = Indeterminate ? 1f : t;
        var fill = Color.FromArgb((byte)Math.Round(accent.A * fillFactor), accent.R, accent.G, accent.B);
        if (fillFactor > 0.01f)
            scope.Fill(bounds, radius, fill);

        scope.Stroke(
            bounds,
            radius,
            Indeterminate ? accent : LerpColor(borderOff, accent, t),
            1);

        // 对勾/横杠不再在此绘制：独立字形元素 + 视觉属性不透明度承接（见 DrawCheckGlyph/DrawIndeterminateDash）。
    }

    /// <summary>对勾绘制（独立字形元素，20×20）：AnimatedAccept 中心线几何，不透明度由外层视觉属性控制。</summary>
    internal void DrawCheckGlyph(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var glyphColor = Enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled;
        // 对勾中心线按 AnimatedAccept 几何映射：48 单位画布缩放到盒面，图层缩放 0.7，笔画 4 单位。
        var scale = bounds.Width * 0.7 / 48.0;
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var path = new List<PathNode>(CheckPolyline.Length);
        for (var i = 0; i < CheckPolyline.Length; i++)
        {
            var (px, py) = CheckPolyline[i];
            var point = new Point(center.X + px * scale, center.Y + py * scale);
            path.Add(i == 0 ? new PathNode.MoveTo(point.X, point.Y) : new PathNode.LineTo(point.X, point.Y));
        }

        scope.StrokePath(path, glyphColor, Math.Max(1.0, 4 * scale), StrokeLineCap.Round, StrokeLineJoin.Round);
    }

    /// <summary>中间态横杠绘制（独立字形元素，20×20）：AnimatedAccept 中间态水平中心线。</summary>
    internal void DrawIndeterminateDash(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var glyphColor = Enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled;
        var scale = bounds.Width * 0.7 / 48.0;
        var halfSpan = 11.8 * scale;
        var y = bounds.Y + bounds.Height / 2;
        var dash = new PathNode[]
        {
            new PathNode.MoveTo(bounds.X + bounds.Width / 2 - halfSpan, y),
            new PathNode.LineTo(bounds.X + bounds.Width / 2 + halfSpan, y),
        };
        scope.StrokePath(dash, glyphColor, Math.Max(1.0, 4 * scale), StrokeLineCap.Round, StrokeLineJoin.Round);
    }

    void DrawRadio(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var t = AnimValue;
        var hovered = Enabled && _hovered;
        var pressed = Enabled && _pressed;

        // 外圈填充/描边按模板状态资源（未选 AltFill 三级 + 强描边；选中 Accent 三级），
        // 选中态以动画值交叉淡入（模板 CheckOuterEllipse 透明度动画的等价合成）。
        var outerFill = !Enabled ? theme.ControlAltFillColorDisabled
            : pressed ? theme.ControlAltFillColorQuarternary
            : hovered ? theme.ControlAltFillColorTertiary
            : theme.ControlAltFillColorSecondary;
        var outerStroke = !Enabled || pressed
            ? theme.ControlStrongStrokeColorDisabled
            : theme.ControlStrongStrokeColorDefault;
        var checkedFill = !Enabled ? theme.AccentFillColorDisabled
            : pressed ? theme.AccentFillColorTertiary
            : hovered ? theme.AccentFillColorSecondary
            : theme.AccentFillColorDefault;

        scope.Fill(bounds, CornerRadius.All(bounds.Width / 2), LerpColor(outerFill, checkedFill, t));
        scope.Stroke(bounds, CornerRadius.All(bounds.Width / 2), LerpColor(outerStroke, checkedFill, t), 1);

        // 中心点与按下小圆点不再在此绘制：独立元素 + 视觉属性缩放/不透明度承接（见 DrawRadioDot/DrawPressedDot）。
    }

    /// <summary>中心点绘制（独立元素，恒 12×12）：缩放与不透明度由外层视觉属性控制，描边随缩放同行。</summary>
    internal void DrawRadioDot(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        scope.Fill(bounds, CornerRadius.All(bounds.Width / 2), theme.TextOnAccentFillColorPrimary);
        // 中心点描边为 elevation 边（模板 CheckGlyph Stroke：选中 AccentControlElevationBorder、禁用 ControlElevationBorder，1px 竖直渐变近似）。
        var dotStroke = Enabled
            ? Brush.VerticalGradient(new[] { theme.ControlStrokeColorOnAccentDefault, theme.ControlStrokeColorOnAccentSecondary })
            : Brush.VerticalGradient(new[] { theme.ControlStrokeColorSecondary, theme.ControlStrokeColorDefault });
        scope.Stroke(bounds, CornerRadius.All(bounds.Width / 2), dotStroke, 1);
    }

    /// <summary>未选按下小圆点绘制（独立元素，恒 10×10）：仅按下时绘制（松开即消失，同旧门控），透明度随选中动画值淡出。</summary>
    internal void DrawPressedDot(DrawScope scope)
    {
        if (!_pressed || AnimValue >= 0.99f)
            return;

        var theme = ThemeAmbient.Current;
        var pressedColor = theme.TextOnAccentFillColorPrimary;
        var alpha = (byte)Math.Round(pressedColor.A * (1 - AnimValue));
        if (alpha <= 0)
            return;

        var bounds = scope.SpaceBounds;
        scope.Fill(
            bounds,
            CornerRadius.All(bounds.Width / 2),
            Color.FromArgb(alpha, pressedColor.R, pressedColor.G, pressedColor.B));
    }
}

/// <summary>
/// 开关控件的共享小助手（状态对象在 ToggleState；组装在 Toggle 生成元素/槽位）。
/// </summary>
internal static class ToggleControl
{
    internal static double Width(ToggleKind kind) => kind == ToggleKind.Switch ? 40 : 20;

    internal static double Height(ToggleKind kind) => 20;

    internal static SemanticsRole Role(ToggleKind kind) => kind switch
    {
        ToggleKind.Switch => SemanticsRole.Switch,
        ToggleKind.Checkbox => SemanticsRole.CheckBox,
        _ => SemanticsRole.RadioButton,
    };

    internal static ToggleableState State(ToggleKind kind, bool isChecked, bool indeterminate) =>
        kind == ToggleKind.Checkbox && indeterminate ? ToggleableState.Indeterminate
        : isChecked ? ToggleableState.On
        : ToggleableState.Off;

    internal static bool Next(ToggleState state) =>
        state.Kind == ToggleKind.Checkbox && state.Indeterminate || !state.Checked;

    internal static void Activate(ToggleState state)
    {
        if (state.Enabled)
            state.OnCheckedChange?.Invoke(Next(state));
    }
}
