using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>Compose 的 PointerEventType。Enter/Exit 是 hover 的合成事件。</summary>
public enum PointerEventType
{
    Unknown,
    Press,
    Release,
    Move,
    Scroll,
    Enter,
    Exit,
    Cancel,
}

/// <summary>按位表示的鼠标/触控笔按键。对应 Compose 的 PointerButtons。</summary>
[Flags]
public enum PointerButtons
{
    None = 0,
    Primary = 1,
    Secondary = 2,
    Tertiary = 4,
    Back = 8,
    Forward = 16,
}

/// <summary>键盘修饰键。对应 Compose 的 PointerKeyboardModifiers。</summary>
[Flags]
public enum KeyboardModifiers
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
    Meta = 8,
    CapsLock = 16,
    NumLock = 32,
    ScrollLock = 64,
}

/// <summary>Compose 的三趟派发。Initial 从外到内，Main 从内到外，Final 从外到内。</summary>
public enum PointerEventPass
{
    Initial,
    Main,
    Final,
}

/// <summary>按键/触控设备类型。对应 Compose 的 PointerType（鼠标/触摸/笔）。</summary>
public enum PointerKind
{
    Mouse,
    Touch,
    Pen,
}

/// <summary>
/// 一个指针的状态变化。对应 Compose 的 PointerInputChange：
/// 位置、按下状态、滚动增量，以及“是否已被某个内层节点消费”。
/// 坐标在派发时会被翻译成接收节点的本地坐标。
/// </summary>
public sealed class PointerInputChange
{
    private sealed class ConsumedState
    {
        public bool Value;

        /// <summary>嵌套滚动链式派发已处理过本次变化（最内层追踪器驱动整条祖先链后置位，祖先追踪器据此跳过重复驱动；与消费标记共享同一跨节点翻译副本口径）。</summary>
        public bool ScrollChainHandled;
    }

    private readonly ConsumedState _consumed;

    public PointerInputChange(
        long id,
        Point position,
        Point previousPosition,
        bool pressed,
        bool previousPressed,
        Point scrollDelta = default,
        bool isInitiallyConsumed = false,
        PointerKind kind = PointerKind.Mouse,
        long timestampNanos = 0,
        int clickCount = 0)
        : this(
            id,
            position,
            previousPosition,
            pressed,
            previousPressed,
            scrollDelta,
            new ConsumedState { Value = isInitiallyConsumed },
            kind,
            timestampNanos,
            clickCount)
    {
    }

    private PointerInputChange(
        long id,
        Point position,
        Point previousPosition,
        bool pressed,
        bool previousPressed,
        Point scrollDelta,
        ConsumedState consumed,
        PointerKind kind,
        long timestampNanos,
        int clickCount)
    {
        Id = id;
        Position = position;
        PreviousPosition = previousPosition;
        Pressed = pressed;
        PreviousPressed = previousPressed;
        ScrollDelta = scrollDelta;
        Kind = kind;
        TimestampNanos = timestampNanos;
        ClickCount = clickCount;
        _consumed = consumed;
    }

    public long Id { get; }

    public Point Position { get; }

    public Point PreviousPosition { get; }

    public bool Pressed { get; }

    public bool PreviousPressed { get; }

    public Point ScrollDelta { get; }

    /// <summary>产生这次变化的设备类型（鼠标/触摸/笔）。</summary>
    public PointerKind Kind { get; }

    /// <summary>
    /// 事件时间戳（单调纳秒，平台时钟）。0 表示未知（合成事件）。
    /// 手势速度估算（抛掷）依赖它；未提供时速度按零处理。
    /// </summary>
    public long TimestampNanos { get; }

    /// <summary>平台连续点击计数（Avalonia 按系统双击间隔算，1=单击、2=双击、3+=三击…）。0 表示未知/合成事件，
    /// 此时双击链回落时间戳推定。真实宿主上以它为准（与 WinUI 跟随系统设置一致）。</summary>
    public int ClickCount { get; }

    public Point PositionChange => new(Position.X - PreviousPosition.X, Position.Y - PreviousPosition.Y);

    public bool IsConsumed => _consumed.Value;

    public void Consume() => _consumed.Value = true;

    /// <summary>嵌套滚动链式派发已处理标记（与消费标记同走共享状态，翻译副本间可见）。</summary>
    internal bool ScrollChainHandled
    {
        get => _consumed.ScrollChainHandled;
        set => _consumed.ScrollChainHandled = value;
    }

    /// <summary>
    /// 只换坐标，不换消费状态。对应 Compose 的 copy() 共享 consumedDelegate 的行为，
    /// 这样内层节点消费后，外层在同一趟里能读到。
    /// </summary>
    public PointerInputChange WithPositions(Point position, Point previousPosition) =>
        new(Id, position, previousPosition, Pressed, PreviousPressed, ScrollDelta, _consumed, Kind, TimestampNanos, ClickCount);
}

/// <summary>
/// 一次指针事件。Compose 的 PointerEvent 携带 changes 列表，而不是单个点。
/// 位置使用根坐标；派发到某个节点时再翻译成该节点的本地坐标。
/// </summary>
public sealed class PointerEvent
{
    public PointerEvent(
        PointerEventType type,
        IReadOnlyList<PointerInputChange> changes,
        PointerButtons buttons = PointerButtons.None,
        KeyboardModifiers keyboardModifiers = KeyboardModifiers.None)
    {
        Type = type;
        Changes = changes ?? throw new ArgumentNullException(nameof(changes));
        Buttons = buttons;
        KeyboardModifiers = keyboardModifiers;
    }

    public PointerEventType Type { get; }

    public IReadOnlyList<PointerInputChange> Changes { get; }

    public PointerButtons Buttons { get; }

    public KeyboardModifiers KeyboardModifiers { get; }

    public bool HasChanges => Changes.Count > 0;

    public Point Position => Changes.Count > 0 ? Changes[0].Position : Point.Zero;

    public bool IsConsumed
    {
        get
        {
            if (Changes.Count == 0)
                return false;

            foreach (var change in Changes)
            {
                if (!change.IsConsumed)
                    return false;
            }

            return true;
        }
    }

    public PointerEvent WithChanges(IReadOnlyList<PointerInputChange> changes) =>
        new(Type, changes, Buttons, KeyboardModifiers);

    public PointerEvent WithType(PointerEventType type) =>
        new(type, Changes, Buttons, KeyboardModifiers);
}

/// <summary>
/// 平台指针事件源。Avalonia 后端实现它；Core 测试可以 mock 它。
/// </summary>
public interface IPointerSource
{
    event Action<PointerEvent>? PointerEvent;
}

/// <summary>
/// 挂在节点上的指针输入行为。Compose 的 PointerInputModifierNode：
/// 它只关心“我收到了哪一趟事件、我的本地尺寸是多少”，不关心全局 capture。
/// </summary>
public abstract class PointerInputModifierNode : ModifierNode
{
    /// <summary>命中后是否继续扫描同层兄弟。Compose 的 sharePointerInputWithSiblings。</summary>
    public virtual bool SharePointerInputWithSiblings => false;

    /// <summary>越界子节点是否由本节点拦截。Compose 的 interceptOutOfBoundsChildEvents。</summary>
    public virtual bool InterceptOutOfBoundsChildEvents => false;

    public abstract void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size);

    public virtual void OnCancelPointerInput()
    {
    }
}

/// <summary>
/// 点击手势。Compose 的 clickable 不是路由器里的 capture 状态，而是挂在
/// pointerInput 上的一段手势：按下消费、抬起时若仍在边界内则触发。
/// </summary>
public sealed class Clickable : PointerInputModifierNode
{
    private bool _pressed;

    public Clickable(Action? onClick = null)
    {
        OnClick = onClick;
    }

    public Action? OnClick { get; set; }

    public event Action? Clicked;

    public bool Enabled { get; set; } = true;

    /// <summary>可选的交互状态汇聚点：悬停/按下变化同步写进快照状态，供通用视觉节点在绘制期订阅读取。</summary>
    public InteractionSource? InteractionSource { get; set; }

    public bool Hovered { get; private set; }

    public bool Pressed
    {
        get => _pressed && Enabled;
        private set => _pressed = value;
    }

    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!Enabled || pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                Hovered = true;
                InteractionSource?.SetHovered(true);
                break;

            case PointerEventType.Exit:
                Hovered = false;
                InteractionSource?.SetHovered(false);
                break;

            case PointerEventType.Press:
                // Compose 的 detectTapGestures 默认要求未被消费的 down。
                // 次键（右键）不触发点击：仅菜单唤起归 ContextMenu 一类处理器（次键专有：带 Secondary 位且无 Primary 位）。
                if (IsConsumed(pointerEvent) ||
                    (pointerEvent.Buttons.HasFlag(PointerButtons.Secondary) &&
                     !pointerEvent.Buttons.HasFlag(PointerButtons.Primary)))
                    break;

                _pressed = true;
                InteractionSource?.SetPressed(true);
                ConsumeAll(pointerEvent);
                break;

            case PointerEventType.Move:
                if (_pressed && !IsInBounds(pointerEvent.Position, size))
                {
                    _pressed = false;
                    InteractionSource?.SetPressed(false);
                }
                break;

            case PointerEventType.Release:
                var wasPressed = _pressed;
                _pressed = false;
                InteractionSource?.SetPressed(false);

                if (wasPressed && IsInBounds(pointerEvent.Position, size))
                {
                    ConsumeAll(pointerEvent);
                    OnClick?.Invoke();
                    Clicked?.Invoke();
                }
                break;

            case PointerEventType.Scroll:
            case PointerEventType.Cancel:
            case PointerEventType.Unknown:
                break;
        }
    }

    public override void OnCancelPointerInput()
    {
        _pressed = false;
        InteractionSource?.SetPressed(false);
    }

    private static bool IsInBounds(Point position, Size size) =>
        new Rect(0, 0, size.Width, size.Height).Contains(position);

    private static bool IsConsumed(PointerEvent pointerEvent)
    {
        foreach (var change in pointerEvent.Changes)
        {
            if (change.IsConsumed)
                return true;
        }

        return false;
    }

    private static void ConsumeAll(PointerEvent pointerEvent)
    {
        foreach (var change in pointerEvent.Changes)
            change.Consume();
    }
}

/// <summary>
/// <see cref="Clickable"/> 的不可变描述符，对应 Compose 的 <c>Modifier.clickable</c>。
/// 声明层用它描述点击回调和启用状态；运行时始终复用同一个 <see cref="Clickable"/> 节点，
/// 描述符相等时不会清掉按下/hover 等瞬态状态。
/// </summary>
public sealed class ClickableElement : ModifierNodeElement<Clickable>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public ClickableElement(Action? onClick = null)
    {
        OnClick = onClick;
    }

    public Action? OnClick { get; }

    public bool Enabled { get; init; } = true;

    /// <summary>交互状态汇聚点（桥对象，工厂/用户经手创建后双向绑定到功能与视觉节点）。</summary>
    public InteractionSource? InteractionSource { get; init; }

    protected override Clickable Create() => new(OnClick) { Enabled = Enabled, InteractionSource = InteractionSource };

    protected override void Update(Clickable node)
    {
        node.OnClick = OnClick;
        node.Enabled = Enabled;
        node.InteractionSource = InteractionSource;
    }

    public override bool Equals(object? obj) =>
        obj is ClickableElement other &&
        other.Enabled == Enabled &&
        Equals(other.OnClick, OnClick) &&
        ReferenceEquals(other.InteractionSource, InteractionSource);

    public override int GetHashCode() => HashCode.Combine(Enabled, OnClick, InteractionSource);
}

/// <summary>
/// 记录按下时的命中路径。Compose 的 HitPathTracker 是一棵树：
/// 同一父节点下的多个 pointer input 节点可以是兄弟；派发顺序由树决定。
/// </summary>
internal sealed class HitPathTracker
{
    private sealed class HitTrackerNode
    {
        public HitTrackerNode(HitTestEntry entry)
        {
            Entry = entry;
        }

        public HitTestEntry Entry { get; }

        public List<HitTrackerNode> Children { get; } = new();

        public HashSet<long> PointerIds { get; } = new();
    }

    private readonly List<HitTrackerNode> _roots = new();

    /// <summary>当前路径是否为空。</summary>
    public bool IsEmpty => _roots.Count == 0;

    /// <summary>当前跟踪的 pointer input 节点数量（不含重复兄弟路径的父节点重复计数）。</summary>
    public int NodeCount
    {
        get
        {
            var count = 0;
            foreach (var root in _roots.ToArray())
                count += CountNodes(root);
            return count;
        }
    }

    public void AddHitPath(HitTestPath path, IEnumerable<long> pointerIds)
    {
        if (path.Count == 0)
            return;

        var ids = new List<long>(pointerIds);
        if (ids.Count == 0)
            return;

        var siblings = _roots;
        for (var i = 0; i < path.Count; i++)
        {
            var entry = path[i];
            var node = Find(siblings, entry.PointerInputNode);
            if (node == null)
            {
                node = new HitTrackerNode(entry);
                siblings.Add(node);
            }

            foreach (var id in ids)
                node.PointerIds.Add(id);

            siblings = node.Children;
        }
    }

    public void Clear() => _roots.Clear();

    /// <summary>
    /// 当前正在派发的跟踪器（线程静态，派发期间有效）：供 Final 趟判断路径中是否存在更深的滚动容器，
    /// 使越界回弹由最内层（被拖动/被滚轮命中的那个）吃下，而不是最外层。
    /// </summary>
    internal static HitPathTracker? CurrentDispatch;

    /// <summary>指定指针节点在命中路径树中是否还有更深的滚动视口后代（Final 趟让位判定）。</summary>
    internal bool HasDeeperScrollViewport(PointerInputModifierNode node)
    {
        var stack = new Stack<HitTrackerNode>();
        foreach (var root in _roots.ToArray())
            stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (ReferenceEquals(current.Entry.PointerInputNode, node))
            {
                // 找到了自身：看子树里还有没有滚动视口。
                var inner = new Stack<HitTrackerNode>();
                foreach (var child in current.Children.ToArray())
                    inner.Push(child);

                while (inner.Count > 0)
                {
                    var descendant = inner.Pop();
                    if (descendant.Entry.Node is IScrollViewport)
                        return true;

                    foreach (var child in descendant.Children.ToArray())
                        inner.Push(child);
                }

                return false;
            }

            foreach (var child in current.Children.ToArray())
                stack.Push(child);
        }

        return false;
    }

    /// <summary>按 Initial（外→内）、Main（内→外）、Final（外→内）三趟派发。</summary>
    public bool Dispatch(PointerEvent pointerEvent, Node root)
    {
        if (_roots.Count == 0 || pointerEvent.Changes.Count == 0)
            return false;

        var previous = CurrentDispatch;
        CurrentDispatch = this;
        try
        {
            var dispatched = false;

            // 快照迭代：派发回调可能重入指针处理（开/关窗口触发新一轮命中登记），
            // 直接枚举活动列表会抛“集合已修改”。快照语义 = 本轮派发按按下时捕获的路径走完。
            var roots = _roots.ToArray();
            foreach (var node in roots)
                dispatched |= DispatchNode(node, pointerEvent, root, PointerEventPass.Initial);

            foreach (var node in roots)
                dispatched |= DispatchNode(node, pointerEvent, root, PointerEventPass.Main);

            foreach (var node in roots)
                dispatched |= DispatchNode(node, pointerEvent, root, PointerEventPass.Final);

            return dispatched;
        }
        finally
        {
            CurrentDispatch = previous;
        }
    }

    public void DispatchCancel()
    {
        foreach (var node in _roots.ToArray())
            DispatchCancelNode(node);
    }

    /// <summary>
    /// 滚动接管时取消捕获路径上全部可点击压下（不取消任何处理器节点本身的拖动态）：
    /// 内容跟手滚动时指针在子项本地坐标中恒在界内，Clickable 仅靠界外判定无法区分拖动与点按，
    /// 故滚动实际接管（越过阈值且真的滚了/回弹了）的那一刻由所有者统一取消，松手不再误发点击。
    /// </summary>
    internal void CancelClickablePresses()
    {
        foreach (var node in _roots.ToArray())
            CancelClickablePressesNode(node);
    }

    private static void CancelClickablePressesNode(HitTrackerNode node)
    {
        foreach (var child in node.Children.ToArray())
            CancelClickablePressesNode(child);

        if (node.Entry.PointerInputNode is Clickable clickable)
            clickable.OnCancelPointerInput();
    }

    private static bool DispatchNode(
        HitTrackerNode node,
        PointerEvent pointerEvent,
        Node root,
        PointerEventPass pass)
    {
        if (!MatchesAnyChange(node, pointerEvent) ||
            !node.Entry.Node.IsPlaced ||
            !node.Entry.Node.IsVisible)
        {
            return false;
        }

        if (pass == PointerEventPass.Initial)
        {
            DispatchTo(node, pointerEvent, root, pass);
            foreach (var child in node.Children.ToArray())
                DispatchNode(child, pointerEvent, root, PointerEventPass.Initial);
        }
        else if (pass == PointerEventPass.Main)
        {
            foreach (var child in node.Children.ToArray())
                DispatchNode(child, pointerEvent, root, PointerEventPass.Main);

            DispatchTo(node, pointerEvent, root, pass);
        }
        else
        {
            DispatchTo(node, pointerEvent, root, pass);
            foreach (var child in node.Children.ToArray())
                DispatchNode(child, pointerEvent, root, PointerEventPass.Final);
        }

        return true;
    }

    private static void DispatchTo(
        HitTrackerNode node,
        PointerEvent pointerEvent,
        Node root,
        PointerEventPass pass)
    {
        var changes = new List<PointerInputChange>(pointerEvent.Changes.Count);
        foreach (var change in pointerEvent.Changes)
        {
            changes.Add(change.WithPositions(
                ToEntryLocal(root, node.Entry, change.Position),
                ToEntryLocal(root, node.Entry, change.PreviousPosition)));
        }

        node.Entry.PointerInputNode.OnPointerEvent(
            pointerEvent.WithChanges(changes),
            pass,
            EntrySize(node.Entry));
    }

    /// <summary>
    /// 事件坐标在根坐标系里；派发时必须走每一层的逆矩阵，而不是只减 Position。
    /// 否则 VisualProperties 的旋转/缩放会得到错误的本地坐标。
    /// </summary>
    internal static Point ToNodeLocal(Node root, Node node, Point pointInRoot) =>
        node.Coordinates.WindowToLocal(pointInRoot)
        ?? node.Coordinates.LocalPositionOf(root.Coordinates, pointInRoot)
        ?? pointInRoot;

    /// <summary>
    /// 先映射到节点本地坐标，再减去 pointer input 自己的 layout modifier 偏移，
    /// 得到它真正所在坐标空间里的位置。
    /// </summary>
    internal static Point ToEntryLocal(Node root, HitTestEntry entry, Point pointInRoot)
    {
        var local = ToNodeLocal(root, entry.Node, pointInRoot);
        return local.Offset(-entry.LocalOffset.X, -entry.LocalOffset.Y);
    }

    /// <summary>pointer input 看到的尺寸；旧路径没有记录空间尺寸时退回节点尺寸。</summary>
    internal static Size EntrySize(HitTestEntry entry) =>
        entry.LocalSize ?? entry.Node.Size;

    private static void DispatchCancelNode(HitTrackerNode node)
    {
        foreach (var child in node.Children.ToArray())
            DispatchCancelNode(child);

        node.Entry.PointerInputNode.OnCancelPointerInput();
    }

    private static bool MatchesAnyChange(HitTrackerNode node, PointerEvent pointerEvent)
    {
        if (node.PointerIds.Count == 0)
            return false;

        foreach (var change in pointerEvent.Changes)
        {
            if (node.PointerIds.Contains(change.Id))
                return true;
        }

        return false;
    }

    private static HitTrackerNode? Find(List<HitTrackerNode> nodes, PointerInputModifierNode pointerInputNode)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node.Entry.PointerInputNode, pointerInputNode))
                return node;
        }

        return null;
    }

    private static int CountNodes(HitTrackerNode node)
    {
        var count = 1;
        foreach (var child in node.Children.ToArray())
            count += CountNodes(child);
        return count;
    }
}

/// <summary>
/// 指针事件处理器。Compose 的 PointerInputEventProcessor：
/// Down 时保存路径，Move/Up 沿路径派发；hover 通过 Enter/Exit 合成事件完成。
/// </summary>
internal sealed class PointerInputEventProcessor
{
    private readonly IHitTester _hitTester;
    private readonly HitPathTracker _tracker = new();
    private readonly List<HitTestEntry> _hovered = new();
    private Point? _lastPointerPosition;

    /// <summary>
    /// 悬停准入过滤（宿主根注入）：返回 false 的节点不进入悬停合成（不发 Enter、已悬停的在下一次
    /// 合成时补发 Exit）。菜单类浮层打开期间宿主用它抑制底层元素悬停（见 CompositionRoot）。
    /// null 表示不设限。过滤只作用于悬停合成，按下/移动主派发不受影响。
    /// </summary>
    internal Func<Node, bool>? HoverAllowed { get; set; }

    public PointerInputEventProcessor(IHitTester? hitTester = null)
    {
        _hitTester = hitTester ?? new HitTester();
    }

    public HitTestContext Context { get; set; } = new();

    /// <summary>处理器当前是否捕获了一条按下路径。</summary>
    public bool HasPointerPath => !_tracker.IsEmpty;

    public bool Process(Node root, PointerEvent pointerEvent)
    {
        // 记住最后指针位置：静止光标下内容滚动/布局变化时靠 RefreshHover 重合成 hover（见方法注释）。
        if (pointerEvent.Changes.Count > 0 &&
            pointerEvent.Type is PointerEventType.Move or PointerEventType.Press or PointerEventType.Release or PointerEventType.Scroll)
        {
            _lastPointerPosition = pointerEvent.Position;
        }

        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                return ProcessPress(root, pointerEvent);

            case PointerEventType.Move:
                if (_tracker.IsEmpty)
                {
                    var result = UpdateHover(root, pointerEvent);
                    if (!result.HasHit)
                        return false;

                    // 无按压移动同样沿命中路径投递（Compose 语义：悬停中的节点逐位置收到 Move，
                    // 如滑杆按位置更新拇指悬停、滚动条更新箭头悬停）；查无命中时不投递。
                    var tracker = new HitPathTracker();
                    var ids = PointerIds(pointerEvent);
                    foreach (var path in result.Paths)
                        tracker.AddHitPath(path, ids);

                    var dispatched = tracker.Dispatch(pointerEvent, root);
                    return dispatched || (_hovered.Count > 0);
                }

                return _tracker.Dispatch(pointerEvent, root);

            case PointerEventType.Release:
                var released = _tracker.Dispatch(pointerEvent, root);
                _tracker.Clear();
                UpdateHover(root, pointerEvent);
                return released;

            case PointerEventType.Scroll:
                return ProcessScroll(root, pointerEvent);

            case PointerEventType.Cancel:
                _tracker.DispatchCancel();
                _tracker.Clear();
                ClearHover(root, pointerEvent);
                return true;

            case PointerEventType.Enter:
            case PointerEventType.Exit:
            case PointerEventType.Unknown:
            default:
                return false;
        }
    }

    private bool ProcessPress(Node root, PointerEvent pointerEvent)
    {
        var result = _hitTester.HitTest(root, pointerEvent.Position, Context);
        _tracker.Clear();

        foreach (var path in result.Paths)
            _tracker.AddHitPath(path, PointerIds(pointerEvent));

        UpdateFocusFromPress(root, result);
        return _tracker.Dispatch(pointerEvent, root);
    }

    /// <summary>
    /// 按下焦点归属（与 WinUI/Compose 一致）：命中路径最深处向上找首个可聚焦目标即聚焦它
    ///（滚动容器等祖先的可聚焦节点同样承接，点空白区域内容时焦点落到滚动容器而非无人认领）；
    /// 路径上无可聚焦者则清除本树焦点（点空白失焦）。无所有者注册的手动树跳过（由控件自理，如 TextBox）。
    /// </summary>
    private void UpdateFocusFromPress(Node root, HitTestResult result)
    {
        if (!FocusOwner.Registry.TryGetValue(root, out var owner))
            return;

        owner.RebuildTargets();

        if (result.Paths.Count > 0)
        {
            var path = result.Paths[0];
            for (var i = path.Count - 1; i >= 0; i--)
            {
                for (var node = path[i].Node; node is not null; node = node.Parent)
                {
                    if (node.Modifiers.Find<Focusable>() is not { } target)
                        continue;

                    // 点击落焦是来源：焦点框不亮（同目标再点中亦须熄灭键盘来源的框）。
                    using var originScope = owner.BeginOriginScope(FocusOrigin.Pointer);
                    if (owner.RequestFocus(target))
                        return;
                }
            }
        }

        owner.ClearFocus();
    }

    private bool ProcessScroll(Node root, PointerEvent pointerEvent)
    {
        if (!_tracker.IsEmpty)
        {
            if (Diag.Input.Enabled)
                Diag.Input.LogThrottled(DiagLevel.Info, "hover-skip-scroll", 500,
                    "hover-skip ProcessScroll capture path pos={X:F0},{Y:F0}", pointerEvent.Position.X, pointerEvent.Position.Y);
            return _tracker.Dispatch(pointerEvent, root);
        }

        var result = _hitTester.HitTest(root, pointerEvent.Position, Context);
        if (!result.HasHit)
            return false;

        var tracker = new HitPathTracker();
        foreach (var path in result.Paths)
            tracker.AddHitPath(path, PointerIds(pointerEvent));

        var dispatched = tracker.Dispatch(pointerEvent, root);
        // 滚轮改了滚动偏移：静止光标下的悬停项可能换了人，立即重合成（位置未变也按新命中路径纠正）。
        UpdateHover(root, pointerEvent);
        return dispatched;
    }

    /// <summary>
    /// 按最后已知指针位置重合成 hover（Enter/Exit 差分）：布局/滚动动画期间光标不动、内容在光标下流过时，
    /// 没有 Move 事件就永远不会再合成——宿主在每次布局（Arrange）后调用本方法纠正。
    /// 按下捕获路径进行中、触摸、位置未知时跳过。
    /// </summary>
    public void RefreshHover(Node root)
    {
        if (_lastPointerPosition is not { } position || !_tracker.IsEmpty || Context.IsTouchEvent)
        {
            if (Diag.Input.Enabled)
                Diag.Input.LogThrottled(DiagLevel.Info, "hover-skip-refresh", 500,
                    "hover-skip RefreshHover skipped pos={Pos} trackerEmpty={Empty} touch={Touch}",
                    _lastPointerPosition is { } p ? $"{p.X:F0},{p.Y:F0}" : "null",
                    _tracker.IsEmpty, Context.IsTouchEvent);
            return;
        }

        var change = new PointerInputChange(1, position, position, pressed: false, previousPressed: false);
        UpdateHover(root, new PointerEvent(PointerEventType.Move, new[] { change }));
    }

    private bool _hoverDispatching;

    private HitTestResult UpdateHover(Node root, PointerEvent pointerEvent)
    {
        // 触摸没有 hover；按下期间也不合成 Enter/Exit。
        if (Context.IsTouchEvent || pointerEvent.Changes.Count == 0)
            return new HitTestResult();

        // 重入保护：hover 处理者可能触发树同步（UpdateTree→RefreshHover 嵌套进来），
        // 嵌套的合成等外层完成即可——无条件嵌套会改正在枚举的 _hovered 直接崩溃。
        if (_hoverDispatching)
            return new HitTestResult();

        foreach (var change in pointerEvent.Changes)
        {
            if (change.Pressed)
                return new HitTestResult();
        }

        _hoverDispatching = true;
        try
        {
            var result = _hitTester.HitTest(root, pointerEvent.Position, Context);
            var next = new List<HitTestEntry>();
            foreach (var entry in result.Entries)
            {
                if (!Contains(next, entry.PointerInputNode) &&
                    (HoverAllowed is null || HoverAllowed(entry.Node)))
                    next.Add(entry);
            }

            // 快照迭代：处理者可能同步改树/状态，枚举源不可变才安全。
            var previousHovered = _hovered.ToArray();
            foreach (var previous in previousHovered)
            {
                if (!Contains(next, previous.PointerInputNode))
                    DispatchHover(root, previous, pointerEvent, PointerEventType.Exit);
            }

            foreach (var current in next)
            {
                if (!Contains(previousHovered, current.PointerInputNode))
                    DispatchHover(root, current, pointerEvent, PointerEventType.Enter);
            }

            _hovered.Clear();
            _hovered.AddRange(next);
            return result;
        }
        finally
        {
            _hoverDispatching = false;
        }
    }

    /// <summary>
    /// 指针离开宿主时只清 hover，不取消按下路径。按下路径由 capture / release 负责，
    /// 否则指针移出控件再移回来会丢失后续 Up。
    /// </summary>
    public bool ProcessExit(Node root, PointerEvent pointerEvent)
    {
        _lastPointerPosition = null;
        var hadHover = _hovered.Count > 0;
        ClearHover(root, pointerEvent);
        return hadHover;
    }

    private void ClearHover(Node root, PointerEvent pointerEvent)
    {
        foreach (var previous in _hovered.ToArray())
            DispatchHover(root, previous, pointerEvent, PointerEventType.Exit);

        _hovered.Clear();
    }

    private static void DispatchHover(
        Node root,
        HitTestEntry entry,
        PointerEvent pointerEvent,
        PointerEventType type)
    {
        // hover 事件同样要翻译成接收节点的本地坐标，并带上节点尺寸。
        var changes = new List<PointerInputChange>(pointerEvent.Changes.Count);
        foreach (var change in pointerEvent.Changes)
        {
            changes.Add(change.WithPositions(
                HitPathTracker.ToEntryLocal(root, entry, change.Position),
                HitPathTracker.ToEntryLocal(root, entry, change.PreviousPosition)));
        }

        var size = HitPathTracker.EntrySize(entry);
        if (Diag.Input.IsEnabled(DiagLevel.Verbose))
        {
            Diag.Input.LogVerbose(
                "hover {Type} node={Node} entrySize={W:F0}x{H:F0} at=({X:F0},{Y:F0})",
                type, entry.PointerInputNode.GetType().Name, size.Width, size.Height,
                pointerEvent.Position.X, pointerEvent.Position.Y);
        }

        var hoverEvent = pointerEvent.WithChanges(changes).WithType(type);
        entry.PointerInputNode.OnPointerEvent(hoverEvent, PointerEventPass.Initial, size);
        entry.PointerInputNode.OnPointerEvent(hoverEvent, PointerEventPass.Main, size);
        entry.PointerInputNode.OnPointerEvent(hoverEvent, PointerEventPass.Final, size);
    }

    private static bool Contains(IReadOnlyList<HitTestEntry> entries, PointerInputModifierNode node)
    {
        foreach (var candidate in entries)
        {
            if (ReferenceEquals(candidate.PointerInputNode, node))
                return true;
        }

        return false;
    }

    private static List<long> PointerIds(PointerEvent pointerEvent)
    {
        var ids = new List<long>(pointerEvent.Changes.Count);
        foreach (var change in pointerEvent.Changes)
        {
            if (!ids.Contains(change.Id))
                ids.Add(change.Id);
        }

        return ids;
    }
}

/// <summary>
/// 对外的指针路由门面。它只把平台事件交给 PointerInputEventProcessor，
/// 不再自己管理 hover/press/click。
/// </summary>
internal sealed class PointerRouter
{
    private readonly PointerInputEventProcessor _processor;
    private IPointerSource? _source;

    public PointerRouter(IHitTester? hitTester = null)
    {
        _processor = new PointerInputEventProcessor(hitTester);
    }

    public Node? Root { get; set; }

    public bool HasPointerPath => _processor.HasPointerPath;

    public PointerInputEventProcessor Processor => _processor;

    public void Attach(IPointerSource source)
    {
        Detach(_source);
        _source = source;
        if (_source != null)
            _source.PointerEvent += OnSourcePointerEvent;
    }

    public void Detach(IPointerSource? source)
    {
        if (source != null)
            source.PointerEvent -= OnSourcePointerEvent;

        if (ReferenceEquals(_source, source))
            _source = null;
    }

    private void OnSourcePointerEvent(PointerEvent pointerEvent) => Dispatch(pointerEvent);

    public bool Dispatch(PointerEvent pointerEvent) =>
        Root != null && _processor.Process(Root, pointerEvent);

    public bool Move(Point position, Point previousPosition = default, long pointerId = 1) =>
        Dispatch(Single(PointerEventType.Move, position, previousPosition, pointerId));

    public bool Down(Point position, Point previousPosition = default, long pointerId = 1) =>
        Dispatch(Single(PointerEventType.Press, position, previousPosition, pointerId, pressed: true));

    public bool Up(Point position, Point previousPosition = default, long pointerId = 1) =>
        Dispatch(Single(PointerEventType.Release, position, previousPosition, pointerId));

    public bool Cancel(Point position = default, long pointerId = 1) =>
        Dispatch(Single(PointerEventType.Cancel, position, position, pointerId));

    public bool Scroll(Point position, double deltaX, double deltaY, long pointerId = 1) =>
        Dispatch(new PointerEvent(
            PointerEventType.Scroll,
            new[]
            {
                new PointerInputChange(
                    pointerId,
                    position,
                    position,
                    pressed: false,
                    previousPressed: false,
                    new Point(deltaX, deltaY)),
            }));

    private static PointerEvent Single(
        PointerEventType type,
        Point position,
        Point previousPosition,
        long pointerId,
        bool pressed = false) =>
        new(
            type,
            new[]
            {
                new PointerInputChange(pointerId, position, previousPosition, pressed, previousPressed: false),
            });
}
