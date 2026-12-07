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

    /// <summary>进入当前节点的子焦点树。</summary>
    In,

    /// <summary>退到当前节点的父焦点树。</summary>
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
        string? text = null)
    {
        Key = key;
        Type = type;
        Modifiers = modifiers;
        Text = text;
    }

    public Key Key { get; }

    public KeyEventType Type { get; }

    public KeyboardModifiers Modifiers { get; }

    /// <summary>可打印文本；组合键输入时由平台填入。</summary>
    public string? Text { get; }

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
/// 焦点请求句柄。对应 Compose 的 <c>FocusRequester</c>。
///
/// 它只是目标 <see cref="Focusable"/> 的引用；真正的焦点树归
/// <see cref="FocusOwner"/> 管理。声明式绑定还没有独立的 requester modifier，
/// 当前可以直接从运行时 <see cref="Focusable.Requester"/> 取得。
/// </summary>
public sealed class FocusRequester
{
    public FocusRequester(Focusable? target = null) => Target = target;

    public Focusable? Target { get; set; }

    public bool RequestFocus() => Target?.RequestFocus() == true;
}

/// <summary>
/// 焦点树的所有者。对应 Compose 的 <c>FocusOwner</c>。
///
/// 职责：
/// <list type="bullet">
/// <item>从根节点收集所有 <see cref="Focusable"/>，建立活动焦点路径；</item>
/// <item>处理 <see cref="RequestFocus(Focusable)"/> / <see cref="MoveFocus"/> / <see cref="ClearFocus"/>；</item>
/// <item>维护每个焦点目标的 <see cref="FocusState"/> 和焦点变化回调；</item>
/// <item>把键盘事件沿焦点路径做 Initial / Main 两趟派发；</item>
/// <item>默认处理 Tab / Shift+Tab 的焦点移动。</item>
/// </list>
///
/// 焦点路径按节点父子关系生成，包含路径上所有节点（即使它们没有焦点目标），
/// 因此祖先节点上的 <see cref="KeyInputModifierNode"/> 也能收到键盘事件。
/// </summary>
public sealed class FocusOwner
{
    private readonly Node _root;
    private readonly List<Focusable> _targets = new();

    public FocusOwner(Node root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        RebuildTargets();
    }

    /// <summary>当前真正持有焦点的目标；没有焦点时为 null。</summary>
    public Focusable? Focused { get; private set; }

    public Node? FocusedNode => Focused?.Host;

    public bool HasFocus => Focused is not null;

    /// <summary>
    /// 焦点目标变化时触发；参数是新目标，没有焦点时为 null。
    /// 语义树等派生状态可以订阅它，避免每次轮询焦点。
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

    /// <summary>请求把焦点给某个节点的第一个焦点目标。</summary>
    public bool RequestFocus(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        RebuildTargets();

        foreach (var target in _targets)
        {
            if (ReferenceEquals(target.Host, node) && target.CanFocus)
                return SetFocus(target);
        }

        return false;
    }

    /// <summary>请求把焦点给指定目标；目标必须仍在当前焦点树里。</summary>
    public bool RequestFocus(Focusable target)
    {
        ArgumentNullException.ThrowIfNull(target);
        RebuildTargets();

        if (!target.CanFocus || !_targets.Contains(target))
            return false;

        return SetFocus(target);
    }

    /// <summary>清除焦点，所有焦点目标回到 <see cref="FocusState.Inactive"/>。</summary>
    public void ClearFocus()
    {
        RebuildTargets();
        ClearFocusCore();
    }

    /// <summary>
    /// 按方向移动焦点。Next/Previous 使用 TabIndex 后文档顺序（稳定排序），
    /// Up/Down/Left/Right 使用已摆放节点的几何中心，In/Out 进入子焦点树或退回父焦点树。
    /// </summary>
    public bool MoveFocus(FocusDirection direction)
    {
        RebuildTargets();

        var ordered = _targets
            .Where(target => target.CanFocus && target.Host is { IsPlaced: true })
            .OrderBy(target => target.TabIndex)
            .ToList();

        if (ordered.Count == 0)
            return false;

        if (Focused is null)
        {
            return direction switch
            {
                FocusDirection.Previous => SetFocus(ordered[^1]),
                FocusDirection.Out => false,
                _ => SetFocus(ordered[0]),
            };
        }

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

    private void RebuildTargets()
    {
        var previous = _targets.ToArray();
        foreach (var target in previous)
        {
            if (ReferenceEquals(target.Owner, this))
                target.Owner = null;
        }

        _targets.Clear();
        CollectTargets(_root);

        // 已经从树里移除的目标也要复位，否则会停留在旧的 Active/ActiveParent。
        foreach (var target in previous)
        {
            if (!_targets.Contains(target))
                target.SetFocusState(FocusState.Inactive);
        }

        // 焦点目标被移除、隐藏或改成不可聚焦后，旧焦点自动失效。
        if (Focused is not null && (!Focused.CanFocus || !_targets.Contains(Focused)))
            ClearFocusCore();
    }

    private void ClearFocusCore()
    {
        var hadFocus = Focused is not null;

        foreach (var target in _targets)
            target.SetFocusState(FocusState.Inactive);

        Focused = null;

        if (hadFocus)
            FocusChanged?.Invoke(null);
    }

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

        // 焦点没有变化时不重复发事件，避免无谓的语义树刷新。
        if (ReferenceEquals(Focused, target))
            return true;

        Focused = target;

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
                        : FocusState.ActiveParent);
                }
            }
        }

        FocusChanged?.Invoke(target);
        return true;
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

        var currentCenter = Center(current.Bounds);
        Focusable? best = null;
        var bestScore = double.PositiveInfinity;

        foreach (var candidate in candidates)
        {
            if (ReferenceEquals(candidate, Focused) ||
                candidate.Host is not { IsPlaced: true } node)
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

        return best is not null && SetFocus(best);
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
                if (modifier is Focusable { CanFocus: true } focusable)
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
                if (modifier is Focusable { CanFocus: true } focusable)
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

    private List<Node>? BuildPath(Node node)
    {
        var path = new List<Node>();
        for (Node? current = node; current is not null; current = current.Parent)
            path.Add(current);

        if (path.Count == 0 || !ReferenceEquals(path[^1], _root))
            return null;

        path.Reverse();
        return path;
    }

    private static Point Center(Rect rect) =>
        new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
}
