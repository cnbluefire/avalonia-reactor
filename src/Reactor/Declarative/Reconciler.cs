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


    /// <summary>
    /// 淘汰某身份子树在协调器上的全部按身份缓存（滚动状态/裂开阴影状态/合成项实例）：
    /// 节点真正摘除时调用，防泄漏与新宿主继承旧宿主状态（偏移/WasExpanded 粘滞）。
    /// </summary>
    internal void EvictIdentity(NodeIdentity? identity)
    {
        if (identity is null)
            return;

        static bool IsAtOrUnder(NodeIdentity key, NodeIdentity target)
        {
            for (NodeIdentity? cursor = key; cursor is not null; cursor = cursor.Parent)
            {
                if (cursor.Equals(target))
                    return true;
            }

            return false;
        }

        foreach (var key in _dropdownScrollStates.Keys.Where(k => IsAtOrUnder(k, identity)).ToList())
            _dropdownScrollStates.Remove(key);
        foreach (var key in _selectionHeaderStates.Keys.Where(k => IsAtOrUnder(k, identity)).ToList())
            _selectionHeaderStates.Remove(key);
    }

    // 日期/时间选择头的交互源与焦点节点按宿主身份缓存（合成元素每帧新建，焦点/悬停状态须住节点侧长期持有）。
    private readonly Dictionary<NodeIdentity, (InteractionSource Source, Focusable Focusable)> _selectionHeaderStates = new();

    // 合成下拉面板的滚动状态按宿主节点身份缓存：面板是协调期合成的元素树，每次渲染都是新元素实例，
    // 滚动状态却须长期持有（新实例会重置偏移）；键用下拉宿主的身份路径（树位置稳定即键稳定）。
    private readonly Dictionary<NodeIdentity, ScrollState> _dropdownScrollStates = new();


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

    /// <summary>用默认 mutator 协调。测试和不关心变更批次的调用方使用这个重载。</summary>
    public Node Reconcile(Node? root, Element element) =>
        Reconcile(root, element, _defaultMutator);

    /// <summary>把本轮结构变更记录到指定的变更集里。</summary>
    public Node Reconcile(Node? root, Element element, INodeMutator mutator)
    {
        var identity = new NodeIdentity(null, SegmentOf(element, 0));
        var expansion = ResolveExpansion(element, identity);
        if (root is null || !MatchesForExpansion(root, element, identity, expansion))
            return Create(element, identity, mutator, expansion);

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
        if (expansion.Kind == ExpansionKind.Structural)
            ReconcileChildren(node, element, identity, mutator);
        else
            ReconcileExpansionChildren(node, element, expansion, identity, mutator);
    }

    bool Matches(Node node, Element element, NodeIdentity identity) =>
        _factory.CanReuse(node, element) &&
        (node.Identity is null || identity.Equals(node.Identity));

    static object SegmentOf(Element element, int index) =>
        element.Key is { } key ? key.Value : index;

    enum ExpansionKind { Structural, Empty, Subtree }

    readonly record struct Expansion(ExpansionKind Kind, Element? Subtree, FrameRecord? Frame);

    static Expansion StructuralExpansion => new(ExpansionKind.Structural, null, null);

    /// <summary>展开判定：仅 Composable 标志的元素调 Render（帧按身份取/建并压环境上下文）。</summary>
    Expansion ResolveExpansion(Element element, NodeIdentity identity)
    {
        if (!element.Traits.HasFlag(ElementTraits.Composable))
            return StructuralExpansion;

        var frame = _factory.Frames.GetOrCreate(identity, element);
        frame.LastElement = element;
        frame.Context.BeginRender();
        using var scope = frame.Scope.Begin();
        using var ambient = FrameAmbient.Push(frame.Context);
        var result = element.Render(frame.Context);
        frame.Dirty = false;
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

        ReconcilePopupContent(wrapper, element, identity, mutator);
    }

    private void ReconcileChildren(Node parent, Element element, NodeIdentity parentIdentity, INodeMutator mutator)
    {
        // 虚拟列表的子层由窗口物化器在测量期同步（内容节点是列表节点自持的），不归元素树协调，
        // 否则协调器会把内部内容节点当作过期子节点删掉。
        var selfHeldChildren = element is LazyListElement or LazyGridElement or LazyStaggeredGridElement or PagerElement
            // 数值框、月历网格与时间面板的内嵌子节点是节点自持子层（同上），协调器不得删改其子层；
            // 文本字段的光标子节点同理（节点自持并在自身量测里摆放）。
            || element is NumericUpDownElement or CalendarGridElement or TimePickerPanelElement or TextFieldElement;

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
    /// 糖形态（<see cref="PopupElement"/>）内容与定义直接来自元素字段，锚节点即糖自身节点。</summary>
    void ReconcilePopupContent(Node anchorNode, Element element, NodeIdentity anchorIdentity, INodeMutator mutator)
    {
        Element? content = null;
        Element? defaultButton = null;
        var isOpen = false;
        if (element is PopupElement sugar)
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
        }
        else
        {
            return;
        }

        // 工厂 Update 已先行跑完 Modifiers.Set，modifier 节点必然存在（防御：缺失则等下一趟）。
        if (anchorNode.Modifiers.Find<PopupAnchorModifierNode>() is not { } anchor)
            return;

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
        ReconcileChildList(parent, children, i => SegmentOf(children[i], firstIndex + i), parentIdentity, mutator);

    private void ReconcileChildList(
        Node parent,
        IReadOnlyList<Element> children,
        Func<int, object> segmentOf,
        NodeIdentity parentIdentity,
        INodeMutator mutator,
        bool hardRemove = false)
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
                    EvictIdentity(keyed.Identity);
                    node = CreateForExpansion(childElement, expansion);
                    node.Identity = identity;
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
                        NodeFactory.ExpectedNodeType(childElement.Kind) != candidate.GetType())
                        continue;

                    if (childElement is IComponentElementAccess access &&
                        _factory.Components.RecordOfWrapper(candidate) is { } owner &&
                        !ReferenceEquals(owner.Component, access.ComponentCore))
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

            _factory.Update(node, childElement);

            // 元素在离场保留期间重新出现：取消离场，回到正常参与。
            if (node.Exiting)
            {
                node.Exiting = false;
                _onNodeExitCancelled?.Invoke(node);
            }

            SyncChildren(node, childElement, expansion, identity, mutator);

            desired.Add(node);
        }

        foreach (var oldNode in oldChildren)
        {
            if (used.Contains(oldNode) || !ReferenceEquals(oldNode.Parent, parent))
                continue;

            // 带离场过渡的旧节点先保留播完离场（标记 Exiting），到期由引擎摘除；
            // 硬拆除（外部终止）跳过保留直接摘除并取消离场登记。
            var transitionNode = oldNode.Modifiers.Find<EnterExitTransitionNode>();
            if (transitionNode?.Exit is not null && !hardRemove)
            {
                if (!oldNode.Exiting)
                {
                    oldNode.Exiting = true;
                    // 必须失效绘制：同步剪枝只访脏子树，不失效则退场节点永不被访到、
                    // PlayExit 启动不了（程序化关闭无顺带失效时淡出不播的根因）。
                    oldNode.InvalidateDraw();
                    _onNodeExiting?.Invoke(oldNode, transitionNode.GetExitDurationNanos());
                }

                continue;
            }

            if (oldNode.Exiting)
            {
                oldNode.Exiting = false;
                _onNodeExitCancelled?.Invoke(oldNode);
            }

            EvictIdentity(oldNode.Identity);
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

    /// <summary>
    /// 引擎子树重渲染入口：只协调该组件包装节点的子层（组件已由登记表重新渲染过）。
    /// </summary>
    internal void ReconcileComponentSubtree(Node wrapper, Element componentElement, INodeMutator mutator) =>
        ReconcileChildren(wrapper, componentElement, wrapper.Identity ?? new NodeIdentity(null, 0), mutator);

    IReadOnlyList<Element> ChildrenOf(Element element, NodeIdentity parentIdentity) => element switch
    {
        IComponentElementAccess component => new[] { _factory.Components.RenderedOf(component.ComponentCore) },
        ContainerElement container => container.Children,
        ScrollElement scroll => scroll.Children,
        DatePickerElement datePicker => DatePickerChildren(datePicker, parentIdentity),
        TimePickerElement timePicker => TimePickerChildren(timePicker, parentIdentity),
        _ => Array.Empty<Element>(),
    };

    /// <summary>日期选择器的合成子元素：只读选择头锚点 + 模态浮层月历面板。</summary>
    IReadOnlyList<Element> DatePickerChildren(DatePickerElement picker, NodeIdentity identity)
    {
        var headerText = picker.SelectedDate is { } date
            ? date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : picker.Placeholder;

        return DropdownChildren(
            identity,
            SelectionHeader(identity, headerText, picker.Expanded, picker.Enabled, picker.Width, picker.Style,
                picker.OnToggleExpand, FocusSelectedCell),
            picker.Expanded,
            new Element[] { new CalendarGridElement
            {
                SelectedDate = picker.SelectedDate,
                Today = picker.Today,
                OnDateSelected = picker.OnDateSelected,
                Enabled = picker.Enabled,
                Style = picker.Style,
            } },
            picker.OnDismissRequest, onClosed: picker.OnClosed);
    }

    /// <summary>时间选择器的合成子元素：只读选择头锚点 + 模态浮层时分步进面板。</summary>
    IReadOnlyList<Element> TimePickerChildren(TimePickerElement picker, NodeIdentity identity)
    {
        var headerText = picker.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        return DropdownChildren(
            identity,
            SelectionHeader(identity, headerText, picker.Expanded, picker.Enabled, picker.Width, picker.Style,
                picker.OnToggleExpand, FocusFirstColumn),
            picker.Expanded,
            new Element[] { new TimePickerPanelElement
            {
                Value = picker.Value,
                OnValueChange = picker.OnValueChange,
                MinuteStep = picker.MinuteStep,
                Enabled = picker.Enabled,
                Style = picker.Style,
            } },
            picker.OnDismissRequest, onClosed: picker.OnClosed);
    }

    /// <summary>
    /// 日期/时间选择头合成（与 ComboBox 只读头同形）：文本+箭头行 + 点击/聚焦/键盘/语义件 +
    /// 开焦桥接（排在浮层修饰器之前），浮层修饰器由 DropdownChildren 追加。头样式按旧选择头节点口径
    ///（SolidBackground 按钮样底、聚焦下边框 Accent、箭头字形居中距右 16）。
    /// </summary>
    Element SelectionHeader(
        NodeIdentity identity, string text, bool expanded, bool enabled, double width, TextStyle style,
        Action onToggle, Func<Node, bool> focusOnOpen)
    {
        if (!_selectionHeaderStates.TryGetValue(identity, out var headerState))
        {
            var newSource = new InteractionSource();
            headerState = (newSource, new Focusable { InteractionSource = newSource });
            _selectionHeaderStates[identity] = headerState;
        }

        var (source, focusable) = headerState;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.Text, text);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (!expanded)
                onToggle();
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (expanded)
                onToggle();
        }));

        bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            switch (keyEvent.Key)
            {
                case Key.Space:
                case Key.Enter:
                    onToggle();
                    return true;
                case Key.Down when !expanded:
                    onToggle();
                    return true;
                default:
                    return false;
            }
        }

        void DrawHeader(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = source.CaptureState(theme, enabled);
            var fill = !enabled ? theme.ControlFillColorDisabled
                : state.Pressed ? theme.SolidBackgroundFillColorSecondary
                : state.Hovered ? theme.SolidBackgroundFillColorTertiary
                : theme.SolidBackgroundFillColorBase;
            scope.Fill(bounds, radius, fill);
            scope.Stroke(
                bounds,
                radius,
                enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled,
                1);
            if (enabled && state.KeyboardFocused)
            {
                scope.Fill(
                    new Rect(bounds.X + 1, bounds.Bottom - 3, Math.Max(0, bounds.Width - 2), 2),
                    CornerRadius.Zero,
                    theme.AccentFillColorDefault);
            }
        }

        void DrawChevron(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.FillGlyph(
                expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
        }

        var chevron = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new CustomDrawElement(null, DrawChevron)
                .Then(new SizeElement(12, 12)),
        };
        var spacer = new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var row = new ContainerElement
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new TextElement { Text = text, Style = style },
                spacer,
                chevron,
            },
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new ClickableElement(onToggle) { Enabled = enabled, InteractionSource = source }
                .Then(new FocusableElement(interactionSource: source, existingNode: focusable))
                .Then(new KeyHandlerElement(OnKey))
                .Then(new SemanticsElement(semantics))
                .Then(new PopupFocusBridgeElement(focusOnOpen))
                .Then(new SizeElement(width > 0 ? width : 200, null))
                .Then(new MinSizeElement(null, 32))
                .Then(new CustomDrawElement(null, DrawHeader))
                .Then(new PaddingElement(new Thickness(12, 8, 10, 8))),
            Children = new Element[] { row },
        };
    }

    /// <summary>开浮层落焦：选中日格优先，其次今天格，其次首格（自旧 DatePickerNode.FocusSelectedCell 平移）。</summary>
    static bool FocusSelectedCell(Node subtree)
    {
        CalendarGridNode.CalendarDayCellNode? first = null;
        CalendarGridNode.CalendarDayCellNode? todayCell = null;
        CalendarGridNode.CalendarDayCellNode? selectedCell = null;
        CollectCells(subtree);

        void CollectCells(Node node)
        {
            foreach (var child in node.Children)
            {
                if (child is CalendarGridNode.CalendarDayCellNode cell)
                {
                    first ??= cell;
                    if (cell.IsToday)
                        todayCell = cell;
                    if (cell.Selected)
                        selectedCell = cell;
                }

                CollectCells(child);
            }
        }

        var target = selectedCell ?? todayCell ?? first;
        return target is not null && target.Focusable.RequestFocus();
    }

    /// <summary>开浮层落焦：首列（自旧 TimePickerNode.FocusFirstColumn 平移）。</summary>
    static bool FocusFirstColumn(Node subtree)
    {
        foreach (var child in subtree.Children)
        {
            if (child is TimePickerPanelNode.TimeColumnNode column)
                return column.Focusable.RequestFocus();

            if (FocusFirstColumn(child))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 下拉类控件的合成子元素：锚点 + 模态浮层菜单（竖排面板），供日期/时间选择器的合成子元素共用。
    /// 面板底/边取当前主题语义色（SolidBackgroundFillColorQuarternary 实色 / CardStrokeColorDefault，Peek 读：
    /// 实色而非卡片半透明色——独立弹窗窗背后是桌面，半透明会透出底色发灰，如 WinUI 无亚克力时的实色回退）。
    /// 合成发生在协调期、无组合跟踪帧，主题切换经上层重组合重新合成即更新）。
    /// 内容竖排外包一层滚动视口：高度超 MaxPopupHeight（已在 PopupNode 量测端封顶）时可滚，
    /// 状态按宿主身份路径缓存在协调器上（合成元素每帧新建、状态必须同实例）。
    /// </summary>
    IReadOnlyList<Element> DropdownChildren(
        NodeIdentity identity,
        Element anchor, bool expanded, IReadOnlyList<Element> items, Action? onDismissRequest,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top,
        double maxPopupHeight = double.PositiveInfinity,
        Action? onClosed = null)
    {
        var theme = ThemeAmbient.Peek;
        if (!_dropdownScrollStates.TryGetValue(identity, out var scrollState))
        {
            scrollState = new ScrollState();
            _dropdownScrollStates[identity] = scrollState;
        }

        // 日期/时间面板无裂开：居中项关闭，两类动画状态恒空（ComboBox 的裂开在组件内自持）。

        // 面板本体：阴影绘制在背景之前（不被本层圆角裁剪裁边），再次静态圆角裁剪。
        Modifier panelModifier = Modifier.Empty;
        panelModifier = panelModifier.Then(new DropShadowElement(
            CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)));
        panelModifier = panelModifier
            // 浮层圆角 8（Win11 OverlayCornerRadius；模板 PopupBorder 本身未设、由 Popup 覆盖层统一）。
            .Then(new ClipElement(radius: CornerRadius.All(8)))
            .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1));

        // 外层 Padding 提供阴影扩散空间（装饰归内容：量测尺寸含该空间，定位排除装饰计算）。
        var panelBody = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = panelModifier,
            Children = new Element[]
            {
                new ScrollElement
                {
                    State = scrollState,
                    FillCrossAxis = false,
                    Children = new Element[]
                    {
                        new ContainerElement
                        {
                            Layout = LayoutKind.Column,
                            // 项横向拉满面板宽（WinUI 菜单项语义）：命中区与视觉一致，不只文字宽。
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            // 面板内边距 4（呈现器内边距 + 项高亮内缩观感）。
                            Padding = new Thickness(4, 4, 4, 4),
                            Children = items,
                        },
                    },
                },
            },
        };
        var decorated = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Padding = PopupShadow.Insets,
            Modifier = Modifier.Empty,
            Children = new Element[] { panelBody },
        };

        // 浮层定义以 anchor modifier 挂在锚点元素上（锚点=选择头/菜单锚）。
        var anchored = anchor with
        {
            Modifier = anchor.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = expanded,
                IsLightDismissEnabled = true,
                OnDismissRequest = onDismissRequest,
                OnClosed = onClosed,
                PlacementMode = placementMode,
                CenterItemIndex = -1,
                // MaxPopupHeight 口径为面板可见高（排除装饰）；装饰边距与外层 Padding 同值同源，
                // 内容根量测时再加回边距作总上限，视口高不被边距吃掉。
                MaxPopupHeight = maxPopupHeight,
                DecorationInsets = PopupShadow.Insets,
            }),
        };
        return new Element[] { anchored };
    }
}
