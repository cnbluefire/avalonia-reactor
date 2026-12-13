using System;

namespace Reactor.Core;

public enum TextAlignment
{
    Left,
    Center,
    Right,
    Justify,

    /// <summary>未指定（继承/回落用；default(TextStyle) 的对齐为 Left 而非此值，见 MergeOver 注释）。</summary>
    Unspecified,
}

public enum TextWrapping
{
    NoWrap,
    Wrap,
    WrapWithOverflow,

    /// <summary>未指定（继承/回落用）。</summary>
    Unspecified,
}

public enum FontWeight
{
    /// <summary>未指定（值 0，与 default(TextStyle) 的零初始化一致）。</summary>
    Unspecified = 0,
    Normal = 400,
    SemiBold = 600,
    Bold = 700,
}

public enum FontStyle
{
    Normal,
    Italic,
    Oblique,

    /// <summary>未指定（继承/回落用，须显式以该值声明；零初始化为 Normal）。</summary>
    Unspecified,
}

/// <summary>
/// 文本样式。Core 只描述样式，不做整形、断行、字体回退。
/// 字段可「未指定」以支持继承（祖先/环境样式逐字段覆盖）：FontFamily 为 null、FontSize/LineHeight/
/// LetterSpacing/BaselineShift 为 0、Weight 为 Unspecified、Color 的 A 为 0（同 Compose Color.Unspecified）、
/// Brush 为 null。Alignment/Wrapping/Style 的零值即其默认成员（Left/NoWrap/Normal），须显式赋
/// Unspecified 才参与继承——与量测器既有注释的同款限制。
/// </summary>
public readonly record struct TextStyle(
    string? FontFamily,
    double FontSize,
    FontWeight Weight = FontWeight.Normal,
    FontStyle Style = FontStyle.Normal,
    Color Color = default,
    TextAlignment Alignment = TextAlignment.Left,
    TextWrapping Wrapping = TextWrapping.NoWrap,
    double LineHeight = 0,
    double LetterSpacing = 0,
    double BaselineShift = 0,
    Brush? Brush = null)
{
    public static TextStyle Default => new("Segoe UI", 14, Color: Color.Hex(0xFFFFFFFF));

    /// <summary>全字段未指定（default 值形式；Weight 零值即 Unspecified）。</summary>
    public static TextStyle Unspecified => default;

    public TextStyle WithColor(Color color) => this with { Color = color };

    /// <summary>字段级合并：本样式已指定字段胜出，未指定字段取 under 的值（Compose TextStyle.merge 语义）。</summary>
    public TextStyle MergeOver(TextStyle under) => new(
        FontFamily ?? under.FontFamily,
        FontSize > 0 ? FontSize : under.FontSize,
        Weight != FontWeight.Unspecified ? Weight : under.Weight,
        Style != FontStyle.Unspecified ? Style : under.Style,
        Color.A != 0 ? Color : under.Color,
        Alignment != TextAlignment.Unspecified ? Alignment : under.Alignment,
        Wrapping != TextWrapping.Unspecified ? Wrapping : under.Wrapping,
        LineHeight > 0 ? LineHeight : under.LineHeight,
        LetterSpacing != 0 ? LetterSpacing : under.LetterSpacing,
        BaselineShift != 0 ? BaselineShift : under.BaselineShift,
        Brush ?? under.Brush);

    /// <summary>最终回落解析（量测入口统一调用）：仍未指定的字段取框架默认——
    /// 字号 14、字重/样式 Normal、对齐 Left、换行 NoWrap、颜色主题主文字色；
    /// FontFamily 保持 null，交由塑形层委托平台默认字体（Avalonia $Default）。</summary>
    public TextStyle ResolveFallbacks() => new(
        FontFamily,
        FontSize > 0 ? FontSize : 14,
        Weight != FontWeight.Unspecified ? Weight : FontWeight.Normal,
        Style != FontStyle.Unspecified ? Style : FontStyle.Normal,
        Color.A != 0 || Brush is not null ? Color : ThemeAmbient.Current.TextFillColorPrimary,
        Alignment != TextAlignment.Unspecified ? Alignment : TextAlignment.Left,
        Wrapping != TextWrapping.Unspecified ? Wrapping : TextWrapping.NoWrap,
        LineHeight,
        LetterSpacing,
        BaselineShift,
        Brush);

    /// <summary>实际生效的画刷：显式 <see cref="Brush"/> 优先；颜色未指定（A=0）时与量测端
    /// <see cref="ResolveFallbacks"/> 同口径回落主题主文本色（绘制端不得直用未指定色，
    /// 否则框架内部文本整片透明不可见）；其余由 <see cref="Color"/> 转的纯色。</summary>
    public Brush EffectiveBrush => Brush ?? global::Reactor.Core.Brush.Solid(
        Color.A != 0 ? Color : ThemeAmbient.Current.TextFillColorPrimary);
}

/// <summary>
/// 一段已经整形好的文本。Core 只持有它、测量它、把它放进 DrawList；
/// 真正的字形、断行、字体回退由 AvaloniaTextShaper（Core 内具体实现）负责。
/// </summary>
public interface ITextLayout
{
    Size Size { get; }

    double Baseline { get; }

    /// <summary>
    /// 把自己画到后端。Core 不解释字形，只把后端上下文传进来。
    /// </summary>
    void Draw(ITextDrawingContext context, Point origin, Color color);

    /// <summary>
    /// 以画刷绘制（渐变文本）。默认实现只支持纯色画刷（回退到颜色路径）；
    /// 渐变画刷需要后端覆盖本方法或在绘制上下文里覆盖其 Brush 重载，否则明确抛错。
    /// </summary>
    void Draw(ITextDrawingContext context, Point origin, Brush brush)
    {
        if (brush is SolidColor solid)
            Draw(context, origin, solid.Color);
        else
            throw new NotSupportedException(
                $"文本后端 {GetType().Name} 不支持渐变画刷绘制；请覆盖 Draw(ITextDrawingContext, Point, Brush)。");
    }
}

/// <summary>
/// 已整形文本的查询能力。对应 Compose 的 <c>TextLayoutResult</c> 查询子集：
/// offset ↔ 坐标、行索引、行度量、光标矩形和字符包围盒。
///
/// <see cref="ITextLayout"/> 只保证“能画”；后端如果还能回答这些查询，就实现本接口。
/// <see cref="TextLayoutResult"/> 只在后端实现本接口时暴露查询，否则抛
/// <see cref="NotSupportedException"/>，不返回假坐标。
///
/// 所有坐标的原点都是文本布局左上角，和 Compose 的 <c>TextLayoutResult</c> 一致；
/// 行索引从 0 开始，offset 是 UTF-16 代码单元下标，和 <see cref="AnnotatedString"/> 一致。
/// </summary>
public interface ITextLayoutQuery
{
    /// <summary>行数。空文本也按 1 行处理，和 Compose 一致。</summary>
    int LineCount { get; }

    /// <summary>行首 offset（包含）。</summary>
    int GetLineStart(int lineIndex);

    /// <summary>
    /// 行尾 offset（不包含）。默认包含行尾换行符；
    /// <paramref name="visibleEnd"/> 为 true 时去掉行尾换行和尾随空白。
    /// </summary>
    int GetLineEnd(int lineIndex, bool visibleEnd = false);

    /// <summary>行顶 y 坐标。</summary>
    double GetLineTop(int lineIndex);

    /// <summary>行底 y 坐标。</summary>
    double GetLineBottom(int lineIndex);

    /// <summary>行基线 y 坐标（从布局顶部算起）。</summary>
    double GetLineBaseline(int lineIndex);

    /// <summary>行左边界 x 坐标（包含对齐偏移）。</summary>
    double GetLineLeft(int lineIndex);

    /// <summary>行右边界 x 坐标（包含对齐偏移）。</summary>
    double GetLineRight(int lineIndex);

    /// <summary>
    /// offset 所在行。offset &lt; 0 返回 0；offset 超过文本长度返回最后一行。
    /// </summary>
    int GetLineForOffset(int offset);

    /// <summary>
    /// 最接近给定纵向坐标的行。纵向坐标在首行之上返回 0，在末行之下返回最后一行。
    /// </summary>
    int GetLineForVerticalPosition(double vertical);

    /// <summary>
    /// 在 offset 处插入字符时的水平位置（布局坐标）。
    /// <paramref name="usePrimaryDirection"/> 只在 BiDi 方向切换点有意义；
    /// 当前后端只支持 LTR，两个取值结果相同。
    /// </summary>
    double GetHorizontalPosition(int offset, bool usePrimaryDirection = true);

    /// <summary>
    /// 最接近给定布局坐标的字符 offset。纵向坐标超过最后一行时返回文本长度，
    /// 和 Compose 的 Android 实现一致。
    /// </summary>
    int GetOffsetForPosition(Point position);

    /// <summary>
    /// offset 处字符的包围盒。offset 等于文本长度时返回末尾光标矩形。
    /// </summary>
    Rect GetBoundingBox(int offset);

    /// <summary>
    /// offset 处光标的矩形。宽度为 0，左右边界都等于插入点 x 坐标，
    /// 调用方按需自行加光标宽度；上下边界是所在行的 top/bottom。
    /// </summary>
    Rect GetCursorRect(int offset);
}

/// <summary>
/// 文本范围查询能力。对应 Compose <c>TextLayoutResult</c> 里“范围 → 几何 / 几何 → 范围”
/// 的一组查询：单词边界、范围包围盒、范围路径、矩形覆盖范围。
///
/// 它和 <see cref="ITextLayoutQuery"/> 分开，是为了让只实现单点查询的后端保持兼容；
/// 只实现单点查询时，范围查询会明确抛 <see cref="NotSupportedException"/>。
/// </summary>
public interface ITextLayoutRangeQuery : ITextLayoutQuery
{
    /// <summary>
    /// 返回包含 <paramref name="offset"/> 的单词范围，规则与 Compose
    /// <c>getWordBoundary</c> 一致：空格、标点等非单词字符各自成段。
    /// </summary>
    TextRange GetWordBoundary(int offset);

    /// <summary>
    /// 返回覆盖 <paramref name="range"/> 的包围盒。多行和 BiDi 文本会拆成多个连续段，
    /// 顺序为先从上到下、同一行内再从左到右。
    /// <paramref name="clip"/> 为 true 时把盒裁剪到布局矩形内。
    /// </summary>
    IReadOnlyList<Rect> FillBoundingBoxes(TextRange range, bool clip = true);

    /// <summary>
    /// 返回覆盖 <paramref name="range"/> 的矩形选区路径。默认由包围盒拼成；
    /// 后端可以覆盖为更精确的几何。
    /// </summary>
    IPath GetPathForRange(TextRange range) =>
        new RectPath(FillBoundingBoxes(range));

    /// <summary>
    /// 返回落在 <paramref name="rect"/> 内、按 <paramref name="granularity"/> 切分后的文本范围。
    /// 默认实现逐个候选段测试包围盒，和后端无关；没有命中时返回 <see cref="TextRange.Zero"/>。
    /// </summary>
    TextRange GetRangeForRect(
        Rect rect,
        TextGranularity granularity,
        TextInclusionStrategy inclusion) =>
        TextRangeGeometry.GetRangeForRect(this, rect, granularity, inclusion);
}

/// <summary>
/// 后端文本绘制入口。Avalonia 实现负责把 ITextLayout 翻译成 FormattedText.Draw。
/// </summary>
public interface ITextDrawingContext
{
    void DrawTextLayout(ITextLayout layout, Point origin, Color color);

    /// <summary>
    /// 以画刷绘制文本布局。默认实现只支持纯色画刷（回退到颜色重载）；
    /// 渐变画刷需要具体后端上下文覆盖本方法。
    /// </summary>
    void DrawTextLayout(ITextLayout layout, Point origin, Brush brush)
    {
        if (brush is SolidColor solid)
            DrawTextLayout(layout, origin, solid.Color);
        else
            throw new NotSupportedException(
                $"文本后端上下文 {GetType().Name} 不支持渐变画刷绘制；请覆盖 DrawTextLayout(ITextLayout, Point, Brush)。");
    }
}
