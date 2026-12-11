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
}

/// <summary><see cref="DrawScope"/> 进入 layout modifier 内容空间前的保存点。</summary>
internal readonly record struct DrawSpaceState(Point Offset, Size Size);

/// <summary>绘制阶段传给节点的上下文。</summary>
public sealed class DrawContext
{
    public ITextDrawingContext? TextDrawingContext { get; init; }

    public double Density { get; init; } = 1;
}
