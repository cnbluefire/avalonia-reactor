namespace Reactor.Core;

/// <summary>
/// 开关类控件基类（对应 WinUI3 ToggleSwitch/CheckBox/RadioButton 的受控模型）：
/// <see cref="Checked"/> 由外部持有、切换经 <see cref="OnCheckedChange"/> 回写，节点不自翻转；
/// 点击（复用 Clickable 的按下/抬起判定）与焦点后 Space/Enter 均触发切换意图，
/// 动画值 0→1 由弹簧驱动供子类绘制滑块/对勾/圆点，语义 ToggleableState 与角色同步。
/// </summary>
public abstract class ToggleNode : Node
{
    private static readonly SpringSpec<float> ToggleSpec = new(dampingRatio: 1f, stiffness: 400f);

    private readonly Clickable _clickable = new();
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();
    private readonly Animatable<float, AnimationVector1D> _anim = new(0f, TwoWayConverters.Float);
    private readonly MonotonicFrameClock? _clock;

    private bool _checked;
    private bool _enabled = true;

    protected ToggleNode(
        bool checkedValue,
        Action<bool>? onCheckedChange,
        MonotonicFrameClock? clock,
        SemanticsRole role)
        : base(NodeKind.Custom)
    {
        _clock = clock;
        _checked = checkedValue;
        OnCheckedChange = onCheckedChange;
        _anim.SnapTo(checkedValue ? 1f : 0f);
        _semantics.Role = role;
        _semantics.ToggleableState = checkedValue ? ToggleableState.On : ToggleableState.Off;
        // 语义树的 OnClick 由 Clickable 自动抄入（见 Semantics 构建），故只设 Clickable.OnClick 一处。
        _clickable.OnClick = ToggleFromActivation;

        Modifiers.AddPinned(_clickable);
        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(_semantics);
        Modifiers.AddPinned(new ToggleKeyNode(this));
        Modifiers.AddPinned(new ToggleObserveNode(this));
    }

    /// <summary>当前选中状态（受控：由外部赋值，动画随之补间）。</summary>
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
                return;

            _checked = value;
            RefreshToggleState();
        }
    }

    /// <summary>当前语义开关状态（子类可覆写，如复选框中间态）。</summary>
    protected virtual ToggleableState CurrentToggleState =>
        _checked ? ToggleableState.On : ToggleableState.Off;

    /// <summary>动画目标值（子类可覆写，如中间态停在 0.5）。</summary>
    protected virtual float ToggleAnimationTarget => _checked ? 1f : 0f;

    /// <summary>同步语义状态并按目标值动画（Checked 变化与子类中间态变化共用）。</summary>
    protected void RefreshToggleState()
    {
        _semantics.ToggleableState = CurrentToggleState;
        AnimateTo(ToggleAnimationTarget);
        InvalidateDraw();
    }

    /// <summary>切换意图回调（参数为期望的新状态；调用方据此更新 Checked）。</summary>
    public Action<bool>? OnCheckedChange { get; set; }

    /// <summary>是否可操作（禁用时不响应指针/键盘并灰显）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _clickable.Enabled = value;
            OnPointerStateChanged();
            InvalidateDraw();
        }
    }

    /// <summary>动画值（0=未选、1=已选；绘制读取，测试断言终点）。</summary>
    internal float AnimValue => _anim.Value;

    private bool _pointerHovered;
    private bool _pointerPressed;

    /// <summary>
    /// 指针悬停中（子类悬停反馈用）。由观察节点按事件类型自跟踪维护：
    /// 同节点 Main 趟按修饰符逆序派发，读 Clickable 状态会读到更新前的值；
    /// 且悬停 Enter/Exit 是仅走 Main 趟的合成事件，Final 趟等不到。
    /// </summary>
    protected bool PointerHovered => _pointerHovered;

    /// <summary>指针按下中（观察节点自跟踪：Press 置位、Release/Cancel/界外移动清位）。</summary>
    protected bool PointerPressed => _pointerPressed;

    /// <summary>帧时钟（子类悬停动画用；无钟时瞬时生效）。</summary>
    protected MonotonicFrameClock? FrameClock => _clock;

    /// <summary>悬停/按下状态变化钩子（子类据此启动悬停动画；基类观察节点在状态更新后调用）。</summary>
    protected virtual void OnPointerStateChanged()
    {
    }

    internal void ToggleFromActivation()
    {
        if (!_enabled)
            return;

        OnCheckedChange?.Invoke(!_checked);
    }

    void AnimateTo(float target)
    {
        if (_clock is null)
        {
            _anim.SnapTo(target);
            return;
        }

        _ = AnimateAsync(target);
    }

    async Task AnimateAsync(float target)
    {
        try
        {
            await _anim.AnimateTo(target, ToggleSpec, _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>按动画值在两色间插值（RGB 线性）。</summary>
    protected static Color LerpColor(Color from, Color to, float t)
    {
        byte Ch(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        return Color.FromArgb(
            Ch(from.A, to.A), Ch(from.R, to.R), Ch(from.G, to.G), Ch(from.B, to.B));
    }

    /// <summary>禁用时降低不透明度（交互控件灰显口径）。</summary>
    protected Color Dim(Color color) =>
        _enabled ? color : Color.FromArgb((byte)(color.A * 0.45), color.R, color.G, color.B);

    /// <summary>
    /// 悬停/按下观察节点（Main 趟）：按事件类型自跟踪悬停/按下状态并请子类处理（如启动悬停动画），
    /// 不消费事件。见 <see cref="PointerHovered"/> 的派发顺序说明。
    /// </summary>
    private sealed class ToggleObserveNode(ToggleNode owner) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main)
                return;

            switch (pointerEvent.Type)
            {
                case PointerEventType.Enter:
                    owner._pointerHovered = true;
                    break;
                case PointerEventType.Exit:
                    owner._pointerHovered = false;
                    owner._pointerPressed = false;
                    break;
                case PointerEventType.Press:
                    owner._pointerPressed = true;
                    break;
                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    owner._pointerPressed = false;
                    break;
                case PointerEventType.Move:
                    if (owner._pointerPressed &&
                        !new Rect(0, 0, size.Width, size.Height).Contains(pointerEvent.Position))
                    {
                        owner._pointerPressed = false;
                    }

                    break;
                default:
                    return;
            }

            owner.OnPointerStateChanged();
            owner.InvalidateDraw();
        }

        public override void OnCancelPointerInput()
        {
            owner._pointerPressed = false;
            owner.OnPointerStateChanged();
            owner.InvalidateDraw();
        }
    }

    /// <summary>键盘触发节点：焦点后 Space/Enter 切换。</summary>
    private sealed class ToggleKeyNode(ToggleNode owner) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                keyEvent.Key is not (Key.Space or Key.Enter) ||
                !owner.Enabled)
            {
                return false;
            }

            owner.ToggleFromActivation();
            return true;
        }
    }
}

/// <summary>
/// 开关节点（对应 WinUI3 <c>ToggleSwitch</c>）：40×20 轨道（圆头），滑块随选中态滑向另一端（弹簧）。
/// 状态色按 WinUI 资源：关闭填充 ControlAltFillColorSecondary（悬停 Tertiary、按下 Quarternary）+ 1px
/// ControlStrongStrokeColorDefault 外描边（开启态描边透明度交叉淡出至 0）；开启填充 AccentFill 三级；
/// 滑块关闭为 TextFillColorSecondary、开启为 TextOnAccentFillColorPrimary（Dark 黑 / Light 白）；
/// 悬停时滑块 12→14、按下 17×14（167ms 补间，无钟时瞬时）。
/// </summary>
public sealed class SwitchNode : ToggleNode
{
    private static readonly TweenSpec<float> HoverSpec = new(167, easing: EasingFunctions.FastOutSlowIn);

    private readonly Animatable<float, AnimationVector1D> _hoverAnim = new(0f, TwoWayConverters.Float);

    public SwitchNode(
        bool checkedValue = false,
        Action<bool>? onCheckedChange = null,
        MonotonicFrameClock? clock = null)
        : base(checkedValue, onCheckedChange, clock, SemanticsRole.Switch)
    {
    }

    /// <summary>悬停动画值（0 常态、1 悬停、2 按下；绘制读取，测试断言终点）。</summary>
    internal float HoverAnimValue => _hoverAnim.Value;

    protected override void OnPointerStateChanged()
    {
        var target = !Enabled ? 0f : PointerPressed ? 2f : PointerHovered ? 1f : 0f;
        if (_hoverAnim.Value == target)
            return;

        if (FrameClock is null)
            _hoverAnim.SnapTo(target);
        else
            _ = AnimateHoverAsync(target);
    }

    async Task AnimateHoverAsync(float target)
    {
        try
        {
            await _hoverAnim.AnimateTo(target, HoverSpec, FrameClock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(new Size(40, 20));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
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
}

/// <summary>
/// <summary>
/// 复选框节点（对应 WinUI3 <c>CheckBox</c>）：20×20 方框（圆角 4），选中时强调色填充 + Fluent 对勾多边形
/// （动画值淡入，路径数据取 WinUI ListViewItem/AnimatedAccept 的对勾多边形，替代字体 ✓）；
/// 未选中透明底强色描边；中间态语义见 <see cref="Indeterminate"/>。
/// </summary>
public sealed class CheckboxNode : ToggleNode
{
    // WinUI 对勾多边形顶点（原始坐标系 295×260，包围盒 x 0..295、y 18..240）。
    private static readonly (double X, double Y)[] CheckPolygon =
    {
        (0, 123), (39, 93), (124, 164), (256, 18), (295, 49), (124, 240),
    };

    private bool _indeterminate;

    public CheckboxNode(
        ITextShaper? shaper = null,
        bool checkedValue = false,
        Action<bool>? onCheckedChange = null,
        MonotonicFrameClock? clock = null)
        : base(checkedValue, onCheckedChange, clock, SemanticsRole.CheckBox)
    {
        // shaper 参数仅为兼容既有构造签名；对勾改走路径绘制后不再需要整形器。
        _ = shaper;
    }

    /// <summary>
    /// 中间态（部分选中，对应 Compose 的 <c>ToggleableState.Indeterminate</c>）：
    /// 语义为 Indeterminate、动画停在 0.5、绘制横杠；此时激活报告 true（同 Compose）。
    /// </summary>
    public bool Indeterminate
    {
        get => _indeterminate;
        set
        {
            if (_indeterminate == value)
                return;

            _indeterminate = value;
            RefreshToggleState();
        }
    }

    protected override ToggleableState CurrentToggleState =>
        _indeterminate ? ToggleableState.Indeterminate : base.CurrentToggleState;

    protected override float ToggleAnimationTarget =>
        _indeterminate ? 0.5f : base.ToggleAnimationTarget;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(new Size(20, 20));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var t = AnimValue;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        var accent = Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
        var borderOff = Enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongStrokeColorDisabled;
        var glyphColor = Enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled;

        var fill = Color.FromArgb((byte)Math.Round(accent.A * t), accent.R, accent.G, accent.B);
        if (t > 0.01f)
            scope.Fill(bounds, radius, fill);

        scope.Stroke(bounds, radius, LerpColor(borderOff, accent, t), 1);

        if (t > 0.01f && !_indeterminate)
        {
            var color = Color.FromArgb(
                (byte)Math.Round(glyphColor.A * t), glyphColor.R, glyphColor.G, glyphColor.B);
            // 对勾多边形缩放到盒宽的 66% 并居中（模板 CheckGlyph 光学边距近似：上移 1px）。
            var glyphWidth = bounds.Width * 0.66;
            var scale = glyphWidth / 295.0;
            var glyphHeight = 222 * scale;
            var left = bounds.X + (bounds.Width - glyphWidth) / 2;
            var top = bounds.Y + (bounds.Height - glyphHeight) / 2 - 1;
            var path = new List<PathNode>(CheckPolygon.Length + 1);
            for (var i = 0; i < CheckPolygon.Length; i++)
            {
                var (px, py) = CheckPolygon[i];
                var point = new Point(left + px * scale, top + (py - 18) * scale);
                path.Add(i == 0 ? new PathNode.MoveTo(point.X, point.Y) : new PathNode.LineTo(point.X, point.Y));
            }

            path.Add(PathNode.Close.Instance);
            scope.FillPath(path, color);
        }

        if (_indeterminate)
        {
            var dashWidth = bounds.Width * 0.6;
            var dashHeight = 3.0;
            var dashAlpha = (byte)Math.Round(glyphColor.A * Math.Clamp(t * 2, 0, 1));
            scope.Fill(
                new Rect(
                    bounds.X + (bounds.Width - dashWidth) / 2,
                    bounds.Y + (bounds.Height - dashHeight) / 2,
                    dashWidth,
                    dashHeight),
                CornerRadius.All(dashHeight / 2),
                Color.FromArgb(dashAlpha, glyphColor.R, glyphColor.G, glyphColor.B));
        }
    }
}

/// <summary>
/// 单选按钮节点（对应 WinUI3 <c>RadioButton</c>）：20×20 圆环 + 随动画缩放的中心点。
/// </summary>
public sealed class RadioButtonNode : ToggleNode
{

    public RadioButtonNode(
        bool checkedValue = false,
        Action<bool>? onCheckedChange = null,
        MonotonicFrameClock? clock = null)
        : base(checkedValue, onCheckedChange, clock, SemanticsRole.RadioButton)
    {
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(new Size(20, 20));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var t = AnimValue;
        var radius = CornerRadius.All(bounds.Width / 2);
        var accent = Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
        var borderOff = Enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongStrokeColorDisabled;

        scope.Stroke(bounds, radius, LerpColor(borderOff, accent, t), 1);

        if (t > 0.01f)
        {
            var dot = bounds.Width * 0.5 * t;
            var dotRect = new Rect(
                bounds.X + (bounds.Width - dot) / 2,
                bounds.Y + (bounds.Height - dot) / 2,
                dot,
                dot);
            scope.Fill(dotRect, CornerRadius.All(dot / 2), accent);
        }
    }
}
