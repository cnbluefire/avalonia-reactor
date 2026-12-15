using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using CoreColor = Reactor.Core.Color;
using CoreBrush = Reactor.Core.Brush;
using CoreFontStyle = Reactor.Core.FontStyle;
using CoreFontWeight = Reactor.Core.FontWeight;
using CoreTextAlignment = Reactor.Core.TextAlignment;
using CoreTextDecoration = Reactor.Core.TextDecoration;
using CoreTextWrapping = Reactor.Core.TextWrapping;
using AvaloniaFontStyle = Avalonia.Media.FontStyle;
using AvaloniaFontWeight = Avalonia.Media.FontWeight;
using AvaloniaTextAlignment = Avalonia.Media.TextAlignment;
using AvaloniaTextWrapping = Avalonia.Media.TextWrapping;

namespace Reactor.Core;

/// <summary>
/// 文本整形实现（Avalonia.Base 的 TextLayout/FormattedText）。负责整形和断行，
/// 结果仍以 ITextLayout 暴露给节点（绘制后端按 AvaloniaTextLayout 回放）。
/// 方法虚化仅供测试替身子类以固定度量替代真实字体（见 FixedTextShaper）。
///
/// 纯文本走轻量的 <see cref="FormattedText"/>；带 span 的文本走
/// <see cref="TextLayout"/> + 逐段 <see cref="TextRunProperties"/>，因为
/// FormattedText 不能表达多段样式。
/// </summary>
public class AvaloniaTextShaper
{
    public virtual ITextLayout Create(string text, TextStyle style, double maxWidth) =>
        Create(text, style, maxWidth, LayoutDirection.Ltr);

    public virtual ITextLayout Create(
        string text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection)
    {
        ArgumentNullException.ThrowIfNull(text);

        var flowDirection = Map(layoutDirection);

        // FormattedText 没有字距/基线位移入口。只要用到它们，就统一走 TextLayout，
        // 保证绘制和查询使用同一份整形结果。
        if (style.LetterSpacing != 0 || style.BaselineShift != 0)
        {
            var layout = style.BaselineShift != 0
                ? CreateCustomTextLayout(
                    new AnnotatedString(text),
                    style,
                    maxWidth,
                    layoutDirection,
                    Map(style.Alignment),
                    style.LineHeight)
                : CreateTextLayout(
                    text,
                    style,
                    maxWidth,
                    Map(style.Alignment),
                    style.LineHeight,
                    Map(style.Wrapping),
                    style.LetterSpacing,
                    flowDirection,
                    Array.Empty<ValueSpan<TextRunProperties>>());

            return new AvaloniaTextLayout(layout, style.Color, text.Length, text, hasStyleOverrides: true);
        }

        var typeface = CreateTypeface(style.FontFamily, style.Weight, style.Style);

        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            flowDirection,
            typeface,
            style.FontSize,
            new SolidColorBrush(ToAvalonia(style.Color)))
        {
            TextAlignment = Map(style.Alignment),
        };

        if (!double.IsInfinity(maxWidth) && maxWidth > 0)
            formatted.MaxTextWidth = maxWidth;

        if (style.LineHeight > 0)
            formatted.LineHeight = style.LineHeight;

        // 纯文本仍用 FormattedText 绘制；查询时再按同样的断行参数惰性构建 TextLayout。
        // 这样不会为了没人调用的查询在每次测量时多整形一遍。
        return new AvaloniaTextLayout(
            formatted,
            style.Color,
            text.Length,
            text,
            () => CreatePlainQueryLayout(text, style, maxWidth, layoutDirection),
            typeface,
            style.FontSize);
    }

    public virtual ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
        Create(text, style, maxWidth, LayoutDirection.Ltr);

    public virtual ITextLayout Create(
        AnnotatedString text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection)
    {
        ArgumentNullException.ThrowIfNull(text);

        // 没有 span、段落样式和行内内容时保持和纯文本完全相同的路径。
        if (text.SpanStyles.Count == 0 &&
            text.ParagraphStyles.Count == 0 &&
            text.InlineContents.Count == 0)
        {
            return Create(text.Text, style, maxWidth, layoutDirection);
        }

        // TextMeasurer 会在调用前把 ParagraphStyle 归一化、拆成单段并合并进 TextStyle；
        // 走到这里还带范围样式，只可能是直接调用后端。此时只接受覆盖整段文本的单段样式。
        var paragraph = default(ParagraphStyle);
        if (text.ParagraphStyles.Count == 1 &&
            text.ParagraphStyles[0].Start == 0 &&
            text.ParagraphStyles[0].End == text.Length)
        {
            paragraph = text.ParagraphStyles[0].Item;
        }
        else if (text.ParagraphStyles.Count > 0)
        {
            throw new NotSupportedException(
                "AvaloniaTextShaper 只整形单段文本；多段 ParagraphStyle 请通过 TextMeasurer 拆分。");
        }

        var alignment = paragraph.TextAlign ?? style.Alignment;
        var lineHeight = paragraph.LineHeight ?? style.LineHeight;
        var flowDirection = Map(layoutDirection);

        if (RequiresCustomSource(text, style))
        {
            var customLayout = CreateCustomTextLayout(
                text,
                style,
                maxWidth,
                layoutDirection,
                Map(alignment),
                lineHeight);

            return new AvaloniaTextLayout(
                customLayout,
                style.Color,
                text.Length,
                text.Text,
                hasStyleOverrides: true);
        }

        var overrides = BuildRunOverrides(text, style);

        var textLayout = CreateTextLayout(
            text.Text,
            style,
            maxWidth,
            Map(alignment),
            lineHeight,
            Map(style.Wrapping),
            style.LetterSpacing,
            flowDirection,
            overrides);

        return new AvaloniaTextLayout(
            textLayout,
            style.Color,
            text.Length,
            text.Text,
            hasStyleOverrides: true);
    }

    /// <summary>
    /// 逐 run 字距/基线位移、或行内内容存在时，Avalonia 的字符串构造重载不够用，
    /// 必须自己提供 <see cref="ITextSource"/>。
    /// </summary>
    private static bool RequiresCustomSource(AnnotatedString text, TextStyle style)
    {
        if (text.InlineContents.Count > 0 || style.BaselineShift != 0)
            return true;

        foreach (var span in text.SpanStyles)
        {
            if (span.Item.LetterSpacing.HasValue || span.Item.BaselineShift.HasValue)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 纯文本查询布局。参数必须和 <see cref="Create(string, TextStyle, double)"/> 里的
    /// <see cref="FormattedText"/> 保持一致：FormattedText 默认使用
    /// <see cref="AvaloniaTextWrapping.WrapWithOverflow"/>，且没有 letterSpacing 入口，
    /// 所以这里显式传 0，避免查询结果和实际绘制不一致。
    /// </summary>
    private static TextLayout CreatePlainQueryLayout(
        string text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection) =>
        CreateTextLayout(
            text,
            style,
            maxWidth,
            Map(style.Alignment),
            style.LineHeight,
            AvaloniaTextWrapping.WrapWithOverflow,
            letterSpacing: 0,
            Map(layoutDirection),
            Array.Empty<ValueSpan<TextRunProperties>>());

    private static TextLayout CreateTextLayout(
        string text,
        TextStyle style,
        double maxWidth,
        AvaloniaTextAlignment alignment,
        double lineHeight,
        AvaloniaTextWrapping wrapping,
        double letterSpacing,
        FlowDirection flowDirection,
        IReadOnlyList<ValueSpan<TextRunProperties>> overrides)
    {
        var typeface = CreateTypeface(style.FontFamily, style.Weight, style.Style);
        var foreground = new ImmutableSolidColorBrush(ToAvalonia(style.Color));

        return new TextLayout(
            text,
            typeface,
            style.FontSize,
            foreground,
            alignment,
            wrapping,
            textTrimming: null,
            textDecorations: null,
            flowDirection: flowDirection,
            maxWidth: NormalizeWidth(maxWidth),
            maxHeight: double.PositiveInfinity,
            lineHeight: lineHeight > 0 ? lineHeight : double.NaN,
            letterSpacing: letterSpacing,
            maxLines: 0,
            fontFeatures: null,
            textStyleOverrides: overrides);
    }

    /// <summary>
    /// 用自定义 <see cref="ITextSource"/> 构造布局：普通 run 交给 Avalonia 正常整形，
    /// 带逐 run 字距/基线位移的 run 预整形，行内内容变成固定尺寸的
    /// <see cref="DrawableTextRun"/>。
    /// </summary>
    private static TextLayout CreateCustomTextLayout(
        AnnotatedString text,
        TextStyle style,
        double maxWidth,
        LayoutDirection layoutDirection,
        AvaloniaTextAlignment alignment,
        double lineHeight)
    {
        var runProperties = CreateRunProperties(default, style);
        var paragraphProperties = new GenericTextParagraphProperties(
            Map(layoutDirection),
            alignment,
            firstLineInParagraph: true,
            alwaysCollapsible: false,
            runProperties,
            Map(style.Wrapping),
            lineHeight > 0 ? lineHeight : double.NaN,
            indent: 0,
            letterSpacing: style.LetterSpacing);

        var source = new StyledTextSource(text, style, layoutDirection);

        return new TextLayout(
            source,
            paragraphProperties,
            textTrimming: null,
            maxWidth: NormalizeWidth(maxWidth),
            maxHeight: double.PositiveInfinity,
            maxLines: 0);
    }

    private static IReadOnlyList<ValueSpan<TextRunProperties>> BuildRunOverrides(
        AnnotatedString text,
        TextStyle baseStyle)
    {
        if (text.Length == 0)
            return Array.Empty<ValueSpan<TextRunProperties>>();

        // 先按字符展开层叠样式，后面的 span 覆盖前面的同字段。
        var effective = new SpanStyle?[text.Length];
        foreach (var span in text.SpanStyles)
        {
            for (var i = span.Start; i < span.End; i++)
            {
                effective[i] = effective[i] is { } existing
                    ? existing.Merge(span.Item)
                    : span.Item;
            }
        }

        var overrides = new List<ValueSpan<TextRunProperties>>();
        var start = 0;

        while (start < text.Length)
        {
            var spanStyle = effective[start];
            var end = start + 1;

            while (end < text.Length && Nullable.Equals(effective[end], spanStyle))
                end++;

            if (spanStyle is { } value)
            {
                overrides.Add(new ValueSpan<TextRunProperties>(
                    start,
                    end - start,
                    CreateRunProperties(value, baseStyle)));
            }

            start = end;
        }

        return overrides;
    }

    /// <summary>
    /// 把文本按“样式边界 + 行内内容边界”切成 run。普通 run 交给 Avalonia 整形；
    /// 逐 run 字距/基线位移的 run 预整形；行内内容变成固定尺寸的 DrawableTextRun。
    /// </summary>
    private sealed class StyledTextSource : ITextSource
    {
        private readonly string _text;
        private readonly TextStyle _baseStyle;
        private readonly LayoutDirection _direction;
        private readonly List<RunSegment> _segments = new();

        public StyledTextSource(AnnotatedString text, TextStyle baseStyle, LayoutDirection direction)
        {
            _text = text.Text;
            _baseStyle = baseStyle;
            _direction = direction;
            Build(text);
        }

        public TextRun? GetTextRun(int textSourceIndex)
        {
            if (textSourceIndex < 0 || textSourceIndex >= _text.Length)
                return null;

            foreach (var segment in _segments)
            {
                if (textSourceIndex >= segment.Start && textSourceIndex < segment.End)
                    return BuildRun(segment, textSourceIndex);
            }

            return null;
        }

        private void Build(AnnotatedString text)
        {
            var effective = new SpanStyle?[_text.Length];
            foreach (var span in text.SpanStyles)
            {
                for (var i = span.Start; i < span.End && i < effective.Length; i++)
                {
                    effective[i] = effective[i] is { } existing
                        ? existing.Merge(span.Item)
                        : span.Item;
                }
            }

            var inline = new InlineTextContent?[_text.Length];
            foreach (var range in text.InlineContents)
            {
                for (var i = range.Start; i < range.End && i < inline.Length; i++)
                    inline[i] = range.Item;
            }

            var start = 0;
            while (start < _text.Length)
            {
                if (inline[start] is { } content)
                {
                    var end = Math.Min(_text.Length, start + content.AlternateText.Length);
                    _segments.Add(new RunSegment(start, end, null, content));
                    start = end;
                    continue;
                }

                var spanStyle = effective[start];
                var next = start + 1;

                while (next < _text.Length &&
                       inline[next] is null &&
                       Nullable.Equals(effective[next], spanStyle))
                {
                    next++;
                }

                _segments.Add(new RunSegment(start, next, spanStyle, null));
                start = next;
            }
        }

        private TextRun BuildRun(RunSegment segment, int start)
        {
            if (segment.Inline is { } content)
            {
                var placeholderProperties = CreateRunProperties(
                    default,
                    _baseStyle,
                    Map(content.Placeholder.VerticalAlign));

                return new PlaceholderTextRun(
                    _text.AsMemory(start, segment.End - start),
                    placeholderProperties,
                    content.Placeholder);
            }

            var span = segment.Span ?? default;
            var properties = CreateRunProperties(span, _baseStyle);
            var letterSpacing = span.LetterSpacing ?? _baseStyle.LetterSpacing;
            var baselineShift = span.BaselineShift ?? _baseStyle.BaselineShift;

            // 字距和基础样式一致时继续让 Avalonia 整形，保留字体回退/BiDi。
            if (letterSpacing == _baseStyle.LetterSpacing && baselineShift == 0)
                return new TextCharacters(_text.AsMemory(start, segment.End - start), properties);

            var shaped = ShapeRun(start, segment.End - start, span, letterSpacing);

            return baselineShift == 0
                ? shaped
                : new BaselineShiftedTextRun(shaped, baselineShift);
        }

        private ShapedTextRun ShapeRun(
            int start,
            int length,
            SpanStyle span,
            double letterSpacing)
        {
            var typeface = CreateTypeface(
                span.FontFamily ?? _baseStyle.FontFamily,
                span.Weight ?? _baseStyle.Weight,
                span.Style ?? _baseStyle.Style);

            var bidiLevel = GuessBidiLevel(_text.AsSpan(start, length), _direction);
            var options = new TextShaperOptions(
                typeface.GlyphTypeface,
                span.FontSize ?? _baseStyle.FontSize,
                bidiLevel,
                CultureInfo.CurrentCulture,
                incrementalTabWidth: 0,
                letterSpacing: letterSpacing,
                fontFeatures: null);

            var buffer = TextShaper.Current.ShapeText(_text.AsMemory(start, length), options);
            return new ShapedTextRun(buffer, CreateRunProperties(span, _baseStyle));
        }

        private readonly record struct RunSegment(
            int Start,
            int End,
            SpanStyle? Span,
            InlineTextContent? Inline);
    }

    /// <summary>
    /// 固定尺寸的行内占位框。文本布局只负责量它、给它留位置；
    /// 框里的内容由上层从 AnnotatedString.InlineContents 读取后自行绘制。
    /// </summary>
    private sealed class PlaceholderTextRun : DrawableTextRun
    {
        private readonly global::Avalonia.Size _size;

        public PlaceholderTextRun(
            ReadOnlyMemory<char> text,
            TextRunProperties properties,
            Placeholder placeholder)
        {
            Text = text;
            Properties = properties;
            _size = new global::Avalonia.Size(placeholder.Width, placeholder.Height);
        }

        public override int Length => Text.Length;

        public override ReadOnlyMemory<char> Text { get; }

        public override TextRunProperties Properties { get; }

        public override global::Avalonia.Size Size => _size;

        // 占位框的“基线”取底边；再配合 BaselineAlignment 控制它在行内的位置。
        public override double Baseline => _size.Height;

        public override void Draw(DrawingContext drawingContext, global::Avalonia.Point origin)
        {
        }
    }

    /// <summary>
    /// 带基线位移的 run。Avalonia 没有任意像素的 BaselineShift，
    /// 这里通过抬高/降低 run 的 Baseline 来改变 TextLine 计算出的绘制原点。
    ///
    /// 代价：它不是 ShapedTextRun，Avalonia 的换行拆分只认 ShapedTextRun，
    /// 所以单个位移 run 不能被从中间拆开；Avalonia 的行度量仍按默认字体计算，
    /// 位移后的字形可能超出原行框，而不是把行高撑大。
    /// </summary>
    private sealed class BaselineShiftedTextRun : DrawableTextRun
    {
        private readonly ShapedTextRun _inner;
        private readonly double _shift;

        public BaselineShiftedTextRun(ShapedTextRun inner, double shift)
        {
            _inner = inner;
            _shift = shift;
        }

        public override int Length => _inner.Length;

        public override ReadOnlyMemory<char> Text => _inner.Text;

        public override TextRunProperties Properties => _inner.Properties;

        public override global::Avalonia.Size Size => _inner.Size;

        public override double Baseline => _inner.Baseline + _shift;

        public override void Draw(DrawingContext drawingContext, global::Avalonia.Point origin) =>
            _inner.Draw(drawingContext, origin);
    }

    private static TextRunProperties CreateRunProperties(
        SpanStyle span,
        TextStyle baseStyle,
        BaselineAlignment baselineAlignment = BaselineAlignment.Baseline)
    {
        var typeface = CreateTypeface(
            span.FontFamily ?? baseStyle.FontFamily,
            span.Weight ?? baseStyle.Weight,
            span.Style ?? baseStyle.Style);

        var foreground = new ImmutableSolidColorBrush(ToAvalonia(span.Color ?? baseStyle.Color));
        var background = span.Background is { } backgroundValue
            ? new ImmutableSolidColorBrush(ToAvalonia(backgroundValue))
            : null;

        // 不走 Avalonia TextDecorations：TextDecoration 是绑在创建线程（UI 线程）的 AvaloniaObject，
        // 合成渲染在渲染线程 Draw 时抛 VerifyAccess 异常并中断整行绘制（链接后文字消失、异常上抛）。
        // 下划线/删除线由 RichTextNode.DrawCore 按范围手动绘制。
        TextDecorationCollection? decorations = null;

        return new GenericTextRunProperties(
            typeface,
            span.FontSize ?? baseStyle.FontSize,
            decorations,
            foreground,
            background,
            fontFeatures: null,
            cultureInfo: null,
            baselineAlignment: baselineAlignment);
    }

    private static Typeface CreateTypeface(string? family, CoreFontWeight weight, CoreFontStyle style) =>
        new(
            // 未指定族名委托平台默认字体：Avalonia $Default 哨兵解析为 FontManager.DefaultFontFamily
            // （Skia 实现取 SKTypeface.Default.FamilyName，按系统语言选 UI 字体；字形回退同走平台托管）。
            new FontFamily(string.IsNullOrEmpty(family) ? FontFamily.DefaultFontFamilyName : family),
            Map(style),
            (AvaloniaFontWeight)(int)(weight == CoreFontWeight.Unspecified ? CoreFontWeight.Normal : weight));

    private static double NormalizeWidth(double maxWidth) =>
        !double.IsInfinity(maxWidth) && maxWidth > 0 ? maxWidth : double.PositiveInfinity;

    private static FlowDirection Map(LayoutDirection direction) =>
        direction == LayoutDirection.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>
    /// 把占位内容的垂直对齐翻译成 Avalonia 的 <see cref="BaselineAlignment"/>。
    /// Avalonia 没有“相对相邻文字中心”的精确值，<see cref="PlaceholderVerticalAlign.TextCenter"/>
    /// 只能近似成整行中心；这是公开枚举和基线对齐模型不完全对齐的已知偏差。
    /// </summary>
    private static BaselineAlignment Map(PlaceholderVerticalAlign alignment) => alignment switch
    {
        PlaceholderVerticalAlign.AboveBaseline => BaselineAlignment.Baseline,
        PlaceholderVerticalAlign.Top => BaselineAlignment.Top,
        PlaceholderVerticalAlign.Bottom => BaselineAlignment.Bottom,
        PlaceholderVerticalAlign.Center => BaselineAlignment.Center,
        PlaceholderVerticalAlign.TextTop => BaselineAlignment.TextTop,
        PlaceholderVerticalAlign.TextBottom => BaselineAlignment.TextBottom,
        PlaceholderVerticalAlign.TextCenter => BaselineAlignment.Center,
        _ => BaselineAlignment.Baseline,
    };

    /// <summary>
    /// 预整形 run 时估计 BiDi 级别。Avalonia 的完整 BiDi 算法只在它自己整形字符串时运行；
    /// 我们为了逐 run 字距/基线位移不得不预整形，只能按整体段落方向给 0/1。
    /// 这是已知限制：混合方向的单个样式 run 可能得到不完美的视觉顺序。
    /// </summary>
    private static sbyte GuessBidiLevel(ReadOnlySpan<char> text, LayoutDirection direction)
    {
        if (direction == LayoutDirection.Rtl)
            return 1;

        // 段落 LTR 时，若整段都是强 RTL 字符，给奇数级别，至少让纯 RTL run 不被反向绘制。
        var hasRtl = false;
        var hasLtr = false;

        foreach (var ch in text)
        {
            if (ch >= '\u0590' && ch <= '\u08FF' ||
                ch >= '\uFB1D' && ch <= '\uFDFF' ||
                ch >= '\uFE70' && ch <= '\uFEFF')
            {
                hasRtl = true;
            }
            else if (char.IsLetter(ch))
            {
                hasLtr = true;
            }
        }

        return hasRtl && !hasLtr ? (sbyte)1 : (sbyte)0;
    }

    private static AvaloniaFontStyle Map(CoreFontStyle style) => style switch
    {
        CoreFontStyle.Italic => AvaloniaFontStyle.Italic,
        CoreFontStyle.Oblique => AvaloniaFontStyle.Oblique,
        _ => AvaloniaFontStyle.Normal,
    };

    private static AvaloniaTextAlignment Map(CoreTextAlignment alignment) => alignment switch
    {
        CoreTextAlignment.Center => AvaloniaTextAlignment.Center,
        CoreTextAlignment.Right => AvaloniaTextAlignment.Right,
        CoreTextAlignment.Justify => AvaloniaTextAlignment.Justify,
        _ => AvaloniaTextAlignment.Left,
    };

    private static AvaloniaTextWrapping Map(CoreTextWrapping wrapping) => wrapping switch
    {
        CoreTextWrapping.Wrap => AvaloniaTextWrapping.Wrap,
        CoreTextWrapping.WrapWithOverflow => AvaloniaTextWrapping.WrapWithOverflow,
        _ => AvaloniaTextWrapping.NoWrap,
    };

    internal static global::Avalonia.Media.Color ToAvalonia(CoreColor color) =>
        new(color.A, color.R, color.G, color.B);
}

/// <summary>
/// 已经整形好的文本。后端绘制时才把它变成 <see cref="FormattedText.Draw"/> 或
/// <see cref="TextLayout.Draw"/>。
///
/// 两种模式共存：纯文本用 FormattedText，带 span 的文本用 TextLayout。
/// 带 span 时颜色在整形阶段已经烘进每个 run；绘制阶段再传不同颜色无法无重建地覆盖，
/// 所以这里会显式报错，而不是画出错误颜色。
///
/// 查询能力由 <see cref="ITextLayoutQuery"/> 提供。带 span 的文本直接使用整形时的
/// <see cref="TextLayout"/>；纯文本在第一次查询时才按相同的断行参数构建查询用
/// <see cref="TextLayout"/>，避免没人查询时多整形一遍。
/// </summary>
public sealed class AvaloniaTextLayout : ITextLayout, ITextLayoutRangeQuery
{
    private readonly FormattedText? _formattedText;
    private readonly Func<TextLayout>? _queryLayoutFactory;
    private readonly string _text;
    private readonly int _textLength;
    private readonly bool _hasStyleOverrides;
    private TextLayout? _textLayout;

    // 绘制用类型/字号留存：FormattedText 不公开这两个属性，而绘制必须新建实例（见 DrawTo）。
    private readonly Typeface? _typeface;
    private readonly double _fontSize;

    internal AvaloniaTextLayout(
        FormattedText formattedText,
        CoreColor color,
        int textLength,
        string text,
        Func<TextLayout> queryLayoutFactory,
        Typeface? typeface = null,
        double fontSize = 0)
    {
        _formattedText = formattedText;
        Color = color;
        _textLength = textLength;
        _text = text;
        _queryLayoutFactory = queryLayoutFactory;
        _typeface = typeface;
        _fontSize = fontSize;
    }

    internal AvaloniaTextLayout(
        TextLayout textLayout,
        CoreColor color,
        int textLength,
        string text,
        bool hasStyleOverrides)
    {
        _textLayout = textLayout;
        Color = color;
        _textLength = textLength;
        _text = text;
        _hasStyleOverrides = hasStyleOverrides;
    }

    internal FormattedText? FormattedText => _formattedText;

    internal TextLayout? TextLayout => _textLayout;

    /// <summary>整形时写进后端的默认前景色。绘制时若传入颜色不同才覆盖。</summary>
    internal CoreColor Color { get; }

    public Size Size => _formattedText is { } formatted
        ? new Size(formatted.Width, formatted.Height)
        : new Size(QueryLayout.Width, QueryLayout.Height);

    public double Baseline => _formattedText?.Baseline ?? QueryLayout.Baseline;

    public void Draw(ITextDrawingContext context, Point origin, CoreColor color) =>
        context.DrawTextLayout(this, origin, color);

    public void Draw(ITextDrawingContext context, Point origin, CoreBrush brush) =>
        context.DrawTextLayout(this, origin, brush);

    // 渐变绘制的单条缓存：同一布局同一画刷重复绘制不重建整形结果。
    private CoreBrush? _gradientBrush;
    private FormattedText? _gradientText;

    /// <summary>
    /// 以画刷绘制。纯色画刷走 <see cref="DrawTo"/> 的既有路径；渐变画刷仅支持纯文本布局
    /// （新建 <see cref="FormattedText"/> 挂渐变刷，bounds 取本布局的已测尺寸，绝不先测宽再画——
    /// 已测量过的 FormattedText 在桌面 Skia 上会丢字）。带 span/字距的布局不支持绘制阶段覆盖。
    /// </summary>
    internal void DrawToBrush(
        DrawingContext context,
        global::Avalonia.Point origin,
        CoreBrush brush,
        Func<CoreBrush, global::Avalonia.Rect, IBrush> resolveBrush)
    {
        if (brush is SolidColor solid)
        {
            DrawTo(context, origin, solid.Color);
            return;
        }

        if (_formattedText is not { } formatted)
        {
            throw new NotSupportedException(
                "带 span 样式/字距/基线位移的文本不支持在绘制阶段覆盖为渐变画刷；" +
                "请使用纯文本并在 TextStyle.Brush 里设定画刷（整形时生效）。");
        }

        if (_gradientBrush == brush && _gradientText is not null)
        {
            context.DrawText(_gradientText, origin);
            return;
        }

        var fresh = new FormattedText(
            _text,
            CultureInfo.CurrentCulture,
            formatted.FlowDirection,
            _typeface!.Value,
            _fontSize,
            new SolidColorBrush(Colors.Black))
        {
            TextAlignment = formatted.TextAlignment,
        };

        if (!double.IsInfinity(formatted.MaxTextWidth) && formatted.MaxTextWidth > 0)
            fresh.MaxTextWidth = formatted.MaxTextWidth;

        if (formatted.LineHeight > 0)
            fresh.LineHeight = formatted.LineHeight;

        fresh.SetForegroundBrush(resolveBrush(
            brush,
            new global::Avalonia.Rect(0, 0, Size.Width, Size.Height)));

        _gradientBrush = brush;
        _gradientText = fresh;
        context.DrawText(fresh, origin);
    }

    internal void DrawTo(DrawingContext context, global::Avalonia.Point origin, CoreColor color)
    {
        if (_formattedText is { } formatted)
        {
            // 已测量过的 FormattedText 在桌面 Skia 上静默丢字（测量走空上下文度量路径后行字形不可画）。
            // 改走构建 TextLayout：整形结果缓存在本实例上，重复绘制只贴字形，不丢整形缓存。
            // 仅当绘制颜色与整形颜色不同时才退回新鲜 FormattedText（需要换画刷，属罕见路径）。
            if (Color.Equals(color))
            {
                QueryLayout.Draw(context, origin);
                return;
            }

            var fresh = new FormattedText(
                _text,
                CultureInfo.CurrentCulture,
                formatted.FlowDirection,
                _typeface!.Value,
                _fontSize,
                new ImmutableSolidColorBrush(AvaloniaTextShaper.ToAvalonia(color)))
            {
                TextAlignment = formatted.TextAlignment,
            };

            if (!double.IsInfinity(formatted.MaxTextWidth) && formatted.MaxTextWidth > 0)
                fresh.MaxTextWidth = formatted.MaxTextWidth;

            if (formatted.LineHeight > 0)
                fresh.LineHeight = formatted.LineHeight;

            context.DrawText(fresh, origin);
            return;
        }

        if (_hasStyleOverrides && !Color.Equals(color))
        {
            throw new NotSupportedException(
                "带 span 样式的 AnnotatedString 不支持在绘制阶段覆盖颜色；" +
                "请在 SpanStyle / TextStyle 里设置颜色。");
        }

        QueryLayout.Draw(context, origin);
    }

    // ---- ITextLayoutQuery -------------------------------------------------

    public int LineCount => Math.Max(1, QueryLayout.TextLines.Count);

    public int GetLineStart(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line?.FirstTextSourceIndex ?? 0;
    }

    public int GetLineEnd(int lineIndex, bool visibleEnd = false)
    {
        var line = LineOrNull(lineIndex);
        if (line is null)
            return 0;

        var end = line.FirstTextSourceIndex + line.Length;
        if (!visibleEnd)
            return end;

        // 去掉行尾换行和尾随空白；和 Compose 的 getLineEnd(visibleEnd = true) 对齐。
        var visible = end - line.NewLineLength - line.TrailingWhitespaceLength;
        return Math.Clamp(visible, line.FirstTextSourceIndex, end);
    }

    public double GetLineTop(int lineIndex)
    {
        ValidateLine(lineIndex);

        var lines = QueryLayout.TextLines;
        var top = 0.0;
        for (var i = 0; i < lineIndex; i++)
            top += lines[i].Height;

        return top;
    }

    public double GetLineBottom(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line is null ? 0 : GetLineTop(lineIndex) + line.Height;
    }

    public double GetLineBaseline(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line is null ? 0 : GetLineTop(lineIndex) + line.Baseline;
    }

    public double GetLineLeft(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line?.Start ?? 0;
    }

    public double GetLineRight(int lineIndex)
    {
        var line = LineOrNull(lineIndex);
        return line is null ? 0 : line.Start + line.WidthIncludingTrailingWhitespace;
    }

    public int GetLineForOffset(int offset)
    {
        if (offset <= 0 || _textLength == 0)
            return 0;

        if (offset >= _textLength)
            return LineCount - 1;

        if (QueryLayout.TextLines.Count == 0)
            return 0;

        // trailingEdge = false：offset 正好落在下一行行首时归下一行；
        // 落在换行符上时归当前行，和 Compose 的 getLineForOffset 一致。
        var line = QueryLayout.GetLineIndexFromCharacterIndex(offset, trailingEdge: false);
        return Math.Clamp(line, 0, LineCount - 1);
    }

    public int GetLineForVerticalPosition(double vertical)
    {
        if (vertical <= 0 || QueryLayout.TextLines.Count == 0)
            return 0;

        var lines = QueryLayout.TextLines;
        var y = 0.0;
        for (var i = 0; i < lines.Count; i++)
        {
            y += lines[i].Height;
            if (vertical < y)
                return i;
        }

        return LineCount - 1;
    }

    public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true)
    {
        ValidateOffset(offset);

        // Avalonia 的 HitTestTextPosition 已经按行的实际方向返回插入点；
        // usePrimaryDirection 只有在 BiDi 方向切换点才可能影响上游算法，
        // 这里交给后端返回视觉位置，Core 不重新排序。
        return QueryLayout.HitTestTextPosition(offset).X;
    }

    public int GetOffsetForPosition(Point position)
    {
        if (_textLength == 0 || QueryLayout.TextLines.Count == 0)
            return 0;

        var height = 0.0;
        foreach (var line in QueryLayout.TextLines)
            height += line.Height;

        // Compose 的 Android 实现：纵向超过最后一行时返回文本长度。
        if (position.Y >= height)
            return _textLength;

        var hit = QueryLayout.HitTestPoint(
            new global::Avalonia.Point(position.X, Math.Max(0, position.Y)));

        return Math.Clamp(hit.TextPosition, 0, _textLength);
    }

    public Rect GetBoundingBox(int offset)
    {
        ValidateOffset(offset);

        if (offset >= _textLength)
            return GetCursorRect(offset);

        var line = GetLineForOffset(offset);
        var textLine = LineOrNull(line);

        if (textLine is null)
            return GetCursorRect(offset);

        var lineStart = textLine.FirstTextSourceIndex;
        var lineEnd = lineStart + textLine.Length;

        // 行尾换行符/软换行位置本身没有字符宽度，返回零宽光标。
        if (offset < lineStart || offset >= lineEnd)
            return GetCursorRect(offset);

        var bounds = textLine.GetTextBounds(offset, Math.Min(1, lineEnd - offset));
        if (bounds.Count == 0)
            return GetCursorRect(offset);

        var rect = bounds[0].Rectangle;
        var result = new Rect(
            rect.X + textLine.Start,
            GetLineTop(line) + rect.Y,
            rect.Width,
            rect.Height);

        return result.Width > 0 && result.Height > 0 ? result : GetCursorRect(offset);
    }

    public Rect GetCursorRect(int offset)
    {
        ValidateOffset(offset);

        var line = GetLineForOffset(offset);
        var x = GetHorizontalPosition(offset, usePrimaryDirection: true);
        var top = GetLineTop(line);
        var bottom = GetLineBottom(line);

        // 光标宽度不在这里计算：左右边界都等于插入点 x，调用方按需加宽。
        return new Rect(x, top, 0, Math.Max(0, bottom - top));
    }

    // ---- ITextLayoutRangeQuery -------------------------------------------

    public TextRange GetWordBoundary(int offset)
    {
        ValidateOffset(offset);

        if (_textLength == 0)
            return TextRange.Zero;

        // 单词边界按 UTF-16 代码单元返回；offset 落在哪个 segment 内就取哪个，
        // offset == 文本长度时取最后一个 segment（Compose 也把末尾归到最后一个单词）。
        var probe = Math.Clamp(offset, 0, _textLength - 1);
        var enumerator = new global::Avalonia.Media.TextFormatting.Unicode.WordBreakEnumerator(
            _text.AsSpan());

        var last = TextRange.Zero;

        while (enumerator.MoveNext(out var segment))
        {
            var start = segment.Offset;
            var end = start + segment.Length;
            last = new TextRange(start, end);

            if (probe >= start && probe < end)
                return last;

            if (offset == _textLength && end == _textLength)
                return last;
        }

        return last;
    }

    public IReadOnlyList<Rect> FillBoundingBoxes(TextRange range, bool clip = true)
    {
        range = range.Normalized;
        ValidateOffset(range.Min);
        ValidateOffset(range.Max);

        if (range.Collapsed || _textLength == 0)
            return Array.Empty<Rect>();

        var boxes = new List<Rect>();
        var lines = QueryLayout.TextLines;

        for (var lineIndex = GetLineForOffset(range.Min); lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var lineStart = line.FirstTextSourceIndex;
            var lineEnd = lineStart + line.Length;

            if (lineStart >= range.Max)
                break;

            if (lineEnd <= range.Min)
                continue;

            var from = Math.Max(range.Min, lineStart);
            var to = Math.Min(range.Max, lineEnd);

            if (to <= from)
                continue;

            var top = GetLineTop(lineIndex);

            // GetTextBounds 按视觉顺序返回每一段方向一致的矩形，已经处理了 BiDi 重排；
            // 它的坐标以行左边缘为原点，这里补上行的对齐偏移和纵向位置。
            foreach (var bounds in line.GetTextBounds(from, to - from))
            {
                var rect = bounds.Rectangle;
                var box = new Rect(
                    rect.X + line.Start,
                    top + rect.Y,
                    rect.Width,
                    rect.Height);

                if (box.Width > 0 && box.Height > 0)
                    boxes.Add(box);
            }
        }

        var merged = TextRangeGeometry.MergeBoundingBoxes(boxes);

        if (!clip)
            return merged;

        var layoutBounds = new Rect(0, 0, Size.Width, Size.Height);
        var clipped = new List<Rect>(merged.Count);

        foreach (var box in merged)
        {
            var intersection = box.Intersect(layoutBounds);
            if (!intersection.IsEmpty)
                clipped.Add(intersection);
        }

        return clipped;
    }

    public IPath GetPathForRange(TextRange range) =>
        new RectPath(FillBoundingBoxes(range));

    private TextLayout QueryLayout => _textLayout ??= _queryLayoutFactory!();

    private TextLine? LineOrNull(int lineIndex)
    {
        ValidateLine(lineIndex);

        var lines = QueryLayout.TextLines;
        return lines.Count == 0 ? null : lines[lineIndex];
    }

    private void ValidateLine(int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= LineCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lineIndex),
                lineIndex,
                $"行索引必须在 [0, {LineCount}) 内。");
        }
    }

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
}
