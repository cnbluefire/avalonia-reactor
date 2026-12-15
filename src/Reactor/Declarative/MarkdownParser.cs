using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Reactor.Declarative;

/// <summary>Markdown 中间模型（块）。渲染层（MarkdownText）把块映射为声明元素树。</summary>
internal abstract record MdBlock;

/// <summary>段落。</summary>
internal sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;

/// <summary>ATX 标题（Level 1..6）。</summary>
internal sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;

/// <summary>列表项：行内内容 + 嵌套块（子列表等）。Checked 非空为任务列表项（true 已勾）。</summary>
internal sealed record MdListItem(IReadOnlyList<MdInline> Inlines, IReadOnlyList<MdBlock> Children, bool? Checked = null);

/// <summary>无序/有序列表。</summary>
internal sealed record MdListBlock(bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock;

/// <summary>引用块（内层块递归解析）。</summary>
internal sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;

/// <summary>代码块（围栏或缩进，原文逐行；Info 为围栏语言标记首词，无则 null）。</summary>
internal sealed record MdCodeBlock(string Text, string? Info = null) : MdBlock;

/// <summary>表格列对齐。</summary>
internal enum MdAlign
{
    Left,
    Center,
    Right,
}

/// <summary>表格：表头、列对齐、数据行（行 → 单元格 → 行内序列）。</summary>
internal sealed record MdTable(
    IReadOnlyList<IReadOnlyList<MdInline>> Headers,
    IReadOnlyList<MdAlign> Alignments,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<MdInline>>> Rows) : MdBlock;

/// <summary>分隔线。</summary>
internal sealed record MdThematicBreak() : MdBlock;

/// <summary>Markdown 行内中间模型。</summary>
internal abstract record MdInline;

internal sealed record MdText(string Text) : MdInline;

internal sealed record MdEmphasis(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdStrong(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdStrikethrough(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdHighlight(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdSuperscript(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdSubscript(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdCode(string Text) : MdInline;

internal sealed record MdLink(IReadOnlyList<MdInline> Children, string Url) : MdInline;

internal sealed record MdLineBreak() : MdInline;

/// <summary>
/// Markdown 子集解析器（块 + 行内），结构参考 CommunityToolkit Labs MarkdownTextBlock 的
/// Markdig 管线模型（块解析 → 行内解析 → 渲染映射），但不引入外部依赖：
/// 支持 ATX 标题、段落、围栏代码、无序/有序列表（含嵌套）、引用、分隔线；
/// 行内支持强调/加粗/删除线/行内代码/链接/自动链接/转义/硬换行与命名实体。
/// 表格与原始 HTML 不在子集内（按普通段落文本渲染）。
/// </summary>
internal static class MarkdownParser
{
    public static IReadOnlyList<MdBlock> Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n').ToList();
        var refs = CollectReferenceDefinitions(lines);
        return ParseBlocks(lines, refs);
    }

    /// <summary>收集链接引用定义（[label]: url），并从行流中摘除定义行（定义本身不渲染）。
    /// 围栏代码内的行不算定义；标题（url 后引号串）忽略。</summary>
    private static Dictionary<string, string> CollectReferenceDefinitions(List<string> lines)
    {
        var refs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inFence = false;
        var fenceTicks = 0;
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (TryFenceOpen(line, out var ticks))
            {
                if (!inFence)
                {
                    inFence = true;
                    fenceTicks = ticks;
                }
                else if (IsFenceClose(line, fenceTicks))
                {
                    inFence = false;
                }

                continue;
            }

            if (inFence)
                continue;
            if (TryParseLinkDefinition(line, out var label, out var url))
            {
                var key = NormalizeLabel(label);
                if (!refs.ContainsKey(key))
                    refs[key] = url;
                lines.RemoveAt(i);
            }
        }

        return refs;
    }

    private static bool TryParseLinkDefinition(string line, out string label, out string url)
    {
        label = string.Empty;
        url = string.Empty;
        var indent = LeadingSpaces(line);
        if (indent > 3 || indent >= line.Length || line[indent] != '[')
            return false;
        var close = line.IndexOf(']', indent + 1);
        if (close < 0 || close + 1 >= line.Length || line[close + 1] != ':')
            return false;
        label = line[(indent + 1)..close];
        if (label.Trim().Length == 0 || label.Length > 999)
            return false;
        var rest = line[(close + 2)..].TrimStart();
        if (rest.StartsWith('<'))
        {
            var gt = rest.IndexOf('>');
            if (gt <= 0)
                return false;
            url = rest[1..gt];
            return url.Length > 0;
        }

        var end = rest.IndexOfAny(new[] { ' ', '\t' });
        url = end >= 0 ? rest[..end] : rest;
        return url.Length > 0;
    }

    private static string NormalizeLabel(string label) =>
        string.Join(" ", label.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    // ---- 块解析 ---------------------------------------------------------

    private static IReadOnlyList<MdBlock> ParseBlocks(List<string> lines, IReadOnlyDictionary<string, string> refs)
    {
        var blocks = new List<MdBlock>();
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (IsBlank(line))
            {
                i++;
                continue;
            }

            // 围栏代码块（Info 为语言标记首词）
            if (TryFenceOpen(line, out var fenceTicks, out var fenceInfo))
            {
                var code = new StringBuilder();
                i++;
                while (i < lines.Count && !IsFenceClose(lines[i], fenceTicks))
                {
                    if (code.Length > 0)
                        code.Append('\n');
                    code.Append(lines[i]);
                    i++;
                }

                i++; // 关闭围栏（或 EOF）
                blocks.Add(new MdCodeBlock(code.ToString(), fenceInfo));
                continue;
            }

            // 缩进代码块（4 空格/Tab 起行，非段落续行语境）
            if (IsIndentedCodeLine(line))
            {
                var code = new StringBuilder();
                while (i < lines.Count && (IsIndentedCodeLine(lines[i]) || IsBlank(lines[i])))
                {
                    if (code.Length > 0)
                        code.Append('\n');
                    code.Append(IsBlank(lines[i]) ? string.Empty : StripIndent(lines[i]));
                    i++;
                }

                var text = code.ToString().TrimEnd('\n');
                blocks.Add(new MdCodeBlock(text));
                continue;
            }

            // ATX 标题
            if (TryHeading(line, out var level, out var headingText))
            {
                blocks.Add(new MdHeading(level, ParseInlines(headingText, refs)));
                i++;
                continue;
            }

            // 分隔线
            if (IsThematicBreak(line))
            {
                blocks.Add(new MdThematicBreak());
                i++;
                continue;
            }

            // 引用块：连续 > 行剥前缀后递归
            if (IsQuoteLine(line))
            {
                var inner = new List<string>();
                while (i < lines.Count && (IsQuoteLine(lines[i]) || (IsBlank(lines[i]) && i + 1 < lines.Count && IsQuoteLine(lines[i + 1]))))
                {
                    inner.Add(StripQuotePrefix(lines[i]));
                    i++;
                }

                blocks.Add(new MdQuote(ParseBlocks(inner, refs)));
                continue;
            }

            // 列表
            if (TryListStart(line, out _, out _))
            {
                blocks.Add(ParseList(lines, ref i, refs));
                continue;
            }

            // 表格（表头行 + 对齐分隔行）
            if (TryParseTable(lines, i, refs, out var table, out var tableConsumed))
            {
                blocks.Add(table);
                i += tableConsumed;
                continue;
            }

            // 段落（含 Setext 下划线标题）
            var paraLines = new List<string>();
            var setextLevel = 0;
            while (i < lines.Count && !IsBlank(lines[i]))
            {
                if (paraLines.Count > 0 && TrySetextUnderline(lines[i], out var lvl))
                {
                    setextLevel = lvl;
                    i++;
                    break;
                }

                if (IsBlockStart(lines[i]) || IsTableStart(lines, i))
                    break;
                paraLines.Add(lines[i]);
                i++;
            }

            if (setextLevel > 0)
                blocks.Add(new MdHeading(setextLevel, ParseParagraphInlines(paraLines, refs)));
            else if (paraLines.Count > 0)
                blocks.Add(new MdParagraph(ParseParagraphInlines(paraLines, refs)));
        }

        return blocks;
    }

    private static bool IsIndentedCodeLine(string line) =>
        line.StartsWith("    ", StringComparison.Ordinal) || line.StartsWith('\t');

    private static string StripIndent(string line) =>
        line.StartsWith('\t') ? line[1..] : line.Length >= 4 ? line[4..] : line.TrimStart(' ');

    private static bool TrySetextUnderline(string line, out int level)
    {
        level = 0;
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var rest = line[indent..].Trim();
        if (rest.Length == 0)
            return false;
        if (rest.All(c => c == '='))
        {
            level = 1;
            return true;
        }

        if (rest.All(c => c == '-'))
        {
            level = 2;
            return true;
        }

        return false;
    }

    private static bool IsTableStart(List<string> lines, int i) =>
        i + 1 < lines.Count && lines[i].Contains('|') && TrySplitTableRow(lines[i], out var head) && head.Count > 0 &&
        TrySplitTableRow(lines[i + 1], out var delim) && delim.Count == head.Count &&
        delim.All(IsDelimiterCell);

    private static bool IsDelimiterCell(string cell)
    {
        var t = cell.Trim();
        if (t.Length == 0)
            return false;
        var start = t[0] == ':' ? 1 : 0;
        var end = t[^1] == ':' && t.Length > 1 ? t.Length - 1 : t.Length;
        if (end <= start)
            return false;
        for (var k = start; k < end; k++)
        {
            if (t[k] != '-')
                return false;
        }

        return true;
    }

    private static bool TryParseTable(
        List<string> lines, int i, IReadOnlyDictionary<string, string> refs,
        out MdTable table, out int consumed)
    {
        table = null!;
        consumed = 0;
        if (!IsTableStart(lines, i))
            return false;
        TrySplitTableRow(lines[i], out var headCells);
        TrySplitTableRow(lines[i + 1], out var delimCells);
        var aligns = new List<MdAlign>(delimCells.Count);
        foreach (var cell in delimCells)
        {
            var t = cell.Trim();
            var left = t.StartsWith(':');
            var right = t.Length > 1 && t.EndsWith(':');
            aligns.Add(left && right ? MdAlign.Center : right ? MdAlign.Right : MdAlign.Left);
        }

        var headers = headCells.Select(c => (IReadOnlyList<MdInline>)ParseInlines(c.Trim(), refs)).ToList();
        var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>>();
        var j = i + 2;
        while (j < lines.Count && !IsBlank(lines[j]) && lines[j].Contains('|'))
        {
            TrySplitTableRow(lines[j], out var cells);
            var row = new List<IReadOnlyList<MdInline>>(aligns.Count);
            for (var c = 0; c < aligns.Count; c++)
                row.Add(ParseInlines(c < cells.Count ? cells[c].Trim() : string.Empty, refs));
            rows.Add(row);
            j++;
        }

        table = new MdTable(headers, aligns, rows);
        consumed = j - i;
        return true;
    }

    /// <summary>表格行拆分：去首尾竖线，按未转义且不在行内代码 span 内的 | 切分，\| 为字面竖线。</summary>
    private static bool TrySplitTableRow(string line, out List<string> cells)
    {
        cells = new List<string>();
        var t = line.Trim();
        if (t.Length == 0)
            return false;
        var buf = new StringBuilder();
        var inCode = false;
        for (var idx = 0; idx < t.Length; idx++)
        {
            var ch = t[idx];
            if (ch == '\\' && idx + 1 < t.Length && t[idx + 1] == '|')
            {
                buf.Append('|');
                idx++;
                continue;
            }

            if (ch == '`')
            {
                inCode = !inCode;
                buf.Append(ch);
                continue;
            }

            if (ch == '|' && !inCode)
            {
                cells.Add(buf.ToString());
                buf.Clear();
                continue;
            }

            buf.Append(ch);
        }

        cells.Add(buf.ToString());
        // 去掉首尾竖线造成的空首尾单元
        if (cells.Count > 0 && cells[0].Trim().Length == 0 && t.StartsWith('|'))
            cells.RemoveAt(0);
        if (cells.Count > 0 && cells[^1].Trim().Length == 0 && t.EndsWith('|') && !t.EndsWith("\\|", StringComparison.Ordinal))
            cells.RemoveAt(cells.Count - 1);
        return cells.Count > 0;
    }

    private static bool IsBlank(string line) => string.IsNullOrWhiteSpace(line);

    private static int LeadingSpaces(string line)
    {
        var n = 0;
        while (n < line.Length && line[n] == ' ')
            n++;
        return n;
    }

    private static bool TryFenceOpen(string line, out int ticks, out string? info)
    {
        ticks = 0;
        info = null;
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var pos = indent;
        while (pos < line.Length && line[pos] == '`')
            pos++;
        ticks = pos - indent;
        if (ticks < 3)
            return false;
        var rest = line[pos..].Trim();
        if (rest.Length > 0)
        {
            var end = rest.IndexOfAny(new[] { ' ', '\t' });
            info = end >= 0 ? rest[..end] : rest;
        }

        return true;
    }

    private static bool TryFenceOpen(string line, out int ticks) =>
        TryFenceOpen(line, out ticks, out _);

    private static bool IsFenceClose(string line, int ticks)
    {
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var pos = indent;
        while (pos < line.Length && line[pos] == '`')
            pos++;
        return pos - indent >= ticks && string.IsNullOrWhiteSpace(line[pos..]);
    }

    private static bool TryHeading(string line, out int level, out string text)
    {
        level = 0;
        text = string.Empty;
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var pos = indent;
        while (pos < line.Length && line[pos] == '#')
            pos++;
        level = pos - indent;
        if (level is < 1 or > 6)
            return false;
        if (pos < line.Length && line[pos] != ' ' && line[pos] != '\t')
            return false;
        var rest = line[pos..].Trim();
        // 行尾闭合 # 去除（# 前有空格时）
        rest = rest.TrimEnd();
        var tail = 0;
        while (tail < rest.Length && rest[rest.Length - 1 - tail] == '#')
            tail++;
        if (tail > 0 && tail < rest.Length && rest[rest.Length - 1 - tail] == ' ')
            rest = rest[..^(tail + 1)].TrimEnd();
        text = rest;
        return true;
    }

    private static bool IsThematicBreak(string line)
    {
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var ch = '\0';
        var count = 0;
        for (var i = indent; i < line.Length; i++)
        {
            var c = line[i];
            if (c == ' ' || c == '\t')
                continue;
            if (c is not ('-' or '*' or '_'))
                return false;
            if (ch == '\0')
                ch = c;
            if (c != ch)
                return false;
            count++;
        }

        return count >= 3;
    }

    private static bool IsQuoteLine(string line)
    {
        var indent = LeadingSpaces(line);
        return indent <= 3 && indent < line.Length && line[indent] == '>';
    }

    private static string StripQuotePrefix(string line)
    {
        var indent = LeadingSpaces(line);
        if (indent >= line.Length || line[indent] != '>')
            return string.Empty;
        var rest = line[(indent + 1)..];
        if (rest.StartsWith(' '))
            rest = rest[1..];
        return rest;
    }

    private readonly record struct ListMarker(bool Ordered, int Number, int ContentIndent, string Content);

    private static bool TryListStart(string line, out ListMarker marker, out int markerStart)
    {
        marker = default;
        markerStart = 0;
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var pos = indent;
        markerStart = pos;
        if (pos < line.Length && line[pos] is ('-' or '*' or '+'))
        {
            var after = pos + 1;
            if (after >= line.Length || (line[after] != ' ' && line[after] != '\t'))
                return false;
            var spaces = 0;
            while (after + spaces < line.Length && line[after + spaces] == ' ')
                spaces++;
            if (spaces is < 1 or > 4)
                spaces = 1;
            marker = new ListMarker(false, 0, pos + 1 + spaces, line[(pos + 1 + spaces)..]);
            return true;
        }

        var digits = 0;
        while (pos + digits < line.Length && char.IsDigit(line[pos + digits]))
            digits++;
        if (digits is < 1 or > 9 || pos + digits >= line.Length || line[pos + digits] is not ('.' or ')'))
            return false;
        var after2 = pos + digits + 1;
        if (after2 >= line.Length || (line[after2] != ' ' && line[after2] != '\t'))
            return false;
        var spaces2 = 0;
        while (after2 + spaces2 < line.Length && line[after2 + spaces2] == ' ')
            spaces2++;
        if (spaces2 is < 1 or > 4)
            spaces2 = 1;
        var number = int.Parse(line[pos..(pos + digits)]);
        marker = new ListMarker(true, number, pos + digits + 1 + spaces2, line[(pos + digits + 1 + spaces2)..]);
        return true;
    }

    private static MdListBlock ParseList(List<string> lines, ref int i, IReadOnlyDictionary<string, string> refs)
    {
        if (!TryListStart(lines[i], out var first, out var baseIndent))
            throw new InvalidOperationException("ParseList called without list start.");

        var ordered = first.Ordered;
        var start = first.Number;
        var items = new List<MdListItem>();

        while (i < lines.Count)
        {
            if (!TryListStart(lines[i], out var marker, out var indent) || marker.Ordered != ordered || indent > baseIndent + 1)
                break;

            var contentIndent = marker.ContentIndent;
            var itemLines = new List<string> { marker.Content };
            i++;

            while (i < lines.Count)
            {
                var next = lines[i];
                if (IsBlank(next))
                {
                    // 空行：若其后仍有缩进内容或同级列表项则保留在该项内（分段）
                    if (i + 1 < lines.Count && (TryListStart(lines[i + 1], out var ahead, out var aheadIndent) && ahead.Ordered == ordered && aheadIndent <= baseIndent + 1))
                        break;
                    if (i + 1 < lines.Count && !IsBlank(lines[i + 1]) && LeadingSpaces(lines[i + 1]) >= contentIndent)
                    {
                        itemLines.Add(string.Empty);
                        i++;
                        continue;
                    }

                    break;
                }

                if (TryListStart(next, out var nextMarker, out var nextIndent) && nextMarker.Ordered == ordered && nextIndent <= baseIndent + 1)
                    break;
                if (LeadingSpaces(next) >= contentIndent)
                {
                    itemLines.Add(next[contentIndent..]);
                    i++;
                    continue;
                }

                // 缩进不足的续行：宽松并入当前项（CommonMark 惰性续行）
                itemLines.Add(next);
                i++;
            }

            var itemBlocks = ParseBlocks(itemLines, refs);
            IReadOnlyList<MdInline> inlines = Array.Empty<MdInline>();
            var children = new List<MdBlock>();
            foreach (var block in itemBlocks)
            {
                if (block is MdParagraph paragraph && inlines.Count == 0 && children.Count == 0)
                    inlines = paragraph.Inlines;
                else
                    children.Add(block);
            }

            // 任务列表：首段行内以 [ ] / [x] 开头则剥标记记勾选态
            bool? taskChecked = null;
            if (inlines.Count > 0 && inlines[0] is MdText firstText)
            {
                var t = firstText.Text;
                if (t.StartsWith("[ ] ", StringComparison.Ordinal) || t == "[ ]")
                {
                    taskChecked = false;
                    inlines = StripFirstInlinePrefix(inlines, t.Length >= 4 ? 4 : t.Length);
                }
                else if (t.StartsWith("[x] ", StringComparison.Ordinal) || t.StartsWith("[X] ", StringComparison.Ordinal) ||
                         t.Equals("[x]", StringComparison.OrdinalIgnoreCase))
                {
                    taskChecked = true;
                    inlines = StripFirstInlinePrefix(inlines, t.Length >= 4 ? 4 : t.Length);
                }
            }

            items.Add(new MdListItem(inlines, children, taskChecked));
        }

        return new MdListBlock(ordered, start, items);
    }

    /// <summary>从行内序列首个文本块剥掉前 n 个字符（任务标记），剥空则移除该块。</summary>
    private static IReadOnlyList<MdInline> StripFirstInlinePrefix(IReadOnlyList<MdInline> inlines, int prefixLength)
    {
        var result = new List<MdInline>(inlines.Count);
        for (var idx = 0; idx < inlines.Count; idx++)
        {
            if (idx == 0 && inlines[idx] is MdText first)
            {
                var rest = first.Text.Length > prefixLength ? first.Text[prefixLength..] : string.Empty;
                if (rest.Length > 0)
                    result.Add(new MdText(rest));
                continue;
            }

            result.Add(inlines[idx]);
        }

        return result;
    }

    private static bool IsBlockStart(string line) =>
        TryFenceOpen(line, out _) || TryHeading(line, out _, out _) || IsThematicBreak(line) ||
        IsQuoteLine(line) || TryListStart(line, out _, out _);

    /// <summary>段落行 → 行内序列：行尾两空格/反斜杠为硬换行，其余行间为一个空格。</summary>
    private static IReadOnlyList<MdInline> ParseParagraphInlines(List<string> lines, IReadOnlyDictionary<string, string> refs)
    {
        var joined = new StringBuilder();
        for (var idx = 0; idx < lines.Count; idx++)
        {
            var raw = lines[idx];
            var hardSpaces = raw.EndsWith("  ", StringComparison.Ordinal);
            var hardSlash = !hardSpaces && raw.TrimEnd().EndsWith('\\');
            // 硬换行的两空格信号须原样保留给行内解析判定；软换行折叠行尾空白。
            // 分隔符只加在行间（末行不加，避免段落文本尾随空格）。
            joined.Append(hardSpaces ? raw : raw.TrimEnd());
            if (idx < lines.Count - 1)
                joined.Append(hardSpaces || hardSlash ? '\n' : ' ');
        }

        var text = joined.ToString();
        // 行尾反斜杠硬换行：把 "\ " 规范为只含 "\n" 前的反斜杠由行内解析按转义换行处理。
        return ParseInlines(text, refs);
    }

    // ---- 行内解析 -------------------------------------------------------

    private static IReadOnlyList<MdInline> ParseInlines(string text, IReadOnlyDictionary<string, string> refs) =>
        ParseInlineRange(text, 0, text.Length, refs);

    private static List<MdInline> ParseInlineRange(string s, int start, int end, IReadOnlyDictionary<string, string> refs)
    {
        var result = new List<MdInline>();
        var buf = new StringBuilder();

        void Flush()
        {
            if (buf.Length == 0)
                return;
            result.Add(new MdText(buf.ToString()));
            buf.Clear();
        }

        void TrimTrailingSpaces()
        {
            var len = buf.Length;
            while (len > 0 && buf[len - 1] == ' ')
                len--;
            buf.Length = len;
        }

        var i = start;
        while (i < end)
        {
            var c = s[i];

            switch (c)
            {
                case '\\' when i + 1 < end:
                {
                    var next = s[i + 1];
                    if (next == '\n')
                    {
                        TrimTrailingSpaces();
                        Flush();
                        result.Add(new MdLineBreak());
                        i += 2;
                    }
                    else if (IsAsciiPunctuation(next))
                    {
                        buf.Append(next);
                        i += 2;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '\n':
                {
                    // 段落拼接的硬换行标记：行尾两空格已在源中以空格保留在 buf 里。
                    var hard = buf.Length >= 2 && buf[buf.Length - 1] == ' ' && buf[buf.Length - 2] == ' ';
                    TrimTrailingSpaces();
                    Flush();
                    if (hard)
                        result.Add(new MdLineBreak());
                    else
                        buf.Append(' ');
                    i++;
                    continue;
                }
                case '`':
                {
                    var ticks = CountRun(s, i, end, '`');
                    var close = FindCodeClose(s, i + ticks, end, ticks);
                    if (close >= 0)
                    {
                        Flush();
                        var content = s[(i + ticks)..close].Replace('\n', ' ');
                        if (content.Length >= 2 && content[0] == ' ' && content[^1] == ' ' && content.Trim().Length > 0)
                            content = content[1..^1];
                        result.Add(new MdCode(content));
                        i = close + ticks;
                    }
                    else
                    {
                        buf.Append('`', ticks);
                        i += ticks;
                    }

                    continue;
                }
                case '!' when i + 1 < end && s[i + 1] == '[':
                {
                    if (TryParseLink(s, i + 1, end, out var imageText, out _, out var afterImage) ||
                        TryParseReferenceLink(s, i + 1, end, refs, out imageText, out _, out afterImage))
                    {
                        // 图片：渲染层以替代文本呈现（无图床加载面），保留 alt 文本。
                        Flush();
                        result.Add(new MdText(imageText));
                        i = afterImage;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '[':
                {
                    if (TryParseLink(s, i, end, out var linkText, out var url, out var after) ||
                        TryParseReferenceLink(s, i, end, refs, out linkText, out url, out after))
                    {
                        Flush();
                        result.Add(new MdLink(ParseInlineRange(linkText, 0, linkText.Length, refs), url));
                        i = after;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '<':
                {
                    if (TryParseAngleLink(s, i, end, out var angleText, out var angleUrl, out var afterAngle))
                    {
                        Flush();
                        result.Add(new MdLink(new MdInline[] { new MdText(angleText) }, angleUrl));
                        i = afterAngle;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '=' when i + 1 < end && s[i + 1] == '=':
                {
                    var close = FindClosingDelimiter(s, i + 2, end, "==");
                    if (close > i + 2)
                    {
                        Flush();
                        result.Add(new MdHighlight(ParseInlineRange(s, i + 2, close, refs)));
                        i = close + 2;
                    }
                    else
                    {
                        buf.Append("==");
                        i += 2;
                    }

                    continue;
                }
                case '^':
                {
                    var close = FindClosingDelimiter(s, i + 1, end, "^");
                    if (close > i + 1 && !HasWhitespace(s, i + 1, close))
                    {
                        Flush();
                        result.Add(new MdSuperscript(ParseInlineRange(s, i + 1, close, refs)));
                        i = close + 1;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '~' when i + 1 < end && s[i + 1] == '~':
                {
                    var close = FindClosingDelimiter(s, i + 2, end, "~~");
                    if (close > i + 2)
                    {
                        Flush();
                        result.Add(new MdStrikethrough(ParseInlineRange(s, i + 2, close, refs)));
                        i = close + 2;
                    }
                    else
                    {
                        buf.Append("~~");
                        i += 2;
                    }

                    continue;
                }
                case '~':
                {
                    var close = FindClosingDelimiter(s, i + 1, end, "~");
                    if (close > i + 1 && !HasWhitespace(s, i + 1, close))
                    {
                        Flush();
                        result.Add(new MdSubscript(ParseInlineRange(s, i + 1, close, refs)));
                        i = close + 1;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '*' or '_':
                {
                    if (TryParseEmphasis(s, i, end, c, refs, out var inline, out var afterEm))
                    {
                        Flush();
                        result.Add(inline);
                        i = afterEm;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                case '&':
                {
                    if (TryDecodeEntity(s, i, end, out var decoded, out var consumed))
                    {
                        buf.Append(decoded);
                        i += consumed;
                    }
                    else
                    {
                        buf.Append(c);
                        i++;
                    }

                    continue;
                }
                default:
                {
                    // 自动链接（词首 http(s):// 或 www.）
                    if ((i == start || s[i - 1] is ' ' or '\n' or '(') &&
                        TryParseAutoLink(s, i, end, out var autoUrl, out var afterAuto))
                    {
                        Flush();
                        result.Add(new MdLink(new MdInline[] { new MdText(autoUrl) }, autoUrl.StartsWith("www.", StringComparison.Ordinal) ? "https://" + autoUrl : autoUrl));
                        i = afterAuto;
                        continue;
                    }

                    buf.Append(c);
                    i++;
                    continue;
                }
            }
        }

        Flush();
        return result;
    }

    private static bool IsAsciiPunctuation(char c) =>
        c is '!' or '"' or '#' or '$' or '%' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or '-' or '.' or '/' or ':' or ';' or '<' or '=' or '>' or '?' or '@' or '[' or '\\' or ']' or '^' or '_' or '`' or '{' or '|' or '}' or '~';

    private static int CountRun(string s, int start, int end, char ch)
    {
        var n = 0;
        while (start + n < end && s[start + n] == ch)
            n++;
        return n;
    }

    private static int FindCodeClose(string s, int start, int end, int ticks)
    {
        var i = start;
        while (i < end)
        {
            if (s[i] == '`')
            {
                var n = CountRun(s, i, end, '`');
                if (n == ticks)
                    return i;
                i += n;
            }
            else
            {
                i++;
            }
        }

        return -1;
    }

    private static bool TryParseLink(string s, int openBracket, int end, out string text, out string url, out int after)
    {
        text = string.Empty;
        url = string.Empty;
        after = -1;
        var depth = 0;
        var i = openBracket;
        while (i < end)
        {
            if (s[i] == '\\' && i + 1 < end)
            {
                i += 2;
                continue;
            }

            if (s[i] == '[')
                depth++;
            else if (s[i] == ']')
            {
                depth--;
                if (depth == 0)
                    break;
            }

            i++;
        }

        if (i >= end || depth != 0)
            return false;
        var closeBracket = i;
        if (closeBracket + 1 >= end || s[closeBracket + 1] != '(')
            return false;
        var closeParen = s.IndexOf(')', closeBracket + 2, end - closeBracket - 2);
        if (closeParen < 0)
            return false;
        var inside = s[(closeBracket + 2)..closeParen].Trim();
        var urlEnd = inside.IndexOfAny(new[] { ' ', '\t', '"' });
        url = urlEnd >= 0 ? inside[..urlEnd] : inside;
        text = s[(openBracket + 1)..closeBracket];
        after = closeParen + 1;
        return true;
    }

    /// <summary>引用式链接：[text][label]、[text][]（标签=文本）、[label] 简写。inline 形式已失败时才走这里。</summary>
    private static bool TryParseReferenceLink(
        string s, int openBracket, int end, IReadOnlyDictionary<string, string> refs,
        out string text, out string url, out int after)
    {
        text = string.Empty;
        url = string.Empty;
        after = -1;
        var depth = 0;
        var i = openBracket;
        while (i < end)
        {
            if (s[i] == '\\' && i + 1 < end)
            {
                i += 2;
                continue;
            }

            if (s[i] == '[')
                depth++;
            else if (s[i] == ']')
            {
                depth--;
                if (depth == 0)
                    break;
            }

            i++;
        }

        if (i >= end || depth != 0)
            return false;
        var closeBracket = i;
        text = s[(openBracket + 1)..closeBracket];
        if (closeBracket + 1 < end && s[closeBracket + 1] == '[')
        {
            var labelClose = s.IndexOf(']', closeBracket + 2, end - closeBracket - 2);
            if (labelClose < 0)
                return false;
            var label = s[(closeBracket + 2)..labelClose];
            if (label.Trim().Length == 0)
                label = text;
            if (!refs.TryGetValue(NormalizeLabel(label), out var foundUrl))
                return false;
            url = foundUrl;
            after = labelClose + 1;
            return true;
        }

        if (!refs.TryGetValue(NormalizeLabel(text), out var shortcutUrl))
            return false;
        url = shortcutUrl;
        after = closeBracket + 1;
        return true;
    }

    /// <summary>角括号自动链接：&lt;scheme:...&gt; 或 &lt;邮箱&gt;。</summary>
    private static bool TryParseAngleLink(string s, int i, int end, out string display, out string url, out int after)
    {
        display = string.Empty;
        url = string.Empty;
        after = -1;
        var close = s.IndexOf('>', i + 1, end - i - 1);
        if (close < 0)
            return false;
        var content = s[(i + 1)..close];
        if (content.Length == 0 || content.Any(char.IsWhiteSpace))
            return false;
        var colon = content.IndexOf(':');
        if (colon is >= 2 and <= 32 && char.IsLetter(content[0]) &&
            content[..colon].All(ch => char.IsLetterOrDigit(ch) || ch is '+' or '-' or '.'))
        {
            display = content;
            url = content;
            after = close + 1;
            return true;
        }

        var at = content.IndexOf('@');
        if (at > 0 && at < content.Length - 1 && content.IndexOf('@', at + 1) < 0 && content.Contains('.'))
        {
            display = content;
            url = "mailto:" + content;
            after = close + 1;
            return true;
        }

        return false;
    }

    private static bool HasWhitespace(string s, int start, int end)
    {
        for (var k = start; k < end; k++)
        {
            if (char.IsWhiteSpace(s[k]))
                return true;
        }

        return false;
    }

    private static bool TryParseEmphasis(string s, int i, int end, char delim, IReadOnlyDictionary<string, string> refs, out MdInline inline, out int after)
    {
        inline = null!;
        after = -1;
        var run = CountRun(s, i, end, delim);
        if (run == 0)
            return false;

        // 下划线词内不强调（CommonMark flanking 简化）：前面是字母数字时不开。
        if (delim == '_' && i > 0 && char.IsLetterOrDigit(s[i - 1]))
            return false;
        // 开定界后不能是空白/行尾。
        if (i + run >= end || char.IsWhiteSpace(s[i + run]))
            return false;

        // 先试强（2），再试弱（1）；3 连按强+弱嵌套。
        if (run >= 2)
        {
            var close = FindClosingDelimiter(s, i + 2, end, new string(delim, 2));
            if (close > i + 2 && !char.IsWhiteSpace(s[close - 1]))
            {
                if (run >= 3)
                {
                    var close3 = FindClosingDelimiter(s, i + 3, end, new string(delim, 3));
                    if (close3 > i + 3 && !char.IsWhiteSpace(s[close3 - 1]))
                    {
                        inline = new MdStrong(new MdInline[] { new MdEmphasis(ParseInlineRange(s, i + 3, close3, refs)) });
                        after = close3 + 3;
                        return true;
                    }
                }

                inline = new MdStrong(ParseInlineRange(s, i + 2, close, refs));
                after = close + 2;
                return true;
            }
        }

        var close1 = FindClosingDelimiter(s, i + 1, end, delim.ToString());
        if (close1 > i + 1 && !char.IsWhiteSpace(s[close1 - 1]) &&
            (delim != '_' || close1 + 1 >= end || !char.IsLetterOrDigit(s[close1 + 1])))
        {
            inline = new MdEmphasis(ParseInlineRange(s, i + 1, close1, refs));
            after = close1 + 1;
            return true;
        }

        return false;
    }

    private static int FindClosingDelimiter(string s, int start, int end, string delimiter)
    {
        var i = start;
        while (i < end)
        {
            if (s[i] == '\\' && i + 1 < end)
            {
                i += 2;
                continue;
            }

            if (s[i] == '`')
            {
                var ticks = CountRun(s, i, end, '`');
                var close = FindCodeClose(s, i + ticks, end, ticks);
                i = close >= 0 ? close + ticks : i + ticks;
                continue;
            }

            if (i + delimiter.Length <= end && string.CompareOrdinal(s, i, delimiter, 0, delimiter.Length) == 0)
                return i;
            i++;
        }

        return -1;
    }

    private static bool TryParseAutoLink(string s, int i, int end, out string url, out int after)
    {
        url = string.Empty;
        after = -1;
        var matched = s.AsSpan(i, end - i).StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                      s.AsSpan(i, end - i).StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                      s.AsSpan(i, end - i).StartsWith("www.", StringComparison.OrdinalIgnoreCase);
        if (!matched)
            return false;

        var j = i;
        while (j < end && !char.IsWhiteSpace(s[j]) && s[j] != '<' && s[j] != '>')
            j++;
        var len = j - i;
        while (len > 0 && ".,;:!?".IndexOf(s[i + len - 1]) >= 0)
            len--;
        while (len > 1 && s[i + len - 1] == ')')
        {
            var opens = 0;
            var closes = 0;
            for (var k = i; k < i + len; k++)
            {
                if (s[k] == '(')
                    opens++;
                else if (s[k] == ')')
                    closes++;
            }

            if (closes <= opens)
                break;
            len--;
        }

        if (len <= 0)
            return false;
        url = s[i..(i + len)];
        after = i + len;
        return true;
    }

    private static bool TryDecodeEntity(string s, int i, int end, out string decoded, out int consumed)
    {
        decoded = string.Empty;
        consumed = 0;
        var semi = s.IndexOf(';', i, Math.Min(34, end - i));
        if (semi < 0)
            return false;
        var entity = s[(i + 1)..semi];
        decoded = entity switch
        {
            "amp" => "&",
            "lt" => "<",
            "gt" => ">",
            "quot" => "\"",
            "apos" => "'",
            "nbsp" => "\u00A0",
            _ => string.Empty,
        };
        if (decoded.Length == 0 && entity.StartsWith('#'))
        {
            var numPart = entity[1..];
            int code;
            var ok = numPart.StartsWith('x') || numPart.StartsWith('X')
                ? int.TryParse(numPart[1..], System.Globalization.NumberStyles.HexNumber, null, out code)
                : int.TryParse(numPart, out code);
            if (ok && code > 0 && code <= 0x10FFFF)
                decoded = char.ConvertFromUtf32(code);
        }

        if (decoded.Length == 0)
        {
            // 其余具名实体走平台 HTML 解码表（&copy; 等）；未知实体原样返回含 & 前缀串，视为未解码。
            var htmlDecoded = System.Net.WebUtility.HtmlDecode($"&{entity};");
            if (htmlDecoded.Length > 0 && htmlDecoded[0] != '&')
                decoded = htmlDecoded;
        }

        if (decoded.Length == 0)
            return false;
        consumed = semi - i + 1;
        return true;
    }
}
