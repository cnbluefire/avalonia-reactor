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

public sealed record FillRoundedRectOp(Rect Rect, CornerRadius Radius, Color Color) : DrawOp;

public sealed record StrokeRoundedRectOp(Rect Rect, CornerRadius Radius, Color Color, double Width) : DrawOp;

/// <summary>画一段已经整形好的文本。绝不携带字形，Core 不负责整形。</summary>
public sealed record DrawTextOp(ITextLayout Layout, Point Origin, Color Color) : DrawOp;

public sealed record DrawImageOp(IImage Image, Rect Rect) : DrawOp;

public sealed record DrawPathOp(IPath Path, Color Color) : DrawOp;

public sealed record PushClipOp(Rect Rect, CornerRadius Radius) : DrawOp;

public sealed record PushTransformOp(Matrix3x2 Transform) : DrawOp;

public sealed record PopOp : DrawOp
{
    public static readonly PopOp Instance = new();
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
}

/// <summary>
/// 绘制阶段的唯一入口。它只暴露 7 个原语和一对 push/pop 栈操作。
/// </summary>
public sealed class DrawScope
{
    private readonly DrawList _list;
    private int _depth;

    internal DrawScope(Node node, DrawList list, DrawContext context)
    {
        Node = node;
        _list = list;
        Context = context;
    }

    public Node Node { get; }

    public DrawContext Context { get; }

    public DrawList List => _list;

    public int Depth => _depth;

    public void Fill(Rect rect, CornerRadius radius, Color color) =>
        _list.Add(new FillRoundedRectOp(rect, radius, color));

    public void Stroke(Rect rect, CornerRadius radius, Color color, double width) =>
        _list.Add(new StrokeRoundedRectOp(rect, radius, color, width));

    public void Text(ITextLayout layout, Point origin, Color color) =>
        _list.Add(new DrawTextOp(layout, origin, color));

    public void Image(IImage image, Rect rect) =>
        _list.Add(new DrawImageOp(image, rect));

    public void Path(IPath path, Color color) =>
        _list.Add(new DrawPathOp(path, color));

    public void PushClip(Rect rect, CornerRadius radius)
    {
        _list.Add(new PushClipOp(rect, radius));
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

    internal void EnsureBalanced()
    {
        if (_depth != 0)
            throw new InvalidOperationException($"Draw stack is not balanced: {_depth} unclosed push(es).");
    }
}

/// <summary>绘制阶段传给节点的上下文。</summary>
public sealed class DrawContext
{
    public ITextDrawingContext? TextDrawingContext { get; init; }

    public double Density { get; init; } = 1;
}
