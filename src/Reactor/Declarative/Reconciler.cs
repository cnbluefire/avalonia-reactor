using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 对比新旧 Element 树，算出最小结构变更，通过 INodeMutator 应用到 Node 树。
/// 它不测量、不绘制、不引用 Avalonia。
///
/// 身份模型（对应 Compose 的 group 身份 / SwiftUI 的结构身份）：
/// 每个节点在复用时由协调器分配稳定身份路径（父身份 + Key 或位置段），
/// 子列表无需独立比对类——本类单遍走查新树，按身份复用/新建，
/// 走完后未被用到的旧节点即结构删除（带离场过渡时先保留播完再摘除）。
/// </summary>
internal sealed class Reconciler
{
    private readonly NodeFactory _factory;
    private readonly INodeMutator _defaultMutator;
    private readonly Action<Node, long>? _onNodeExiting;
    private readonly Action<Node>? _onNodeExitCancelled;
    private readonly Action? _sweepDetached;

    // 每节点最近一次同步的元素实例：同实例再同步时整段跳过（描述不可变，Update/子层同步纯重复；
    // 且每次 Update 都失效量测——量测期窗口同步会让宿主布局趟永远排不上排列）。
    private readonly Dictionary<Node, Element> _lastElements = new();






    public Reconciler(
        NodeFactory factory,
        INodeMutator? mutator = null,
        Action<Node, long>? onNodeExiting = null,
        Action<Node>? onNodeExitCancelled = null,
        Action? sweepDetached = null)
    {
        _factory = factory;
        _defaultMutator = mutator ?? new NodeMutator();
        _onNodeExiting = onNodeExiting;
        _onNodeExitCancelled = onNodeExitCancelled;
        _sweepDetached = sweepDetached;
    }

    /// <summary>整棵摘除子树在 _lastElements 的登记（后代一并清，防节点身份复用后误判同实例跳过、且防长驻内存）。</summary>
    void ForgetSubtreeElements(Node node)
    {
        _lastElements.Remove(node);
        foreach (var child in node.Children)
            ForgetSubtreeElements(child);
    }

    /// <summary>用默认 mutator 协调。测试和不关心变更批次的调用方使用这个重载。</summary>
    public Node Reconcile(Node? root, Element element) =>
        Reconcile(root, element, _defaultMutator);

    /// <summary>把本轮结构变更记录到指定的变更集里。</summary>
    public Node Reconcile(Node? root, Element element, INodeMutator mutator)
    {
        var identity = new NodeIdentity(null, SegmentOf(element, 0));
        var expansion = ResolveExpansion(element, identity);
        if (root is null || !MatchesForExpansion(root, element, identity, expansion))
        {
            if (root is not null)
                ForgetSubtreeElements(root);
            return Create(element, identity, mutator, expansion);
        }

        _factory.Update(root, element);
        root.Identity = identity;
        SyncChildren(root, element, expansion, identity, mutator);
        return root;
    }

    private Node Create(Element element, NodeIdentity identity, INodeMutator mutator, Expansion expansion)
    {
        var node = CreateForExpansion(element, expansion);
        node.Identity = identity;
        _factory.Update(node, element);
        SyncChildren(node, element, expansion, identity, mutator);
        return node;
    }

    bool MatchesForExpansion(Node node, Element element, NodeIdentity identity, Expansion expansion) =>
        expansion.Kind == ExpansionKind.Structural
            ? Matches(node, element, identity)
            : node.GetType() == typeof(ContainerNode) &&
              (node.Identity is null || identity.Equals(node.Identity));

    /// <summary>子层同步分发（根与子元素共用）：结构型走声明子层，展开型走展开结果（空则清空）。</summary>
    void SyncChildren(Node node, Element element, Expansion expansion, NodeIdentity identity, INodeMutator mutator)
    {
        // 包装节点认领给帧必须在每次展开同步都做（不只新建时）：复用路径（同身份槽换类型、
        // 位置兜底复用）下新帧的 WrapperNode 否则永远为空，脏帧重组整帧跳过、该子树状态冻结
        //（页面切换后整页控件失活的根因）。认领幂等：同帧同节点重复认领无副作用。
        // 结构元素接管节点时旧帧所有者必须当场退役：否则其残留脏标记会在本趟脏帧重组中
        // 往已被顶替的节点里渲染旧元素子树（切页后结构槽位被旧控件内容覆盖/消失的根因）。
        if (expansion.Frame is { } frame)
            _factory.Frames.AdoptWrapper(frame, node);
        else
            _factory.Frames.RetireWrapperOwner(node);

        if (expansion.Kind == ExpansionKind.Structural)
            ReconcileChildren(node, element, identity, mutator);
        else
        {
            ReconcileExpansionChildren(node, element, expansion, identity, mutator);
            ApplyWrapperPropagation(node, expansion.Subtree);
        }
    }

    /// <summary>包装节点的最小约束透传开关跟展开根走：展开根声明了透传能力（容器数据属性）时包装须透传，
    /// 否则关（组件包装与菜单行包装的透传链由此不断在中间 Box 上）。</summary>
    static void ApplyWrapperPropagation(Node node, Element? expandedRoot)
    {
        if (node is ContainerNode { MeasurePolicy: BoxLayout box })
        {
            box.PropagateMinConstraints =
                expandedRoot is IPropagateMinConstraints propagating && propagating.PropagateMinConstraints;
        }
    }

    bool Matches(Node node, Element element, NodeIdentity identity) =>
        _factory.CanReuse(node, element) &&
        (node.Identity is null || identity.Equals(node.Identity));

    static object SegmentOf(Element element, int index) =>
        element.Key is { } key ? key.Value : index;

    enum ExpansionKind { Structural, Empty, Subtree }

    readonly record struct Expansion(ExpansionKind Kind, Element? Subtree, FrameRecord? Frame);

    static Expansion StructuralExpansion => new(ExpansionKind.Structural, null, null);

    /// <summary>展开判定：仅实现了 <see cref="IComposableElement"/> 的元素调 Render（帧按身份取/建并压环境上下文）。</summary>
    Expansion ResolveExpansion(Element element, NodeIdentity identity)
    {
        if (element is not IComposableElement)
            return StructuralExpansion;

        var frame = _factory.Frames.GetOrCreate(identity, element);
        frame.LastElement = element;
        // 渲染开始前清脏：组合期状态写须留给下一趟脏帧重渲染（同趟自愈），渲染后清会吞写。
        // 渲染抛错时恢复脏位：否则该帧永不再重渲（上抛后宿主若兜底续命，子树将冻结在半同步态）。
        frame.Dirty = false;
        frame.Context.BeginRender();
        using var scope = frame.Scope.Begin();
        using var ambient = FrameAmbient.Push(frame.Context);
        Element? result;
        try
        {
            result = element.Render(frame.Context);
        }
        catch
        {
            frame.Dirty = true;
            throw;
        }
        return result switch
        {
            null => new Expansion(ExpansionKind.Empty, null, frame),
            Element.PassthroughElement => new Expansion(ExpansionKind.Structural, null, frame),
            var subtree => new Expansion(ExpansionKind.Subtree, subtree, frame),
        };
    }

    Node CreateForExpansion(Element element, Expansion expansion) =>
        expansion.Kind == ExpansionKind.Structural
            ? _factory.Create(element)
            : _factory.CreateWrapper(element, expansion.Frame!);

    /// <summary>展开型元素的子层同步：子树为单元素列表（专属 $render 段），空则清空（另带弹窗内容双目标）。</summary>
    void ReconcileExpansionChildren(Node node, Element element, Expansion expansion, NodeIdentity identity, INodeMutator mutator)
    {
        if (expansion.Kind == ExpansionKind.Subtree)
            ReconcileChildList(node, new[] { expansion.Subtree! }, _ => "$render", identity, mutator);
        else
            ReconcileChildList(node, Array.Empty<Element>(), _ => 0, identity, mutator);

        ReconcilePopupContent(node, element, identity, mutator);
    }

    /// <summary>引擎脏帧重渲染入口：把已渲染展开结果同步进包装节点子层（组件子树入口的展开版）。</summary>
    internal void ReconcileExpansionSubtree(Node wrapper, Element element, Element? expanded, NodeIdentity identity, INodeMutator mutator)
    {
        if (expanded is Element.PassthroughElement)
        {
            ReconcileChildren(wrapper, element, identity, mutator);
            return;
        }

        if (expanded is null)
            ReconcileChildList(wrapper, Array.Empty<Element>(), _ => 0, identity, mutator);
        else
            ReconcileChildList(wrapper, new[] { expanded }, _ => "$render", identity, mutator);

        ApplyWrapperPropagation(wrapper, expanded);
        ReconcilePopupContent(wrapper, element, identity, mutator);
    }

    private void ReconcileChildren(Node parent, Element element, NodeIdentity parentIdentity, INodeMutator mutator)
    {
        // 环境文本样式作用域：压栈窗覆盖整段子层同步（含浮层内容双目标同步），
        // 期间构建器读取的 LocalTextStyle 与工厂合并的样式都是合并后的环境值。
        if (element is TextStyleScope textStyleScope)
        {
            using var _ = LocalTextStyle.Push(textStyleScope.Style);
            ReconcileChildrenCore(parent, element, parentIdentity, mutator);
            return;
        }

        ReconcileChildrenCore(parent, element, parentIdentity, mutator);
    }

    private void ReconcileChildrenCore(Node parent, Element element, NodeIdentity parentIdentity, INodeMutator mutator)
    {
        // 虚拟列表的子层由窗口物化器在测量期同步（内容节点是列表节点自持的），不归元素树协调，
        // 否则协调器会把内部内容节点当作过期子节点删掉。
        var selfHeldChildren = element is LazyList or LazyGrid or LazyStaggeredGrid or Pager
            // 数值框、月历网格与时间面板的内嵌子节点是节点自持子层（同上），协调器不得删改其子层；
            // 文本字段的光标子节点同理（节点自持并在自身量测里摆放）。
            || element is NumericUpDown or CalendarGrid or DateTimePickerFlyoutPanel or EditableText or RichTextSurface;

        if (!selfHeldChildren)
        {
            var children = ChildrenOf(element, parentIdentity);
            ReconcileChildList(parent, children, i => SegmentOf(children[i], i), parentIdentity, mutator);
        }

        // anchor modifier 双目标同步：元素链上带 PopupAnchorElement 时，内容 Element 同步进配对内容根
        //（逻辑身份 = 锚身份 + "$popup" 段，物理父节点是内容根，与锚点正常子层互不干扰）。
        // 自持子层元素同样适用（可编辑锚点即是）。
        ReconcilePopupContent(parent, element, parentIdentity, mutator);
    }

    /// <summary>浮层内容同步：把锚 modifier 携带的内容元素协调进其内容根，回填默认按钮并标脏宿主链。
    /// 糖形态（<see cref="PopupContainer"/>）内容与定义直接来自元素字段，锚节点即糖自身节点。</summary>
    void ReconcilePopupContent(Node anchorNode, Element element, NodeIdentity anchorIdentity, INodeMutator mutator)
    {
        Element? content = null;
        Element? defaultButton = null;
        PopupAnchorElement? anchorDescriptor = null;
        var isOpen = false;
        if (element is PopupContainer sugar)
        {
            content = sugar.Content;
            defaultButton = sugar.DefaultButton;
            isOpen = sugar.IsOpen;
        }
        else if (FindPopupAnchorDescriptor(element.Modifier) is { } descriptor)
        {
            content = descriptor.Content;
            defaultButton = descriptor.DefaultButton;
            isOpen = descriptor.IsOpen;
            anchorDescriptor = descriptor;
        }
        else
        {
            // 无声明层锚形态：节点上若残留锚节点（糖形态钉住的锚在元素换型为普通结构元素后，
            // ModifierChain.Set 不摘钉住节点），它已无人驱动——硬终止会话并摘除、清内容根。
            // 描述符形态的摘除由修饰器自身的 OnDetach 收尾（走到这里的 Find 必为空，不误伤）。
            if (anchorNode.Modifiers.Find<PopupAnchorModifierNode>() is { } staleAnchor)
            {
                staleAnchor.DetachedFromHost?.Invoke(staleAnchor);
                anchorNode.Modifiers.Remove(staleAnchor);
            }

            return;
        }

        // 工厂 Update 已先行跑完 Modifiers.Set，modifier 节点必然存在（防御：缺失则等下一趟）。
        if (anchorNode.Modifiers.Find<PopupAnchorModifierNode>() is not { } anchor)
            return;

        // 节点自管开合（右键菜单附加形态）：内容同步以配对锚点的节点开态为准（描述符 IsOpen 恒假只是初始值）。
        if (anchorDescriptor?.OpenManagedByNode == true)
            isOpen = anchor.IsOpen;

        var contentRoot = anchor.ContentRoot;
        var popupIdentity = new NodeIdentity(anchorIdentity, "$popup");

        // 硬拆除回调每趟登记（呈现器外部终止时调用）：登记的同一协调器实例负责立即摘除。
        anchor.PopupIdentity = popupIdentity;
        anchor.ForceTeardownContent = () => TeardownPopupContent(anchor);

        // 硬终止（HardClosed）的清零只认真实重开同步：协调器只为活树元素跑到这里，
        // 见到打开态描述符即新会话声明（卡在 true 的陈旧配对无人再跑到这里，故不会误清）。
        if (isOpen)
            anchor.State.HardClosed = false;
        var hardRemove = anchor.State.HardClosed;
        IReadOnlyList<Element> contentChildren = isOpen && !hardRemove
            ? new[] { content! }
            : Array.Empty<Element>();
        // 内容子恒用字符串段：离场保留期间重开走复活分支（原节点取消退场），
        // 位置序号段会被排除在复活身份表外、新旧并存撞内容根单子上限。
        ReconcileChildList(contentRoot, contentChildren, _ => "$content", popupIdentity, mutator, hardRemove);

        // 默认按钮在内容子树同步完成后按已同步标记解析回填共享状态。
        anchor.State.DefaultButton = NodeFactory.ResolveDefaultButton(contentRoot, defaultButton);

        // 内容结构变化只脏弹窗树；同步标脏锚点链，保证本次提交后的宿主同步能到达锚节点执行 SyncPopup
        //（开闭/位置），不依赖其他状态变化顺带脏宿主树。
        anchorNode.InvalidateMeasure();
    }

    /// <summary>
    /// 内容硬拆除（呈现器在会话硬终止时调用）：立即摘除内容根全部子树（跳过退场保留），
    /// 随后清扫已断链组件登记——它们的效应（订阅/动画/计时器）在本次调用内销毁。
    /// 外部关窗时内容树不会再更新，和平退场永远走不完，这是效应生命周期唯一的收口点。
    /// </summary>
    internal void TeardownPopupContent(PopupAnchorModifierNode anchor)
    {
        var contentRoot = anchor.ContentRoot;
        if (contentRoot.Children.Count > 0)
        {
            var identity = anchor.PopupIdentity
                ?? new NodeIdentity(anchor.Host?.Identity, "$popup");
            ReconcileChildList(
                contentRoot, Array.Empty<Element>(), _ => "$content", identity, _defaultMutator, hardRemove: true);
        }

        _sweepDetached?.Invoke();
    }

    static PopupAnchorElement? FindPopupAnchorDescriptor(Modifier modifier)
    {
        var descriptors = new List<Modifier>();
        modifier.Collect(descriptors);
        foreach (var descriptor in descriptors)
        {
            if (descriptor is PopupAnchorElement popup)
                return popup;
        }

        return null;
    }

    /// <summary>
    /// 把一列元素协调进父节点的子层（虚拟列表窗口物化用）：
    /// 与树协调走同一套身份规则，差别只是无 Key 时的段序号从 <paramref name="firstIndex"/> 起算（绝对索引），
    /// 这样窗口滑动时同一项的身份不变、节点可复用。
    /// </summary>
    internal void ReconcileList(
        Node parent,
        IReadOnlyList<Element> children,
        int firstIndex,
        NodeIdentity parentIdentity,
        INodeMutator mutator) =>
        ReconcileChildList(parent, children, i => SegmentOf(children[i], firstIndex + i), parentIdentity, mutator,
            skipSameInstance: true);

    private void ReconcileChildList(
        Node parent,
        IReadOnlyList<Element> children,
        Func<int, object> segmentOf,
        NodeIdentity parentIdentity,
        INodeMutator mutator,
        bool hardRemove = false,
        bool skipSameInstance = false)
    {
        var oldChildren = parent.Children.ToList();
        if (children.Count == 0 && oldChildren.Count == 0)
            return;

        // 身份索引：Key 段（含离场中可复活的）直接建表；位置段只收非离场节点。
        Dictionary<NodeIdentity, Node>? byIdentity = null;
        foreach (var old in oldChildren)
        {
            var id = old.Identity;
            if (id is null || (old.Exiting && id.Segment is not string))
                continue;

            (byIdentity ??= new Dictionary<NodeIdentity, Node>()).TryAdd(id, old);
        }

        var used = new HashSet<Node>();
        var desired = new List<Node>(children.Count);

        for (var i = 0; i < children.Count; i++)
        {
            var childElement = children[i];
            var identity = new NodeIdentity(parentIdentity, segmentOf(i));
            var expansion = ResolveExpansion(childElement, identity);
            Node? node = null;

            if (byIdentity is not null &&
                byIdentity.TryGetValue(identity, out var keyed) &&
                !used.Contains(keyed))
            {
                used.Add(keyed);
                if (Matches(keyed, childElement, identity))
                {
                    node = keyed;
                }
                else
                {
                    // 同身份换了类型：旧节点被替换（不走离场保留，与旧行为一致）。
                    // 旧节点若在离场保留中（字符串段身份可复活）：替换即终止其离场，须当场取消
                    // 登记（否则引擎的离场续体仍在已脱离树的节点上跑完计时、白等且登记滞留）。
                    node = CreateForExpansion(childElement, expansion);
                    node.Identity = identity;
                    if (keyed.Exiting)
                    {
                        keyed.Exiting = false;
                        _onNodeExitCancelled?.Invoke(keyed);
                    }

                    ForgetSubtreeElements(keyed);
                    mutator.ReplaceChild(parent, keyed, node);
                }
            }
            else if (childElement.Key is null)
            {
                // 位置兜底：首个未用、非离场、类型匹配的旧节点（兼容无身份的手动建树）。
                // 组件包装节点只许回到其所属组件名下（单亲不变量）：跨组件复用会把旧组件的
                // 预置修饰实例（Focusable/Semantics 等携带组件状态的节点）串进新组件子树，
                // 甚至让同一实例同时出现在两条修饰链中——故此处拒绝，跨组件时走新建路径。
                foreach (var candidate in oldChildren)
                {
                    if (used.Contains(candidate) || candidate.Exiting ||
                        NodeFactory.ExpectedNodeTypeFor(childElement) != candidate.GetType())
                        continue;

                    if (expansion.Frame is { } frame &&
                        _factory.Frames.RecordOfWrapper(candidate) is { } frameOwner &&
                        !ReferenceEquals(frameOwner, frame))
                        continue;

                    node = candidate;
                    used.Add(candidate);
                    break;
                }
            }

            if (node is null)
            {
                node = CreateForExpansion(childElement, expansion);
                node.Identity = identity;
                mutator.AddChild(parent, node);
            }
            else
            {
                node.Identity = identity;
            }

            // 元素在离场保留期间重新出现：取消离场，回到正常参与。
            if (node.Exiting)
            {
                node.Exiting = false;
                _onNodeExitCancelled?.Invoke(node);
            }

            if (skipSameInstance &&
                _lastElements.TryGetValue(node, out var lastElement) &&
                ReferenceEquals(lastElement, childElement))
            {
                // 同实例跳过 Update 与子层同步（见 _lastElements 注释；仅窗口同步路径启用——
                // 主树持有实例可变字段的既定模式须每次同步，不能跳）；脏帧重组走引擎帧注册表。
            }
            else
            {
                _factory.Update(node, childElement);
                SyncChildren(node, childElement, expansion, identity, mutator);
                _lastElements[node] = childElement;
            }

            desired.Add(node);
        }

        foreach (var oldNode in oldChildren)
        {
            if (used.Contains(oldNode) || !ReferenceEquals(oldNode.Parent, parent))
                continue;

            // 带离场过渡的旧节点先保留播完离场（标记 Exiting），到期由引擎摘除；
            // 硬拆除（外部终止）跳过保留直接摘除并取消离场登记。
            // 一个节点可挂多个过渡节点（入场/离场各一侧、规格不同）：保留时长取所有离场侧的最大值。
            long exitDuration = 0;
            var hasExit = false;
            foreach (var transitionNode in oldNode.Modifiers.FindAll<EnterExitTransitionNode>())
            {
                if (transitionNode.Exit is null)
                    continue;

                hasExit = true;
                exitDuration = Math.Max(exitDuration, transitionNode.GetExitDurationNanos());
            }

            if (hasExit && !hardRemove)
            {
                if (!oldNode.Exiting)
                {
                    oldNode.Exiting = true;
                    // 必须失效绘制：同步剪枝只访脏子树，不失效则退场节点永不被访到、
                    // PlayExit 启动不了（程序化关闭无顺带失效时淡出不播的根因）。
                    oldNode.InvalidateDraw();
                    _onNodeExiting?.Invoke(oldNode, exitDuration);
                }

                continue;
            }

            if (oldNode.Exiting)
            {
                oldNode.Exiting = false;
                _onNodeExitCancelled?.Invoke(oldNode);
            }

            ForgetSubtreeElements(oldNode);
            mutator.RemoveChild(parent, oldNode);
        }

        // 排序只在非离场子集上进行：离场节点留在原位，游标跳过它们。
        var cursor = 0;
        for (var index = 0; index < desired.Count; index++)
        {
            while (cursor < parent.Children.Count && parent.Children[cursor].Exiting)
                cursor++;

            if (cursor >= parent.Children.Count || !ReferenceEquals(parent.Children[cursor], desired[index]))
                mutator.MoveChild(parent, desired[index], cursor);

            cursor++;
        }
    }


    IReadOnlyList<Element> ChildrenOf(Element element, NodeIdentity parentIdentity) => element switch
    {
        Container container => container.Children,
        Scroll scroll => scroll.Children,
        TextStyleScope scope => scope.Children,
        _ => Array.Empty<Element>(),
    };






}
