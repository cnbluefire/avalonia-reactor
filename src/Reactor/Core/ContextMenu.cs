namespace Reactor.Core;

/// <summary>
/// 右键菜单附加修饰节点（WinUI <c>ContextFlyout</c> 对等形态）：挂到宿主元素本身，
/// 次键松开时在点击点打开配对 <see cref="PopupAnchorModifierNode"/>、次键再按下关闭。
/// 开关状态住配对锚点（声明层描述符以 OpenManagedByNode 声明不夺取其 IsOpen/落点），本节点只持 Enabled。
/// 对照 Compose：其 ContextMenuArea 以 Box 包内容 + pointerInput 检测次键——此处检测直接长在宿主节点修饰链上，无包装层。
/// </summary>
public sealed class ContextMenuModifierNode : PointerInputModifierNode
{
    /// <summary>是否启用（声明层每帧同步；禁用时右键不唤起，且不影响宿主自身指针处理）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>开关脉冲（声明层装配：每次开/关后递增并触发重组，使协调器把内容同步进内容根）。</summary>
    public Action? Pulse { get; set; }

    /// <summary>关闭配对菜单（菜单项点击后经链接调用）。</summary>
    public void Close()
    {
        if (Host?.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor && anchor.IsOpen)
        {
            anchor.IsOpen = false;
            Pulse?.Invoke();
        }
    }

    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
            return;

        var anchor = Host?.Modifiers.Find<PopupAnchorModifierNode>();
        if (anchor is null)
            return;

        var change = pointerEvent.Changes[0];
        if (pointerEvent.Type == PointerEventType.Press &&
            pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            // 菜单开着时次键再按下即关（与旧槽位处理器同一切换语义）。
            if (anchor.IsOpen)
            {
                anchor.IsOpen = false;
                Pulse?.Invoke();
            }

            return;
        }

        if (pointerEvent.Type == PointerEventType.Release &&
            pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            var point = change.Position;
            if (point.X < 0 || point.Y < 0 || point.X >= size.Width || point.Y >= size.Height)
                return;

            anchor.State.AnchorPointLocal = point;
            if (!anchor.IsOpen)
            {
                anchor.IsOpen = true;
                Pulse?.Invoke();
            }
        }
    }
}
