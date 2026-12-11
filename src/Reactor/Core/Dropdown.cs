using System;
using Reactor.Declarative;

namespace Reactor.Core;

/// <summary>
/// 下拉菜单节点（对应 WinUI3 <c>MenuFlyout</c>）：唯一子节点为锚点，浮层定义挂在锚点节点的
/// <see cref="PopupAnchorModifierNode"/> 上；本体只占锚点尺寸；打开沿（关闭→打开）自动聚焦第一项
///（内容在独立弹窗树，登记到内容根首次量测后执行）。
/// 外点/Escape 关闭由内容根既有机制负责并经其 OnDismissRequest 上报。
/// </summary>
internal sealed class DropdownMenuNode : Node
{
    private bool _wasOpen;

    public DropdownMenuNode()
        : base(NodeKind.Custom)
    {
    }

    /// <summary>当前浮层锚修饰符（锚点节点上有才有）；无则 null。</summary>
    internal PopupAnchorModifierNode? MenuAnchor =>
        Children.Count > 0 ? Children[0].Modifiers.Find<PopupAnchorModifierNode>() : null;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count == 0)
        {
            var empty = constraints.Constrain(Size.Zero);
            return scope.Layout(empty.Width, empty.Height, _ => { });
        }

        var anchor = scope.Measure(Children[0], constraints);
        var size = constraints.Constrain(anchor.MeasuredSize);

        var menu = MenuAnchor;
        if (menu is not null)
        {
            // 菜单落在锚点正下方（Top 模式由定义方写入共享状态，翻面/钳位归呈现器边界）。
            menu.State.PlacementMode = FlyoutPlacementMode.Top;
            menu.State.OffsetX = 0;
            menu.State.OffsetY = 0;

            var open = menu.HasContent;
            if (open && !_wasOpen)
            {
                // 内容在独立弹窗树：登记回调待内容根首次量测（焦点域重建）后聚焦首项。
                // （居中滚由内容根量测完成，不在此重复。）
                menu.State.OnFirstPopupMeasure = () => FocusFirstMenuItem(menu.ContentRoot);
            }

            _wasOpen = open;
        }
        else
        {
            _wasOpen = false;
        }

        return scope.Layout(size.Width, size.Height, s => s.Arrange(anchor, 0, 0, new Size(s.ParentWidth, s.ParentHeight)));
    }

    static bool FocusFirstMenuItem(Node subtree)
    {
        foreach (var child in subtree.Children)
        {
            if (child.Modifiers.Find<KeyActivateModifierNode>()?.Holder is DropdownMenuItemComponent or ComboBoxItemComponent)
            {
                child.Modifiers.Find<Focusable>()!.RequestFocus();
                return true;
            }

            if (FocusFirstMenuItem(child))
                return true;
        }

        return false;
    }
}
