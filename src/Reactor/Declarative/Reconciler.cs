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

    // 合成下拉项的组件实例按（宿主身份，索引）缓存：项组件持有交互源/焦点态（有状态），
    // 跨宿主共享会串扰悬停/焦点并击穿登记表单亲假设；同宿主内复用避免每次合成新建记录。
    private readonly Dictionary<(NodeIdentity, int), ComboBoxItemComponent> _synthesizedComboBoxItems = new();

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
        foreach (var key in _popupShadowStates.Keys.Where(k => IsAtOrUnder(k, identity)).ToList())
            _popupShadowStates.Remove(key);
        foreach (var key in _synthesizedComboBoxItems.Keys.Where(k => IsAtOrUnder(k.Item1, identity)).ToList())
            _synthesizedComboBoxItems.Remove(key);
    }

    // 合成下拉面板的滚动状态按宿主节点身份缓存：面板是协调期合成的元素树，每次渲染都是新元素实例，
    // 滚动状态却须长期持有（新实例会重置偏移）；键用下拉宿主的身份路径（树位置稳定即键稳定）。
    private readonly Dictionary<NodeIdentity, ScrollState> _dropdownScrollStates = new();

    // 面板裂开/阴影淡入状态按宿主身份缓存、仅在打开沿新建（同实例保证描述符稳定）；
    // 关闭保留引用待下个打开沿替换（容器关闭时内容不建节点、不绘制）。
    private readonly Dictionary<NodeIdentity, (bool WasExpanded, SplitClipState? Split, ShadowFadeState? ShadowFade)> _popupShadowStates = new();

    // 面板离场保活时长：选中后短淡出即可（无收拢动画，WinUI 现状为跳变切除）；规格须共享同一实例（描述符相等按引用）。
    // 最外装饰层与面板本体各挂一份 Exit(Fade)：留存时长按被移除的直接子节点（装饰层）算，淡出分层生效。
    private static readonly TweenSpec<float> SplitAnimationSpec = new(120);


    public Reconciler(
        NodeFactory factory,
        INodeMutator? mutator = null,
        Action<Node, long>? onNodeExiting = null,
        Action<Node>? onNodeExitCancelled = null)
    {
        _factory = factory;
        _defaultMutator = mutator ?? new NodeMutator();
        _onNodeExiting = onNodeExiting;
        _onNodeExitCancelled = onNodeExitCancelled;
    }

    /// <summary>用默认 mutator 协调。测试和不关心变更批次的调用方使用这个重载。</summary>
    public Node Reconcile(Node? root, Element element) =>
        Reconcile(root, element, _defaultMutator);

    /// <summary>把本轮结构变更记录到指定的变更集里。</summary>
    public Node Reconcile(Node? root, Element element, INodeMutator mutator)
    {
        var identity = new NodeIdentity(null, SegmentOf(element, 0));
        if (root is null || !Matches(root, element, identity))
            return Create(element, identity, mutator);

        _factory.Update(root, element);
        root.Identity = identity;
        ReconcileChildren(root, element, identity, mutator);
        return root;
    }

    private Node Create(Element element, NodeIdentity identity, INodeMutator mutator)
    {
        var node = _factory.Create(element);
        node.Identity = identity;
        _factory.Update(node, element);
        ReconcileChildren(node, element, identity, mutator);
        return node;
    }

    bool Matches(Node node, Element element, NodeIdentity identity) =>
        _factory.CanReuse(node, element) &&
        (node.Identity is null || identity.Equals(node.Identity));

    static object SegmentOf(Element element, int index) =>
        element.Key is { } key ? key.Value : index;

    private void ReconcileChildren(Node parent, Element element, NodeIdentity parentIdentity, INodeMutator mutator)
    {
        // 虚拟列表的子层由窗口物化器在测量期同步（内容节点是列表节点自持的），不归元素树协调，
        // 否则协调器会把内部内容节点当作过期子节点删掉。
        var selfHeldChildren = element is LazyListElement or LazyGridElement or LazyStaggeredGridElement or PagerElement
            // 可编辑锚点、数值框、月历网格与时间面板的内嵌子节点是节点自持子层（同上），协调器不得删改其子层；
            // 文本字段的光标子节点同理（节点自持并在自身量测里摆放）。
            || element is EditableExposedDropdownAnchorElement or NumericUpDownElement or CalendarGridElement or TimePickerPanelElement or TextFieldElement;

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
        IReadOnlyList<Element> contentChildren = isOpen
            ? new[] { content! }
            : Array.Empty<Element>();
        // 内容子恒用字符串段：离场保留期间重开走复活分支（原节点取消退场），
        // 位置序号段会被排除在复活身份表外、新旧并存撞内容根单子上限。
        ReconcileChildList(contentRoot, contentChildren, _ => "$content", popupIdentity, mutator);

        // 默认按钮在内容子树同步完成后按已同步标记解析回填共享状态。
        anchor.State.DefaultButton = NodeFactory.ResolveDefaultButton(contentRoot, defaultButton);

        // 内容结构变化只脏弹窗树；同步标脏锚点链，保证本次提交后的宿主同步能到达锚节点执行 SyncPopup
        //（开闭/位置），不依赖其他状态变化顺带脏宿主树。
        anchorNode.InvalidateMeasure();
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
        INodeMutator mutator)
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
                    node = _factory.Create(childElement);
                    node.Identity = identity;
                    mutator.ReplaceChild(parent, keyed, node);
                }
            }
            else if (childElement.Key is null)
            {
                // 位置兜底：首个未用、非离场、类型匹配的旧节点（兼容无身份的手动建树）。
                foreach (var candidate in oldChildren)
                {
                    if (!used.Contains(candidate) && !candidate.Exiting &&
                        NodeFactory.ExpectedNodeType(childElement.Kind) == candidate.GetType())
                    {
                        node = candidate;
                        used.Add(candidate);
                        break;
                    }
                }
            }

            if (node is null)
            {
                node = _factory.Create(childElement);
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

            ReconcileChildren(node, childElement, identity, mutator);
            desired.Add(node);
        }

        foreach (var oldNode in oldChildren)
        {
            if (used.Contains(oldNode) || !ReferenceEquals(oldNode.Parent, parent))
                continue;

            // 带离场过渡的旧节点先保留播完离场（标记 Exiting），到期由引擎摘除；
            // 其余立即移除。
            var transitionNode = oldNode.Modifiers.Find<EnterExitTransitionNode>();
            if (transitionNode?.Exit is not null)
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

    Element SynthesizedComboBoxItem(NodeIdentity hostIdentity, int index, ComboBoxItemProps props)
    {
        var key = (hostIdentity, index);
        if (!_synthesizedComboBoxItems.TryGetValue(key, out var component))
        {
            component = new ComboBoxItemComponent();
            _synthesizedComboBoxItems[key] = component;
        }

        return new ComponentElement<ComboBoxItemProps>(component, props);
    }

    IReadOnlyList<Element> ChildrenOf(Element element, NodeIdentity parentIdentity) => element switch
    {
        IComponentElementAccess component => new[] { _factory.Components.RenderedOf(component.ComponentCore) },
        ContainerElement container => container.Children,
        DropdownMenuElement dropdown => DropdownChildren(
            parentIdentity,
            dropdown.Anchor, dropdown.Expanded, dropdown.Items, dropdown.OnDismissRequest,
            dropdown.PlacementMode, dropdown.CenterItemIndex, dropdown.MaxPopupHeight,
            onClosed: dropdown.OnClosed),
        ExposedDropdownElement exposed => DropdownChildren(
            parentIdentity,
            new ExposedDropdownAnchorElement
            {
                Text = exposed.Value,
                Expanded = exposed.Expanded,
                OnClick = exposed.OnToggleExpand,
                Enabled = exposed.Enabled,
                Width = exposed.Width,
                Style = exposed.Style,
                // 关闭态打字跳转：选项表与选中回写由选择器元素透传（与打开态点选同一回调）。
                TypeAheadOptions = exposed.Options,
                TypeAheadOnSelect = exposed.OnSelect,
            },
            exposed.Expanded,
            exposed.Options.Select((option, index) => SynthesizedComboBoxItem(parentIdentity, index, new ComboBoxItemProps(
                () => exposed.OnSelect(option), exposed.Enabled,
                new Element[] { new TextElement { Text = option, Style = exposed.Style } },
                Selected: index == exposed.SelectedIndex))).ToArray(),
            exposed.OnDismissRequest,
            FlyoutPlacementMode.Top,
            exposed.CenterItemIndex >= 0 ? exposed.CenterItemIndex : exposed.SelectedIndex,
            exposed.MaxPopupHeight, matchAnchorWidth: true, onClosed: exposed.OnClosed),
        ScrollElement scroll => scroll.Children,
        EditableExposedDropdownElement editable => EditableDropdownChildren(editable, parentIdentity),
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
            new ExposedDropdownAnchorElement
            {
                Text = headerText,
                Expanded = picker.Expanded,
                OnClick = picker.OnToggleExpand,
                Enabled = picker.Enabled,
                Width = picker.Width,
                Style = picker.Style,
            },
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
            new ExposedDropdownAnchorElement
            {
                Text = headerText,
                Expanded = picker.Expanded,
                OnClick = picker.OnToggleExpand,
                Enabled = picker.Enabled,
                Width = picker.Width,
                Style = picker.Style,
            },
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

    /// <summary>可编辑下拉的合成子元素：锚点 + 模态浮层菜单（选项按输入子串过滤、忽略大小写）。</summary>
    IReadOnlyList<Element> EditableDropdownChildren(EditableExposedDropdownElement editable, NodeIdentity identity)
    {
        var filter = editable.Value;
        var matches = editable.Options
            .Where(option => filter.Length == 0 ||
                option.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        void Submit()
        {
            editable.OnSelect(matches.Length > 0 ? matches[0] : filter);
        }

        var items = matches.Select((option, index) => SynthesizedComboBoxItem(identity, index, new ComboBoxItemProps(
            () => editable.OnSelect(option), editable.Enabled,
            new Element[] { new TextElement { Text = option, Style = editable.Style } }))).ToArray();

        // Enter 提交须经锚点的 OnDone 转发：锚点元素在工厂更新时把 OnDone 接到工厂闭包，
        // 这里把提交动作挂到更新路径里（EditableDropdownAnchor 元素的 OnDone 由工厂据此回填）。
        return DropdownChildren(
            identity,
            new EditableExposedDropdownAnchorElement
            {
                Value = editable.Value,
                OnValueChange = editable.OnValueChange,
                Expanded = editable.Expanded,
                OnToggleExpand = editable.OnToggleExpand,
                Enabled = editable.Enabled,
                Width = editable.Width,
                Style = editable.Style,
                // Enter 提交经元素 OnDone 透传（工厂在创建/更新 EditableDropdown 节点时注入）。
                OnDone = Submit,
            },
            editable.Expanded,
            items,
            editable.OnDismissRequest,
            FlyoutPlacementMode.Top, -1, editable.MaxPopupHeight, matchAnchorWidth: true,
            onClosed: editable.OnClosed);
    }

    /// <summary>
    /// 下拉类控件的合成子元素：锚点 + 模态浮层菜单（竖排面板），供 DropdownMenu 与 ExposedDropdown 共用。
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
        int centerItemIndex = -1,
        double maxPopupHeight = double.PositiveInfinity,
        bool matchAnchorWidth = false,
        Action? onClosed = null)
    {
        var theme = ThemeAmbient.Peek;
        if (!_dropdownScrollStates.TryGetValue(identity, out var scrollState))
        {
            scrollState = new ScrollState();
            _dropdownScrollStates[identity] = scrollState;
        }

        // ComboBox 非编辑形态的 SplitOpen：面板从居中项行竖直裂开。枢轴占比按项数/上限/当前偏移估算
        //（项高按菜单项最小高 36 的既有估算口径；精确高要等量测，动画只认量测前可得的近似）。
        // 选择器类面板宽对齐选择头（WinUI ComboBox 弹出层与框体等宽）；菜单/日历面板按内容宽。
        // 定宽钉在列容器上（而非面板外层）：列拿到定宽约束后 Stretch 两趟以约束宽为目标，项整行拉满；
        // 钉在外层会在 Box/Scroll 层逐级丢 MinWidth（面板宽对了但项仍按内容宽）。
        // 裁剪状态：打开沿新建（裁剪从枢轴行裂开）；会话内复用同一实例保持描述符稳定。
        _popupShadowStates.TryGetValue(identity, out var shadowEntry);
        SplitClipState? splitState = shadowEntry.Split;
        ShadowFadeState? shadowFade = shadowEntry.ShadowFade;
        if (expanded && !shadowEntry.WasExpanded)
        {
            splitState = centerItemIndex >= 0 && items.Count > 0
                ? new SplitClipState(_factory.FrameClock, centerItemIndex)
                : null;
            // 阴影延迟淡入与裂开动画同开同关，但状态独立（容器内部只管阴影 alpha，不归 SplitClip）。
            shadowFade = splitState is not null ? new ShadowFadeState(_factory.FrameClock) : null;
        }

        _popupShadowStates[identity] = (expanded, splitState, shadowFade);

        // 面板本体：阴影同步在链首（DropShadow 之前改规格 alpha），阴影绘制其次（背景之前、不被本层
        // 圆角裁剪裁边），再次静态圆角裁剪；裂开裁剪窗挂在最外装饰层（见下方 decorated），
        // 背景/边框/阴影与内容一起被裁剪窗揭示（对齐 WinUI SplitOpen 作用于整个 PopupBorder）。
        // 阴影淡入只缩放规格 alpha、不走节点透明度（透明度沿子树级联会连带面板本体）。
        Modifier panelModifier = shadowFade is not null
            ? new CustomDrawElement(shadowFade, shadowFade.SyncAlpha)
            : Modifier.Empty;
        panelModifier = panelModifier.Then(new DropShadowElement(
            CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)));
        panelModifier = panelModifier
            // 浮层圆角 8（Win11 OverlayCornerRadius；模板 PopupBorder 本身未设、由 Popup 覆盖层统一）。
            .Then(new ClipElement(radius: CornerRadius.All(8)))
            .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1));
        Modifier? columnModifier = null;
        if (matchAnchorWidth)
        {
            var anchorWidth = anchor switch
            {
                ExposedDropdownAnchorElement exposedAnchor => exposedAnchor.Width,
                EditableExposedDropdownAnchorElement editableAnchor => editableAnchor.Width,
                _ => 0,
            };
            if (anchorWidth > 0)
                columnModifier = new SizeElement(anchorWidth, null);
        }
        if (splitState is not null)
        {
            // 离场保活：节点留树上播短淡出（120ms）；入场不挂过渡（裁剪窗由 SplitClipState 逐帧驱动内缩，内容不缩放）。
            panelModifier = panelModifier.Then(
                new TransitionElement(Transition.Exit(Transition.Fade), SplitAnimationSpec));
        }

        // 外层 Padding 提供阴影扩散空间（装饰归内容：量测尺寸含该空间，定位排除装饰计算）。
        // 裂开裁剪窗挂最外层（见下方 decorated）：背景随裁剪窗展开揭示，阴影在窗内由本层延迟淡入在播完后浮现（WinUI 录屏口径）。
        // 离场保留靠最外层 Exit(Fade)（直接子节点判定时认得着），面板本体的 Exit(Fade) 同步淡出。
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
                            // 面板内边距：选择器类（ComboBox）按模板 ItemsPresenter Margin(0,4)
                            // （上下 4、左右 0，项外边距 5,2 由项绘制内缩承担）；
                            // 菜单类沿用 4（呈现器内边距 + 项高亮内缩观感）。居中滚/裁剪枢轴的累计高
                            // 已把上内边距计入（见 PopupNode/SplitClip），改此值同步生效。
                            Padding = matchAnchorWidth ? new Thickness(0, 4, 0, 4) : new Thickness(4, 4, 4, 4),
                            Modifier = columnModifier ?? Modifier.Empty,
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
            // 裂开动画：裁剪同步在链首（与 Clip 同帧：先改内缩再推剪），外层 Clip 圆角 = 面板圆角 + 左边距
            //（阴影最外层弧度近似）；离场保留由 Exit(Fade) 承担（入场不挂淡入，揭示全靠裁剪窗）。
            Modifier = splitState is not null
                ? new CustomDrawElement(splitState, splitState.SyncClip)
                    .Then(new ClipElement(radius: CornerRadius.All(8 + PopupShadow.Insets.Left)))
                    .Then(new TransitionElement(Transition.Exit(Transition.Fade), SplitAnimationSpec))
                : Modifier.Empty,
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
                CenterItemIndex = centerItemIndex,
                // MaxPopupHeight 口径为面板可见高（排除装饰）；装饰边距与外层 Padding 同值同源，
                // 内容根量测时再加回边距作总上限，视口高不被边距吃掉。
                MaxPopupHeight = maxPopupHeight,
                DecorationInsets = PopupShadow.Insets,
            }),
        };
        return new Element[] { anchored };
    }
}
