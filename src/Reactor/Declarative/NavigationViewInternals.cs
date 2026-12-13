using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>宽度观察节点（内部）：量测期把可用宽回报给回调（回写快照状态，触发帧观察重渲染）；
/// 量测透传不改变布局。与 ComboBoxPanelWidthPinNode 同源机制，供 NavigationView 的 Auto 模式阈值判定。</summary>
internal sealed class WidthObserverNode : LayoutModifierNode
{
    internal Action<double>? Callback { get; set; }

    public override MeasureResult Measure(MeasureScope scope, Measurable content, Constraints constraints)
    {
        if (double.IsFinite(constraints.MaxWidth) && constraints.MaxWidth > 0)
            Callback?.Invoke(constraints.MaxWidth);

        var placeable = content.Measure(constraints);
        return scope.Layout(placeable.Width, placeable.Height, s =>
            s.Arrange(placeable, 0, 0, placeable.MeasuredSize));
    }
}

/// <summary>宽度观察描述符（内部，仅供 NavigationView 槽位使用）。</summary>
internal sealed class WidthObserverElement : ModifierNodeElement<WidthObserverNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    internal WidthObserverElement(Action<double> callback) => Callback = callback;

    internal Action<double> Callback { get; }

    protected override WidthObserverNode Create() => new() { Callback = Callback };

    protected override void Update(WidthObserverNode node) => node.Callback = Callback;

    public override bool Equals(object? obj) =>
        obj is WidthObserverElement other && ReferenceEquals(other.Callback, Callback);

    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Callback);
}
