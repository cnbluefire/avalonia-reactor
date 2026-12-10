using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Reactor.Core;

internal enum NodeKind
{
    Container,
    Text,
    Image,
    Path,
    Custom,

    /// <summary>组合式开关类控件的容器节点（Switch/Checkbox/RadioButton 共用，与普通容器区分复用）。</summary>
    Toggle,

    /// <summary>组合式按钮容器节点（ButtonControl 组装，防与普通容器跨型复用）。</summary>
    Button,

    /// <summary>组合式标签容器节点（TabControl 组装，防与普通容器跨型复用）。</summary>
    Tab,

    /// <summary>组合式标签行容器节点（TabRowControl 组装，防与普通容器跨型复用）。</summary>
    TabRow,

    /// <summary>组合式菜单项容器节点（MenuItemControl 组装，防与普通容器跨型复用）。</summary>
    MenuItem,

    /// <summary>组合式进度指示器容器节点（ProgressControl 组装，防与普通容器跨型复用）。</summary>
    Progress,

    /// <summary>组合式滑杆容器节点（SliderControl 组装，防与普通容器跨型复用）。</summary>
    Slider,

    /// <summary>组合式双端滑杆容器节点（RangeSliderControl 组装，防与普通容器跨型复用）。</summary>
    RangeSlider,

    /// <summary>双端滑杆单拇指子容器节点（仅语义/焦点定位，由定位布局修饰符摆放）。</summary>
    RangeThumb,

    /// <summary>组合式滚动条容器节点（ScrollbarControl 组装，防与普通容器跨型复用）。</summary>
    Scrollbar,

    /// <summary>组件元素包装节点（ComponentElement 的透明容器，防与普通容器跨型复用）。</summary>
    Component,
}

/// <summary>节点失效的阶段（对应 Compose 的 measure/arrange/draw 三阶段失效）。</summary>
public enum InvalidationPhase
{
    /// <summary>需重新测量（尺寸可能变化）。</summary>
    Measure,

    /// <summary>需重新摆放（位置变化，尺寸不变）。</summary>
    Arrange,

    /// <summary>仅绘制内容变化，布局不变。</summary>
    Draw,
}

/// <summary>节点的稳定身份。跨帧保留，用来做新旧对比和状态绑定。</summary>
public readonly record struct NodeId(long Value)
{
    private static long _next;

    public static NodeId Next() => new(Interlocked.Increment(ref _next));

    public override string ToString() => $"n{Value}";
}

/// <summary>
/// 长期存在的 UI 节点。它同时是 Compose 意义上的 Measurable 和 Placeable：
/// 父容器先 Measure 它，再 PlaceAt 它；它保存父子关系、相对位置、测量结果和 modifier 链。
/// 它不保存声明式参数（那是 Element 的职责）。
/// </summary>
internal abstract class Node : Placeable, Measurable, IStateObserver
{
    private readonly NodeList _children;
    private Node[]? _zSortedChildren;
    private bool _zSortedDirty = true;
    private int _zIndex;
    private Point _relativePosition;
    private MeasureResult? _measureResult;
    private MeasureScope? _measureScope;
    private Constraints? _lastConstraints;
    private bool _isPlaced;
    private bool _isSelfDrawValid;
    private bool _subtreeVisualDirty = true;
    private LayoutCoordinates? _coordinates;
    private NodeCoordinator[] _layoutCoordinators = Array.Empty<NodeCoordinator>();
    private Dictionary<IStateObservation, int>? _observations;

    protected Node(NodeKind kind)
    {
        Id = NodeId.Next();
        Kind = kind;
        _children = new NodeList(this);
        Modifiers = new ModifierChain(this);
    }

    public NodeId Id { get; }

    public NodeKind Kind { get; }

    public Node? Parent { get; internal set; }

    public NodeList Children => _children;

    public ModifierChain Modifiers { get; }

    /// <summary>
    /// 最外层 <see cref="LayoutModifierNode"/> 的 coordinator；没有 layout modifier 时为 null。
    /// 内层 coordinator 从它沿 <see cref="NodeCoordinator.Inner"/> 取得。
    /// </summary>
    public NodeCoordinator? OuterCoordinator =>
        _layoutCoordinators.Length > 0 ? _layoutCoordinators[0] : null;

    /// <summary>
    /// 找到某个 layout modifier 对应的 coordinator。链上的 coordinator 与
    /// <see cref="ModifierChain"/> 里 layout modifier 的出现顺序一一对应。
    /// 只用于绘制阶段切换 layout 空间；未测量时返回 null。
    /// </summary>
    internal NodeCoordinator? FindLayoutCoordinator(LayoutModifierNode modifier)
    {
        var index = 0;
        foreach (var candidate in Modifiers)
        {
            if (candidate is not LayoutModifierNode layout)
                continue;

            if (ReferenceEquals(layout, modifier))
                return index < _layoutCoordinators.Length ? _layoutCoordinators[index] : null;

            index++;
        }

        return null;
    }

    /// <summary>容器的测量/摆放策略。Compose 的 MeasurePolicy。</summary>
    public MeasurePolicy MeasurePolicy { get; set; } = LeafMeasurePolicy.Instance;

    /// <summary>父节点摆放到本节点上的相对位置。Compose 的 LayoutCoordinates.position。</summary>
    public Point RelativePosition => _relativePosition;

    /// <summary>本节点的坐标系。命中、坐标转换和指针事件本地化都从这里取变换。</summary>
    public LayoutCoordinates Coordinates => _coordinates ??= new LayoutCoordinates(this);

    /// <summary>
    /// 本节点原点的布局位置，不含 <see cref="GraphicsLayer.Transform"/>。
    /// 绘制和旧后端使用它；需要视觉坐标时用 <see cref="Coordinates"/>。
    /// </summary>
    public Point PositionInRoot => Position;

    /// <summary>本节点第一个 <see cref="GraphicsLayer"/>。和合成后端保持同一取法。</summary>
    public GraphicsLayer? Layer => Modifiers.Find<GraphicsLayer>();

    /// <summary>
    /// 本节点是否为所在渲染树的根（由宿主在 SetRoot 时标记）：为根时坐标链到此为止，
    /// 不再向上累加逻辑父级。弹窗场景下同一节点实例同时挂在宿主逻辑树（协调器父级）与
    /// 弹窗渲染树（树根）中，靠此标记让 Position/坐标系只算弹窗树内的相对位置。
    /// </summary>
    internal bool IsTreeRoot { get; set; }

    /// <summary>绝对位置（根坐标系）。绘制和兼容代码使用它；布局内部用 RelativePosition。</summary>
    public Point Position => Parent == null || IsTreeRoot
        ? _relativePosition
        : new Point(Parent.Position.X + _relativePosition.X, Parent.Position.Y + _relativePosition.Y);

    public Size Size => MeasuredSize;

    public Rect Bounds => new(Position.X, Position.Y, Size.Width, Size.Height);

    public bool IsPlaced => _isPlaced;

    /// <summary>正在离场保留期间（协调器标记，播完即真正摘除）；期间不参与命中。</summary>
    internal bool Exiting { get; set; }

    /// <summary>协调器分配的稳定身份路径；测试或手动建树时可为空（协调时按位置兜底匹配）。</summary>
    internal NodeIdentity? Identity { get; set; }

    private bool _isVisible = true;

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value)
                return;

            _isVisible = value;
            InvalidateDraw();
        }
    }

    private double _opacity = 1;

    public double Opacity
    {
        get => _opacity;
        set
        {
            if (_opacity.Equals(value))
                return;

            _opacity = value;
            InvalidateDraw();
        }
    }

    /// <summary>兼容字段。Compose 的命中目标由 pointer input modifier 决定，不看这个值。</summary>
    public bool IsHitTestVisible { get; set; } = true;

    /// <summary>父容器可以通过 ParentData 读取的附加数据。Compose 的 ParentDataModifierNode 的简化版。</summary>
    public object? ParentData { get; set; }

    public int ZIndex
    {
        get => _zIndex;
        set
        {
            if (_zIndex == value)
                return;

            _zIndex = value;
            Parent?.MarkZSortedDirty();
            InvalidateDraw();
        }
    }

    /// <summary>节点上的附加数据。协调器用它保存 Key 等身份信息，Core 不解释它。</summary>
    public object? Tag { get; set; }

    public bool IsDrawValid { get; private set; }

    /// <summary>
    /// 本节点“自身内容”的绘制是否有效。Composition 后端每个 Node 只重录自己的内容，
    /// 不把子节点混进同一个 DrawList；因此需要和整棵树级别的 <see cref="IsDrawValid"/> 分开。
    /// </summary>
    public bool IsSelfDrawValid => _isSelfDrawValid;

    /// <summary>
    /// 本节点或任一后代的合成视觉同步输入（自身内容/尺寸/位置/透明度/结构）已变、尚未被后端树同步消费。
    /// 三条置位路径：三阶段失效冒泡、三者通用的量测重跑、摆放位置变化；置位同时标到祖先链。
    /// 后端树同步在处理节点时消费（清零），干净子树据此整棵剪枝不再逐节点到访同步。
    /// 新节点初始为脏，保证首次同步全量处理。
    /// </summary>
    internal bool SubtreeVisualDirty => _subtreeVisualDirty;

    internal void MarkSubtreeVisualDirty()
    {
        for (Node? node = this; node is not null; node = node.Parent)
            node._subtreeVisualDirty = true;
    }

    internal void ClearSubtreeVisualDirty() => _subtreeVisualDirty = false;

    public bool IsMeasureValid { get; private set; }

    public bool IsArrangeValid { get; private set; }

    public Node Add(params Node[] children)
    {
        foreach (var child in children)
            _children.Add(child);

        return this;
    }

    /// <summary>Compose 的 Measurable.Measure：测量并返回可摆放的 Placeable（就是本节点）。</summary>
    public Placeable Measure(Constraints constraints)
    {
        var scope = new MeasureScope(Density.Default, LayoutDirection.Ltr);
        MeasureInternal(constraints, scope);
        return this;
    }

    /// <summary>兼容旧调用：带上下文的测量。上下文里的密度/方向会传给 MeasureScope。</summary>
    public Size Measure(Constraints constraints, MeasureContext context)
    {
        var scope = new MeasureScope(context.Density, context.LayoutDirection, context.TextShaper);
        MeasureInternal(constraints, scope);
        return Size;
    }

    private void MeasureInternal(Constraints constraints, MeasureScope scope)
    {
        if (IsMeasureValid &&
            _lastConstraints is { } last &&
            last.Equals(constraints) &&
            _measureScope != null &&
            _measureScope.Density.Equals(scope.Density) &&
            _measureScope.LayoutDirection == scope.LayoutDirection)
        {
            return;
        }

        // 缓存命中时不执行、不更新观察；真正执行时，本轮读到的状态才会登记到本节点。
        using var observationScope = StateObservationTracker.Begin(this, StateObservationPhase.Measure);

        var result = MeasureWithLayoutModifiers(constraints, scope);
        _measureResult = result;
        _measureScope = scope;
        _lastConstraints = constraints;
        MeasuredSize = new Size(result.Width, result.Height);
        IsMeasureValid = true;
        IsArrangeValid = false;
        IsDrawValid = false;
        _isSelfDrawValid = false;
        // 重量测意味着尺寸可能已变：视觉同步输入置脏（祖先链一并标，覆盖窗口缩放等无失效事件入口）。
        MarkSubtreeVisualDirty();
        // 直接对子树量测（非根驱动）时祖先不会被失效冒泡波及：顺链清摆放合法位，
        // 保证祖先 PlaceAt 不剪掉本节点的新量测结果。
        for (Node? node = Parent; node is not null; node = node.Parent)
            node.IsArrangeValid = false;
    }

    /// <summary>
    /// 真正产生尺寸的地方。默认交给 MeasurePolicy；文本/图片等叶子节点可以覆盖。
    /// 返回值是 Compose 的 MeasureResult：尺寸 + 对齐线 + 摆放闭包。
    /// </summary>
    protected virtual MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var measurables = new List<Measurable>(_children.Count);
        foreach (var child in _children)
            measurables.Add(child);

        return MeasurePolicy.Measure(scope, measurables, constraints);
    }

    /// <summary>
    /// 把节点内容包进 layout modifier 链再测量。modifier 链第一个在最外层，
    /// 所以从尾到头包裹；没有 layout modifier 时直接走 <see cref="MeasureCore"/>。
    /// </summary>
    private MeasureResult MeasureWithLayoutModifiers(Constraints constraints, MeasureScope scope)
    {
        var modifiers = Modifiers.FindAll<LayoutModifierNode>().ToArray();
        if (modifiers.Length == 0)
        {
            _layoutCoordinators = Array.Empty<NodeCoordinator>();
            return MeasureCore(constraints, scope);
        }

        var coordinators = new NodeCoordinator[modifiers.Length];
        for (var i = 0; i < modifiers.Length; i++)
            coordinators[i] = new NodeCoordinator(this, modifiers[i]);

        for (var i = 0; i < coordinators.Length - 1; i++)
        {
            coordinators[i].Inner = coordinators[i + 1];
            coordinators[i + 1].Outer = coordinators[i];
        }

        _layoutCoordinators = coordinators;

        Measurable content = new ContentMeasurable(this, scope);
        for (var i = modifiers.Length - 1; i >= 0; i--)
            content = new LayoutModifierMeasurable(modifiers[i], content, this, scope, coordinators[i]);

        var placeable = content.Measure(constraints);
        return ((MeasureResultPlaceable)placeable).Result;
    }

    /// <summary>Compose 的 Placeable.PlaceAt：设置相对父节点的位置，然后执行本节点的摆放闭包。</summary>
    public override void PlaceAt(double x, double y)
    {
        var changed = !_isPlaced ||
                      !_relativePosition.X.Equals(x) ||
                      !_relativePosition.Y.Equals(y);

        // 子树摆放剪枝：位置未变且本子树摆放仍合法（期间无人沿本路径失效）时，
        // 子节点相对位置必然不变，跳过闭包下钻。判定必须在建立观察作用域之前：
        // 作用域释放时会以「本趟读集」提交观察差异，空读集会误删既有的摆放阶段观察。
        if (!changed && IsArrangeValid)
            return;

        // 摆放闭包在下面执行；闭包里读到的状态登记为 Arrange 阶段观察。
        using var observationScope = StateObservationTracker.Begin(this, StateObservationPhase.Arrange);

        _relativePosition = new Point(x, y);
        _isPlaced = true;
        IsArrangeValid = true;
        if (changed)
            MarkSubtreeVisualDirty();

        if (!changed && _measureResult == null)
            return;

        _measureResult?.PlaceChildren(new PlacementScope(
            this,
            _measureScope?.Density ?? Density.Default,
            _measureScope?.LayoutDirection ?? LayoutDirection.Ltr));
    }

    /// <summary>兼容旧调用：位置改由 Placeable.PlaceAt 处理，上下文只保留签名。</summary>
    public void Place(Point position, PlacementContext context) =>
        PlaceAt(position.X, position.Y);

    public void Place(Point position) => PlaceAt(position.X, position.Y);

    public override double Get(AlignmentLine alignmentLine) =>
        _measureResult != null && _measureResult.AlignmentLines.TryGetValue(alignmentLine, out var value)
            ? value
            : double.NaN;

    public virtual double MinIntrinsicWidth(double height) =>
        IntrinsicWithModifiers((content, _) => content.MinIntrinsicWidth(height));

    public virtual double MaxIntrinsicWidth(double height) =>
        IntrinsicWithModifiers((content, _) => content.MaxIntrinsicWidth(height));

    public virtual double MinIntrinsicHeight(double width) =>
        IntrinsicWithModifiers((content, _) => content.MinIntrinsicHeight(width));

    public virtual double MaxIntrinsicHeight(double width) =>
        IntrinsicWithModifiers((content, _) => content.MaxIntrinsicHeight(width));

    private double IntrinsicWithModifiers(Func<IntrinsicMeasurable, MeasureScope, double> measure)
    {
        using var observationScope = StateObservationTracker.Begin(this, StateObservationPhase.Measure);

        var scope = IntrinsicScope();
        IntrinsicMeasurable content = new ContentIntrinsicMeasurable(this, scope, IntrinsicChildren());

        var modifiers = Modifiers.FindAll<LayoutModifierNode>().ToArray();
        for (var i = modifiers.Length - 1; i >= 0; i--)
            content = new LayoutModifierIntrinsicMeasurable(modifiers[i], content, scope);

        return measure(content, scope);
    }

    // 节点“内容”的内在尺寸。默认来自 MeasurePolicy；叶子节点（例如 TextNode）
    // 覆盖这几个方法，就能让 intrinsic 也经过 layout modifier 折叠，而不用在
    // 公开的 Min/MaxIntrinsicWidth/Height 上另开一条绕过 modifier 的路。
    internal virtual double ContentMinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double height) =>
        MeasurePolicy.MinIntrinsicWidth(scope, children, height);

    internal virtual double ContentMaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double height) =>
        MeasurePolicy.MaxIntrinsicWidth(scope, children, height);

    internal virtual double ContentMinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double width) =>
        MeasurePolicy.MinIntrinsicHeight(scope, children, width);

    internal virtual double ContentMaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double width) =>
        MeasurePolicy.MaxIntrinsicHeight(scope, children, width);

    private MeasureScope IntrinsicScope() =>
        _measureScope ?? new MeasureScope(Density.Default, LayoutDirection.Ltr);

    private IReadOnlyList<IntrinsicMeasurable> IntrinsicChildren()
    {
        var result = new IntrinsicMeasurable[_children.Count];
        for (var i = 0; i < _children.Count; i++)
            result[i] = _children[i];
        return result;
    }

    /// <summary>
    /// 整棵树绘制入口。它先记录本节点自身内容，再按绘制顺序递归子节点。
    /// 保留式后端（旧 ReactorRoot / LayerHost）使用它。
    /// </summary>
    public void Draw(DrawList list, DrawContext context)
    {
        if (!IsVisible || Opacity <= 0)
            return;

        using var observationScope = StateObservationTracker.Begin(this, StateObservationPhase.Draw);

        // modifier 链必须包住“自身内容 + 子节点”：
        // Background 在子节点之前，Border 在子节点之后，Clip 同时裁到子节点。
        var scope = new DrawScope(this, list, context);
        Modifiers.Draw(scope, s =>
        {
            DrawCore(s);

            foreach (var child in PaintOrder())
                child.Draw(list, context);
        });
        scope.EnsureBalanced();

        IsDrawValid = true;
        _isSelfDrawValid = true;
        _subtreeVisualDirty = false;
    }

    /// <summary>
    /// 只记录本节点自身的内容：Modifier 链 + <see cref="DrawCore"/>，不包含任何子节点。
    /// Composition 后端让每个 Node 拥有一个 CompositionVisual，因此每个视觉对象只消费这一段内容。
    /// 这里记录的是根坐标；后端在重放时按 <see cref="Position"/> 平移到本地坐标。
    /// </summary>
    public void DrawSelf(DrawList list, DrawContext context)
    {
        using var observationScope = StateObservationTracker.Begin(this, StateObservationPhase.Draw);

        // 可见性和透明度属于视觉/合成属性，不在这里拦截。
        // 否则把 Opacity 从 0 改回 1 时没有失效信号，内容会永远为空。
        var scope = new DrawScope(this, list, context);
        Modifiers.Draw(scope, DrawCore);
        scope.EnsureBalanced();
        _isSelfDrawValid = true;
    }

    /// <summary>
    /// 记录自身内容，并切成“子节点之下”和“子节点之上”两层。
    ///
    /// 为什么需要两层：Composition 里一个视觉对象的内容总在它的子视觉之下，
    /// 而 Compose 的 modifier 允许在内容之后继续画（例如 Border 覆盖子节点）。
    /// <paramref name="content"/> 放进主视觉；<paramref name="overlay"/> 放进一个
    /// 排在最末的覆盖视觉，从而保持 Compose 的绘制顺序。
    /// </summary>
    public void DrawSelfSections(DrawList content, DrawList overlay, DrawContext context)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(overlay);

        using var observationScope = StateObservationTracker.Begin(this, StateObservationPhase.Draw);

        var list = new DrawList();
        var scope = new DrawScope(this, list, context);

        Modifiers.Draw(scope, s =>
        {
            DrawCore(s);
            s.ContentBoundary();
        });

        scope.EnsureBalanced();
        list.SplitAtContentBoundary(content, overlay);
        _isSelfDrawValid = true;
    }

    protected virtual void DrawCore(DrawScope scope)
    {
    }

    /// <summary>画序：ZIndex 升序，同 z 保持文档顺序。缓存到 zIndex 变化为止。</summary>
    public IReadOnlyList<Node> ZSortedChildren
    {
        get
        {
            if (_zSortedChildren == null || _zSortedDirty)
            {
                _zSortedChildren = _children
                    .Select((child, index) => (child, index))
                    .OrderBy(pair => pair.child.ZIndex)
                    .ThenBy(pair => pair.index)
                    .Select(pair => pair.child)
                    .ToArray();
                _zSortedDirty = false;
            }

            return _zSortedChildren;
        }
    }

    public IEnumerable<Node> PaintOrder() => ZSortedChildren;

    internal void MarkZSortedDirty()
    {
        _zSortedDirty = true;
    }

    internal void Detach()
    {
        Parent = null;
        _isPlaced = false;
        _relativePosition = Point.Zero;
    }

    /// <summary>
    /// 命中测试的唯一入口。对应 Compose 的 LayoutNode.hitTest：
    /// 只有带 PointerInputModifierNode 的节点进入结果，结果是“路径”而不是单节点。
    ///
    /// <paramref name="point"/> 使用根坐标系；这里先用 <see cref="Coordinates"/> 的逆矩阵
    /// 映射到本节点本地坐标，再开始遍历。因此祖先和自身的 GraphicsLayer 变换都会被反向应用。
    /// </summary>
    public HitTestResult HitTest(Point point, HitTestContext? context = null)
    {
        var result = new HitTestResult();
        var local = Coordinates.WindowToLocal(point);

        // 不可逆变换（例如缩放到 0）没有可命中的面积，直接返回空结果。
        if (!local.HasValue)
            return result;

        var path = new List<HitTestEntry>();
        HitTestLocal(context ?? new HitTestContext(), local.Value, path, result);
        return result;
    }

    /// <summary>
    /// 父节点遍历子节点时调用。入参是父节点本地坐标，先减去摆放位置，
    /// 再应用本节点 GraphicsLayer 的逆变换，最后在本地坐标里检查裁剪、边界和子节点。
    /// </summary>
    internal bool HitTestFromParent(
        HitTestContext context,
        Point pointInParent,
        List<HitTestEntry> path,
        HitTestResult result)
    {
        var local = Coordinates.ParentToLocal(pointInParent);
        if (!local.HasValue)
            return false;

        return HitTestLocal(context, local.Value, path, result);
    }

    private bool HitTestLocal(
        HitTestContext context,
        Point local,
        List<HitTestEntry> path,
        HitTestResult result)
    {
        // Compose 的命中不看 alpha；未 placed 或结构上不可见才不参与。
        if (!IsPlaced || !IsVisible)
            return false;

        // 裁剪属于层语义：点不在本地裁剪矩形内，整棵子树都不参与。
        if (!IsWithinClips(local))
            return false;

        // 离场保留期间不再命中（内容退出后不应再响应交互）。
        if (Exiting)
            return false;

        var start = path.Count;
        var hitAreas = GetPointerHitAreas(context);
        var inBounds = false;
        foreach (var area in hitAreas)
        {
            if (area.Bounds.Contains(local))
            {
                inBounds = true;
                break;
            }
        }

        // Compose 的越界拦截：点在父节点外，但父节点声明 interceptOutOfBoundsChildEvents
        // 时，父节点先“试探性”进入路径；只有子节点真的命中，父节点才保留。
        var intercepting = !inBounds &&
                          InterceptOutOfBoundsChildEvents &&
                          IsHitTestVisible &&
                          HasPointerInput;

        // 自己先入路径，再递归子节点，保证路径是“外层 → 内层”。
        var selfHit = (inBounds || intercepting) && IsHitTestVisible && HasPointerInput;
        if (selfHit)
            AddSelfToPath(path, context, hitAreas, local, intercepting);

        var childHit = false;
        var zSorted = ZSortedChildren;
        for (var i = zSorted.Count - 1; i >= 0; i--)
        {
            var child = zSorted[i];

            // 子节点收到的是本节点本地坐标。子节点的 RelativePosition 已经包含
            // layout modifier 摆放内容时的偏移，所以这里不需要再减一次。
            if (!child.HitTestFromParent(context, local, path, result))
                continue;

            childHit = true;

            if (!child.SharePointerInputWithSiblings)
                break;
        }

        var hit = childHit || (selfHit && inBounds);

        // 没有子节点命中时，自己只有在边界内才算这条路径的末端；
        // 越界拦截的父节点没有子节点命中就丢弃。
        if (selfHit && !childHit && inBounds)
            result.AddPath(new HitTestPath(path.ToArray()));

        // 恢复 path，供父节点的其他兄弟继续使用。
        path.RemoveRange(start, path.Count - start);
        return hit;
    }

    /// <summary>会让本节点进入命中路径的 pointer input 节点。</summary>
    public bool HasPointerInput => Modifiers.Find<PointerInputModifierNode>() is not null;

    /// <summary>Compose 的 sharePointerInputWithSiblings：命中后继续扫描同层兄弟。</summary>
    public bool SharePointerInputWithSiblings =>
        Modifiers.FindAll<PointerInputModifierNode>().Any(p => p.SharePointerInputWithSiblings);

    /// <summary>Compose 的 interceptOutOfBoundsChildEvents。</summary>
    public bool InterceptOutOfBoundsChildEvents =>
        Modifiers.FindAll<PointerInputModifierNode>().Any(p => p.InterceptOutOfBoundsChildEvents);

    private void AddSelfToPath(
        List<HitTestEntry> path,
        HitTestContext context,
        List<PointerHitArea> areas,
        Point local,
        bool intercepting)
    {
        foreach (var area in areas)
        {
            // 越界拦截时父节点暂时无条件进入路径；否则只有指针落在自己的
            // coordinator 空间里才进入。
            if (!intercepting && !area.Bounds.Contains(local))
                continue;

            path.Add(new HitTestEntry(this, area.PointerInput, path.Count, context.IsInLayer)
            {
                LocalOffset = area.LocalOffset,
                LocalSize = area.LocalSize,
            });
        }
    }

    /// <summary>
    /// 按 modifier 顺序累计 layout modifier 的坐标空间，给每个 pointer input
    /// 算出自己的命中矩形和本地原点。第一个 layout modifier 在最外层。
    /// </summary>
    private List<PointerHitArea> GetPointerHitAreas(HitTestContext context)
    {
        var areas = new List<PointerHitArea>();
        var offset = Point.Zero;
        var size = Size;
        var coordinatorIndex = 0;

        foreach (var modifier in Modifiers)
        {
            if (modifier is PointerInputModifierNode pointerInput)
            {
                var bounds = new Rect(offset.X, offset.Y, size.Width, size.Height);
                areas.Add(new PointerHitArea(
                    pointerInput,
                    ExpandTouchBounds(bounds, context),
                    offset,
                    size));
                continue;
            }

            if (modifier is LayoutModifierNode && coordinatorIndex < _layoutCoordinators.Length)
            {
                var coordinator = _layoutCoordinators[coordinatorIndex++];
                var contentOffset = coordinator.ContentOffset;
                offset = offset.Offset(contentOffset.X, contentOffset.Y);
                size = coordinator.ContentSize;
            }
        }

        return areas;
    }

    /// <summary>
    /// 裁剪也按 modifier 顺序取当时的坐标空间：padding 在外时 clip 只裁内容区，
    /// clip 在外时才裁整个节点。空间计算和绘制共用 <see cref="Clip.GetSpaceBounds"/>。
    /// </summary>
    private bool IsWithinClips(Point local)
    {
        foreach (var clip in Modifiers.FindAll<Clip>())
        {
            if (!clip.GetSpaceBounds(this).Deflate(clip.Insets).Contains(local))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 触摸时按最小触摸目标向四周扩展。Compose 只对触摸做这个扩展，
    /// 鼠标命中必须严格落在布局边界内。
    /// </summary>
    private static Rect ExpandTouchBounds(Rect bounds, HitTestContext context)
    {
        if (!context.IsTouchEvent || context.MinimumTouchTargetSize <= 0)
            return bounds;

        var width = Math.Max(bounds.Width, context.MinimumTouchTargetSize);
        var height = Math.Max(bounds.Height, context.MinimumTouchTargetSize);
        return new Rect(
            bounds.X + (bounds.Width - width) / 2,
            bounds.Y + (bounds.Height - height) / 2,
            width,
            height);
    }

    /// <summary>一个 pointer input 在节点本地坐标里的命中区与坐标空间。</summary>
    private readonly record struct PointerHitArea(
        PointerInputModifierNode PointerInput,
        Rect Bounds,
        Point LocalOffset,
        Size LocalSize);

    public T? FindAncestor<T>() where T : class
    {
        for (Node? node = this; node != null; node = node.Parent)
        {
            foreach (var modifier in node.Modifiers)
            {
                if (modifier is T match)
                    return match;
            }
        }

        return null;
    }

    /// <summary>
    /// 本节点任一阶段被失效时触发（冒泡到根的路径上每个节点都会触发），并携带失效阶段：
    /// 宿主层凭此分流（仅绘制走同步更新，量测/摆放走布局通道）。
    /// </summary>
    public event Action<Node, InvalidationPhase>? Invalidated;

    public void InvalidateMeasure()
    {
        if (!IsMeasureValid && !IsArrangeValid && !IsDrawValid && !_isSelfDrawValid)
            return;

        IsMeasureValid = false;
        IsArrangeValid = false;
        IsDrawValid = false;
        _isSelfDrawValid = false;
        _subtreeVisualDirty = true;
        ScrollDiagnostics.NoteInvalidation(GetType().Name, (int)InvalidationPhase.Measure);
        Invalidated?.Invoke(this, InvalidationPhase.Measure);
        Parent?.InvalidateMeasure();
    }

    public void InvalidateArrange()
    {
        if (!IsArrangeValid && !IsDrawValid && !_isSelfDrawValid)
            return;

        IsArrangeValid = false;
        IsDrawValid = false;
        _subtreeVisualDirty = true;
        // 摆放只改视觉偏移，不改变本地内容几何；因此不强制重录自身 DrawList。
        ScrollDiagnostics.NoteInvalidation(GetType().Name, (int)InvalidationPhase.Arrange);
        Invalidated?.Invoke(this, InvalidationPhase.Arrange);
        Parent?.InvalidateArrange();
    }

    public void InvalidateDraw()
    {
        if (!IsDrawValid && !_isSelfDrawValid)
        {
            if (ScrollDiagnostics.Enabled) ScrollDiagnostics.NoteInvalidation(GetType().Name + ":earlyDraw", 98);
            return;
        }

        IsDrawValid = false;
        _isSelfDrawValid = false;
        _subtreeVisualDirty = true;
        ScrollDiagnostics.NoteInvalidation(GetType().Name, (int)InvalidationPhase.Draw);
        Invalidated?.Invoke(this, InvalidationPhase.Draw);
        Parent?.InvalidateDraw();
    }

    /// <summary>
    /// 状态变化时按建立观察的阶段失效本节点（组合位不归节点，忽略）。
    /// </summary>
    void IStateObserver.OnStateInvalidated(int phaseMask)
    {
        if (ScrollDiagnostics.Enabled) ScrollDiagnostics.NoteInvalidation(GetType().Name + ":notify", phaseMask);
        if ((phaseMask & (int)StateObservationPhase.Measure) != 0)
            InvalidateMeasure();

        if ((phaseMask & (int)StateObservationPhase.Arrange) != 0)
            InvalidateArrange();

        if ((phaseMask & (int)StateObservationPhase.Draw) != 0)
            InvalidateDraw();
    }

    /// <summary>
    /// 提交一次执行读到的状态集合：本阶段读到的登记，之前登记过但本阶段没读到的撤销该阶段观察。
    /// 其他阶段的观察位保持不变，所以同一状态可以同时供测量和绘制使用。
    /// </summary>
    internal void CommitObservations(HashSet<IStateObservation> reads, int phaseMask)
    {
        _observations ??= new Dictionary<IStateObservation, int>();
        StateObservationTracker.CommitObservationDiff(_observations, this, reads, phaseMask);
    }

    public override string ToString() => $"{Kind}#{Id.Value} {Bounds}";

    /// <summary>
    /// 把节点自身内容（<see cref="MeasureCore"/> 那条路径）包装成可被 layout modifier
    /// 包裹的 <see cref="Measurable"/>。它不重复进入 modifier 链，否则会递归。
    /// </summary>
    private sealed class ContentMeasurable : Measurable
    {
        private readonly Node _node;
        private readonly MeasureScope _scope;

        public ContentMeasurable(Node node, MeasureScope scope)
        {
            _node = node;
            _scope = scope;
        }

        public object? ParentData => _node.ParentData;

        public Placeable Measure(Constraints constraints) =>
            new MeasureResultPlaceable(_node, _scope, _node.MeasureCore(constraints, _scope));

        public double MinIntrinsicWidth(double height) =>
            _node.MeasurePolicy.MinIntrinsicWidth(_scope, _node.IntrinsicChildren(), height);

        public double MaxIntrinsicWidth(double height) =>
            _node.MeasurePolicy.MaxIntrinsicWidth(_scope, _node.IntrinsicChildren(), height);

        public double MinIntrinsicHeight(double width) =>
            _node.MeasurePolicy.MinIntrinsicHeight(_scope, _node.IntrinsicChildren(), width);

        public double MaxIntrinsicHeight(double width) =>
            _node.MeasurePolicy.MaxIntrinsicHeight(_scope, _node.IntrinsicChildren(), width);
    }

    /// <summary>
    /// 一个 layout modifier 包住内层内容的 <see cref="Measurable"/>。
    /// 它把 modifier 当成 Compose 的 <c>LayoutModifierNode</c>：缩小约束、改结果尺寸、
    /// 决定内层放在哪里，全部由 modifier 自己完成。
    /// </summary>
    private sealed class LayoutModifierMeasurable : Measurable
    {
        private readonly LayoutModifierNode _modifier;
        private readonly Measurable _content;
        private readonly Node _owner;
        private readonly MeasureScope _scope;
        private readonly NodeCoordinator _coordinator;

        public LayoutModifierMeasurable(
            LayoutModifierNode modifier,
            Measurable content,
            Node owner,
            MeasureScope scope,
            NodeCoordinator coordinator)
        {
            _modifier = modifier;
            _content = content;
            _owner = owner;
            _scope = scope;
            _coordinator = coordinator;
        }

        public object? ParentData => _content.ParentData;

        public Placeable Measure(Constraints constraints)
        {
            // 用 RecordingMeasurable 记住 modifier 把内层放在哪里。
            // 坐标系是“每一层相对自己的外层”，所以命中时可以逐层累加。
            var recording = new RecordingMeasurable(_content);
            var result = _modifier.Measure(_scope, recording, constraints);
            var output = new MeasureResultPlaceable(_owner, _scope, result);

            _coordinator.Size = output.MeasuredSize;
            _coordinator.ContentSize = recording.Placeable?.MeasuredSize ?? Size.Zero;
            _coordinator.ContentOffsetProvider = () =>
            {
                var content = recording.Placeable;
                if (content is null)
                    return Point.Zero;

                var contentOffset = content.PlacementOffset;
                var outputOffset = output.PlacementOffset;
                return new Point(
                    contentOffset.X - outputOffset.X,
                    contentOffset.Y - outputOffset.Y);
            };

            return output;
        }

        public double MinIntrinsicWidth(double height) =>
            _modifier.MinIntrinsicWidth(_scope, _content, height);

        public double MaxIntrinsicWidth(double height) =>
            _modifier.MaxIntrinsicWidth(_scope, _content, height);

        public double MinIntrinsicHeight(double width) =>
            _modifier.MinIntrinsicHeight(_scope, _content, width);

        public double MaxIntrinsicHeight(double width) =>
            _modifier.MaxIntrinsicHeight(_scope, _content, width);
    }

    /// <summary>
    /// 包住内层 measurable，并把它的 placeable 换成会记录摆放偏移的版本。
    /// layout modifier 仍然只看到普通的 <see cref="Measurable"/>。
    /// </summary>
    private sealed class RecordingMeasurable : Measurable
    {
        private readonly Measurable _content;

        public RecordingMeasurable(Measurable content)
        {
            _content = content;
        }

        public RecordingPlaceable? Placeable { get; private set; }

        public object? ParentData => _content.ParentData;

        public Placeable Measure(Constraints constraints)
        {
            Placeable = new RecordingPlaceable(_content.Measure(constraints));
            return Placeable;
        }

        public double MinIntrinsicWidth(double height) => _content.MinIntrinsicWidth(height);

        public double MaxIntrinsicWidth(double height) => _content.MaxIntrinsicWidth(height);

        public double MinIntrinsicHeight(double width) => _content.MinIntrinsicHeight(width);

        public double MaxIntrinsicHeight(double width) => _content.MaxIntrinsicHeight(width);
    }

    /// <summary>
    /// 记录内层 placeable 被摆到哪里的包装。坐标是当前摆放上下文的绝对坐标
    /// （从节点本地原点起算）；<see cref="LayoutModifierMeasurable"/> 再减去本层
    /// 输出 placeable 的偏移，得到相对本层的 <see cref="NodeCoordinator.ContentOffset"/>。
    /// </summary>
    private sealed class RecordingPlaceable : Placeable
    {
        private readonly Placeable _inner;

        public RecordingPlaceable(Placeable inner)
        {
            _inner = inner;
            MeasuredSize = inner.MeasuredSize;
        }

        public Point PlacementOffset { get; private set; }

        public override double Get(AlignmentLine alignmentLine) => _inner.Get(alignmentLine);

        public override void PlaceAt(double x, double y)
        {
            PlacementOffset = new Point(x, y);
            _inner.PlaceAt(x, y);
        }
    }

    /// <summary>
    /// 把 <see cref="MeasureResult"/> 适配成 <see cref="Placeable"/>，让 layout modifier
    /// 能把内层结果当成可摆放对象。摆放时父级给的坐标作为偏移，再执行内层 PlaceChildren。
    /// </summary>
    private sealed class MeasureResultPlaceable : Placeable
    {
        private readonly Node _owner;
        private readonly MeasureScope _scope;

        public MeasureResultPlaceable(Node owner, MeasureScope scope, MeasureResult result)
        {
            _owner = owner;
            _scope = scope;
            Result = result;
            MeasuredSize = new Size(result.Width, result.Height);
        }

        public MeasureResult Result { get; }

        /// <summary>这个 placeable 被外层摆到的绝对坐标；最外层未摆放时保持 (0,0)。</summary>
        public Point PlacementOffset { get; private set; }

        public override double Get(AlignmentLine alignmentLine) =>
            Result.AlignmentLines.TryGetValue(alignmentLine, out var value) ? value : double.NaN;

        public override void PlaceAt(double x, double y)
        {
            PlacementOffset = new Point(x, y);
            Result.PlaceChildren(
                new PlacementScope(_owner, _scope.Density, _scope.LayoutDirection, x, y));
        }
    }

    /// <summary>节点内容路径（<see cref="MeasureCore"/>）的内在尺寸，供 layout modifier 折叠。</summary>
    private sealed class ContentIntrinsicMeasurable : IntrinsicMeasurable
    {
        private readonly Node _node;
        private readonly MeasureScope _scope;
        private readonly IReadOnlyList<IntrinsicMeasurable> _children;

        public ContentIntrinsicMeasurable(
            Node node,
            MeasureScope scope,
            IReadOnlyList<IntrinsicMeasurable> children)
        {
            _node = node;
            _scope = scope;
            _children = children;
        }

        public object? ParentData => _node.ParentData;

        public double MinIntrinsicWidth(double height) =>
            _node.ContentMinIntrinsicWidth(_scope, _children, height);

        public double MaxIntrinsicWidth(double height) =>
            _node.ContentMaxIntrinsicWidth(_scope, _children, height);

        public double MinIntrinsicHeight(double width) =>
            _node.ContentMinIntrinsicHeight(_scope, _children, width);

        public double MaxIntrinsicHeight(double width) =>
            _node.ContentMaxIntrinsicHeight(_scope, _children, width);
    }

    /// <summary>layout modifier 的内在尺寸折叠层。</summary>
    private sealed class LayoutModifierIntrinsicMeasurable : IntrinsicMeasurable
    {
        private readonly LayoutModifierNode _modifier;
        private readonly IntrinsicMeasurable _content;
        private readonly MeasureScope _scope;

        public LayoutModifierIntrinsicMeasurable(
            LayoutModifierNode modifier,
            IntrinsicMeasurable content,
            MeasureScope scope)
        {
            _modifier = modifier;
            _content = content;
            _scope = scope;
        }

        public object? ParentData => _content.ParentData;

        public double MinIntrinsicWidth(double height) =>
            _modifier.MinIntrinsicWidth(_scope, _content, height);

        public double MaxIntrinsicWidth(double height) =>
            _modifier.MaxIntrinsicWidth(_scope, _content, height);

        public double MinIntrinsicHeight(double width) =>
            _modifier.MinIntrinsicHeight(_scope, _content, width);

        public double MaxIntrinsicHeight(double width) =>
            _modifier.MaxIntrinsicHeight(_scope, _content, width);
    }
}

/// <summary>
/// 节点的子节点集合。所有结构修改都在这里统一维护 Parent、脏标记和 z 序缓存。
/// </summary>
internal sealed class NodeList : IReadOnlyList<Node>
{
    private readonly List<Node> _items = new();
    private readonly Node _owner;

    internal NodeList(Node owner)
    {
        _owner = owner;
    }

    public int Count => _items.Count;

    public Node this[int index] => _items[index];

    public void Add(Node child) => Insert(_items.Count, child);

    public void Insert(int index, Node child)
    {
        if (child is null)
            throw new ArgumentNullException(nameof(child));

        if (child.Parent != null)
            throw new InvalidOperationException("Node already has a parent.");

        if (index < 0 || index > _items.Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        child.Parent = _owner;
        _items.Insert(index, child);
        _owner.MarkZSortedDirty();
        _owner.InvalidateMeasure();
    }

    public bool Remove(Node child)
    {
        if (!_items.Remove(child))
            return false;

        child.Detach();
        _owner.MarkZSortedDirty();
        _owner.InvalidateMeasure();
        return true;
    }

    public void RemoveAt(int index)
    {
        var child = _items[index];
        _items.RemoveAt(index);
        child.Detach();
        _owner.MarkZSortedDirty();
        _owner.InvalidateMeasure();
    }

    public void Clear()
    {
        foreach (var child in _items)
            child.Detach();

        _items.Clear();
        _owner.MarkZSortedDirty();
        _owner.InvalidateMeasure();
    }

    public int IndexOf(Node child) => _items.IndexOf(child);

    public void Move(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(oldIndex));

        if (newIndex < 0 || newIndex >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(newIndex));

        if (oldIndex == newIndex)
            return;

        var child = _items[oldIndex];
        _items.RemoveAt(oldIndex);
        _items.Insert(newIndex, child);
        _owner.MarkZSortedDirty();
        _owner.InvalidateMeasure();
    }

    public void Move(Node child, int newIndex)
    {
        var oldIndex = IndexOf(child);
        if (oldIndex < 0)
            throw new InvalidOperationException("Node is not a child of this owner.");

        Move(oldIndex, newIndex);
    }

    public IEnumerator<Node> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>通用容器节点。具体排列方式由 MeasurePolicy 决定。</summary>
internal sealed class ContainerNode : Node
{
    public ContainerNode(MeasurePolicy? measurePolicy = null) : base(NodeKind.Container)
    {
        MeasurePolicy = measurePolicy ?? LeafMeasurePolicy.Instance;
    }

    /// <summary>指定种类的容器（组合式简单控件专用，防与普通容器跨型复用）。</summary>
    internal ContainerNode(MeasurePolicy? measurePolicy, NodeKind kind) : base(kind)
    {
        MeasurePolicy = measurePolicy ?? LeafMeasurePolicy.Instance;
    }
}

/// <summary>
/// 文本节点。它只持有 <see cref="TextMeasurer"/> 的结果，不做整形。
/// <see cref="Text"/> 是纯文本快捷入口；需要逐段样式时用 <see cref="AnnotatedText"/>。
/// </summary>
internal sealed class TextNode : Node
{
    private readonly TextMeasurer _measurer;
    private AnnotatedString _text;
    private TextStyle _style;
    private double _maxWidth;
    private TextLayoutResult? _result;
    private LayoutDirection _layoutDirection = LayoutDirection.Ltr;

    public static readonly HorizontalAlignmentLine Baseline = new();

    public TextNode(AvaloniaTextShaper shaper, string text, TextStyle style, double maxWidth = double.PositiveInfinity)
        : this(shaper, new AnnotatedString(text), style, maxWidth)
    {
    }

    public TextNode(
        AvaloniaTextShaper shaper,
        AnnotatedString text,
        TextStyle style,
        double maxWidth = double.PositiveInfinity)
        : base(NodeKind.Text)
    {
        ArgumentNullException.ThrowIfNull(shaper);
        _measurer = new TextMeasurer(shaper);
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _style = style;
        _maxWidth = maxWidth;
    }

    public string Text
    {
        get => _text.Text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (_text.Text == value && _text.SpanStyles.Count == 0 && _text.ParagraphStyles.Count == 0)
                return;

            _text = new AnnotatedString(value);
            InvalidateLayout();
        }
    }

    /// <summary>带 span 样式的文本；赋值会整体替换纯文本和样式范围。</summary>
    public AnnotatedString AnnotatedText
    {
        get => _text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (_text.Equals(value))
                return;

            _text = value;
            InvalidateLayout();
        }
    }

    public TextStyle Style
    {
        get => _style;
        set
        {
            if (_style == value)
                return;

            _style = value;
            InvalidateLayout();
        }
    }

    public double MaxWidth
    {
        get => _maxWidth;
        set
        {
            if (_maxWidth.Equals(value))
                return;

            _maxWidth = value;
            InvalidateLayout();
        }
    }

    public ITextLayout? LastLayout => _result?.Layout;

    /// <summary>
    /// 最近一次测量的完整结果；未测量时为 null。
    /// 需要 offset ↔ 坐标、行索引等查询时从这里进，而不是只看 <see cref="LastLayout"/>。
    /// </summary>
    public TextLayoutResult? LastTextResult => _result;

    private void InvalidateLayout()
    {
        _result = null;
        InvalidateMeasure();
    }

    private TextLayoutResult GetLayout(Constraints constraints, LayoutDirection layoutDirection)
    {
        var maxWidth = Math.Min(constraints.MaxWidth, _maxWidth);
        if (double.IsNaN(maxWidth) || maxWidth < 0)
            maxWidth = 0;

        _layoutDirection = layoutDirection;

        // TextMeasurer 自己按 (text, style, width, direction) 缓存，这里不做二次缓存。
        _result = _measurer.Measure(_text, _style, maxWidth, layoutDirection);
        return _result;
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var result = GetLayout(constraints, scope.LayoutDirection);
        var size = constraints.Constrain(result.Size);
        return scope.Layout(
            size.Width,
            size.Height,
            _ => { },
            new Dictionary<AlignmentLine, double> { [Baseline] = result.FirstBaseline });
    }

    internal override double ContentMinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double height) => _result?.Size.Width ?? 0;

    internal override double ContentMaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double height) => _result?.Size.Width ?? 0;

    internal override double ContentMinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double width) => _result?.Size.Height ?? 0;

    internal override double ContentMaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> children,
        double width) => _result?.Size.Height ?? 0;

    protected override void DrawCore(DrawScope scope)
    {
        if (_result == null)
            GetLayout(Constraints.Loose(_maxWidth, double.PositiveInfinity), _layoutDirection);

        if (_result != null)
            scope.Text(_result.Layout, scope.SpaceOrigin, _style.EffectiveBrush);
    }
}

public enum Stretch
{
    None,
    Fill,
    Uniform,
    UniformToFill,
}

/// <summary>图片节点。Core 只持有 IImage，具体纹理由后端解释；Stretch 决定图片在节点bounds 内的矩形。</summary>
internal sealed class ImageNode : Node
{
    private IImage _image;
    private Stretch _stretch = Stretch.Uniform;
    private Size? _desiredSize;
    private readonly Semantics? _semantics;

    public ImageNode(IImage image, string? contentDescription = null) : base(NodeKind.Image)
    {
        _image = image ?? throw new ArgumentNullException(nameof(image));
        if (contentDescription is not null)
        {
            _semantics = new Semantics { Name = contentDescription };
            Modifiers.AddPinned(_semantics);
        }
    }

    public IImage Image
    {
        get => _image;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_image, value))
                return;

            _image = value;
            InvalidateMeasure();
        }
    }

    /// <summary>图片在节点内的摆放方式（默认 Uniform 等比居中）。</summary>
    public Stretch Stretch
    {
        get => _stretch;
        set
        {
            if (_stretch == value)
                return;

            _stretch = value;
            InvalidateDraw();
        }
    }

    /// <summary>期望尺寸（为空时用图片自然尺寸）。</summary>
    public Size? DesiredSize
    {
        get => _desiredSize;
        set
        {
            if (_desiredSize == value)
                return;

            _desiredSize = value;
            InvalidateMeasure();
        }
    }

    /// <summary>无障碍内容描述（声明层更新时同步到钉住的语义节点）。</summary>
    internal void SetContentDescription(string? description)
    {
        if (_semantics is not null)
            _semantics.Name = description;
    }

    /// <summary>Stretch 的目标矩形（bounds 内，居中；尺寸非正时原样返回 bounds）。</summary>
    internal Rect GetDestRect(Rect bounds)
    {
        var imageSize = _image.Size;
        if (Stretch == Stretch.Fill || imageSize.Width <= 0 || imageSize.Height <= 0 ||
            bounds.Width <= 0 || bounds.Height <= 0)
        {
            return bounds;
        }

        var scale = Stretch switch
        {
            Stretch.None => 1d,
            Stretch.UniformToFill => Math.Max(bounds.Width / imageSize.Width, bounds.Height / imageSize.Height),
            _ => Math.Min(bounds.Width / imageSize.Width, bounds.Height / imageSize.Height),
        };
        var width = imageSize.Width * scale;
        var height = imageSize.Height * scale;
        return new Rect(
            bounds.X + (bounds.Width - width) / 2,
            bounds.Y + (bounds.Height - height) / 2,
            width,
            height);
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(DesiredSize ?? Image.Size);
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var dest = GetDestRect(bounds);
        if (Stretch == Stretch.UniformToFill && dest != bounds)
        {
            scope.PushClip(bounds, CornerRadius.Zero);
            scope.Image(Image, dest);
            scope.Pop();
        }
        else
        {
            scope.Image(Image, dest);
        }
    }
}
