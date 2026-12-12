namespace Reactor.Core;

/// <summary>
/// 内嵌虚拟化的祖先可见切片（布局内部上下文，不做公开事件面）：
/// 虚拟面板在主轴无界时借最近祖先滚动器（或窗口）的视口，只物化
/// 「可见矩形 ∩ 自身矩形」在自身内容坐标中的那一段（切片）。切片在排列阶段
/// 由根坐标链与祖先裁剪求交得到；量测使用上一趟存下的切片，范围变化才失效重测。
/// </summary>
internal static class InheritedViewport
{
    /// <summary>
    /// 本节点可见切片在本节点本地（内容）坐标中的主轴区间。全行/全列不相交时长度为 0，
    /// 起点取朝向可见区的有符号位置（负=已滚出上界、正=尚在下界之外），范围计算据此钳到近端。
    /// </summary>
    internal static (double Start, double Length) SliceInLocal(Node node, bool vertical)
    {
        var visible = node.VisibleRectInRoot();
        var own = node.Bounds;
        var intersection = visible.Intersect(own);
        if (!intersection.IsEmpty)
        {
            return vertical
                ? (intersection.Top - own.Top, intersection.Height)
                : (intersection.Left - own.Left, intersection.Width);
        }

        if (vertical)
        {
            return (visible.Bottom <= own.Top ? visible.Bottom - own.Top : visible.Top - own.Top, 0);
        }

        return (visible.Right <= own.Left ? visible.Right - own.Left : visible.Left - own.Left, 0);
    }

    /// <summary>
    /// 首次量测（尚无存下切片）的暂定切片：已排列过的树按当前几何取切片（上一趟位置，
    /// 与存下切片同精度）；从未排列过则取内容起点起一屏，首次排列的守卫随后修正。
    /// </summary>
    internal static (double Start, double Length) ProvisionalSlice(Node node, bool vertical, double estimate)
    {
        if (node.Coordinates.IsAttached)
            return SliceInLocal(node, vertical);

        var viewport = node.TreeViewportPeek();
        var axis = vertical ? viewport.Height : viewport.Width;
        if (!double.IsFinite(axis) || axis <= 0)
            axis = estimate;

        return (0, axis);
    }

    /// <summary>
    /// 排列阶段登记观察：根画布尺寸与全部祖先滚动器的偏移。祖先滚动/窗口缩放时
    /// 本节点被失效排列（冒泡清除祖先排列合法位），排列闭包重跑并重新判定切片范围；
    /// 量测本身不被祖先滚动触发（范围未变不重测）。须在排列闭包内调用。
    /// </summary>
    internal static void ObserveAncestors(Node node)
    {
        _ = node.TreeViewportTracked();
        for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is IScrollViewport viewport)
                _ = viewport.State.Offset;

            if (ancestor.IsTreeRoot)
                break;
        }
    }
}
