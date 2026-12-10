using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>进度指示器参数（对应 Compose Material3 <c>LinearProgressIndicator</c>/<c>CircularProgressIndicator</c>）：Progress 为 0..1 确定型分数，null 为不确定型动画。</summary>
public sealed record ProgressProps(ProgressKind Kind, float? Progress);

/// <summary>
/// 进度指示器组件（线性/圆形共用，Kind 区分）：组装与更新走自组装面（见 <see cref="IAssembledControl"/>），
/// 组装根下的指示器/前景弧是自持子层（不归元素树协调）。动画状态住组装节点侧的 <see cref="ProgressState"/>。
/// </summary>
public sealed class ProgressComponent : Component<ProgressProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.Progress, Array.Empty<Element>(), ownsChildNodes: true);

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        ProgressControl.Create(Props.Kind, Props.Progress);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        ProgressControl.Update(node, Props.Progress);
}
