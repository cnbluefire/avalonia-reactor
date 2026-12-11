using System;
using System.Numerics;

namespace Reactor.Core;

/// <summary>
/// 一个节点在树中的坐标系。对应 Compose 的 LayoutCoordinates。
///
/// 它回答三类问题：
/// <list type="bullet">
/// <item>这个节点的原点在父节点/根节点里是什么位置；</item>
/// <item>根节点里的一个点，转换到这个节点的本地坐标后是什么；</item>
/// <item>另一个节点的本地坐标，转换到这个节点里是什么。</item>
/// </list>
///
/// 布局坐标和视觉坐标要分开：<see cref="Node.Position"/> / <see cref="Node.Bounds"/> 仍是
/// 不含 <see cref="VisualProperties 变换"/> 的布局结果，绘制和裁剪继续使用它们；
/// 这里的矩阵额外把每一层 <see cref="VisualProperties 变换"/> 算进去，供命中测试、
/// 指针事件本地化和坐标查询使用。
/// </summary>
internal sealed class LayoutCoordinates
{
    private readonly Node _node;

    internal LayoutCoordinates(Node node)
    {
        _node = node ?? throw new ArgumentNullException(nameof(node));
    }

    public Node Node => _node;

    /// <summary>父节点的坐标系；根节点没有父坐标系。</summary>
    public LayoutCoordinates? ParentCoordinates => _node.IsTreeRoot ? null : _node.Parent?.Coordinates;

    /// <summary>节点和它的全部祖先都已 placed 时才算 attached。这里没有窗口，所以不涉及宿主。</summary>
    public bool IsAttached
    {
        get
        {
            for (var node = _node; node != null; node = node.Parent)
            {
                if (!node.IsPlaced)
                    return false;

                if (node.IsTreeRoot)
                    break;
            }

            return true;
        }
    }

    /// <summary>节点自身尺寸。和布局一样，不受变换影响。</summary>
    public Size Size => _node.Size;

    /// <summary>节点原点相对父坐标系的位置。对应 Compose 的 positionInParent。</summary>
    public Point PositionInParent => _node.RelativePosition;

    /// <summary>
    /// 节点原点在根坐标系里的位置。它包含祖先和自身的 VisualProperties 变换，
    /// 所以旋转/缩放后不再等于简单的 RelativePosition 累加。
    /// </summary>
    public Point PositionInRoot => LocalToWindow(Point.Zero);

    /// <summary>本地坐标到父坐标的矩阵：先应用本节点的 VisualProperties（含变换原点），再平移到 RelativePosition。</summary>
    public Matrix3x2 LocalToParentMatrix
    {
        get
        {
            var transform = _node.VisualProperties?.GetTransformMatrix(_node.Size) ?? Matrix3x2.Identity;
            return transform * Matrix3x2.CreateTranslation(
                (float)_node.RelativePosition.X,
                (float)_node.RelativePosition.Y);
        }
    }

    /// <summary>本地坐标到根坐标的矩阵。父节点、祖父节点的变换从内向外依次乘上去。</summary>
    public Matrix3x2 LocalToRootMatrix
    {
        get
        {
            var matrix = Matrix3x2.Identity;
            for (var node = _node; node != null; node = node.Parent)
            {
                var transform = node.VisualProperties?.GetTransformMatrix(node.Size) ?? Matrix3x2.Identity;
                matrix *= transform;
                matrix *= Matrix3x2.CreateTranslation(
                    (float)node.RelativePosition.X,
                    (float)node.RelativePosition.Y);

                if (node.IsTreeRoot)
                    break;
            }

            return matrix;
        }
    }

    /// <summary>根坐标到本地坐标的矩阵；矩阵不可逆（例如缩放到 0）时返回 null。</summary>
    public Matrix3x2? RootToLocalMatrix
    {
        get
        {
            var localToRoot = LocalToRootMatrix;
            return Matrix3x2.Invert(localToRoot, out var inverse) ? inverse : null;
        }
    }

    /// <summary>把本地坐标点映射到根坐标。</summary>
    public Point LocalToWindow(Point local) =>
        Transform(local, LocalToRootMatrix);

    /// <summary>
    /// 把根坐标点映射到本地坐标。不可逆变换返回 null。
    /// 对应 Compose 在层上做逆变换后再命中子节点。
    /// </summary>
    public Point? WindowToLocal(Point window)
    {
        var inverse = RootToLocalMatrix;
        return inverse.HasValue ? Transform(window, inverse.Value) : null;
    }

    /// <summary>把父坐标点映射到本地坐标；命中遍历逐层使用它。</summary>
    internal Point? ParentToLocal(Point parent)
    {
        var localToParent = LocalToParentMatrix;
        if (localToParent.IsIdentity)
            return parent;

        return Matrix3x2.Invert(localToParent, out var inverse)
            ? Transform(parent, inverse)
            : null;
    }

    /// <summary>
    /// 把 <paramref name="source"/> 坐标系里的点映射到本坐标系。
    /// 两个坐标系不在同一棵树里时返回 null。
    /// </summary>
    public Point? LocalPositionOf(LayoutCoordinates source, Point relativeToLocal)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (!ReferenceEquals(RootOf(_node), RootOf(source._node)))
            return null;

        return WindowToLocal(source.LocalToWindow(relativeToLocal));
    }

    /// <summary>
    /// 把一个节点坐标系的矩形映射到本坐标系，并返回轴对齐包围盒。
    /// 旋转后的矩形包围盒会变大，这是 Compose 同名 API 的语义。
    ///
    /// <paramref name="clipBounds"/> 为 true 时，结果还会裁到本节点的布局矩形；
    /// 这里还没有把 modifier 的圆角/内缩 clip 计入包围盒。
    /// </summary>
    public Rect LocalBoundingBoxOf(LayoutCoordinates source, bool clipBounds = true)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (!ReferenceEquals(RootOf(_node), RootOf(source._node)))
            return Rect.Empty;

        var sourceSize = source.Size;
        var origin = source.LocalToWindow(Point.Zero);
        var right = source.LocalToWindow(new Point(sourceSize.Width, 0));
        var bottom = source.LocalToWindow(new Point(0, sourceSize.Height));
        var corner = source.LocalToWindow(new Point(sourceSize.Width, sourceSize.Height));

        var inverse = RootToLocalMatrix;
        if (!inverse.HasValue)
            return Rect.Empty;

        origin = Transform(origin, inverse.Value);
        right = Transform(right, inverse.Value);
        bottom = Transform(bottom, inverse.Value);
        corner = Transform(corner, inverse.Value);

        var left = Math.Min(Math.Min(origin.X, right.X), Math.Min(bottom.X, corner.X));
        var top = Math.Min(Math.Min(origin.Y, right.Y), Math.Min(bottom.Y, corner.Y));
        var maxRight = Math.Max(Math.Max(origin.X, right.X), Math.Max(bottom.X, corner.X));
        var maxBottom = Math.Max(Math.Max(origin.Y, right.Y), Math.Max(bottom.Y, corner.Y));

        var bounds = Rect.FromLTRB(left, top, maxRight, maxBottom);
        if (!clipBounds)
            return bounds;

        var localBounds = new Rect(0, 0, Size.Width, Size.Height);
        return bounds.Intersect(localBounds);
    }

    /// <summary>
    /// 返回把 <paramref name="source"/> 的本地坐标映射到本本地坐标的矩阵。
    /// 本坐标系不可逆时返回 null。
    /// </summary>
    public Matrix3x2? TransformFrom(LayoutCoordinates source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (!ReferenceEquals(RootOf(_node), RootOf(source._node)))
            return null;

        var inverse = RootToLocalMatrix;
        return inverse.HasValue ? source.LocalToRootMatrix * inverse.Value : null;
    }

    private static Node RootOf(Node node)
    {
        var root = node;
        while (root.Parent != null && !root.IsTreeRoot)
            root = root.Parent;
        return root;
    }

    private static Point Transform(Point point, Matrix3x2 matrix)
    {
        var result = Vector2.Transform(new Vector2((float)point.X, (float)point.Y), matrix);
        return new Point(result.X, result.Y);
    }
}
