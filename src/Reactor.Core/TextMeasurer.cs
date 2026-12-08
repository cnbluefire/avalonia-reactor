using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 一次文本测量的结果。对应 Compose 的 <c>TextLayoutResult</c> 子集：
/// 文本、样式、尺寸、首/末行基线，以及 offset ↔ 坐标、行索引等查询。
///
/// 查询由后端的 <see cref="ITextLayoutQuery"/> 回答；后端只实现 <see cref="ITextLayout"/>
/// 时，查询会抛 <see cref="NotSupportedException"/>，不会返回假坐标。
/// </summary>
public sealed class TextLayoutResult
{
    internal TextLayoutResult(
        AnnotatedString text,
        TextStyle style,
        ITextLayout layout,
        double maxWidth,
        LayoutDirection layoutDirection,
        Density density)
    {
        Text = text;
        Style = style;
        Layout = layout;
        MaxWidth = maxWidth;
        LayoutDirection = layoutDirection;
        Density = density;
    }

    public AnnotatedString Text { get; }

    public TextStyle Style { get; }

    /// <summary>后端整形结果；绘制时直接从它取字形。</summary>
    public ITextLayout Layout { get; }

    public double MaxWidth { get; }

    public LayoutDirection LayoutDirection { get; }

    public Density Density { get; }

    public Size Size => Layout.Size;

    public double FirstBaseline => Layout.Baseline;

    /// <summary>文本长度（UTF-16 代码单元数）。</summary>
    public int TextLength => Text.Length;

    /// <summary>最后一行基线；空文本时和 <see cref="FirstBaseline"/> 一样取第 0 行。</summary>
    public double LastBaseline => GetLineBaseline(LineCount - 1);

    /// <summary>行数。空文本也按 1 行处理。</summary>
    public int LineCount => Query.LineCount;

    /// <summary>行首 offset（包含）。</summary>
    public int GetLineStart(int lineIndex) => Query.GetLineStart(lineIndex);

    /// <summary>行尾 offset（不包含）；<paramref name="visibleEnd"/> 语义见 <see cref="ITextLayoutQuery"/>。</summary>
    public int GetLineEnd(int lineIndex, bool visibleEnd = false) =>
        Query.GetLineEnd(lineIndex, visibleEnd);

    /// <summary>行顶 y 坐标。</summary>
    public double GetLineTop(int lineIndex) => Query.GetLineTop(lineIndex);

    /// <summary>行底 y 坐标。</summary>
    public double GetLineBottom(int lineIndex) => Query.GetLineBottom(lineIndex);

    /// <summary>行基线 y 坐标。</summary>
    public double GetLineBaseline(int lineIndex) => Query.GetLineBaseline(lineIndex);

    /// <summary>行左边界 x 坐标。</summary>
    public double GetLineLeft(int lineIndex) => Query.GetLineLeft(lineIndex);

    /// <summary>行右边界 x 坐标。</summary>
    public double GetLineRight(int lineIndex) => Query.GetLineRight(lineIndex);

    /// <summary>offset 所在行；越界时按 Compose 规则夹到首行/末行。</summary>
    public int GetLineForOffset(int offset) => Query.GetLineForOffset(offset);

    /// <summary>最接近给定纵向坐标的行。</summary>
    public int GetLineForVerticalPosition(double vertical) =>
        Query.GetLineForVerticalPosition(vertical);

    /// <summary>offset 处插入字符时的水平位置。</summary>
    public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true) =>
        Query.GetHorizontalPosition(offset, usePrimaryDirection);

    /// <summary>最接近给定布局坐标的字符 offset。</summary>
    public int GetOffsetForPosition(Point position) => Query.GetOffsetForPosition(position);

    /// <summary>offset 处字符的包围盒；文本末尾返回光标矩形。</summary>
    public Rect GetBoundingBox(int offset) => Query.GetBoundingBox(offset);

    /// <summary>offset 处光标矩形，宽度为 0。</summary>
    public Rect GetCursorRect(int offset) => Query.GetCursorRect(offset);

    /// <summary>包含 offset 的单词范围。</summary>
    public TextRange GetWordBoundary(int offset) => RangeQuery.GetWordBoundary(offset);

    /// <summary>覆盖 range 的包围盒；多行/BiDi 会拆成多段。</summary>
    public IReadOnlyList<Rect> FillBoundingBoxes(TextRange range, bool clip = true) =>
        RangeQuery.FillBoundingBoxes(range, clip);

    /// <summary>覆盖 [start, end) 的包围盒，等价于 <see cref="FillBoundingBoxes"/>。</summary>
    public IReadOnlyList<Rect> GetBoundingBoxesForRange(int start, int end, bool clip = true) =>
        RangeQuery.FillBoundingBoxes(new TextRange(start, end), clip);

    /// <summary>覆盖 range 的矩形选区路径。</summary>
    public IPath GetPathForRange(TextRange range) => RangeQuery.GetPathForRange(range);

    /// <summary>覆盖 [start, end) 的矩形选区路径。</summary>
    public IPath GetPathForRange(int start, int end) =>
        RangeQuery.GetPathForRange(new TextRange(start, end));

    /// <summary>按字符/单词粒度返回落在 rect 内的文本范围。</summary>
    public TextRange GetRangeForRect(
        Rect rect,
        TextGranularity granularity,
        TextInclusionStrategy inclusion) =>
        RangeQuery.GetRangeForRect(rect, granularity, inclusion);

    private ITextLayoutQuery Query =>
        Layout as ITextLayoutQuery
        ?? throw new NotSupportedException(
            $"文本后端 {Layout.GetType().Name} 不支持 offset/坐标/行查询；" +
            $"请实现 {nameof(ITextLayoutQuery)}。");

    private ITextLayoutRangeQuery RangeQuery =>
        Layout as ITextLayoutRangeQuery
        ?? throw new NotSupportedException(
            $"文本后端 {Layout.GetType().Name} 不支持范围几何查询；" +
            $"请实现 {nameof(ITextLayoutRangeQuery)}。");

    public override string ToString() =>
        $"TextLayoutResult(\"{Text.Text}\", {Size.Width:0.##}x{Size.Height:0.##})";
}

/// <summary>
/// 文本测量器。对应 Compose 的 <c>TextMeasurer</c>：把
/// (<see cref="AnnotatedString"/>, <see cref="TextStyle"/>, 宽度) 变成
/// <see cref="TextLayoutResult"/>，并按最近使用顺序缓存结果。
///
/// 缓存只是避免同一帧里重复整形；它不是 Compose 的跨组合缓存。
/// 和 Compose 一样，本类不是线程安全的，应在 UI/测量线程上使用。
/// </summary>
public sealed class TextMeasurer
{
    private readonly ITextShaper _shaper;
    private readonly int _cacheSize;
    private readonly Dictionary<MeasureKey, CacheEntry> _cache = new();
    private readonly LinkedList<MeasureKey> _order = new();

    public TextMeasurer(ITextShaper shaper, int cacheSize = 8)
    {
        _shaper = shaper ?? throw new ArgumentNullException(nameof(shaper));

        if (cacheSize < 0)
            throw new ArgumentOutOfRangeException(nameof(cacheSize));

        _cacheSize = cacheSize;
    }

    /// <summary>当前缓存条目数，用于测试。</summary>
    public int CacheCount => _cache.Count;

    public TextLayoutResult Measure(
        AnnotatedString text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection = LayoutDirection.Ltr,
        Density? density = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (double.IsNaN(maxWidth) || maxWidth < 0)
            maxWidth = 0;

        var key = new MeasureKey(text, style, maxWidth, layoutDirection, density ?? Density.Default);

        if (_cache.TryGetValue(key, out var cached))
        {
            _order.Remove(cached.Node);
            _order.AddLast(cached.Node);
            return cached.Result;
        }

        var result = Create(text, style, maxWidth, layoutDirection, density ?? Density.Default);

        if (_cacheSize == 0)
            return result;

        var node = _order.AddLast(key);
        _cache[key] = new CacheEntry(result, node);

        while (_cache.Count > _cacheSize)
        {
            var oldest = _order.First!;
            _order.RemoveFirst();
            _cache.Remove(oldest.Value);
        }

        return result;
    }

    /// <summary>清空缓存；不清空调用方已经拿到的结果。</summary>
    public void Clear()
    {
        _cache.Clear();
        _order.Clear();
    }

    private TextLayoutResult Create(
        AnnotatedString text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection,
        Density density)
    {
        // 和 Compose 一样：先把可嵌套的 ParagraphStyle 范围压成首尾相接的段落，
        // 每段把段落字段合并进 TextStyle 后单独整形，再纵向堆叠。
        //
        // 默认段落样式故意保持“未指定”：我们的 TextStyle.Alignment 是非空枚举，
        // 无法区分“用户显式设为 Left”和“没有设过”。如果把 Left 当成显式默认值，
        // 嵌套的内层段落（未指定 TextAlign）会反过来覆盖外层的 Center，与 Compose 不同。
        // 未指定字段在 CreateParagraph 里回退到基础 TextStyle。
        var defaultParagraphStyle = new ParagraphStyle(
            TextAlign: null,
            LineHeight: style.LineHeight > 0 ? style.LineHeight : null);
        var ranges = text.NormalizedParagraphStyles(defaultParagraphStyle);

        ITextLayout layout;

        if (ranges.Count == 1)
        {
            layout = CreateParagraph(text, ranges[0], style, maxWidth, layoutDirection);
        }
        else
        {
            var chunks = new List<MultiParagraphLayout.ParagraphChunk>(ranges.Count);

            foreach (var range in ranges)
            {
                chunks.Add(new MultiParagraphLayout.ParagraphChunk(
                    range.Start,
                    range.End,
                    CreateParagraph(text, range, style, maxWidth, layoutDirection)));
            }

            layout = new MultiParagraphLayout(chunks, text.Length);
        }

        return new TextLayoutResult(text, style, layout, maxWidth, layoutDirection, density);
    }

    /// <summary>
    /// 整形一个已归一化的段落：丢掉段落范围样式（已经合并进 <paramref name="style"/>），
    /// 只把 span 样式和该段子串交给后端。
    /// </summary>
    private ITextLayout CreateParagraph(
        AnnotatedString text,
        AnnotatedRange<ParagraphStyle> range,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection)
    {
        var content = text.SubSequenceWithoutParagraphStyles(range.Start, range.End);

        var paragraphStyle = style with
        {
            Alignment = range.Item.TextAlign ?? style.Alignment,
            LineHeight = range.Item.LineHeight ?? style.LineHeight,
        };

        if (content.SpanStyles.Count == 0 && content.InlineContents.Count == 0)
        {
            // 没有 span/行内内容时保持旧路径，后端可以用更轻的 FormattedText。
            return _shaper.Create(content.Text, paragraphStyle, maxWidth, layoutDirection);
        }

        if (_shaper is IAnnotatedTextShaper annotated)
            return annotated.Create(content, paragraphStyle, maxWidth, layoutDirection);

        throw new NotSupportedException(
            $"文本后端 {_shaper.GetType().Name} 不支持带 span 或行内内容的 AnnotatedString；" +
            $"请实现 {nameof(IAnnotatedTextShaper)}。");
    }

    private readonly record struct MeasureKey(
        AnnotatedString Text,
        TextStyle Style,
        double MaxWidth,
        LayoutDirection LayoutDirection,
        Density Density);

    private sealed class CacheEntry
    {
        public CacheEntry(TextLayoutResult result, LinkedListNode<MeasureKey> node)
        {
            Result = result;
            Node = node;
        }

        public TextLayoutResult Result { get; }

        public LinkedListNode<MeasureKey> Node { get; }
    }
}
