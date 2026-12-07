using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 一次文本测量的结果。对应 Compose 的 <c>TextLayoutResult</c> 子集：
/// 只暴露文本、样式、尺寸、首行基线和后端布局对象。
///
/// Compose 还提供 offset ↔ 坐标、行索引、溢出等查询；当前后端没有这些信息，
/// 所以不在这里伪造，等 <see cref="ITextLayout"/> 扩展后再加。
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
        // 当前子集只支持整段段落样式；分段需要后端按段拆分 TextLayout。
        if (text.ParagraphStyles.Count > 1 ||
            (text.ParagraphStyles.Count == 1 &&
             (text.ParagraphStyles[0].Start != 0 || text.ParagraphStyles[0].End != text.Length)))
        {
            throw new NotSupportedException(
                "AnnotatedString 子集只支持覆盖整段文本的 ParagraphStyle。");
        }

        ITextLayout layout;

        if (text.SpanStyles.Count == 0 && text.ParagraphStyles.Count == 0)
        {
            // 没有 span 时保持旧路径，后端可以用更轻的 FormattedText。
            layout = _shaper.Create(text.Text, style, maxWidth);
        }
        else if (_shaper is IAnnotatedTextShaper annotated)
        {
            layout = annotated.Create(text, style, maxWidth);
        }
        else
        {
            throw new NotSupportedException(
                $"文本后端 {_shaper.GetType().Name} 不支持带 span 的 AnnotatedString；" +
                $"请实现 {nameof(IAnnotatedTextShaper)}。");
        }

        return new TextLayoutResult(text, style, layout, maxWidth, layoutDirection, density);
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
