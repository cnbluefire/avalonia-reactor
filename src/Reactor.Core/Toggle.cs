namespace Reactor.Core;

/// <summary>
/// 开关类控件基类（对应 Compose Material3 Switch/Checkbox/RadioButton 的受控模型）：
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
            InvalidateDraw();
        }
    }

    /// <summary>动画值（0=未选、1=已选；绘制读取，测试断言终点）。</summary>
    internal float AnimValue => _anim.Value;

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
/// 开关节点（对应 WinUI3 <c>ToggleSwitch</c>）：40×20 轨道（圆头），拇指恒定直径随选中态滑向另一端（弹簧）。
/// 开启时轨道为强调填充、滑块白色；关闭轨道为强填充灰；禁用走 Disabled 语义色。
/// </summary>
public sealed class SwitchNode : ToggleNode
{
    private static readonly Color White = Color.FromRgb(0xFF, 0xFF, 0xFF);

    public SwitchNode(
        bool checkedValue = false,
        Action<bool>? onCheckedChange = null,
        MonotonicFrameClock? clock = null)
        : base(checkedValue, onCheckedChange, clock, SemanticsRole.Switch)
    {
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
        var trackOff = Enabled ? theme.ControlStrongFillColorDefault : theme.ControlStrongFillColorDisabled;
        var trackOn = Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
        scope.Fill(bounds, trackRadius, LerpColor(trackOff, trackOn, t));

        var thumbDiameter = bounds.Height * 0.6;
        var centerFrom = bounds.X + bounds.Height * 0.5;
        var centerTo = bounds.Right - bounds.Height * 0.5;
        var centerX = centerFrom + (centerTo - centerFrom) * t;
        var centerY = bounds.Y + bounds.Height / 2;
        var thumbRect = new Rect(
            centerX - thumbDiameter / 2,
            centerY - thumbDiameter / 2,
            thumbDiameter,
            thumbDiameter);
        var thumbColor = !Enabled ? theme.TextFillColorDisabled
            : t > 0.5f ? White
            : theme.ControlStrongFillColorDefault;
        scope.Fill(thumbRect, CornerRadius.All(thumbDiameter / 2), thumbColor);
    }
}

/// <summary>
/// 复选框节点（对应 WinUI3 <c>CheckBox</c>）：20×20 方框（圆角 4），选中时强调色填充 + 对勾（动画值淡入）；
/// 未选中透明底强色描边；中间态语义见 <see cref="Indeterminate"/>。
/// </summary>
public sealed class CheckboxNode : ToggleNode
{

    private readonly TextMeasurer? _measurer;
    private ITextLayout? _checkLayout;
    private bool _indeterminate;

    public CheckboxNode(
        ITextShaper? shaper = null,
        bool checkedValue = false,
        Action<bool>? onCheckedChange = null,
        MonotonicFrameClock? clock = null)
        : base(checkedValue, onCheckedChange, clock, SemanticsRole.CheckBox)
    {
        _measurer = shaper is null ? null : new TextMeasurer(shaper);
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
        _checkLayout = _measurer?.Measure(
            new AnnotatedString("✓"),
            TextStyle.Default with { FontSize = 14 },
            double.PositiveInfinity,
            scope.LayoutDirection).Layout;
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

        if (t > 0.01f && !_indeterminate && _checkLayout is not null)
        {
            var color = Color.FromArgb(
                (byte)Math.Round(glyphColor.A * t), glyphColor.R, glyphColor.G, glyphColor.B);
            var origin = new Point(
                bounds.X + (bounds.Width - _checkLayout.Size.Width) / 2,
                bounds.Y + (bounds.Height - _checkLayout.Size.Height) / 2);
            scope.Text(_checkLayout, origin, color);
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
