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
/// 差别只在测量方式——
/// 不把子节点全量量测，而是先按尺寸缓存估算总量与偏移，再只物化
/// [offset−缓冲, offset+视口+缓冲] 窗口内的项，量出真实尺寸后若窗口边界漂移就再算一轮（最多三轮收敛）。
/// 结构与普通滚动容器同构：视口 + 单个内容子节点（窗口项的全量容器，按负偏移整体摆放），
/// 因此组合层惯性执行器绑定的仍是内容子节点的视觉。
///
/// 注意两点与 Compose 相同：其一，无界高度下视口等于估算总量，窗口退化为全部项（嵌套列表须由父级限高，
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

    public LazyListNode(
        LazyListState state,
        ILazyListMaterializer materializer,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        double spacing = 0,
        double beyondBoundsPixels = 256,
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
        BeyondBoundsPixels = beyondBoundsPixels;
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

    internal double BeyondBoundsPixels { get; private set; }

    /// <summary>声明层更新配置时调用：换状态/朝向/间距并重建内容布局策略。</summary>
    internal void ApplyConfig(
        LazyListState state,
        ScrollOrientation orientation,
        double spacing,
        double beyondBoundsPixels,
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
        BeyondBoundsPixels = beyondBoundsPixels;
        Orientation = orientation;
        ((ContainerNode)_content).MeasurePolicy = CreateContentPolicy(orientation, spacing);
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

        Placeable? placeable = null;
        var window = ComputeWindow(count, offset, viewportAxis, state);
        for (var pass = 0; pass < MaxWindowPasses; pass++)
        {
            Materializer.SyncWindow(this, window.First, window.Last);
            placeable = scope.Measure(_content, contentConstraints);
            UpdateSizeCache(state, window);

            var next = ComputeWindow(count, offset, viewportAxis, state);
            if (next.First == window.First && next.Last == window.Last)
                break;

            window = next;
            if (pass == MaxWindowPasses - 1)
            {
                // 最后一轮：同步到重算后的窗口并再量一次，保证交出的内容与窗口一致。
                Materializer.SyncWindow(this, window.First, window.Last);
                placeable = scope.Measure(_content, contentConstraints);
                UpdateSizeCache(state, window);
            }
        }

        state.FirstVisibleIndex = window.FirstVisible;

        // 窗口首项在全量内容中的绝对起点：摆放时内容子节点从本地 0 堆叠，
        // 须按 (偏移 − 窗口起点) 平移（直接按 -偏移 会把整个窗口再上移一个窗口起点，偏移越大错位越大、窗口全飞出框外）。
        var average = AverageEstimate(state);
        var windowStart = 0f;
        for (var i = 0; i < window.First; i++)
            windowStart += ItemOccupancy(state, average, i);

        // 总量随真实尺寸修正后同步给滚动状态（钳制可能再触发下一帧重测，届时窗口自愈）。
        var total = EstimateTotal(count, state);
        State.MaxValue = Math.Max(0f, (float)(total - viewportAxis));
        _behavior.ClampOffset();

        var size = constraints.Constrain(placeable!.MeasuredSize);
        if (diagWatch is not null)
        {
            ScrollDiagnostics.Log(
                $"[measure] {diagWatch.Elapsed.TotalMilliseconds:0.00}ms off={State.Offset:0} win=[{window.First},{window.Last}] kids={_content.Children.Count} count={count}");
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

    float EstimateTotal(int count, LazyListState state)
    {
        var average = AverageEstimate(state);
        var total = 0f;
        for (var i = 0; i < count; i++)
            total += ItemOccupancy(state, average, i);
        return total;
    }

    void UpdateSizeCache(LazyListState state, (int First, int Last, int FirstVisible, float Total) window)
    {
        var vertical = Orientation == ScrollOrientation.Vertical;
        var children = _content.Children;
        for (var k = 0; k < children.Count; k++)
        {
            var index = window.First + k;
            if (index > window.Last)
                break;

            state.SizeCache[index] = vertical
                ? (float)children[k].MeasuredSize.Height
                : (float)children[k].MeasuredSize.Width;
        }
    }

    /// <summary>
    /// 按当前缓存/均值估算算窗口：覆盖 [offset−缓冲, offset+视口+缓冲] 的项区间，
    /// 以及首个可见项（其区间尾端越过 offset 的第一项）。
    /// </summary>
    (int First, int Last, int FirstVisible, float Total) ComputeWindow(
        int count, float offset, double viewportAxis, LazyListState state)
    {
        if (count == 0)
            return (0, -1, 0, 0);

        var average = AverageEstimate(state);
        var startX = offset - BeyondBoundsPixels;
        var endX = offset + viewportAxis + BeyondBoundsPixels;

        var first = count;
        var last = -1;
        var firstVisible = count;
        var pos = 0f;
        var total = 0f;
        for (var i = 0; i < count; i++)
        {
            var occupancy = ItemOccupancy(state, average, i);
            if (first == count && pos + occupancy > startX)
                first = i;
            if (firstVisible == count && pos + occupancy > offset)
                firstVisible = i;
            if (pos < endX)
                last = i;

            pos += occupancy;
            total = pos;
        }

        if (first == count)
            first = count - 1;
        if (firstVisible == count)
            firstVisible = count - 1;
        if (last < first)
            last = first;

        return (first, last, firstVisible, total);
    }
}
