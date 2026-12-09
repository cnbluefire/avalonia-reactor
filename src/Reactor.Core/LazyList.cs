using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 虚拟列表状态（对应 Compose 的 <c>LazyListState</c>）：在滚动偏移之上多两样东西——
/// 每项沿滚动轴的实测尺寸缓存（估算总量与窗口起点用），以及当前首个可见项索引。
/// 须由组件长期持有（经钩子保存），不要每次渲染新建。
/// </summary>
public sealed class LazyListState : ScrollState
{
    /// <summary>项索引 → 沿滚动轴的实测尺寸。项数变化时由所属列表节点整表清空（索引语义失效）。</summary>
    internal Dictionary<int, float> SizeCache { get; } = new();

    /// <summary>当前首个可见项索引（由所属列表节点在每次测量时更新；列表为空时为 0）。</summary>
    public int FirstVisibleIndex { get; internal set; }
}

/// <summary>
/// 窗口项物化接缝（对应 Compose 的 ItemProvider / SubcomposeLayout 子组合）：
/// 列表节点在测量时只把视口窗口（外加预取缓冲）内的项交给这里同步到内容节点，
/// 窗口外的项根本不生成元素、不建节点。声明层实现之（手里有元素工厂与协调器）。
/// 同步语义：`content` 的子节点须与 [firstIndex, lastIndex] 的项一一对应、顺序一致。
/// </summary>
public interface ILazyListMaterializer
{
    /// <summary>当前项数（每次测量时读取；变化时列表会清空尺寸缓存，调用方变化后须使列表节点失效）。</summary>
    int Count { get; }

    /// <summary>把窗口项同步到 <paramref name="owner"/> 的内容节点（复用已有节点、移除窗口外的）。</summary>
    void SyncWindow(LazyListNode owner, int firstIndex, int lastIndex);
}

/// <summary>
/// 虚拟化列表节点（对应 Compose 的 <c>LazyColumn</c>/<c>LazyRow</c>）：
/// 与普通滚动容器组合同一套滚动行为（<see cref="ScrollBehavior"/> + 指针节点，拖动/滚轮/惯性一致），
/// 不是滚动容器的子类——就像 Compose 里 LazyList 是挂了 scrollable 的懒布局；
/// 测量算法按 Compose `measureLazyList`：以（首个可见项, 其内偏移）为锚向前填满视口，
/// 再加越界项（BeyondBoundsItemCount）；预取/保留按新版 `LazyLayoutCacheWindow` 默认口径——
/// 运动方向 ahead 窗口（可见项平均尺寸钳制在视口 10%~50%）、反方向 behind 默认 0，
/// 窗口方向随滚动方向翻转（初次测量方向向前）。物化集合 = 可见 ∪ 越界 ∪ 缓存窗口。
///
/// 与 Compose 的适配差异（接缝不同，不得不为）：其一，Compose 的惰性项由 SubcomposeLayout
/// 逐项 getAndMeasure 并在空闲帧异步预取（PrefetchScheduler），本框架的物化器是
/// 命令式整窗同步（SyncWindow），故逐项测量以“同步窗口→量真实尺寸→重算可见区”多趟收敛模拟，
/// 预取也在测量内同步完成；其二，Compose 状态是项锚（firstVisibleIndex+offset），
/// 本框架状态仍是像素偏移（与普通滚动容器/滚动条共享同一行为），锚点每趟由偏移现算；
/// 其三，Compose 不估算总像素长（滚动条适配器以平均尺寸×项数折算），本框架保留
/// 尺寸缓存估算总量以驱动 MaxValue/滚动条（口径与 Compose Desktop 适配器一致）。
/// 结构与普通滚动容器同构：视口 + 单个内容子节点（物化项的容器，按窗口起点整体摆放）。
///
/// 注意两点与 Compose 相同：其一，无界高度下视口等于全部项（嵌套列表须由父级限高，
/// 如固定高度的包装，才能里外都虚拟化——TreeView 形态即如此）；其二，项的尺寸估算用已测均值，
/// 刚打开时总量/滚动条比例会随测量逐步修正。
/// </summary>
public sealed class LazyListNode : Node, IScrollViewport
{
    /// <summary>从未测过任何项时的默认单项估算（像素）：约一行多文字的高度；测过后改用实测均值。</summary>
    private const float DefaultItemEstimate = 48f;

    /// <summary>窗口重算的最大轮数：真实尺寸修正后窗口一般一轮收敛，二轮兜底。</summary>
    private const int MaxWindowPasses = 3;

    private readonly ScrollBehavior _behavior;
    private readonly Node _content;
    private int _lastCount = -1;

    /// <summary>当前已物化窗口（最近一次同步的范围；摆放起点按其首项算）。</summary>
    private int _materializedFirst;
    private int _materializedLast = -1;

    /// <summary>上次测量结束时的偏移（像素）：两次测量的偏移差即 Compose 传给缓存窗口的滚动增量。</summary>
    private float _lastMeasureOffset;

    /// <summary>是否已测量过至少一趟（首趟无增量，缓存方向取默认向前；对应 CacheWindowLogic 的初始预取）。</summary>
    private bool _hasMeasured;

    /// <summary>缓存窗口方向：+1 向后（偏移增大/朝列表末端）、−1 向前（朝列表首端），随滚动增量符号翻转并持久。</summary>
    private int _cacheDirection = 1;

    public LazyListNode(
        LazyListState state,
        ILazyListMaterializer materializer,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        double spacing = 0,
        int beyondBoundsItemCount = 0,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        _behavior = new ScrollBehavior(state, orientation, clock, overscrollEffect);
        Materializer = materializer;
        Spacing = spacing;
        BeyondBoundsItemCount = beyondBoundsItemCount;
        _content = new ContainerNode(CreateContentPolicy(orientation, spacing));
        Add(_content);

        Modifiers.AddPinned(new Clip());
        Modifiers.AddPinned(new ScrollPointerInputNode(_behavior));
    }

    /// <summary>滚动状态（长期持有，与组合行为内部引用同一实例）。</summary>
    public LazyListState State { get; private set; }

    ScrollState IScrollViewport.State => State;

    public ScrollOrientation Orientation
    {
        get => _behavior.Orientation;
        internal set => _behavior.Orientation = value;
    }

    internal ILazyListMaterializer Materializer { get; set; }

    /// <summary>窗口项的容器节点（物化接缝的同步目标；普通滚动容器里这是用户内容）。</summary>
    internal Node Content => _content;

    /// <summary>组合的滚动行为（嵌套飞行链的祖先查找）。</summary>
    internal ScrollBehavior Behavior => _behavior;

    ScrollBehavior IScrollViewport.Behavior => _behavior;

    internal double Spacing { get; private set; }

    /// <summary>可见区前后各额外物化并摆放的项数（对应 Compose 的 beyondBoundsItemCount；默认 0，与现行 Compose 默认一致）。</summary>
    internal int BeyondBoundsItemCount { get; private set; }

    /// <summary>声明层更新配置时调用：换状态/朝向/间距并重建内容布局策略。</summary>
    internal void ApplyConfig(
        LazyListState state,
        ScrollOrientation orientation,
        double spacing,
        int beyondBoundsItemCount,
        ILazyListMaterializer materializer,
        IOverscrollEffect? overscrollEffect = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        _behavior.State = state;
        if (overscrollEffect is not null)
            _behavior.OverscrollEffect = overscrollEffect;
        Materializer = materializer;
        Spacing = spacing;
        BeyondBoundsItemCount = beyondBoundsItemCount;
        Orientation = orientation;
        ((ContainerNode)_content).MeasurePolicy = CreateContentPolicy(orientation, spacing);
        _hasMeasured = false;
        _cacheDirection = 1;
        _lastMeasureOffset = state.Offset;
        InvalidateMeasure();
    }

    static MeasurePolicy CreateContentPolicy(ScrollOrientation orientation, double spacing) =>
        orientation == ScrollOrientation.Vertical
            ? new ColumnLayout(spacing)
            : new RowLayout(spacing);

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var diagWatch = ScrollDiagnostics.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        var state = State;
        var count = Math.Max(0, Materializer.Count);
        if (count != _lastCount)
        {
            state.SizeCache.Clear();
            _lastCount = count;
            _materializedFirst = 0;
            _materializedLast = -1;
            _hasMeasured = false;
            _cacheDirection = 1;
            _lastMeasureOffset = State.Offset;
        }

        var vertical = Orientation == ScrollOrientation.Vertical;

        // 视口轴尺寸：有限约束时钳估算总量，无限时等于估算总量（窗口随之覆盖全部项）。
        var estimate = EstimateTotal(count, state);
        var (minAxis, maxAxis) = vertical
            ? (constraints.MinHeight, constraints.MaxHeight)
            : (constraints.MinWidth, constraints.MaxWidth);
        var viewportAxis = double.IsInfinity(maxAxis)
            ? estimate
            : Math.Clamp(estimate, minAxis, maxAxis);

        State.MaxValue = Math.Max(0f, (float)(estimate - viewportAxis));
        _behavior.ContainerAxis = (float)viewportAxis;
        _behavior.ClampOffset();
        var offset = State.Offset;

        var contentConstraints = vertical
            ? constraints with { MaxHeight = double.PositiveInfinity }
            : constraints with { MaxWidth = double.PositiveInfinity };

        // 缓存窗口方向：两次测量间的偏移增量（Compose 的 onScroll(delta)）；首趟保持默认向前（初始预取）。
        if (_hasMeasured && offset != _lastMeasureOffset)
            _cacheDirection = Math.Sign(offset - _lastMeasureOffset);

        var unbounded = double.IsInfinity(maxAxis);

        // 可见区填充以多趟收敛模拟 Compose 的逐项 getAndMeasure：先按估算尺寸定窗口、同步物化、
        // 量真实尺寸并回写缓存，再以真实尺寸重算可见区；窗口每次都按重算结果整窗同步
        // （上趟“只为量尺寸而物化、实际在屏外”的项在此趟被释放——对应 Compose 的 remeasureNeeded）。
        Placeable? placeable = null;
        var desired = ComputeDesiredRange(count, offset, viewportAxis, state, unbounded);
        for (var pass = 0; pass < MaxWindowPasses; pass++)
        {
            Materializer.SyncWindow(this, desired.First, desired.Last);
            _materializedFirst = desired.First;
            _materializedLast = desired.Last;
            placeable = scope.Measure(_content, contentConstraints);
            UpdateSizeCache(state, desired.First, desired.Last);

            // 真实尺寸修正后总量/MaxValue 可能变化：钳回偏移再重算（Compose 的 scrollBack 在此的等价处理）。
            var totalNow = EstimateTotal(count, state);
            State.MaxValue = Math.Max(0f, (float)(totalNow - viewportAxis));
            _behavior.ClampOffset();
            offset = State.Offset;

            var next = ComputeDesiredRange(count, offset, viewportAxis, state, unbounded);
            if (next == desired)
                break;

            desired = next;
            if (pass == MaxWindowPasses - 1)
            {
                // 最后一轮：同步到重算后的窗口并再量一次，保证交出的内容与窗口一致。
                Materializer.SyncWindow(this, desired.First, desired.Last);
                _materializedFirst = desired.First;
                _materializedLast = desired.Last;
                placeable = scope.Measure(_content, contentConstraints);
                UpdateSizeCache(state, desired.First, desired.Last);
            }
        }

        state.FirstVisibleIndex = desired.FirstVisible;

        // 窗口首项在全量内容中的绝对起点：摆放时内容子节点从本地 0 堆叠，
        // 须按 (偏移 − 窗口起点) 平移（直接按 -偏移 会把整个窗口再上移一个窗口起点，偏移越大错位越大、窗口全飞出框外）。
        var average = AverageEstimate(state);
        var windowStart = 0f;
        for (var i = 0; i < _materializedFirst; i++)
            windowStart += ItemOccupancy(state, average, i);

        // 总量随真实尺寸修正后同步给滚动状态（与循环内最后一次一致，此处确保偏移钳制后的值生效）。
        var total = EstimateTotal(count, state);
        State.MaxValue = Math.Max(0f, (float)(total - viewportAxis));
        _behavior.ClampOffset();

        _hasMeasured = true;
        _lastMeasureOffset = State.Offset;

        var size = constraints.Constrain(placeable!.MeasuredSize);
        if (diagWatch is not null)
        {
            ScrollDiagnostics.Log(
                $"[measure] {diagWatch.Elapsed.TotalMilliseconds:0.00}ms off={State.Offset:0} win=[{_materializedFirst},{_materializedLast}] vis=[{desired.FirstVisible},{desired.LastVisible}] dir={_cacheDirection} kids={_content.Children.Count} count={count}");
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            var shift = State.Offset + _behavior.OverscrollDisplay - windowStart;
            if (vertical)
                s.Place(placeable, 0, -shift);
            else
                s.Place(placeable, -shift, 0);
        });
    }

    /// <summary>某项沿滚动轴的有效占用（含其前的间距；第一项前无间距）。</summary>
    float ItemOccupancy(LazyListState state, float average, int index) =>
        (state.SizeCache.TryGetValue(index, out var size) ? size : average) +
        (index == 0 ? 0f : (float)Spacing);

    float AverageEstimate(LazyListState state) =>
        state.SizeCache.Count > 0 ? state.SizeCache.Values.Average() : DefaultItemEstimate;

    /// <summary>
    /// ahead 预取窗口（像素）：Compose 默认缓存窗口口径（`DynamicLazyLayoutCacheWindow`）——
    /// 可见项平均尺寸（size+spacing）钳制在视口的 10%~50% 之间；无可见项或平均为零时为 0。
    /// behind 窗口默认 0（不额外保留），本框架不提供配置（与 Compose 默认一致）。
    /// </summary>
    float AheadWindowPx(double viewportAxis, LazyListState state, int firstVisible, int lastVisible)
    {
        if (viewportAxis <= 0 || double.IsInfinity(viewportAxis) || lastVisible < firstVisible)
            return 0f;

        var average = AverageEstimate(state);
        var sum = 0f;
        for (var i = firstVisible; i <= lastVisible; i++)
            sum += ItemOccupancy(state, average, i);

        var visibleAverage = sum / (lastVisible - firstVisible + 1);
        if (visibleAverage <= 0f)
            return 0f;

        return Math.Clamp(visibleAverage, (float)(viewportAxis * 0.10), (float)(viewportAxis * 0.50));
    }

    /// <summary>
    /// 按当前尺寸知识算目标物化范围（Compose measureLazyList 的对应产出）：
    /// 可见区（首项锚点起填满视口）± 越界项数（BeyondBoundsItemCount）± 缓存窗口
    /// （运动方向的 ahead 预取项）。尺寸取已实测值，未测项用实测均值估算（多趟收敛后以真实尺寸为准）。
    /// </summary>
    (int First, int Last, int FirstVisible, int LastVisible) ComputeDesiredRange(
        int count, float offset, double viewportAxis, LazyListState state, bool unbounded)
    {
        if (count == 0)
            return (0, -1, 0, -1);

        if (unbounded)
            return (0, count - 1, 0, count - 1);

        var average = AverageEstimate(state);

        // 锚点：首个越过偏移的项及其内偏移（对应 Compose 的 firstVisibleItemIndex/firstVisibleItemScrollOffset）。
        var firstVisible = count - 1;
        var firstVisibleScrollOffset = 0f;
        var pos = 0f;
        for (var i = 0; i < count; i++)
        {
            var occupancy = ItemOccupancy(state, average, i);
            if (pos + occupancy > offset || i == count - 1)
            {
                firstVisible = i;
                firstVisibleScrollOffset = offset - pos;
                break;
            }

            pos += occupancy;
        }

        // 向前填满视口：从首项起点（相对视口为 −firstVisibleScrollOffset）逐项累计至越过视口尾沿。
        var lastVisible = firstVisible;
        var cursor = -firstVisibleScrollOffset;
        for (var i = firstVisible; i < count; i++)
        {
            if (i > firstVisible && cursor >= viewportAxis)
                break;

            lastVisible = i;
            cursor += ItemOccupancy(state, average, i);
        }

        var first = Math.Max(0, firstVisible - BeyondBoundsItemCount);
        var last = Math.Min(count - 1, lastVisible + BeyondBoundsItemCount);

        // 缓存窗口 ahead：从可见边缘向运动方向逐项纳入，直到累计占用达到 ahead 窗口
        //（纳入起点在窗口内的项，与 Compose LegacyCacheWindowLogic.onPrefetchForward 的填充口径一致）。
        var aheadPx = AheadWindowPx(viewportAxis, state, firstVisible, lastVisible);
        if (aheadPx > 0f && _cacheDirection > 0)
        {
            var cumulative = 0f;
            for (var i = lastVisible + 1; i < count && cumulative < aheadPx; i++)
            {
                last = Math.Max(last, i);
                cumulative += ItemOccupancy(state, average, i);
            }
        }
        else if (aheadPx > 0f)
        {
            var cumulative = 0f;
            for (var i = firstVisible - 1; i >= 0 && cumulative < aheadPx; i--)
            {
                first = Math.Min(first, i);
                cumulative += ItemOccupancy(state, average, i);
            }
        }

        return (first, last, firstVisible, lastVisible);
    }

    float EstimateTotal(int count, LazyListState state)
    {
        var average = AverageEstimate(state);
        var total = 0f;
        for (var i = 0; i < count; i++)
            total += ItemOccupancy(state, average, i);
        return total;
    }

    void UpdateSizeCache(LazyListState state, int first, int last)
    {
        var vertical = Orientation == ScrollOrientation.Vertical;
        var children = _content.Children;
        for (var k = 0; k < children.Count; k++)
        {
            var index = first + k;
            if (index > last)
                break;

            state.SizeCache[index] = vertical
                ? (float)children[k].MeasuredSize.Height
                : (float)children[k].MeasuredSize.Width;
        }
    }
}
