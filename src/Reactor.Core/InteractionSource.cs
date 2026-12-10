using System;

namespace Reactor.Core;

/// <summary>
/// 交互快照状态（对应 Compose 的 <c>MutableInteractionSource</c> + <c>collectIsPressedAsState</c> 一族）：
/// 功能节点（<see cref="Clickable"/>、焦点变化）写入三态，视觉节点在绘制期读取——读即建立快照观察，
/// 状态变化自动让宿主节点重绘，无需观察者节点或手动失效。控件工厂创建后同时递给功能节点与视觉解析器；
/// 用户自研控件同理：一个 source 绑到现成 Clickable 上，自己的绘制委托读它即可。
/// </summary>
public sealed class InteractionSource
{
    private readonly SnapshotState<bool> _hovered = new(false);
    private readonly SnapshotState<bool> _pressed = new(false);
    private readonly SnapshotState<bool> _focused = new(false);

    /// <summary>指针悬停中（在跟踪上下文中读取会建立观察关系）。</summary>
    public bool IsHovered => _hovered.Value;

    /// <summary>指针按下中（在跟踪上下文中读取会建立观察关系）。</summary>
    public bool IsPressed => _pressed.Value;

    /// <summary>获得焦点中（在跟踪上下文中读取会建立观察关系）。</summary>
    public bool IsFocused => _focused.Value;

    internal void SetHovered(bool value) => _hovered.Value = value;

    internal void SetPressed(bool value) => _pressed.Value = value;

    internal void SetFocused(bool value) => _focused.Value = value;

    /// <summary>组装视觉状态参数（绘制期调用；源为空时三态皆假）。</summary>
    internal VisualState CaptureState(UiTheme theme, bool enabled) =>
        new(IsHovered, IsPressed, IsFocused, enabled, theme);
}

/// <summary>
/// 视觉解析入参：主题 + 交互快照 + 启用态。由组装层（工厂）的解析委托消费，
/// 把“控件的颜色规则”留在组装层，视觉节点保持通用（只负责拿解析结果画）。
/// 启用态由视觉节点自身的 `Enabled` 属性提供（非交互状态本身）。
/// </summary>
public readonly record struct VisualState(bool Hovered, bool Pressed, bool Focused, bool Enabled, UiTheme Theme);
