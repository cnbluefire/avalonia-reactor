using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>浮层内容在宿主内的摆放角（对应 Compose Popup 的对齐方式）：内容对应角落在宿主对应角 + 偏移处，再钳进宿主范围。</summary>
public enum PopupPlacement
{
    /// <summary>左上角。</summary>
    TopLeft,

    /// <summary>右上角。</summary>
    TopRight,

    /// <summary>左下角。</summary>
    BottomLeft,

    /// <summary>右下角。</summary>
    BottomRight,

    /// <summary>宿主中心。</summary>
    Center,
}

/// <summary>
/// 浮层呈现接缝：把 <see cref="PopupNode"/> 的内容放到独立顶层呈现（桌面平台为单独弹窗窗，
/// 单窗口平台回退为窗口内叠层），由渲染层实现，Core 只通过此接口同步开闭。
/// 未接入呈现器时浮层按旧形态在宿主内占满测量（见 <see cref="PopupNode"/> 类说明）。
/// </summary>
internal interface IPopupPresenter
{
    /// <summary>同步浮层到呈现层：有内容时确保显示并刷新锚点位置，无内容时隐藏。</summary>
    void SyncPopup(PopupNode popup);

    /// <summary>浮层节点离开树时调用：隐藏并释放对应呈现对象。</summary>
    void ClosePopup(PopupNode popup);
}

/// <summary>
/// 窗口内浮层节点（对应 Compose 的 <c>Popup</c> 在本框架的适配形态）：占满宿主范围测量、
/// 内容按 <see cref="Placement"/> 与偏移摆放并钳进宿主，自身不向父布局贡献流尺寸（须置于
/// Box 一类叠层宿主的末子节点以获得最高绘制/命中层级；置于普通 Column/Row 会以宿主大小占位）。
/// 无子内容时尺寸为 0、不拦截任何输入（关闭态）。
///
/// 打开期间模态：本节点占满宿主且不与兄弟共享命中，下层内容收不到指针（与 Compose 桌面端
/// Popup 独立顶层层的效果一致）；外点关闭在 Initial 趟拦截并消费（下层不会同时响应这次点击）。
/// 焦点在浮层内容内时 Escape 关闭。浮层须位于未裁剪的祖先之下——被 Clip 祖先包住时内容会被裁（同 Compose 语义）。
/// 接入呈现器（<see cref="IPopupPresenter"/>，渲染层默认接入）后本节点在宿主树只占零尺寸、不再量测摆放内容，
/// 内容改由独立弹窗树承载（桌面为单独弹窗窗、单窗口平台为窗口内叠层），摆放角与偏移由呈现层定位参数等价实现；
/// 未接入呈现器时按上述旧形态在宿主内工作。
/// <see cref="FocusTrapping"/> 开启时（对话框语义）：打开沿记住此前焦点并聚焦首个可聚焦后代，
/// Tab/Shift+Tab 只在浮层内循环，关闭沿恢复此前焦点。
/// </summary>
internal sealed class PopupNode : Node
{
    private Rect _contentBounds;
    private bool _trapCaptured;
    private Focusable? _previousFocus;

    public PopupNode() : base(NodeKind.Custom)
    {
        var watcher = new PopupPointerInputNode(this);
        Modifiers.AddPinned(watcher);
        Modifiers.AddPinned(new PopupKeyInputNode(this));
    }

    /// <summary>内容摆放角（默认左上）。</summary>
    public PopupPlacement Placement { get; set; } = PopupPlacement.TopLeft;

    /// <summary>摆放偏移（像素，在对应角基础上附加）。</summary>
    public double OffsetX { get; set; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; set; }

    /// <summary>点击内容外是否请求关闭（默认是）；为 false 时外点只被拦截、不关闭。</summary>
    public bool DismissOnOutsideClick { get; set; } = true;

    /// <summary>请求关闭回调（外点/Escape 时调用，通常由声明层翻转打开状态）。</summary>
    public Action? OnDismissRequest { get; set; }

    /// <summary>
    /// 焦点陷阱（对话框语义；默认关，菜单等场景保持原行为）：
    /// 打开时聚焦首个可聚焦后代并记住原焦点，Tab 只在浮层内循环，关闭时恢复原焦点。
    /// </summary>
    public bool FocusTrapping { get; set; }

    /// <summary>
    /// 默认按钮（对话框语义；可空）：陷阱开启且焦点位于浮层内时，Enter 优先触发本按钮
    ///（未设或已禁用时放行焦点按钮的既有激活）。打开沿优先聚焦本按钮。
    /// 声明层经 PopupElement.DefaultButton 元素引用传入，协调更新时同步。
    /// </summary>
    internal ButtonDrawModifierNode? DefaultButton { get; set; }

    /// <summary>
    /// 呈现器（渲染层接入后非空）：非空时本节点在宿主树中只占零尺寸，内容改由独立弹窗树承载；
    /// 为空时按旧形态在宿主内占满测量（无渲染层或单元测试场景）。
    /// </summary>
    internal IPopupPresenter? Presenter { get; set; }

    /// <summary>本节点当前是否为弹窗树的根（渲染层打开弹窗时置位，关闭时清除）。</summary>
    internal bool IsPopupRoot { get; set; }

    /// <summary>
    /// 弹窗树首次量测完成后的回调（下拉菜单打开沿聚焦首项用，量测时焦点域尚未重建、须延后）；
    /// 内容在弹窗树中量测后触发一次并清除。
    /// </summary>
    internal Action? OnFirstPopupMeasure { get; set; }

    /// <summary>
    /// 锚点在宿主根坐标下的矩形：父节点即锚点宿主（下拉菜单下父为锚点节点、独立浮层下父为用户摆放的容器，
    /// 两者内部坐标原点正是旧形态的摆放原点）；无父时以自身为准。
    /// </summary>
    internal Rect AnchorBounds => (Parent ?? this).Bounds;

    /// <summary>当前是否有内容（打开态）。</summary>
    internal bool HasContent => Children.Count > 0;

    /// <summary>内容在本地坐标的范围（测量时算出，供外点判定）。</summary>
    internal Rect ContentBounds => _contentBounds;

    internal void RequestDismiss() => OnDismissRequest?.Invoke();

    /// <summary>Tab 循环：把焦点移到浮层内下一个（Shift 时上一个）可聚焦目标并环绕。</summary>
    internal void TrapTab(bool backwards)
    {
        var targets = CollectFocusables(this);
        if (targets.Count == 0)
            return;

        var index = -1;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsFocused)
            {
                index = i;
                break;
            }
        }

        int next;
        if (index < 0)
            next = backwards ? targets.Count - 1 : 0;
        else if (backwards)
            next = (index - 1 + targets.Count) % targets.Count;
        else
            next = (index + 1) % targets.Count;

        // 用当前焦点目标的 Owner 发起（其 RequestFocus 会先重建目标表，新目标也找得到）。
        var current = index >= 0 ? targets[index] : _previousFocus;
        if (current?.Owner is { } owner)
            owner.RequestFocus(targets[next]);
        else
            targets[next].RequestFocus();
    }

    /// <summary>量测入口的开闭沿处理：陷阱开启时负责焦点进出。</summary>
    void UpdateFocusTrapEdges()
    {
        if (!FocusTrapping)
            return;

        if (HasContent)
        {
            if (!_trapCaptured)
            {
                _previousFocus = FindFocusedFocusable();
                _trapCaptured = true;
            }

            // 动态加入的目标可能尚未登记到 FocusOwner（Owner 为空时请求无声失败），
            // 故在焦点进入浮层前每次量测都重试一次；有默认按钮时优先聚焦它。
            var targets = CollectFocusables(this);
            if (targets.Count > 0 && !targets.Any(t => t.IsFocused))
            {
                var preferred = DefaultButton is { Enabled: true } db && targets.Contains(db.Focusable)
                    ? db.Focusable
                    : targets[0];
                if (_previousFocus?.Owner is { } owner)
                    owner.RequestFocus(preferred);
                else
                    preferred.RequestFocus();
            }
        }
        else if (_trapCaptured)
        {
            _previousFocus?.RequestFocus();
            _previousFocus = null;
            _trapCaptured = false;
        }
    }

    /// <summary>从本节点向上找根，再在整棵树里找当前持有焦点的目标。</summary>
    Focusable? FindFocusedFocusable()
    {
        Node root = this;
        while (root.Parent is { } parent)
            root = parent;

        return FindFocusedFocusable(root);
    }

    static Focusable? FindFocusedFocusable(Node node)
    {
        if (node.Modifiers.Find<Focusable>() is { IsFocused: true } focused)
            return focused;

        foreach (var child in node.Children)
        {
            if (FindFocusedFocusable(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// 收集子树可聚焦目标：文档序（深度优先）后按 TabIndex 稳定排序（同 FocusOwner.Next 顺序）；
    /// 只看 <see cref="Focusable.CanFocus"/>，FocusProperties 的 canFocus 覆盖不单独处理。
    /// </summary>
    internal static List<Focusable> CollectFocusables(Node subtree)
    {
        var result = new List<Focusable>();
        CollectFocusables(subtree, result);
        return result
            .OrderBy(target => target.TabIndex)
            .ToList();
    }

    static void CollectFocusables(Node node, List<Focusable> result)
    {
        if (node.Modifiers.Find<Focusable>() is { CanFocus: true } focusable)
            result.Add(focusable);

        foreach (var child in node.Children)
            CollectFocusables(child, result);
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        UpdateFocusTrapEdges();

        if (Children.Count == 0)
        {
            var closed = constraints.Constrain(Size.Zero);
            return scope.Layout(closed.Width, closed.Height, _ => { });
        }

        if (Children.Count != 1)
        {
            throw new InvalidOperationException(
                $"PopupNode 需要至多一个子节点（当前 {Children.Count} 个）。");
        }

        if (IsPopupRoot)
        {
            // 弹窗树模式：尺寸取内容尺寸、内容置于原点（弹窗在屏幕上的位置由呈现层定位）。
            var popupPlaceable = scope.Measure(
                Children[0],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            var popupSize = constraints.Constrain(popupPlaceable.MeasuredSize);
            _contentBounds = new Rect(0, 0, popupSize.Width, popupSize.Height);
            var firstMeasure = OnFirstPopupMeasure;
            OnFirstPopupMeasure = null;
            var popupResult = scope.Layout(popupSize.Width, popupSize.Height, s => s.Place(popupPlaceable, 0, 0));
            firstMeasure?.Invoke();
            return popupResult;
        }

        if (Presenter is not null)
        {
            // 宿主树模式：仅占位零尺寸；内容不参与宿主测量/摆放/命中（由弹窗树承载）。
            var occupied = constraints.Constrain(Size.Zero);
            return scope.Layout(occupied.Width, occupied.Height, _ => { });
        }

        var placeable = scope.Measure(
            Children[0],
            Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
        var contentW = placeable.MeasuredSize.Width;
        var contentH = placeable.MeasuredSize.Height;

        var hasBoundedWidth = !double.IsInfinity(constraints.MaxWidth);
        var hasBoundedHeight = !double.IsInfinity(constraints.MaxHeight);
        var hostW = hasBoundedWidth ? constraints.MaxWidth : contentW;
        var hostH = hasBoundedHeight ? constraints.MaxHeight : contentH;

        var x = Placement switch
        {
            PopupPlacement.TopRight or PopupPlacement.BottomRight => hostW - contentW + OffsetX,
            PopupPlacement.Center => (hostW - contentW) / 2 + OffsetX,
            _ => OffsetX,
        };
        var y = Placement switch
        {
            PopupPlacement.BottomLeft or PopupPlacement.BottomRight => hostH - contentH + OffsetY,
            PopupPlacement.Center => (hostH - contentH) / 2 + OffsetY,
            _ => OffsetY,
        };

        // 钳进宿主（宿主无界时没有可钳范围，按偏移原样落位）。
        if (hasBoundedWidth)
            x = Math.Clamp(x, 0, Math.Max(0, hostW - contentW));
        if (hasBoundedHeight)
            y = Math.Clamp(y, 0, Math.Max(0, hostH - contentH));

        _contentBounds = new Rect(x, y, contentW, contentH);

        var size = constraints.Constrain(new Size(hostW, hostH));
        return scope.Layout(size.Width, size.Height, s => s.Place(placeable, x, y));
    }

    /// <summary>外点监听：Initial 趟观察按下事件，落在内容外且允许关闭时请求关闭并消费事件。</summary>
    private sealed class PopupPointerInputNode(PopupNode popup) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Initial || pointerEvent.Type != PointerEventType.Press)
                return;

            if (!popup.HasContent || !popup.DismissOnOutsideClick)
                return;

            var change = pointerEvent.Changes.Count > 0 ? pointerEvent.Changes[0] : null;
            if (change is null)
                return;

            if (!popup.ContentBounds.Contains(change.Position))
            {
                popup.RequestDismiss();
                change.Consume();
            }
        }
    }

    /// <summary>
    /// Escape 关闭、焦点陷阱与默认按钮拦截。
    /// 默认按钮 Enter 在 Initial 趟拦截（祖先先行，须先于焦点按钮的 Main 趟激活）；
    /// Escape 与 Tab 循环仍在 Main 趟处理（焦点位于浮层内时途经本节点）。
    /// </summary>
    private sealed class PopupKeyInputNode(PopupNode popup) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (keyEvent.Type != KeyEventType.KeyDown || !popup.HasContent)
                return false;

            if (pass == KeyEventPass.Initial)
            {
                // 默认按钮：陷阱开启时 Enter 优先触发默认按钮（须在焦点按钮 Main 趟激活前拦截）。
                if (popup.FocusTrapping &&
                    keyEvent.Key == Key.Enter &&
                    popup.DefaultButton is { Enabled: true } defaultButton)
                {
                    defaultButton.Activate();
                    return true;
                }

                return false;
            }

            if (pass != KeyEventPass.Main)
                return false;

            if (keyEvent.Key == Key.Escape)
            {
                popup.RequestDismiss();
                return true;
            }

            if (popup.FocusTrapping && keyEvent.Key == Key.Tab)
            {
                popup.TrapTab(keyEvent.IsShiftPressed);
                return true;
            }

            return false;
        }
    }
}
