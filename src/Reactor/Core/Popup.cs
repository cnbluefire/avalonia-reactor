using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 浮层放置模式（对应 WinUI 的 <c>FlyoutPlacementMode</c>）：主轴决定浮层在目标的哪一侧，
/// 次轴对齐按变体；主侧放不下且对侧放得下时翻面，最后钳进宿主范围。
/// </summary>
public enum FlyoutPlacementMode
{
    /// <summary>目标下方，左边缘与目标左边缘对齐（WinUI Top）。</summary>
    Top,

    /// <summary>目标上方，左边缘与目标左边缘对齐（WinUI Bottom）。</summary>
    Bottom,

    /// <summary>目标右侧，上边缘与目标上边缘对齐（WinUI Left）。</summary>
    Left,

    /// <summary>目标左侧，上边缘与目标上边缘对齐（WinUI Right）。</summary>
    Right,

    /// <summary>目标下方，右边缘与目标右边缘对齐。</summary>
    TopEdgeAlignedRight,

    /// <summary>目标上方，右边缘与目标右边缘对齐。</summary>
    BottomEdgeAlignedRight,

    /// <summary>目标右侧，下边缘与目标下边缘对齐。</summary>
    LeftEdgeAlignedBottom,

    /// <summary>目标左侧，下边缘与目标下边缘对齐。</summary>
    RightEdgeAlignedBottom,

    /// <summary>宿主中心（对话框）。</summary>
    Center,
}

/// <summary>
/// 浮层呈现接缝：把浮层内容根放到独立顶层呈现（桌面平台为单独弹窗窗，
/// 单窗口平台回退为窗口内叠层），由渲染层实现，Core 只通过此接口同步开闭。
/// 同步入参是宿主占位实例（<see cref="PopupNode.Role"/> 为 Host）：锚点取自它、内容取自其内容根。
/// </summary>
internal interface IPopupPresenter
{
    /// <summary>同步浮层到呈现层：有内容时确保显示并刷新锚点位置，无内容时隐藏。</summary>
    void SyncPopup(PopupNode popup);

    /// <summary>浮层节点离开树时调用：隐藏并释放对应呈现对象。</summary>
    void ClosePopup(PopupNode popup);
}

/// <summary>
/// 弹窗默认按钮目标（声明层从按钮组件现取样：焦点目标 + 激活入口 + 当前启用态）。
/// 取代旧的按钮句柄对象——按钮的全部状态都在组件里，这里只带陷阱逻辑需要的三件东西。
/// </summary>
internal sealed record PopupDefaultButton(Focusable Focusable, Action Activate, bool Enabled);

/// <summary>浮层节点角色（创建期定死、不可翻转）：宿主占位实例只留在宿主树（恒零尺寸），内容根实例是弹窗树的根。</summary>
internal enum PopupRole
{
    /// <summary>宿主树占位：无内容子级、量测恒零，锚点信息挂在它身上。</summary>
    Host,

    /// <summary>弹窗树根：承载内容子级、按内容尺寸量测，挂外点/键盘处理器。</summary>
    ContentRoot,
}

/// <summary>
/// 浮层双实例共享的状态（对应 Compose 的 Popup 定位参数全集）：宿主实例与内容根实例各持一份
/// 引用指向同一状态对象，工厂在创建/更新时一次写满，摆放与量测读同一份值，不存在双写漂移。
/// </summary>
internal sealed class PopupState
{
    /// <summary>放置模式（默认 Top：目标下方、左边缘对齐）。</summary>
    public FlyoutPlacementMode PlacementMode { get; set; } = FlyoutPlacementMode.Top;

    /// <summary>摆放偏移（像素，附加在模式计算位置上）。</summary>
    public double OffsetX { get; set; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; set; }

    /// <summary>居中项索引（ComboBox 非编辑形态的原地展开对齐，-1 关闭）。</summary>
    public int CenterItemIndex { get; set; } = -1;

    /// <summary>内容最大高度（像素；无上限为正无穷）。</summary>
    public double MaxPopupHeight { get; set; } = double.PositiveInfinity;

    /// <summary>阴影预留边距（像素，默认 0）：弹窗树尺寸按内容+2×边距、内容置于 (边距,边距)。</summary>
    public double ShadowMargin { get; set; }

    /// <summary>点击内容外是否请求关闭（默认是）。</summary>
    public bool DismissOnOutsideClick { get; set; } = true;

    /// <summary>请求关闭回调（外点/Escape 时调用，通常由声明层翻转打开状态）。</summary>
    public Action? OnDismissRequest { get; set; }

    /// <summary>焦点陷阱（对话框语义；默认关）：打开聚焦首项、Tab 内循环、关闭恢复原焦点。</summary>
    public bool FocusTrapping { get; set; }

    /// <summary>默认按钮（对话框语义；可空）：陷阱开启且焦点位于浮层内时 Enter 优先触发。</summary>
    public PopupDefaultButton? DefaultButton { get; set; }

    /// <summary>打开沿冻结的居中项中心位置（内容根量测时写入，宿主实例摆放计算时读）。</summary>
    public double? PlacementItemCenterY { get; set; }

    /// <summary>弹窗树首次量测回调（打开沿聚焦首项用，触发一次后由内容根清除）。</summary>
    public Action? OnFirstPopupMeasure { get; set; }

    /// <summary>
    /// 跨树焦点捕获桥：内容根不在宿主父链上，打开沿的「此前焦点」不在其树内——
    /// 渲染层建弹窗根时接线到宿主的焦点所有者；未接线（独立单测）时回落本树搜索。
    /// </summary>
    public Func<Focusable?>? CaptureExternalFocus { get; set; }
}

/// <summary>
/// 浮层节点（对应 Compose 的 <c>Popup</c> 在本框架的适配形态）。Element 树与 Node 树不要求同构：
/// 一个浮层在 Node 层是两个同类实例——宿主实例（<see cref="PopupRole.Host"/>）作为普通节点留在宿主树、
/// 无子级、量测恒零，任意父容器（Column/Box/Scroll/虚拟列表）都安全；内容根实例
///（<see cref="PopupRole.ContentRoot"/>）是独立弹窗树的根，承载内容量测与输入处理。
/// 两实例创建期配对（<see cref="CreatePair"/>）、共持一份 <see cref="PopupState"/>，
/// 角色终生不变，不再靠标志翻转在两棵树之间复用同一实例。
/// 无参构造的独立实例默认内容根角色（单棵树内直接量测/命中，供 Core 单测与手动建树）。
/// 内容根须置于未被 Clip 裁剪的独立树中（弹窗窗/叠层本身不裁剪）。
/// <see cref="FocusTrapping"/> 开启时（对话框语义）：打开沿经焦点桥记住此前焦点并聚焦首个可聚焦后代，
/// Tab/Shift+Tab 只在浮层内循环，关闭沿恢复此前焦点。
/// </summary>
internal sealed class PopupNode : Node
{
    private Rect _contentBounds;
    private bool _trapCaptured;
    private Focusable? _previousFocus;

    /// <summary>本实例角色（创建期定死）。</summary>
    internal PopupRole Role { get; }

    /// <summary>双实例共享状态（两实例同引用）。</summary>
    internal PopupState State { get; }

    /// <summary>宿主实例的内容根（配对另一半）；内容根实例本身为 null。</summary>
    internal PopupNode? ContentRoot { get; private set; }

    /// <summary>内容根实例的宿主实例（配对另一半）；宿主实例本身为 null。</summary>
    internal PopupNode? Host { get; private set; }

    /// <summary>无配对的独立实例：默认内容根角色（可直接放入任意树量测/命中，兼容手动建树与单测）。</summary>
    public PopupNode() : this(PopupRole.ContentRoot, new PopupState())
    {
    }

    private PopupNode(PopupRole role, PopupState state) : base(NodeKind.Custom)
    {
        Role = role;
        State = state;
        if (role == PopupRole.ContentRoot)
        {
            Modifiers.AddPinned(new PointerHandlerModifierNode { Handler = OnPopupPointer });
            Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = OnPopupKey });
        }
    }

    /// <summary>创建配对双实例：宿主实例入宿主树占位，内容根实例入独立弹窗树；两实例共持同一状态。</summary>
    internal static (PopupNode Host, PopupNode Root) CreatePair()
    {
        var state = new PopupState();
        var host = new PopupNode(PopupRole.Host, state);
        var root = new PopupNode(PopupRole.ContentRoot, state);
        host.ContentRoot = root;
        root.Host = host;
        return (host, root);
    }

    /// <summary>外点监听（通用指针处理器转发至此）：Initial 趟观察按下事件，落在内容外且允许关闭时请求关闭并消费事件。</summary>
    internal void OnPopupPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Initial || pointerEvent.Type != PointerEventType.Press)
            return;

        if (!HasContent || !DismissOnOutsideClick)
            return;

        var change = pointerEvent.Changes.Count > 0 ? pointerEvent.Changes[0] : null;
        if (change is null)
            return;

        if (!ContentBounds.Contains(change.Position))
        {
            RequestDismiss();
            change.Consume();
        }
    }

    /// <summary>
    /// Escape 关闭、焦点陷阱与默认按钮拦截（通用键盘处理器转发至此）。
    /// 默认按钮 Enter 在 Initial 趟拦截（祖先先行，须先于焦点按钮的 Main 趟激活）；
    /// Escape 与 Tab 循环仍在 Main 趟处理（焦点位于浮层内时途经本节点）。
    /// </summary>
    internal bool OnPopupKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (keyEvent.Type != KeyEventType.KeyDown || !HasContent)
            return false;

        if (pass == KeyEventPass.Initial)
        {
            // 默认按钮：陷阱开启时 Enter 优先触发默认按钮（须在焦点按钮 Main 趟激活前拦截）。
            if (FocusTrapping &&
                keyEvent.Key == Key.Enter &&
                DefaultButton is { Enabled: true } defaultButton)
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
            RequestDismiss();
            return true;
        }

        if (FocusTrapping && keyEvent.Key == Key.Tab)
        {
            TrapTab(keyEvent.IsShiftPressed);
            return true;
        }

        // 上下方向键在浮层内循环移动焦点（菜单/下拉语义；滑杆/文本框等已在焦点处先消费，不到这里）。
        if (keyEvent.Key is Key.Up or Key.Down && MoveMenuFocus(keyEvent.Key == Key.Down))
            return true;

        // 打开态打字跳转：可打印字符跳到下一个同首字菜单项并聚焦（同字连按循环）。
        if (keyEvent.Text is { Length: 1 } typed && !char.IsControl(typed[0]) && TypeAheadFocus(typed[0]))
            return true;

        return false;
    }

    /// <summary>菜单方向键/打字跳转共用的目标表：浮层可聚焦目标（文档顺序），排除滚动视口自身的 Focusable。</summary>
    List<Focusable> MenuTargets()
    {
        var targets = CollectFocusables(this);
        targets.RemoveAll(target => target.Host is ScrollNode);
        return targets;
    }

    /// <summary>
    /// 上下键焦点循环：按文档顺序在浮层可聚焦目标间移动（到头回绕），
    /// 并把目标滚进滚动视口（BringIntoViewOnFocusChange 语义）。无可聚焦目标或无人聚焦返回 false（放行给上层）。
    /// </summary>
    bool MoveMenuFocus(bool down)
    {
        var targets = MenuTargets();
        if (targets.Count == 0)
            return false;

        var index = -1;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsFocused)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return false;

        var next = down
            ? (index + 1) % targets.Count
            : (index - 1 + targets.Count) % targets.Count;
        var target = targets[next];
        if (!target.RequestFocus())
            return false;

        if (ScrollDiagnostics.Enabled)
        {
            ScrollDiagnostics.Log($"[popup] arrow {(down ? "Down" : "Up")}: focus {index}->{next} of {targets.Count}");
        }

        ScrollItemIntoView(target.Host);
        return true;
    }

    /// <summary>
    /// 打开态打字跳转：从当前焦点之后循环找首字匹配的菜单项（取项内首个文本节点的文本），
    /// 聚焦并滚入可见。无匹配返回 false 放行。
    /// </summary>
    bool TypeAheadFocus(char typed)
    {
        var targets = MenuTargets();
        if (targets.Count == 0)
            return false;

        var current = -1;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsFocused)
            {
                current = i;
                break;
            }
        }

        var prefix = typed.ToString();
        for (var step = 1; step <= targets.Count; step++)
        {
            var index = (current + step) % targets.Count;
            var text = FirstTextOf(targets[index].Host);
            if (text is not null && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var target = targets[index];
                if (!target.RequestFocus())
                    return false;

                if (ScrollDiagnostics.Enabled)
                {
                    ScrollDiagnostics.Log($"[popup] typeahead '{typed}': focus ->{index} '{text}'");
                }

                ScrollItemIntoView(target.Host);
                return true;
            }
        }

        return false;
    }

    /// <summary>子树首个文本节点的文本（菜单项的显示文字；找不到返回 null）。</summary>
    static string? FirstTextOf(Node? node)
    {
        if (node is null)
            return null;

        if (node is TextNode textNode)
            return textNode.Text;

        foreach (var child in node.Children)
        {
            if (FirstTextOf(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>把刚获焦的项滚进面板滚动视口（最小滚动量；无滚动视口时无操作）。</summary>
    void ScrollItemIntoView(Node? focusedHost)
    {
        if (focusedHost is null || Children.Count == 0)
            return;

        var scroll = FindScrollNode(Children[0]);
        if (scroll is null || scroll.Children.Count == 0)
            return;

        var itemsNode = ItemsPanelOf(Children[0]);
        // 焦点宿主可能在行容器内层：沿父链爬到列的直接子行。
        Node? row = focusedHost;
        while (row is not null && row.Parent != itemsNode)
            row = row.Parent;

        if (row is null)
            return;

        var top = (itemsNode.MeasurePolicy as Padding)?.Insets.Top ?? 0;
        foreach (var sibling in itemsNode.Children)
        {
            if (ReferenceEquals(sibling, row))
                break;

            top += sibling.MeasuredSize.Height;
        }

        var viewportHeight = scroll.MeasuredSize.Height;
        var bottom = top + row.MeasuredSize.Height;
        var offset = scroll.State.Offset;
        if (top < offset)
            scroll.State.ScrollTo((float)top);
        else if (bottom > offset + viewportHeight)
            scroll.State.ScrollTo((float)(bottom - viewportHeight));
    }

    // —— 以下定位参数全部转发共享状态，两实例读写一致（工厂只对宿主实例写入即可）。 ——

    /// <summary>放置模式（默认 Top：目标下方、左边缘对齐）。</summary>
    public FlyoutPlacementMode PlacementMode
    {
        get => State.PlacementMode;
        set => State.PlacementMode = value;
    }

    /// <summary>摆放偏移（像素，附加在模式计算位置上）。</summary>
    public double OffsetX
    {
        get => State.OffsetX;
        set => State.OffsetX = value;
    }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY
    {
        get => State.OffsetY;
        set => State.OffsetY = value;
    }

    /// <summary>
    /// 居中项索引（ComboBox 非编辑形态的原地展开对齐）：>=0 时内容移动到该项中心压住锚点中心，
    /// 项高由 <see cref="ComputePlacement"/> 的入参提供；-1 关闭（普通下落）。
    /// </summary>
    public int CenterItemIndex
    {
        get => State.CenterItemIndex;
        set => State.CenterItemIndex = value;
    }

    /// <summary>内容最大高度（像素；无上限为正无穷）。仅影响摆放计算（高度钳制与翻面判断）。</summary>
    public double MaxPopupHeight
    {
        get => State.MaxPopupHeight;
        set => State.MaxPopupHeight = value;
    }

    /// <summary>阴影预留边距（像素；弹窗树尺寸按内容+2×边距、内容置于 (边距,边距)）。</summary>
    internal double ShadowMargin
    {
        get => State.ShadowMargin;
        set => State.ShadowMargin = value;
    }

    /// <summary>点击内容外是否请求关闭（默认是）；为 false 时外点只被拦截、不关闭。</summary>
    public bool DismissOnOutsideClick
    {
        get => State.DismissOnOutsideClick;
        set => State.DismissOnOutsideClick = value;
    }

    /// <summary>请求关闭回调（外点/Escape 时调用，通常由声明层翻转打开状态）。</summary>
    public Action? OnDismissRequest
    {
        get => State.OnDismissRequest;
        set => State.OnDismissRequest = value;
    }

    /// <summary>
    /// 焦点陷阱（对话框语义；默认关，菜单等场景保持原行为）：
    /// 打开时聚焦首个可聚焦后代并记住原焦点，Tab 只在浮层内循环，关闭时恢复原焦点。
    /// </summary>
    public bool FocusTrapping
    {
        get => State.FocusTrapping;
        set => State.FocusTrapping = value;
    }

    /// <summary>
    /// 默认按钮（对话框语义；可空）：陷阱开启且焦点位于浮层内时，Enter 优先触发本按钮
    ///（未设或已禁用时放行焦点按钮的既有激活）。打开沿优先聚焦本按钮。
    /// 声明层经 PopupElement.DefaultButton 元素引用传入，协调更新时同步。
    /// </summary>
    internal PopupDefaultButton? DefaultButton
    {
        get => State.DefaultButton;
        set => State.DefaultButton = value;
    }

    /// <summary>
    /// 弹窗树首次量测完成后的回调（下拉菜单打开沿聚焦首项用，量测时焦点域尚未重建、须延后）；
    /// 内容根量测后触发一次并清除（登记在任一实例上都落到共享状态）。
    /// </summary>
    internal Action? OnFirstPopupMeasure
    {
        get => State.OnFirstPopupMeasure;
        set => State.OnFirstPopupMeasure = value;
    }

    /// <summary>显式锚点节点（协调器合成下拉时指向锚点兄弟节点）；为空回落父节点。</summary>
    internal Node? AnchorNodeOverride { get; set; }

    /// <summary>
    /// 点锚点（父节点本地坐标，右键菜单的点击点）：非空时优先于节点锚点，锚矩形为该点零尺寸。
    /// 宿主占位按约定置于父原点，本地系与父本地系一致；
    /// 呈现器路径在访问时按父节点当前根坐标换算。
    /// </summary>
    internal Point? AnchorPointLocal { get; set; }

    /// <summary>
    /// 锚点在宿主根坐标下的矩形：优先点锚点（按父节点根坐标换算），其次显式锚点节点，
    /// 再其次父节点（下拉菜单下父即锚点宿主），无父时以自身为准。
    /// </summary>
    internal Rect AnchorBounds => AnchorPointLocal is { } point
        ? new Rect(
            (Parent?.Position ?? Point.Zero).X + point.X,
            (Parent?.Position ?? Point.Zero).Y + point.Y,
            0, 0)
        : (AnchorNodeOverride ?? Parent ?? this).Bounds;

    /// <summary>当前是否有内容（打开态）：宿主实例转发其内容根，本体无子级。</summary>
    internal bool HasContent => Role == PopupRole.Host
        ? ContentRoot is { } root && root.Children.Count > 0
        : Children.Count > 0;

    /// <summary>内容在弹窗树本地坐标的范围（内容根量测时算出，供外点判定）；宿主实例转发。</summary>
    internal Rect ContentBounds => Role == PopupRole.Host && ContentRoot is { } root
        ? root.ContentBounds
        : _contentBounds;

    internal void RequestDismiss() => State.OnDismissRequest?.Invoke();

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

    /// <summary>打开沿的「此前焦点」：优先经跨树焦点桥取（内容根不在宿主父链上）；
    /// 未接桥时从本节点向上找根、在整棵树里找当前持有焦点的目标（独立单测形态）。</summary>
    Focusable? FindFocusedFocusable()
    {
        if (State.CaptureExternalFocus?.Invoke() is { } external)
            return external;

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

    /// <summary>
    /// 统一放置计算（呈现器同步与摆放估算共用）：按 <see cref="PlacementMode"/> 算内容左上角，
    /// 主侧放不下且对侧放得下才翻面，居中项对齐优先于模式纵向位置，最后钳进宿主矩形（尺寸无界的轴不钳）。
    /// 锚点与宿主矩形须在同一坐标系（宿主根坐标系，呈现器入参即此系；
    /// 居中对齐时面板可溢出到锚点上方、不被本地原点误钳）。
    /// 返回矩形高已按 <see cref="MaxPopupHeight"/> 钳制（内容本身的裁剪/滚动由内容层负责）。
    /// </summary>
    internal Rect ComputePlacement(Rect anchor, Rect hostRect, Size contentSize, IReadOnlyList<double>? itemHeights, double scrollOffset = 0, double? frozenItemCenterY = null)
    {
        var w = contentSize.Width;
        var h = double.IsFinite(MaxPopupHeight)
            ? Math.Min(contentSize.Height, MaxPopupHeight)
            : contentSize.Height;

        // 上/左方向的矩形是含阴影边距的窗口框，而面板在框内缩进一个边距：
        // 若按窗口框贴锚，面板边距锚侧会多出两倍边距的空隙（下方/右方放置天然贴合、无此问题）。
        // 故凡「面板在锚之前」的一侧，坐标补回双边距，使面板边与锚边贴合（与下方放置一致）。
        var m2 = ShadowMargin * 2;
        double x, y;
        switch (PlacementMode)
        {
            case FlyoutPlacementMode.Bottom:
                y = anchor.Y - h + m2;
                x = anchor.X;
                break;
            case FlyoutPlacementMode.BottomEdgeAlignedRight:
                y = anchor.Y - h + m2;
                x = anchor.Right - w + m2;
                break;
            case FlyoutPlacementMode.Left:
                x = anchor.Right;
                y = anchor.Y;
                break;
            case FlyoutPlacementMode.LeftEdgeAlignedBottom:
                x = anchor.Right;
                y = anchor.Bottom - h + m2;
                break;
            case FlyoutPlacementMode.Right:
                x = anchor.Left - w + m2;
                y = anchor.Y;
                break;
            case FlyoutPlacementMode.RightEdgeAlignedBottom:
                x = anchor.Left - w + m2;
                y = anchor.Bottom - h + m2;
                break;
            case FlyoutPlacementMode.Center:
                // 矩形原点统一为面板左上（窗口框原点 = 矩形原点 − 边距），居中按面板口径补一个边距。
                x = hostRect.X + (hostRect.Width - w) / 2 + ShadowMargin;
                y = hostRect.Y + (hostRect.Height - h) / 2 + ShadowMargin;
                break;
            default: // Top / TopEdgeAlignedRight：目标下方
                y = anchor.Bottom;
                x = PlacementMode == FlyoutPlacementMode.TopEdgeAlignedRight ? anchor.Right - w + m2 : anchor.X;
                break;
        }

        x += OffsetX;
        y += OffsetY;

        // 主轴翻面：偏好侧放不下且对侧放得下才翻（放不下又翻不了则保持偏好侧、靠末尾钳位）。
        var boundedW = double.IsFinite(hostRect.Width);
        var boundedH = double.IsFinite(hostRect.Height);
        // 翻面判定按窗口实际边缘（面板原点 − 边距）与宿主范围比较。
        var m = ShadowMargin;
        if (PlacementMode is FlyoutPlacementMode.Top or FlyoutPlacementMode.TopEdgeAlignedRight
            && boundedH && y - m + h > hostRect.Bottom && anchor.Y - h + m + OffsetY >= hostRect.Y)
        {
            y = anchor.Y - h + m2 + OffsetY;
        }
        else if (PlacementMode is FlyoutPlacementMode.Bottom or FlyoutPlacementMode.BottomEdgeAlignedRight
            && boundedH && y - m < hostRect.Y && anchor.Bottom - m + h + OffsetY <= hostRect.Bottom)
        {
            y = anchor.Bottom + OffsetY;
        }
        else if (PlacementMode is FlyoutPlacementMode.Left or FlyoutPlacementMode.LeftEdgeAlignedBottom
            && boundedW && x - m + w > hostRect.Right && anchor.X - w + m + OffsetX >= hostRect.X)
        {
            x = anchor.X - w + m2 + OffsetX;
        }
        else if (PlacementMode is FlyoutPlacementMode.Right or FlyoutPlacementMode.RightEdgeAlignedBottom
            && boundedW && x - m < hostRect.X && anchor.Right - m + w + OffsetX <= hostRect.Right)
        {
            x = anchor.Right + OffsetX;
        }

        // 居中项对齐（非编辑 ComboBox 原地展开）：该项中心压住锚点中心，纵向优先于模式结果。
        // 打开沿冻结值（frozenItemCenterY：落位时项中心在视口中的位置）优先：之后滚动/选中变化不漂移；
        // 未冻结（呈现器首帧估算）时用累计高 − 偏移现算（偏移为落位预估值，与累计高成对）。
        if (CenterItemIndex >= 0 && frozenItemCenterY is { } frozenCenter)
        {
            y = anchor.Y + anchor.Height / 2 - frozenCenter + OffsetY;
        }
        else if (CenterItemIndex >= 0 && itemHeights is not null && CenterItemIndex < itemHeights.Count)
        {
            var above = 0.0;
            for (var i = 0; i < CenterItemIndex; i++)
                above += itemHeights[i];

            y = anchor.Y + anchor.Height / 2 - (above + itemHeights[CenterItemIndex] / 2) + scrollOffset + OffsetY;
        }

        // 末尾钳位按窗口实际边缘（面板原点 − 边距）：矩形原点下界 = 宿主下界 + 边距。
        if (boundedW)
            x = Math.Clamp(x, hostRect.X + m, Math.Max(hostRect.X + m, hostRect.Right - w + m));

        if (boundedH)
            y = Math.Clamp(y, hostRect.Y + m, Math.Max(hostRect.Y + m, hostRect.Bottom - h + m));

        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// 定位面板的逐项容器：子树有滚动视口时取其内容容器（面板可被阴影包裹层等单子容器层层包住）；
    /// 无滚动视口（菜单直挂项）时即内容根本身。
    /// </summary>
    internal static Node ItemsPanelOf(Node contentPanel)
    {
        var scroll = FindScrollNode(contentPanel);
        return scroll is not null && scroll.Children.Count > 0
            ? scroll.Children[0]
            : contentPanel;
    }

    private int _snappedCenterIndex = -2;
    private int _snappedItemCount = -1;

    /// <summary>
    /// 摆放用的冻结量：打开沿居中滚落位时「居中项中心在视口中的位置」（累计高 − 偏移）。
    /// 面板位置只在打开时按选中项定一次：之后用户滚动、甚至选中索引变化（关闭途中），
    /// 都用这对冻结值算位置——只冻结偏移本身会与新索引的累计高错配导致面板跳变。
    /// 住在共享状态里（内容根量测时写入，宿主实例摆放计算时读）。
    /// </summary>
    internal double? PlacementItemCenterY
    {
        get => State.PlacementItemCenterY;
        private set => State.PlacementItemCenterY = value;
    }

    /// <summary>
    /// 打开居中滚：量测得内容尺寸后、摆放计算前，把居中项滚到滚动视口中央。
    /// 仅在（居中项, 项数）组合变化时执行——用户手动滚动后的例行量测不回拉。
    /// 无滚动视口或内容不足一屏时偏移钳为 0，退化为按累计高居中对齐。
    /// </summary>
    /// <summary>打开沿武装标记：关闭量测时置位，下次打开的首次量测必居中滚（即使选中/项数没变——WinUI 重开必对齐选中项）。</summary>
    private bool _snapArmed = true;

    void SnapScrollToCenterItem(Node contentPanel)
    {
        // 离场期间绝不重滚：点选关闭时选中索引变化会触发本逻辑——那一刻内容必须保持用户点击时的
        // 滚动位置原样收拢（瞬移一个居中偏移再收缩就是肉眼可见的“先跳再缩”）。
        // 注意离场的是内容子节点（面板）、不是本浮层节点，须查子节点（两条呈现路径同理）。
        if (CenterItemIndex < 0 || Exiting || (Children.Count > 0 && Children[0].Exiting))
        {
            if (ScrollDiagnostics.Enabled && CenterItemIndex >= 0 &&
                (_snappedCenterIndex != CenterItemIndex || Exiting || (Children.Count > 0 && Children[0].Exiting)))
            {
                ScrollDiagnostics.Log(
                    $"[popup] snap BLOCKED center={CenterItemIndex} selfExiting={Exiting} childExiting={(Children.Count > 0 && Children[0].Exiting)} snappedPair=({_snappedCenterIndex},{_snappedItemCount}) role={Role}");
            }

            return;
        }

        var scroll = FindScrollNode(contentPanel);
        if (scroll is null || scroll.Children.Count == 0)
            return;

        var itemsNode = ItemsPanelOf(contentPanel);
        var items = itemsNode.Children;
        if (CenterItemIndex >= items.Count)
            return;

        // 非打开沿且（居中项,项数）未变：例行量测不回拉（用户手动滚动保留）。
        if (!_snapArmed && _snappedCenterIndex == CenterItemIndex && _snappedItemCount == items.Count)
            return;

        _snapArmed = false;
        _snappedCenterIndex = CenterItemIndex;
        _snappedItemCount = items.Count;

        // 累计高含列容器上内边距（面板视觉内边距的一部分，项在内容坐标里的真实起点）。
        var above = (itemsNode.MeasurePolicy as Padding)?.Insets.Top ?? 0;
        for (var i = 0; i < CenterItemIndex; i++)
            above += items[i].MeasuredSize.Height;

        var target = above + items[CenterItemIndex].MeasuredSize.Height / 2 - scroll.MeasuredSize.Height / 2;
        var offsetBefore = scroll.State.Offset;
        scroll.State.ScrollTo((float)target);
        PlacementItemCenterY = above + items[CenterItemIndex].MeasuredSize.Height / 2 - scroll.State.Offset;
        if (ScrollDiagnostics.Enabled)
        {
            ScrollDiagnostics.Log(
                $"[popup] snap FIRED center={CenterItemIndex} offset {offsetBefore:F0}->{scroll.State.Offset:F0} frozenCenterY={PlacementItemCenterY:F0} role={Role}");
        }
    }

    /// <summary>在内容子树中找第一个滚动视口（居中对齐/打开居中滚用；无则 null）。</summary>
    internal static ScrollNode? FindScrollNode(Node subtree)
    {
        if (subtree is ScrollNode scroll)
            return scroll;

        foreach (var child in subtree.Children)
        {
            if (FindScrollNode(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// 未量测时的摆放估算（呈现器首帧用）：节点树结构已建、尺寸未定，按菜单项最小高 36 预估内容尺寸/逐项高，
    /// 并预估打开沿居中滚将落位的冻结偏移——首帧即按最终落位摆放，量测完成后不再跳变。
    /// 仅居中项模式有此需求；无内容子节点或项表不可读时返回 false（调用方回落锚点尺寸）。
    /// </summary>
    internal bool TryEstimateUnmeasuredContent(
        Size anchorSize,
        out Size contentSize, out double[]? itemHeights, out double scrollOffset)
    {
        // 宿主实例无内容子级：估算转发内容根（结构在内容根子树上）。
        if (Role == PopupRole.Host && ContentRoot is { } contentRoot)
            return contentRoot.TryEstimateUnmeasuredContent(anchorSize, out contentSize, out itemHeights, out scrollOffset);

        contentSize = anchorSize;
        itemHeights = null;
        scrollOffset = 0;
        if (CenterItemIndex < 0 || Children.Count == 0)
            return false;

        var items = ItemsPanelOf(Children[0]).Children;
        if (items.Count == 0 || CenterItemIndex >= items.Count)
            return false;

        itemHeights = new double[items.Count];
        Array.Fill(itemHeights, 36.0);
        var contentHeight = items.Count * 36.0;
        var viewportHeight = double.IsFinite(MaxPopupHeight)
            ? Math.Min(MaxPopupHeight, contentHeight)
            : contentHeight;
        var above = CenterItemIndex * 36.0;
        scrollOffset = Math.Clamp(
            above + 18 - viewportHeight / 2,
            0,
            Math.Max(0, contentHeight - viewportHeight));
        contentSize = new Size(
            anchorSize.Width + ShadowMargin * 2,
            viewportHeight + ShadowMargin * 2);
        return true;
    }

    /// <summary>内容面板的逐项高度（居中项对齐用；量测完成后子节点尺寸已定）。</summary>
    internal static List<double> ItemHeightsOf(Node contentPanel)
    {
        var panel = ItemsPanelOf(contentPanel);
        var heights = new List<double>(panel.Children.Count);
        foreach (var child in panel.Children)
            heights.Add(child.MeasuredSize.Height);

        return heights;
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Role == PopupRole.Host)
        {
            // 宿主占位：恒零尺寸、无子级，与开闭/呈现器是否就绪无关——
            // 这正是双实例解耦的要点：过去的撑开来自「条件分支量测」，现在分支不存在。
            if (Children.Count > 0)
            {
                throw new InvalidOperationException(
                    "PopupNode 宿主实例不得有内容子节点（内容归其 ContentRoot 子层）。");
            }

            var occupied = constraints.Constrain(Size.Zero);
            return scope.Layout(occupied.Width, occupied.Height, _ => { });
        }

        // 内容根：尺寸取内容尺寸（含阴影边距），窗口位置由呈现层按宿主实例算得的摆放决定。
        UpdateFocusTrapEdges();

        if (Children.Count == 0)
        {
            // 关闭量测：重新武装打开沿居中滚（下次打开必对齐选中项，不论上次滚到哪）。
            _snapArmed = true;
            var closed = constraints.Constrain(Size.Zero);
            return scope.Layout(closed.Width, closed.Height, _ => { });
        }

        if (Children.Count != 1)
        {
            throw new InvalidOperationException(
                $"PopupNode 需要至多一个子节点（当前 {Children.Count} 个）。");
        }

        var popupPlaceable = scope.Measure(
            Children[0],
            Constraints.Loose(constraints.MaxWidth, Math.Min(constraints.MaxHeight, MaxPopupHeight)));
        SnapScrollToCenterItem(Children[0]);
        var margin = ShadowMargin;
        var popupSize = constraints.Constrain(new Size(
            popupPlaceable.MeasuredSize.Width + margin * 2,
            popupPlaceable.MeasuredSize.Height + margin * 2));
        _contentBounds = new Rect(
            margin, margin,
            popupPlaceable.MeasuredSize.Width, popupPlaceable.MeasuredSize.Height);
        var firstMeasure = OnFirstPopupMeasure;
        OnFirstPopupMeasure = null;
        var popupResult = scope.Layout(popupSize.Width, popupSize.Height, s => s.Place(popupPlaceable, margin, margin));
        firstMeasure?.Invoke();
        return popupResult;
    }
}
