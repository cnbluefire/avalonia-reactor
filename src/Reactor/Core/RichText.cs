using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 富文本行内模型（核心层）：Run（带样式文本）、Span（嵌套样式组）、LineBreak（强制换行）、
/// InlineBox（行内 UI 容器的占位，由 <see cref="RichTextNode"/> 量测其宿主节点后按 Placeholder 参与排版）。
/// 声明层公开的同名记录见 Declarative.Element，工厂负责转换为本模型。
/// </summary>
public abstract record RichInlineModel;

/// <summary>一段带样式覆盖的文本（字段为 null 表示继承）。</summary>
public sealed record RichTextRun(string Text, SpanStyle Style = default) : RichInlineModel;

/// <summary>给子行内统一施加样式覆盖的分组（嵌套语义：后代覆盖前代同字段）。</summary>
public sealed record RichTextSpan(SpanStyle Style, IReadOnlyList<RichInlineModel> Children) : RichInlineModel;

/// <summary>强制换行（文本中写入 '\n'，由 Avalonia TextLayout 断行）。</summary>
public sealed record RichTextLineBreak : RichInlineModel
{
    public static readonly RichTextLineBreak Instance = new();

    private RichTextLineBreak()
    {
    }
}

/// <summary>行内 UI 容器占位：宿主节点由工厂按序提供（HostIndex 指向 <see cref="RichTextNode"/> 的自持子层）。</summary>
public sealed record RichInlineBox(PlaceholderVerticalAlign Align, int HostIndex) : RichInlineModel;

/// <summary>
/// 富文本节点（对应 Avalonia <see cref="global::Avalonia.Controls.TextBlock"/> + SelectableTextBlock 语义）：
/// 行内模型扁平化为 <see cref="AnnotatedString"/>（SpanStyle 覆盖 + 占位行内内容），排版全程走 Avalonia
/// TextLayout 引擎（与 Avalonia TextBlock 同一断行/行高/基线口径）；行内 UI 容器按占位矩形摆放其宿主节点。
/// 支持指针拖选、双击选词、三击选行、Ctrl+C/Ctrl+A 与程序化 SelectAll/ClearSelection（只读面，无编辑）。
/// </summary>
internal sealed class RichTextNode : Node
{
    /// <summary>首行基线对齐线（与 TextNode 同契约，供 Row 基线对齐）。</summary>
    public static readonly HorizontalAlignmentLine Baseline = new();

    private const long DoubleClickTimeNanos = 500_000_000L;
    private const double DoubleClickDistancePx = 16;
    private const char InlineAlternateChar = '\uFFFC';

    private readonly TextMeasurer _measurer;
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();

    private IReadOnlyList<RichInlineModel> _inlines = Array.Empty<RichInlineModel>();
    private TextStyle _style = TextStyle.Default;
    private bool _selectable = true;

    private AnnotatedString _annotated = AnnotatedString.Empty;
    private TextLayoutResult? _result;
    private double _layoutMaxWidth = double.NaN;
    private LayoutDirection _layoutDirection = LayoutDirection.Ltr;
    private Placeable[] _hostPlaceables = Array.Empty<Placeable>();

    private int _anchor;
    private int _caret;
    private TextRange _lastNotified = TextRange.Zero;
    private bool _dragging;
    private long _trackedId;
    private long _lastPressTimestamp;
    private Point _lastPressPosition;
    private int _clickChain;

    public RichTextNode(AvaloniaTextShaper shaper)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _measurer = new TextMeasurer(shaper);

        _semantics.Configuration.Set(SemanticsProperties.Text, string.Empty);
        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(new PointerHandlerModifierNode
        {
            Handler = OnPointer,
            Cancelled = () => _dragging = false,
        });
        Modifiers.AddPinned(new KeyHandlerModifierNode
        {
            Handler = (keyEvent, pass) => pass == KeyEventPass.Main && _selectable && OnKey(keyEvent),
        });
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>基础样式（合并环境样式后的生效样式由声明层工厂写入；量测入口再经 ResolveFallbacks）。</summary>
    public TextStyle Style
    {
        get => _style;
        set
        {
            if (_style == value)
                return;
            _style = value;
            InvalidateLayout();
        }
    }

    /// <summary>行内内容模型（工厂转换后的核心模型；变更即失效量测）。</summary>
    public IReadOnlyList<RichInlineModel> Inlines
    {
        get => _inlines;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _inlines = value;
            ClampSelection();
            InvalidateLayout();
        }
    }

    /// <summary>是否可选中（关时忽略指针/键盘选区操作并清选区，且不进 Tab 序）。</summary>
    public bool Selectable
    {
        get => _selectable;
        set
        {
            if (_selectable == value)
                return;
            _selectable = value;
            _focusable.IsTabStop = value;
            if (!value)
                ClearSelection();
        }
    }

    /// <summary>选区变化回调（拖选过程每次变更都通知；声明层据此刷新右键菜单的复制可用态）。</summary>
    public Action<TextRange>? OnSelectionChanged { get; set; }

    /// <summary>剪贴板供给（工厂接线，同 TextInputNode）。</summary>
    internal Func<IClipboard?>? ClipboardProvider { get; set; }

    public int SelectionStart => Math.Min(_anchor, _caret);

    public int SelectionEnd => Math.Max(_anchor, _caret);

    public bool HasSelection => SelectionStart < SelectionEnd;

    /// <summary>最近一次量测的布局结果（测试/诊断用）。</summary>
    internal TextLayoutResult? LastTextResult => _result;

    /// <summary>由工厂同步的行内容器宿主节点（按 InlineBox 的 HostIndex 序）。替换即重挂子层。</summary>
    public void SetInlineHosts(IReadOnlyList<Node> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        for (var i = Children.Count - 1; i >= 0; i--)
            Children.RemoveAt(i);
        foreach (var host in hosts)
            Add(host);
        InvalidateLayout();
    }

    /// <summary>纯文本（行内容器以替代字符占位，导出时剔除）。</summary>
    public string PlainText => _annotated.Text.Replace(InlineAlternateChar.ToString(), string.Empty);

    /// <summary>选中区纯文本（换行符原样保留，行内容器不贡献字符）。</summary>
    public string GetSelectionText()
    {
        if (!HasSelection)
            return string.Empty;
        return _annotated.Text[SelectionStart..SelectionEnd].Replace(InlineAlternateChar.ToString(), string.Empty);
    }

    public void SelectAll()
    {
        _anchor = 0;
        _caret = _annotated.Length;
        NotifySelectionChanged();
        InvalidateDraw();
    }

    public void ClearSelection()
    {
        _anchor = _caret = 0;
        NotifySelectionChanged();
        InvalidateDraw();
    }

    internal void CopySelection()
    {
        if (!HasSelection)
            return;
        var clipboard = ClipboardProvider?.Invoke();
        if (clipboard is not null)
            _ = SafeSetClipboardAsync(clipboard, GetSelectionText());
    }

    private static async Task SafeSetClipboardAsync(IClipboard clipboard, string text)
    {
        try
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(false);
        }
        catch
        {
            // 剪贴板不可用时静默（与 TextInputNode 复制口径一致）。
        }
    }

    private void InvalidateLayout()
    {
        _result = null;
        InvalidateMeasure();
    }

    private void ClampSelection()
    {
        _anchor = Math.Clamp(_anchor, 0, _annotated.Length);
        _caret = Math.Clamp(_caret, 0, _annotated.Length);
    }

    private void NotifySelectionChanged()
    {
        var range = new TextRange(SelectionStart, SelectionEnd);
        if (range.Equals(_lastNotified))
            return;
        _lastNotified = range;
        OnSelectionChanged?.Invoke(range);
    }

    private TextLayoutResult GetLayout(Constraints constraints, LayoutDirection layoutDirection)
    {
        var maxWidth = constraints.MaxWidth;
        if (double.IsNaN(maxWidth) || maxWidth < 0)
            maxWidth = 0;

        _layoutDirection = layoutDirection;
        _layoutMaxWidth = maxWidth;
        _result = _measurer.Measure(_annotated, _style, maxWidth, layoutDirection);
        return _result;
    }

    /// <summary>
    /// 排列重排（同 TextNode 契约）：槽宽与量测宽不同时按槽宽重新排版（换行/对齐随槽宽），
    /// 并按新布局重新摆放行内容器宿主。
    /// </summary>
    public override void ArrangeAt(double x, double y, Size arrangedSize)
    {
        base.ArrangeAt(x, y, arrangedSize);
        if (_result is null)
            return;

        var maxWidth = arrangedSize.Width;
        if (maxWidth <= 0 || double.IsInfinity(maxWidth) || maxWidth.Equals(_layoutMaxWidth))
            return;

        GetLayout(Constraints.Loose(maxWidth, double.PositiveInfinity), _layoutDirection);
        ArrangeInlineHosts();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        // 先量行内容器（占位尺寸来自其量测结果），再扁平化整形。
        var availWidth = double.IsFinite(constraints.MaxWidth) ? constraints.MaxWidth : double.PositiveInfinity;
        _hostPlaceables = new Placeable[Children.Count];
        for (var i = 0; i < Children.Count; i++)
            _hostPlaceables[i] = scope.Measure(Children[i], Constraints.Loose(availWidth, double.PositiveInfinity));

        _annotated = Flatten(_inlines, _hostPlaceables);
        _semantics.Configuration.Set(SemanticsProperties.Text, PlainText);
        ClampSelection();

        var result = GetLayout(constraints, scope.LayoutDirection);
        var size = constraints.Constrain(result.Size);
        return scope.Layout(
            size.Width,
            size.Height,
            s =>
            {
                var hostIndex = 0;
                foreach (var range in _annotated.InlineContents)
                {
                    if (hostIndex >= _hostPlaceables.Length)
                        break;
                    var rect = result.GetBoundingBox(range.Start);
                    var placeable = _hostPlaceables[hostIndex];
                    s.Arrange(placeable, rect.X, InlineHostY(range, placeable.MeasuredSize), placeable.MeasuredSize);
                    hostIndex++;
                }
            },
            new Dictionary<AlignmentLine, double> { [Baseline] = result.FirstBaseline });
    }

    private void ArrangeInlineHosts()
    {
        if (_result is null)
            return;
        var hostIndex = 0;
        foreach (var range in _annotated.InlineContents)
        {
            if (hostIndex >= Children.Count || hostIndex >= _hostPlaceables.Length)
                break;
            var rect = _result.GetBoundingBox(range.Start);
            var host = Children[hostIndex];
            host.ArrangeAt(rect.X, InlineHostY(range, _hostPlaceables[hostIndex].MeasuredSize), _hostPlaceables[hostIndex].MeasuredSize);
            hostIndex++;
        }
    }

    /// <summary>行内容器宿主的纵向摆放：Avalonia TextLine.GetBaselineOffset 同公式自算
    ///（GetTextBounds 返回未应用对齐偏移的局部界，不能直接用其 Y）。占位 run 基线取其底边（PlaceholderTextRun.Baseline=高）。</summary>
    private double InlineHostY(AnnotatedRange<InlineTextContent> range, Size placeholderSize)
    {
        var result = _result!;
        var lineIndex = result.GetLineForOffset(range.Start);
        var lineTop = result.GetLineTop(lineIndex);
        var lineHeight = result.GetLineBottom(lineIndex) - lineTop;
        var lineBaseline = result.GetLineBaseline(lineIndex);
        var extent = lineHeight;
        if (result.Layout is AvaloniaTextLayout avaloniaLayout && avaloniaLayout.TextLayout is { } textLayout &&
            lineIndex < textLayout.TextLines.Count)
        {
            extent = textLayout.TextLines[lineIndex].Extent;
        }

        var h = placeholderSize.Height;
        var offsetY = range.Item.Placeholder.VerticalAlign switch
        {
            PlaceholderVerticalAlign.Top or PlaceholderVerticalAlign.TextTop => -h + (lineHeight - extent + h / 2),
            PlaceholderVerticalAlign.Center or PlaceholderVerticalAlign.TextCenter => (lineHeight - h) / 2,
            PlaceholderVerticalAlign.Bottom or PlaceholderVerticalAlign.TextBottom => lineHeight - h,
            _ => lineBaseline - h,
        };
        return lineTop + offsetY;
    }

    /// <summary>行内模型 → AnnotatedString：Span 样式靠 Builder 栈层叠，行内容器写替代字符 + 占位范围。</summary>
    private static AnnotatedString Flatten(IReadOnlyList<RichInlineModel> inlines, IReadOnlyList<Placeable> hostPlaceables)
    {
        var builder = new AnnotatedString.Builder();
        AppendInlines(builder, inlines, hostPlaceables);
        return builder.ToAnnotatedString();
    }

    private static void AppendInlines(
        AnnotatedString.Builder builder,
        IReadOnlyList<RichInlineModel> inlines,
        IReadOnlyList<Placeable> hostPlaceables)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case RichTextRun run:
                    if (run.Text.Length == 0)
                        break;
                    if (run.Style.Equals(default(SpanStyle)))
                        builder.Append(run.Text);
                    else
                        builder.WithStyle(run.Style, b => b.Append(run.Text));
                    break;
                case RichTextSpan span:
                    builder.WithStyle(span.Style, b => AppendInlines(b, span.Children, hostPlaceables));
                    break;
                case RichTextLineBreak:
                    builder.Append('\n');
                    break;
                case RichInlineBox box:
                    var size = box.HostIndex < hostPlaceables.Count
                        ? hostPlaceables[box.HostIndex].MeasuredSize
                        : new Size(0, 0);
                    builder.AppendInlineContent(new InlineTextContent(
                        InlineAlternateChar.ToString(),
                        new Placeholder(size.Width, size.Height, box.Align)));
                    break;
            }
        }
    }

    protected override void DrawCore(DrawScope scope)
    {
        if (_result == null)
            GetLayout(Constraints.Loose(double.PositiveInfinity, double.PositiveInfinity), _layoutDirection);

        if (_result is null)
            return;

        var origin = scope.SpaceOrigin;
        var theme = ThemeAmbient.Current;

        // 选区高亮在文本之下（与 TextInputNode 同口径：强调色 40% 不透明度）。
        if (_selectable && HasSelection)
        {
            var selectionColor = theme.AccentFillColorDefault.WithAlpha(0x66);
            var range = new TextRange(SelectionStart, SelectionEnd);
            if (_result.Layout is ITextLayoutRangeQuery rangeQuery)
            {
                foreach (var rect in rangeQuery.FillBoundingBoxes(range))
                    scope.Fill(new Rect(origin.X + rect.X, origin.Y + rect.Y, rect.Width, rect.Height), CornerRadius.Zero, selectionColor);
            }
            else
            {
                var query = (ITextLayoutQuery)_result.Layout;
                var x1 = query.GetHorizontalPosition(SelectionStart);
                var x2 = query.GetHorizontalPosition(SelectionEnd);
                var line = query.GetLineForOffset(SelectionStart);
                scope.Fill(
                    new Rect(origin.X + x1, origin.Y + query.GetLineTop(line), x2 - x1, query.GetLineBottom(line) - query.GetLineTop(line)),
                    CornerRadius.Zero,
                    selectionColor);
            }
        }

        scope.Text(_result.Layout, origin, _style.EffectiveBrush);
    }

    // ---- 选择指针/键盘 -------------------------------------------------

    private void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0 || !_selectable)
            return;

        var change = pointerEvent.Changes[0];
        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                // 次键（右键）：不动选区、不启动拖选（菜单唤起归 ContextMenuModifierNode）。
                if (pointerEvent.Buttons.HasFlag(PointerButtons.Secondary) &&
                    !pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    return;

                var chained = change.TimestampNanos > 0 &&
                    _lastPressTimestamp > 0 &&
                    change.TimestampNanos - _lastPressTimestamp <= DoubleClickTimeNanos &&
                    Math.Abs(change.Position.X - _lastPressPosition.X) <= DoubleClickDistancePx &&
                    Math.Abs(change.Position.Y - _lastPressPosition.Y) <= DoubleClickDistancePx;
                _clickChain = chained ? Math.Min(_clickChain + 1, 3) : 1;
                _lastPressTimestamp = change.TimestampNanos;
                _lastPressPosition = change.Position;

                _focusable.RequestFocus();
                var offset = OffsetForPosition(change.Position);
                if (_clickChain >= 3)
                {
                    SelectParagraph(offset);
                }
                else if (_clickChain == 2)
                {
                    SelectWord(offset);
                }
                else
                {
                    _anchor = _caret = offset;
                }

                _dragging = true;
                _trackedId = change.Id;
                NotifySelectionChanged();
                InvalidateDraw();
                change.Consume();
                break;

            case PointerEventType.Move:
                if (_dragging && change.Id == _trackedId)
                {
                    _caret = OffsetForPosition(change.Position);
                    NotifySelectionChanged();
                    InvalidateDraw();
                    change.Consume();
                }

                break;

            case PointerEventType.Release:
            case PointerEventType.Cancel:
                _dragging = false;
                break;
        }
    }

    private bool OnKey(KeyEvent keyEvent)
    {
        if (keyEvent.Type != KeyEventType.KeyDown || !keyEvent.IsCtrlPressed)
            return false;

        // 字母键经 Symbol 识别（Key 枚举无字母成员，与 TextInputNode 同口径）。
        if (string.Equals(keyEvent.Symbol, "c", StringComparison.OrdinalIgnoreCase))
        {
            CopySelection();
            return HasSelection;
        }

        if (string.Equals(keyEvent.Symbol, "a", StringComparison.OrdinalIgnoreCase))
        {
            SelectAll();
            return true;
        }

        return false;
    }

    private void SelectWord(int offset)
    {
        TextRange range;
        if (_result?.Layout is ITextLayoutRangeQuery rangeQuery)
            range = rangeQuery.GetWordBoundary(offset).Normalized;
        else
            range = FallbackWordRange(_annotated.Text, offset);

        _anchor = Math.Clamp(range.Start, 0, _annotated.Length);
        _caret = Math.Clamp(range.End, 0, _annotated.Length);
    }

    private void SelectParagraph(int offset)
    {
        if (_result is not null)
        {
            var line = _result.GetLineForOffset(offset);
            _anchor = _result.GetLineStart(line);
            _caret = _result.GetLineEnd(line);
            return;
        }

        var start = offset <= 0 ? 0 : _annotated.Text.LastIndexOf('\n', Math.Min(offset, _annotated.Length - 1)) + 1;
        var newline = _annotated.Text.IndexOf('\n', start);
        _anchor = start;
        _caret = newline >= 0 ? newline + 1 : _annotated.Length;
    }

    private static TextRange FallbackWordRange(string text, int offset)
    {
        if (text.Length == 0)
            return TextRange.Zero;

        offset = Math.Clamp(offset, 0, text.Length - 1);
        static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        if (!IsWordChar(text[offset]) && offset > 0 && IsWordChar(text[offset - 1]))
            offset--;

        if (!IsWordChar(text[offset]))
            return new TextRange(offset, offset + 1);

        var start = offset;
        while (start > 0 && IsWordChar(text[start - 1]))
            start--;
        var end = offset + 1;
        while (end < text.Length && IsWordChar(text[end]))
            end++;
        return new TextRange(start, end);
    }

    /// <summary>入口本地点 → 布局坐标：入口空间是节点空间（钉扎在链首），再减内容空间原点
    ///（最内层 layout 修饰器的 ContentOffsetInNode；无修饰器时为零）。</summary>
    private Point LayoutOriginInNode()
    {
        var coordinator = OuterCoordinator;
        if (coordinator is null)
            return Point.Zero;
        while (coordinator.Inner is not null)
            coordinator = coordinator.Inner;
        return coordinator.ContentOffsetInNode;
    }

    private int OffsetForPosition(Point entryLocalPosition)
    {
        if (_result is null)
            return 0;
        var origin = LayoutOriginInNode();
        var layoutPoint = new Point(entryLocalPosition.X - origin.X, entryLocalPosition.Y - origin.Y);
        return Math.Clamp(_result.GetOffsetForPosition(layoutPoint), 0, _annotated.Length);
    }

    /// <summary>测试/诊断：由节点本地坐标直接取 offset（内部入口点已是布局坐标时使用）。</summary>
    internal int OffsetForLayoutPosition(Point layoutPosition) =>
        _result is null ? 0 : Math.Clamp(_result.GetOffsetForPosition(layoutPosition), 0, _annotated.Length);
}
