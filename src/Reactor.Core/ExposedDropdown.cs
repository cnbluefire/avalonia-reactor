using System;

namespace Reactor.Core;

/// <summary>
/// 下拉选择器锚点节点（对应 WinUI3 <c>ComboBox</c> 的只读选择头，样式按 TextControl 资源）：
/// 输入框样边框内显示当前值文本与展开箭头（▴/▾），点击或焦点后 Space/Enter/↓ 触发展开意图
///（<see cref="OnToggleExpand"/>，开闭由外部持有）；语义角色 DropDownList + Expanded，
/// OnExpand/OnCollapse 分别在收起/展开时报告展开意图（UIA ExpandCollapse）。
/// </summary>
public sealed class ExposedDropdownAnchorNode : Node
{
    private const double PaddingX = 12;
    private const double PaddingY = 8;
    private const double ChevronGap = 8;

    private readonly TextMeasurer _measurer;
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();

    private string _text = string.Empty;
    private bool _expanded;
    private bool _enabled = true;

    private ITextLayout? _textLayout;
    private ITextLayout? _chevronLayout;

    public ExposedDropdownAnchorNode(
        ITextShaper shaper,
        string text = "",
        bool expanded = false,
        Action? onToggleExpand = null,
        bool enabled = true,
        double width = 200,
        TextStyle style = default)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _measurer = new TextMeasurer(shaper);
        _text = text ?? string.Empty;
        _expanded = expanded;
        OnToggleExpand = onToggleExpand;
        _enabled = enabled;
        DesiredWidth = width > 0 ? width : 200;
        Style = style.Equals(default(TextStyle)) ? TextStyle.Default : style;

        _semantics.Role = SemanticsRole.DropDownList;
        _semantics.Expanded = expanded;
        _semantics.Configuration.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (!_expanded)
                Activate();
        }));
        _semantics.Configuration.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (_expanded)
                Activate();
        }));
        _semantics.Configuration.Set(SemanticsProperties.Text, _text);

        var clickable = new Clickable { Enabled = enabled, OnClick = Activate };
        _clickable = clickable;
        _focusable.FocusStateChanged += _ => InvalidateDraw();

        Modifiers.AddPinned(_clickable);
        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(new AnchorKeyNode(this));
        Modifiers.AddPinned(new AnchorObserveNode(this));
        Modifiers.AddPinned(_semantics);
    }

    private readonly Clickable _clickable;

    /// <summary>当前显示文本（受控回写赋值）。</summary>
    public string Text
    {
        get => _text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_text == value)
                return;

            _text = value;
            _semantics.Configuration.Set(SemanticsProperties.Text, value);
            InvalidateMeasure();
        }
    }

    /// <summary>是否展开（受控；同步语义 Expanded 与箭头朝向）。</summary>
    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value)
                return;

            _expanded = value;
            _semantics.Expanded = value;
            InvalidateDraw();
        }
    }

    /// <summary>展开意图回调（点击/Space/Enter/↓ 与语义展开/收起动作触发）。</summary>
    public Action? OnToggleExpand { get; set; }

    /// <summary>是否可操作（禁用时不响应并灰显）。</summary>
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

    /// <summary>期望宽度（默认 200；实际宽度再由约束钳制）。</summary>
    public double DesiredWidth { get; set; }

    /// <summary>文本样式。</summary>
    public TextStyle Style { get; set; }

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnToggleExpand?.Invoke();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        _textLayout = _measurer.Measure(
            new AnnotatedString(_text),
            Style,
            double.PositiveInfinity,
            scope.LayoutDirection).Layout;
        _chevronLayout = _measurer.Measure(
            new AnnotatedString(_expanded ? "▴" : "▾"),
            Style,
            double.PositiveInfinity,
            scope.LayoutDirection).Layout;

        var contentWidth = _textLayout.Size.Width + ChevronGap + _chevronLayout.Size.Width;
        var desired = new Size(
            Math.Max(DesiredWidth, contentWidth + PaddingX * 2),
            Math.Max(32, Math.Max(_textLayout.Size.Height, _chevronLayout.Size.Height) + PaddingY * 2));
        var size = constraints.Constrain(desired);
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        scope.Fill(
            bounds,
            radius,
            _enabled ? theme.ControlFillColorInputActive : theme.ControlFillColorDisabled);
        if (_enabled && _clickable.Pressed)
            scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);
        scope.Stroke(
            bounds,
            radius,
            _enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled,
            1);
        if (_enabled && _focusable.IsFocused)
        {
            // 聚焦下边框加粗为 Accent（同 TextBox 的 TextControlBorderThemeThicknessFocused）。
            scope.Fill(
                new Rect(bounds.X + 1, bounds.Bottom - 3, Math.Max(0, bounds.Width - 2), 2),
                CornerRadius.Zero,
                theme.AccentFillColorDefault);
        }

        if (_textLayout is null || _chevronLayout is null)
            return;

        var textColor = _enabled ? theme.TextColorFor(Style) : theme.TextFillColorDisabled;
        var textOrigin = new Point(
            bounds.X + PaddingX,
            bounds.Y + (bounds.Height - _textLayout.Size.Height) / 2);
        scope.Text(_textLayout, textOrigin, textColor);

        var chevronOrigin = new Point(
            bounds.Right - PaddingX - _chevronLayout.Size.Width,
            bounds.Y + (bounds.Height - _chevronLayout.Size.Height) / 2);
        scope.Text(_chevronLayout, chevronOrigin, textColor);
    }

    /// <summary>按下态底色变化时让节点重绘（不消费事件）。</summary>
    private sealed class AnchorObserveNode(ExposedDropdownAnchorNode owner) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main)
                return;

            if (pointerEvent.Type is
                PointerEventType.Press or PointerEventType.Release or PointerEventType.Cancel)
            {
                owner.InvalidateDraw();
            }
        }
    }

    /// <summary>键盘节点：Space/Enter 切换展开；↓ 在收起时展开（展开时放行给焦点搜索移到菜单项）。</summary>
    private sealed class AnchorKeyNode(ExposedDropdownAnchorNode owner) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                !owner.Enabled)
            {
                return false;
            }

            switch (keyEvent.Key)
            {
                case Key.Space:
                case Key.Enter:
                    owner.Activate();
                    return true;
                case Key.Down when !owner.Expanded:
                    owner.Activate();
                    return true;
                default:
                    return false;
            }
        }
    }
}
