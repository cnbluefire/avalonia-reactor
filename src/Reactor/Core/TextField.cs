using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace Reactor.Core;

/// <summary>
/// 文本输入节点（对应 WinUI3 <c>TextBox</c> 的受控模型，样式按 WinUI 资源）：
/// 内边距 10,5,6,6（`TextControlThemePadding`）、最小高 32（`TextControlThemeMinHeight`）、
/// 圆角 4，底色 ControlFillColorInputActive、边框 1px ControlStrokeColorDefault，
/// 聚焦时底部 2px Accent 下边（`TextControlBorderThemeThicknessFocused` 1,1,1,2 的近似）；
/// 文本由外部持有（<see cref="Value"/> + <see cref="OnValueChange"/> 回写），节点内握光标与选区——
/// 指针点选/拖选、键盘输入与删除/方向/Home/End/Ctrl+A（Shift 扩展选区）、焦点闪烁光标、占位符、禁用态。
/// 内嵌于其它选择头（EditableDropdown/NumericUpDown）的字段经 <see cref="ShowChrome"/> 关掉自带边框底色，
/// 由外层统一绘制，避免双层框。
/// </summary>
internal sealed class TextFieldNode : Node
{
    private const double PadLeft = 10;
    private const double PadTop = 5;
    private const double PadRight = 6;
    private const double PadBottom = 6;
    private const double MinHeight = 32;
    // 光标硬闪烁周期（毫秒）：亮 530ms / 灭 530ms，由子节点视觉的组合关键帧在服务端循环（无 UI 线程帧循环）。
    private const double BlinkPeriodMs = 1060;

    private readonly TextMeasurer _measurer;
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();

    /// <summary>剪贴板供给（工厂组装后按宿主接线；为空则剪贴板快捷键为无操作）。</summary>
    internal Func<IClipboard?>? ClipboardProvider { get; set; }

    private string _value = string.Empty;
    private string? _placeholder;
    private TextStyle _style;
    private bool _enabled = true;

    private int _caret;
    private int _anchor;

    // 待定光标：编辑回调先行时光标目标先记此处，由 Value 回写（可能是异步的）落位并钳制，
    // 避免父级尚未回写时光标超过当前布局文本长度（绘制期查询会越界抛错）。
    private int? _pendingCaret;
    private bool _singleLine = true;
    private bool _password;
    private float _scrollOffsetY;
    private float _scrollOffsetX;
    private double _shapeMaxWidth = double.NaN;
    private LayoutDirection _layoutDirection = LayoutDirection.Ltr;
    private string? _preeditText;
    private int _preeditCursor;
    private bool _focused;

    // 光标子节点（独立视觉）：闪烁由组合动画驱动不透明度，宿主绘制不再逐帧失效重绘文本；
    // 钉住的视觉属性默认透明度 0（未聚焦时绑定器每趟同步基础值即隐藏，组合动画运行时才接管显示值）。
    private readonly ContainerNode _caretNode;
    private readonly CompositionRef _caretRef;
    private readonly VisualProperties _caretProps = new() { Opacity = 0 };
    private CompositionVisual? _caretBlinkVisual;

    // 指针拖选跟踪状态（原 TextFieldPointerNode 的字段，逻辑搬回宿主、经通用指针处理器转发）。
    private bool _dragging;
    private long _trackedId;
    private long _lastPressTimestamp;
    private Point _lastPressPosition;
    private int _clickChain;

    private ITextLayout? _layout;
    private ITextLayoutQuery? _query;
    private string _layoutText = string.Empty;

    public TextFieldNode(
        AvaloniaTextShaper shaper,
        string value = "",
        Action<string>? onValueChange = null,
        string? placeholder = null,
        TextStyle style = default,
        MonotonicFrameClock? clock = null,
        bool enabled = true,
        bool singleLine = true,
        bool password = false,
        Action? onDone = null)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _measurer = new TextMeasurer(shaper);
        _ = clock; // 闪烁改组合动画后不再需要宿主时钟；参数保留兼容既有接线。
        _style = style.Equals(default(TextStyle)) ? TextStyle.Default : style;
        _value = value ?? string.Empty;
        _placeholder = placeholder;
        _enabled = enabled;
        _singleLine = singleLine;
        _password = password;
        OnDone = onDone;
        OnValueChange = onValueChange;

        _semantics.Role = SemanticsRole.TextField;
        UpdateSemanticsText();
        _semantics.SetText = enabled ? SetTextFromSemantics : null;
        _focusable.FocusStateChanged += OnFocusStateChanged;

        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = OnPointer,
            Cancelled = OnPointerCancelled,
        });
        Modifiers.AddPinned(new KeyHandlerModifierNode
        {
            Handler = (keyEvent, pass) => pass == KeyEventPass.Main && OnKey(keyEvent),
        });
        Modifiers.AddPinned(_semantics);

        // 光标子节点：独立视觉承载闪烁（组合关键帧驱动不透明度），量测/摆放由本节点在 MeasureCore 里完成。
        _caretRef = new CompositionRef(OnCaretRefChanged);
        _caretNode = new ContainerNode(new BoxLayout());
        _caretNode.Modifiers.AddPinned(_caretProps);
        _caretNode.Modifiers.Add(new CompositionRefModifierNode(_caretRef));
        _caretNode.Modifiers.Add(new CustomDrawModifierNode
        {
            Holder = this,
            DrawAction = DrawCaret,
        });
        Add(_caretNode);
    }

    /// <summary>受控文本：外部赋值（回写）时钳光标/选区到新长度并失效测量；待定光标在此落位。</summary>
    public string Value
    {
        get => _value;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _value = value;
            ClampSelection();
            if (_pendingCaret is { } pending)
            {
                _caret = _anchor = Math.Clamp(pending, 0, value.Length);
                _pendingCaret = null;
            }

            UpdateSemanticsText();
            InvalidateMeasure();
        }
    }

    /// <summary>空文本时显示的占位符。</summary>
    public string? Placeholder
    {
        get => _placeholder;
        set
        {
            if (_placeholder == value)
                return;

            _placeholder = value;
            InvalidateMeasure();
        }
    }

    /// <summary>文本样式。</summary>
    public TextStyle Style
    {
        get => _style;
        set
        {
            if (_style == value)
                return;

            _style = value;
            InvalidateMeasure();
        }
    }

    /// <summary>是否可编辑（禁用时不响应指针/键盘、文本灰显）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _semantics.SetText = value ? SetTextFromSemantics : null;
            if (!value)
                StopBlink();

            InvalidateDraw();
        }
    }

    /// <summary>文本变化回调（受控回写：调用方据此更新 Value，节点不自改文本）。</summary>
    public Action<string>? OnValueChange { get; set; }

    /// <summary>单行时按 Enter 的回调（对应 Compose KeyboardActions.onDone）；为空时 Enter 不消费。</summary>
    public Action? OnDone { get; set; }

    /// <summary>是否单行（默认是；多行时 Enter 插入换行、按宽换行并内部纵滚保证光标可见）。</summary>
    public bool SingleLine
    {
        get => _singleLine;
        set
        {
            if (_singleLine == value)
                return;

            _singleLine = value;
            _scrollOffsetY = 0;
            _scrollOffsetX = 0;
            InvalidateMeasure();
        }
    }

    /// <summary>
    /// 密码模式（默认关）：显示掩码为 •（换行符保留），复制/剪切被禁用，语义只暴露掩码；
    /// 光标/选区偏移与真实文本同源（掩码按 UTF-16 单元一一对应，代理对字符显示为两个掩码）。
    /// </summary>
    public bool Password
    {
        get => _password;
        set
        {
            if (_password == value)
                return;

            _password = value;
            UpdateSemanticsText();
            InvalidateMeasure();
        }
    }

    private bool _showChrome = true;

    /// <summary>是否绘制 WinUI TextBox 边框/底色（独立使用时为 true；内嵌选择头时由宿主关掉）。</summary>
    internal bool ShowChrome
    {
        get => _showChrome;
        set
        {
            if (_showChrome == value)
                return;
            _showChrome = value;
            InvalidateDraw();
        }
    }

    string MaskedText(string real) =>
        _password ? new string(real.Select(ch => ch == '\n' ? '\n' : '•').ToArray()) : real;

    void UpdateSemanticsText()
    {
        var shown = MaskedText(_value);
        _semantics.Configuration.Set(SemanticsProperties.Text, shown);
        _semantics.EditableText = shown;
    }

    /// <summary>光标偏移（UTF-16 代码单元）。</summary>
    public int CaretOffset => _caret;

    /// <summary>选区起（≤ 光标则为锚点侧起点）。</summary>
    public int SelectionStart => Math.Min(_anchor, _caret);

    /// <summary>选区止（不含）。</summary>
    public int SelectionEnd => Math.Max(_anchor, _caret);

    /// <summary>本节点焦点（供测试/Demo 读取闪烁与键盘就绪状态）。</summary>
    internal bool IsFocused => _focused;

    /// <summary>当前是否处于 IME 组字中。</summary>
    public bool IsComposing => _preeditText is not null;

    /// <summary>有效光标（组字时落在组字串内；始终钳制在最近一次布局文本长度内）。</summary>
    internal int EffectiveCaret
    {
        get
        {
            var effective = _preeditText is not null ? SelectionStart + _preeditCursor : _caret;
            return Math.Clamp(effective, 0, _layoutText.Length);
        }
    }

    /// <summary>给 IME 的周围文本（密码模式返回掩码串，长度与真实值一致）。</summary>
    internal string SurroundingTextForIme => MaskedText(_value);

    /// <summary>设置/清除组字文本（平台 IME 客户端调用；空串视同清除）。</summary>
    internal void SetPreeditText(string? text, int? cursorPos)
    {
        _preeditText = string.IsNullOrEmpty(text) ? null : text;
        _preeditCursor = _preeditText is null
            ? 0
            : Math.Clamp(cursorPos ?? _preeditText.Length, 0, _preeditText.Length);
        InvalidateMeasure();
    }

    /// <summary>IME 设置选区（只动选区不改文本）。</summary>
    internal void SetSelectionFromIme(int start, int end)
    {
        _anchor = Math.Clamp(start, 0, _value.Length);
        _caret = Math.Clamp(end, 0, _value.Length);
        ResetBlink();
    }

    /// <summary>有效光标在根坐标系的矩形（供 IME 客户端定位候选窗）。</summary>
    internal Rect GetCaretRectInRoot()
    {
        if (_query is null)
            return Rect.Empty;

        var rect = _query.GetCursorRect(EffectiveCaret);
        return new Rect(
            Position.X + PadLeft - (_singleLine ? _scrollOffsetX : 0) + rect.X,
            Position.Y + PadTop + rect.Y - (_singleLine ? 0 : _scrollOffsetY),
            Math.Max(1.5, rect.Width),
            rect.Height);
    }

    /// <summary>聚焦到文本尾（无选区）并令光标可见——常用于打开对话框自动聚焦。</summary>
    public void FocusAndPlaceCaretAtEnd()
    {
        _focusable.RequestFocus();
        _anchor = _caret = _value.Length;
        ResetBlink();
    }

    /// <summary>语义 SetText 入口：经受控回调写值，光标落到新文本末尾（与 Compose 语义设值一致）。</summary>
    bool SetTextFromSemantics(string newText)
    {
        if (!_enabled)
            return false;

        _preeditText = null;
        _pendingCaret = newText.Length;
        OnValueChange?.Invoke(newText);
        ResetBlink();
        return true;
    }

    void ClampSelection()
    {
        _caret = Math.Clamp(_caret, 0, _value.Length);
        _anchor = Math.Clamp(_anchor, 0, _value.Length);
    }

    void OnFocusStateChanged(FocusState state)
    {
        var focused = state is FocusState.Active or FocusState.Captured;
        if (focused == _focused)
            return;

        _focused = focused;
        if (!focused)
            _preeditText = null;

        if (focused)
            StartBlink();
        else
            StopBlink();

        InvalidateDraw();
    }

    void StartBlink()
    {
        StopCaretBlink();
        if (!_focused || !_enabled)
            return;

        // 未绑定到视觉时由挂载回调在绑定时启动（见 OnCaretRefChanged）。
        // 聚焦瞬间标脏光标内容：此前未聚焦时门控记录为空内容，须重录为实体矩形才可见。
        _caretNode.InvalidateDraw();
        if (_caretRef.BoundVisual is { } visual)
            StartCaretBlink(visual);
    }

    void StopBlink()
    {
        _caretProps.Opacity = 0;
        _caretNode.InvalidateDraw();
        StopCaretBlink();
        if (_caretRef.BoundVisual is { } visual)
            visual.Opacity = 0;
    }

    void StopCaretBlink()
    {
        if (_caretBlinkVisual is { } visual)
            visual.StopAnimation("Opacity");

        _caretBlinkVisual = null;
    }

    /// <summary>在光标视觉上启动硬闪烁组合动画（亮 530ms / 灭 530ms 服务端循环，幂等；显式关键帧不依赖隐式起点）。</summary>
    void StartCaretBlink(CompositionVisual visual)
    {
        if (ReferenceEquals(_caretBlinkVisual, visual))
            return;

        _caretBlinkVisual = visual;
        _caretProps.Opacity = 1;
        visual.Opacity = 1;
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(BlinkPeriodMs);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        animation.IterationCount = 1;
        animation.Direction = PlaybackDirection.Normal;
        var linear = new LinearEasing();
        animation.InsertKeyFrame(0f, 1f, linear);
        animation.InsertKeyFrame(0.499f, 1f, linear);
        animation.InsertKeyFrame(0.501f, 0f, linear);
        animation.InsertKeyFrame(0.999f, 0f, linear);
        animation.InsertKeyFrame(1f, 1f, linear);
        visual.StartAnimation("Opacity", animation);
    }

    void OnCaretRefChanged(CompositionRefChange change)
    {
        switch (change.Type)
        {
            case CompositionRefUpdateType.Mounted:
                if (_focused && _enabled && change.NewVisual is { } visual)
                    StartCaretBlink(visual);
                break;
            case CompositionRefUpdateType.Unmounted:
                _caretBlinkVisual = null;
                break;
        }
    }

    /// <summary>交互后恢复光标可见相位并重置闪烁节拍（重启组合动画相位）、使量测失效（光标子节点位置在摆放时按当前光标重算）与文本重绘。</summary>
    internal void ResetBlink()
    {
        if (_focused)
            StartBlink();

        InvalidateMeasure();
        InvalidateDraw();
    }

    /// <summary>光标子节点绘制（恒 1.5×行高矩形，颜色按文本色；明暗由组合动画不透明度控制；未聚焦/禁用不画）。</summary>
    void DrawCaret(DrawScope scope)
    {
        if (!_focused || !_enabled)
            return;

        scope.Fill(scope.SpaceBounds, CornerRadius.Zero, ThemeAmbient.Current.TextColorFor(_style));
    }

    string DisplayText() => _preeditText is not null
        ? MaskedText(_value[..SelectionStart] + _preeditText + _value[SelectionEnd..])
        : _value.Length > 0 ? MaskedText(_value) : (_placeholder ?? string.Empty);

    /// <summary>按给定排版宽重排版（量测与排列重排共用；Measurer 自带缓存）。</summary>
    TextLayoutResult Reshape(double shapeMaxWidth)
    {
        var displayText = DisplayText();
        var result = _measurer.Measure(new AnnotatedString(displayText), _style, shapeMaxWidth, _layoutDirection);
        _layout = result.Layout;
        _layoutText = displayText;
        _shapeMaxWidth = shapeMaxWidth;
        _query = _layout as ITextLayoutQuery
            ?? new FallbackMonoQuery(displayText, _layout.Size, _style.FontSize);
        return result;
    }

    /// <summary>按当前视口内尺寸修正滚动偏移（多行纵滚保证光标行可见；单行横滚保证光标可见）。</summary>
    void AdjustScroll(double viewportInnerWidth, double viewportInnerHeight)
    {
        if (_layout is null || _query is null)
            return;

        var caretRect = _query.GetCursorRect(Math.Clamp(EffectiveCaret, 0, _layoutText.Length));
        if (!_singleLine)
        {
            _scrollOffsetX = 0;
            var viewportHeight = Math.Max(0, viewportInnerHeight);
            if (caretRect.Y < _scrollOffsetY)
                _scrollOffsetY = (float)caretRect.Y;
            else if (caretRect.Bottom > _scrollOffsetY + viewportHeight)
                _scrollOffsetY = (float)(caretRect.Bottom - viewportHeight);

            var maxScroll = Math.Max(0d, _layout.Size.Height - viewportHeight);
            _scrollOffsetY = Math.Clamp(_scrollOffsetY, 0f, (float)maxScroll);
        }
        else
        {
            _scrollOffsetY = 0;
            if (viewportInnerWidth > 0 && !double.IsInfinity(viewportInnerWidth))
            {
                if (caretRect.X < _scrollOffsetX)
                    _scrollOffsetX = (float)caretRect.X;
                else if (caretRect.Right > _scrollOffsetX + viewportInnerWidth)
                    _scrollOffsetX = (float)(caretRect.Right - viewportInnerWidth);

                var maxScrollX = Math.Max(0d, _layout.Size.Width - viewportInnerWidth);
                _scrollOffsetX = Math.Clamp(_scrollOffsetX, 0f, (float)maxScrollX);
            }
            else
            {
                _scrollOffsetX = 0;
            }
        }
    }

    /// <summary>
    /// 排列重排（WinUI 契约）：多行模式槽内宽变化时按槽宽重排版并重算纵滚；
    /// 单行排版宽恒无穷、只按槽宽修正横滚（保证光标可见）。须在基类排列闭包执行前完成，
    /// 使光标摆放闭包读到新布局与新偏移。
    /// </summary>
    public override void ArrangeAt(double x, double y, Size arrangedSize)
    {
        if (_layout is not null)
        {
            var innerWidth = arrangedSize.Width - PadLeft - PadRight;
            if (!_singleLine && innerWidth > 0 && !double.IsInfinity(innerWidth) && !innerWidth.Equals(_shapeMaxWidth))
                Reshape(innerWidth);

            AdjustScroll(
                Math.Max(0, innerWidth),
                Math.Max(0, arrangedSize.Height - PadTop - PadBottom));
        }

        base.ArrangeAt(x, y, arrangedSize);
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        _layoutDirection = scope.LayoutDirection;
        var shapeMaxWidth = _singleLine
            ? double.PositiveInfinity
            : double.IsInfinity(constraints.MaxWidth)
                ? double.PositiveInfinity
                : Math.Max(0, constraints.MaxWidth - PadLeft - PadRight);
        var result = Reshape(shapeMaxWidth);

        var size = constraints.Constrain(new Size(
            _layout!.Size.Width + PadLeft + PadRight,
            Math.Max(MinHeight, _layout.Size.Height + PadTop + PadBottom)));

        AdjustScroll(
            Math.Max(0, size.Width - PadLeft - PadRight),
            Math.Max(0, size.Height - PadTop - PadBottom));

        var caretRect = _query!.GetCursorRect(Math.Clamp(EffectiveCaret, 0, _layoutText.Length));

        // 光标子节点按查询矩形量测并摆放（闪烁由其组合动画驱动，宿主绘制不再画光标）。
        var caretPlaceable = scope.Measure(
            _caretNode, Constraints.Tight(1.5, Math.Max(1, caretRect.Height)));

        return scope.Layout(
            size.Width,
            size.Height,
            place =>
            {
                // 摆放闭包执行时重读当前光标矩形（量测缓存命中复用旧布局结果时光标位置仍须最新；
                // 高度沿量测时尺寸，光标跨不同行高移动由文本变化时的重量测刷新）。
                var current = _query!.GetCursorRect(Math.Clamp(EffectiveCaret, 0, _layoutText.Length));
                place.Arrange(
                    caretPlaceable,
                    PadLeft - (_singleLine ? _scrollOffsetX : 0) + current.X,
                    PadTop - (_singleLine ? 0 : _scrollOffsetY) + current.Y,
                    caretPlaceable.MeasuredSize);
            },
            new Dictionary<AlignmentLine, double> { [TextNode.Baseline] = PadTop + result.FirstBaseline });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        if (_layout is null || _query is null)
            return;

        if (_showChrome)
        {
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
            if (_focused && _enabled)
            {
                // 聚焦下边框加粗为 Accent（`TextControlBorderThemeThicknessFocused` 底边 2px 的近似）。
                scope.Fill(
                    new Rect(bounds.X + 1, bounds.Bottom - 3, Math.Max(0, bounds.Width - 2), 2),
                    CornerRadius.Zero,
                    theme.AccentFillColorDefault);
            }
        }

        var origin = new Point(
            scope.SpaceOrigin.X + PadLeft - (_singleLine ? _scrollOffsetX : 0),
            scope.SpaceOrigin.Y + PadTop - (_singleLine ? 0 : _scrollOffsetY));
        var showingPlaceholder = _value.Length == 0 && _layoutText.Length > 0;
        var lineHeight = _query.GetLineBottom(0) - _query.GetLineTop(0);
        var selectionColor = theme.AccentFillColorDefault.WithAlpha(0x66);

        // 选区高亮（仅真实文本；组字时改画下划线）；有范围查询时按段绘制（多行正确），否则单行近似矩形。
        if (!showingPlaceholder && SelectionStart < SelectionEnd && _preeditText is null)
        {
            if (_layout is ITextLayoutRangeQuery rangeQuery)
            {
                foreach (var rect in rangeQuery.FillBoundingBoxes(new TextRange(SelectionStart, SelectionEnd)))
                {
                    scope.Fill(
                        new Rect(origin.X + rect.X, origin.Y + rect.Y, rect.Width, rect.Height),
                        CornerRadius.Zero,
                        selectionColor);
                }
            }
            else
            {
                var x1 = _query.GetHorizontalPosition(SelectionStart);
                var x2 = _query.GetHorizontalPosition(SelectionEnd);
                scope.Fill(
                    new Rect(origin.X + x1, origin.Y, x2 - x1, lineHeight),
                    CornerRadius.Zero,
                    selectionColor);
            }
        }

        var textBrush = !_enabled || showingPlaceholder
            ? Brush.Solid(!_enabled ? theme.TextFillColorDisabled : theme.TextFillColorTertiary)
            : theme.TextBrushFor(_style);
        scope.Text(_layout, origin, textBrush);

        // 组字下划线：选区起点到组字末尾的单行线段（多行组字按查询行定位）。
        if (_preeditText is not null && _preeditText.Length > 0)
        {
            var line = _query.GetLineForOffset(SelectionStart);
            var x1 = _query.GetHorizontalPosition(SelectionStart);
            var x2 = _query.GetHorizontalPosition(SelectionStart + _preeditText.Length);
            var y = origin.Y + _query.GetLineBottom(line) - 2;
            scope.Stroke(
                new Rect(origin.X + x1, y, Math.Max(1, x2 - x1), 1),
                CornerRadius.Zero,
                theme.TextColorFor(_style),
                1);
        }

        // 光标由子节点绘制（组合闪烁），本宿主绘制不再画光标。
    }

    private const long DoubleClickTimeNanos = 500_000_000L;
    private const double DoubleClickDistancePx = 16;

    /// <summary>指针点选/拖选（含双击/三击点击链识别；通用指针处理器转发至此）。</summary>
    internal void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                if (!_enabled)
                    return;

                var chained = change.TimestampNanos > 0 &&
                    _lastPressTimestamp > 0 &&
                    change.TimestampNanos - _lastPressTimestamp <= DoubleClickTimeNanos &&
                    Math.Abs(change.Position.X - _lastPressPosition.X) <= DoubleClickDistancePx &&
                    Math.Abs(change.Position.Y - _lastPressPosition.Y) <= DoubleClickDistancePx;
                _clickChain = chained ? Math.Min(_clickChain + 1, 3) : 1;
                _lastPressTimestamp = change.TimestampNanos;
                _lastPressPosition = change.Position;
                OnPointerPress(change.Position, _clickChain >= 2, _clickChain >= 3);
                _dragging = true;
                _trackedId = change.Id;
                change.Consume();
                break;

            case PointerEventType.Move:
                if (_dragging && change.Id == _trackedId)
                {
                    OnPointerDrag(change.Position);
                    change.Consume();
                }

                break;

            case PointerEventType.Release:
            case PointerEventType.Cancel:
                _dragging = false;
                break;
        }
    }

    internal void OnPointerCancelled() => _dragging = false;

    /// <summary>指针按下：聚焦并按点击链定选区（单击定光标、双击选词、三击选行段）。</summary>
    internal void OnPointerPress(Point localPosition, bool doubleClick = false, bool tripleClick = false)
    {
        if (!_enabled)
            return;

        _preeditText = null;
        _focusable.RequestFocus();
        var offset = OffsetForPosition(localPosition);
        if (tripleClick)
        {
            SelectParagraph(offset);
        }
        else if (doubleClick)
        {
            SelectWord(offset);
        }
        else
        {
            _anchor = _caret = offset;
        }

        ResetBlink();
    }

    void SelectWord(int offset)
    {
        TextRange range;
        if (_layout is ITextLayoutRangeQuery rangeQuery)
            range = rangeQuery.GetWordBoundary(offset).Normalized;
        else
            range = FallbackWordRange(_value, offset);

        _anchor = Math.Clamp(range.Start, 0, _value.Length);
        _caret = Math.Clamp(range.End, 0, _value.Length);
    }

    /// <summary>回退选词（后端无范围查询时）：单词字符成段、空白成段、其余单字。</summary>
    static TextRange FallbackWordRange(string text, int offset)
    {
        if (text.Length == 0)
            return new TextRange(0, 0);

        offset = Math.Clamp(offset, 0, text.Length - 1);
        var c = text[offset];
        int Kind(char ch) => char.IsWhiteSpace(ch) ? 0 : char.IsLetterOrDigit(ch) || ch == '_' ? 1 : 2;
        var kind = Kind(c);
        if (kind == 2)
            return new TextRange(offset, offset + 1);

        var start = offset;
        while (start > 0 && Kind(text[start - 1]) == kind)
            start--;

        var end = offset + 1;
        while (end < text.Length && Kind(text[end]) == kind)
            end++;

        return new TextRange(start, end);
    }

    void SelectParagraph(int offset)
    {
        if (_query is not null)
        {
            var line = _query.GetLineForOffset(offset);
            _anchor = _query.GetLineStart(line);
            _caret = _query.GetLineEnd(line);
            return;
        }

        var start = offset <= 0 ? 0 : _value.LastIndexOf('\n', Math.Min(offset, _value.Length - 1)) + 1;
        var newline = _value.IndexOf('\n', start);
        _anchor = start;
        _caret = newline >= 0 ? newline + 1 : _value.Length;
    }

    internal void OnPointerDrag(Point localPosition)
    {
        if (!_enabled)
            return;

        _caret = OffsetForPosition(localPosition);
        InvalidateDraw();
    }

    int OffsetForPosition(Point localPosition)
    {
        if (_query is null)
            return _caret;

        return Math.Clamp(
            _query.GetOffsetForPosition(new Point(
                localPosition.X - PadLeft + (_singleLine ? _scrollOffsetX : 0),
                localPosition.Y - PadTop + (_singleLine ? 0 : _scrollOffsetY))),
            0, _value.Length);
    }

    /// <summary>键盘编辑入口（返回是否消费）。文本经 OnValueChange 回写、节点不自改 _value。</summary>
    internal bool OnKey(KeyEvent keyEvent)
    {
        if (!_enabled || keyEvent.Type != KeyEventType.KeyDown)
            return false;

        // Ctrl+A 全选（字母键符号识别，Text 此时不走文本通道）。
        if (keyEvent.IsCtrlPressed &&
            string.Equals(keyEvent.Symbol, "a", StringComparison.OrdinalIgnoreCase))
        {
            _anchor = 0;
            _caret = _value.Length;
            ResetBlink();
            return true;
        }

        // Ctrl+C/X/V 剪贴板（符号单字符识别；无提供者时仍消费、无操作）。
        if (keyEvent.IsCtrlPressed && keyEvent.Symbol is { Length: 1 } symbol)
        {
            switch (char.ToLowerInvariant(symbol[0]))
            {
                case 'c':
                    CopySelection();
                    return true;
                case 'x':
                    CutSelection();
                    return true;
                case 'v':
                    _ = PasteAsync();
                    return true;
            }
        }

        var shift = keyEvent.IsShiftPressed;
        switch (keyEvent.Key)
        {
            case Key.Backspace:
                return DeleteBackward();
            case Key.Delete:
                return DeleteForward();
            case Key.Left:
                MoveCaret(shift, -1);
                return true;
            case Key.Right:
                MoveCaret(shift, 1);
                return true;
            case Key.Home:
                if (_singleLine)
                {
                    SetCaret(0, shift);
                }
                else
                {
                    var line = _query?.GetLineForOffset(_caret) ?? 0;
                    SetCaret(_query?.GetLineStart(line) ?? 0, shift);
                }

                return true;
            case Key.End:
                if (_singleLine)
                {
                    SetCaret(_value.Length, shift);
                }
                else
                {
                    var line = _query?.GetLineForOffset(_caret) ?? 0;
                    SetCaret(_query?.GetLineEnd(line, visibleEnd: true) ?? _value.Length, shift);
                }

                return true;
            case Key.Up:
                return !_singleLine && MoveVertical(-1, shift);
            case Key.Down:
                return !_singleLine && MoveVertical(1, shift);
            case Key.Enter:
                if (_singleLine)
                {
                    if (OnDone is null)
                        return false;

                    OnDone();
                    ResetBlink();
                    return true;
                }

                InsertText("\n");
                return true;
            default:
                if (!string.IsNullOrEmpty(keyEvent.Text) &&
                    !keyEvent.IsCtrlPressed && !keyEvent.IsAltPressed && !keyEvent.IsMetaPressed &&
                    keyEvent.Text!.All(ch => !char.IsControl(ch)))
                {
                    InsertText(keyEvent.Text!);
                    return true;
                }

                return false;
        }
    }

    void SetCaret(int offset, bool extend)
    {
        _caret = Math.Clamp(offset, 0, _value.Length);
        if (!extend)
            _anchor = _caret;

        if (!_singleLine)
            InvalidateMeasure();

        ResetBlink();
    }

    /// <summary>多行上/下移动：保持当前列 x 落到相邻行（无查询时返回 false 不消费）。</summary>
    bool MoveVertical(int direction, bool extend)
    {
        if (_query is null)
            return false;

        var line = _query.GetLineForOffset(_caret);
        var targetLine = Math.Clamp(line + direction, 0, Math.Max(0, _query.LineCount - 1));
        if (targetLine == line)
        {
            // 已在首/末行：移到行首/行尾（Compose 文本框惯例）。
            SetCaret(direction < 0 ? _query.GetLineStart(line) : _query.GetLineEnd(line, visibleEnd: true), extend);
            return true;
        }

        var x = _query.GetHorizontalPosition(_caret);
        var y = (_query.GetLineTop(targetLine) + _query.GetLineBottom(targetLine)) / 2;
        SetCaret(_query.GetOffsetForPosition(new Point(x, y)), extend);
        return true;
    }

    void MoveCaret(bool extend, int direction)
    {
        if (!extend && SelectionStart < SelectionEnd)
        {
            // 有选区且未按 Shift：收拢到选区两端（Compose 惯例）。
            SetCaret(direction < 0 ? SelectionStart : SelectionEnd, extend: false);
            return;
        }

        SetCaret(direction < 0 ? PrevGrapheme(_caret) : NextGrapheme(_caret), extend);
    }

    int PrevGrapheme(int offset)
    {
        if (offset <= 0)
            return 0;

        var result = offset - 1;
        if (char.IsLowSurrogate(_value[result]) && result > 0 &&
            char.IsHighSurrogate(_value[result - 1]))
        {
            result--;
        }

        return result;
    }

    int NextGrapheme(int offset)
    {
        if (offset >= _value.Length)
            return _value.Length;

        var result = offset + 1;
        if (result < _value.Length &&
            char.IsHighSurrogate(_value[offset]) &&
            char.IsLowSurrogate(_value[result]))
        {
            result++;
        }

        return result;
    }

    void InsertText(string text)
    {
        _preeditText = null;
        var start = SelectionStart;
        var newValue = _value[..start] + text + _value[SelectionEnd..];
        _pendingCaret = start + text.Length;
        OnValueChange?.Invoke(newValue);
        ResetBlink();
    }

    bool DeleteBackward()
    {
        if (SelectionStart < SelectionEnd)
        {
            DeleteRange(SelectionStart, SelectionEnd);
            return true;
        }

        if (_caret == 0)
            return false;

        var start = PrevGrapheme(_caret);
        DeleteRange(start, _caret);
        return true;
    }

    bool DeleteForward()
    {
        if (SelectionStart < SelectionEnd)
        {
            DeleteRange(SelectionStart, SelectionEnd);
            return true;
        }

        if (_caret >= _value.Length)
            return false;

        DeleteRange(_caret, NextGrapheme(_caret));
        return true;
    }

    void DeleteRange(int start, int end)
    {
        _preeditText = null;
        var newValue = _value[..start] + _value[end..];
        _caret = _anchor = start;
        OnValueChange?.Invoke(newValue);
        ResetBlink();
    }

    internal void CopySelection()
    {
        if (_password || SelectionStart >= SelectionEnd)
            return;

        var clipboard = ClipboardProvider?.Invoke();
        if (clipboard is null)
            return;

        _ = WriteClipboardAsync(clipboard, _value[SelectionStart..SelectionEnd]);
    }

    internal void CutSelection()
    {
        if (_password || SelectionStart >= SelectionEnd)
            return;

        CopySelection();
        DeleteRange(SelectionStart, SelectionEnd);
    }

    internal async Task PasteAsync()
    {
        var clipboard = ClipboardProvider?.Invoke();
        if (clipboard is null)
            return;

        string? text;
        try
        {
            text = await clipboard.GetTextAsync();
        }
        catch (Exception)
        {
            return;
        }

        if (string.IsNullOrEmpty(text) || !_enabled)
            return;

        InsertText(text);
    }

    static async Task WriteClipboardAsync(IClipboard clipboard, string text)
    {
        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch (Exception)
        {
            // 剪贴板写入失败不影响编辑（与平台吞吐一致）。
        }
    }

    /// <summary>单行等宽回退查询：后端布局未实现 ITextLayoutQuery 时按字符均宽估算（测试替身与极简后端用）。</summary>
    private sealed class FallbackMonoQuery : ITextLayoutQuery
    {
        private readonly string _text;
        private readonly Size _size;
        private readonly double _charWidth;

        internal FallbackMonoQuery(string text, Size size, double fontSize)
        {
            _text = text;
            _size = size;
            _charWidth = text.Length > 0
                ? size.Width / text.Length
                : Math.Max(1d, fontSize * 0.5);
        }

        public int LineCount => 1;

        public int GetLineStart(int lineIndex) => 0;

        public int GetLineEnd(int lineIndex, bool visibleEnd = false) => _text.Length;

        public double GetLineTop(int lineIndex) => 0;

        public double GetLineBottom(int lineIndex) => _size.Height;

        public double GetLineBaseline(int lineIndex) => _size.Height * 0.8;

        public double GetLineLeft(int lineIndex) => 0;

        public double GetLineRight(int lineIndex) => _text.Length * _charWidth;

        public int GetLineForOffset(int offset) => 0;

        public int GetLineForVerticalPosition(double vertical) => 0;

        public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true) =>
            Math.Clamp(offset, 0, _text.Length) * _charWidth;

        public int GetOffsetForPosition(Point position) =>
            Math.Clamp((int)Math.Floor(position.X / _charWidth + 0.5), 0, _text.Length);

        public Rect GetBoundingBox(int offset) =>
            new(GetHorizontalPosition(offset), 0, _charWidth, _size.Height);

        public Rect GetCursorRect(int offset) =>
            new(GetHorizontalPosition(offset), 0, 0, _size.Height);
    }
}
