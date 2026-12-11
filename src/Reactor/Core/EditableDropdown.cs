using System;

namespace Reactor.Core;

/// <summary>
/// 可编辑下拉选择头锚点（对应 WinUI3 <c>ComboBox</c> 的可编辑形，样式按 TextControl 资源）：
/// 选择头为带边框的内嵌文本框;<see cref="Value"/> 受控、编辑经 <see cref="OnValueChange"/>
/// 回写（节点不自改文本）。尾随箭头点击或 ↓ 触发展开意图（<see cref="OnToggleExpand"/>，开闭由外部持有）；
/// Enter 交给可选 <see cref="OnDone"/>（外部据此提交首个匹配项或原文）。语义角色 DropDownList +
/// EditableText（经内嵌字段的 SetText 暴露 Value 模式），Expanded 与方向化 OnExpand/OnCollapse 同只读锚点。
/// </summary>
internal sealed class EditableDropdownAnchorNode : Node
{
    private const double PaddingX = 12;
    private const double ChevronGap = 8;

    private readonly TextFieldNode _field;
    private readonly Semantics _semantics = new();

    private string _value = "";
    private bool _expanded;
    private bool _enabled = true;

    // 箭头区拦截的跟踪状态（原 ChevronPointerNode 字段，逻辑搬回宿主、经通用指针处理器转发）。
    private bool _chevronPressed;
    private long _chevronTrackedId;
    private bool _chevronToggleFired;


    public EditableDropdownAnchorNode(
        AvaloniaTextShaper shaper,
        string value = "",
        Action<string>? onValueChange = null,
        bool expanded = false,
        Action? onToggleExpand = null,
        bool enabled = true,
        double width = 200,
        TextStyle style = default,
        MonotonicFrameClock? clock = null)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _value = value ?? string.Empty;
        _expanded = expanded;
        OnToggleExpand = onToggleExpand;
        _enabled = enabled;
        DesiredWidth = width > 0 ? width : 200;
        Style = style.Equals(default(TextStyle)) ? TextStyle.Default : style;
        OnValueChange = onValueChange;

        _field = new TextFieldNode(
            shaper, _value, ForwardValueChange, style: Style, clock: clock,
            enabled: enabled, singleLine: true)
        {
            // 边框/底色由选择头外壳统一绘制，内嵌字段不自带（防双层框）。
            ShowChrome = false,
        };
        Add(_field);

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
        _semantics.Configuration.Set(SemanticsProperties.Text, _value);
        _semantics.EditableText = _value;
        _semantics.SetText = enabled ? SetTextFromSemantics : null;

        Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = OnAnchorKey });
        Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = OnChevronPointer,
            Cancelled = OnChevronCancelled,
        });
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>内嵌文本框（测试/Demo 定位用）。</summary>
    internal TextFieldNode Field => _field;

    /// <summary>当前文本（受控回写赋值）。</summary>
    public string Value
    {
        get => _value;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_value == value)
                return;

            _value = value;
            _semantics.Configuration.Set(SemanticsProperties.Text, value);
            _semantics.EditableText = value;
            if (_field.Value != value)
                _field.Value = value;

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

    /// <summary>文本变化回调（参数为新文本；字段编辑回写经此上报，节点不自改文本）。</summary>
    public Action<string>? OnValueChange { get; set; }

    /// <summary>展开意图回调（箭头点击/↓/语义展开动作触发）。</summary>
    public Action? OnToggleExpand { get; set; }

    /// <summary>Enter 提交回调（可空；为空时 Enter 不消费）。</summary>
    public Action? OnDone { get; set; }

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
            _semantics.SetText = value ? SetTextFromSemantics : null;
            InvalidateDraw();
        }
    }

    /// <summary>期望宽度（默认 200）。</summary>
    public double DesiredWidth { get; set; }

    private TextStyle _style;

    /// <summary>文本样式（同步写入内嵌字段；修复主题切换重渲染时字段仍用旧样式的冻结问题）。</summary>
    public TextStyle Style
    {
        get => _style;
        set
        {
            if (_style == value)
                return;
            _style = value;
            _field?.Style = value;
            InvalidateMeasure();
        }
    }

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnToggleExpand?.Invoke();
    }

    internal bool Submit()
    {
        if (!_enabled || OnDone is null)
            return false;

        OnDone();
        return true;
    }

    void ForwardValueChange(string newText) => OnValueChange?.Invoke(newText);

    bool SetTextFromSemantics(string newText)
    {
        if (!_enabled)
            return false;

        OnValueChange?.Invoke(newText);
        return true;
    }

    private const double ChevronWidth = 12;

    /// <summary>箭头区横坐标起点（相对本节点空间左边缘；模板字形盒距右 14、宽 12）。</summary>
    double ChevronLeft(double spaceWidth, double spaceLeft) =>
        spaceLeft + spaceWidth - 14 - ChevronWidth;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var chevronWidth = ChevronWidth;
        var innerMaxWidth = double.IsInfinity(constraints.MaxWidth)
            ? double.PositiveInfinity
            : Math.Max(0, DesiredWidth - PaddingX - chevronWidth - ChevronGap);

        // 字段自带左右内边距合计 16（10+6）：给它外加 PaddingX 的竖边距对齐选择头边框，
        // 字段测量时用期望内宽减去自身内边距后的可用宽，避免文本推挤箭头。
        var fieldPlaceable = scope.Measure(
            _field,
            Constraints.Loose(innerMaxWidth + 16, constraints.MaxHeight));

        var desiredWidth = Math.Max(
            DesiredWidth,
            PaddingX + fieldPlaceable.Width + ChevronGap + chevronWidth + PaddingX);
        var size = constraints.Constrain(new Size(
            desiredWidth,
            fieldPlaceable.MeasuredSize.Height));
        return scope.Layout(size.Width, size.Height, s =>
        {
            // 排列驱动：槽宽于期望时字段同步伸展（增量按最终-期望差额），纵位置按最终高居中。
            var fieldY = (s.ParentHeight - fieldPlaceable.MeasuredSize.Height) / 2;
            var fieldWidth = Math.Max(0, fieldPlaceable.Width + (s.ParentWidth - size.Width));
            s.Arrange(fieldPlaceable, PaddingX, fieldY, new Size(fieldWidth, fieldPlaceable.MeasuredSize.Height));
        });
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
        scope.Stroke(
            bounds,
            radius,
            _enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled,
            1);
        if (_enabled && _field.IsFocused)
        {
            // 聚焦下边框加粗为 Accent（同 TextBox 的 TextControlBorderThemeThicknessFocused）。
            scope.Fill(
                new Rect(bounds.X + 1, bounds.Bottom - 3, Math.Max(0, bounds.Width - 2), 2),
                CornerRadius.Zero,
                theme.AccentFillColorDefault);
        }

        var textColor = _enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled;
        scope.FillGlyph(
            _expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
            new Point(bounds.Right - 14 - ChevronWidth / 2, bounds.Y + bounds.Height / 2),
            textColor);
    }

    /// <summary>箭头区拦截（通用指针处理器转发至此）：Initial 趟按下即消费，避免内嵌字段抢去点击；抬起触发展开意图。</summary>
    internal void OnChevronPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!_enabled || pass != PointerEventPass.Initial || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        var chevronLeft = ChevronLeft(size.Width, 0);
        var inChevron = change.Position.X >= chevronLeft;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                if (!inChevron || change.IsConsumed)
                    break;

                _chevronPressed = true;
                _chevronToggleFired = false;
                _chevronTrackedId = change.Id;
                change.Consume();
                break;

            case PointerEventType.Release:
                if (!_chevronPressed || change.Id != _chevronTrackedId || _chevronToggleFired)
                    break;

                _chevronToggleFired = true;
                // 仅当释放点仍在箭头区（左界..右界）内才触发：界外释放不展开。
                if (change.Position.X >= chevronLeft && change.Position.X <= size.Width)
                    Activate();

                break;

            case PointerEventType.Cancel:
                _chevronPressed = false;
                break;
        }
    }

    internal void OnChevronCancelled() => _chevronPressed = false;

    /// <summary>
    /// 键盘处理（Initial 趟，先于字段的编辑键处理）：
    /// ↓ 收起时展开；Enter 转发提交（未设 OnDone 则不消费，放行字段默认行为）。
    /// </summary>
    internal bool OnAnchorKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (!_enabled ||
            keyEvent.Type != KeyEventType.KeyDown ||
            pass != KeyEventPass.Initial)
        {
            return false;
        }

        switch (keyEvent.Key)
        {
            case Key.Down when !_expanded:
                Activate();
                return true;
            case Key.Enter:
                return Submit();
            default:
                return false;
        }
    }

}
