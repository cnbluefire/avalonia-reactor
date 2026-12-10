using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 开关类控件种类（组合式开关的尺寸/角色参数）。对应 WinUI 的 ToggleSwitch/CheckBox/RadioButton，
/// 三者共用同一组修饰符节点，仅尺寸、绘制与中间态不同——不再为每个开关维护专属 Node 类（M55 试点）。
/// </summary>
internal enum ToggleKind
{
    Switch,
    Checkbox,
    RadioButton,
}

/// <summary>
/// 开关绘制修饰符（持有选中弹簧动画值与滑块悬停动画值）：
/// Switch 画 40×20 轨道（关闭 ControlAltFill 三级 + 强描边交叉淡出、开启 AccentFill 三级)与滑块
/// （关闭 TextFillColorSecondary→开启 TextOnAccentFillColorPrimary，悬停 12→14、按下 17×14）；
/// Checkbox 画 20×20 方框 + Fluent 对勾多边形（或中间态横杠）；
/// RadioButton 画圆环 + 缩放中心点。参数由工厂在创建/更新时写入。
/// </summary>
internal sealed class ToggleDrawModifierNode : DrawModifierNode
{
    private static readonly SpringSpec<float> ToggleSpec = new(dampingRatio: 1f, stiffness: 400f);
    // WinUI ControlFasterAnimationDuration = 83ms（ToggleSwitch 悬停/按下状态动画时长）。
    private static readonly TweenSpec<float> HoverSpec = new(83, easing: EasingFunctions.FastOutSlowIn);

    // WinUI AnimatedAccept 对勾中心线（48 单位空间三点折线，映射到盒面比例见 DrawCheckbox）。
    private static readonly (double X, double Y)[] CheckPolyline =
    {
        (-15.17, 0.02), (-5.0, 10.19), (15.34, -10.34),
    };

    private readonly Animatable<float, AnimationVector1D> _anim = new(0f, TwoWayConverters.Float);
    private readonly Animatable<float, AnimationVector1D> _hoverAnim = new(0f, TwoWayConverters.Float);

    // RadioButton 中心点直径动画值（模板 RadioButtonCheckGlyphSize：常态 12 / 悬停 14 / 按下 10 / 禁用 14）。
    private readonly Animatable<float, AnimationVector1D> _glyphAnim = new(12f, TwoWayConverters.Float);

    // RadioButton 未选按下小圆点直径（模板 PressedCheckGlyph：4->10 用 Fast 167ms，松开即回 4 不可见）。
    private static readonly TweenSpec<float> PressedGlyphSpec = new(167, easing: EasingFunctions.FastOutSlowIn);
    private readonly Animatable<float, AnimationVector1D> _pressedGlyphAnim = new(4f, TwoWayConverters.Float);

    // 各动画当前目标值：目标未变化时不重启动画（重组帧会反复走更新路径，重启会让动画永远走不完）。
    private float _animTarget;
    private float _hoverTarget;
    private float _glyphTarget = 12f;
    private float _pressedGlyphTarget = 4f;

    internal ToggleDrawModifierNode(
        ToggleKind kind, bool isChecked, bool indeterminate, bool enabled, MonotonicFrameClock? clock)
    {
        Kind = kind;
        Checked = isChecked;
        Indeterminate = indeterminate;
        Enabled = enabled;
        Clock = clock;
        _anim.SnapTo(Target());
        _animTarget = Target();
    }

    internal ToggleKind Kind { get; set; }

    internal bool Checked { get; set; }

    internal bool Indeterminate { get; set; }

    internal bool Enabled { get; set; }

    internal MonotonicFrameClock? Clock { get; set; }

    /// <summary>指针悬停中（观察节点自跟踪写入；同节点 Main 趟逆序派发，读 Clickable 会读到旧值）。</summary>
    internal bool PointerHovered { get; set; }

    /// <summary>指针按下中（观察节点自跟踪写入）。</summary>
    internal bool PointerPressed { get; set; }

    /// <summary>选中动画值（0 未选、0.5 中间态、1 已选；绘制读取，测试断言终点）。</summary>
    internal float AnimValue => _anim.Value;

    /// <summary>悬停动画值（Switch：0 常态、1 悬停、2 按下）。</summary>
    internal float HoverAnimValue => _hoverAnim.Value;

    /// <summary>中心点直径动画值（RadioButton：常态 12、悬停 14、按下 10）。</summary>
    internal float GlyphAnimValue => _glyphAnim.Value;

    /// <summary>按下小圆点直径动画值（RadioButton 未选按下反馈：4→10）。</summary>
    internal float PressedGlyphAnimValue => _pressedGlyphAnim.Value;

    float Target() =>
        Kind == ToggleKind.Checkbox && Indeterminate ? 0.5f : Checked ? 1f : 0f;

    /// <summary>参数更新后调用：动画值向新目标补间（无钟直落）并失效绘制。</summary>
    internal void RefreshState()
    {
        var target = Target();
        if (target != _animTarget)
        {
            _animTarget = target;
            if (Clock is null)
                _anim.SnapTo(target);
            else
                _ = AnimateAsync(target);
        }

        OnPointerStateChanged();
        Host?.InvalidateDraw();
    }

    async Task AnimateAsync(float target)
    {
        try
        {
            await _anim.AnimateTo(target, ToggleSpec, Clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>悬停/按下状态变化时驱动滑块尺寸动画（Switch）与中心点尺寸动画（RadioButton）。</summary>
    internal void OnPointerStateChanged()
    {
        if (Kind == ToggleKind.RadioButton)
        {
            // PressedCheckGlyph：按下时 4->10（Fast 167ms），松开/禁用即回落到 4（模板无离场过渡）。
            // 目标未变化不重启动画：重组帧会反复调用本方法，重启会让动画永远走不完。
            var pressedGlyphTarget = Enabled && PointerPressed ? 10f : 4f;
            if (pressedGlyphTarget != _pressedGlyphTarget)
            {
                _pressedGlyphTarget = pressedGlyphTarget;
                if (pressedGlyphTarget == 10f)
                {
                    if (Clock is null)
                        _pressedGlyphAnim.SnapTo(10f);
                    else
                        _ = AnimatePressedGlyphAsync();
                }
                else
                {
                    _pressedGlyphAnim.SnapTo(4f);
                }
            }

            // 模板：悬停/按下用 ControlNormalAnimationDuration(250ms)，常态/禁用用 Fast(167ms)。
            var glyphTarget = !Enabled ? 14f : PointerPressed ? 10f : PointerHovered ? 14f : 12f;
            if (glyphTarget == _glyphTarget)
                return;

            _glyphTarget = glyphTarget;

            var duration = !Enabled || glyphTarget == 12f ? 167 : 250;
            var spec = new TweenSpec<float>(duration, easing: EasingFunctions.FastOutSlowIn);
            if (Clock is null)
                _glyphAnim.SnapTo(glyphTarget);
            else
                _ = AnimateGlyphAsync(glyphTarget, spec);
            return;
        }

        if (Kind != ToggleKind.Switch)
            return;

        var target = !Enabled ? 0f : PointerPressed ? 2f : PointerHovered ? 1f : 0f;
        if (target == _hoverTarget)
            return;

        _hoverTarget = target;
        if (Clock is null)
            _hoverAnim.SnapTo(target);
        else
            _ = AnimateHoverAsync(target);
    }

    async Task AnimatePressedGlyphAsync()
    {
        try
        {
            await _pressedGlyphAnim.AnimateTo(10f, PressedGlyphSpec, Clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task AnimateGlyphAsync(float target, TweenSpec<float> spec)
    {
        try
        {
            await _glyphAnim.AnimateTo(target, spec, Clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task AnimateHoverAsync(float target)
    {
        try
        {
            await _hoverAnim.AnimateTo(target, HoverSpec, Clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public override void Draw(DrawScope scope, DrawNext next)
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

        next(scope);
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
        var hovered = Enabled && PointerHovered;
        var pressed = Enabled && PointerPressed;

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
        var glyphColor = Enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled;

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

        if (t > 0.01f && !Indeterminate)
        {
            var color = Color.FromArgb(
                (byte)Math.Round(glyphColor.A * t), glyphColor.R, glyphColor.G, glyphColor.B);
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

            scope.StrokePath(path, color, Math.Max(1.0, 4 * scale), StrokeLineCap.Round, StrokeLineJoin.Round);
        }

        if (Indeterminate)
        {
            // 中间态横杠：AnimatedAccept 中间态几何为水平中心线（跨度 23.6 单位，笔画同对勾）。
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
    }

    void DrawRadio(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var t = AnimValue;
        var radius = CornerRadius.All(bounds.Width / 2);
        var hovered = Enabled && PointerHovered;
        var pressed = Enabled && PointerPressed;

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

        scope.Fill(bounds, radius, LerpColor(outerFill, checkedFill, t));
        scope.Stroke(bounds, radius, LerpColor(outerStroke, checkedFill, t), 1);

        if (t > 0.01f)
        {
            // 中心点直径 = 状态尺寸动画值 × 选中动画值（模板 CheckGlyph 12/14/10）。
            var dot = _glyphAnim.Value * t;
            var dotRect = new Rect(
                bounds.X + (bounds.Width - dot) / 2,
                bounds.Y + (bounds.Height - dot) / 2,
                dot,
                dot);
            scope.Fill(dotRect, CornerRadius.All(dot / 2), theme.TextOnAccentFillColorPrimary);
            // 中心点描边为 elevation 边（模板 CheckGlyph Stroke：选中 AccentControlElevationBorder、禁用 ControlElevationBorder，1px 竖直渐变近似）。
            var dotStroke = Enabled
                ? Brush.VerticalGradient(new[] { theme.ControlStrokeColorOnAccentDefault, theme.ControlStrokeColorOnAccentSecondary })
                : Brush.VerticalGradient(new[] { theme.ControlStrokeColorSecondary, theme.ControlStrokeColorDefault });
            scope.Stroke(dotRect, CornerRadius.All(dot / 2), dotStroke, 1);
        }

        if (pressed && t < 0.99f)
        {
            // 未选按下小圆点（模板 PressedCheckGlyph）：直径随动画值，色同字形填充，随选中动画值淡出。
            var pressedDot = _pressedGlyphAnim.Value;
            var pressedColor = theme.TextOnAccentFillColorPrimary;
            var alpha = (byte)Math.Round(pressedColor.A * (1 - t));
            if (alpha > 0)
            {
                var pressedRect = new Rect(
                    bounds.X + (bounds.Width - pressedDot) / 2,
                    bounds.Y + (bounds.Height - pressedDot) / 2,
                    pressedDot,
                    pressedDot);
                scope.Fill(
                    pressedRect,
                    CornerRadius.All(pressedDot / 2),
                    Color.FromArgb(alpha, pressedColor.R, pressedColor.G, pressedColor.B));
            }
        }
    }
}

/// <summary>
/// 开关悬停/按下观察节点（Main 趟）：按事件类型自跟踪状态写回绘制节点并驱动悬停动画，不消费事件。
/// 自跟踪的原因见 <see cref="ToggleDrawModifierNode.PointerHovered"/>。
/// </summary>
internal sealed class ToggleObserveModifierNode(ToggleDrawModifierNode draw) : PointerInputModifierNode
{
    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                draw.PointerHovered = true;
                break;
            case PointerEventType.Exit:
                draw.PointerHovered = false;
                draw.PointerPressed = false;
                break;
            case PointerEventType.Press:
                draw.PointerPressed = true;
                break;
            case PointerEventType.Release:
            case PointerEventType.Cancel:
                draw.PointerPressed = false;
                break;
            case PointerEventType.Move:
                if (draw.PointerPressed &&
                    !new Rect(0, 0, size.Width, size.Height).Contains(pointerEvent.Position))
                {
                    draw.PointerPressed = false;
                }

                break;
            default:
                return;
        }

        draw.OnPointerStateChanged();
        Host?.InvalidateDraw();
    }

    public override void OnCancelPointerInput()
    {
        draw.PointerPressed = false;
        draw.OnPointerStateChanged();
        Host?.InvalidateDraw();
    }
}

/// <summary>开关键盘触发节点：焦点后 Space/Enter 以期望新值回调（与 Clickable 激活同口径）。</summary>
internal sealed class ToggleKeyModifierNode : KeyInputModifierNode
{
    internal bool Enabled { get; set; }

    /// <summary>期望的新选中值（由工厂按当前参数组装闭包，更新时刷新）。</summary>
    internal Func<bool>? NextValue { get; set; }

    /// <summary>选中变化回调（受控回写：调用方据此更新 Checked）。</summary>
    internal Action<bool>? Callback { get; set; }

    public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.Key is not (Key.Space or Key.Enter) ||
            !Enabled)
        {
            return false;
        }

        Callback?.Invoke(NextValue?.Invoke() ?? false);
        return true;
    }
}

/// <summary>
/// 组合式开关组装工厂（供声明层工厂与测试共用同一套接线）：
/// 容器节点（种类 Toggle）+ 钉住的 Size/绘制/Clickable/Focusable/Semantics/键盘/观察节点。
/// 受控模型与旧 ToggleNode 一致：Checked 由外部持有，激活只上报期望值、节点不自翻转；
/// Checkbox 中间态激活报告 true。
/// </summary>
internal static class ToggleControl
{
    internal static ContainerNode Create(
        ToggleKind kind, bool isChecked, bool indeterminate, bool enabled,
        Action<bool>? onCheckedChange, MonotonicFrameClock? clock)
    {
        var container = new ContainerNode(null, NodeKind.Toggle);
        var draw = new ToggleDrawModifierNode(kind, isChecked, indeterminate, enabled, clock);
        var clickable = new Clickable
        {
            Enabled = enabled,
            OnClick = () => Activate(kind, isChecked, indeterminate, enabled, onCheckedChange),
        };
        var semantics = new Semantics
        {
            Role = Role(kind),
            ToggleableState = State(kind, isChecked, indeterminate),
        };
        var key = new ToggleKeyModifierNode
        {
            Enabled = enabled,
            NextValue = () => Next(kind, isChecked, indeterminate),
            Callback = onCheckedChange,
        };

        container.Modifiers.AddPinned(new SizeModifierNode(Width(kind), Height(kind)));
        container.Modifiers.AddPinned(draw);
        container.Modifiers.AddPinned(clickable);
        container.Modifiers.AddPinned(new Focusable());
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(key);
        container.Modifiers.AddPinned(new ToggleObserveModifierNode(draw));
        return container;
    }

    /// <summary>声明层更新路径：把新参数写入同一组钉住节点（动画值保留在绘制节点中不重置）。</summary>
    internal static void Update(
        ContainerNode container, ToggleKind kind, bool isChecked, bool indeterminate, bool enabled,
        Action<bool>? onCheckedChange)
    {
        var draw = container.Modifiers.Find<ToggleDrawModifierNode>()!;
        var size = container.Modifiers.Find<SizeModifierNode>()!;
        size.Width = Width(kind);
        size.Height = Height(kind);

        draw.Kind = kind;
        draw.Checked = isChecked;
        draw.Indeterminate = indeterminate;
        draw.Enabled = enabled;
        draw.RefreshState();

        var clickable = container.Modifiers.Find<Clickable>()!;
        clickable.Enabled = enabled;
        clickable.OnClick = () => Activate(kind, isChecked, indeterminate, enabled, onCheckedChange);

        var semantics = container.Modifiers.Find<Semantics>()!;
        semantics.Role = Role(kind);
        semantics.ToggleableState = State(kind, isChecked, indeterminate);

        var key = container.Modifiers.Find<ToggleKeyModifierNode>()!;
        key.Enabled = enabled;
        key.NextValue = () => Next(kind, isChecked, indeterminate);
        key.Callback = onCheckedChange;

        container.InvalidateMeasure();
    }

    static double Width(ToggleKind kind) => kind == ToggleKind.Switch ? 40 : 20;

    static double Height(ToggleKind kind) => 20;

    static SemanticsRole Role(ToggleKind kind) => kind switch
    {
        ToggleKind.Switch => SemanticsRole.Switch,
        ToggleKind.Checkbox => SemanticsRole.CheckBox,
        _ => SemanticsRole.RadioButton,
    };

    static ToggleableState State(ToggleKind kind, bool isChecked, bool indeterminate) =>
        kind == ToggleKind.Checkbox && indeterminate ? ToggleableState.Indeterminate
        : isChecked ? ToggleableState.On
        : ToggleableState.Off;

    static bool Next(ToggleKind kind, bool isChecked, bool indeterminate) =>
        kind == ToggleKind.Checkbox && indeterminate || !isChecked;

    static void Activate(
        ToggleKind kind, bool isChecked, bool indeterminate, bool enabled, Action<bool>? onCheckedChange)
    {
        if (enabled)
            onCheckedChange?.Invoke(Next(kind, isChecked, indeterminate));
    }
}
