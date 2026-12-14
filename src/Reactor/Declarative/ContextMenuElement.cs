using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 右键菜单链接持有器：描述符每帧新建、菜单项元素随每帧内容同步重建，
/// 关闭动作经此找到长驻的 <see cref="ContextMenuModifierNode"/>（项点击时按最新引用关菜单）。
/// </summary>
internal sealed class ContextMenuLink
{
    /// <summary>开关脉冲：节点侧每次开/关后递增（经 Pulse 委托）；fluent 在渲染期读取它建立观察，
    /// 使节点直接开关也能排程重组（协调器据此走 OpenManagedByNode 分支同步内容）。
    /// 值本身不用于判定开合——开合真值住配对锚点节点。</summary>
    public Animatable<float, AnimationVector1D> Pulse { get; } = new(0f, TwoWayConverters.Float);

    public ContextMenuModifierNode? Node { get; set; }

    public void Close() => Node?.Close();

    internal void Bump() => Pulse.SnapTo(Pulse.PeekValue() + 1f);
}

/// <summary>
/// 右键菜单附加描述符（对应 WinUI 的 <c>ContextFlyout</c> 属性 / Compose 的 contextMenuDetector 修饰器）：
/// 挂到任意元素上即把该元素定为右键菜单宿主——次键松开在点击点弹出配对浮层（须同链另挂
/// <see cref="PopupAnchorElement"/> 提供内容与定位，fluent 的 <c>ContextMenu</c> 扩展已配对好）。
/// 开关状态住配对锚点（<see cref="PopupAnchorElement.OpenManagedByNode"/>），本描述符只同步 Enabled 与链接。
/// </summary>
public sealed class ContextMenuElement : ModifierNodeElement<ContextMenuModifierNode>
{
    /// <summary>是否启用（禁用时右键不唤起）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>链接持有器（菜单项点击关闭经此找到本节点；不入相等判定，同 PopupAnchor 的 Content 口径）。
    /// 由 fluent 的 <c>ContextMenu</c> 扩展在内部装配，用户不直构。</summary>
    internal ContextMenuLink Link { get; init; } = new();

    protected override ContextMenuModifierNode Create()
    {
        var node = new ContextMenuModifierNode();
        Update(node);
        return node;
    }

    protected override void Update(ContextMenuModifierNode node)
    {
        node.Enabled = Enabled;
        node.Pulse = Link.Bump;
        Link.Node = node;
    }

    // 恒不等：强制每趟 Update 把最新 Link（fluent 每帧新建）装回长驻节点，菜单项关闭始终指向当前链接。
    public override bool Equals(object? obj) => false;

    public override int GetHashCode() => 0;
}
