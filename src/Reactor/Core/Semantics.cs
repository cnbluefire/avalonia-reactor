using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 无障碍角色。对应 Compose 的 <c>Role</c>；不包含 Compose 之外的默认值，
/// 读取时用 <see cref="SemanticsConfiguration.TryGet{T}"/> 区分“未设置”和“设为 Button”。
/// </summary>
public enum SemanticsRole
{
    Button,
    CheckBox,
    Switch,
    RadioButton,
    Tab,
    Image,
    DropDownList,

    /// <summary>可编辑文本框（UIA Edit）。</summary>
    TextField,

    /// <summary>滑杆（UIA Slider）。</summary>
    Slider,
}

/// <summary>
/// 开关/复选状态。对应 Compose 的 <c>ToggleableState</c>。
/// <see cref="Indeterminate"/> 用于“部分选中”的三态复选框。
/// </summary>
public enum ToggleableState
{
    Off,
    On,
    Indeterminate,
}

/// <summary>
/// 语义属性的键。对应 Compose 的 <c>SemanticsPropertyKey&lt;T&gt;</c>。
///
/// 合并语义树时，同一个键在父子节点上都存在，就用这个键的合并策略算出一个值。
/// 没有合并策略的键在父子重复时直接报错，和 Compose 的默认行为一致，避免静默丢数据。
/// </summary>
public abstract class SemanticsPropertyKey
{
    protected SemanticsPropertyKey(string name)
    {
        if (string.IsNullOrEmpty(name))
            throw new ArgumentException("语义属性必须有名字。", nameof(name));

        Name = name;
    }

    public string Name { get; }

    /// <summary>是否存在合并策略；没有策略的键不允许在合并树里重复出现。</summary>
    public abstract bool HasMergePolicy { get; }

    /// <summary>真正执行合并；只在 <see cref="HasMergePolicy"/> 为 true 时调用。</summary>
    internal abstract object? MergeValues(object? parentValue, object childValue);

    public override string ToString() => Name;
}

/// <summary>强类型语义属性键。对应 Compose 的 <c>SemanticsPropertyKey&lt;T&gt;</c>。</summary>
public sealed class SemanticsPropertyKey<T> : SemanticsPropertyKey
{
    private readonly Func<T, T, T>? _mergePolicy;

    public SemanticsPropertyKey(string name, Func<T, T, T>? mergePolicy = null)
        : base(name)
    {
        _mergePolicy = mergePolicy;
    }

    public override bool HasMergePolicy => _mergePolicy is not null;

    internal override object? MergeValues(object? parentValue, object childValue)
    {
        if (_mergePolicy is null)
        {
            throw new InvalidOperationException(
                $"语义属性 '{Name}' 没有合并策略，不能用 mergeDescendants 合并重复值。");
        }

        var parent = parentValue is null ? default! : (T)parentValue;
        return _mergePolicy(parent, (T)childValue);
    }
}

/// <summary>
/// 内置语义属性。对应 Compose 的 <c>SemanticsProperties</c> 常用子集。
///
/// 合并策略是显式选择的：
/// <list type="bullet">
/// <item>文本类用拼接，保留父子两段内容；</item>
/// <item>状态/角色类父节点优先，让容器（例如 Button）压过内部文本；</item>
/// <item>点击动作父节点优先，避免子节点覆盖容器行为。</item>
/// </list>
/// Compose 中部分键没有合并策略、重复即报错；这里对有明确语义的键给了策略，
/// 其余仍保持“无策略即报错”。
/// </summary>
public static partial class SemanticsProperties
{
    /// <summary>朗读给用户的描述；父子都有时用逗号拼接。</summary>
    public static readonly SemanticsPropertyKey<string> ContentDescription =
        new("ContentDescription", (parent, child) =>
            string.IsNullOrEmpty(parent) ? child : $"{parent}, {child}");

    /// <summary>文本内容；合并时换行拼接。</summary>
    public static readonly SemanticsPropertyKey<string> Text =
        new("Text", (parent, child) =>
            string.IsNullOrEmpty(parent) ? child : $"{parent}\n{child}");

    /// <summary>状态描述，例如“已选中”“加载中”。容器优先。</summary>
    public static readonly SemanticsPropertyKey<string> StateDescription =
        new("StateDescription", (parent, child) => parent ?? child);

    /// <summary>无障碍角色。容器优先。</summary>
    public static readonly SemanticsPropertyKey<SemanticsRole> Role =
        new("Role", (parent, child) => parent);

    /// <summary>是否可交互。容器优先。</summary>
    public static readonly SemanticsPropertyKey<bool> Enabled =
        new("Enabled", (parent, child) => parent);

    /// <summary>是否处于选中状态。容器优先。</summary>
    public static readonly SemanticsPropertyKey<bool> Selected =
        new("Selected", (parent, child) => parent);

    /// <summary>
    /// 开关/复选状态。对应 Compose 的 <c>ToggleableState</c>。
    /// Compose 没有给这个键合并策略；父子都设置时合并会报错，而不是静默取一个值。
    /// </summary>
    public static readonly SemanticsPropertyKey<ToggleableState> ToggleableState =
        new("ToggleableState");

    /// <summary>
    /// 展开状态。对应 Compose 的 <c>Expanded</c>；同样没有合并策略。
    /// 只有声明了它的节点才会向 UIA 暴露 <c>IExpandCollapseProvider</c>。
    /// </summary>
    public static readonly SemanticsPropertyKey<bool> Expanded =
        new("Expanded");

    /// <summary>展开动作；UIA 的 Expand 调用它。容器优先。</summary>
    public static readonly SemanticsPropertyKey<Action> OnExpand =
        new("OnExpand", (parent, child) => parent ?? child);

    /// <summary>折叠动作；UIA 的 Collapse 调用它。容器优先。</summary>
    public static readonly SemanticsPropertyKey<Action> OnCollapse =
        new("OnCollapse", (parent, child) => parent ?? child);

    /// <summary>是否可获得焦点。容器优先。</summary>
    public static readonly SemanticsPropertyKey<bool> Focusable =
        new("Focusable", (parent, child) => parent);

    /// <summary>当前是否持有焦点。容器优先。</summary>
    public static readonly SemanticsPropertyKey<bool> Focused =
        new("Focused", (parent, child) => parent);

    /// <summary>是否作为标题。父子任一为 true 即 true。</summary>
    public static readonly SemanticsPropertyKey<bool> Heading =
        new("Heading", (parent, child) => parent || child);

    /// <summary>测试标记，不参与朗读。容器优先。</summary>
    public static readonly SemanticsPropertyKey<string> TestTag =
        new("TestTag", (parent, child) => parent ?? child);

    /// <summary>点击动作。容器优先，避免子文本覆盖按钮行为。</summary>
    public static readonly SemanticsPropertyKey<Action> OnClick =
        new("OnClick", (parent, child) => parent ?? child);

    /// <summary>长按动作。容器优先。</summary>
    public static readonly SemanticsPropertyKey<Action> OnLongClick =
        new("OnLongClick", (parent, child) => parent ?? child);
}

/// <summary>
/// 一个节点上的语义配置。对应 Compose 的 <c>SemanticsConfiguration</c>。
///
/// 它只是键值包，不持有布局知识；语义树由 <see cref="SemanticsOwner"/> 构建。
/// <see cref="IsMergingSemanticsOfDescendants"/> 对应 Compose 的
/// <c>mergeDescendants = true</c>：该节点在合并树里吸收所有后代的语义。
/// <see cref="ClearAndSetSemantics"/> 对应 <c>clearAndSetSemantics { }</c>：
/// 忽略该节点的全部后代语义。
/// </summary>
public sealed class SemanticsConfiguration
{
    private readonly Dictionary<SemanticsPropertyKey, object?> _values = new();

    /// <summary>是否把后代语义合并进本节点；对应 Compose 的 <c>mergeDescendants</c>。</summary>
    public bool IsMergingSemanticsOfDescendants { get; set; }

    /// <summary>是否清空并覆盖后代语义；对应 Compose 的 <c>clearAndSetSemantics</c>。</summary>
    public bool ClearAndSetSemantics { get; set; }

    /// <summary>没有任何属性，也没有合并/清空标记。</summary>
    public bool IsEmpty =>
        _values.Count == 0 && !IsMergingSemanticsOfDescendants && !ClearAndSetSemantics;

    /// <summary>已设置的属性数量，用于调试和测试。</summary>
    public int Count => _values.Count;

    public IEnumerable<KeyValuePair<SemanticsPropertyKey, object?>> Values => _values;

    public void Set<T>(SemanticsPropertyKey<T> key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        _values[key] = value;
    }

    public bool TryGet<T>(SemanticsPropertyKey<T> key, out T value)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (_values.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }

        value = default!;
        return false;
    }

    public T? Get<T>(SemanticsPropertyKey<T> key) =>
        TryGet(key, out var value) ? value : default;

    public bool Contains(SemanticsPropertyKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _values.ContainsKey(key);
    }

    public bool Remove<T>(SemanticsPropertyKey<T> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _values.Remove(key);
    }

    /// <summary>把另一份配置的内容整体覆盖进本配置（声明层描述符同步到既有语义节点时用）。</summary>
    internal void CopyFrom(SemanticsConfiguration other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _values.Clear();
        foreach (var pair in other._values)
            _values[pair.Key] = pair.Value;

        IsMergingSemanticsOfDescendants = other.IsMergingSemanticsOfDescendants;
        ClearAndSetSemantics = other.ClearAndSetSemantics;
    }

    /// <summary>复制一份配置；语义树构建时不会改动 modifier 上的原配置。</summary>
    public SemanticsConfiguration Copy()
    {
        var copy = new SemanticsConfiguration
        {
            IsMergingSemanticsOfDescendants = IsMergingSemanticsOfDescendants,
            ClearAndSetSemantics = ClearAndSetSemantics,
        };

        foreach (var pair in _values)
            copy._values[pair.Key] = pair.Value;

        return copy;
    }

    /// <summary>值相等：合并/清空标记相同且每键的值相等（供语义树增量比对）。</summary>
    public override bool Equals(object? obj) =>
        obj is SemanticsConfiguration other
        && IsMergingSemanticsOfDescendants == other.IsMergingSemanticsOfDescendants
        && ClearAndSetSemantics == other.ClearAndSetSemantics
        && _values.Count == other._values.Count
        && _values.All(pair => other._values.TryGetValue(pair.Key, out var value) && Equals(pair.Value, value));

    public override int GetHashCode() =>
        HashCode.Combine(IsMergingSemanticsOfDescendants, ClearAndSetSemantics, _values.Count);

    /// <summary>
    /// 把子配置合并进来。对应 Compose 的 <c>SemanticsConfiguration.mergeChild</c>；
    /// 同一个键重复时按键上的合并策略处理，没有策略就报错。
    /// </summary>
    public void MergeChild(SemanticsConfiguration child)
    {
        ArgumentNullException.ThrowIfNull(child);

        foreach (var pair in child._values)
        {
            if (pair.Value is null)
                continue;

            if (_values.TryGetValue(pair.Key, out var parentValue) && parentValue is not null)
                _values[pair.Key] = pair.Key.MergeValues(parentValue, pair.Value);
            else
                _values[pair.Key] = pair.Value;
        }
    }
}

/// <summary>
/// 语义树的一个节点。对应 Compose 的 <c>SemanticsNode</c>。
///
/// 它是一次构建的快照，不是长期可变对象；<see cref="LayoutNode"/> 指回产生它的
/// 布局节点。合并树里的节点直接持有已合并的配置，后代不再单独暴露。
/// </summary>
public sealed class SemanticsNode
{
    private readonly List<SemanticsNode> _children = new();

    internal SemanticsNode(
        int id,
        Node? layoutNode,
        SemanticsConfiguration config,
        Rect boundsInRoot)
    {
        Id = id;
        LayoutNode = layoutNode;
        Config = config;
        BoundsInRoot = boundsInRoot;
    }

    /// <summary>在 <see cref="SemanticsOwner"/> 内稳定的标识；重建时同一布局节点保持不变。</summary>
    public int Id { get; }

    /// <summary>产生这个语义节点的布局节点。根节点也可能有值。</summary>
    internal Node? LayoutNode { get; }

    /// <summary>该节点的语义配置。合并树里包含后代合并后的属性。</summary>
    public SemanticsConfiguration Config { get; }

    /// <summary>相对根窗口的边界；用于桥接平台无障碍矩形。增量刷新时由 Owner 原地更新。</summary>
    public Rect BoundsInRoot { get; internal set; }

    public SemanticsNode? Parent { get; private set; }

    public IReadOnlyList<SemanticsNode> Children => _children;

    /// <summary>是否在合并树里吸收后代；对应 Compose 的 <c>isMergingSemanticsOfDescendants</c>。</summary>
    public bool IsMergingSemanticsOfDescendants => Config.IsMergingSemanticsOfDescendants;

    internal void AddChild(SemanticsNode child)
    {
        child.Parent = this;
        _children.Add(child);
    }

    /// <summary>深度优先遍历自己和所有后代。平台桥接通常用它同步整棵树。</summary>
    public IEnumerable<SemanticsNode> DepthFirst()
    {
        yield return this;

        foreach (var child in _children)
        {
            foreach (var descendant in child.DepthFirst())
                yield return descendant;
        }
    }

    public override string ToString()
    {
        var role = Config.TryGet(SemanticsProperties.Role, out var value)
            ? value.ToString()
            : "none";
        return $"SemanticsNode(#{Id}, role={role}, children={_children.Count})";
    }
}

/// <summary>
/// 平台无障碍桥接。对应 Compose 通过 <c>AccessibilityDelegate</c> 暴露语义树的做法。
/// Core 只定义接口并推送最新语义树；具体 UIA/NSAccessibility 实现放在渲染项目。
/// </summary>
internal interface ISemanticsBridge
{
    /// <summary>语义树重建后调用；实现应同步到平台原生无障碍节点。</summary>
    void OnSemanticsChanged(SemanticsOwner owner);
}

/// <summary>
/// 从布局树构建语义树的所有者。对应 Compose 的 <c>SemanticsOwner</c>。
///
/// 它同时维护两棵树：
/// <list type="bullet">
/// <item><see cref="UnmergedRoot"/>：每个带语义的布局节点一个节点，保留原始父子关系；</item>
/// <item><see cref="Root"/>：平台实际暴露的合并树，<c>mergeDescendants</c> 的节点吸收后代。</item>
/// </list>
///
/// 调用 <see cref="Update"/> 重新构建。C# 侧没有 Compose 的自动失效观察，
/// 所以焦点/文本/语义变化后由宿主显式刷新。
/// </summary>
internal sealed class SemanticsOwner
{
    private readonly Node _root;
    private readonly Dictionary<Node, int> _ids = new();
    private readonly Dictionary<int, SemanticsNode> _mergedById = new();
    private readonly List<ISemanticsBridge> _bridges = new();
    private int _nextId = 1;

    // 上次全量构建的指纹（产生语义的节点序列 + 各自最近语义祖先 + 配置值）。
    private List<(Node Node, Node? ParentSemanticsNode, SemanticsConfiguration Config)> _fingerprint = new();

    public SemanticsOwner(Node root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        Update();
    }

    /// <summary>未合并树；保留每个语义节点的原始位置，方便调试和精确查询。</summary>
    public SemanticsNode UnmergedRoot { get; private set; } = null!;

    /// <summary>合并树；平台无障碍应该读取这棵树。</summary>
    public SemanticsNode Root { get; private set; } = null!;

    /// <summary>合并树的全部节点，深度优先顺序。</summary>
    public IReadOnlyList<SemanticsNode> AllNodes { get; private set; } = Array.Empty<SemanticsNode>();

    /// <summary>每次重建后触发；UIA 等桥接层订阅它同步原生节点。</summary>
    public event Action? SemanticsChanged;

    /// <summary>按稳定标识查找合并树节点。</summary>
    public SemanticsNode? FindById(int id) =>
        _mergedById.TryGetValue(id, out var node) ? node : null;

    /// <summary>挂接平台桥接；挂上后立即推送当前语义树。</summary>
    public void AddBridge(ISemanticsBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);

        if (_bridges.Contains(bridge))
            return;

        _bridges.Add(bridge);
        bridge.OnSemanticsChanged(this);
    }

    /// <summary>摘掉平台桥接，之后的更新不再推送。</summary>
    public bool RemoveBridge(ISemanticsBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        return _bridges.Remove(bridge);
    }

    /// <summary>从当前布局树重建两棵语义树。</summary>
    public void Update()
    {
        // 增量路径：结构与配置指纹未变（纯滚动/摆放变化）时只原地刷新边界，
        // 不重建树、不通知桥接（对标 Compose 的逐节点 semantics 失效）。
        var fingerprint = new List<(Node Node, Node? ParentSemanticsNode, SemanticsConfiguration Config)>();
        CollectFingerprint(_root, null, fingerprint, isRoot: true);
        if (FingerprintEquals(fingerprint, _fingerprint))
        {
            RefreshBounds();
            // 结构/配置未变：不重建整棵树、不触发 SemanticsChanged；但桥接仍需同步
            // （peer 按实时配置算滚动百分比等动态量并抛差异事件，如 ScrollPercent）。
            foreach (var bridge in _bridges)
                bridge.OnSemanticsChanged(this);
            return;
        }

        _fingerprint = fingerprint;

        var rootConfig = BuildConfiguration(_root);
        var unmergedRoot = NewNode(_root, rootConfig);

        foreach (var child in _root.Children)
            CollectUnmerged(child, unmergedRoot);

        UnmergedRoot = unmergedRoot;
        Root = BuildMerged(unmergedRoot, parent: null);

        var all = new List<SemanticsNode>();
        _mergedById.Clear();
        foreach (var node in Root.DepthFirst())
        {
            all.Add(node);
            _mergedById[node.Id] = node;
        }

        AllNodes = all;
        SemanticsChanged?.Invoke();

        foreach (var bridge in _bridges)
            bridge.OnSemanticsChanged(this);
    }

    private void CollectFingerprint(
        Node node,
        Node? nearestSemanticsNode,
        List<(Node Node, Node? ParentSemanticsNode, SemanticsConfiguration Config)> sink,
        bool isRoot)
    {
        var config = BuildConfiguration(node);
        var included = isRoot || !config.IsEmpty;
        var childNearest = nearestSemanticsNode;
        if (included)
        {
            sink.Add((node, nearestSemanticsNode, config));
            childNearest = node;
        }

        foreach (var child in node.Children)
            CollectFingerprint(child, childNearest, sink, isRoot: false);
    }

    private static bool FingerprintEquals(
        List<(Node Node, Node? ParentSemanticsNode, SemanticsConfiguration Config)> current,
        List<(Node Node, Node? ParentSemanticsNode, SemanticsConfiguration Config)> previous)
    {
        if (current.Count != previous.Count)
            return false;

        for (var i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i].Node, previous[i].Node)
                || !ReferenceEquals(current[i].ParentSemanticsNode, previous[i].ParentSemanticsNode)
                || !current[i].Config.Equals(previous[i].Config))
                return false;
        }

        return true;
    }

    /// <summary>仅刷新已有语义节点的根坐标边界（纯摆放变化路径；不触发任何通知）。</summary>
    private void RefreshBounds()
    {
        foreach (var node in UnmergedRoot.DepthFirst())
        {
            if (node.LayoutNode is { } layoutNode)
                node.BoundsInRoot = BoundsOf(layoutNode);
        }

        foreach (var node in _mergedById.Values)
        {
            if (node.LayoutNode is { } layoutNode)
                node.BoundsInRoot = BoundsOf(layoutNode);
        }
    }

    private void CollectUnmerged(Node node, SemanticsNode nearest)
    {
        var config = BuildConfiguration(node);
        var current = nearest;

        if (!config.IsEmpty)
        {
            current = NewNode(node, config);
            nearest.AddChild(current);
        }

        foreach (var child in node.Children)
            CollectUnmerged(child, current);
    }

    private SemanticsConfiguration BuildConfiguration(Node node)
    {
        var config = new SemanticsConfiguration();

        foreach (var modifier in node.Modifiers)
        {
            switch (modifier)
            {
                case SemanticsModifierNode semantics:
                    config.MergeChild(semantics.Configuration);
                    if (semantics.Configuration.IsMergingSemanticsOfDescendants)
                        config.IsMergingSemanticsOfDescendants = true;
                    if (semantics.Configuration.ClearAndSetSemantics)
                        config.ClearAndSetSemantics = true;
                    break;

                case Focusable focusable:
                    config.Set(SemanticsProperties.Focusable, true);
                    config.Set(SemanticsProperties.Focused, focusable.IsFocused);
                    break;

                case Clickable clickable:
                    if (clickable.OnClick is { } onClick)
                        config.Set(SemanticsProperties.OnClick, onClick);
                    if (!clickable.Enabled)
                        config.Set(SemanticsProperties.Enabled, false);
                    break;
            }
        }

        if (node is TextNode text && !string.IsNullOrEmpty(text.Text))
            config.Set(SemanticsProperties.Text, text.Text);

        return config;
    }

    private SemanticsNode NewNode(Node layoutNode, SemanticsConfiguration config)
    {
        if (!_ids.TryGetValue(layoutNode, out var id))
        {
            id = _nextId++;
            _ids[layoutNode] = id;
        }

        return new SemanticsNode(id, layoutNode, config.Copy(), BoundsOf(layoutNode));
    }

    private SemanticsNode BuildMerged(SemanticsNode unmerged, SemanticsNode? parent)
    {
        var merged = new SemanticsNode(
            unmerged.Id,
            unmerged.LayoutNode,
            unmerged.Config.Copy(),
            unmerged.BoundsInRoot);

        parent?.AddChild(merged);

        // clearAndSetSemantics：后代不再参与任何合并。
        if (merged.Config.ClearAndSetSemantics)
            return merged;

        if (merged.Config.IsMergingSemanticsOfDescendants)
        {
            foreach (var descendant in Descendants(unmerged))
                merged.Config.MergeChild(descendant.Config);

            // 合并节点在合并树里是叶子；后代语义已经被吸收。
            return merged;
        }

        foreach (var child in unmerged.Children)
            BuildMerged(child, merged);

        return merged;
    }

    private static IEnumerable<SemanticsNode> Descendants(SemanticsNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;

            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static Rect BoundsOf(Node node)
    {
        var bounds = node.Bounds;
        return new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }
}
