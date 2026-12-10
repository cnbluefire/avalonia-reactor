namespace Reactor.Core;

/// <summary>
/// 把自身挂载节点滚动到可见位置的请求器（对应 Compose 的 <c>BringIntoViewRequester</c>）：
/// 经 <see cref="BringIntoViewModifierExtensions.BringIntoViewRequester"/> 挂到节点上，
/// 调用 <see cref="BringIntoView"/> 后沿祖先链逐个滚动容器做最小滚动直到矩形可见
///（矩形默认取宿主节点全域）。
/// </summary>
public sealed class BringIntoViewRequester : ModifierNode
{
    /// <summary>把宿主节点（或给定本地矩形）滚进所有祖先滚动容器的可见区（已可见时无操作）。</summary>
    /// <param name="rectInLocal">宿主本地坐标系的矩形；null 表示宿主全域。</param>
    /// <exception cref="InvalidOperationException">请求器尚未挂到任何节点时抛出。</exception>
    public void BringIntoView(Rect? rectInLocal = null)
    {
        var host = Host ?? throw new InvalidOperationException(
            "BringIntoViewRequester is not attached to a node.");
        ScrollBehavior.BringIntoViewNode(host, rectInLocal);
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
}
