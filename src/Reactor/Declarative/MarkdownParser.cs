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

/// <summary>列表项：行内内容 + 嵌套块（子列表等）。</summary>
internal sealed record MdListItem(IReadOnlyList<MdInline> Inlines, IReadOnlyList<MdBlock> Children);

/// <summary>无序/有序列表。</summary>
internal sealed record MdListBlock(bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock;

/// <summary>引用块（内层块递归解析）。</summary>
internal sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;

/// <summary>围栏代码块（原文逐行）。</summary>
internal sealed record MdCodeBlock(string Text) : MdBlock;

/// <summary>分隔线。</summary>
internal sealed record MdThematicBreak() : MdBlock;

/// <summary>Markdown 行内中间模型。</summary>
internal abstract record MdInline;

internal sealed record MdText(string Text) : MdInline;

internal sealed record MdEmphasis(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdStrong(IReadOnlyList<MdInline> Children) : MdInline;

internal sealed record MdStrikethrough(IReadOnlyList<MdInline> Children) : MdInline;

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
        return ParseBlocks(normalized.Split('\n').ToList());
    }

    // ---- 块解析 ---------------------------------------------------------

    private static IReadOnlyList<MdBlock> ParseBlocks(List<string> lines)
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

            // 围栏代码块
            if (TryFenceOpen(line, out var fenceTicks))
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
                blocks.Add(new MdCodeBlock(code.ToString()));
                continue;
            }

            // ATX 标题
            if (TryHeading(line, out var level, out var headingText))
            {
                blocks.Add(new MdHeading(level, ParseInlines(headingText)));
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

                blocks.Add(new MdQuote(ParseBlocks(inner)));
                continue;
            }

            // 列表
            if (TryListStart(line, out _, out _))
            {
                blocks.Add(ParseList(lines, ref i));
                continue;
            }

            // 段落：收集到空行或下一个块起始
            var paraLines = new List<string>();
            while (i < lines.Count && !IsBlank(lines[i]) && !IsBlockStart(lines[i]))
            {
                paraLines.Add(lines[i]);
                i++;
            }

            if (paraLines.Count > 0)
                blocks.Add(new MdParagraph(ParseParagraphInlines(paraLines)));
        }

        return blocks;
    }

    private static bool IsBlank(string line) => string.IsNullOrWhiteSpace(line);

    private static int LeadingSpaces(string line)
    {
        var n = 0;
        while (n < line.Length && line[n] == ' ')
            n++;
        return n;
    }

    private static bool TryFenceOpen(string line, out int ticks)
    {
        ticks = 0;
        var indent = LeadingSpaces(line);
        if (indent > 3)
            return false;
        var pos = indent;
        while (pos < line.Length && line[pos] == '`')
            pos++;
        ticks = pos - indent;
        return ticks >= 3;
    }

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

    private static MdListBlock ParseList(List<string> lines, ref int i)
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

            var itemBlocks = ParseBlocks(itemLines);
            IReadOnlyList<MdInline> inlines = Array.Empty<MdInline>();
            var children = new List<MdBlock>();
            foreach (var block in itemBlocks)
            {
                if (block is MdParagraph paragraph && inlines.Count == 0 && children.Count == 0)
                    inlines = paragraph.Inlines;
                else
                    children.Add(block);
            }

            items.Add(new MdListItem(inlines, children));
        }

        return new MdListBlock(ordered, start, items);
    }

    private static bool IsBlockStart(string line) =>
        TryFenceOpen(line, out _) || TryHeading(line, out _, out _) || IsThematicBreak(line) ||
        IsQuoteLine(line) || TryListStart(line, out _, out _);

    /// <summary>段落行 → 行内序列：行尾两空格/反斜杠为硬换行，其余行间为一个空格。</summary>
    private static IReadOnlyList<MdInline> ParseParagraphInlines(List<string> lines)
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
        return ParseInlines(text);
    }

    // ---- 行内解析 -------------------------------------------------------

    private static IReadOnlyList<MdInline> ParseInlines(string text) =>
        ParseInlineRange(text, 0, text.Length);

    private static List<MdInline> ParseInlineRange(string s, int start, int end)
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
                    if (TryParseLink(s, i + 1, end, out var imageText, out _, out var afterImage))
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
                    if (TryParseLink(s, i, end, out var linkText, out var url, out var after))
                    {
                        Flush();
                        result.Add(new MdLink(ParseInlineRange(linkText, 0, linkText.Length), url));
                        i = after;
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
                        result.Add(new MdStrikethrough(ParseInlineRange(s, i + 2, close)));
                        i = close + 2;
                    }
                    else
                    {
                        buf.Append("~~");
                        i += 2;
                    }

                    continue;
                }
                case '*' or '_':
                {
                    if (TryParseEmphasis(s, i, end, c, out var inline, out var afterEm))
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

    private static bool TryParseEmphasis(string s, int i, int end, char delim, out MdInline inline, out int after)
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
                        inline = new MdStrong(new MdInline[] { new MdEmphasis(ParseInlineRange(s, i + 3, close3)) });
                        after = close3 + 3;
                        return true;
                    }
                }

                inline = new MdStrong(ParseInlineRange(s, i + 2, close));
                after = close + 2;
                return true;
            }
        }

        var close1 = FindClosingDelimiter(s, i + 1, end, delim.ToString());
        if (close1 > i + 1 && !char.IsWhiteSpace(s[close1 - 1]) &&
            (delim != '_' || close1 + 1 >= end || !char.IsLetterOrDigit(s[close1 + 1])))
        {
            inline = new MdEmphasis(ParseInlineRange(s, i + 1, close1));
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
        var semi = s.IndexOf(';', i, Math.Min(10, end - i));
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
            return false;
        consumed = semi - i + 1;
        return true;
    }
}
