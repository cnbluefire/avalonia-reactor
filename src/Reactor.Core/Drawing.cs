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

    public Node Node { get; }

    public DrawContext Context { get; }

    public DrawList List => _list;

    public int Depth => _depth;

    /// <summary>当前 layout 空间原点在根坐标系里的位置。</summary>
    public Point SpaceOrigin =>
        new(Node.Position.X + _spaceOffset.X, Node.Position.Y + _spaceOffset.Y);

    /// <summary>当前 layout 空间在根坐标系里的矩形。</summary>
    public Rect SpaceBounds =>
        new(SpaceOrigin.X, SpaceOrigin.Y, _spaceSize.Width, _spaceSize.Height);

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
    /// 填充折线箭头（WinUI 小箭头字形 E70D/E70E 等价画法：实心厚 V 形）：
    /// 尖朝上/下由 <paramref name="up"/> 决定，<paramref name="size"/> 为字形盒边长
    /// （ComboBox 12、NumberBox 12）。ScrollBar 箭头改用 SegoeIcons 字形轮廓，不走此处。
    /// </summary>
    public void FillChevron(Point center, bool up, Color color, double size = 10)
    {
        var dir = up ? -1 : 1;
        var halfWidth = size * 0.38;
        var apexY = dir * size * 0.26;
        var armOuterY = -dir * size * 0.18;
        var armInnerY = dir * size * 0.10;
        var innerApexY = -dir * size * 0.02;
        var path = new PathNode[]
        {
            new PathNode.MoveTo(center.X - halfWidth, center.Y + armOuterY),
            new PathNode.LineTo(center.X, center.Y + apexY),
            new PathNode.LineTo(center.X + halfWidth, center.Y + armOuterY),
            new PathNode.LineTo(center.X + halfWidth, center.Y + armInnerY),
            new PathNode.LineTo(center.X, center.Y + innerApexY),
            new PathNode.LineTo(center.X - halfWidth, center.Y + armInnerY),
            PathNode.Close.Instance,
        };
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

/// <summary><see cref="DrawScope"/> 进入 layout modifier 内容空间前的保存点。</summary>
internal readonly record struct DrawSpaceState(Point Offset, Size Size);

/// <summary>绘制阶段传给节点的上下文。</summary>
public sealed class DrawContext
{
    public ITextDrawingContext? TextDrawingContext { get; init; }

    public double Density { get; init; } = 1;
}
