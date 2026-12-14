using System;
using System.Globalization;

namespace Reactor.Core;

/// <summary>数值框步进按钮放置模式（对应 WinUI <c>NumberBoxSpinButtonPlacementMode</c>）。</summary>
public enum NumberBoxSpinButtonPlacementMode
{
    /// <summary>内嵌：双钮并排于文本框内右侧（WinUI Inline：悬停/聚焦时浮现，模板 SpinButtonsVisible）。</summary>
    Inline,

    /// <summary>紧凑：双钮竖排缩于文本框内右侧窄列（WinUI Compact：悬停/聚焦时浮现，模板 SpinButtonsPopup）。</summary>
    Compact,

    /// <summary>隐藏：无步进钮（仅键盘/编辑步进）。</summary>
    Hidden,
}

/// <summary>
/// 数值步进框节点（对应 WinUI 的 <c>NumberBox</c>；Compose 无同名组件，取其受控值模型）：
/// 选择头形态为「内嵌文本框 + 右侧双箭头按钮（WinUI NumberBox 三模式：Compact 双钮竖排序时浮现、
/// Inline 两钮并排悬停浮现、Hidden 无钮；字形 E70E/E70D）」。<see cref="Value"/> 受控、钳到 [Min, Max]；
/// 文本可直接编辑（编辑中不钳值，Enter/↑↓/箭头/SetProgress 时解析提交，非法文本回退当前值）；
/// ↑/↓ 小步（<see cref="Step"/>）、PageUp/PageDown 大步（10×Step）、Home/End 到端点；
/// 语义 Role=Slider + ProgressBarRangeInfo + SetProgress（UIA RangeValue），
/// 文本经内嵌字段暴露 EditableText。
/// </summary>
internal sealed class NumericUpDownNode : Node
{
    // 左内边距由字段 textInsets(10,5,6,6) 提供（同 TextBox 壳），此处只预留右侧钮区，勿再叠加。
    private const double PaddingX = 0;
    // Inline 步进按钮区：上钮(32) + 间隔(4) + 下钮(32) + 外边距各 4 = 76（模板 Margin/MinWidth，见 SpinAreaWidth）。
    private const double SpinButtonSize = 32;
    private const double SpinButtonMargin = 4;

    private readonly TextInputNode _field;
    private readonly Semantics _semantics = new();

    private float _value;
    private float _min;
    private float _max = 100f;
    private float _step = 1f;
    private bool _enabled = true;
    private NumberBoxSpinButtonPlacementMode _spinButtonPlacementMode =
        NumberBoxSpinButtonPlacementMode.Compact;
    private bool _spinHot;

    private string _editText = "";


    private int _hoverButton = -1; // -1 无、0 上、1 下（默认值即上钮会让默认态误画悬停底）
    private int _pressedButton = -1;
    private bool _pointerHot; // 指针在框内（TextControl PointerOver 底色用）

    // 双箭头拦截跟踪状态（原 SpinnerPointerNode 字段，逻辑搬回宿主、经通用指针处理器转发）。
    private int _spinnerPressed = -1;
    private long _spinnerTrackedId;
    private bool _spinnerFired;

    public NumericUpDownNode(
        AvaloniaTextShaper shaper,
        float value = 0f,
        Action<float>? onValueChange = null,
        float min = 0f,
        float max = 100f,
        float step = 1f,
        bool enabled = true,
        double width = 160,
        TextStyle style = default,
        NumberBoxSpinButtonPlacementMode spinButtonPlacementMode =
            NumberBoxSpinButtonPlacementMode.Compact)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        if (max <= min)
            throw new ArgumentOutOfRangeException(nameof(max), "Max 必须大于 Min。");
        if (step <= 0)
            throw new ArgumentOutOfRangeException(nameof(step), "Step 必须大于 0。");

        _min = min;
        _max = max;
        _step = step;
        _enabled = enabled;
        _spinButtonPlacementMode = spinButtonPlacementMode;
        OnValueChange = onValueChange;
        DesiredWidth = width > 0 ? width : 160;
        Style = style;
        _value = Clamp(value);
        _editText = FormatValue(_value);

        // 纯输入无自带边框（外壳统一绘制）；WinUI 文本内边距由构造参数复现原几何。
        _field = new TextInputNode(
            shaper, _editText, OnFieldTextChanged, style: Style,
            enabled: enabled, singleLine: true,
            onDone: CommitFromField, textInsets: new Thickness(10, 5, 6, 6));
        Add(_field);

        _semantics.Role = SemanticsRole.Slider;
        _semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_value, _min, _max, SmallStep: _step);
        _semantics.SetProgress = enabled ? SetProgressFromSemantics : null;
        RefreshSemanticsText();

        Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = OnNumericKey });
        Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = OnSpinnerPointer,
            Cancelled = OnSpinnerCancelled,
        });
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>内嵌文本框（测试/Demo 定位用）。</summary>
    internal TextInputNode Field => _field;

    /// <summary>当前值（受控回写赋值：钳到 [Min, Max]，并同步字段文本）。</summary>
    public float Value
    {
        get => _value;
        set
        {
            var clamped = Clamp(value);
            if (_value == clamped)
                return;

            _value = clamped;
            SyncFromValue();
        }
    }

    /// <summary>最小值（须小于 <see cref="Max"/>）。</summary>
    public float Min
    {
        get => _min;
        set
        {
            if (value >= _max)
                throw new ArgumentOutOfRangeException(nameof(value), "Min 必须小于 Max。");
            if (_min == value)
                return;
            _min = value;
            Renormalize();
        }
    }

    /// <summary>最大值（须大于 <see cref="Min"/>）。</summary>
    public float Max
    {
        get => _max;
        set
        {
            if (value <= _min)
                throw new ArgumentOutOfRangeException(nameof(value), "Max 必须大于 Min。");
            if (_max == value)
                return;
            _max = value;
            Renormalize();
        }
    }

    /// <summary>步长（须大于 0；↑/↓ 与箭头点击的步进量）。</summary>
    public float Step
    {
        get => _step;
        set
        {
            if (value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Step 必须大于 0。");
            _step = value;
        }
    }

    /// <summary>步进按钮放置模式（Compact 并排常驻 / Inline 内嵌竖排序时浮现 / Hidden 无钮）。</summary>
    public NumberBoxSpinButtonPlacementMode SpinButtonPlacementMode
    {
        get => _spinButtonPlacementMode;
        set
        {
            if (_spinButtonPlacementMode == value)
                return;

            _spinButtonPlacementMode = value;
            _hoverButton = -1;
            _pressedButton = -1;
            _spinHot = false;
            _pointerHot = false;
            InvalidateMeasure();
        }
    }

    /// <summary>步进钮占用宽度（Inline 并排 76 / Compact 竖排 32 / Hidden 0）。</summary>
    double SpinAreaWidth => _spinButtonPlacementMode switch
    {
        NumberBoxSpinButtonPlacementMode.Inline => SpinAreaWidthInline,
        NumberBoxSpinButtonPlacementMode.Hidden => 0,
        _ => 32,
    };

    const double SpinAreaWidthInline = 76;

    /// <summary>双钮是否浮现（Compact 竖排 / Inline 并排同口径：字段聚焦 / 指针热区 hover / 按下中；WinUI SpinButtonsPopup 与 SpinButtonsVisible 状态）。</summary>
    bool SpinButtonsVisible =>
        _spinButtonPlacementMode != NumberBoxSpinButtonPlacementMode.Hidden &&
        (_field.IsFocused || _spinHot || _pressedButton >= 0);

    /// <summary>值变化回调（参数为期望的新值；调用方据此更新 <see cref="Value"/>）。</summary>
    public Action<float>? OnValueChange { get; set; }

    /// <summary>是否可操作（禁用时不响应并灰显；字段同步禁用）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _field.Enabled = value;
            _semantics.SetProgress = value ? SetProgressFromSemantics : null;
            if (value)
                _semantics.Configuration.Remove(SemanticsProperties.Enabled);
            else
                _semantics.Configuration.Set(SemanticsProperties.Enabled, false);

            InvalidateDraw();
        }
    }

    /// <summary>期望宽度（默认 160）。</summary>
    public double DesiredWidth { get; set; }

    private TextStyle _style;

    /// <summary>文本样式（同步写入内嵌字段；修复主题切换重渲染时字段仍用旧样式的冻结问题）。</summary>
    public TextStyle Style
    {
        get => _style;
        set
        {
            // 样式原样透传（含未指定字段）：最终回落在量测器统一解析（字号/颜色/平台默认字体），
            // 不在此映射为 Default 全量值——否则继承链（如 LocalTextStyle 的 FontFamily）会被截断。
            if (_style == value)
                return;
            _style = value;
            _field?.Style = value;
            InvalidateMeasure();
        }
    }

    float Clamp(float v) => Math.Clamp(v, _min, _max);

    void Renormalize()
    {
        _value = Clamp(_value);
        SyncFromValue();
    }

    void SyncFromValue()
    {
        _semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(_value, _min, _max, SmallStep: _step);
        _editText = FormatValue(_value);
        RefreshSemanticsText();
        if (_field.Value != _editText)
            _field.Value = _editText;

        InvalidateMeasure();
        InvalidateDraw();
    }

    void RefreshSemanticsText()
    {
        _semantics.Configuration.Set(SemanticsProperties.Text, _editText);
        _semantics.EditableText = _editText;
    }

    /// <summary>
    /// 字段文本变化：只记编辑文本与语义（不钳值、不上报数值），并把受控字段的文本同步到
    /// 新值。字段的 <c>OnValueChange</c> 回调不会改其自身 <c>Value</c>，若不同步，
    /// 第二次输入会按旧文本长度切片越界。
    /// </summary>
    void OnFieldTextChanged(string newText)
    {
        _editText = newText;
        RefreshSemanticsText();
        if (_field.Value != newText)
            _field.Value = newText;
    }

    /// <summary>Enter 提交（字段 OnDone）：解析编辑文本并上报，非法时回退显示当前值。</summary>
    void CommitFromField()
    {
        if (TryParse(_editText, out var parsed))
            ReportValue(parsed);
        else
        {
            _editText = FormatValue(_value);
            RefreshSemanticsText();
            if (_field.Value != _editText)
                _field.Value = _editText;
        }
    }

    /// <summary>上报一次期望值变化（钳制后无变化不触发回调）。</summary>
    internal bool ReportValue(float target)
    {
        var resolved = Clamp(target);
        if (resolved == _value)
        {
            // 值未变：把字段文本复位为规范格式（非法输入回退）。
            var fallback = FormatValue(_value);
            _editText = fallback;
            RefreshSemanticsText();
            if (_field.Value != fallback)
                _field.Value = fallback;
            return false;
        }

        OnValueChange?.Invoke(resolved);
        return true;
    }

    internal bool StepBy(float delta) => ReportValue(_value + delta);

    bool SetProgressFromSemantics(float target)
    {
        if (!_enabled)
            return false;

        return ReportValue(target);
    }

    static string FormatValue(float value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    static bool TryParse(string text, out float value)
    {
        var ok = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        return ok && float.IsFinite(value);
    }

    /// <summary>双箭头区左界（相对本节点空间左边缘；区宽随模式：Compact 76 / Inline 32 / Hidden 0）。</summary>
    double ButtonsLeft(double spaceWidth, double spaceLeft) =>
        spaceLeft + spaceWidth - SpinAreaWidth;

    /// <summary>上钮矩形（Inline 并排：距右 4+32+4；Compact 内嵌竖排上半：右端 32 宽、上边距 1、钮间隙 4）。</summary>
    Rect UpButtonRect(Rect bounds) => _spinButtonPlacementMode switch
    {
        NumberBoxSpinButtonPlacementMode.Compact => new(
            bounds.Right - 32, bounds.Y + 1, 32,
            Math.Max(0, (bounds.Height - 2 - 4) / 2)),
        NumberBoxSpinButtonPlacementMode.Hidden => new(bounds.Right, bounds.Y, 0, 0),
        _ => new(bounds.Right - SpinAreaWidthInline + SpinButtonMargin, bounds.Y + SpinButtonMargin,
            SpinButtonSize, Math.Max(0, bounds.Height - SpinButtonMargin * 2)),
    };

    /// <summary>下钮矩形（Inline 并排贴右；Compact 竖排下半）。</summary>
    Rect DownButtonRect(Rect bounds) => _spinButtonPlacementMode switch
    {
        NumberBoxSpinButtonPlacementMode.Compact => new(
            bounds.Right - 32,
            bounds.Y + 1 + Math.Max(0, (bounds.Height - 2 - 4) / 2) + 4,
            32,
            Math.Max(0, (bounds.Height - 2 - 4) / 2)),
        NumberBoxSpinButtonPlacementMode.Hidden => new(bounds.Right, bounds.Y, 0, 0),
        _ => new(bounds.Right - SpinButtonMargin - SpinButtonSize, bounds.Y + SpinButtonMargin,
            SpinButtonSize, Math.Max(0, bounds.Height - SpinButtonMargin * 2)),
    };

    /// <summary>纯几何按钮判定（不看 Inline 可见性，热区判定用）：-1 无、0 上钮、1 下钮。</summary>
    int ButtonAtRaw(Point pos, Size size)
    {
        var bounds = new Rect(0, 0, size.Width, size.Height);
        if (UpButtonRect(bounds).Contains(pos))
            return 0;
        return DownButtonRect(bounds).Contains(pos) ? 1 : -1;
    }

    /// <summary>按坐标判定按钮：-1 无、0 上钮、1 下钮（钮外边距与间隙不命中；未浮现/Hidden 恒无）。</summary>
    int ButtonAt(Point pos, Size size, double buttonsLeft)
    {
        _ = buttonsLeft;
        if (!SpinButtonsVisible)
            return -1;

        return ButtonAtRaw(pos, size);
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var innerMaxWidth = double.IsInfinity(constraints.MaxWidth)
            ? double.PositiveInfinity
            : Math.Max(0, DesiredWidth - PaddingX - SpinAreaWidth);
        var fieldPlaceable = scope.Measure(
            _field, Constraints.Loose(innerMaxWidth + 16, constraints.MaxHeight));

        var desiredWidth = Math.Max(
            DesiredWidth,
            PaddingX + fieldPlaceable.Width + SpinAreaWidth);
        var size = constraints.Constrain(new Size(
            desiredWidth, fieldPlaceable.MeasuredSize.Height));
        return scope.Layout(size.Width, size.Height, s =>
        {
            var fieldY = (s.ParentHeight - fieldPlaceable.MeasuredSize.Height) / 2;
            // 字段区填满至步进钮区左界：空白区点击亦聚焦字段（只按文本宽排列时空白命中外壳）。
            var fieldWidth = Math.Max(0, s.ParentWidth - PaddingX - SpinAreaWidth);
            s.Arrange(fieldPlaceable, PaddingX, fieldY, new Size(fieldWidth, fieldPlaceable.MeasuredSize.Height));
        });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        // TextControl 状态底（perf2026）：聚焦 InputActive、悬停 Secondary、常态 Default、禁用 Disabled；禁用边 ControlStrokeColorDefault。
        var fill = !_enabled ? theme.ControlFillColorDisabled
            : _field.IsFocused ? theme.ControlFillColorInputActive
            : _pointerHot ? theme.ControlFillColorSecondary
            : theme.ControlFillColorDefault;
        scope.Fill(bounds, radius, fill);
        scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);
        if (_enabled && _field.IsFocused)
        {
            // 聚焦下边框加粗为 Accent（同 TextBox 的 TextControlBorderThemeThicknessFocused）：
            // 裁底部 2px 条描内缩圆角路径，底边随圆角弧收尾（同 TextBox 壳口径）。
            var accentRadius = new CornerRadius(
                Math.Max(0, radius.TopLeft - 1),
                Math.Max(0, radius.TopRight - 1),
                Math.Max(0, radius.BottomRight - 1),
                Math.Max(0, radius.BottomLeft - 1));
            scope.PushClip(new Rect(bounds.X, bounds.Bottom - 2, bounds.Width, 2), CornerRadius.Zero);
            try
            {
                scope.Stroke(bounds.Inflate(Thickness.All(-1)), accentRadius, theme.AccentFillColorDefault, 2);
            }
            finally
            {
                scope.Pop();
            }
        }

        if (SpinButtonsVisible)
        {
            DrawButton(scope, theme, UpButtonRect(bounds), 0);
            DrawButton(scope, theme, DownButtonRect(bounds), 1);
        }
    }

    void DrawButton(DrawScope scope, UiTheme theme, Rect rect, int index)
    {
        // 按钮底：常态透明，悬停 SubtleFillColorSecondary、按下 Tertiary（TextControlButtonBackground 三态）。
        // Inline 钮四周内缩 4 圆角全开；Compact 竖排贴右缘，仅外侧两角圆（模板 PopupSpinButton CornerRadius 口径）。
        var buttonRadius = _spinButtonPlacementMode == NumberBoxSpinButtonPlacementMode.Compact
            ? index == 0
                ? new CornerRadius(0, UiTheme.ControlCornerRadius, 0, 0)
                : new CornerRadius(0, 0, UiTheme.ControlCornerRadius, 0)
            : CornerRadius.All(UiTheme.ControlCornerRadius);
        if (_enabled && _pressedButton == index)
            scope.Fill(rect, buttonRadius, theme.SubtleFillColorTertiary);
        else if (_enabled && _hoverButton == index)
            scope.Fill(rect, buttonRadius, theme.SubtleFillColorSecondary);

        var canStep = _enabled && (index == 0 ? _value < _max : _value > _min);
        // 字形色：TextControlButtonForeground 三态（常态/悬停 Secondary、按下 Tertiary）。
        var color = !canStep ? theme.TextFillColorDisabled
            : _enabled && _pressedButton == index ? theme.TextFillColorTertiary
            : theme.TextFillColorSecondary;

        var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        scope.FillGlyph(index == 0 ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12, center, color);
    }

    internal void SetHoverButton(int index)
    {
        if (_hoverButton == index)
            return;
        _hoverButton = index;
        InvalidateDraw();
    }

    internal void SetPressedButton(int index)
    {
        if (_pressedButton == index)
            return;
        _pressedButton = index;
        InvalidateDraw();
    }

    /// <summary>双箭头拦截（通用指针处理器转发至此）：Initial 趟按下即消费，抬起（仍在同一按钮内）步进一次。</summary>
    internal void OnSpinnerPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!_enabled || pass != PointerEventPass.Initial || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        // 钮区热区先行：指针进入钮几何区即浮现（模板 hover 浮现口径），再走可见性门控判定。
        if (_spinButtonPlacementMode != NumberBoxSpinButtonPlacementMode.Hidden &&
            pointerEvent.Type is PointerEventType.Enter or PointerEventType.Move)
        {
            var hot = ButtonAtRaw(change.Position, size) >= 0;
            if (hot != _spinHot)
            {
                _spinHot = hot;
                InvalidateDraw();
            }
        }

        var buttonsLeft = ButtonsLeft(size.Width, 0);
        var button = ButtonAt(change.Position, size, buttonsLeft);

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
            case PointerEventType.Move:
                SetHoverButton(button >= 0 ? button : -1);
                if (!_pointerHot &&
                    change.Position.X >= 0 && change.Position.X <= size.Width &&
                    change.Position.Y >= 0 && change.Position.Y <= size.Height)
                {
                    _pointerHot = true;
                    InvalidateDraw();
                }

                if (button >= 0)
                    change.Consume();
                break;

            case PointerEventType.Exit:
                _spinHot = false;
                _pointerHot = false;
                SetHoverButton(-1);
                InvalidateDraw();
                break;

            case PointerEventType.Press:
                // 次键（右键）不步进（仅菜单唤起；次键专有判定同 Clickable）。
                if (button < 0 || change.IsConsumed ||
                    (pointerEvent.Buttons.HasFlag(PointerButtons.Secondary) &&
                     !pointerEvent.Buttons.HasFlag(PointerButtons.Primary)))
                    break;

                _spinnerPressed = button;
                _spinnerTrackedId = change.Id;
                _spinnerFired = false;
                SetPressedButton(button);
                change.Consume();
                break;

            case PointerEventType.Release:
                if (_spinnerPressed < 0 || change.Id != _spinnerTrackedId || _spinnerFired)
                    break;

                _spinnerFired = true;
                SetPressedButton(-1);
                if (button == _spinnerPressed)
                    StepBy(_spinnerPressed == 0 ? Step : -Step);

                _spinnerPressed = -1;
                break;

            case PointerEventType.Cancel:
                _spinnerPressed = -1;
                SetPressedButton(-1);
                break;
        }
    }

    internal void OnSpinnerCancelled()
    {
        _spinnerPressed = -1;
        SetPressedButton(-1);
    }

    /// <summary>
    /// 键盘处理（Initial 趟，先于字段编辑键）：↑/↓ 小步、PageUp/PageDown 大步（10×Step）、
    /// Home/End 到端点；其余放行给字段编辑。
    /// </summary>
    internal bool OnNumericKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (!_enabled ||
            keyEvent.Type != KeyEventType.KeyDown ||
            pass != KeyEventPass.Initial)
        {
            return false;
        }

        float target;
        switch (keyEvent.Key)
        {
            case Key.Up:
                target = _value + Step;
                break;
            case Key.Down:
                target = _value - Step;
                break;
            case Key.PageUp:
                target = _value + Step * 10;
                break;
            case Key.PageDown:
                target = _value - Step * 10;
                break;
            case Key.Home:
                target = _min;
                break;
            case Key.End:
                target = _max;
                break;
            default:
                return false;
        }

        ReportValue(target);
        return true;
    }

}
