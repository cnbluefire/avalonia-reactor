using System;
using Reactor.Declarative;

namespace Reactor.Core;

/// <summary>
/// 下拉菜单节点（对应 WinUI3 <c>MenuFlyout</c>）：子节点约定为
/// [锚点, 可选 PopupNode 菜单]；本体只占锚点尺寸，菜单浮层从锚点下方溢出展开
///（溢出子节点仍参与绘制与命中）；打开沿（关闭→打开）自动聚焦第一项。
/// 外点/Escape 关闭由 PopupNode 既有机制负责并经其 OnDismissRequest 上报。
/// </summary>
internal sealed class DropdownMenuNode : Node
{
    private bool _wasOpen;

    public DropdownMenuNode()
        : base(NodeKind.Custom)
    {
    }

    /// <summary>当前菜单浮层（若有）；无浮层子节点时为 null。</summary>
    internal PopupNode? MenuPopup =>
        Children.Count > 1 ? Children[1] as PopupNode : null;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count == 0)
        {
            var empty = constraints.Constrain(Size.Zero);
            return scope.Layout(empty.Width, empty.Height, _ => { });
        }

        var anchor = scope.Measure(Children[0], constraints);
        var size = constraints.Constrain(anchor.MeasuredSize);

        Placeable? popup = null;
        var menu = MenuPopup;
        if (menu is not null)
        {
            // 菜单落在锚点正下方（Top 模式，PopupNode 再翻面/钳进可用范围）。
            // 锚点显式指向锚头子节点：量测阶段父级尺寸未定，靠它取到刚量好的锚头矩形。
            menu.AnchorNodeOverride = Children[0];
            menu.PlacementMode = FlyoutPlacementMode.Top;
            menu.OffsetX = 0;
            menu.OffsetY = 0;
            popup = scope.Measure(
                menu,
                constraints with { MinWidth = 0, MinHeight = 0 });

            var open = menu.HasContent;
            if (open && !_wasOpen)
            {
                // 配对形态下内容在独立弹窗树，先登记回调待内容根首次量测后聚焦；
                // 独立内容根实例（单测/手动建树）当场聚焦。
                // （居中滚由内容根量测完成，焦点域在弹窗树内，不在此重复。）
                if (menu.Role == PopupRole.Host)
                    menu.OnFirstPopupMeasure = () => FocusFirstMenuItem(menu.ContentRoot!);
                else
                    FocusFirstMenuItem(menu);
            }

            _wasOpen = open;
        }
        else
        {
            _wasOpen = false;
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            s.Place(anchor, 0, 0);
            if (popup is not null)
                s.Place(popup, 0, 0);
        });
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
