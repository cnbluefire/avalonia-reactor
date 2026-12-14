using System;
using System.Collections.Generic;
using System.Numerics;

namespace Reactor.Core;

/// <summary>后端图片句柄。Core 不知道它是位图、纹理还是别的。</summary>
public interface IImage
{
    Size Size { get; }
}

/// <summary>后端路径句柄。Core 不知道它内部是几何还是字形轮廓。</summary>
public interface IPath
{
    Rect Bounds { get; }
}

/// <summary>
/// 由若干矩形拼成的路径。对应 Compose <c>getPathForRange</c> 返回的选区路径：
/// 它描述的是“选中区域”的轮廓，不是字形轮廓。
///
/// 放在 Core 里，这样 Core 的文本查询不需要知道 Avalonia 几何类型；
/// 渲染后端可以在重放 <see cref="DrawPathOp"/> 时把它翻译成自己的几何。
/// </summary>
public sealed class RectPath : IPath
{
    public RectPath(IReadOnlyList<Rect> rects)
    {
        ArgumentNullException.ThrowIfNull(rects);

        var copy = new Rect[rects.Count];
        var bounds = Rect.Empty;
        var hasBounds = false;

        for (var i = 0; i < rects.Count; i++)
        {
            copy[i] = rects[i];

            if (rects[i].Width <= 0 || rects[i].Height <= 0)
                continue;

            bounds = hasBounds
                ? Rect.FromLTRB(
                    Math.Min(bounds.Left, rects[i].Left),
                    Math.Min(bounds.Top, rects[i].Top),
                    Math.Max(bounds.Right, rects[i].Right),
                    Math.Max(bounds.Bottom, rects[i].Bottom))
                : rects[i];
            hasBounds = true;
        }

        Rects = copy;
        Bounds = hasBounds ? bounds : Rect.Empty;
    }

    public IReadOnlyList<Rect> Rects { get; }

    public Rect Bounds { get; }
}

/// <summary>层的缓存策略。</summary>
public enum LayerCachePolicy
{
    /// <summary>只保留绘制指令，每帧重放。</summary>
    None,

    /// <summary>把整层栅格化成一张位图，之后只贴图。</summary>
    Bitmap,
}

/// <summary>一条绘制指令。Draw 阶段只追加指令，不碰任何绘图 API。</summary>
public abstract record DrawOp;

public sealed record FillRoundedRectOp(Rect Rect, CornerRadius Radius, Brush Fill) : DrawOp;

public sealed record StrokeRoundedRectOp(Rect Rect, CornerRadius Radius, Brush Stroke, double Width) : DrawOp;

/// <summary>
/// 弧线描边（对应 Compose 的 <c>DrawArc(useCenter=false)</c>）：圆心 + 半径 + 起始角/扫掠角（度）。
/// 角度约定与 Compose 画布一致：0° 在 3 点钟方向，正值顺时针（屏幕 y 向下）。
/// </summary>
public sealed record StrokeArcOp(
    Point Center, double Radius, double StartAngleDegrees, double SweepAngleDegrees, double Width, Brush Stroke)
    : DrawOp;

/// <summary>画一段已经整形好的文本。绝不携带字形，Core 不负责整形。</summary>
public sealed record DrawTextOp(ITextLayout Layout, Point Origin, Brush Brush) : DrawOp;

public sealed record DrawImageOp(IImage Image, Rect Rect) : DrawOp;

public sealed record DrawPathOp(IPath Path, Brush Fill) : DrawOp;

/// <summary>
/// 平台无关的盒阴影规格（对应 Avalonia <c>Media.BoxShadow</c>）：偏移/模糊/扩散/颜色/内嵌。
/// 多层阴影由操作携带多份规格（WinUI ThemeShadow 的 ambient + directional 双层即如此）。
/// </summary>
public readonly record struct BoxShadowSpec(
    double OffsetX, double OffsetY, double Blur, double Spread, Color Color, bool IsInset = false);

/// <summary>带盒阴影的圆角矩形（无填充、只投影；回放层以真模糊阴影绘制）。</summary>
public sealed record ShadowRoundedRectOp(
    Rect Rect, CornerRadius Radius, IReadOnlyList<BoxShadowSpec> Shadows) : DrawOp;

/// <summary>填充一段路径数据（命令序列，坐标由回放层在当前变换下解释）。</summary>
public sealed record FillPathOp(IReadOnlyList<PathNode> PathData, Brush Fill, PathFillType FillType) : DrawOp;

/// <summary>描边一段路径数据。</summary>
public sealed record StrokePathOp(
    IReadOnlyList<PathNode> PathData, Brush Stroke, double Width,
    StrokeLineCap Cap, StrokeLineJoin Join, double MiterLimit) : DrawOp;

/// <summary>以路径区域为裁剪（与 <see cref="PushClipOp"/> 的矩形裁剪并列的几何裁剪）。</summary>
public sealed record PushPathClipOp(IReadOnlyList<PathNode> PathData, PathFillType FillType) : DrawOp;

public sealed record PushClipOp(Rect Rect, CornerRadius Radius) : DrawOp;

public sealed record PushTransformOp(Matrix3x2 Transform) : DrawOp;

public sealed record PopOp : DrawOp
{
    public static readonly PopOp Instance = new();
}

/// <summary>
/// 内部标记：本节点自身内容到此结束，之后的指令属于“子节点之上”的覆盖内容。
/// 它不会出现在最终 DrawList 里，只用于把自身内容切成两层。
/// </summary>
internal sealed record ContentBoundaryOp : DrawOp
{
    public static readonly ContentBoundaryOp Instance = new();
}

/// <summary>
/// 一个层内的有序绘制指令。它不包含层的整体变换/透明度，那些属于 LayerNode。
/// </summary>
public sealed class DrawList
{
    private readonly List<DrawOp> _ops = new();

    public IReadOnlyList<DrawOp> Ops => _ops;

    public int Count => _ops.Count;

    public void Clear() => _ops.Clear();

    internal void Add(DrawOp op) => _ops.Add(op);

    /// <summary>
    /// 按 <see cref="ContentBoundaryOp"/> 把自身内容切成两层：
    /// <paramref name="content"/> 在子节点之下，<paramref name="overlay"/> 在子节点之上。
    ///
    /// 切分时必须把边界处仍然打开的 Push 复制到两层：
    /// content 侧补对应的 Pop 保持平衡；overlay 侧先重放这些 Push，再补原有的 Pop。
    /// </summary>
    internal void SplitAtContentBoundary(DrawList content, DrawList overlay)
    {
        var active = new List<DrawOp>();
        var inOverlay = false;

        foreach (var op in _ops)
        {
            if (op is ContentBoundaryOp)
            {
                if (inOverlay)
                    continue;

                inOverlay = true;

                for (var i = active.Count - 1; i >= 0; i--)
                    content.Add(PopOp.Instance);

                foreach (var push in active)
                    overlay.Add(push);

                continue;
            }

            var target = inOverlay ? overlay : content;
            target.Add(op);

            if (op is PushClipOp or PushPathClipOp or PushTransformOp)
            {
                active.Add(op);
            }
            else if (op is PopOp && active.Count > 0)
            {
                active.RemoveAt(active.Count - 1);
            }
        }
    }
}

/// <summary>
/// 内置图标矢量图（对应 Compose 的 <c>ImageVector</c> 静态面）：路径由 Segoe Fluent Icons
/// 字形轮廓抠取（见 <see cref="IconGlyphs"/>），16px 画幅居中坐标经根组平移入 16x16 viewport。
/// 路径自带黑填充占位：元素级 TintColor 覆盖之（未给 Tint 时节点回落到此黑，调用方应传主题色）。
/// </summary>
public static class IconImages
{
    static VectorImage FromGlyph(string name, PathNode[] glyph, double size) =>
        new(name, size, size, size, size,
            new VectorGroup(
                translationX: size / 2,
                translationY: size / 2,
                children: new VectorNode[]
                {
                    new VectorPath(glyph, fill: Brush.Solid(Color.FromRgb(0, 0, 0))),
                }));

    /// <summary>U+E700 GlobalNavigationButton（窗格切换钮回退字形，16px）。</summary>
    public static VectorImage NavHamburger16 { get; } = FromGlyph("NavHamburger", IconGlyphs.NavHamburger16, 16);

    /// <summary>U+E72B Back（返回钮回退字形，16px）。</summary>
    public static VectorImage NavBack16 { get; } = FromGlyph("NavBack", IconGlyphs.NavBack16, 16);

    /// <summary>U+E712 Search（窗格检索钮字形，16px）。</summary>
    public static VectorImage NavSearch16 { get; } = FromGlyph("NavSearch", IconGlyphs.NavSearch16, 16);

    /// <summary>U+E713 Settings（设置项字形，16px）。</summary>
    public static VectorImage NavSettings16 { get; } = FromGlyph("NavSettings", IconGlyphs.NavSettings16, 16);

    /// <summary>U+E80F Home（16px）。</summary>
    public static VectorImage NavHome16 { get; } = FromGlyph("NavHome", IconGlyphs.NavHome16, 16);

    /// <summary>U+F78D Show password 眼睛（PasswordBox 显示切换字形，16px）。</summary>
    public static VectorImage Eye16 { get; } = FromGlyph("Eye", IconGlyphs.Eye16, 16);

    /// <summary>U+E73E Checkmark（选中勾，16px）。</summary>
    public static VectorImage Check16 { get; } = FromGlyph("Check", IconGlyphs.Check16, 16);

    /// <summary>U+E8BB Close（关闭，16px）。</summary>
    public static VectorImage Close16 { get; } = FromGlyph("Close", IconGlyphs.Close16, 16);

    /// <summary>U+E787 Calendar（CalendarDatePicker 头字形，12px）。</summary>
    public static VectorImage Calendar12 { get; } = FromGlyph("Calendar", IconGlyphs.Calendar12, 12);

    /// <summary>U+E8FB Accept（Date/Time 双钮接受勾，16px）。</summary>
    public static VectorImage Accept16 { get; } = FromGlyph("Accept", IconGlyphs.Accept16, 16);

    /// <summary>U+E711 Cancel（Date/Time 双钮取消叉，16px）。</summary>
    public static VectorImage Cancel16 { get; } = FromGlyph("Cancel", IconGlyphs.Cancel16, 16);

    /// <summary>U+E712 More（溢出钮横向省略号，16px）。</summary>
    public static VectorImage More16 { get; } = FromGlyph("More", IconGlyphs.More16, 16);

    /// <summary>U+E73A Basic Input 类别（16px）。</summary>
    public static VectorImage CatBasicInput16 { get; } = FromGlyph("CatBasicInput", IconGlyphs.CatBasicInput16, 16);

    /// <summary>U+E80A Collections 类别（16px）。</summary>
    public static VectorImage CatCollections16 { get; } = FromGlyph("CatCollections", IconGlyphs.CatCollections16, 16);

    /// <summary>U+EC92 Date and Time 类别（16px）。</summary>
    public static VectorImage CatDateTime16 { get; } = FromGlyph("CatDateTime", IconGlyphs.CatDateTime16, 16);

    /// <summary>U+E15F Dialogs and Flyouts 类别（16px）。</summary>
    public static VectorImage CatDialogs16 { get; } = FromGlyph("CatDialogs", IconGlyphs.CatDialogs16, 16);

    /// <summary>U+E8A1 Layout 类别（16px）。</summary>
    public static VectorImage CatLayout16 { get; } = FromGlyph("CatLayout", IconGlyphs.CatLayout16, 16);

    /// <summary>U+E74E Menus and Toolbars 类别（16px）。</summary>
    public static VectorImage CatMenus16 { get; } = FromGlyph("CatMenus", IconGlyphs.CatMenus16, 16);

    /// <summary>U+E8F2 Status and Info 类别（16px）。</summary>
    public static VectorImage CatStatus16 { get; } = FromGlyph("CatStatus", IconGlyphs.CatStatus16, 16);

    /// <summary>U+E71D 类别默认（16px）。</summary>
    public static VectorImage CatDefault16 { get; } = FromGlyph("CatDefault", IconGlyphs.CatDefault16, 16);

    /// <summary>U+E706 Brightness（亮色主题切换图标，16px）。</summary>
    public static VectorImage ThemeSun16 { get; } = FromGlyph("ThemeSun", IconGlyphs.ThemeSun16, 16);

    /// <summary>U+E708 Moon（暗色主题切换图标，16px）。</summary>
    public static VectorImage ThemeMoon16 { get; } = FromGlyph("ThemeMoon", IconGlyphs.ThemeMoon16, 16);

    /// <summary>U+E70D ChevronDown（展开箭头，8px）。</summary>
    public static VectorImage ChevronDown8 { get; } = FromGlyph("ChevronDown", IconGlyphs.ChevronDown8, 8);

    /// <summary>U+E76C 右箭头（NavigationView 展开 chevron，12px）。</summary>
    public static VectorImage ChevronRight12 { get; } = FromGlyph("ChevronRight", IconGlyphs.ChevronRight12, 12);

    /// <summary>U+E70D 下箭头（NavigationView 收起 chevron，12px）。</summary>
    public static VectorImage ChevronDown12 { get; } = FromGlyph("ChevronDown", IconGlyphs.ChevronDown12, 12);

    /// <summary>U+E70E 上箭头（Expander 展开态、折叠头展开 chevron，12px）。</summary>
    public static VectorImage ChevronUp12 { get; } = FromGlyph("ChevronUp", IconGlyphs.ChevronUp12, 12);

    /// <summary>U+EDDA ChevronRight（右箭头，8px）。</summary>
    public static VectorImage ChevronRight8 { get; } = FromGlyph("ChevronRight", IconGlyphs.ChevronRight8, 8);

}

/// <summary>
/// 绘制阶段的唯一入口。它只暴露 7 个原语和一对 push/pop 栈操作。
///
/// 绘制坐标是根坐标；<see cref="SpaceOrigin"/> / <see cref="SpaceBounds"/> 表示
/// 当前 modifier 所在的 layout 空间。链穿过 <see cref="LayoutModifierNode"/> 时
/// 会推进到它的内容空间，所以 <c>padding(8).background()</c> 画内容区，
/// <c>background().padding(8)</c> 画整个节点。
/// </summary>
public sealed class DrawScope
{
    private readonly DrawList _list;
    private int _depth;
    private Point _spaceOffset;
    private Size _spaceSize;

    internal DrawScope(Node node, DrawList list, DrawContext context)
    {
        Node = node;
        _list = list;
        Context = context;
        _spaceSize = node.Size;
    }

    internal Node Node { get; }

    public DrawContext Context { get; }

    public DrawList List => _list;

    public int Depth => _depth;

    /// <summary>当前 layout 空间原点在根坐标系里的位置。</summary>
    public Point SpaceOrigin
    {
        get
        {
            var position = Node.Position;
            return new Point(position.X + _spaceOffset.X, position.Y + _spaceOffset.Y);
        }
    }

    /// <summary>当前 layout 空间在根坐标系里的矩形。</summary>
    public Rect SpaceBounds
    {
        get
        {
            var origin = SpaceOrigin;
            return new Rect(origin.X, origin.Y, _spaceSize.Width, _spaceSize.Height);
        }
    }

    /// <summary>当前 layout 空间的尺寸。</summary>
    public Size SpaceSize => _spaceSize;

    /// <summary>进入一层 layout modifier 的内容空间；返回进入前的状态。</summary>
    internal DrawSpaceState PushLayoutSpace(Point offset, Size size)
    {
        var previous = new DrawSpaceState(_spaceOffset, _spaceSize);
        _spaceOffset = _spaceOffset.Offset(offset.X, offset.Y);
        _spaceSize = size;
        return previous;
    }

    /// <summary>恢复到进入 layout modifier 之前的空间。</summary>
    internal void PopLayoutSpace(DrawSpaceState state)
    {
        _spaceOffset = state.Offset;
        _spaceSize = state.Size;
    }

    public void Fill(Rect rect, CornerRadius radius, Color color) =>
        Fill(rect, radius, Brush.Solid(color));

    /// <summary>以画刷填充圆角矩形（渐变坐标相对矩形左上）。</summary>
    public void Fill(Rect rect, CornerRadius radius, Brush brush)
    {
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new FillRoundedRectOp(rect, radius, brush));
    }

    /// <summary>绘制圆角矩形的盒阴影（不填充；规格为空时无操作）。</summary>
    public void ShadowRoundedRect(Rect rect, CornerRadius radius, IReadOnlyList<BoxShadowSpec> shadows)
    {
        ArgumentNullException.ThrowIfNull(shadows);
        if (shadows.Count == 0)
            return;
        _list.Add(new ShadowRoundedRectOp(rect, radius, shadows));
    }

    public void Stroke(Rect rect, CornerRadius radius, Color color, double width) =>
        Stroke(rect, radius, Brush.Solid(color), width);

    /// <summary>以画刷描边圆角矩形。</summary>
    public void Stroke(Rect rect, CornerRadius radius, Brush brush, double width)
    {
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new StrokeRoundedRectOp(rect, radius, brush, width));
    }

    /// <summary>弧线描边：角度为度数，0° 在 3 点钟、正值顺时针（同 Compose DrawArc）。</summary>
    public void StrokeArc(Point center, double radius, double startAngleDegrees, double sweepAngleDegrees, double width, Color color) =>
        StrokeArc(center, radius, startAngleDegrees, sweepAngleDegrees, width, Brush.Solid(color));

    /// <summary>以画刷弧线描边。</summary>
    public void StrokeArc(Point center, double radius, double startAngleDegrees, double sweepAngleDegrees, double width, Brush brush)
    {
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new StrokeArcOp(center, radius, startAngleDegrees, sweepAngleDegrees, width, brush));
    }

    public void Text(ITextLayout layout, Point origin, Color color) =>
        Text(layout, origin, Brush.Solid(color));

    /// <summary>以画刷绘制已整形文本（渐变坐标相对文本布局 bounds 左上）。</summary>
    public void Text(ITextLayout layout, Point origin, Brush brush)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new DrawTextOp(layout, origin, brush));
    }

    public void Image(IImage image, Rect rect) =>
        _list.Add(new DrawImageOp(image, rect));

    public void Path(IPath path, Color color) =>
        Path(path, Brush.Solid(color));

    /// <summary>以画刷填充后端路径句柄。</summary>
    public void Path(IPath path, Brush brush)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new DrawPathOp(path, brush));
    }

    /// <summary>填充路径数据（坐标为当前空间坐标系中的绝对/相对混合命令序列）。</summary>
    public void FillPath(IReadOnlyList<PathNode> pathData, Color color, PathFillType fillType = PathFillType.NonZero) =>
        FillPath(pathData, Brush.Solid(color), fillType);

    /// <summary>以画刷填充路径数据（渐变坐标相对路径 bounds 左上）。</summary>
    public void FillPath(IReadOnlyList<PathNode> pathData, Brush brush, PathFillType fillType = PathFillType.NonZero)
    {
        ArgumentNullException.ThrowIfNull(pathData);
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new FillPathOp(pathData, brush, fillType));
    }

    /// <summary>描边路径数据。</summary>
    public void StrokePath(
        IReadOnlyList<PathNode> pathData, Color color, double width,
        StrokeLineCap cap = StrokeLineCap.Butt, StrokeLineJoin join = StrokeLineJoin.Miter, double miterLimit = 4) =>
        StrokePath(pathData, Brush.Solid(color), width, cap, join, miterLimit);

    /// <summary>以画刷描边路径数据。</summary>
    public void StrokePath(
        IReadOnlyList<PathNode> pathData, Brush brush, double width,
        StrokeLineCap cap = StrokeLineCap.Butt, StrokeLineJoin join = StrokeLineJoin.Miter, double miterLimit = 4)
    {
        ArgumentNullException.ThrowIfNull(pathData);
        ArgumentNullException.ThrowIfNull(brush);
        _list.Add(new StrokePathOp(pathData, brush, width, cap, join, miterLimit));
    }

    /// <summary>
    /// 以图标字形轮廓（<see cref="IconGlyphs"/>，墨迹中心为原点）填充：平移到 <paramref name="center"/>，
    /// 并按 <paramref name="scale"/> 绕中心缩放（模板 Pressed 态箭头缩放 0.875 即用此参数）。
    /// </summary>
    public void FillGlyph(PathNode[] glyph, Point center, Color color, double scale = 1)
    {
        ArgumentNullException.ThrowIfNull(glyph);
        var path = new PathNode[glyph.Length];
        for (int i = 0; i < glyph.Length; i++)
        {
            path[i] = glyph[i] switch
            {
                PathNode.MoveTo m => new PathNode.MoveTo(center.X + (m.X * scale), center.Y + (m.Y * scale)),
                PathNode.LineTo l => new PathNode.LineTo(center.X + (l.X * scale), center.Y + (l.Y * scale)),
                PathNode.QuadTo q => new PathNode.QuadTo(
                    center.X + (q.X1 * scale), center.Y + (q.Y1 * scale),
                    center.X + (q.X2 * scale), center.Y + (q.Y2 * scale)),
                PathNode.Close => PathNode.Close.Instance,
                var other => other,
            };
        }
        FillPath(path, color);
    }

    /// <summary>把矢量图按目标矩形映射绘制（viewport 等比放缩到 <paramref name="dest"/>）。</summary>
    public void DrawVector(VectorImage image, Rect dest, Color? tint = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        image.DrawTo(this, dest, tint);
    }

    public void PushClip(Rect rect, CornerRadius radius)
    {
        _list.Add(new PushClipOp(rect, radius));
        _depth++;
    }

    /// <summary>以路径区域裁剪后续绘制（路径坐标为当前变换空间）。</summary>
    public void PushPathClip(IReadOnlyList<PathNode> pathData, PathFillType fillType = PathFillType.NonZero)
    {
        ArgumentNullException.ThrowIfNull(pathData);
        _list.Add(new PushPathClipOp(pathData, fillType));
        _depth++;
    }

    public void PushTransform(Matrix3x2 transform)
    {
        _list.Add(new PushTransformOp(transform));
        _depth++;
    }

    public void Pop()
    {
        if (_depth == 0)
            throw new InvalidOperationException("Pop without matching Push.");

        _list.Add(PopOp.Instance);
        _depth--;
    }

    /// <summary>内部使用：标记“自身内容结束”。两个 DrawList 求值时会被移除。</summary>
    internal void ContentBoundary() => _list.Add(ContentBoundaryOp.Instance);

    internal void EnsureBalanced()
    {
        if (_depth != 0)
            throw new InvalidOperationException($"Draw stack is not balanced: {_depth} unclosed push(es).");
    }
}

/// <summary>
/// SegoeIcons 图标字形轮廓（墨迹包围盒中心为原点）：从系统符号字体的 glyf 表按码点提取，
/// 按模板字号换算为像素坐标。8px 组对应 <c>ScrollBarButtonArrowIconFontSize</c>（ScrollBar 箭头、
/// CalendarView 导航钮）；12px 组对应 ComboBox/NumberBox 的 FontIcon（E70D/E70E）。
/// 用 <see cref="DrawScope.FillGlyph"/> 绘制。码点与模板出处见各字段注释。
/// </summary>
public static class IconGlyphs
{
    /// <summary>U+EDDB 上箭头（ScrollBar VerticalDecrement、CalendarView PreviousButton，FontSize 8）。</summary>
    public static PathNode[] ChevronUp8 { get; } =
    {
        new PathNode.MoveTo(-3.008, 2.98), new PathNode.QuadTo(-3.215, 2.98, -3.395, 2.9),
        new PathNode.QuadTo(-3.574, 2.82, -3.709, 2.686), new PathNode.QuadTo(-3.844, 2.551, -3.922, 2.369),
        new PathNode.QuadTo(-4, 2.188, -4, 1.98), new PathNode.QuadTo(-4, 1.816, -3.955, 1.68),
        new PathNode.QuadTo(-3.91, 1.543, -3.82, 1.41), new PathNode.LineTo(-1.219, -2.375),
        new PathNode.QuadTo(-1.117, -2.523, -0.98, -2.637), new PathNode.QuadTo(-0.844, -2.75, -0.686, -2.826),
        new PathNode.QuadTo(-0.527, -2.902, -0.352, -2.941), new PathNode.QuadTo(-0.176, -2.98, 0, -2.98),
        new PathNode.QuadTo(0.176, -2.98, 0.352, -2.941), new PathNode.QuadTo(0.527, -2.902, 0.686, -2.826),
        new PathNode.QuadTo(0.844, -2.75, 0.98, -2.637), new PathNode.QuadTo(1.117, -2.523, 1.219, -2.375),
        new PathNode.LineTo(3.82, 1.41), new PathNode.QuadTo(3.91, 1.543, 3.955, 1.68),
        new PathNode.QuadTo(4, 1.816, 4, 1.98), new PathNode.QuadTo(4, 2.188, 3.922, 2.369),
        new PathNode.QuadTo(3.844, 2.551, 3.711, 2.686), new PathNode.QuadTo(3.578, 2.82, 3.396, 2.9),
        new PathNode.QuadTo(3.215, 2.98, 3.012, 2.98), new PathNode.LineTo(-3.008, 2.98),
        PathNode.Close.Instance,
    };

    /// <summary>U+EDDC 下箭头（ScrollBar VerticalIncrement、CalendarView NextButton，FontSize 8）。</summary>
    public static PathNode[] ChevronDown8 { get; } =
    {
        new PathNode.MoveTo(-4, -2), new PathNode.QuadTo(-4, -2.203, -3.922, -2.387),
        new PathNode.QuadTo(-3.844, -2.57, -3.709, -2.705), new PathNode.QuadTo(-3.574, -2.84, -3.395, -2.92),
        new PathNode.QuadTo(-3.215, -3, -3.008, -3), new PathNode.LineTo(3.012, -3),
        new PathNode.QuadTo(3.215, -3, 3.396, -2.922), new PathNode.QuadTo(3.578, -2.844, 3.711, -2.707),
        new PathNode.QuadTo(3.844, -2.57, 3.922, -2.389), new PathNode.QuadTo(4, -2.207, 4, -2.004),
        new PathNode.QuadTo(4, -1.84, 3.955, -1.703), new PathNode.QuadTo(3.91, -1.566, 3.82, -1.43),
        new PathNode.LineTo(1.219, 2.355), new PathNode.QuadTo(1.012, 2.656, 0.689, 2.828),
        new PathNode.QuadTo(0.367, 3, 0, 3), new PathNode.QuadTo(-0.367, 3, -0.689, 2.828),
        new PathNode.QuadTo(-1.012, 2.656, -1.219, 2.355), new PathNode.LineTo(-3.82, -1.43),
        new PathNode.QuadTo(-3.91, -1.563, -3.955, -1.699), new PathNode.QuadTo(-4, -1.836, -4, -2),
        PathNode.Close.Instance,
    };

/// <summary>U+E787锛圕alendar12锛孎ontSize 12锛夈€?/summary>
public static PathNode[] Calendar12 { get; } =
{
    new PathNode.MoveTo(3.047, -5.25), new PathNode.QuadTo(3.486, -5.25, 3.888, -5.071),
    new PathNode.QuadTo(4.289, -4.893, 4.591, -4.591),
    new PathNode.QuadTo(4.893, -4.289, 5.071, -3.888),
    new PathNode.QuadTo(5.25, -3.486, 5.25, -3.047), new PathNode.LineTo(5.25, 3.047),
    new PathNode.QuadTo(5.25, 3.486, 5.071, 3.888),
    new PathNode.QuadTo(4.893, 4.289, 4.591, 4.591),
    new PathNode.QuadTo(4.289, 4.893, 3.888, 5.071), new PathNode.QuadTo(3.486, 5.25, 3.047, 5.25),
    new PathNode.LineTo(-3.047, 5.25), new PathNode.QuadTo(-3.486, 5.25, -3.888, 5.071),
    new PathNode.QuadTo(-4.289, 4.893, -4.591, 4.591),
    new PathNode.QuadTo(-4.893, 4.289, -5.071, 3.888),
    new PathNode.QuadTo(-5.25, 3.486, -5.25, 3.047), new PathNode.LineTo(-5.25, -3.047),
    new PathNode.QuadTo(-5.25, -3.486, -5.071, -3.888),
    new PathNode.QuadTo(-4.893, -4.289, -4.591, -4.591),
    new PathNode.QuadTo(-4.289, -4.893, -3.888, -5.071),
    new PathNode.QuadTo(-3.486, -5.25, -3.047, -5.25), PathNode.Close.Instance,
    new PathNode.MoveTo(-3.029, -4.5), new PathNode.QuadTo(-3.328, -4.5, -3.598, -4.377),
    new PathNode.QuadTo(-3.867, -4.254, -4.066, -4.049),
    new PathNode.QuadTo(-4.266, -3.844, -4.383, -3.571),
    new PathNode.QuadTo(-4.5, -3.299, -4.5, -3.0), new PathNode.LineTo(4.5, -3.0),
    new PathNode.LineTo(4.5, -3.029), new PathNode.QuadTo(4.5, -3.322, 4.38, -3.589),
    new PathNode.QuadTo(4.26, -3.855, 4.058, -4.058),
    new PathNode.QuadTo(3.855, -4.26, 3.589, -4.38), new PathNode.QuadTo(3.322, -4.5, 3.029, -4.5),
    PathNode.Close.Instance, new PathNode.MoveTo(3.029, 4.5),
    new PathNode.QuadTo(3.322, 4.5, 3.589, 4.38), new PathNode.QuadTo(3.855, 4.26, 4.058, 4.058),
    new PathNode.QuadTo(4.26, 3.855, 4.38, 3.589), new PathNode.QuadTo(4.5, 3.322, 4.5, 3.029),
    new PathNode.LineTo(4.5, -2.25), new PathNode.LineTo(-4.5, -2.25),
    new PathNode.LineTo(-4.5, 3.029), new PathNode.QuadTo(-4.5, 3.322, -4.38, 3.589),
    new PathNode.QuadTo(-4.26, 3.855, -4.058, 4.058),
    new PathNode.QuadTo(-3.855, 4.26, -3.589, 4.38), new PathNode.QuadTo(-3.322, 4.5, -3.029, 4.5),
    PathNode.Close.Instance, new PathNode.MoveTo(-3.0, -0.0),
    new PathNode.QuadTo(-3.0, -0.158, -2.941, -0.293),
    new PathNode.QuadTo(-2.883, -0.428, -2.78, -0.53),
    new PathNode.QuadTo(-2.678, -0.633, -2.54, -0.691),
    new PathNode.QuadTo(-2.402, -0.75, -2.244, -0.75),
    new PathNode.QuadTo(-2.086, -0.75, -1.951, -0.691),
    new PathNode.QuadTo(-1.816, -0.633, -1.717, -0.533),
    new PathNode.QuadTo(-1.617, -0.434, -1.559, -0.299),
    new PathNode.QuadTo(-1.5, -0.164, -1.5, -0.006),
    new PathNode.QuadTo(-1.5, 0.152, -1.559, 0.29),
    new PathNode.QuadTo(-1.617, 0.428, -1.72, 0.53),
    new PathNode.QuadTo(-1.822, 0.633, -1.957, 0.691),
    new PathNode.QuadTo(-2.092, 0.75, -2.25, 0.75),
    new PathNode.QuadTo(-2.408, 0.75, -2.546, 0.691),
    new PathNode.QuadTo(-2.684, 0.633, -2.783, 0.533),
    new PathNode.QuadTo(-2.883, 0.434, -2.941, 0.296),
    new PathNode.QuadTo(-3.0, 0.158, -3.0, -0.0), PathNode.Close.Instance,
    new PathNode.MoveTo(-0.75, -0.0), new PathNode.QuadTo(-0.75, -0.158, -0.691, -0.293),
    new PathNode.QuadTo(-0.633, -0.428, -0.53, -0.53),
    new PathNode.QuadTo(-0.428, -0.633, -0.29, -0.691),
    new PathNode.QuadTo(-0.152, -0.75, 0.006, -0.75),
    new PathNode.QuadTo(0.164, -0.75, 0.299, -0.691),
    new PathNode.QuadTo(0.434, -0.633, 0.533, -0.533),
    new PathNode.QuadTo(0.633, -0.434, 0.691, -0.299),
    new PathNode.QuadTo(0.75, -0.164, 0.75, -0.006), new PathNode.QuadTo(0.75, 0.152, 0.691, 0.29),
    new PathNode.QuadTo(0.633, 0.428, 0.53, 0.53), new PathNode.QuadTo(0.428, 0.633, 0.293, 0.691),
    new PathNode.QuadTo(0.158, 0.75, 0.0, 0.75), new PathNode.QuadTo(-0.158, 0.75, -0.296, 0.691),
    new PathNode.QuadTo(-0.434, 0.633, -0.533, 0.533),
    new PathNode.QuadTo(-0.633, 0.434, -0.691, 0.296),
    new PathNode.QuadTo(-0.75, 0.158, -0.75, -0.0), PathNode.Close.Instance,
    new PathNode.MoveTo(3.0, -0.006), new PathNode.QuadTo(3.0, 0.152, 2.941, 0.29),
    new PathNode.QuadTo(2.883, 0.428, 2.78, 0.53), new PathNode.QuadTo(2.678, 0.633, 2.543, 0.691),
    new PathNode.QuadTo(2.408, 0.75, 2.25, 0.75), new PathNode.QuadTo(2.092, 0.75, 1.954, 0.691),
    new PathNode.QuadTo(1.816, 0.633, 1.717, 0.533),
    new PathNode.QuadTo(1.617, 0.434, 1.559, 0.296), new PathNode.QuadTo(1.5, 0.158, 1.5, -0.0),
    new PathNode.QuadTo(1.5, -0.158, 1.559, -0.293),
    new PathNode.QuadTo(1.617, -0.428, 1.72, -0.53),
    new PathNode.QuadTo(1.822, -0.633, 1.96, -0.691),
    new PathNode.QuadTo(2.098, -0.75, 2.256, -0.75),
    new PathNode.QuadTo(2.414, -0.75, 2.549, -0.691),
    new PathNode.QuadTo(2.684, -0.633, 2.783, -0.533),
    new PathNode.QuadTo(2.883, -0.434, 2.941, -0.299),
    new PathNode.QuadTo(3.0, -0.164, 3.0, -0.006), PathNode.Close.Instance,
    new PathNode.MoveTo(-1.5, 2.25), new PathNode.QuadTo(-1.5, 2.408, -1.559, 2.543),
    new PathNode.QuadTo(-1.617, 2.678, -1.72, 2.78),
    new PathNode.QuadTo(-1.822, 2.883, -1.96, 2.941),
    new PathNode.QuadTo(-2.098, 3.0, -2.256, 3.0), new PathNode.QuadTo(-2.414, 3.0, -2.549, 2.941),
    new PathNode.QuadTo(-2.684, 2.883, -2.783, 2.783),
    new PathNode.QuadTo(-2.883, 2.684, -2.941, 2.549),
    new PathNode.QuadTo(-3.0, 2.414, -3.0, 2.256), new PathNode.QuadTo(-3.0, 2.098, -2.941, 1.96),
    new PathNode.QuadTo(-2.883, 1.822, -2.78, 1.72),
    new PathNode.QuadTo(-2.678, 1.617, -2.543, 1.559),
    new PathNode.QuadTo(-2.408, 1.5, -2.25, 1.5), new PathNode.QuadTo(-2.092, 1.5, -1.954, 1.559),
    new PathNode.QuadTo(-1.816, 1.617, -1.717, 1.717),
    new PathNode.QuadTo(-1.617, 1.816, -1.559, 1.954),
    new PathNode.QuadTo(-1.5, 2.092, -1.5, 2.25), PathNode.Close.Instance,
    new PathNode.MoveTo(0.75, 2.25), new PathNode.QuadTo(0.75, 2.408, 0.691, 2.543),
    new PathNode.QuadTo(0.633, 2.678, 0.53, 2.78), new PathNode.QuadTo(0.428, 2.883, 0.29, 2.941),
    new PathNode.QuadTo(0.152, 3.0, -0.006, 3.0), new PathNode.QuadTo(-0.164, 3.0, -0.299, 2.941),
    new PathNode.QuadTo(-0.434, 2.883, -0.533, 2.783),
    new PathNode.QuadTo(-0.633, 2.684, -0.691, 2.549),
    new PathNode.QuadTo(-0.75, 2.414, -0.75, 2.256),
    new PathNode.QuadTo(-0.75, 2.098, -0.691, 1.96),
    new PathNode.QuadTo(-0.633, 1.822, -0.53, 1.72),
    new PathNode.QuadTo(-0.428, 1.617, -0.293, 1.559), new PathNode.QuadTo(-0.158, 1.5, 0.0, 1.5),
    new PathNode.QuadTo(0.158, 1.5, 0.296, 1.559), new PathNode.QuadTo(0.434, 1.617, 0.533, 1.717),
    new PathNode.QuadTo(0.633, 1.816, 0.691, 1.954), new PathNode.QuadTo(0.75, 2.092, 0.75, 2.25),
    PathNode.Close.Instance,
};

/// <summary>U+E8FB锛圓ccept16锛孎ontSize 16锛夈€?/summary>
public static PathNode[] Accept16 { get; } =
{
    new PathNode.MoveTo(-8.0, -0.0), new PathNode.QuadTo(-8.0, -0.203, -7.852, -0.352),
    new PathNode.QuadTo(-7.703, -0.5, -7.5, -0.5),
    new PathNode.QuadTo(-7.297, -0.5, -7.148, -0.352), new PathNode.LineTo(-2.5, 4.289),
    new PathNode.LineTo(7.148, -5.352), new PathNode.QuadTo(7.297, -5.5, 7.5, -5.5),
    new PathNode.QuadTo(7.703, -5.5, 7.852, -5.352), new PathNode.QuadTo(8.0, -5.203, 8.0, -5.0),
    new PathNode.QuadTo(8.0, -4.797, 7.852, -4.648), new PathNode.LineTo(-2.148, 5.352),
    new PathNode.QuadTo(-2.297, 5.5, -2.5, 5.5), new PathNode.QuadTo(-2.703, 5.5, -2.852, 5.352),
    new PathNode.LineTo(-7.852, 0.352), new PathNode.QuadTo(-8.0, 0.203, -8.0, -0.0),
    PathNode.Close.Instance,
};

/// <summary>U+E711锛圕ancel16锛孎ontSize 16锛夈€?/summary>
public static PathNode[] Cancel16 { get; } =
{
    new PathNode.MoveTo(0.703, -0.0), new PathNode.LineTo(5.352, 4.648),
    new PathNode.QuadTo(5.5, 4.797, 5.5, 5.0), new PathNode.QuadTo(5.5, 5.203, 5.352, 5.352),
    new PathNode.QuadTo(5.203, 5.5, 5.0, 5.5), new PathNode.QuadTo(4.797, 5.5, 4.648, 5.352),
    new PathNode.LineTo(0.0, 0.703), new PathNode.LineTo(-4.648, 5.352),
    new PathNode.QuadTo(-4.797, 5.5, -5.0, 5.5), new PathNode.QuadTo(-5.203, 5.5, -5.352, 5.352),
    new PathNode.QuadTo(-5.5, 5.203, -5.5, 5.0), new PathNode.QuadTo(-5.5, 4.797, -5.352, 4.648),
    new PathNode.LineTo(-0.703, -0.0), new PathNode.LineTo(-5.352, -4.648),
    new PathNode.QuadTo(-5.5, -4.797, -5.5, -5.0),
    new PathNode.QuadTo(-5.5, -5.203, -5.352, -5.352),
    new PathNode.QuadTo(-5.203, -5.5, -5.0, -5.5),
    new PathNode.QuadTo(-4.797, -5.5, -4.648, -5.352), new PathNode.LineTo(0.0, -0.703),
    new PathNode.LineTo(4.648, -5.352), new PathNode.QuadTo(4.797, -5.5, 5.0, -5.5),
    new PathNode.QuadTo(5.203, -5.5, 5.352, -5.352), new PathNode.QuadTo(5.5, -5.203, 5.5, -5.0),
    new PathNode.QuadTo(5.5, -4.797, 5.352, -4.648), PathNode.Close.Instance,
};


    /// <summary>U+EDD9 左箭头（ScrollBar HorizontalDecrement，FontSize 8）。</summary>
    public static PathNode[] ChevronLeft8 { get; } =
    {
        new PathNode.MoveTo(-3, 0), new PathNode.QuadTo(-3, -0.367, -2.828, -0.689),
        new PathNode.QuadTo(-2.656, -1.012, -2.355, -1.219), new PathNode.LineTo(1.43, -3.82),
        new PathNode.QuadTo(1.563, -3.91, 1.699, -3.955), new PathNode.QuadTo(1.836, -4, 2, -4),
        new PathNode.QuadTo(2.203, -4, 2.387, -3.922), new PathNode.QuadTo(2.57, -3.844, 2.705, -3.709),
        new PathNode.QuadTo(2.84, -3.574, 2.92, -3.395), new PathNode.QuadTo(3, -3.215, 3, -3.008),
        new PathNode.LineTo(3, 3.008), new PathNode.QuadTo(3, 3.215, 2.92, 3.395),
        new PathNode.QuadTo(2.84, 3.574, 2.705, 3.709), new PathNode.QuadTo(2.57, 3.844, 2.387, 3.922),
        new PathNode.QuadTo(2.203, 4, 2, 4), new PathNode.QuadTo(1.691, 4, 1.43, 3.82),
        new PathNode.LineTo(-2.355, 1.219), new PathNode.QuadTo(-2.656, 1.012, -2.828, 0.689),
        new PathNode.QuadTo(-3, 0.367, -3, 0), PathNode.Close.Instance,
    };

    /// <summary>U+EDDA 右箭头（ScrollBar HorizontalIncrement，FontSize 8）。</summary>
    public static PathNode[] ChevronRight8 { get; } =
    {
        new PathNode.MoveTo(-3, 3.008), new PathNode.LineTo(-3, -3.008),
        new PathNode.QuadTo(-3, -3.215, -2.92, -3.395), new PathNode.QuadTo(-2.84, -3.574, -2.705, -3.709),
        new PathNode.QuadTo(-2.57, -3.844, -2.389, -3.922), new PathNode.QuadTo(-2.207, -4, -2, -4),
        new PathNode.QuadTo(-1.691, -4, -1.43, -3.82), new PathNode.LineTo(2.355, -1.219),
        new PathNode.QuadTo(2.66, -1.008, 2.83, -0.688), new PathNode.QuadTo(3, -0.367, 3, 0),
        new PathNode.QuadTo(3, 0.367, 2.83, 0.688), new PathNode.QuadTo(2.66, 1.008, 2.355, 1.219),
        new PathNode.LineTo(-1.43, 3.82), new PathNode.QuadTo(-1.691, 4, -2, 4),
        new PathNode.QuadTo(-2.207, 4, -2.389, 3.922), new PathNode.QuadTo(-2.57, 3.844, -2.705, 3.709),
        new PathNode.QuadTo(-2.84, 3.574, -2.92, 3.395), new PathNode.QuadTo(-3, 3.215, -3, 3.008),
        PathNode.Close.Instance,
    };

    /// <summary>U+E70E 上箭头（ComboBox 展开态、NumberBox UpSpinButton，FontSize 12）。</summary>
    public static PathNode[] ChevronUp12 { get; } =
    {
        new PathNode.MoveTo(-4.5, 2.063), new PathNode.QuadTo(-4.5, 1.91, -4.389, 1.799),
        new PathNode.LineTo(-0.264, -2.326), new PathNode.QuadTo(-0.152, -2.438, 0, -2.438),
        new PathNode.QuadTo(0.152, -2.438, 0.264, -2.326), new PathNode.LineTo(4.389, 1.799),
        new PathNode.QuadTo(4.5, 1.91, 4.5, 2.063), new PathNode.QuadTo(4.5, 2.215, 4.389, 2.326),
        new PathNode.QuadTo(4.277, 2.438, 4.125, 2.438), new PathNode.QuadTo(3.973, 2.438, 3.861, 2.326),
        new PathNode.LineTo(0, -1.529), new PathNode.LineTo(-3.861, 2.326),
        new PathNode.QuadTo(-3.973, 2.438, -4.125, 2.438), new PathNode.QuadTo(-4.277, 2.438, -4.389, 2.326),
        new PathNode.QuadTo(-4.5, 2.215, -4.5, 2.063), PathNode.Close.Instance,
    };

    /// <summary>U+E76C（Segoe Fluent Icons 抠取轮廓，12.0px）。</summary>
    public static PathNode[] ChevronRight12 { get; } =
    {
        new PathNode.MoveTo(-2.438, 4.125), new PathNode.QuadTo(-2.438, 3.973, -2.326, 3.861),
        new PathNode.LineTo(1.529, 0), new PathNode.LineTo(-2.326, -3.861),
        new PathNode.QuadTo(-2.438, -3.973, -2.438, -4.125),
        new PathNode.QuadTo(-2.438, -4.277, -2.326, -4.389),
        new PathNode.QuadTo(-2.215, -4.5, -2.062, -4.5),
        new PathNode.QuadTo(-1.91, -4.5, -1.799, -4.389), new PathNode.LineTo(2.326, -0.264),
        new PathNode.QuadTo(2.438, -0.152, 2.438, 0), new PathNode.QuadTo(2.438, 0.152, 2.326, 0.264),
        new PathNode.LineTo(-1.799, 4.389), new PathNode.QuadTo(-1.91, 4.5, -2.062, 4.5),
        new PathNode.QuadTo(-2.215, 4.5, -2.326, 4.389),
        new PathNode.QuadTo(-2.438, 4.277, -2.438, 4.125), PathNode.Close.Instance,
    };
    /// <summary>U+E70D 下箭头（ComboBox 收起态、NumberBox DownSpinButton，FontSize 12）。</summary>
    public static PathNode[] ChevronDown12 { get; } =
    {
        new PathNode.MoveTo(-4.5, -2.063), new PathNode.QuadTo(-4.5, -2.215, -4.389, -2.326),
        new PathNode.QuadTo(-4.277, -2.438, -4.125, -2.438), new PathNode.QuadTo(-3.973, -2.438, -3.861, -2.326),
        new PathNode.LineTo(0, 1.529), new PathNode.LineTo(3.861, -2.326),
        new PathNode.QuadTo(3.973, -2.438, 4.125, -2.438), new PathNode.QuadTo(4.277, -2.438, 4.389, -2.326),
        new PathNode.QuadTo(4.5, -2.215, 4.5, -2.063), new PathNode.QuadTo(4.5, -1.91, 4.389, -1.799),
        new PathNode.LineTo(0.264, 2.326), new PathNode.QuadTo(0.152, 2.438, 0, 2.438),
        new PathNode.QuadTo(-0.152, 2.438, -0.264, 2.326), new PathNode.LineTo(-4.389, -1.799),
        new PathNode.QuadTo(-4.5, -1.91, -4.5, -2.063), PathNode.Close.Instance,
    };


    // —— 以下字形轮廓自 SegoeIcons.ttf 抠取（16px 画幅，字形边界居中，y 朝下），禁止手绘近似。 ——
    /// <summary>U+E700（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] NavHamburger16 { get; } =
    {
        new PathNode.MoveTo(-7.5, -4.5), new PathNode.QuadTo(-7.703, -4.5, -7.852, -4.648),
        new PathNode.QuadTo(-8, -4.797, -8, -5), new PathNode.QuadTo(-8, -5.203, -7.852, -5.352),
        new PathNode.QuadTo(-7.703, -5.5, -7.5, -5.5), new PathNode.LineTo(7.5, -5.5),
        new PathNode.QuadTo(7.703, -5.5, 7.852, -5.352), new PathNode.QuadTo(8, -5.203, 8, -5),
        new PathNode.QuadTo(8, -4.797, 7.852, -4.648), new PathNode.QuadTo(7.703, -4.5, 7.5, -4.5),
        PathNode.Close.Instance, new PathNode.MoveTo(-7.5, 0.5),
        new PathNode.QuadTo(-7.703, 0.5, -7.852, 0.352), new PathNode.QuadTo(-8, 0.203, -8, 0),
        new PathNode.QuadTo(-8, -0.203, -7.852, -0.352), new PathNode.QuadTo(-7.703, -0.5, -7.5, -0.5),
        new PathNode.LineTo(7.5, -0.5), new PathNode.QuadTo(7.703, -0.5, 7.852, -0.352),
        new PathNode.QuadTo(8, -0.203, 8, 0), new PathNode.QuadTo(8, 0.203, 7.852, 0.352),
        new PathNode.QuadTo(7.703, 0.5, 7.5, 0.5), PathNode.Close.Instance,
        new PathNode.MoveTo(-7.5, 5.5), new PathNode.QuadTo(-7.703, 5.5, -7.852, 5.352),
        new PathNode.QuadTo(-8, 5.203, -8, 5), new PathNode.QuadTo(-8, 4.797, -7.852, 4.648),
        new PathNode.QuadTo(-7.703, 4.5, -7.5, 4.5), new PathNode.LineTo(7.5, 4.5),
        new PathNode.QuadTo(7.703, 4.5, 7.852, 4.648), new PathNode.QuadTo(8, 4.797, 8, 5),
        new PathNode.QuadTo(8, 5.203, 7.852, 5.352), new PathNode.QuadTo(7.703, 5.5, 7.5, 5.5),
        PathNode.Close.Instance,
    };

    /// <summary>U+E72B（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] NavBack16 { get; } =
    {
        new PathNode.MoveTo(8, 0), new PathNode.QuadTo(8, 0.203, 7.852, 0.352),
        new PathNode.QuadTo(7.703, 0.5, 7.5, 0.5), new PathNode.LineTo(-6.289, 0.5),
        new PathNode.LineTo(-0.148, 6.648), new PathNode.QuadTo(0.0, 6.797, 0, 7),
        new PathNode.QuadTo(0.0, 7.203, -0.148, 7.352), new PathNode.QuadTo(-0.297, 7.5, -0.5, 7.5),
        new PathNode.QuadTo(-0.703, 7.5, -0.852, 7.352), new PathNode.LineTo(-7.828, 0.375),
        new PathNode.QuadTo(-7.914, 0.289, -7.957, 0.203), new PathNode.QuadTo(-8, 0.117, -8, 0),
        new PathNode.QuadTo(-8, -0.117, -7.957, -0.203),
        new PathNode.QuadTo(-7.914, -0.289, -7.828, -0.375), new PathNode.LineTo(-0.852, -7.352),
        new PathNode.QuadTo(-0.703, -7.5, -0.5, -7.5),
        new PathNode.QuadTo(-0.297, -7.5, -0.148, -7.352), new PathNode.QuadTo(0.0, -7.203, 0, -7),
        new PathNode.QuadTo(0.0, -6.797, -0.148, -6.648), new PathNode.LineTo(-6.289, -0.5),
        new PathNode.LineTo(7.5, -0.5), new PathNode.QuadTo(7.703, -0.5, 7.852, -0.352),
        new PathNode.QuadTo(8, -0.203, 8, 0), PathNode.Close.Instance,
    };

    /// <summary>U+E712（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] NavSearch16 { get; } =
    {
        new PathNode.MoveTo(-6.25, 0), new PathNode.QuadTo(-6.25, -0.258, -6.148, -0.484),
        new PathNode.QuadTo(-6.047, -0.711, -5.879, -0.879),
        new PathNode.QuadTo(-5.711, -1.047, -5.484, -1.148),
        new PathNode.QuadTo(-5.258, -1.25, -5, -1.25),
        new PathNode.QuadTo(-4.742, -1.25, -4.516, -1.148),
        new PathNode.QuadTo(-4.289, -1.047, -4.121, -0.879),
        new PathNode.QuadTo(-3.953, -0.711, -3.852, -0.484),
        new PathNode.QuadTo(-3.75, -0.258, -3.75, 0), new PathNode.QuadTo(-3.75, 0.258, -3.852, 0.484),
        new PathNode.QuadTo(-3.953, 0.711, -4.121, 0.879),
        new PathNode.QuadTo(-4.289, 1.047, -4.516, 1.148), new PathNode.QuadTo(-4.742, 1.25, -5, 1.25),
        new PathNode.QuadTo(-5.258, 1.25, -5.484, 1.148),
        new PathNode.QuadTo(-5.711, 1.047, -5.879, 0.879),
        new PathNode.QuadTo(-6.047, 0.711, -6.148, 0.484), new PathNode.QuadTo(-6.25, 0.258, -6.25, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(-1.25, 0),
        new PathNode.QuadTo(-1.25, -0.258, -1.148, -0.484),
        new PathNode.QuadTo(-1.047, -0.711, -0.879, -0.879),
        new PathNode.QuadTo(-0.711, -1.047, -0.484, -1.148),
        new PathNode.QuadTo(-0.258, -1.25, 0, -1.25), new PathNode.QuadTo(0.258, -1.25, 0.484, -1.148),
        new PathNode.QuadTo(0.711, -1.047, 0.879, -0.879),
        new PathNode.QuadTo(1.047, -0.711, 1.148, -0.484), new PathNode.QuadTo(1.25, -0.258, 1.25, 0),
        new PathNode.QuadTo(1.25, 0.258, 1.148, 0.484), new PathNode.QuadTo(1.047, 0.711, 0.879, 0.879),
        new PathNode.QuadTo(0.711, 1.047, 0.484, 1.148), new PathNode.QuadTo(0.258, 1.25, 0, 1.25),
        new PathNode.QuadTo(-0.258, 1.25, -0.484, 1.148),
        new PathNode.QuadTo(-0.711, 1.047, -0.879, 0.879),
        new PathNode.QuadTo(-1.047, 0.711, -1.148, 0.484), new PathNode.QuadTo(-1.25, 0.258, -1.25, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(3.75, 0),
        new PathNode.QuadTo(3.75, -0.258, 3.852, -0.484),
        new PathNode.QuadTo(3.953, -0.711, 4.121, -0.879),
        new PathNode.QuadTo(4.289, -1.047, 4.516, -1.148), new PathNode.QuadTo(4.742, -1.25, 5, -1.25),
        new PathNode.QuadTo(5.258, -1.25, 5.484, -1.148),
        new PathNode.QuadTo(5.711, -1.047, 5.879, -0.879),
        new PathNode.QuadTo(6.047, -0.711, 6.148, -0.484), new PathNode.QuadTo(6.25, -0.258, 6.25, 0),
        new PathNode.QuadTo(6.25, 0.258, 6.148, 0.484), new PathNode.QuadTo(6.047, 0.711, 5.879, 0.879),
        new PathNode.QuadTo(5.711, 1.047, 5.484, 1.148), new PathNode.QuadTo(5.258, 1.25, 5, 1.25),
        new PathNode.QuadTo(4.742, 1.25, 4.516, 1.148), new PathNode.QuadTo(4.289, 1.047, 4.121, 0.879),
        new PathNode.QuadTo(3.953, 0.711, 3.852, 0.484), new PathNode.QuadTo(3.75, 0.258, 3.75, 0),
        PathNode.Close.Instance,
    };

    /// <summary>U+E713（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] NavSettings16 { get; } =
    {
        new PathNode.MoveTo(-3.305, 4.789), new PathNode.QuadTo(-3.578, 4.789, -3.844, 4.891),
        new PathNode.QuadTo(-4.039, 4.969, -4.242, 5.055), new PathNode.LineTo(-4.5, 5.164),
        new PathNode.QuadTo(-4.695, 5.25, -4.898, 5.328),
        new PathNode.QuadTo(-5.164, 5.43, -5.438, 5.43),
        new PathNode.QuadTo(-5.672, 5.43, -5.867, 5.332),
        new PathNode.QuadTo(-6.062, 5.234, -6.219, 5.055),
        new PathNode.QuadTo(-6.32, 4.938, -6.457, 4.742),
        new PathNode.QuadTo(-6.594, 4.547, -6.742, 4.312),
        new PathNode.QuadTo(-6.891, 4.078, -7.039, 3.816),
        new PathNode.QuadTo(-7.188, 3.555, -7.301, 3.309),
        new PathNode.QuadTo(-7.414, 3.062, -7.484, 2.844),
        new PathNode.QuadTo(-7.555, 2.625, -7.555, 2.477),
        new PathNode.QuadTo(-7.555, 2.195, -7.414, 1.973),
        new PathNode.QuadTo(-7.273, 1.75, -7.066, 1.566),
        new PathNode.QuadTo(-6.859, 1.383, -6.613, 1.219),
        new PathNode.QuadTo(-6.367, 1.055, -6.16, 0.871),
        new PathNode.QuadTo(-5.953, 0.688, -5.812, 0.48), new PathNode.QuadTo(-5.672, 0.273, -5.672, 0),
        new PathNode.QuadTo(-5.672, -0.266, -5.812, -0.477),
        new PathNode.QuadTo(-5.953, -0.688, -6.164, -0.871),
        new PathNode.QuadTo(-6.375, -1.055, -6.617, -1.227),
        new PathNode.QuadTo(-6.859, -1.398, -7.07, -1.59),
        new PathNode.QuadTo(-7.281, -1.781, -7.422, -2),
        new PathNode.QuadTo(-7.562, -2.219, -7.562, -2.5),
        new PathNode.QuadTo(-7.562, -2.641, -7.488, -2.859),
        new PathNode.QuadTo(-7.414, -3.078, -7.297, -3.328),
        new PathNode.QuadTo(-7.18, -3.578, -7.027, -3.84),
        new PathNode.QuadTo(-6.875, -4.102, -6.723, -4.34),
        new PathNode.QuadTo(-6.57, -4.578, -6.43, -4.773),
        new PathNode.QuadTo(-6.289, -4.969, -6.188, -5.078),
        new PathNode.QuadTo(-6.031, -5.25, -5.832, -5.344),
        new PathNode.QuadTo(-5.633, -5.438, -5.406, -5.438),
        new PathNode.QuadTo(-5.133, -5.438, -4.875, -5.336),
        new PathNode.QuadTo(-4.617, -5.234, -4.359, -5.113),
        new PathNode.QuadTo(-4.102, -4.992, -3.84, -4.891),
        new PathNode.QuadTo(-3.578, -4.789, -3.305, -4.789),
        new PathNode.QuadTo(-2.953, -4.789, -2.699, -5.004),
        new PathNode.QuadTo(-2.445, -5.219, -2.383, -5.562), new PathNode.LineTo(-2.102, -7.094),
        new PathNode.QuadTo(-2.039, -7.422, -1.816, -7.633),
        new PathNode.QuadTo(-1.594, -7.844, -1.266, -7.906),
        new PathNode.QuadTo(-0.953, -7.961, -0.633, -7.98), new PathNode.QuadTo(-0.312, -8, 0, -8),
        new PathNode.QuadTo(0.328, -8, 0.656, -7.977),
        new PathNode.QuadTo(0.984, -7.953, 1.305, -7.891),
        new PathNode.QuadTo(1.633, -7.828, 1.844, -7.617),
        new PathNode.QuadTo(2.055, -7.406, 2.117, -7.078),
        new PathNode.QuadTo(2.156, -6.891, 2.188, -6.695), new PathNode.LineTo(2.312, -5.945),
        new PathNode.QuadTo(2.352, -5.758, 2.383, -5.562),
        new PathNode.QuadTo(2.445, -5.227, 2.703, -5.008),
        new PathNode.QuadTo(2.961, -4.789, 3.305, -4.789),
        new PathNode.QuadTo(3.578, -4.789, 3.844, -4.891),
        new PathNode.QuadTo(4.047, -4.969, 4.242, -5.055), new PathNode.LineTo(4.5, -5.164),
        new PathNode.QuadTo(4.703, -5.25, 4.898, -5.328),
        new PathNode.QuadTo(5.164, -5.43, 5.438, -5.43),
        new PathNode.QuadTo(5.68, -5.43, 5.871, -5.332),
        new PathNode.QuadTo(6.062, -5.234, 6.219, -5.055),
        new PathNode.QuadTo(6.32, -4.938, 6.457, -4.742),
        new PathNode.QuadTo(6.594, -4.547, 6.742, -4.312),
        new PathNode.QuadTo(6.891, -4.078, 7.039, -3.816),
        new PathNode.QuadTo(7.188, -3.555, 7.301, -3.309),
        new PathNode.QuadTo(7.414, -3.062, 7.484, -2.844),
        new PathNode.QuadTo(7.555, -2.625, 7.555, -2.477),
        new PathNode.QuadTo(7.555, -2.188, 7.414, -1.969),
        new PathNode.QuadTo(7.273, -1.75, 7.066, -1.566),
        new PathNode.QuadTo(6.859, -1.383, 6.613, -1.219),
        new PathNode.QuadTo(6.367, -1.055, 6.16, -0.871),
        new PathNode.QuadTo(5.953, -0.688, 5.812, -0.48), new PathNode.QuadTo(5.672, -0.273, 5.672, 0),
        new PathNode.QuadTo(5.672, 0.266, 5.812, 0.477),
        new PathNode.QuadTo(5.953, 0.688, 6.164, 0.871),
        new PathNode.QuadTo(6.375, 1.055, 6.617, 1.227), new PathNode.QuadTo(6.859, 1.398, 7.07, 1.59),
        new PathNode.QuadTo(7.281, 1.781, 7.422, 2), new PathNode.QuadTo(7.562, 2.219, 7.562, 2.5),
        new PathNode.QuadTo(7.562, 2.656, 7.488, 2.871),
        new PathNode.QuadTo(7.414, 3.086, 7.297, 3.336), new PathNode.QuadTo(7.18, 3.586, 7.027, 3.844),
        new PathNode.QuadTo(6.875, 4.102, 6.723, 4.336), new PathNode.QuadTo(6.57, 4.57, 6.426, 4.766),
        new PathNode.QuadTo(6.281, 4.961, 6.18, 5.078), new PathNode.QuadTo(6.023, 5.25, 5.832, 5.344),
        new PathNode.QuadTo(5.641, 5.438, 5.414, 5.438),
        new PathNode.QuadTo(5.156, 5.438, 4.887, 5.336),
        new PathNode.QuadTo(4.617, 5.234, 4.352, 5.113), new PathNode.QuadTo(4.086, 4.992, 3.82, 4.891),
        new PathNode.QuadTo(3.555, 4.789, 3.305, 4.789), new PathNode.QuadTo(2.961, 4.789, 2.773, 4.93),
        new PathNode.QuadTo(2.586, 5.07, 2.484, 5.293), new PathNode.QuadTo(2.383, 5.516, 2.34, 5.785),
        new PathNode.QuadTo(2.297, 6.055, 2.25, 6.305), new PathNode.LineTo(2.102, 7.094),
        new PathNode.QuadTo(2.039, 7.43, 1.82, 7.637), new PathNode.QuadTo(1.602, 7.844, 1.266, 7.906),
        new PathNode.QuadTo(0.953, 7.961, 0.637, 7.98), new PathNode.QuadTo(0.32, 8, 0, 8),
        new PathNode.QuadTo(-0.328, 8, -0.656, 7.977),
        new PathNode.QuadTo(-0.984, 7.953, -1.305, 7.891),
        new PathNode.QuadTo(-1.633, 7.828, -1.844, 7.613),
        new PathNode.QuadTo(-2.055, 7.398, -2.117, 7.07),
        new PathNode.QuadTo(-2.172, 6.789, -2.219, 6.508), new PathNode.LineTo(-2.281, 6.125),
        new PathNode.QuadTo(-2.328, 5.844, -2.383, 5.562),
        new PathNode.QuadTo(-2.445, 5.227, -2.703, 5.008),
        new PathNode.QuadTo(-2.961, 4.789, -3.305, 4.789), PathNode.Close.Instance,
        new PathNode.MoveTo(1.117, 6.922), new PathNode.QuadTo(1.148, 6.75, 1.188, 6.496),
        new PathNode.QuadTo(1.227, 6.242, 1.273, 5.977), new PathNode.QuadTo(1.32, 5.711, 1.375, 5.469),
        new PathNode.QuadTo(1.43, 5.227, 1.484, 5.078), new PathNode.QuadTo(1.703, 4.492, 2.188, 4.141),
        new PathNode.QuadTo(2.672, 3.789, 3.305, 3.789),
        new PathNode.QuadTo(3.516, 3.789, 3.793, 3.863), new PathNode.QuadTo(4.07, 3.938, 4.363, 4.039),
        new PathNode.QuadTo(4.656, 4.141, 4.93, 4.25), new PathNode.QuadTo(5.203, 4.359, 5.414, 4.438),
        new PathNode.QuadTo(5.781, 4, 6.062, 3.512), new PathNode.QuadTo(6.344, 3.023, 6.555, 2.5),
        new PathNode.LineTo(6.555, 2.492), new PathNode.LineTo(5.359, 1.477),
        new PathNode.QuadTo(5.031, 1.203, 4.852, 0.816), new PathNode.QuadTo(4.672, 0.43, 4.672, 0),
        new PathNode.QuadTo(4.672, -0.43, 4.855, -0.82),
        new PathNode.QuadTo(5.039, -1.211, 5.367, -1.484), new PathNode.LineTo(6.547, -2.469),
        new PathNode.LineTo(6.547, -2.477), new PathNode.QuadTo(6.547, -2.484, 6.516, -2.566),
        new PathNode.QuadTo(6.484, -2.648, 6.477, -2.656),
        new PathNode.QuadTo(6.289, -3.141, 6.027, -3.582),
        new PathNode.QuadTo(5.766, -4.023, 5.438, -4.43), new PathNode.LineTo(5.43, -4.43),
        new PathNode.LineTo(3.961, -3.898), new PathNode.QuadTo(3.648, -3.789, 3.32, -3.789),
        new PathNode.QuadTo(2.789, -3.789, 2.344, -4.047),
        new PathNode.QuadTo(1.969, -4.258, 1.723, -4.609),
        new PathNode.QuadTo(1.477, -4.961, 1.398, -5.383), new PathNode.LineTo(1.133, -6.906),
        new PathNode.QuadTo(0.57, -7, 0, -7), new PathNode.QuadTo(-0.281, -7, -0.562, -6.98),
        new PathNode.QuadTo(-0.844, -6.961, -1.117, -6.922),
        new PathNode.QuadTo(-1.188, -6.531, -1.25, -6.148),
        new PathNode.QuadTo(-1.312, -5.766, -1.398, -5.383),
        new PathNode.QuadTo(-1.469, -5.039, -1.641, -4.746),
        new PathNode.QuadTo(-1.812, -4.453, -2.062, -4.242),
        new PathNode.QuadTo(-2.312, -4.031, -2.625, -3.91),
        new PathNode.QuadTo(-2.938, -3.789, -3.297, -3.789),
        new PathNode.QuadTo(-3.648, -3.789, -3.961, -3.906), new PathNode.LineTo(-3.969, -3.906),
        new PathNode.LineTo(-5.406, -4.438), new PathNode.LineTo(-5.414, -4.438),
        new PathNode.QuadTo(-5.773, -3.992, -6.062, -3.512),
        new PathNode.QuadTo(-6.352, -3.031, -6.555, -2.5), new PathNode.LineTo(-6.555, -2.492),
        new PathNode.LineTo(-5.359, -1.477), new PathNode.QuadTo(-5.031, -1.203, -4.852, -0.816),
        new PathNode.QuadTo(-4.672, -0.43, -4.672, 0), new PathNode.QuadTo(-4.672, 0.43, -4.855, 0.82),
        new PathNode.QuadTo(-5.039, 1.211, -5.367, 1.484), new PathNode.LineTo(-6.547, 2.469),
        new PathNode.LineTo(-6.547, 2.477), new PathNode.QuadTo(-6.547, 2.484, -6.516, 2.566),
        new PathNode.QuadTo(-6.484, 2.648, -6.477, 2.656),
        new PathNode.QuadTo(-6.289, 3.141, -6.027, 3.582),
        new PathNode.QuadTo(-5.766, 4.023, -5.438, 4.43), new PathNode.LineTo(-5.43, 4.43),
        new PathNode.LineTo(-3.961, 3.898), new PathNode.QuadTo(-3.648, 3.789, -3.32, 3.789),
        new PathNode.QuadTo(-2.789, 3.789, -2.344, 4.047),
        new PathNode.QuadTo(-1.969, 4.258, -1.723, 4.609),
        new PathNode.QuadTo(-1.477, 4.961, -1.398, 5.383), new PathNode.LineTo(-1.133, 6.906),
        new PathNode.QuadTo(-0.57, 7, 0, 7), new PathNode.QuadTo(0.281, 7, 0.562, 6.98),
        new PathNode.QuadTo(0.844, 6.961, 1.117, 6.922), PathNode.Close.Instance,
        new PathNode.MoveTo(-3, 0), new PathNode.QuadTo(-3, -0.625, -2.766, -1.172),
        new PathNode.QuadTo(-2.531, -1.719, -2.125, -2.125),
        new PathNode.QuadTo(-1.719, -2.531, -1.172, -2.766), new PathNode.QuadTo(-0.625, -3, 0, -3),
        new PathNode.QuadTo(0.625, -3, 1.172, -2.766),
        new PathNode.QuadTo(1.719, -2.531, 2.125, -2.125),
        new PathNode.QuadTo(2.531, -1.719, 2.766, -1.172), new PathNode.QuadTo(3, -0.625, 3, 0),
        new PathNode.QuadTo(3, 0.625, 2.766, 1.172), new PathNode.QuadTo(2.531, 1.719, 2.125, 2.125),
        new PathNode.QuadTo(1.719, 2.531, 1.172, 2.766), new PathNode.QuadTo(0.625, 3, 0, 3),
        new PathNode.QuadTo(-0.625, 3, -1.172, 2.766),
        new PathNode.QuadTo(-1.719, 2.531, -2.125, 2.125),
        new PathNode.QuadTo(-2.531, 1.719, -2.766, 1.172), new PathNode.QuadTo(-3, 0.625, -3, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(2, 0),
        new PathNode.QuadTo(2, -0.414, 1.844, -0.777),
        new PathNode.QuadTo(1.688, -1.141, 1.414, -1.414),
        new PathNode.QuadTo(1.141, -1.688, 0.777, -1.844), new PathNode.QuadTo(0.414, -2, 0, -2),
        new PathNode.QuadTo(-0.414, -2, -0.777, -1.844),
        new PathNode.QuadTo(-1.141, -1.688, -1.414, -1.414),
        new PathNode.QuadTo(-1.688, -1.141, -1.844, -0.777), new PathNode.QuadTo(-2, -0.414, -2, 0),
        new PathNode.QuadTo(-2, 0.414, -1.844, 0.777),
        new PathNode.QuadTo(-1.688, 1.141, -1.414, 1.414),
        new PathNode.QuadTo(-1.141, 1.688, -0.777, 1.844), new PathNode.QuadTo(-0.414, 2, 0, 2),
        new PathNode.QuadTo(0.414, 2, 0.777, 1.844), new PathNode.QuadTo(1.141, 1.688, 1.414, 1.414),
        new PathNode.QuadTo(1.688, 1.141, 1.844, 0.777), new PathNode.QuadTo(2, 0.414, 2, 0),
        PathNode.Close.Instance,
    };

    /// <summary>U+E80F（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] NavHome16 { get; } =
    {
        new PathNode.MoveTo(-5, 7.492), new PathNode.QuadTo(-5.414, 7.492, -5.777, 7.336),
        new PathNode.QuadTo(-6.141, 7.18, -6.414, 6.906),
        new PathNode.QuadTo(-6.688, 6.633, -6.844, 6.27), new PathNode.QuadTo(-7, 5.906, -7, 5.492),
        new PathNode.LineTo(-7, -0.594), new PathNode.QuadTo(-7, -0.891, -6.883, -1.172),
        new PathNode.QuadTo(-6.766, -1.453, -6.562, -1.656), new PathNode.LineTo(-1.234, -6.977),
        new PathNode.QuadTo(-0.984, -7.227, -0.668, -7.359),
        new PathNode.QuadTo(-0.352, -7.492, 0, -7.492),
        new PathNode.QuadTo(0.352, -7.492, 0.668, -7.359),
        new PathNode.QuadTo(0.984, -7.227, 1.234, -6.977), new PathNode.LineTo(6.562, -1.656),
        new PathNode.QuadTo(6.766, -1.453, 6.883, -1.172), new PathNode.QuadTo(7, -0.891, 7, -0.594),
        new PathNode.LineTo(7, 5.492), new PathNode.QuadTo(7, 5.906, 6.844, 6.27),
        new PathNode.QuadTo(6.688, 6.633, 6.414, 6.906), new PathNode.QuadTo(6.141, 7.18, 5.777, 7.336),
        new PathNode.QuadTo(5.414, 7.492, 5, 7.492), new PathNode.LineTo(2, 7.492),
        new PathNode.QuadTo(1.789, 7.492, 1.605, 7.414),
        new PathNode.QuadTo(1.422, 7.336, 1.289, 7.203), new PathNode.QuadTo(1.156, 7.07, 1.078, 6.887),
        new PathNode.QuadTo(1, 6.703, 1, 6.492), new PathNode.LineTo(1, 2.492),
        new PathNode.LineTo(-1, 2.492), new PathNode.LineTo(-1, 6.492),
        new PathNode.QuadTo(-1, 6.703, -1.078, 6.883),
        new PathNode.QuadTo(-1.156, 7.062, -1.293, 7.199),
        new PathNode.QuadTo(-1.43, 7.336, -1.609, 7.414), new PathNode.QuadTo(-1.789, 7.492, -2, 7.492),
        PathNode.Close.Instance, new PathNode.MoveTo(-2, 6.492), new PathNode.LineTo(-2, 2.492),
        new PathNode.QuadTo(-2, 2.281, -1.922, 2.102),
        new PathNode.QuadTo(-1.844, 1.922, -1.707, 1.785),
        new PathNode.QuadTo(-1.57, 1.648, -1.391, 1.57), new PathNode.QuadTo(-1.211, 1.492, -1, 1.492),
        new PathNode.LineTo(1, 1.492), new PathNode.QuadTo(1.203, 1.492, 1.387, 1.57),
        new PathNode.QuadTo(1.57, 1.648, 1.707, 1.785), new PathNode.QuadTo(1.844, 1.922, 1.922, 2.105),
        new PathNode.QuadTo(2, 2.289, 2, 2.492), new PathNode.LineTo(2, 6.492),
        new PathNode.LineTo(5, 6.492), new PathNode.QuadTo(5.211, 6.492, 5.391, 6.414),
        new PathNode.QuadTo(5.57, 6.336, 5.707, 6.199), new PathNode.QuadTo(5.844, 6.062, 5.922, 5.883),
        new PathNode.QuadTo(6, 5.703, 6, 5.492), new PathNode.LineTo(6, -0.594),
        new PathNode.QuadTo(6, -0.797, 5.852, -0.945), new PathNode.LineTo(0.531, -6.273),
        new PathNode.QuadTo(0.312, -6.492, 0, -6.492),
        new PathNode.QuadTo(-0.312, -6.492, -0.531, -6.273), new PathNode.LineTo(-5.852, -0.945),
        new PathNode.QuadTo(-6, -0.797, -6, -0.594), new PathNode.LineTo(-6, 5.492),
        new PathNode.QuadTo(-6, 5.703, -5.922, 5.887), new PathNode.QuadTo(-5.844, 6.07, -5.711, 6.203),
        new PathNode.QuadTo(-5.578, 6.336, -5.395, 6.414),
        new PathNode.QuadTo(-5.211, 6.492, -5, 6.492), PathNode.Close.Instance,
    };

    /// <summary>U+E73A（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatBasicInput16 { get; } =
    {
        new PathNode.MoveTo(-6.039, 8), new PathNode.QuadTo(-6.43, 8, -6.785, 7.84),
        new PathNode.QuadTo(-7.141, 7.68, -7.41, 7.41), new PathNode.QuadTo(-7.68, 7.141, -7.84, 6.785),
        new PathNode.QuadTo(-8, 6.43, -8, 6.039), new PathNode.LineTo(-8, -6.039),
        new PathNode.QuadTo(-8, -6.43, -7.84, -6.785), new PathNode.QuadTo(-7.68, -7.141, -7.41, -7.41),
        new PathNode.QuadTo(-7.141, -7.68, -6.785, -7.84), new PathNode.QuadTo(-6.43, -8, -6.039, -8),
        new PathNode.LineTo(6.039, -8), new PathNode.QuadTo(6.43, -8, 6.785, -7.84),
        new PathNode.QuadTo(7.141, -7.68, 7.41, -7.41), new PathNode.QuadTo(7.68, -7.141, 7.84, -6.785),
        new PathNode.QuadTo(8, -6.43, 8, -6.039), new PathNode.LineTo(8, 6.039),
        new PathNode.QuadTo(8, 6.43, 7.84, 6.785), new PathNode.QuadTo(7.68, 7.141, 7.41, 7.41),
        new PathNode.QuadTo(7.141, 7.68, 6.785, 7.84), new PathNode.QuadTo(6.43, 8, 6.039, 8),
        PathNode.Close.Instance, new PathNode.MoveTo(6, 7), new PathNode.QuadTo(6.211, 7, 6.391, 6.922),
        new PathNode.QuadTo(6.57, 6.844, 6.707, 6.707), new PathNode.QuadTo(6.844, 6.57, 6.922, 6.391),
        new PathNode.QuadTo(7, 6.211, 7, 6), new PathNode.LineTo(7, -6),
        new PathNode.QuadTo(7, -6.203, 6.922, -6.387), new PathNode.QuadTo(6.844, -6.57, 6.707, -6.707),
        new PathNode.QuadTo(6.57, -6.844, 6.387, -6.922), new PathNode.QuadTo(6.203, -7, 6, -7),
        new PathNode.LineTo(-6, -7), new PathNode.QuadTo(-6.211, -7, -6.391, -6.922),
        new PathNode.QuadTo(-6.57, -6.844, -6.707, -6.707),
        new PathNode.QuadTo(-6.844, -6.57, -6.922, -6.391), new PathNode.QuadTo(-7, -6.211, -7, -6),
        new PathNode.LineTo(-7, 6), new PathNode.QuadTo(-7, 6.211, -6.922, 6.395),
        new PathNode.QuadTo(-6.844, 6.578, -6.711, 6.711),
        new PathNode.QuadTo(-6.578, 6.844, -6.395, 6.922), new PathNode.QuadTo(-6.211, 7, -6, 7),
        PathNode.Close.Instance, new PathNode.MoveTo(-5, -0.5),
        new PathNode.QuadTo(-5, -0.703, -4.852, -0.852), new PathNode.QuadTo(-4.703, -1, -4.5, -1),
        new PathNode.QuadTo(-4.297, -1, -4.148, -0.852), new PathNode.LineTo(-1.5, 1.789),
        new PathNode.LineTo(4.148, -3.852), new PathNode.QuadTo(4.297, -4, 4.5, -4),
        new PathNode.QuadTo(4.703, -4, 4.852, -3.852), new PathNode.QuadTo(5, -3.703, 5, -3.5),
        new PathNode.QuadTo(5, -3.297, 4.852, -3.148), new PathNode.LineTo(-1.148, 2.852),
        new PathNode.QuadTo(-1.297, 3, -1.5, 3), new PathNode.QuadTo(-1.703, 3, -1.852, 2.852),
        new PathNode.LineTo(-4.852, -0.148), new PathNode.QuadTo(-5, -0.297, -5, -0.5),
        PathNode.Close.Instance,
    };

    /// <summary>U+E80A（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatCollections16 { get; } =
    {
        new PathNode.MoveTo(5.5, -7), new PathNode.QuadTo(5.805, -7, 6.078, -6.883),
        new PathNode.QuadTo(6.352, -6.766, 6.559, -6.559),
        new PathNode.QuadTo(6.766, -6.352, 6.883, -6.078), new PathNode.QuadTo(7, -5.805, 7, -5.5),
        new PathNode.LineTo(7, 5.5), new PathNode.QuadTo(7, 5.805, 6.883, 6.078),
        new PathNode.QuadTo(6.766, 6.352, 6.559, 6.559),
        new PathNode.QuadTo(6.352, 6.766, 6.078, 6.883), new PathNode.QuadTo(5.805, 7, 5.5, 7),
        new PathNode.LineTo(-5.5, 7), new PathNode.QuadTo(-5.805, 7, -6.078, 6.883),
        new PathNode.QuadTo(-6.352, 6.766, -6.559, 6.559),
        new PathNode.QuadTo(-6.766, 6.352, -6.883, 6.078), new PathNode.QuadTo(-7, 5.805, -7, 5.5),
        new PathNode.LineTo(-7, -5.5), new PathNode.QuadTo(-7, -5.805, -6.883, -6.078),
        new PathNode.QuadTo(-6.766, -6.352, -6.559, -6.559),
        new PathNode.QuadTo(-6.352, -6.766, -6.078, -6.883), new PathNode.QuadTo(-5.805, -7, -5.5, -7),
        PathNode.Close.Instance, new PathNode.MoveTo(-5.5, -6),
        new PathNode.QuadTo(-5.703, -6, -5.852, -5.852), new PathNode.QuadTo(-6, -5.703, -6, -5.5),
        new PathNode.LineTo(-6, -3), new PathNode.LineTo(-3, -3), new PathNode.LineTo(-3, -6),
        PathNode.Close.Instance, new PathNode.MoveTo(-2, -6), new PathNode.LineTo(-2, -3),
        new PathNode.LineTo(2, -3), new PathNode.LineTo(2, -6), PathNode.Close.Instance,
        new PathNode.MoveTo(6, -5.5), new PathNode.QuadTo(6, -5.703, 5.852, -5.852),
        new PathNode.QuadTo(5.703, -6, 5.5, -6), new PathNode.LineTo(3, -6), new PathNode.LineTo(3, -3),
        new PathNode.LineTo(6, -3), PathNode.Close.Instance, new PathNode.MoveTo(-3, -2),
        new PathNode.LineTo(-6, -2), new PathNode.LineTo(-6, 2), new PathNode.LineTo(-3, 2),
        PathNode.Close.Instance, new PathNode.MoveTo(-2, -2), new PathNode.LineTo(-2, 2),
        new PathNode.LineTo(2, 2), new PathNode.LineTo(2, -2), PathNode.Close.Instance,
        new PathNode.MoveTo(6, -2), new PathNode.LineTo(3, -2), new PathNode.LineTo(3, 2),
        new PathNode.LineTo(6, 2), PathNode.Close.Instance, new PathNode.MoveTo(-6, 5.5),
        new PathNode.QuadTo(-6, 5.703, -5.852, 5.852), new PathNode.QuadTo(-5.703, 6, -5.5, 6),
        new PathNode.LineTo(-3, 6), new PathNode.LineTo(-3, 3), new PathNode.LineTo(-6, 3),
        PathNode.Close.Instance, new PathNode.MoveTo(2, 6), new PathNode.LineTo(2, 3),
        new PathNode.LineTo(-2, 3), new PathNode.LineTo(-2, 6), PathNode.Close.Instance,
        new PathNode.MoveTo(5.5, 6), new PathNode.QuadTo(5.703, 6, 5.852, 5.852),
        new PathNode.QuadTo(6, 5.703, 6, 5.5), new PathNode.LineTo(6, 3), new PathNode.LineTo(3, 3),
        new PathNode.LineTo(3, 6), PathNode.Close.Instance,
    };

    /// <summary>U+EC92（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatDateTime16 { get; } =
    {
        new PathNode.MoveTo(-2.18, 5.5), new PathNode.QuadTo(-2.047, 5.766, -1.895, 6.016),
        new PathNode.QuadTo(-1.742, 6.266, -1.562, 6.5), new PathNode.LineTo(-4.562, 6.5),
        new PathNode.QuadTo(-5.148, 6.5, -5.684, 6.262),
        new PathNode.QuadTo(-6.219, 6.023, -6.621, 5.621),
        new PathNode.QuadTo(-7.023, 5.219, -7.262, 4.684),
        new PathNode.QuadTo(-7.5, 4.148, -7.5, 3.562), new PathNode.LineTo(-7.5, -4.562),
        new PathNode.QuadTo(-7.5, -5.148, -7.262, -5.684),
        new PathNode.QuadTo(-7.023, -6.219, -6.621, -6.621),
        new PathNode.QuadTo(-6.219, -7.023, -5.684, -7.262),
        new PathNode.QuadTo(-5.148, -7.5, -4.562, -7.5), new PathNode.LineTo(3.562, -7.5),
        new PathNode.QuadTo(4.148, -7.5, 4.684, -7.262),
        new PathNode.QuadTo(5.219, -7.023, 5.621, -6.621),
        new PathNode.QuadTo(6.023, -6.219, 6.262, -5.684),
        new PathNode.QuadTo(6.5, -5.148, 6.5, -4.562), new PathNode.LineTo(6.5, -1.562),
        new PathNode.QuadTo(6.266, -1.742, 6.016, -1.895),
        new PathNode.QuadTo(5.766, -2.047, 5.5, -2.18), new PathNode.LineTo(5.5, -3.5),
        new PathNode.LineTo(-6.5, -3.5), new PathNode.LineTo(-6.5, 3.539),
        new PathNode.QuadTo(-6.5, 3.945, -6.336, 4.301),
        new PathNode.QuadTo(-6.172, 4.656, -5.898, 4.922),
        new PathNode.QuadTo(-5.625, 5.188, -5.262, 5.344), new PathNode.QuadTo(-4.898, 5.5, -4.5, 5.5),
        PathNode.Close.Instance, new PathNode.MoveTo(-4.539, -6.5),
        new PathNode.QuadTo(-4.938, -6.5, -5.297, -6.336),
        new PathNode.QuadTo(-5.656, -6.172, -5.922, -5.898),
        new PathNode.QuadTo(-6.188, -5.625, -6.344, -5.262),
        new PathNode.QuadTo(-6.5, -4.898, -6.5, -4.5), new PathNode.LineTo(5.5, -4.5),
        new PathNode.LineTo(5.5, -4.539), new PathNode.QuadTo(5.5, -4.93, 5.34, -5.285),
        new PathNode.QuadTo(5.18, -5.641, 4.91, -5.91), new PathNode.QuadTo(4.641, -6.18, 4.285, -6.34),
        new PathNode.QuadTo(3.93, -6.5, 3.539, -6.5), PathNode.Close.Instance,
        new PathNode.MoveTo(7.5, 3), new PathNode.QuadTo(7.5, 3.93, 7.145, 4.75),
        new PathNode.QuadTo(6.789, 5.57, 6.18, 6.18), new PathNode.QuadTo(5.57, 6.789, 4.75, 7.145),
        new PathNode.QuadTo(3.93, 7.5, 3, 7.5), new PathNode.QuadTo(2.062, 7.5, 1.242, 7.148),
        new PathNode.QuadTo(0.422, 6.797, -0.188, 6.188),
        new PathNode.QuadTo(-0.797, 5.578, -1.148, 4.758), new PathNode.QuadTo(-1.5, 3.938, -1.5, 3),
        new PathNode.QuadTo(-1.5, 2.07, -1.145, 1.25), new PathNode.QuadTo(-0.789, 0.43, -0.18, -0.18),
        new PathNode.QuadTo(0.43, -0.789, 1.25, -1.145), new PathNode.QuadTo(2.07, -1.5, 3, -1.5),
        new PathNode.QuadTo(3.617, -1.5, 4.191, -1.34),
        new PathNode.QuadTo(4.766, -1.18, 5.266, -0.887),
        new PathNode.QuadTo(5.766, -0.594, 6.18, -0.18),
        new PathNode.QuadTo(6.594, 0.234, 6.887, 0.734), new PathNode.QuadTo(7.18, 1.234, 7.34, 1.809),
        new PathNode.QuadTo(7.5, 2.383, 7.5, 3), PathNode.Close.Instance, new PathNode.MoveTo(4.5, 3.5),
        new PathNode.QuadTo(4.703, 3.5, 4.852, 3.352), new PathNode.QuadTo(5, 3.203, 5, 3),
        new PathNode.QuadTo(5, 2.797, 4.852, 2.648), new PathNode.QuadTo(4.703, 2.5, 4.5, 2.5),
        new PathNode.LineTo(3.5, 2.5), new PathNode.LineTo(3.5, 1),
        new PathNode.QuadTo(3.5, 0.797, 3.352, 0.648), new PathNode.QuadTo(3.203, 0.5, 3, 0.5),
        new PathNode.QuadTo(2.797, 0.5, 2.648, 0.648), new PathNode.QuadTo(2.5, 0.797, 2.5, 1),
        new PathNode.LineTo(2.5, 3), new PathNode.QuadTo(2.5, 3.203, 2.648, 3.352),
        new PathNode.QuadTo(2.797, 3.5, 3, 3.5), PathNode.Close.Instance,
    };

    /// <summary>U+E15F（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatDialogs16 { get; } =
    {
        new PathNode.MoveTo(-8, 7.5), new PathNode.QuadTo(-8, 7.297, -7.934, 7.078),
        new PathNode.QuadTo(-7.867, 6.859, -7.82, 6.664),
        new PathNode.QuadTo(-7.688, 6.109, -7.539, 5.562), new PathNode.LineTo(-7.352, 4.828),
        new PathNode.QuadTo(-7.203, 4.281, -7.07, 3.727),
        new PathNode.QuadTo(-7.531, 2.867, -7.766, 1.93), new PathNode.QuadTo(-8, 0.992, -8, 0.016),
        new PathNode.QuadTo(-8, -1.086, -7.715, -2.113),
        new PathNode.QuadTo(-7.43, -3.141, -6.91, -4.031),
        new PathNode.QuadTo(-6.391, -4.922, -5.66, -5.652),
        new PathNode.QuadTo(-4.93, -6.383, -4.039, -6.906),
        new PathNode.QuadTo(-3.148, -7.43, -2.125, -7.715), new PathNode.QuadTo(-1.102, -8, 0, -8),
        new PathNode.QuadTo(1.102, -8, 2.121, -7.715), new PathNode.QuadTo(3.141, -7.43, 4.031, -6.906),
        new PathNode.QuadTo(4.922, -6.383, 5.652, -5.656),
        new PathNode.QuadTo(6.383, -4.93, 6.906, -4.039),
        new PathNode.QuadTo(7.43, -3.148, 7.715, -2.129), new PathNode.QuadTo(8, -1.109, 8, -0.008),
        new PathNode.QuadTo(8, 1.086, 7.715, 2.105), new PathNode.QuadTo(7.43, 3.125, 6.914, 4.016),
        new PathNode.QuadTo(6.398, 4.906, 5.672, 5.641),
        new PathNode.QuadTo(4.945, 6.375, 4.059, 6.898),
        new PathNode.QuadTo(3.172, 7.422, 2.156, 7.711), new PathNode.QuadTo(1.141, 8, 0.039, 8),
        new PathNode.QuadTo(-0.93, 8, -1.867, 7.777), new PathNode.QuadTo(-2.805, 7.555, -3.664, 7.109),
        new PathNode.LineTo(-7.383, 7.984), new PathNode.QuadTo(-7.461, 8, -7.5, 8),
        new PathNode.QuadTo(-7.711, 8, -7.855, 7.855), new PathNode.QuadTo(-8, 7.711, -8, 7.5),
        PathNode.Close.Instance, new PathNode.MoveTo(-0.031, 7),
        new PathNode.QuadTo(0.938, 7, 1.836, 6.75), new PathNode.QuadTo(2.734, 6.5, 3.516, 6.047),
        new PathNode.QuadTo(4.297, 5.594, 4.941, 4.957), new PathNode.QuadTo(5.586, 4.32, 6.043, 3.539),
        new PathNode.QuadTo(6.5, 2.758, 6.75, 1.859), new PathNode.QuadTo(7, 0.961, 7, -0.008),
        new PathNode.QuadTo(7, -0.977, 6.75, -1.871), new PathNode.QuadTo(6.5, -2.766, 6.043, -3.539),
        new PathNode.QuadTo(5.586, -4.312, 4.945, -4.953),
        new PathNode.QuadTo(4.305, -5.594, 3.523, -6.047),
        new PathNode.QuadTo(2.742, -6.5, 1.848, -6.75), new PathNode.QuadTo(0.953, -7, -0.008, -7),
        new PathNode.QuadTo(-0.969, -7, -1.863, -6.75),
        new PathNode.QuadTo(-2.758, -6.5, -3.535, -6.047),
        new PathNode.QuadTo(-4.312, -5.594, -4.949, -4.957),
        new PathNode.QuadTo(-5.586, -4.32, -6.043, -3.547),
        new PathNode.QuadTo(-6.5, -2.773, -6.75, -1.879), new PathNode.QuadTo(-7, -0.984, -7, -0.023),
        new PathNode.QuadTo(-7, 0.484, -6.938, 0.914),
        new PathNode.QuadTo(-6.875, 1.344, -6.758, 1.754),
        new PathNode.QuadTo(-6.641, 2.164, -6.477, 2.57),
        new PathNode.QuadTo(-6.312, 2.977, -6.102, 3.422),
        new PathNode.QuadTo(-6.039, 3.547, -6.039, 3.664),
        new PathNode.QuadTo(-6.039, 3.75, -6.086, 3.984),
        new PathNode.QuadTo(-6.133, 4.219, -6.211, 4.523),
        new PathNode.QuadTo(-6.289, 4.828, -6.379, 5.18),
        new PathNode.QuadTo(-6.469, 5.531, -6.555, 5.852),
        new PathNode.QuadTo(-6.641, 6.172, -6.711, 6.434),
        new PathNode.QuadTo(-6.781, 6.695, -6.812, 6.82),
        new PathNode.QuadTo(-6.281, 6.695, -5.762, 6.57),
        new PathNode.QuadTo(-5.242, 6.445, -4.711, 6.312),
        new PathNode.QuadTo(-4.445, 6.25, -4.156, 6.164),
        new PathNode.QuadTo(-3.867, 6.078, -3.594, 6.078),
        new PathNode.QuadTo(-3.531, 6.078, -3.477, 6.098),
        new PathNode.QuadTo(-3.422, 6.117, -3.359, 6.141),
        new PathNode.QuadTo(-2.938, 6.336, -2.543, 6.496),
        new PathNode.QuadTo(-2.148, 6.656, -1.75, 6.766),
        new PathNode.QuadTo(-1.352, 6.875, -0.93, 6.938), new PathNode.QuadTo(-0.508, 7, -0.031, 7),
        PathNode.Close.Instance, new PathNode.MoveTo(-2.5, -1),
        new PathNode.QuadTo(-2.703, -1, -2.852, -1.148), new PathNode.QuadTo(-3, -1.297, -3, -1.5),
        new PathNode.QuadTo(-3, -1.703, -2.852, -1.852), new PathNode.QuadTo(-2.703, -2, -2.5, -2),
        new PathNode.LineTo(2.5, -2), new PathNode.QuadTo(2.703, -2, 2.852, -1.852),
        new PathNode.QuadTo(3, -1.703, 3, -1.5), new PathNode.QuadTo(3, -1.297, 2.852, -1.148),
        new PathNode.QuadTo(2.703, -1, 2.5, -1), PathNode.Close.Instance, new PathNode.MoveTo(-2.5, 2),
        new PathNode.QuadTo(-2.703, 2, -2.852, 1.852), new PathNode.QuadTo(-3, 1.703, -3, 1.5),
        new PathNode.QuadTo(-3, 1.297, -2.852, 1.148), new PathNode.QuadTo(-2.703, 1, -2.5, 1),
        new PathNode.LineTo(0.5, 1), new PathNode.QuadTo(0.703, 1, 0.852, 1.148),
        new PathNode.QuadTo(1, 1.297, 1, 1.5), new PathNode.QuadTo(1, 1.703, 0.852, 1.852),
        new PathNode.QuadTo(0.703, 2, 0.5, 2), PathNode.Close.Instance,
    };

    /// <summary>U+E8A1（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatLayout16 { get; } =
    {
        new PathNode.MoveTo(-5.555, 7), new PathNode.QuadTo(-6.047, 7, -6.492, 6.801),
        new PathNode.QuadTo(-6.938, 6.602, -7.27, 6.27),
        new PathNode.QuadTo(-7.602, 5.938, -7.801, 5.492), new PathNode.QuadTo(-8, 5.047, -8, 4.555),
        new PathNode.LineTo(-8, -4.555), new PathNode.QuadTo(-8, -5.047, -7.801, -5.492),
        new PathNode.QuadTo(-7.602, -5.938, -7.27, -6.27),
        new PathNode.QuadTo(-6.938, -6.602, -6.492, -6.801),
        new PathNode.QuadTo(-6.047, -7, -5.555, -7), new PathNode.LineTo(5.555, -7),
        new PathNode.QuadTo(6.047, -7, 6.492, -6.801), new PathNode.QuadTo(6.938, -6.602, 7.27, -6.27),
        new PathNode.QuadTo(7.602, -5.938, 7.801, -5.492), new PathNode.QuadTo(8, -5.047, 8, -4.555),
        new PathNode.LineTo(8, 4.555), new PathNode.QuadTo(8, 5.047, 7.801, 5.492),
        new PathNode.QuadTo(7.602, 5.938, 7.27, 6.27), new PathNode.QuadTo(6.938, 6.602, 6.492, 6.801),
        new PathNode.QuadTo(6.047, 7, 5.555, 7), PathNode.Close.Instance, new PathNode.MoveTo(5.5, 6),
        new PathNode.QuadTo(5.805, 6, 6.078, 5.883), new PathNode.QuadTo(6.352, 5.766, 6.559, 5.559),
        new PathNode.QuadTo(6.766, 5.352, 6.883, 5.078), new PathNode.QuadTo(7, 4.805, 7, 4.5),
        new PathNode.LineTo(7, -4.5), new PathNode.QuadTo(7, -4.805, 6.883, -5.078),
        new PathNode.QuadTo(6.766, -5.352, 6.559, -5.559),
        new PathNode.QuadTo(6.352, -5.766, 6.078, -5.883), new PathNode.QuadTo(5.805, -6, 5.5, -6),
        new PathNode.LineTo(-5.5, -6), new PathNode.QuadTo(-5.805, -6, -6.078, -5.883),
        new PathNode.QuadTo(-6.352, -5.766, -6.559, -5.559),
        new PathNode.QuadTo(-6.766, -5.352, -6.883, -5.078), new PathNode.QuadTo(-7, -4.805, -7, -4.5),
        new PathNode.LineTo(-7, 4.5), new PathNode.QuadTo(-7, 4.805, -6.883, 5.078),
        new PathNode.QuadTo(-6.766, 5.352, -6.559, 5.559),
        new PathNode.QuadTo(-6.352, 5.766, -6.078, 5.883), new PathNode.QuadTo(-5.805, 6, -5.5, 6),
        PathNode.Close.Instance, new PathNode.MoveTo(-5.5, -1),
        new PathNode.QuadTo(-5.703, -1, -5.852, -1.148), new PathNode.QuadTo(-6, -1.297, -6, -1.5),
        new PathNode.LineTo(-6, -4.5), new PathNode.QuadTo(-6, -4.703, -5.852, -4.852),
        new PathNode.QuadTo(-5.703, -5, -5.5, -5), new PathNode.LineTo(5.5, -5),
        new PathNode.QuadTo(5.703, -5, 5.852, -4.852), new PathNode.QuadTo(6, -4.703, 6, -4.5),
        new PathNode.LineTo(6, -1.5), new PathNode.QuadTo(6, -1.297, 5.852, -1.148),
        new PathNode.QuadTo(5.703, -1, 5.5, -1), PathNode.Close.Instance, new PathNode.MoveTo(-5, -4),
        new PathNode.LineTo(-5, -2), new PathNode.LineTo(5, -2), new PathNode.LineTo(5, -4),
        PathNode.Close.Instance, new PathNode.MoveTo(1.5, 5),
        new PathNode.QuadTo(1.297, 5, 1.148, 4.852), new PathNode.QuadTo(1, 4.703, 1, 4.5),
        new PathNode.LineTo(1, 0.5), new PathNode.QuadTo(1, 0.297, 1.148, 0.148),
        new PathNode.QuadTo(1.297, 0, 1.5, 0), new PathNode.LineTo(5.5, 0),
        new PathNode.QuadTo(5.703, 0, 5.852, 0.148), new PathNode.QuadTo(6, 0.297, 6, 0.5),
        new PathNode.LineTo(6, 4.5), new PathNode.QuadTo(6, 4.703, 5.852, 4.852),
        new PathNode.QuadTo(5.703, 5, 5.5, 5), PathNode.Close.Instance, new PathNode.MoveTo(-5.5, 2),
        new PathNode.QuadTo(-5.703, 2, -5.852, 1.852), new PathNode.QuadTo(-6, 1.703, -6, 1.5),
        new PathNode.QuadTo(-6, 1.297, -5.852, 1.148), new PathNode.QuadTo(-5.703, 1, -5.5, 1),
        new PathNode.LineTo(-0.492, 1), new PathNode.QuadTo(-0.289, 1, -0.141, 1.148),
        new PathNode.QuadTo(0.008, 1.297, 0.008, 1.5), new PathNode.QuadTo(0.008, 1.703, -0.141, 1.852),
        new PathNode.QuadTo(-0.289, 2, -0.492, 2), PathNode.Close.Instance, new PathNode.MoveTo(2, 1),
        new PathNode.LineTo(2, 4), new PathNode.LineTo(5, 4), new PathNode.LineTo(5, 1),
        PathNode.Close.Instance, new PathNode.MoveTo(-5.5, 4),
        new PathNode.QuadTo(-5.703, 4, -5.852, 3.852), new PathNode.QuadTo(-6, 3.703, -6, 3.5),
        new PathNode.QuadTo(-6, 3.297, -5.852, 3.148), new PathNode.QuadTo(-5.703, 3, -5.5, 3),
        new PathNode.LineTo(-0.492, 3), new PathNode.QuadTo(-0.289, 3, -0.141, 3.148),
        new PathNode.QuadTo(0.008, 3.297, 0.008, 3.5), new PathNode.QuadTo(0.008, 3.703, -0.141, 3.852),
        new PathNode.QuadTo(-0.289, 4, -0.492, 4), PathNode.Close.Instance,
    };

    /// <summary>U+E74E（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatMenus16 { get; } =
    {
        new PathNode.MoveTo(7, -2.875), new PathNode.LineTo(7, 5),
        new PathNode.QuadTo(7, 5.398, 6.844, 5.762), new PathNode.QuadTo(6.688, 6.125, 6.422, 6.398),
        new PathNode.QuadTo(6.156, 6.672, 5.801, 6.836), new PathNode.QuadTo(5.445, 7, 5.039, 7),
        new PathNode.LineTo(-5, 7), new PathNode.QuadTo(-5.398, 7, -5.762, 6.844),
        new PathNode.QuadTo(-6.125, 6.688, -6.398, 6.422),
        new PathNode.QuadTo(-6.672, 6.156, -6.836, 5.801), new PathNode.QuadTo(-7, 5.445, -7, 5.039),
        new PathNode.LineTo(-7, -5), new PathNode.QuadTo(-7, -5.398, -6.844, -5.762),
        new PathNode.QuadTo(-6.688, -6.125, -6.422, -6.398),
        new PathNode.QuadTo(-6.156, -6.672, -5.801, -6.836),
        new PathNode.QuadTo(-5.445, -7, -5.039, -7), new PathNode.LineTo(2.875, -7),
        new PathNode.QuadTo(3.273, -7, 3.641, -6.848),
        new PathNode.QuadTo(4.008, -6.695, 4.289, -6.414), new PathNode.LineTo(6.414, -4.289),
        new PathNode.QuadTo(6.695, -4.008, 6.848, -3.641), new PathNode.QuadTo(7, -3.273, 7, -2.875),
        PathNode.Close.Instance, new PathNode.MoveTo(6, -2.875),
        new PathNode.QuadTo(6, -3.297, 5.711, -3.586), new PathNode.LineTo(3.586, -5.711),
        new PathNode.QuadTo(3.344, -5.953, 3, -5.992), new PathNode.LineTo(3, -3.5),
        new PathNode.QuadTo(3, -3.195, 2.883, -2.922),
        new PathNode.QuadTo(2.766, -2.648, 2.559, -2.441),
        new PathNode.QuadTo(2.352, -2.234, 2.078, -2.117), new PathNode.QuadTo(1.805, -2, 1.5, -2),
        new PathNode.LineTo(-2.5, -2), new PathNode.QuadTo(-2.805, -2, -3.078, -2.117),
        new PathNode.QuadTo(-3.352, -2.234, -3.559, -2.441),
        new PathNode.QuadTo(-3.766, -2.648, -3.883, -2.922), new PathNode.QuadTo(-4, -3.195, -4, -3.5),
        new PathNode.LineTo(-4, -6), new PathNode.LineTo(-5, -6),
        new PathNode.QuadTo(-5.211, -6, -5.391, -5.922),
        new PathNode.QuadTo(-5.57, -5.844, -5.707, -5.707),
        new PathNode.QuadTo(-5.844, -5.57, -5.922, -5.391), new PathNode.QuadTo(-6, -5.211, -6, -5),
        new PathNode.LineTo(-6, 5), new PathNode.QuadTo(-6, 5.211, -5.922, 5.395),
        new PathNode.QuadTo(-5.844, 5.578, -5.711, 5.711),
        new PathNode.QuadTo(-5.578, 5.844, -5.395, 5.922), new PathNode.QuadTo(-5.211, 6, -5, 6),
        new PathNode.LineTo(-5, 1.5), new PathNode.QuadTo(-5, 1.195, -4.883, 0.922),
        new PathNode.QuadTo(-4.766, 0.648, -4.559, 0.441),
        new PathNode.QuadTo(-4.352, 0.234, -4.078, 0.117), new PathNode.QuadTo(-3.805, 0, -3.5, 0),
        new PathNode.LineTo(3.5, 0), new PathNode.QuadTo(3.805, 0, 4.078, 0.117),
        new PathNode.QuadTo(4.352, 0.234, 4.559, 0.441),
        new PathNode.QuadTo(4.766, 0.648, 4.883, 0.922), new PathNode.QuadTo(5, 1.195, 5, 1.5),
        new PathNode.LineTo(5, 6), new PathNode.QuadTo(5.211, 6, 5.391, 5.922),
        new PathNode.QuadTo(5.57, 5.844, 5.707, 5.707), new PathNode.QuadTo(5.844, 5.57, 5.922, 5.391),
        new PathNode.QuadTo(6, 5.211, 6, 5), PathNode.Close.Instance, new PathNode.MoveTo(-3, -6),
        new PathNode.LineTo(-3, -3.5), new PathNode.QuadTo(-3, -3.297, -2.852, -3.148),
        new PathNode.QuadTo(-2.703, -3, -2.5, -3), new PathNode.LineTo(1.5, -3),
        new PathNode.QuadTo(1.703, -3, 1.852, -3.148), new PathNode.QuadTo(2, -3.297, 2, -3.5),
        new PathNode.LineTo(2, -6), PathNode.Close.Instance, new PathNode.MoveTo(4, 6),
        new PathNode.LineTo(4, 1.5), new PathNode.QuadTo(4, 1.297, 3.852, 1.148),
        new PathNode.QuadTo(3.703, 1, 3.5, 1), new PathNode.LineTo(-3.5, 1),
        new PathNode.QuadTo(-3.703, 1, -3.852, 1.148), new PathNode.QuadTo(-4, 1.297, -4, 1.5),
        new PathNode.LineTo(-4, 6), PathNode.Close.Instance,
    };

    /// <summary>U+E8F2（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatStatus16 { get; } =
    {
        new PathNode.MoveTo(-5, 3.195), new PathNode.QuadTo(-5.086, 3.227, -5.289, 3.297),
        new PathNode.QuadTo(-5.492, 3.367, -5.754, 3.457),
        new PathNode.QuadTo(-6.016, 3.547, -6.297, 3.641),
        new PathNode.QuadTo(-6.578, 3.734, -6.828, 3.816),
        new PathNode.QuadTo(-7.078, 3.898, -7.262, 3.949), new PathNode.QuadTo(-7.445, 4, -7.5, 4),
        new PathNode.QuadTo(-7.711, 4, -7.855, 3.848), new PathNode.QuadTo(-8, 3.695, -8, 3.492),
        new PathNode.QuadTo(-8, 3.438, -7.953, 3.246),
        new PathNode.QuadTo(-7.906, 3.055, -7.832, 2.793),
        new PathNode.QuadTo(-7.758, 2.531, -7.672, 2.23),
        new PathNode.QuadTo(-7.586, 1.93, -7.504, 1.656),
        new PathNode.QuadTo(-7.422, 1.383, -7.355, 1.172),
        new PathNode.QuadTo(-7.289, 0.961, -7.266, 0.875), new PathNode.QuadTo(-8, -0.477, -8, -2),
        new PathNode.QuadTo(-8, -2.828, -7.785, -3.594),
        new PathNode.QuadTo(-7.57, -4.359, -7.18, -5.027),
        new PathNode.QuadTo(-6.789, -5.695, -6.242, -6.242),
        new PathNode.QuadTo(-5.695, -6.789, -5.027, -7.18),
        new PathNode.QuadTo(-4.359, -7.57, -3.594, -7.785), new PathNode.QuadTo(-2.828, -8, -2, -8),
        new PathNode.QuadTo(-0.758, -8, 0.332, -7.527),
        new PathNode.QuadTo(1.422, -7.055, 2.238, -6.238),
        new PathNode.QuadTo(3.055, -5.422, 3.527, -4.332), new PathNode.QuadTo(4, -3.242, 4, -2),
        new PathNode.QuadTo(4, -1.172, 3.785, -0.406), new PathNode.QuadTo(3.57, 0.359, 3.18, 1.027),
        new PathNode.QuadTo(2.789, 1.695, 2.242, 2.242), new PathNode.QuadTo(1.695, 2.789, 1.027, 3.18),
        new PathNode.QuadTo(0.359, 3.57, -0.406, 3.785), new PathNode.QuadTo(-1.172, 4, -2, 4),
        new PathNode.QuadTo(-2.789, 4, -3.551, 3.797), new PathNode.QuadTo(-4.312, 3.594, -5, 3.195),
        PathNode.Close.Instance, new PathNode.MoveTo(3, -2),
        new PathNode.QuadTo(3, -3.039, 2.609, -3.949),
        new PathNode.QuadTo(2.219, -4.859, 1.539, -5.539),
        new PathNode.QuadTo(0.859, -6.219, -0.051, -6.609), new PathNode.QuadTo(-0.961, -7, -2, -7),
        new PathNode.QuadTo(-3.039, -7, -3.949, -6.609),
        new PathNode.QuadTo(-4.859, -6.219, -5.539, -5.539),
        new PathNode.QuadTo(-6.219, -4.859, -6.609, -3.949), new PathNode.QuadTo(-7, -3.039, -7, -2),
        new PathNode.QuadTo(-7, -1.289, -6.816, -0.68),
        new PathNode.QuadTo(-6.633, -0.07, -6.305, 0.555),
        new PathNode.QuadTo(-6.266, 0.617, -6.25, 0.676),
        new PathNode.QuadTo(-6.234, 0.734, -6.234, 0.812),
        new PathNode.QuadTo(-6.234, 0.875, -6.266, 1.02),
        new PathNode.QuadTo(-6.297, 1.164, -6.348, 1.348),
        new PathNode.QuadTo(-6.398, 1.531, -6.461, 1.738),
        new PathNode.QuadTo(-6.523, 1.945, -6.582, 2.137),
        new PathNode.QuadTo(-6.641, 2.328, -6.688, 2.488),
        new PathNode.QuadTo(-6.734, 2.648, -6.758, 2.727),
        new PathNode.QuadTo(-6.648, 2.695, -6.383, 2.598),
        new PathNode.QuadTo(-6.117, 2.5, -5.824, 2.402),
        new PathNode.QuadTo(-5.531, 2.305, -5.281, 2.227),
        new PathNode.QuadTo(-5.031, 2.148, -4.953, 2.148),
        new PathNode.QuadTo(-4.805, 2.148, -4.672, 2.227),
        new PathNode.QuadTo(-4.344, 2.414, -4.031, 2.555),
        new PathNode.QuadTo(-3.719, 2.695, -3.395, 2.797),
        new PathNode.QuadTo(-3.07, 2.898, -2.727, 2.949), new PathNode.QuadTo(-2.383, 3, -2, 3),
        new PathNode.QuadTo(-0.961, 3, -0.051, 2.609), new PathNode.QuadTo(0.859, 2.219, 1.539, 1.539),
        new PathNode.QuadTo(2.219, 0.859, 2.609, -0.051), new PathNode.QuadTo(3, -0.961, 3, -2),
        PathNode.Close.Instance, new PathNode.MoveTo(-3.5, -2.5),
        new PathNode.QuadTo(-3.703, -2.5, -3.852, -2.648), new PathNode.QuadTo(-4, -2.797, -4, -3),
        new PathNode.QuadTo(-4, -3.203, -3.852, -3.352), new PathNode.QuadTo(-3.703, -3.5, -3.5, -3.5),
        new PathNode.LineTo(-0.5, -3.5), new PathNode.QuadTo(-0.297, -3.5, -0.148, -3.352),
        new PathNode.QuadTo(0.0, -3.203, 0, -3), new PathNode.QuadTo(0.0, -2.797, -0.148, -2.648),
        new PathNode.QuadTo(-0.297, -2.5, -0.5, -2.5), PathNode.Close.Instance,
        new PathNode.MoveTo(-3.258, 4.883), new PathNode.QuadTo(-2.641, 5, -2, 5),
        new PathNode.QuadTo(-1.273, 5.953, -0.238, 6.477), new PathNode.QuadTo(0.797, 7, 2, 7),
        new PathNode.QuadTo(2.383, 7, 2.723, 6.949), new PathNode.QuadTo(3.062, 6.898, 3.387, 6.801),
        new PathNode.QuadTo(3.711, 6.703, 4.027, 6.559),
        new PathNode.QuadTo(4.344, 6.414, 4.672, 6.227),
        new PathNode.QuadTo(4.805, 6.148, 4.953, 6.148),
        new PathNode.QuadTo(5.031, 6.148, 5.281, 6.227),
        new PathNode.QuadTo(5.531, 6.305, 5.824, 6.402), new PathNode.QuadTo(6.117, 6.5, 6.383, 6.598),
        new PathNode.QuadTo(6.648, 6.695, 6.758, 6.727),
        new PathNode.QuadTo(6.734, 6.648, 6.688, 6.488),
        new PathNode.QuadTo(6.641, 6.328, 6.582, 6.137),
        new PathNode.QuadTo(6.523, 5.945, 6.461, 5.738),
        new PathNode.QuadTo(6.398, 5.531, 6.348, 5.348), new PathNode.QuadTo(6.297, 5.164, 6.266, 5.02),
        new PathNode.QuadTo(6.234, 4.875, 6.234, 4.812), new PathNode.QuadTo(6.234, 4.734, 6.25, 4.676),
        new PathNode.QuadTo(6.266, 4.617, 6.305, 4.555),
        new PathNode.QuadTo(6.469, 4.242, 6.598, 3.938), new PathNode.QuadTo(6.727, 3.633, 6.816, 3.32),
        new PathNode.QuadTo(6.906, 3.008, 6.953, 2.684), new PathNode.QuadTo(7, 2.359, 7, 2),
        new PathNode.QuadTo(7, 1.414, 6.863, 0.848), new PathNode.QuadTo(6.727, 0.281, 6.469, -0.234),
        new PathNode.QuadTo(6.211, -0.75, 5.84, -1.199), new PathNode.QuadTo(5.469, -1.648, 5, -2),
        new PathNode.QuadTo(5, -2.617, 4.891, -3.258),
        new PathNode.QuadTo(5.602, -2.875, 6.176, -2.312),
        new PathNode.QuadTo(6.75, -1.75, 7.156, -1.07),
        new PathNode.QuadTo(7.562, -0.391, 7.781, 0.383), new PathNode.QuadTo(8, 1.156, 8, 1.961),
        new PathNode.QuadTo(8, 2.742, 7.824, 3.465), new PathNode.QuadTo(7.648, 4.188, 7.273, 4.875),
        new PathNode.QuadTo(7.297, 4.961, 7.363, 5.176), new PathNode.QuadTo(7.43, 5.391, 7.508, 5.664),
        new PathNode.QuadTo(7.586, 5.938, 7.676, 6.238),
        new PathNode.QuadTo(7.766, 6.539, 7.836, 6.801), new PathNode.QuadTo(7.906, 7.062, 7.953, 7.25),
        new PathNode.QuadTo(8, 7.438, 8, 7.492), new PathNode.QuadTo(8, 7.695, 7.855, 7.848),
        new PathNode.QuadTo(7.711, 8, 7.5, 8), new PathNode.QuadTo(7.445, 8, 7.262, 7.949),
        new PathNode.QuadTo(7.078, 7.898, 6.832, 7.816),
        new PathNode.QuadTo(6.586, 7.734, 6.301, 7.641),
        new PathNode.QuadTo(6.016, 7.547, 5.758, 7.457), new PathNode.QuadTo(5.5, 7.367, 5.297, 7.297),
        new PathNode.QuadTo(5.094, 7.227, 5.008, 7.195),
        new PathNode.QuadTo(4.273, 7.609, 3.523, 7.805), new PathNode.QuadTo(2.773, 8, 1.938, 8),
        new PathNode.QuadTo(1.133, 8, 0.363, 7.777), new PathNode.QuadTo(-0.406, 7.555, -1.082, 7.148),
        new PathNode.QuadTo(-1.758, 6.742, -2.316, 6.164),
        new PathNode.QuadTo(-2.875, 5.586, -3.258, 4.883), PathNode.Close.Instance,
        new PathNode.MoveTo(-3.5, -0.5), new PathNode.QuadTo(-3.703, -0.5, -3.852, -0.648),
        new PathNode.QuadTo(-4, -0.797, -4, -1), new PathNode.QuadTo(-4, -1.203, -3.852, -1.352),
        new PathNode.QuadTo(-3.703, -1.5, -3.5, -1.5), new PathNode.LineTo(-1.5, -1.5),
        new PathNode.QuadTo(-1.297, -1.5, -1.148, -1.352), new PathNode.QuadTo(-1, -1.203, -1, -1),
        new PathNode.QuadTo(-1, -0.797, -1.148, -0.648), new PathNode.QuadTo(-1.297, -0.5, -1.5, -0.5),
        PathNode.Close.Instance,
    };

    /// <summary>U+E71D（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] CatDefault16 { get; } =
    {
        new PathNode.MoveTo(-6, -3), new PathNode.QuadTo(-6.211, -3, -6.395, -3.078),
        new PathNode.QuadTo(-6.578, -3.156, -6.711, -3.289),
        new PathNode.QuadTo(-6.844, -3.422, -6.922, -3.605), new PathNode.QuadTo(-7, -3.789, -7, -4),
        new PathNode.LineTo(-7, -6), new PathNode.QuadTo(-7, -6.211, -6.922, -6.391),
        new PathNode.QuadTo(-6.844, -6.57, -6.707, -6.707),
        new PathNode.QuadTo(-6.57, -6.844, -6.391, -6.922), new PathNode.QuadTo(-6.211, -7, -6, -7),
        new PathNode.LineTo(-4, -7), new PathNode.QuadTo(-3.797, -7, -3.613, -6.922),
        new PathNode.QuadTo(-3.43, -6.844, -3.293, -6.707),
        new PathNode.QuadTo(-3.156, -6.57, -3.078, -6.387), new PathNode.QuadTo(-3, -6.203, -3, -6),
        new PathNode.LineTo(-3, -4), new PathNode.QuadTo(-3, -3.789, -3.078, -3.609),
        new PathNode.QuadTo(-3.156, -3.43, -3.293, -3.293),
        new PathNode.QuadTo(-3.43, -3.156, -3.609, -3.078), new PathNode.QuadTo(-3.789, -3, -4, -3),
        PathNode.Close.Instance, new PathNode.MoveTo(-6, -6), new PathNode.LineTo(-6, -4),
        new PathNode.LineTo(-4, -4), new PathNode.LineTo(-4, -6), PathNode.Close.Instance,
        new PathNode.MoveTo(-1.5, -5), new PathNode.QuadTo(-1.703, -5, -1.852, -5.148),
        new PathNode.QuadTo(-2, -5.297, -2, -5.5), new PathNode.QuadTo(-2, -5.703, -1.852, -5.852),
        new PathNode.QuadTo(-1.703, -6, -1.5, -6), new PathNode.LineTo(6.5, -6),
        new PathNode.QuadTo(6.703, -6, 6.852, -5.852), new PathNode.QuadTo(7, -5.703, 7, -5.5),
        new PathNode.QuadTo(7, -5.297, 6.852, -5.148), new PathNode.QuadTo(6.703, -5, 6.5, -5),
        PathNode.Close.Instance, new PathNode.MoveTo(-6, 2),
        new PathNode.QuadTo(-6.211, 2, -6.395, 1.922),
        new PathNode.QuadTo(-6.578, 1.844, -6.711, 1.711),
        new PathNode.QuadTo(-6.844, 1.578, -6.922, 1.395), new PathNode.QuadTo(-7, 1.211, -7, 1),
        new PathNode.LineTo(-7, -1), new PathNode.QuadTo(-7, -1.211, -6.922, -1.391),
        new PathNode.QuadTo(-6.844, -1.57, -6.707, -1.707),
        new PathNode.QuadTo(-6.57, -1.844, -6.391, -1.922), new PathNode.QuadTo(-6.211, -2, -6, -2),
        new PathNode.LineTo(-4, -2), new PathNode.QuadTo(-3.797, -2, -3.613, -1.922),
        new PathNode.QuadTo(-3.43, -1.844, -3.293, -1.707),
        new PathNode.QuadTo(-3.156, -1.57, -3.078, -1.387), new PathNode.QuadTo(-3, -1.203, -3, -1),
        new PathNode.LineTo(-3, 1), new PathNode.QuadTo(-3, 1.211, -3.078, 1.391),
        new PathNode.QuadTo(-3.156, 1.57, -3.293, 1.707),
        new PathNode.QuadTo(-3.43, 1.844, -3.609, 1.922), new PathNode.QuadTo(-3.789, 2, -4, 2),
        PathNode.Close.Instance, new PathNode.MoveTo(-6, -1), new PathNode.LineTo(-6, 1),
        new PathNode.LineTo(-4, 1), new PathNode.LineTo(-4, -1), PathNode.Close.Instance,
        new PathNode.MoveTo(-1.5, 0), new PathNode.QuadTo(-1.703, 0, -1.852, -0.148),
        new PathNode.QuadTo(-2, -0.297, -2, -0.5), new PathNode.QuadTo(-2, -0.703, -1.852, -0.852),
        new PathNode.QuadTo(-1.703, -1, -1.5, -1), new PathNode.LineTo(6.5, -1),
        new PathNode.QuadTo(6.703, -1, 6.852, -0.852), new PathNode.QuadTo(7, -0.703, 7, -0.5),
        new PathNode.QuadTo(7, -0.297, 6.852, -0.148), new PathNode.QuadTo(6.703, 0, 6.5, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(-6, 7),
        new PathNode.QuadTo(-6.211, 7, -6.395, 6.922),
        new PathNode.QuadTo(-6.578, 6.844, -6.711, 6.711),
        new PathNode.QuadTo(-6.844, 6.578, -6.922, 6.395), new PathNode.QuadTo(-7, 6.211, -7, 6),
        new PathNode.LineTo(-7, 4), new PathNode.QuadTo(-7, 3.789, -6.922, 3.609),
        new PathNode.QuadTo(-6.844, 3.43, -6.707, 3.293),
        new PathNode.QuadTo(-6.57, 3.156, -6.391, 3.078), new PathNode.QuadTo(-6.211, 3, -6, 3),
        new PathNode.LineTo(-4, 3), new PathNode.QuadTo(-3.797, 3, -3.613, 3.078),
        new PathNode.QuadTo(-3.43, 3.156, -3.293, 3.293),
        new PathNode.QuadTo(-3.156, 3.43, -3.078, 3.613), new PathNode.QuadTo(-3, 3.797, -3, 4),
        new PathNode.LineTo(-3, 6), new PathNode.QuadTo(-3, 6.211, -3.078, 6.391),
        new PathNode.QuadTo(-3.156, 6.57, -3.293, 6.707),
        new PathNode.QuadTo(-3.43, 6.844, -3.609, 6.922), new PathNode.QuadTo(-3.789, 7, -4, 7),
        PathNode.Close.Instance, new PathNode.MoveTo(-6, 4), new PathNode.LineTo(-6, 6),
        new PathNode.LineTo(-4, 6), new PathNode.LineTo(-4, 4), PathNode.Close.Instance,
        new PathNode.MoveTo(-1.5, 5), new PathNode.QuadTo(-1.703, 5, -1.852, 4.852),
        new PathNode.QuadTo(-2, 4.703, -2, 4.5), new PathNode.QuadTo(-2, 4.297, -1.852, 4.148),
        new PathNode.QuadTo(-1.703, 4, -1.5, 4), new PathNode.LineTo(6.5, 4),
        new PathNode.QuadTo(6.703, 4, 6.852, 4.148), new PathNode.QuadTo(7, 4.297, 7, 4.5),
        new PathNode.QuadTo(7, 4.703, 6.852, 4.852), new PathNode.QuadTo(6.703, 5, 6.5, 5),
        PathNode.Close.Instance,
    };

    // —— 以下字形轮廓自 SegoeIcons.ttf 抠取（16px 画幅，字形边界居中，y 朝下），禁止手绘近似。 ——
    /// <summary>U+E706（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] ThemeSun16 { get; } =
    {
        new PathNode.MoveTo(-0.5, -6.5), new PathNode.LineTo(-0.5, -7.5),
        new PathNode.QuadTo(-0.5, -7.703, -0.352, -7.852), new PathNode.QuadTo(-0.203, -8, 0, -8),
        new PathNode.QuadTo(0.203, -8, 0.352, -7.852), new PathNode.QuadTo(0.5, -7.703, 0.5, -7.5),
        new PathNode.LineTo(0.5, -6.5), new PathNode.QuadTo(0.5, -6.297, 0.352, -6.148),
        new PathNode.QuadTo(0.203, -6, 0, -6), new PathNode.QuadTo(-0.203, -6, -0.352, -6.148),
        new PathNode.QuadTo(-0.5, -6.297, -0.5, -6.5), PathNode.Close.Instance,
        new PathNode.MoveTo(-6, -5.5), new PathNode.QuadTo(-6, -5.703, -5.852, -5.852),
        new PathNode.QuadTo(-5.703, -6, -5.5, -6), new PathNode.QuadTo(-5.297, -6, -5.148, -5.852),
        new PathNode.LineTo(-4.148, -4.852), new PathNode.QuadTo(-4, -4.703, -4, -4.5),
        new PathNode.QuadTo(-4, -4.297, -4.148, -4.148), new PathNode.QuadTo(-4.297, -4, -4.5, -4),
        new PathNode.QuadTo(-4.703, -4, -4.852, -4.148), new PathNode.LineTo(-5.852, -5.148),
        new PathNode.QuadTo(-6, -5.297, -6, -5.5), PathNode.Close.Instance,
        new PathNode.MoveTo(4, -4.5), new PathNode.QuadTo(4, -4.703, 4.148, -4.852),
        new PathNode.LineTo(5.148, -5.852), new PathNode.QuadTo(5.297, -6, 5.5, -6),
        new PathNode.QuadTo(5.703, -6, 5.852, -5.852), new PathNode.QuadTo(6, -5.703, 6, -5.5),
        new PathNode.QuadTo(6, -5.297, 5.852, -5.148), new PathNode.LineTo(4.852, -4.148),
        new PathNode.QuadTo(4.703, -4, 4.5, -4), new PathNode.QuadTo(4.297, -4, 4.148, -4.148),
        new PathNode.QuadTo(4, -4.297, 4, -4.5), PathNode.Close.Instance, new PathNode.MoveTo(-4, 0),
        new PathNode.LineTo(-4, -0.078), new PathNode.QuadTo(-4, -0.891, -3.676, -1.605),
        new PathNode.QuadTo(-3.352, -2.32, -2.801, -2.852),
        new PathNode.QuadTo(-2.25, -3.383, -1.527, -3.691), new PathNode.QuadTo(-0.805, -4, 0, -4),
        new PathNode.QuadTo(0.828, -4, 1.559, -3.688),
        new PathNode.QuadTo(2.289, -3.375, 2.832, -2.832),
        new PathNode.QuadTo(3.375, -2.289, 3.688, -1.559), new PathNode.QuadTo(4, -0.828, 4, 0),
        new PathNode.QuadTo(4, 0.828, 3.688, 1.559), new PathNode.QuadTo(3.375, 2.289, 2.832, 2.832),
        new PathNode.QuadTo(2.289, 3.375, 1.559, 3.688), new PathNode.QuadTo(0.828, 4, 0, 4),
        new PathNode.QuadTo(-0.828, 4, -1.559, 3.688),
        new PathNode.QuadTo(-2.289, 3.375, -2.832, 2.832),
        new PathNode.QuadTo(-3.375, 2.289, -3.688, 1.559), new PathNode.QuadTo(-4, 0.828, -4, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(3, 0), new PathNode.LineTo(3, -0.062),
        new PathNode.QuadTo(3, -0.672, 2.758, -1.207),
        new PathNode.QuadTo(2.516, -1.742, 2.102, -2.141),
        new PathNode.QuadTo(1.688, -2.539, 1.145, -2.77), new PathNode.QuadTo(0.602, -3, 0, -3),
        new PathNode.QuadTo(-0.625, -3, -1.172, -2.766),
        new PathNode.QuadTo(-1.719, -2.531, -2.125, -2.125),
        new PathNode.QuadTo(-2.531, -1.719, -2.766, -1.172), new PathNode.QuadTo(-3, -0.625, -3, 0),
        new PathNode.QuadTo(-3, 0.625, -2.766, 1.172),
        new PathNode.QuadTo(-2.531, 1.719, -2.125, 2.125),
        new PathNode.QuadTo(-1.719, 2.531, -1.172, 2.766), new PathNode.QuadTo(-0.625, 3, 0, 3),
        new PathNode.QuadTo(0.625, 3, 1.172, 2.766), new PathNode.QuadTo(1.719, 2.531, 2.125, 2.125),
        new PathNode.QuadTo(2.531, 1.719, 2.766, 1.172), new PathNode.QuadTo(3, 0.625, 3, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(-7.5, 0.5),
        new PathNode.QuadTo(-7.703, 0.5, -7.852, 0.352), new PathNode.QuadTo(-8, 0.203, -8, 0),
        new PathNode.QuadTo(-8, -0.203, -7.852, -0.352), new PathNode.QuadTo(-7.703, -0.5, -7.5, -0.5),
        new PathNode.LineTo(-6.5, -0.5), new PathNode.QuadTo(-6.297, -0.5, -6.148, -0.352),
        new PathNode.QuadTo(-6, -0.203, -6, 0), new PathNode.QuadTo(-6, 0.203, -6.148, 0.352),
        new PathNode.QuadTo(-6.297, 0.5, -6.5, 0.5), PathNode.Close.Instance,
        new PathNode.MoveTo(6.5, 0.5), new PathNode.QuadTo(6.297, 0.5, 6.148, 0.352),
        new PathNode.QuadTo(6, 0.203, 6, 0), new PathNode.QuadTo(6, -0.203, 6.148, -0.352),
        new PathNode.QuadTo(6.297, -0.5, 6.5, -0.5), new PathNode.LineTo(7.5, -0.5),
        new PathNode.QuadTo(7.703, -0.5, 7.852, -0.352), new PathNode.QuadTo(8, -0.203, 8, 0),
        new PathNode.QuadTo(8, 0.203, 7.852, 0.352), new PathNode.QuadTo(7.703, 0.5, 7.5, 0.5),
        PathNode.Close.Instance, new PathNode.MoveTo(-6, 5.5),
        new PathNode.QuadTo(-6, 5.297, -5.852, 5.148), new PathNode.LineTo(-4.852, 4.148),
        new PathNode.QuadTo(-4.703, 4, -4.5, 4), new PathNode.QuadTo(-4.297, 4, -4.148, 4.148),
        new PathNode.QuadTo(-4, 4.297, -4, 4.5), new PathNode.QuadTo(-4, 4.703, -4.148, 4.852),
        new PathNode.LineTo(-5.148, 5.852), new PathNode.QuadTo(-5.297, 6, -5.5, 6),
        new PathNode.QuadTo(-5.703, 6, -5.852, 5.852), new PathNode.QuadTo(-6, 5.703, -6, 5.5),
        PathNode.Close.Instance, new PathNode.MoveTo(4, 4.5),
        new PathNode.QuadTo(4, 4.297, 4.148, 4.148), new PathNode.QuadTo(4.297, 4, 4.5, 4),
        new PathNode.QuadTo(4.703, 4, 4.852, 4.148), new PathNode.LineTo(5.852, 5.148),
        new PathNode.QuadTo(6, 5.297, 6, 5.5), new PathNode.QuadTo(6, 5.703, 5.852, 5.852),
        new PathNode.QuadTo(5.703, 6, 5.5, 6), new PathNode.QuadTo(5.297, 6, 5.148, 5.852),
        new PathNode.LineTo(4.148, 4.852), new PathNode.QuadTo(4, 4.703, 4, 4.5),
        PathNode.Close.Instance, new PathNode.MoveTo(-0.5, 7.5), new PathNode.LineTo(-0.5, 6.5),
        new PathNode.QuadTo(-0.5, 6.297, -0.352, 6.148), new PathNode.QuadTo(-0.203, 6, 0, 6),
        new PathNode.QuadTo(0.203, 6, 0.352, 6.148), new PathNode.QuadTo(0.5, 6.297, 0.5, 6.5),
        new PathNode.LineTo(0.5, 7.5), new PathNode.QuadTo(0.5, 7.703, 0.352, 7.852),
        new PathNode.QuadTo(0.203, 8, 0, 8), new PathNode.QuadTo(-0.203, 8, -0.352, 7.852),
        new PathNode.QuadTo(-0.5, 7.703, -0.5, 7.5), PathNode.Close.Instance,
    };

    /// <summary>U+E708（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] ThemeMoon16 { get; } =
    {
        new PathNode.MoveTo(-7.328, 4.18), new PathNode.QuadTo(-7.328, 3.953, -7.223, 3.836),
        new PathNode.QuadTo(-7.117, 3.719, -6.938, 3.617),
        new PathNode.QuadTo(-6.719, 3.5, -6.469, 3.426),
        new PathNode.QuadTo(-6.219, 3.352, -5.992, 3.258),
        new PathNode.QuadTo(-5.305, 2.984, -4.648, 2.641),
        new PathNode.QuadTo(-3.992, 2.297, -3.406, 1.852),
        new PathNode.QuadTo(-2.672, 1.297, -2.117, 0.605),
        new PathNode.QuadTo(-1.562, -0.086, -1.191, -0.871),
        new PathNode.QuadTo(-0.82, -1.656, -0.633, -2.523),
        new PathNode.QuadTo(-0.445, -3.391, -0.445, -4.305),
        new PathNode.QuadTo(-0.445, -5.062, -0.566, -5.785),
        new PathNode.QuadTo(-0.688, -6.508, -0.836, -7.242),
        new PathNode.QuadTo(-0.844, -7.281, -0.848, -7.312),
        new PathNode.QuadTo(-0.852, -7.344, -0.852, -7.383),
        new PathNode.QuadTo(-0.852, -7.633, -0.68, -7.805),
        new PathNode.QuadTo(-0.508, -7.977, -0.258, -7.977),
        new PathNode.QuadTo(0.188, -7.977, 0.66, -7.895),
        new PathNode.QuadTo(1.133, -7.812, 1.598, -7.668),
        new PathNode.QuadTo(2.062, -7.523, 2.508, -7.332),
        new PathNode.QuadTo(2.953, -7.141, 3.336, -6.922),
        new PathNode.QuadTo(4.258, -6.391, 5, -5.645), new PathNode.QuadTo(5.742, -4.898, 6.258, -4),
        new PathNode.QuadTo(6.773, -3.102, 7.051, -2.082), new PathNode.QuadTo(7.328, -1.062, 7.328, 0),
        new PathNode.QuadTo(7.328, 1.102, 7.043, 2.121),
        new PathNode.QuadTo(6.758, 3.141, 6.234, 4.027),
        new PathNode.QuadTo(5.711, 4.914, 4.984, 5.641),
        new PathNode.QuadTo(4.258, 6.367, 3.367, 6.887),
        new PathNode.QuadTo(2.477, 7.406, 1.457, 7.691),
        new PathNode.QuadTo(0.438, 7.977, -0.664, 7.977),
        new PathNode.QuadTo(-1.602, 7.977, -2.555, 7.738),
        new PathNode.QuadTo(-3.508, 7.5, -4.375, 7.055),
        new PathNode.QuadTo(-5.242, 6.609, -5.98, 5.969),
        new PathNode.QuadTo(-6.719, 5.328, -7.227, 4.523),
        new PathNode.QuadTo(-7.328, 4.367, -7.328, 4.18), PathNode.Close.Instance,
        new PathNode.MoveTo(-0.664, 6.969), new PathNode.QuadTo(0.297, 6.969, 1.191, 6.719),
        new PathNode.QuadTo(2.086, 6.469, 2.863, 6.02), new PathNode.QuadTo(3.641, 5.57, 4.277, 4.934),
        new PathNode.QuadTo(4.914, 4.297, 5.371, 3.523), new PathNode.QuadTo(5.828, 2.75, 6.078, 1.855),
        new PathNode.QuadTo(6.328, 0.961, 6.328, 0), new PathNode.QuadTo(6.328, -0.875, 6.121, -1.695),
        new PathNode.QuadTo(5.914, -2.516, 5.527, -3.25),
        new PathNode.QuadTo(5.141, -3.984, 4.598, -4.609),
        new PathNode.QuadTo(4.055, -5.234, 3.379, -5.715),
        new PathNode.QuadTo(2.703, -6.195, 1.914, -6.508),
        new PathNode.QuadTo(1.125, -6.82, 0.258, -6.93),
        new PathNode.QuadTo(0.391, -6.281, 0.473, -5.629),
        new PathNode.QuadTo(0.555, -4.977, 0.555, -4.312),
        new PathNode.QuadTo(0.555, -3.172, 0.293, -2.102),
        new PathNode.QuadTo(0.031, -1.031, -0.5, -0.023),
        new PathNode.QuadTo(-0.953, 0.836, -1.555, 1.504),
        new PathNode.QuadTo(-2.156, 2.172, -2.871, 2.699),
        new PathNode.QuadTo(-3.586, 3.227, -4.402, 3.633),
        new PathNode.QuadTo(-5.219, 4.039, -6.094, 4.375),
        new PathNode.QuadTo(-5.602, 4.992, -4.988, 5.477),
        new PathNode.QuadTo(-4.375, 5.961, -3.676, 6.293),
        new PathNode.QuadTo(-2.977, 6.625, -2.215, 6.797),
        new PathNode.QuadTo(-1.453, 6.969, -0.664, 6.969), PathNode.Close.Instance,
    };

/// <summary>
/// 内置图标矢量图（对应 Compose 的 <c>ImageVector</c> 静态面）：路径由 Segoe Fluent Icons
/// 字形轮廓抠取（见 <see cref="IconGlyphs"/>），16px 画幅居中坐标经根组平移入 16x16 viewport。
/// 路径自带黑填充占位：元素级 TintColor 覆盖之（未给 Tint 时节点回落到此黑，调用方应传主题色）。
/// </summary>
    // —— 以下字形轮廓自 SegoeIcons.ttf 抠取（16px 画幅，字形边界居中，y 朝下），禁止手绘近似。 ——
    /// <summary>U+F78D（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] Eye16 { get; } =
    {
        new PathNode.MoveTo(-8, 0.664), new PathNode.QuadTo(-8, 0.578, -7.977, 0.492),
        new PathNode.QuadTo(-7.742, -0.391, -7.309, -1.168),
        new PathNode.QuadTo(-6.875, -1.945, -6.285, -2.594),
        new PathNode.QuadTo(-5.695, -3.242, -4.98, -3.75),
        new PathNode.QuadTo(-4.266, -4.258, -3.457, -4.613),
        new PathNode.QuadTo(-2.648, -4.969, -1.773, -5.152),
        new PathNode.QuadTo(-0.898, -5.336, 0, -5.336),
        new PathNode.QuadTo(0.891, -5.336, 1.762, -5.152),
        new PathNode.QuadTo(2.633, -4.969, 3.441, -4.617),
        new PathNode.QuadTo(4.25, -4.266, 4.973, -3.754),
        new PathNode.QuadTo(5.695, -3.242, 6.285, -2.598),
        new PathNode.QuadTo(6.875, -1.953, 7.309, -1.18),
        new PathNode.QuadTo(7.742, -0.406, 7.977, 0.477), new PathNode.QuadTo(8, 0.562, 8, 0.656),
        new PathNode.QuadTo(8, 0.938, 7.809, 1.129), new PathNode.QuadTo(7.617, 1.32, 7.336, 1.32),
        new PathNode.QuadTo(7.102, 1.32, 6.934, 1.188), new PathNode.QuadTo(6.766, 1.055, 6.688, 0.836),
        new PathNode.QuadTo(6.617, 0.617, 6.551, 0.43), new PathNode.QuadTo(6.484, 0.242, 6.414, 0.059),
        new PathNode.QuadTo(6.344, -0.125, 6.258, -0.305),
        new PathNode.QuadTo(6.172, -0.484, 6.047, -0.688),
        new PathNode.QuadTo(5.586, -1.461, 4.934, -2.074),
        new PathNode.QuadTo(4.281, -2.688, 3.5, -3.113),
        new PathNode.QuadTo(2.719, -3.539, 1.848, -3.77), new PathNode.QuadTo(0.977, -4, 0.086, -4),
        new PathNode.LineTo(-0.086, -4), new PathNode.QuadTo(-0.977, -4, -1.848, -3.77),
        new PathNode.QuadTo(-2.719, -3.539, -3.5, -3.109),
        new PathNode.QuadTo(-4.281, -2.68, -4.938, -2.066),
        new PathNode.QuadTo(-5.594, -1.453, -6.047, -0.68),
        new PathNode.QuadTo(-6.172, -0.477, -6.258, -0.293),
        new PathNode.QuadTo(-6.344, -0.109, -6.414, 0.07),
        new PathNode.QuadTo(-6.484, 0.25, -6.551, 0.438),
        new PathNode.QuadTo(-6.617, 0.625, -6.688, 0.844),
        new PathNode.QuadTo(-6.766, 1.062, -6.93, 1.199),
        new PathNode.QuadTo(-7.094, 1.336, -7.336, 1.336),
        new PathNode.QuadTo(-7.469, 1.336, -7.59, 1.281),
        new PathNode.QuadTo(-7.711, 1.227, -7.801, 1.137),
        new PathNode.QuadTo(-7.891, 1.047, -7.945, 0.926), new PathNode.QuadTo(-8, 0.805, -8, 0.664),
        PathNode.Close.Instance, new PathNode.MoveTo(-4, 1.336), new PathNode.LineTo(-4, 1.258),
        new PathNode.QuadTo(-4, 0.445, -3.676, -0.27),
        new PathNode.QuadTo(-3.352, -0.984, -2.801, -1.516),
        new PathNode.QuadTo(-2.25, -2.047, -1.527, -2.355),
        new PathNode.QuadTo(-0.805, -2.664, 0, -2.664),
        new PathNode.QuadTo(0.828, -2.664, 1.559, -2.352),
        new PathNode.QuadTo(2.289, -2.039, 2.832, -1.496),
        new PathNode.QuadTo(3.375, -0.953, 3.688, -0.223), new PathNode.QuadTo(4, 0.508, 4, 1.336),
        new PathNode.QuadTo(4, 2.164, 3.688, 2.895), new PathNode.QuadTo(3.375, 3.625, 2.832, 4.168),
        new PathNode.QuadTo(2.289, 4.711, 1.559, 5.023), new PathNode.QuadTo(0.828, 5.336, 0, 5.336),
        new PathNode.QuadTo(-0.828, 5.336, -1.559, 5.023),
        new PathNode.QuadTo(-2.289, 4.711, -2.832, 4.168),
        new PathNode.QuadTo(-3.375, 3.625, -3.688, 2.895), new PathNode.QuadTo(-4, 2.164, -4, 1.336),
        PathNode.Close.Instance, new PathNode.MoveTo(2.664, 1.336), new PathNode.LineTo(2.664, 1.281),
        new PathNode.QuadTo(2.664, 0.742, 2.449, 0.266),
        new PathNode.QuadTo(2.234, -0.211, 1.867, -0.566),
        new PathNode.QuadTo(1.5, -0.922, 1.016, -1.129), new PathNode.QuadTo(0.531, -1.336, 0, -1.336),
        new PathNode.QuadTo(-0.555, -1.336, -1.039, -1.125),
        new PathNode.QuadTo(-1.523, -0.914, -1.883, -0.551),
        new PathNode.QuadTo(-2.242, -0.188, -2.453, 0.301),
        new PathNode.QuadTo(-2.664, 0.789, -2.664, 1.336),
        new PathNode.QuadTo(-2.664, 1.891, -2.453, 2.375),
        new PathNode.QuadTo(-2.242, 2.859, -1.883, 3.219),
        new PathNode.QuadTo(-1.523, 3.578, -1.039, 3.789), new PathNode.QuadTo(-0.555, 4, 0, 4),
        new PathNode.QuadTo(0.547, 4, 1.035, 3.789), new PathNode.QuadTo(1.523, 3.578, 1.883, 3.219),
        new PathNode.QuadTo(2.242, 2.859, 2.453, 2.375),
        new PathNode.QuadTo(2.664, 1.891, 2.664, 1.336), PathNode.Close.Instance,
    };
    // —— 以下字形轮廓自 SegoeIcons.ttf 抠取（16px 画幅，字形边界居中，y 朝下），禁止手绘近似。 ——
    /// <summary>U+E73E（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] Check16 { get; } =
    {
        new PathNode.MoveTo(-6, 0.25), new PathNode.QuadTo(-6, 0.047, -5.852, -0.102),
        new PathNode.QuadTo(-5.703, -0.25, -5.5, -0.25),
        new PathNode.QuadTo(-5.297, -0.25, -5.148, -0.102), new PathNode.LineTo(-2, 3.039),
        new PathNode.LineTo(5.148, -4.102), new PathNode.QuadTo(5.297, -4.25, 5.5, -4.25),
        new PathNode.QuadTo(5.703, -4.25, 5.852, -4.102), new PathNode.QuadTo(6, -3.953, 6, -3.75),
        new PathNode.QuadTo(6, -3.547, 5.852, -3.398), new PathNode.LineTo(-1.648, 4.102),
        new PathNode.QuadTo(-1.797, 4.25, -2, 4.25), new PathNode.QuadTo(-2.203, 4.25, -2.352, 4.102),
        new PathNode.LineTo(-5.852, 0.602), new PathNode.QuadTo(-6, 0.453, -6, 0.25),
        PathNode.Close.Instance,
    };

    /// <summary>U+E8BB（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] Close16 { get; } =
    {
        new PathNode.MoveTo(0, 1.133), new PathNode.LineTo(-6.633, 7.766),
        new PathNode.QuadTo(-6.867, 8, -7.195, 8), new PathNode.QuadTo(-7.539, 8, -7.77, 7.77),
        new PathNode.QuadTo(-8, 7.539, -8, 7.195), new PathNode.QuadTo(-8, 6.867, -7.766, 6.633),
        new PathNode.LineTo(-1.133, 0), new PathNode.LineTo(-7.766, -6.633),
        new PathNode.QuadTo(-8, -6.867, -8, -7.203), new PathNode.QuadTo(-8, -7.367, -7.938, -7.516),
        new PathNode.QuadTo(-7.875, -7.664, -7.766, -7.77),
        new PathNode.QuadTo(-7.656, -7.875, -7.508, -7.938),
        new PathNode.QuadTo(-7.359, -8, -7.195, -8), new PathNode.QuadTo(-6.867, -8, -6.633, -7.766),
        new PathNode.LineTo(0, -1.133), new PathNode.LineTo(6.633, -7.766),
        new PathNode.QuadTo(6.867, -8, 7.203, -8), new PathNode.QuadTo(7.367, -8, 7.512, -7.938),
        new PathNode.QuadTo(7.656, -7.875, 7.766, -7.766),
        new PathNode.QuadTo(7.875, -7.656, 7.938, -7.512), new PathNode.QuadTo(8, -7.367, 8, -7.203),
        new PathNode.QuadTo(8, -6.867, 7.766, -6.633), new PathNode.LineTo(1.133, 0),
        new PathNode.LineTo(7.766, 6.633), new PathNode.QuadTo(8, 6.867, 8, 7.195),
        new PathNode.QuadTo(8, 7.359, 7.938, 7.508), new PathNode.QuadTo(7.875, 7.656, 7.77, 7.766),
        new PathNode.QuadTo(7.664, 7.875, 7.516, 7.938), new PathNode.QuadTo(7.367, 8, 7.203, 8),
        new PathNode.QuadTo(6.867, 8, 6.633, 7.766), PathNode.Close.Instance,
    };
    // —— 以下字形轮廓自 SegoeIcons.ttf 抠取（16px 画幅，字形边界居中，y 朝下），禁止手绘近似。 ——
    /// <summary>U+E712（Segoe Fluent Icons 抠取轮廓，16px）。</summary>
    public static PathNode[] More16 { get; } =
    {
        new PathNode.MoveTo(-6.25, 0), new PathNode.QuadTo(-6.25, -0.258, -6.148, -0.484),
        new PathNode.QuadTo(-6.047, -0.711, -5.879, -0.879),
        new PathNode.QuadTo(-5.711, -1.047, -5.484, -1.148),
        new PathNode.QuadTo(-5.258, -1.25, -5, -1.25),
        new PathNode.QuadTo(-4.742, -1.25, -4.516, -1.148),
        new PathNode.QuadTo(-4.289, -1.047, -4.121, -0.879),
        new PathNode.QuadTo(-3.953, -0.711, -3.852, -0.484),
        new PathNode.QuadTo(-3.75, -0.258, -3.75, 0), new PathNode.QuadTo(-3.75, 0.258, -3.852, 0.484),
        new PathNode.QuadTo(-3.953, 0.711, -4.121, 0.879),
        new PathNode.QuadTo(-4.289, 1.047, -4.516, 1.148), new PathNode.QuadTo(-4.742, 1.25, -5, 1.25),
        new PathNode.QuadTo(-5.258, 1.25, -5.484, 1.148),
        new PathNode.QuadTo(-5.711, 1.047, -5.879, 0.879),
        new PathNode.QuadTo(-6.047, 0.711, -6.148, 0.484), new PathNode.QuadTo(-6.25, 0.258, -6.25, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(-1.25, 0),
        new PathNode.QuadTo(-1.25, -0.258, -1.148, -0.484),
        new PathNode.QuadTo(-1.047, -0.711, -0.879, -0.879),
        new PathNode.QuadTo(-0.711, -1.047, -0.484, -1.148),
        new PathNode.QuadTo(-0.258, -1.25, 0, -1.25), new PathNode.QuadTo(0.258, -1.25, 0.484, -1.148),
        new PathNode.QuadTo(0.711, -1.047, 0.879, -0.879),
        new PathNode.QuadTo(1.047, -0.711, 1.148, -0.484), new PathNode.QuadTo(1.25, -0.258, 1.25, 0),
        new PathNode.QuadTo(1.25, 0.258, 1.148, 0.484), new PathNode.QuadTo(1.047, 0.711, 0.879, 0.879),
        new PathNode.QuadTo(0.711, 1.047, 0.484, 1.148), new PathNode.QuadTo(0.258, 1.25, 0, 1.25),
        new PathNode.QuadTo(-0.258, 1.25, -0.484, 1.148),
        new PathNode.QuadTo(-0.711, 1.047, -0.879, 0.879),
        new PathNode.QuadTo(-1.047, 0.711, -1.148, 0.484), new PathNode.QuadTo(-1.25, 0.258, -1.25, 0),
        PathNode.Close.Instance, new PathNode.MoveTo(3.75, 0),
        new PathNode.QuadTo(3.75, -0.258, 3.852, -0.484),
        new PathNode.QuadTo(3.953, -0.711, 4.121, -0.879),
        new PathNode.QuadTo(4.289, -1.047, 4.516, -1.148), new PathNode.QuadTo(4.742, -1.25, 5, -1.25),
        new PathNode.QuadTo(5.258, -1.25, 5.484, -1.148),
        new PathNode.QuadTo(5.711, -1.047, 5.879, -0.879),
        new PathNode.QuadTo(6.047, -0.711, 6.148, -0.484), new PathNode.QuadTo(6.25, -0.258, 6.25, 0),
        new PathNode.QuadTo(6.25, 0.258, 6.148, 0.484), new PathNode.QuadTo(6.047, 0.711, 5.879, 0.879),
        new PathNode.QuadTo(5.711, 1.047, 5.484, 1.148), new PathNode.QuadTo(5.258, 1.25, 5, 1.25),
        new PathNode.QuadTo(4.742, 1.25, 4.516, 1.148), new PathNode.QuadTo(4.289, 1.047, 4.121, 0.879),
        new PathNode.QuadTo(3.953, 0.711, 3.852, 0.484), new PathNode.QuadTo(3.75, 0.258, 3.75, 0),
        PathNode.Close.Instance,
    };
}

/// <summary><see cref="DrawScope"/> 进入 layout modifier 内容空间前的保存点。</summary>
internal readonly record struct DrawSpaceState(Point Offset, Size Size);

/// <summary>绘制阶段传给节点的上下文。</summary>
public sealed class DrawContext
{
    public ITextDrawingContext? TextDrawingContext { get; init; }

    public double Density { get; init; } = 1;
}
