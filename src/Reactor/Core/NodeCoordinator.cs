using System;

namespace Reactor.Core;

/// <summary>
/// 一个节点内部的一层坐标空间。对应 Compose 的 <c>NodeCoordinator</c>。
///
/// 每个 <see cref="LayoutModifierNode"/> 在测量时生成一个 coordinator：
/// <list type="bullet">
/// <item><see cref="Size"/> 是这一层的输出尺寸；</item>
/// <item><see cref="ContentSize"/> 是被包裹的内层尺寸；</item>
/// <item><see cref="ContentOffset"/> 是内层原点在这一层本地坐标里的偏移；</item>
/// <item><see cref="Inner"/> / <see cref="Outer"/> 把各层连成链。</item>
/// </list>
///
/// 命中测试和指针事件本地化沿链累计 <see cref="ContentOffset"/>，因此
/// <c>Padding(8).Clickable{}</c> 与 <c>Clickable{}.Padding(8)</c> 会得到不同的命中区。
/// 它不是渲染层：每个节点的 <c>CompositionVisual</c> 仍然是唯一的渲染对象。
/// </summary>
internal sealed class NodeCoordinator
{
    internal NodeCoordinator(Node owner, LayoutModifierNode modifier)
    {
        Owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Modifier = modifier ?? throw new ArgumentNullException(nameof(modifier));
    }

    public Node Owner { get; }

    public LayoutModifierNode Modifier { get; }

    /// <summary>这一层的输出尺寸，也就是外层看到的尺寸。</summary>
    public Size Size { get; internal set; }

    /// <summary>被这一层包裹的内层尺寸（量测期望值）。</summary>
    public Size ContentSize { get; internal set; }

    /// <summary>
    /// 排列后的内层尺寸：外层排列尺寸减去本层量测差量（输出−内层，钳非负）。
    /// 量测期差量即该层（如内边距）的固有增量，排列拉伸应全额传导给内层，
    /// 故命中/绘制空间在排列后必须用此值而非量测期望值。
    /// 例外：Size/MinSize/MaxSize/FillMaxSize/Offset 五层是尺寸约束层，其排列闭包都把
    /// 内容按父尺寸全额排列，量测差量只是外层约束钳制的产物（非本层固有增量）——
    /// 照公式扣减会让内层绘制/命中空间凭空缩一圈（选择头边框画不满、右侧段落溢出框外）。
    /// 这几层的内容空间恒等于传入的外层排列尺寸，差量按 0 处理。
    /// </summary>
    public Size ContentSizeArranged(Size outerArranged)
    {
        if (Modifier is SizeModifierNode or MinSizeModifierNode or MaxSizeModifierNode
            or FillMaxModifierNode or OffsetModifierNode)
            return outerArranged;

        return new Size(
            Math.Max(0, outerArranged.Width - (Size.Width - ContentSize.Width)),
            Math.Max(0, outerArranged.Height - (Size.Height - ContentSize.Height)));
    }

    /// <summary>
    /// 内层原点在这一层本地坐标里的偏移。只有摆放完成后才有效，
    /// 未摆放时返回 (0,0)。
    /// </summary>
    public Point ContentOffset => ContentOffsetProvider?.Invoke() ?? Point.Zero;

    /// <summary>外层 coordinator；最外层为 null。</summary>
    public NodeCoordinator? Outer { get; internal set; }

    /// <summary>内层 coordinator；最内层为 null，表示内层就是节点内容。</summary>
    public NodeCoordinator? Inner { get; internal set; }

    /// <summary>
    /// 这一层的原点在节点本地坐标里的位置。等于所有外层 <see cref="ContentOffset"/> 之和。
    /// </summary>
    public Point LocalOffsetInNode
    {
        get
        {
            var offset = Point.Zero;
            for (var outer = Outer; outer != null; outer = outer.Outer)
                offset = offset.Offset(outer.ContentOffset.X, outer.ContentOffset.Y);
            return offset;
        }
    }

    /// <summary>内层原点在节点本地坐标里的位置。</summary>
    public Point ContentOffsetInNode
    {
        get
        {
            var local = LocalOffsetInNode;
            var content = ContentOffset;
            return local.Offset(content.X, content.Y);
        }
    }

    /// <summary>把这一层本地坐标映射到节点本地坐标。</summary>
    public Point LocalToNode(Point local)
    {
        var origin = LocalOffsetInNode;
        return local.Offset(origin.X, origin.Y);
    }

    /// <summary>把节点本地坐标映射到这一层本地坐标。</summary>
    public Point NodeToLocal(Point nodeLocal)
    {
        var origin = LocalOffsetInNode;
        return nodeLocal.Offset(-origin.X, -origin.Y);
    }

    /// <summary>
    /// 内层偏移由测量/摆放阶段接上；用委托是因为输出 placeable 要等
    /// modifier 返回 MeasureResult 之后才能创建。
    /// </summary>
    internal Func<Point>? ContentOffsetProvider { get; set; }
}
