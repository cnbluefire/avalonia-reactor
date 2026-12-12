using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 浮层开焦桥接节点（内部）：附加在锚元素上、排在 <see cref="PopupAnchorElement"/> 之前，
/// 每次链更新时把“开浮层后落焦”回调登记进共享状态的 OnFirstPopupMeasure
/// （内容根首次量测后消费一次；未消费的登记在下次量测仍生效，关闭期间不误触）。
/// </summary>
internal sealed class PopupFocusBridgeNode : ModifierNode
{
    /// <summary>落焦动作：参数为内容根，返回是否成功落焦（描述符更新时写入）。</summary>
    internal Func<Node, bool>? FocusAction { get; set; }

    protected override void OnAttach() => Register();

    /// <summary>在同宿主链上找到锚修饰器并登记回调（链重建期旧链可见，见本文件类注释的时序约定）。</summary>
    internal void Register()
    {
        var anchor = Host?.Modifiers.Find<PopupAnchorModifierNode>();
        if (anchor is not null && FocusAction is { } focus)
            anchor.State.OnFirstPopupMeasure = () => focus(anchor.ContentRoot);
    }
}

/// <summary>
/// 浮层开焦桥接描述符（内部，仅协调器合成与 Demo 示例使用）：
/// 恒不等以保证每次链重建都走 Update 登记回调（登记随每次渲染刷新，消费后自动失效不残留）。
/// </summary>
internal sealed class PopupFocusBridgeElement : ModifierNodeElement<PopupFocusBridgeNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    private readonly Func<Node, bool> _focus;

    internal PopupFocusBridgeElement(Func<Node, bool> focus) => _focus = focus;

    protected override PopupFocusBridgeNode Create() => new() { FocusAction = _focus };

    protected override void Update(PopupFocusBridgeNode node)
    {
        node.FocusAction = _focus;
        node.Register();
    }

    public override bool Equals(object? obj) => false;

    public override int GetHashCode() => 0;
}
