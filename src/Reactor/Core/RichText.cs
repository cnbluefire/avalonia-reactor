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
/// 行内超链接（对应 WinUI <c>Hyperlink</c> 内联）：子行内 + 可选导航 URI 与点击回调。
/// 样式增量叠在链接默认样式（强调色文字 + 下划线）之上。点击（按下后未拖动）时：
/// OnClick 返回 true 视为已处理（不再导航），否则经宿主 UrlLauncher 打开 Uri。
/// </summary>
public sealed record RichTextHyperlink(
    SpanStyle Style,
    IReadOnlyList<RichInlineModel> Children,
    string? Uri = null,
    Func<bool>? OnClick = null) : RichInlineModel;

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

    // 双击/三击按住拖拽的选区粒度（WinUI 语义）：双击按住按词扩展、三击按住按段（硬回车分隔）扩展，
    // 每次按下落定时定粒度（单击/链接转拖选=char）；初始词/段范围供反向扩展时保留完整初始单元。
    private enum DragGranularity { Char, Word, Paragraph }

    private DragGranularity _dragGranularity;
    private int _dragInitialStart;
    private int _dragInitialEnd;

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
            Cancelled = () =>
            {
                _dragging = false;
                _linkCandidate = -1;
                if (_hoverLink >= 0)
                {
                    _hoverLink = -1;
                    InvalidateLinkColors();
                }
            },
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

    /// <summary>主按钮按下回调（任意文本处按下即触发，供声明层跨块选区互斥：同组其他块清选区）。</summary>
    internal Action? PressHandler { get; set; }

    /// <summary>剪贴板供给（工厂接线，同 TextInputNode）。</summary>
    internal Func<IClipboard?>? ClipboardProvider { get; set; }

    /// <summary>URL 打开面（工厂/引擎注入；未注入时链接导航为空操作，OnClick 仍照常回调）。</summary>
    internal Func<string, bool>? UrlLauncher { get; set; }

    private readonly List<(int Start, int End, string? Uri, Func<bool>? OnClick)> _linkRanges = new();
    private int _linkCandidate = -1;
    private int _hoverLink = -1;
    private int _flattenLinkCounter;
    private Point _linkPressPosition;
    private int _linkPressOffset;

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

    /// <summary>超链接三态变色只需重排取新前景色：保留当前布局供松手判定（不清空 _result），
    /// 失效量测使下一帧 MeasureCore 按当前悬停/按下态重新扁平化；同时失效绘制——
    /// 桌面合成端按记录回放，色变必须触发重录（headless 每帧直画测不出此问题）。</summary>
    private void InvalidateLinkColors()
    {
        InvalidateMeasure();
        InvalidateDraw();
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

        _linkRanges.Clear();
        _annotated = Flatten(_inlines, _hostPlaceables, _linkRanges);
        _semantics.Configuration.Set(SemanticsProperties.Text, PlainText);
        ClampSelection();

        var result = GetLayout(constraints, scope.LayoutDirection);
        // 量测自洽：父级通常按测得宽度排列，若测得宽 < 可用宽，按测得宽重排再取高度，
        // 否则 ArrangeAt 按槽宽重排出的行数与量测高度不符（第二行溢出/被裁）。
        // 重排宽取测得宽 +1：恰在测得宽（=自然宽）断行时最后一词会被挤到第二行，
        // 而 Avalonia 对该临界布局的第二行不画字形；放宽 1px 后单行可完整容纳，
        // 并把布局宽锁定为测得宽，使 ArrangeAt 不再临界重排。
        if (double.IsFinite(constraints.MaxWidth) && result.Size.Width > 0 && result.Size.Width < constraints.MaxWidth)
        {
            result = GetLayout(Constraints.Loose(result.Size.Width + 1, double.PositiveInfinity), scope.LayoutDirection);
            _layoutMaxWidth = result.Size.Width;
        }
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

    /// <summary>行内模型 → AnnotatedString：Span 样式靠 Builder 栈层叠，行内容器写替代字符 + 占位范围，
    /// 超链接在默认样式（强调色+下划线）上叠加增量并登记范围（供点击命中）。</summary>
    private AnnotatedString Flatten(
        IReadOnlyList<RichInlineModel> inlines,
        IReadOnlyList<Placeable> hostPlaceables,
        List<(int Start, int End, string? Uri, Func<bool>? OnClick)> linkRanges)
    {
        _flattenLinkCounter = 0;
        var builder = new AnnotatedString.Builder();
        AppendInlines(builder, inlines, hostPlaceables, linkRanges);
        return builder.ToAnnotatedString();
    }

    private void AppendInlines(
        AnnotatedString.Builder builder,
        IReadOnlyList<RichInlineModel> inlines,
        IReadOnlyList<Placeable> hostPlaceables,
        List<(int Start, int End, string? Uri, Func<bool>? OnClick)> linkRanges)
    {
        var theme = ThemeAmbient.Current;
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
                    builder.WithStyle(span.Style, b => AppendInlines(b, span.Children, hostPlaceables, linkRanges));
                    break;
                case RichTextHyperlink link:
                {
                    // 三态前景色（WinUI Hyperlink 资源口径）：常态 Primary / 悬停 Secondary / 按下 Tertiary；
                    // 用户 Style.Color 显式指定时 Merge 后者胜出（状态色让位）。
                    var linkIndex = _flattenLinkCounter++;
                    var stateColor = linkIndex == _linkCandidate
                        ? theme.AccentTextFillColorTertiary
                        : linkIndex == _hoverLink
                            ? theme.AccentTextFillColorSecondary
                            : theme.AccentTextFillColorPrimary;
                    var linkStyle = new SpanStyle(
                        Color: stateColor,
                        Decoration: TextDecoration.Underline).Merge(link.Style);
                    var start = builder.Length;
                    builder.WithStyle(linkStyle, b => AppendInlines(b, link.Children, hostPlaceables, linkRanges));
                    linkRanges.Add((start, builder.Length, link.Uri, link.OnClick));
                    break;
                }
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

    /// <summary>offset 命中的链接下标（最内层优先；恰落在末字符之后（offset==End）也算命中链接尾）。</summary>
    private int LinkAtOffset(int offset)
    {
        var best = -1;
        var bestLength = int.MaxValue;
        for (var i = 0; i < _linkRanges.Count; i++)
        {
            var r = _linkRanges[i];
            var inside = offset >= r.Start && (offset < r.End || (offset == r.End && r.End > r.Start));
            if (inside && r.End - r.Start < bestLength)
            {
                best = i;
                bestLength = r.End - r.Start;
            }
        }

        return best;
    }

    private void ActivateLink(int index)
    {
        var link = _linkRanges[index];
        var handled = link.OnClick?.Invoke() ?? false;
        if (!handled && link.Uri is not null)
            UrlLauncher?.Invoke(link.Uri);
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
        DrawDecorations(scope, origin);
    }

    /// <summary>
    /// 手动绘制下划线/删除线：Avalonia TextDecoration 绑创建线程，合成渲染线程绘制会抛
    /// VerifyAccess 并中断整行（见 AvaloniaTextShaper.CreateRunProperties 注释）。
    /// 按字符合并后的生效样式分组、按行切分，每段画 1px 线：下划线贴基线下 1px，删除线在基线 - 0.3em。
    /// </summary>
    private void DrawDecorations(DrawScope scope, Point origin)
    {
        var text = _annotated;
        if (text.Length == 0 || text.SpanStyles.Count == 0 || _result is null)
            return;

        var effective = new SpanStyle?[text.Length];
        foreach (var span in text.SpanStyles)
        {
            for (var i = span.Start; i < span.End && i < effective.Length; i++)
                effective[i] = effective[i] is { } existing ? existing.Merge(span.Item) : span.Item;
        }

        var query = (ITextLayoutQuery)_result!.Layout;
        var i0 = 0;
        while (i0 < effective.Length)
        {
            var style = effective[i0];
            var dec = style?.Decoration;
            if (dec is null || dec.Value == TextDecoration.None)
            {
                i0++;
                continue;
            }

            var decoration = dec.Value;

            var end = i0 + 1;
            while (end < effective.Length &&
                   Nullable.Equals(effective[end]?.Decoration, decoration) &&
                   Nullable.Equals(effective[end]?.Color, style?.Color))
                end++;

            var brush = style?.Color is { } color && color.A != 0
                ? Brush.Solid(color)
                : _style.EffectiveBrush;
            // 超链接范围内的下划线随三态着色（与字形前景一致）。
            for (var li = 0; li < _linkRanges.Count; li++)
            {
                var lr = _linkRanges[li];
                if (i0 >= lr.Start && i0 < lr.End &&
                    (li == _linkCandidate || li == _hoverLink))
                {
                    brush = Brush.Solid(li == _linkCandidate
                        ? ThemeAmbient.Current.AccentTextFillColorTertiary
                        : ThemeAmbient.Current.AccentTextFillColorSecondary);
                    break;
                }
            }
            var fontSize = style?.FontSize ?? _style.ResolveFallbacks().FontSize;
            DrawDecorationRun(scope, origin, query, i0, end, decoration, brush, fontSize);
            i0 = end;
        }
    }

    private void DrawDecorationRun(
        DrawScope scope, Point origin, ITextLayoutQuery query,
        int start, int end, TextDecoration decoration, Brush brush, double fontSize)
    {
        var firstLine = query.GetLineForOffset(start);
        var lastLine = query.GetLineForOffset(Math.Max(start, end - 1));
        for (var line = firstLine; line <= lastLine; line++)
        {
            var segStart = Math.Max(start, query.GetLineStart(line));
            var segEnd = Math.Min(end, query.GetLineEnd(line, visibleEnd: true));
            if (segEnd <= segStart)
                continue;
            var x1 = query.GetHorizontalPosition(segStart);
            var x2 = query.GetHorizontalPosition(segEnd);
            if (x2 - x1 < 0.5)
                continue;
            var baseline = query.GetLineBaseline(line);
            var y = decoration == TextDecoration.Underline
                ? baseline + 1
                : baseline - fontSize * 0.3;
            scope.Fill(
                new Rect(origin.X + x1, origin.Y + y, x2 - x1, 1),
                CornerRadius.Zero,
                brush);
        }
    }

    // ---- 选择指针/键盘 -------------------------------------------------

    private void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
            return;

        // 不可选时仅放行超链接点击（WinUI：IsTextSelectionEnabled=false 时 Hyperlink 仍可点），选区手势不启。
        if (!_selectable && _linkRanges.Count == 0)
            return;

        var change = pointerEvent.Changes[0];
        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                // 次键（右键）：不动选区、不启动拖选（菜单唤起归 ContextMenuModifierNode）。
                if (pointerEvent.Buttons.HasFlag(PointerButtons.Secondary) &&
                    !pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    return;

                PressHandler?.Invoke();

                // 双击链双轨：平台 ClickCount>=2 直接采信（跟随系统双击间隔，与 WinUI 一致）；
                // 合成事件（ClickCount=0）回落时间戳+距离推定。
                var chainedByCount = change.ClickCount >= 2;
                var chained = chainedByCount ||
                    (change.TimestampNanos > 0 &&
                    _lastPressTimestamp > 0 &&
                    change.TimestampNanos - _lastPressTimestamp <= DoubleClickTimeNanos &&
                    Math.Abs(change.Position.X - _lastPressPosition.X) <= DoubleClickDistancePx &&
                    Math.Abs(change.Position.Y - _lastPressPosition.Y) <= DoubleClickDistancePx);
                _clickChain = chainedByCount
                    ? Math.Clamp(change.ClickCount, 2, 3)
                    : chained ? Math.Min(_clickChain + 1, 3) : 1;
                _lastPressTimestamp = change.TimestampNanos;
                _lastPressPosition = change.Position;

                var offset = OffsetForPosition(change.Position);

                // 超链接按下：先记候选（不动选区）；拖动越过阈值（4px）转为选区拖选，
                // 原地松手且仍在同一链接上才激活（WinUI Hyperlink 点击语义）。
                var linkIndex = LinkAtOffset(offset);
                if (linkIndex >= 0)
                {
                    if (_selectable)
                        _focusable.RequestFocus();
                    _dragGranularity = DragGranularity.Char;
                    _linkCandidate = linkIndex;
                    _hoverLink = linkIndex;
                    _linkPressPosition = change.Position;
                    _linkPressOffset = offset;
                    _dragging = false;
                    _trackedId = change.Id;
                    InvalidateLinkColors(); // 按下态变色（Tertiary）需重排取新前景色
                    change.Consume();
                    break;
                }

                if (!_selectable)
                    return;

                _focusable.RequestFocus();
                if (_clickChain >= 3)
                {
                    var range = ParagraphRangeAt(offset);
                    _anchor = range.Start;
                    _caret = range.End;
                    _dragGranularity = DragGranularity.Paragraph;
                    _dragInitialStart = range.Start;
                    _dragInitialEnd = range.End;
                }
                else if (_clickChain == 2)
                {
                    var range = WordRangeAt(offset);
                    _anchor = range.Start;
                    _caret = range.End;
                    _dragGranularity = DragGranularity.Word;
                    _dragInitialStart = range.Start;
                    _dragInitialEnd = range.End;
                }
                else
                {
                    _anchor = _caret = offset;
                    _dragGranularity = DragGranularity.Char;
                }

                _dragging = true;
                _trackedId = change.Id;
                NotifySelectionChanged();
                InvalidateDraw();
                change.Consume();
                break;

            case PointerEventType.Move:
                // 悬停超链接跟踪（无拖动/无候选时）：切入/切出时重排变色（Secondary）。
                if (_linkCandidate < 0 && !_dragging && _linkRanges.Count > 0)
                {
                    var hoverIndex = LinkAtOffset(OffsetForPosition(change.Position));
                    if (hoverIndex != _hoverLink)
                    {
                        _hoverLink = hoverIndex;
                        InvalidateLinkColors();
                    }
                }

                if (_linkCandidate >= 0 && change.Id == _trackedId)
                {
                    var dx = change.Position.X - _linkPressPosition.X;
                    var dy = change.Position.Y - _linkPressPosition.Y;
                    if (dx * dx + dy * dy > 16)
                    {
                        _linkCandidate = -1;
                        if (_selectable)
                        {
                            // 拖动越过阈值：转为选区拖选（自按下偏移为锚点，char 粒度）。
                            _anchor = _linkPressOffset;
                            _caret = OffsetForPosition(change.Position);
                            _dragGranularity = DragGranularity.Char;
                            _dragging = true;
                            NotifySelectionChanged();
                            InvalidateDraw();
                            change.Consume();
                        }
                    }
                    else
                    {
                        change.Consume();
                    }
                }
                else if (_dragging && change.Id == _trackedId)
                {
                    var dragOffset = OffsetForPosition(change.Position);
                    switch (_dragGranularity)
                    {
                        case DragGranularity.Word:
                            ExtendSelectionToUnit(WordRangeAt(dragOffset));
                            break;
                        case DragGranularity.Paragraph:
                            ExtendSelectionToUnit(ParagraphRangeAt(dragOffset));
                            break;
                        default:
                            _caret = dragOffset;
                            break;
                    }

                    NotifySelectionChanged();
                    InvalidateDraw();
                    change.Consume();
                }

                break;

            case PointerEventType.Release:
                if (_linkCandidate >= 0 && change.Id == _trackedId)
                {
                    var candidate = _linkCandidate;
                    _linkCandidate = -1;
                    _hoverLink = LinkAtOffset(OffsetForPosition(change.Position));
                    if (_hoverLink == candidate)
                        ActivateLink(candidate);
                    InvalidateLinkColors(); // 退出按下态：恢复悬停/常态色
                    change.Consume();
                    break;
                }

                _dragging = false;
                break;

            case PointerEventType.Exit:
                if (_hoverLink >= 0)
                {
                    _hoverLink = -1;
                    InvalidateLinkColors();
                }

                break;

            case PointerEventType.Cancel:
                _linkCandidate = -1;
                if (_hoverLink >= 0)
                {
                    _hoverLink = -1;
                    InvalidateLinkColors();
                }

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

    /// <summary>偏移所在词的范围（布局查询优先，回退字符类成段）。</summary>
    private TextRange WordRangeAt(int offset)
    {
        var range = _result?.Layout is ITextLayoutRangeQuery rangeQuery
            ? rangeQuery.GetWordBoundary(offset).Normalized
            : FallbackWordRange(_annotated.Text, offset);

        return new TextRange(
            Math.Clamp(range.Start, 0, _annotated.Length),
            Math.Clamp(range.End, 0, _annotated.Length));
    }

    /// <summary>偏移所在段的范围（硬换行 \n 之间，段尾含换行符；不是视觉行——软换行多行段落选整段）。</summary>
    private TextRange ParagraphRangeAt(int offset)
    {
        var text = _annotated.Text;
        if (text.Length == 0)
            return TextRange.Zero;

        var start = offset <= 0 ? 0 : text.LastIndexOf('\n', Math.Min(offset, text.Length - 1)) + 1;
        var newline = text.IndexOf('\n', start);
        return new TextRange(start, newline >= 0 ? newline + 1 : text.Length);
    }

    /// <summary>双击/三击按住拖拽的按单元扩展：落点单元在初始单元之后→选区到其尾；
    /// 在之前→选区自其头起并保留完整初始单元；在内→保持初始单元。</summary>
    private void ExtendSelectionToUnit(TextRange unit)
    {
        if (unit.End <= _dragInitialStart)
        {
            _anchor = _dragInitialEnd;
            _caret = unit.Start;
        }
        else if (unit.Start >= _dragInitialEnd)
        {
            _anchor = _dragInitialStart;
            _caret = unit.End;
        }
        else
        {
            _anchor = _dragInitialStart;
            _caret = _dragInitialEnd;
        }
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
