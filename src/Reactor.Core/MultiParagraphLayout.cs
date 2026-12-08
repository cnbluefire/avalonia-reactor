using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 多段文本布局。对应 Compose 的 <c>MultiParagraph</c> 的“纵向堆叠”部分。
///
/// 一个 <see cref="AnnotatedString"/> 里的 <see cref="ParagraphStyle"/> 范围会把文本切成
/// 若干段；每段各自整形、各自断行，然后在纵向依次堆叠。本类只负责：
/// <list type="bullet">
///   <item>把每段的高度累加成总高度；</item>
///   <item>把总行号映射到“第几段、段内第几行”；</item>
///   <item>把总 offset 映射到段内 offset，并把查询结果的 y 坐标加上该段的顶边。</item>
/// </list>
///
/// 它不解析字形、不决定断行；这些都留在每个单段 <see cref="ITextLayout"/> 里。
/// 单段文本不会走到这里，<see cref="TextMeasurer"/> 会直接返回那一段的布局。
/// </summary>
internal sealed class MultiParagraphLayout : ITextLayout, ITextLayoutRangeQuery
{
    /// <summary>一段文本和它的单段整形结果；Start/End 是原文本中的全局范围。</summary>
    internal readonly record struct ParagraphChunk(int Start, int End, ITextLayout Layout);

    private readonly PlacedChunk[] _chunks;
    private readonly int _textLength;
    private readonly Size _size;
    private readonly int _lineCount;
    private readonly bool _queryable;
    private readonly bool _rangeQueryable;

    internal MultiParagraphLayout(IReadOnlyList<ParagraphChunk> chunks, int textLength)
    {
        ArgumentNullException.ThrowIfNull(chunks);

        if (chunks.Count == 0)
            throw new ArgumentException("多段布局至少需要一段。", nameof(chunks));

        _textLength = textLength;
        _chunks = new PlacedChunk[chunks.Count];

        var top = 0.0;
        var width = 0.0;
        var startLine = 0;
        var queryable = true;
        var rangeQueryable = true;

        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            var height = chunk.Layout.Size.Height;

            int lineCount;
            if (chunk.Layout is ITextLayoutQuery query)
            {
                lineCount = query.LineCount;
            }
            else
            {
                // 只要有一段不能回答行查询，整个多段布局的行号就是不可信的。
                queryable = false;
                lineCount = 0;
            }

            if (chunk.Layout is not ITextLayoutRangeQuery)
                rangeQueryable = false;

            _chunks[i] = new PlacedChunk(
                chunk,
                top,
                top + height,
                startLine,
                lineCount);

            top += height;
            startLine += lineCount;
            width = Math.Max(width, chunk.Layout.Size.Width);
        }

        _size = new Size(width, top);
        _lineCount = startLine;
        _queryable = queryable;
        _rangeQueryable = rangeQueryable;
    }

    public Size Size => _size;

    /// <summary>首段第一行的基线；首段顶边就是整段布局的顶边。</summary>
    public double Baseline =>
        _chunks.Length == 0 ? 0 : _chunks[0].Source.Layout.Baseline;

    public void Draw(ITextDrawingContext context, Point origin, Color color)
    {
        foreach (var chunk in _chunks)
        {
            chunk.Source.Layout.Draw(
                context,
                new Point(origin.X, origin.Y + chunk.Top),
                color);
        }
    }

    // ---- ITextLayoutQuery -------------------------------------------------

    public int LineCount
    {
        get
        {
            EnsureQueryable();
            return _lineCount;
        }
    }

    public int GetLineStart(int lineIndex)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return chunk.Source.Start + QueryOf(chunk).GetLineStart(localLine);
    }

    public int GetLineEnd(int lineIndex, bool visibleEnd = false)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return chunk.Source.Start + QueryOf(chunk).GetLineEnd(localLine, visibleEnd);
    }

    public double GetLineTop(int lineIndex)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return chunk.Top + QueryOf(chunk).GetLineTop(localLine);
    }

    public double GetLineBottom(int lineIndex)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return chunk.Top + QueryOf(chunk).GetLineBottom(localLine);
    }

    public double GetLineBaseline(int lineIndex)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return chunk.Top + QueryOf(chunk).GetLineBaseline(localLine);
    }

    public double GetLineLeft(int lineIndex)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return QueryOf(chunk).GetLineLeft(localLine);
    }

    public double GetLineRight(int lineIndex)
    {
        var (chunk, localLine) = FindLine(lineIndex);
        return QueryOf(chunk).GetLineRight(localLine);
    }

    public int GetLineForOffset(int offset)
    {
        EnsureQueryable();

        if (offset <= 0)
            return 0;

        if (offset >= _textLength)
        {
            // 和 Compose 一样：文本末尾归最后一段，段内 offset 取该段长度。
            var last = _chunks[^1];
            var local = last.Source.End - last.Source.Start;
            return last.StartLine + QueryOf(last).GetLineForOffset(local);
        }

        var chunk = FindChunkAtOffset(offset);
        return chunk.StartLine + QueryOf(chunk).GetLineForOffset(offset - chunk.Source.Start);
    }

    public int GetLineForVerticalPosition(double vertical)
    {
        EnsureQueryable();

        var chunk = FindChunkAtY(vertical);
        if (chunk.Source.Start == chunk.Source.End)
            return chunk.StartLine;

        return chunk.StartLine + QueryOf(chunk).GetLineForVerticalPosition(vertical - chunk.Top);
    }

    public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true)
    {
        EnsureQueryable();
        ValidateOffset(offset);

        var chunk = offset >= _textLength ? _chunks[^1] : FindChunkAtOffset(offset);
        var local = Math.Clamp(
            offset - chunk.Source.Start,
            0,
            chunk.Source.End - chunk.Source.Start);

        return QueryOf(chunk).GetHorizontalPosition(local, usePrimaryDirection);
    }

    public int GetOffsetForPosition(Point position)
    {
        EnsureQueryable();

        var chunk = FindChunkAtY(position.Y);
        if (chunk.Source.Start == chunk.Source.End)
            return chunk.Source.Start;

        var local = QueryOf(chunk).GetOffsetForPosition(
            new Point(position.X, position.Y - chunk.Top));

        return chunk.Source.Start + Math.Clamp(
            local,
            0,
            chunk.Source.End - chunk.Source.Start);
    }

    public Rect GetBoundingBox(int offset)
    {
        EnsureQueryable();
        ValidateOffset(offset);

        if (offset >= _textLength)
        {
            // 文本末尾退化为最后一段末尾的光标矩形，和 Compose 一致。
            var last = _chunks[^1];
            var rect = QueryOf(last).GetCursorRect(last.Source.End - last.Source.Start);
            return Translate(rect, last.Top);
        }

        var chunk = FindChunkAtOffset(offset);
        return Translate(
            QueryOf(chunk).GetBoundingBox(offset - chunk.Source.Start),
            chunk.Top);
    }

    public Rect GetCursorRect(int offset)
    {
        EnsureQueryable();
        ValidateOffset(offset);

        var chunk = offset >= _textLength ? _chunks[^1] : FindChunkAtOffset(offset);
        var local = Math.Clamp(
            offset - chunk.Source.Start,
            0,
            chunk.Source.End - chunk.Source.Start);

        return Translate(QueryOf(chunk).GetCursorRect(local), chunk.Top);
    }

    // ---- ITextLayoutRangeQuery -------------------------------------------

    public TextRange GetWordBoundary(int offset)
    {
        EnsureRangeQueryable();
        ValidateOffset(offset);

        var chunk = offset >= _textLength ? _chunks[^1] : FindChunkAtOffset(offset);
        var local = Math.Clamp(
            offset - chunk.Source.Start,
            0,
            chunk.Source.End - chunk.Source.Start);

        var word = RangeQueryOf(chunk).GetWordBoundary(local).Normalized;

        var start = Math.Clamp(
            chunk.Source.Start + word.Min,
            chunk.Source.Start,
            chunk.Source.End);
        var end = Math.Clamp(
            chunk.Source.Start + word.Max,
            chunk.Source.Start,
            chunk.Source.End);

        return new TextRange(start, end);
    }

    public IReadOnlyList<Rect> FillBoundingBoxes(TextRange range, bool clip = true)
    {
        EnsureRangeQueryable();

        range = range.Normalized;
        ValidateOffset(range.Min);
        ValidateOffset(range.Max);

        if (range.Collapsed)
            return Array.Empty<Rect>();

        var boxes = new List<Rect>();

        foreach (var chunk in _chunks)
        {
            var from = Math.Max(chunk.Source.Start, range.Min);
            var to = Math.Min(chunk.Source.End, range.Max);

            if (to <= from)
                continue;

            var localRange = new TextRange(from - chunk.Source.Start, to - chunk.Source.Start);

            foreach (var box in RangeQueryOf(chunk).FillBoundingBoxes(localRange, clip: false))
            {
                boxes.Add(new Rect(
                    box.X,
                    box.Y + chunk.Top,
                    box.Width,
                    box.Height));
            }
        }

        var merged = TextRangeGeometry.MergeBoundingBoxes(boxes);

        if (!clip)
            return merged;

        var layoutBounds = new Rect(0, 0, _size.Width, _size.Height);
        var clipped = new List<Rect>(merged.Count);

        foreach (var box in merged)
        {
            var intersection = box.Intersect(layoutBounds);
            if (!intersection.IsEmpty)
                clipped.Add(intersection);
        }

        return clipped;
    }

    // ---- 查找与映射 -------------------------------------------------------

    private (PlacedChunk Chunk, int LocalLine) FindLine(int lineIndex)
    {
        EnsureQueryable();

        if (lineIndex < 0 || lineIndex >= _lineCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lineIndex),
                lineIndex,
                $"行索引必须在 [0, {_lineCount}) 内。");
        }

        foreach (var chunk in _chunks)
        {
            if (lineIndex >= chunk.StartLine &&
                lineIndex < chunk.StartLine + chunk.LineCount)
            {
                return (chunk, lineIndex - chunk.StartLine);
            }
        }

        throw new InvalidOperationException($"找不到行 {lineIndex} 对应的段落。");
    }

    private PlacedChunk FindChunkAtOffset(int offset)
    {
        // 段落范围首尾相接且半开区间 [Start, End)；走到这里 offset 一定在 [0, Length) 内。
        foreach (var chunk in _chunks)
        {
            if (chunk.Source.Start <= offset && offset < chunk.Source.End)
                return chunk;
        }

        throw new ArgumentOutOfRangeException(
            nameof(offset),
            offset,
            "offset 不在任何段落范围内。");
    }

    private PlacedChunk FindChunkAtY(double y)
    {
        if (y <= 0)
            return _chunks[0];

        if (y >= _chunks[^1].Bottom)
            return _chunks[^1];

        foreach (var chunk in _chunks)
        {
            if (y < chunk.Bottom)
                return chunk;
        }

        return _chunks[^1];
    }

    private static Rect Translate(Rect rect, double top) =>
        new(rect.X, rect.Y + top, rect.Width, rect.Height);

    private void ValidateOffset(int offset)
    {
        if (offset < 0 || offset > _textLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(offset),
                offset,
                $"offset 必须在 [0, {_textLength}] 内。");
        }
    }

    private void EnsureQueryable()
    {
        if (!_queryable)
        {
            throw new NotSupportedException(
                "多段文本中至少有一段的后端不支持 ITextLayoutQuery；" +
                "无法回答行号或坐标查询。");
        }
    }

    private void EnsureRangeQueryable()
    {
        EnsureQueryable();

        if (!_rangeQueryable)
        {
            throw new NotSupportedException(
                "多段文本中至少有一段的后端不支持 ITextLayoutRangeQuery；" +
                "无法回答单词边界或范围几何查询。");
        }
    }

    private static ITextLayoutQuery QueryOf(PlacedChunk chunk) =>
        chunk.Source.Layout as ITextLayoutQuery
        ?? throw new NotSupportedException(
            $"段落布局 {chunk.Source.Layout.GetType().Name} 不支持 {nameof(ITextLayoutQuery)}。");

    private static ITextLayoutRangeQuery RangeQueryOf(PlacedChunk chunk) =>
        chunk.Source.Layout as ITextLayoutRangeQuery
        ?? throw new NotSupportedException(
            $"段落布局 {chunk.Source.Layout.GetType().Name} 不支持 {nameof(ITextLayoutRangeQuery)}。");

    /// <summary>一段在纵向上的落位结果：顶/底边、起始行号和行数。</summary>
    private readonly record struct PlacedChunk(
        ParagraphChunk Source,
        double Top,
        double Bottom,
        int StartLine,
        int LineCount);
}
