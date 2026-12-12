using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>焦点移动方向。对应 Compose 的 <c>FocusDirection</c>。</summary>
public enum FocusDirection
{
    Next,
    Previous,
    Up,
    Down,
    Left,
    Right,

    /// <summary>进入当前节点的子焦点树。对应 Compose 的 <c>Enter</c>。</summary>
    In,

    /// <summary>退到当前节点的父焦点树。对应 Compose 的 <c>Exit</c>。</summary>
    Out,
}

/// <summary>
/// 一个焦点目标的四种状态。对应 Compose 的 <c>FocusState</c>。
/// 只有 <see cref="Active"/> 是真正持有键盘焦点的目标；<see cref="ActiveParent"/>
/// 表示它位于焦点路径上，但不是最终目标。
/// </summary>
public enum FocusState
{
    Inactive,
    Active,
    ActiveParent,
    Captured,
}

/// <summary>焦点落到目标的途径（对标 WinUI FocusState 的 Keyboard/Pointer/Programmatic 子类）：
/// 只有 <see cref="Keyboard"/> 来源才绘制焦点框，其余来源只改变逻辑焦点。</summary>
internal enum FocusOrigin
{
    /// <summary>编程式请求（RequestFocus、开窗夺焦、恢复存档等默认来源）。</summary>
    Programmatic,

    /// <summary>指针按下命中（点击落焦）。</summary>
    Pointer,

    /// <summary>键盘遍历/键盘派发中移动（Tab、方向键、菜单上下键等）。</summary>
    Keyboard,
}

/// <summary>键盘按键。这里是 Compose <c>Key</c> 的常用子集，后续可按需扩充。</summary>
public enum Key
{
    Unknown = 0,
    Tab,
    Enter,
    Escape,
    Space,
    Backspace,
    Delete,
    Home,
    End,
    PageUp,
    PageDown,
    Left,
    Right,
    Up,
    Down,
}

/// <summary>键盘事件类型。对应 Compose 的 <c>KeyEventType</c>。</summary>
public enum KeyEventType
{
    KeyDown,
    KeyUp,
}

/// <summary>
/// 键盘事件的两趟派发。对应 Compose 的 <c>KeyEventPass</c>：
/// Initial 从根到焦点节点，Main 从焦点节点回到根。
/// </summary>
public enum KeyEventPass
{
    Initial,
    Main,
}

/// <summary>一次键盘事件。对应 Compose 的 <c>KeyEvent</c>。</summary>
public sealed class KeyEvent
{
    public KeyEvent(
        Key key,
        KeyEventType type,
        KeyboardModifiers modifiers = KeyboardModifiers.None,
        string? text = null,
        string? symbol = null)
    {
        Key = key;
        Type = type;
        Modifiers = modifiers;
        Text = text;
        Symbol = symbol;
    }

    public Key Key { get; }

    public KeyEventType Type { get; }

    public KeyboardModifiers Modifiers { get; }

    /// <summary>可打印文本；组合键输入时由平台填入。</summary>
    public string? Text { get; }

    /// <summary>按键符号（如 "a"/"A"/"1"；文本提交走 Text，本字段供 Ctrl 组合键识别）。</summary>
    public string? Symbol { get; }

    public bool IsShiftPressed => (Modifiers & KeyboardModifiers.Shift) != 0;

    public bool IsCtrlPressed => (Modifiers & KeyboardModifiers.Ctrl) != 0;

    public bool IsAltPressed => (Modifiers & KeyboardModifiers.Alt) != 0;

    public bool IsMetaPressed => (Modifiers & KeyboardModifiers.Meta) != 0;
}

/// <summary>
/// 参与键盘两趟派发的 modifier。对应 Compose 的 <c>KeyInputModifierNode</c>。
/// 只有位于活动焦点路径上的节点会收到事件。
/// </summary>
public abstract class KeyInputModifierNode : ModifierNode
{
    /// <summary>返回 true 表示事件已消费，后续节点和默认处理都不再执行。</summary>
    public virtual bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass) => false;
}

/// <summary>
/// 焦点属性。对应 Compose 的 <c>FocusProperties</c>。
///
/// 它只描述“这个焦点目标想怎么参与焦点搜索”，不持有焦点本身：
/// <list type="bullet">
/// <item><see cref="CanFocus"/> 对应 <c>canFocus</c>；</item>
/// <item><see cref="Next"/> / <see cref="Previous"/> / <see cref="Up"/> 等对应同名属性，
/// 值为 <see cref="FocusRequester.Default"/> 时沿用默认搜索，为
/// <see cref="FocusRequester.Cancel"/> 时阻止该方向继续移动；</item>
/// <item><see cref="Enter"/> / <see cref="Exit"/> 对应 Compose 已弃用的
/// <c>enter</c> / <c>exit</c> lambda，接收触发方向并返回目标句柄。</item>
/// </list>
///
/// 默认值就是“什么都不改”：可聚焦、所有方向走默认搜索。
/// </summary>
public sealed class FocusProperties
{
    public bool CanFocus { get; set; } = true;

    public FocusRequester Next { get; set; } = FocusRequester.Default;

    public FocusRequester Previous { get; set; } = FocusRequester.Default;

    public FocusRequester Up { get; set; } = FocusRequester.Default;

    public FocusRequester Down { get; set; } = FocusRequester.Default;

    public FocusRequester Left { get; set; } = FocusRequester.Default;

    public FocusRequester Right { get; set; } = FocusRequester.Default;

    /// <summary>进入子焦点树时的自定义目标；null 表示默认行为。</summary>
    public Func<FocusDirection, FocusRequester>? Enter { get; set; }

    /// <summary>退出当前焦点树时的自定义目标；null 表示默认行为。</summary>
    public Func<FocusDirection, FocusRequester>? Exit { get; set; }
}

/// <summary>
/// 焦点请求句柄。对应 Compose 的 <c>FocusRequester</c>。
///
/// 两种绑定方式：
/// <list type="bullet">
/// <item>直接指向一个 <see cref="Focusable"/>（命令式代码和 <see cref="Focusable.Requester"/> 使用）；</item>
/// <item>通过 <see cref="FocusRequesterModifierNode"/> 绑到某个节点的子树，请求时找子树里
/// 第一个可聚焦目标（声明层使用）。</item>
/// </list>
///
/// <see cref="Default"/> 和 <see cref="Cancel"/> 是 <see cref="FocusProperties"/> 里的占位值，
/// 不能直接调用 <see cref="RequestFocus"/>，和 Compose 的 <c>check</c> 一致。
/// </summary>
public sealed class FocusRequester
{
    private readonly List<FocusRequesterModifierNode> _nodes = new();

    public FocusRequester(Focusable? target = null) => Target = target;

    /// <summary>默认句柄：表示“这个方向沿用默认焦点搜索”。</summary>
    public static FocusRequester Default { get; } = new();

    /// <summary>取消句柄：表示“阻止这个方向的焦点移动”。</summary>
    public static FocusRequester Cancel { get; } = new();

    public Focusable? Target { get; set; }

    internal void AddNode(FocusRequesterModifierNode node)
    {
        if (!_nodes.Contains(node))
            _nodes.Add(node);
    }

    internal void RemoveNode(FocusRequesterModifierNode node) => _nodes.Remove(node);

    /// <summary>请求焦点；返回 true 表示至少一个绑定目标接受了请求。</summary>
    public bool RequestFocus()
    {
        if (ReferenceEquals(this, Default) || ReferenceEquals(this, Cancel))
        {
            throw new InvalidOperationException(
                "FocusRequester.Default/Cancel 是占位句柄，不能直接请求焦点。");
        }

        if (Target is not null)
            return Target.RequestFocus();

        foreach (var node in _nodes)
        {
            if (node.RequestFocus())
                return true;
        }

        return false;
    }
}

/// <summary>
/// 一次焦点事务。对应 Compose 的 <c>FocusTransaction</c>。
///
/// 事务把一次操作里的多次焦点变化合并到提交时：只派发最终的
/// <see cref="FocusOwner.FocusChanged"/> 和焦点事件，避免中间状态被观察到。
/// 每次 <see cref="FocusOwner.RequestFocus(Node)"/> 等公开操作都会自动开一个事务；
/// 需要把多步操作合并时，可以显式 <c>using var tx = owner.BeginTransaction();</c>。
/// </summary>
public sealed class FocusTransaction : IDisposable
{
    private readonly FocusOwner _owner;

    internal FocusTransaction(FocusOwner owner) => _owner = owner;

    internal bool IsCompleted { get; set; }

    public void Commit() => _owner.EndTransaction(this);

    public void Dispose() => Commit();
}

/// <summary>
/// 焦点树的所有者。对应 Compose 的 <c>FocusOwner</c>。
///
/// 职责：
/// <list type="bullet">
/// <item>从根节点收集所有 <see cref="Focusable"/>，建立活动焦点路径；</item>
/// <item>处理 <see cref="RequestFocus(Focusable)"/> / <see cref="MoveFocus"/> / <see cref="ClearFocus"/>；</item>
/// <item>读取 <see cref="FocusPropertiesModifierNode"/> 的覆盖，处理方向跳转和 <c>canFocus</c>；</item>
/// <item>用 <see cref="FocusGroupNode"/> 做组优先的二维搜索；</item>
/// <item>维护每个焦点目标的 <see cref="FocusState"/> 和焦点变化回调；</item>
/// <item>在事务提交时派发 <see cref="FocusEventModifierNode"/> 的聚合状态；</item>
/// <item>把键盘事件沿焦点路径做 Initial / Main 两趟派发；</item>
/// <item>默认处理 Tab / Shift+Tab 的焦点移动。</item>
/// </list>
///
/// 焦点路径按节点父子关系生成，包含路径上所有节点（即使它们没有焦点目标），
/// 因此祖先节点上的 <see cref="KeyInputModifierNode"/> 也能收到键盘事件。
/// </summary>
internal sealed class FocusOwner
{
    /// <summary>树根 → 所有者注册表（弱表）：刚物化的焦点目标（虚拟列表窗口同步在量测期发生）
    /// 尚未被扫描到时，<see cref="Focusable.RequestFocus"/> 靠它找到本树所有者并刷新目标表重试。</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node, FocusOwner> Registry = new();

    private readonly Node _root;
    private readonly List<Focusable> _targets = new();
    private int _transactionDepth;
    private bool _commitPending;
    private Focusable? _notifiedFocus;

    public FocusOwner(Node root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        Registry.Remove(root);
        Registry.Add(root, this);
        RebuildTargets();
    }

    /// <summary>当前真正持有焦点的目标；没有焦点时为 null。</summary>
    public Focusable? Focused { get; private set; }

    public Node? FocusedNode => Focused?.Host;

    public bool HasFocus => Focused is not null;

    /// <summary>
    /// 焦点目标变化时触发；参数是新目标，没有焦点时为 null。
    /// 语义树等派生状态可以订阅它，避免每次轮询焦点。
    /// 事件在事务提交时派发，因此一次操作里只看到最终目标。
    /// </summary>
    public event Action<Focusable?>? FocusChanged;

    /// <summary>当前活动焦点路径，根在前、焦点目标在后。</summary>
    public IReadOnlyList<Node> ActiveFocusPath
    {
        get
        {
            if (Focused?.Host is not { } node)
                return Array.Empty<Node>();

            return BuildPath(node) ?? (IReadOnlyList<Node>)Array.Empty<Node>();
        }
    }

    /// <summary>开始一个焦点事务；最外层事务提交时才真正派发事件。</summary>
    public FocusTransaction BeginTransaction()
    {
        _transactionDepth++;
        return new FocusTransaction(this);
    }

    /// <summary>当前在途落焦的来源（无范围时为编程式）；<see cref="SetFocus"/> 落焦时读它决定是否亮焦点框。</summary>
    private FocusOrigin _origin = FocusOrigin.Programmatic;

    /// <summary>在一个操作范围内把在途落焦来源钉为给定值（键盘遍历/键盘派发钉 Keyboard、指针按下钉 Pointer）。</summary>
    internal OriginScope BeginOriginScope(FocusOrigin origin)
    {
        var previous = _origin;
        _origin = origin;
        return new OriginScope(this, previous);
    }

    internal readonly struct OriginScope : IDisposable
    {
        private readonly FocusOwner? _owner;
        private readonly FocusOrigin _previous;

        internal OriginScope(FocusOwner owner, FocusOrigin previous)
        {
            _owner = owner;
            _previous = previous;
        }

        public void Dispose()
        {
            if (_owner is not null)
                _owner._origin = _previous;
        }
    }

    /// <summary>请求把焦点给某个节点的第一个焦点目标。</summary>
    public bool RequestFocus(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        using var transaction = BeginTransaction();
        RebuildTargets();

        foreach (var target in _targets)
        {
            if (ReferenceEquals(target.Host, node) && CanFocus(target))
                return SetFocus(target);
        }

        return false;
    }

    /// <summary>请求把焦点给指定目标；目标必须仍在当前焦点树里。</summary>
    public bool RequestFocus(Focusable target)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var transaction = BeginTransaction();
        RebuildTargets();

        if (!CanFocus(target) || !_targets.Contains(target))
            return false;

        return SetFocus(target);
    }

    /// <summary>清除焦点，所有焦点目标回到 <see cref="FocusState.Inactive"/>。</summary>
    public void ClearFocus()
    {
        using var transaction = BeginTransaction();
        RebuildTargets();
        ClearFocusCore();
    }

    /// <summary>离开焦点域（宿主失焦/Tab 遍历出本框架）时存下当前焦点，供返回时恢复（Compose FocusRestorer 语义）。</summary>
    private Focusable? _savedFocus;

    internal void SaveFocusForRestore() => _savedFocus = Focused;

    /// <summary>返回焦点域时恢复存下的焦点（仍存活且可聚焦才恢复；已有焦点时不越权）。
    /// <paramref name="origin"/> 为渲染层按导航方式换算的来源（Tab/方向键回来时为键盘）。</summary>
    public bool RestoreSavedFocus(FocusOrigin origin = FocusOrigin.Programmatic)
    {
        if (Focused is not null)
            return true;

        var saved = _savedFocus;
        _savedFocus = null;
        if (saved is null)
            return false;

        using var transaction = BeginTransaction();
        using var originScope = BeginOriginScope(origin);
        RebuildTargets();
        return _targets.Contains(saved) && CanFocus(saved) && SetFocus(saved);
    }

    /// <summary>
    /// 按方向移动焦点。Next/Previous 使用 TabIndex 后文档顺序（稳定排序），
    /// Up/Down/Left/Right 使用已摆放节点的几何中心并优先留在当前焦点组，
    /// In/Out 进入子焦点树或退回父焦点树。
    ///
    /// 移动前会读取当前目标的 <see cref="FocusProperties"/>；自定义目标优先于默认搜索，
    /// <see cref="FocusRequester.Cancel"/> 会直接阻止该方向。
    /// </summary>
    public bool MoveFocus(FocusDirection direction)
    {
        // 遍历即键盘导航：范围内的落焦（默认搜索与 FocusProperties 自定义目标）都是键盘来源。
        using var originScope = BeginOriginScope(FocusOrigin.Keyboard);
        return MoveFocusCore(direction);
    }

    bool MoveFocusCore(FocusDirection direction)
    {
        using var transaction = BeginTransaction();
        RebuildTargets();

        var ordered = _targets
            .Where(target => target.IsTabStop && CanFocus(target) && target.Host is { IsPlaced: true })
            .OrderBy(target => target.TabIndex)
            .ToList();

        if (Focused is null)
        {
            if (ordered.Count == 0)
                return false;

            return direction switch
            {
                FocusDirection.Previous => SetFocus(ordered[^1]),
                FocusDirection.Out => false,
                _ => SetFocus(ordered[0]),
            };
        }

        // 先看当前目标的 FocusProperties 是否覆盖了这个方向。
        if (TryMoveByProperties(direction) is { } overridden)
            return overridden;

        if (ordered.Count == 0)
            return false;

        if (direction is FocusDirection.Next or FocusDirection.Previous)
            return MoveLinear(ordered, direction == FocusDirection.Next);

        if (direction is FocusDirection.In or FocusDirection.Out)
            return MoveInOut(direction == FocusDirection.In);

        return MoveDirectional(ordered, direction);
    }

    /// <summary>
    /// 派发键盘事件。Initial 从根到焦点节点，Main 从焦点节点回到根；
    /// 任一节点消费后立即停止。未消费的 Tab 键按下会触发焦点移动。
    /// </summary>
    public bool DispatchKeyEvent(KeyEvent keyEvent)
    {
        // 键盘派发期间的任何落焦（Tab 默认移动、菜单上下键、陷阱循环等）都是键盘来源。
        using var originScope = BeginOriginScope(FocusOrigin.Keyboard);
        return DispatchKeyEventCore(keyEvent);
    }

    bool DispatchKeyEventCore(KeyEvent keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);

        if (Focused?.Host is not { } focusedNode)
        {
            return keyEvent is { Type: KeyEventType.KeyDown, Key: Key.Tab } &&
                   MoveFocus(keyEvent.IsShiftPressed
                       ? FocusDirection.Previous
                       : FocusDirection.Next);
        }

        var path = BuildPath(focusedNode);
        if (path is null)
            return false;

        foreach (var node in path)
        {
            if (DispatchToNode(node, keyEvent, KeyEventPass.Initial))
                return true;
        }

        for (var i = path.Count - 1; i >= 0; i--)
        {
            if (DispatchToNode(path[i], keyEvent, KeyEventPass.Main))
                return true;
        }

        return keyEvent is { Type: KeyEventType.KeyDown, Key: Key.Tab } &&
               MoveFocus(keyEvent.IsShiftPressed
                   ? FocusDirection.Previous
                   : FocusDirection.Next);
    }

    internal void EndTransaction(FocusTransaction transaction)
    {
        if (transaction.IsCompleted)
            return;

        transaction.IsCompleted = true;
        if (_transactionDepth <= 0)
            return;

        _transactionDepth--;
        if (_transactionDepth == 0)
            Commit();
    }

    private void Commit()
    {
        if (!_commitPending)
            return;

        _commitPending = false;

        if (!ReferenceEquals(_notifiedFocus, Focused))
        {
            _notifiedFocus = Focused;
            FocusChanged?.Invoke(Focused);
        }

        // 聚合焦点事件按已知树根逐棵派发（宿主树 + 各展开的弹窗树）。
        foreach (var root in _knownRoots.ToArray())
            DispatchFocusEvents(root);
    }

    internal void RebuildTargets()
    {
        var previous = _targets.ToArray();
        foreach (var target in previous)
        {
            if (ReferenceEquals(target.Owner, this))
                target.Owner = null;
        }

        _targets.Clear();
        _collectingRoots.Clear();
        _knownRoots.Clear();
        _knownRoots.Add(_root);
        CollectTargets(_root);

        // 已经从树里移除的目标也要复位，否则会停留在旧的 Active/ActiveParent。
        foreach (var target in previous)
        {
            if (!_targets.Contains(target))
                target.SetFocusState(FocusState.Inactive);
        }

        // 焦点目标被移除、隐藏、改成不可聚焦，或 focusProperties.canFocus = false 后旧焦点自动失效。
        if (Focused is not null && (!CanFocus(Focused) || !_targets.Contains(Focused)))
            ClearFocusCore();
    }

    private void ClearFocusCore()
    {
        var hadFocus = Focused is not null;

        foreach (var target in _targets)
            target.SetFocusState(FocusState.Inactive);

        Focused = null;

        if (hadFocus)
            _commitPending = true;
    }

    /// <summary>本轮收集已展开过的弹窗子树根（防内容图环/重复展开）。</summary>
    private readonly HashSet<Node> _collectingRoots = new();

    private void CollectTargets(Node node)
    {
        if (!node.IsVisible)
            return;

        foreach (var modifier in node.Modifiers)
        {
            if (modifier is Focusable focusable)
            {
                focusable.Owner = this;
                _targets.Add(focusable);
            }
        }

        // 统一所有者扩展（多树单焦点）：打开中的浮层内容树在其锚点处展开进遍历——
        // Tab 序为宿主文档序，锚点后紧跟其弹窗内目标；弹窗树共用本所有者实例（见 CompositionRoot 共享接线）。
        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { HasContent: true } anchor &&
            _collectingRoots.Add(anchor.ContentRoot))
        {
            _knownRoots.Add(anchor.ContentRoot);
            CollectTargets(anchor.ContentRoot);
        }

        foreach (var child in node.Children)
            CollectTargets(child);
    }

    private bool SetFocus(Focusable target)
    {
        if (target.Host is not { } targetNode)
            return false;

        var path = BuildPath(targetNode);
        if (path is null)
            return false;

        // 焦点没有变化时不重复发事件，避免无谓的语义树刷新；仅来源变化时同步键盘焦点标记
        //（如已键盘聚焦的元素被鼠标再次点中，焦点框须熄灭；反之亦然）。
        if (ReferenceEquals(Focused, target))
        {
            var keyboardFocused = _origin == FocusOrigin.Keyboard;
            if (target.IsKeyboardFocused != keyboardFocused)
            {
                target.SetKeyboardFocused(keyboardFocused);
                for (var node = targetNode; node is not null; node = node.Parent)
                    node.InvalidateDraw();
            }

            return true;
        }

        Focused = target;
        _commitPending = true;

        var pathNodes = new HashSet<Node>(path);
        foreach (var candidate in _targets)
        {
            if (candidate.Host is not { } host || !pathNodes.Contains(host))
                candidate.SetFocusState(FocusState.Inactive);
        }

        foreach (var node in path)
        {
            foreach (var modifier in node.Modifiers)
            {
                if (modifier is Focusable focusable)
                {
                    focusable.SetFocusState(ReferenceEquals(focusable, target)
                        ? FocusState.Active
                        : FocusState.ActiveParent,
                    keyboardFocused: ReferenceEquals(focusable, target) && _origin == FocusOrigin.Keyboard);
                }
            }
        }

        // BringIntoViewOnFocusChange（对标 Compose）：焦点落点不在可视区时沿祖先滚动链最小滚动带入视口。
        // 目标尚未摆放（刚物化、未排列）时坐标无意义，跳过本趟（后续 arrange 后再次落焦自会校正）。
        if (targetNode.Coordinates.IsAttached)
            ScrollBehavior.BringIntoViewNode(targetNode, null, ScrollAlignment.Minimal, ScrollAlignment.Minimal);

        return true;
    }

    /// <summary>
    /// 读取当前目标的 <see cref="FocusProperties"/> 并执行方向覆盖。
    /// 返回 null 表示“没有覆盖，走默认搜索”；true/false 表示已经处理完。
    /// </summary>
    private bool? TryMoveByProperties(FocusDirection direction)
    {
        if (Focused?.Host is not { } focusedNode)
            return null;

        var properties = GetEffectiveProperties(focusedNode);

        if (direction is FocusDirection.In or FocusDirection.Out)
        {
            var selector = direction == FocusDirection.In
                ? properties.Enter
                : properties.Exit;

            if (selector is null)
                return null;

            return ResolveRequester(selector(direction));
        }

        var requester = direction switch
        {
            FocusDirection.Next => properties.Next,
            FocusDirection.Previous => properties.Previous,
            FocusDirection.Up => properties.Up,
            FocusDirection.Down => properties.Down,
            FocusDirection.Left => properties.Left,
            FocusDirection.Right => properties.Right,
            _ => FocusRequester.Default,
        };

        return ResolveRequester(requester);
    }

    private static bool? ResolveRequester(FocusRequester requester)
    {
        if (ReferenceEquals(requester, FocusRequester.Default))
            return null;

        if (ReferenceEquals(requester, FocusRequester.Cancel))
            return false;

        // 自定义目标失败时不回退默认搜索，和 Compose 的自定义焦点顺序一致。
        return requester.RequestFocus();
    }

    /// <summary>
    /// 计算某个焦点目标的有效属性。沿目标向上收集
    /// <see cref="FocusPropertiesModifierNode"/>，外层覆盖内层。
    ///
    /// Compose 只把属性作用到“第一个焦点目标子节点”；这里用
    /// <see cref="FirstFocusTargetNode"/> 做同样的过滤，避免同一组属性误作用到多个兄弟目标。
    /// </summary>
    private FocusProperties GetEffectiveProperties(Node targetNode)
    {
        var properties = new FocusProperties();

        for (var node = targetNode; node is not null; node = node.Parent)
        {
            if (!ReferenceEquals(FirstFocusTargetNode(node), targetNode))
                continue;

            // 同一节点内后加的 modifier 在内层，先应用；外层的覆盖内层的。
            for (var i = node.Modifiers.Count - 1; i >= 0; i--)
            {
                if (node.Modifiers[i] is FocusPropertiesModifierNode modifier)
                    modifier.ApplyFocusProperties(properties);
            }
        }

        return properties;
    }

    private bool CanFocus(Focusable target)
    {
        if (!target.CanFocus)
            return false;

        if (target.Host is not { IsVisible: true } host)
            return false;

        return GetEffectiveProperties(host).CanFocus;
    }

    private static Node? FirstFocusTargetNode(Node node)
    {
        if (!node.IsVisible)
            return null;

        foreach (var modifier in node.Modifiers)
        {
            if (modifier is Focusable)
                return node;
        }

        foreach (var child in node.Children)
        {
            var found = FirstFocusTargetNode(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    private bool MoveLinear(IReadOnlyList<Focusable> ordered, bool next)
    {
        var index = -1;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ReferenceEquals(ordered[i], Focused))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return SetFocus(next ? ordered[0] : ordered[^1]);

        var targetIndex = next ? index + 1 : index - 1;
        if (targetIndex < 0 || targetIndex >= ordered.Count)
            return false;

        return SetFocus(ordered[targetIndex]);
    }

    private bool MoveDirectional(IReadOnlyList<Focusable> candidates, FocusDirection direction)
    {
        if (Focused?.Host is not { IsPlaced: true } current)
            return false;

        var currentGroup = NearestGroupAncestor(current);

        // 先只在同一焦点组内找，找不到再放开到整棵树，对应 Compose 的组优先遍历。
        // 当前目标不在任何组里时不做组过滤，所有候选一视同仁。
        var best = FindDirectional(
            candidates,
            current,
            direction,
            currentGroup,
            sameGroupOnly: currentGroup is not null);

        if (best is null && currentGroup is not null)
            best = FindDirectional(candidates, current, direction, currentGroup, sameGroupOnly: false);

        return best is not null && SetFocus(best);
    }

    private static Focusable? FindDirectional(
        IReadOnlyList<Focusable> candidates,
        Node current,
        FocusDirection direction,
        Node? currentGroup,
        bool sameGroupOnly)
    {
        var currentCenter = Center(current.Bounds);
        Focusable? best = null;
        var bestScore = double.PositiveInfinity;

        foreach (var candidate in candidates)
        {
            if (candidate.Host is not { IsPlaced: true } node)
                continue;

            if (sameGroupOnly &&
                !ReferenceEquals(NearestGroupAncestor(node), currentGroup))
            {
                continue;
            }

            var center = Center(node.Bounds);
            var dx = center.X - currentCenter.X;
            var dy = center.Y - currentCenter.Y;

            double primary;
            double secondary;
            switch (direction)
            {
                case FocusDirection.Left when dx < 0:
                    primary = -dx;
                    secondary = Math.Abs(dy);
                    break;
                case FocusDirection.Right when dx > 0:
                    primary = dx;
                    secondary = Math.Abs(dy);
                    break;
                case FocusDirection.Up when dy < 0:
                    primary = -dy;
                    secondary = Math.Abs(dx);
                    break;
                case FocusDirection.Down when dy > 0:
                    primary = dy;
                    secondary = Math.Abs(dx);
                    break;
                default:
                    continue;
            }

            // 主方向距离优先，次方向距离作为惩罚，避免选中斜远处的节点。
            var score = primary + secondary * 2;
            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    private bool MoveInOut(bool intoChildren)
    {
        if (Focused?.Host is not { } focusedNode)
            return false;

        if (intoChildren)
        {
            var descendant = FirstFocusableInSubtree(focusedNode, skip: focusedNode);
            return descendant is not null && SetFocus(descendant);
        }

        for (var parent = focusedNode.Parent; parent is not null; parent = parent.Parent)
        {
            foreach (var modifier in parent.Modifiers)
            {
                if (modifier is Focusable focusable && CanFocus(focusable))
                    return SetFocus(focusable);
            }
        }

        return false;
    }

    private Focusable? FirstFocusableInSubtree(Node root, Node? skip)
    {
        if (!root.IsVisible)
            return null;

        if (!ReferenceEquals(root, skip))
        {
            foreach (var modifier in root.Modifiers)
            {
                if (modifier is Focusable focusable && CanFocus(focusable))
                    return focusable;
            }
        }

        foreach (var child in root.Children)
        {
            var found = FirstFocusableInSubtree(child, skip);
            if (found is not null)
                return found;
        }

        return null;
    }

    private static bool DispatchToNode(Node node, KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass == KeyEventPass.Initial)
        {
            foreach (var modifier in node.Modifiers)
            {
                if (modifier is KeyInputModifierNode keyInput &&
                    keyInput.OnKeyEvent(keyEvent, pass))
                {
                    return true;
                }
            }

            return false;
        }

        var inputs = new List<KeyInputModifierNode>();
        foreach (var modifier in node.Modifiers)
        {
            if (modifier is KeyInputModifierNode keyInput)
                inputs.Add(keyInput);
        }

        for (var i = inputs.Count - 1; i >= 0; i--)
        {
            if (inputs[i].OnKeyEvent(keyEvent, pass))
                return true;
        }

        return false;
    }

    /// <summary>本所有者已知树根集（宿主根 + 已展开的弹窗子树根）：跨树统一所有者的路径合法终点。</summary>
    private readonly HashSet<Node> _knownRoots = new();

    private List<Node>? BuildPath(Node node)
    {
        var path = new List<Node>();
        for (Node? current = node; current is not null; current = current.Parent)
            path.Add(current);

        // 路径终点须是本所有者收集过的树根（宿主根或某个已展开弹窗树的根）——
        // 弹窗内目标的路径到其内容根为止，不再向上跨树（键分发在其树内完成）。
        if (path.Count == 0 || !_knownRoots.Contains(path[^1]))
            return null;

        path.Reverse();
        return path;
    }

    /// <summary>最近的焦点组祖先；当前节点自己不算，和 Compose 的组边界一致。</summary>
    private static Node? NearestGroupAncestor(Node node)
    {
        for (var parent = node.Parent; parent is not null; parent = parent.Parent)
        {
            if (HasFocusGroup(parent))
                return parent;
        }

        return null;
    }

    private static bool HasFocusGroup(Node node)
    {
        foreach (var modifier in node.Modifiers)
        {
            if (modifier is FocusGroupNode)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 派发焦点事件。每个 <see cref="FocusEventModifierNode"/> 只在自己的聚合状态变化时
    /// 收到一次通知；聚合状态取自己或子树里第一个非 Inactive 的焦点目标。
    /// </summary>
    private static void DispatchFocusEvents(Node node)
    {
        var state = AggregateFocusState(node);

        foreach (var modifier in node.Modifiers)
        {
            if (modifier is FocusEventModifierNode focusEvent &&
                focusEvent.LastDispatchedState != state)
            {
                focusEvent.LastDispatchedState = state;
                focusEvent.OnFocusEvent(state);
            }
        }

        foreach (var child in node.Children)
            DispatchFocusEvents(child);
    }

    private static FocusState AggregateFocusState(Node node)
    {
        foreach (var modifier in node.Modifiers)
        {
            if (modifier is Focusable focusable && focusable.FocusState != FocusState.Inactive)
                return focusable.FocusState;
        }

        foreach (var child in node.Children)
        {
            var state = AggregateFocusState(child);
            if (state != FocusState.Inactive)
                return state;
        }

        return FocusState.Inactive;
    }

    private static Point Center(Rect rect) =>
        new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
}
