using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 自组装控件的组装面（内部）：控件组件自己声明如何把自身组装成节点子树、如何把新参数写回既有子树，
/// <see cref="NodeFactory"/> 只认这一面、对具体控件类型零知识（无专属分支的通用通道）。
/// 状态仍住组装节点侧的纯状态对象（与组装工厂一致），组件实例本身不持控件状态。
/// </summary>
internal interface IAssembledControl
{
    /// <summary>组装根节点（子元素经 createChild 翻译）。</summary>
    ContainerNode CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock);

    /// <summary>把组件当前参数写回既有组装子树（参数已由元素层写入组件 Props）。</summary>
    void UpdateNode(ContainerNode node);
}

/// <summary>
/// 自组装标记元素：自组装控件组件 Render 的产物。工厂据 <see cref="Owner"/> 通用组装，
/// <see cref="Children"/> 照常由协调器管理（与普通容器无异），本元素不携带控件专属分发逻辑。
/// </summary>
internal sealed record AssembledControlElement : Element
{
    internal AssembledControlElement(
        IAssembledControl owner,
        NodeKind nodeKind,
        IReadOnlyList<Element> children,
        bool ownsChildNodes = false)
    {
        Owner = owner;
        NodeKind = nodeKind;
        Children = children;
        OwnsChildNodes = ownsChildNodes;
    }

    public override ElementKind Kind => ElementKind.Assembled;

    internal IAssembledControl Owner { get; }

    /// <summary>组装根节点的种类（复用判定用，与工厂的类型表无关）。</summary>
    internal NodeKind NodeKind { get; }

    internal IReadOnlyList<Element> Children { get; }

    /// <summary>
    /// 组装根下有自持子层（内部节点由组装方维护、不归元素树协调）时为 true：
    /// 协调器跳过该节点的子层协调，避免把内部节点当过期子节点删掉。
    /// </summary>
    internal bool OwnsChildNodes { get; }
}
