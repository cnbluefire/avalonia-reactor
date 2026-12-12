namespace Reactor.Core;

/// <summary>
/// 把自身挂载节点滚动到可见位置的请求器（对应 Compose 的 <c>BringIntoViewRequester</c>）：
/// 经 <see cref="BringIntoViewModifierExtensions.BringIntoViewRequester"/> 挂到节点上，
/// 调用 <see cref="BringIntoView"/> 后沿祖先链逐个滚动容器做最小滚动直到矩形可见
///（矩形默认取宿主节点全域）。
/// </summary>
public sealed class BringIntoViewRequester : ModifierNode
{
    /// <summary>把宿主节点（或给定本地矩形）按最小滚动放进所有祖先滚动容器的可见区（已可见时无操作）。</summary>
    /// <param name="rectInLocal">宿主本地坐标系的矩形；null 表示宿主全域。</param>
    /// <exception cref="InvalidOperationException">请求器尚未挂到任何节点时抛出。</exception>
    public void BringIntoView(Rect? rectInLocal = null) =>
        BringIntoView(ScrollAlignment.Minimal, rectInLocal);

    /// <summary>
    /// 把宿主节点（或给定本地矩形）按指定对齐放进所有祖先滚动容器的可见区：
    /// 竖直容器取 <paramref name="alignment"/> 的纵向语义、横向容器取横向语义（同一枚举值双轴同义）；
    /// Minimal 时已可见不动。宿主尚未物化（虚拟列表未生成节点）时无法调用——未物化项用
    /// LazyListState.BringItemIntoView 按索引定位。
    /// </summary>
    /// <param name="alignment">沿各祖先容器滚动轴的对齐方式。</param>
    /// <param name="rectInLocal">宿主本地坐标系的矩形；null 表示宿主全域。</param>
    /// <exception cref="InvalidOperationException">请求器尚未挂到任何节点时抛出。</exception>
    public void BringIntoView(ScrollAlignment alignment, Rect? rectInLocal = null)
    {
        var host = Host ?? throw new InvalidOperationException(
            "BringIntoViewRequester is not attached to a node.");
        ScrollBehavior.BringIntoViewNode(host, rectInLocal, alignment, alignment);
    }
}

/// <summary><see cref="BringIntoViewRequester"/> 的声明描述符：同实例跨渲染相等，节点复用同一请求器。</summary>
internal sealed class BringIntoViewRequesterElement(BringIntoViewRequester requester) : ModifierNodeElement<BringIntoViewRequester>
{
    /// <summary>绑定的请求器实例（同一实例跨渲染复用节点）。</summary>
    internal BringIntoViewRequester Requester { get; } = requester ?? throw new ArgumentNullException(nameof(requester));

    protected override BringIntoViewRequester Create() => Requester;

    protected override void Update(BringIntoViewRequester node)
    {
        // 同一请求器实例：无可更新状态（请求器本身无配置面）。
    }

    public override bool Equals(object? obj) =>
        obj is BringIntoViewRequesterElement other && ReferenceEquals(other.Requester, Requester);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Requester);
}

/// <summary>把 <see cref="BringIntoViewRequester"/> 挂到节点上的修饰器扩展（对应 Compose 的 Modifier.bringIntoViewRequester）。</summary>
public static class BringIntoViewModifierExtensions
{
    /// <summary>挂载请求器；请求器须跨渲染复用同一实例（每次渲染新建会随之重建节点、旧引用失效）。</summary>
    public static Modifier BringIntoViewRequester(this Modifier modifier, Reactor.Core.BringIntoViewRequester requester) =>
        modifier.Then(new BringIntoViewRequesterElement(requester));

    /// <summary>
    /// 把“挂载即按对齐定位到指定项”挂到虚拟列表节点上（列表级通用定位，虚拟化友好）：
    /// 节点首次测量时登记一次对齐定位请求（见 BringItemIntoViewModifierNode），
    /// 同一配置不重复触发；配置变化（索引/对齐不同）时重新登记。
    /// </summary>
    public static Modifier BringItemIntoView(
        this Modifier modifier, int index, ScrollAlignment alignment) =>
        modifier.Then(new BringItemIntoViewElement(index, alignment));
}

/// <summary>
/// 列表级“挂载定位”修饰器节点：挂在虚拟列表节点（LazyList/LazyGrid/错落网格/分页）上，
/// 携带（目标索引，对齐方式）；节点首次测量时消费一次并登记对齐定位请求。
/// 每次打开重建内容（如弹窗）即天然形成“打开沿”边沿；节点存活期配置不变则不重触发
///（用户手动滚动后不会被吸回去）。配置经描述符 Update 变更时解禁。
/// </summary>
public sealed class BringItemIntoViewModifierNode : ModifierNode
{
    /// <summary>目标项索引；未配置（新建未更新）时为 null，不触发。</summary>
    internal int? Index { get; private set; }

    /// <summary>目标对齐方式。</summary>
    internal ScrollAlignment Alignment { get; private set; }

    /// <summary>本次配置是否已消费（登记过定位请求）。</summary>
    internal bool Consumed { get; set; }

    /// <summary>写入配置；与现值不同时解禁（下一次量测重新登记）。</summary>
    internal void Configure(int index, ScrollAlignment alignment)
    {
        if (Index == index && Alignment == alignment)
            return;

        Index = index;
        Alignment = alignment;
        Consumed = false;
    }
}

/// <summary>列表级挂载定位修饰器的测量侧消费：虚拟列表节点在每次测量开头调用一次，
/// 未消费的配置登记一次对应状态的对齐定位请求并标记消费（同配置不重触发）。</summary>
internal static class BringItemIntoViewConsumption
{
    internal static void TryConsume(Node host, LazyListState state)
    {
        if (host.Modifiers.Find<BringItemIntoViewModifierNode>() is { Consumed: false, Index: { } index } node)
        {
            node.Consumed = true;
            state.BringItemIntoView(index, node.Alignment);
        }
    }
}

/// <summary>BringItemIntoViewModifierNode 的声明描述符：相等比对（索引，对齐）。</summary>
internal sealed class BringItemIntoViewElement(int index, ScrollAlignment alignment)
    : ModifierNodeElement<BringItemIntoViewModifierNode>
{
    /// <summary>目标项索引。</summary>
    internal int Index { get; } = index;

    /// <summary>目标对齐方式。</summary>
    internal ScrollAlignment Alignment { get; } = alignment;

    protected override BringItemIntoViewModifierNode Create()
    {
        var node = new BringItemIntoViewModifierNode();
        node.Configure(Index, Alignment);
        return node;
    }

    protected override void Update(BringItemIntoViewModifierNode node) =>
        node.Configure(Index, Alignment);

    public override bool Equals(object? obj) =>
        obj is BringItemIntoViewElement other &&
        other.Index == Index && other.Alignment == Alignment;

    public override int GetHashCode() => System.HashCode.Combine(Index, Alignment);
}
