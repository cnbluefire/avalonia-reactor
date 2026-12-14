using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 虚拟列表状态（对应 Compose 的 <c>LazyListState</c>）：在滚动偏移之上多两样东西——
/// 每项沿滚动轴的实测尺寸缓存（估算总量与窗口起点用），以及当前首个可见项索引。
/// 须由组件长期持有（经钩子保存），不要每次渲染新建。
/// </summary>
public class LazyListState : ScrollState
{
    /// <summary>Compose 远距离动画定位的瞬移阈值（项数）：超过它先跳到目标邻近再动画接近，避免逐项合成中间项。</summary>
    private const int TeleportItemThreshold = 100;

    /// <summary>Compose 远距离动画定位的瞬移阈值（像素，对应其 BoundDistance 1500dp 在 1:1 密度下）。</summary>
    private const float TeleportDistancePx = 1500f;

    /// <summary>动画定位的默认规格（弹簧，对应 Compose AnimationState.animateTo 的默认规格）。</summary>
    private static readonly SpringSpec<float> DefaultScrollToItemSpec = new();

    /// <summary>项索引 → 沿滚动轴的实测尺寸。项数变化时由所属列表节点整表清空（索引语义失效）。
    /// 写入/清空一律经 <see cref="SetCachedSize"/>/<see cref="ClearSizeCache"/>，与总量和
    /// Fenwick 前缀和同步（此前总量/均值/窗口起点每次量测全表 O(n) 扫描，10 万项时单次量测 ~19ms）。</summary>
    internal Dictionary<int, float> SizeCache { get; } = new();

    /// <summary>SizeCache 全部尺寸之和（均值与总量估算 O(1) 取用；与字典同步维护）。</summary>
    private float _cachedSizeSum;

    /// <summary>Fenwick 树（1-based）：尺寸和与已缓存计数的前缀和，支撑起点估算 O(log n)。</summary>
    private float[] _sizeBit = Array.Empty<float>();
    private int[] _countBit = Array.Empty<int>();

    /// <summary>登记/更新一项的实测尺寸（同步总量与前缀和）。容量不足时扩容并整表重建。</summary>
    internal void SetCachedSize(int index, float size)
    {
        EnsureBitCapacity(index + 1);
        var had = SizeCache.TryGetValue(index, out var previous);
        SizeCache[index] = size;
        _cachedSizeSum += size - (had ? previous : 0f);
        BitAdd(_sizeBit, index, size - (had ? previous : 0f));
        if (!had)
            BitAdd(_countBit, index, 1);
    }

    /// <summary>整表清空尺寸知识（项数变化时由所属节点调用）。</summary>
    internal void ClearSizeCache()
    {
        SizeCache.Clear();
        _cachedSizeSum = 0f;
        Array.Clear(_sizeBit);
        Array.Clear(_countBit);
    }

    /// <summary>[0, index) 内已缓存项的尺寸和（Fenwick 前缀查询，O(log n)）。</summary>
    internal float CachedSizePrefix(int indexExclusive) => BitPrefix(_sizeBit, indexExclusive);

    /// <summary>[0, index) 内已缓存项的个数（Fenwick 前缀查询，O(log n)）。</summary>
    internal int CachedCountPrefix(int indexExclusive) => BitPrefix(_countBit, indexExclusive);

    void EnsureBitCapacity(int needed)
    {
        if (_sizeBit.Length > needed)
            return;

        var capacity = 16;
        while (capacity <= needed)
            capacity *= 2;

        var newSizeBit = new float[capacity + 2];
        var newCountBit = new int[capacity + 2];
        foreach (var (index, size) in SizeCache)
        {
            BitAdd(newSizeBit, index, size);
            BitAdd(newCountBit, index, 1);
        }

        _sizeBit = newSizeBit;
        _countBit = newCountBit;
    }

    static void BitAdd(float[] bit, int index, float delta)
    {
        for (var i = index + 1; i < bit.Length; i += i & -i)
            bit[i] += delta;
    }

    static void BitAdd(int[] bit, int index, int delta)
    {
        for (var i = index + 1; i < bit.Length; i += i & -i)
            bit[i] += delta;
    }

    static float BitPrefix(float[] bit, int indexExclusive)
    {
        if (bit.Length == 0 || indexExclusive <= 0)
            return 0f;

        // 查询越过当前容量时即全表前缀（容量恒覆盖已缓存的最大索引）。
        var sum = 0f;
        for (var i = Math.Min(indexExclusive, bit.Length - 1); i > 0; i -= i & -i)
            sum += bit[i];
        return sum;
    }

    static int BitPrefix(int[] bit, int indexExclusive)
    {
        if (bit.Length == 0 || indexExclusive <= 0)
            return 0;

        var sum = 0;
        for (var i = Math.Min(indexExclusive, bit.Length - 1); i > 0; i -= i & -i)
            sum += bit[i];
        return sum;
    }

    /// <summary>当前首个可见项索引（由所属列表节点在每次测量时更新；列表为空时为 0）。</summary>
    public int FirstVisibleIndex { get; internal set; }

    /// <summary>最近一次测量看到的项数（定位 API 钳制索引与估算起点用；未测过为 −1）。</summary>
    internal int LastItemCount { get; set; } = -1;

    /// <summary>最近一次测量的项间距（像素；由所属节点在测量时写入，供起点估算）。</summary>
    internal float LastSpacing { get; set; }

    /// <summary>
    /// 未决的项锚定位：定位发生在测量之前（未测过/动画在途）时记下，
    /// 由列表节点在下一次无动画测量时解析并清除。两种口径二选一：
    /// Alignment 非空时按对齐方式（在消费点以当时视口/尺寸知识解析像素）；
    /// 为空时按 ScrollOffsetPx 附加像素偏移（ScrollToItem 口径）。
    /// 用户拖动/滚轮/外部 ScrollTo 会把它取消（不会被旧请求吸回去）。</summary>
    internal (int Index, float ScrollOffsetPx, ScrollAlignment? Alignment)? PendingScrollToItem { get; set; }

    /// <summary>
    /// 待决项锚登记钩子（所属虚拟列表节点挂上）：登记时回调宿主失效。独立模式靠偏移值
    /// 变化自会触发量测；内嵌模式自身偏移恒 0 无从触发，委托祖先的全靠这次唤醒。
    /// </summary>
    internal Action? PendingAnchorHook { get; set; }

    private void SetPendingAnchor((int Index, float ScrollOffsetPx, ScrollAlignment? Alignment) anchor)
    {
        PendingScrollToItem = anchor;
        PendingAnchorHook?.Invoke();
    }

    /// <summary>最近一次测量的视口沿滚动轴尺寸（像素；0 表示尚未测过、未知）。
    /// 供定位 API 在调用点即时解析对齐目标（测量消费时会以当次视口重解析）。</summary>
    internal float LastViewportAxis { get; set; }

    internal override void OnExternalScrollJump() => PendingScrollToItem = null;

    /// <summary>未实测项的尺寸估算：已实测项均值；一项未测时用默认估算（与总量估算同源）。O(1)（维护中的尺寸和）。</summary>
    internal float AverageItemSize =>
        SizeCache.Count > 0 ? _cachedSizeSum / SizeCache.Count : LazyListNode.DefaultItemEstimate;

    /// <summary>某项在全量内容中的估算起点（像素）：其前各项实测尺寸（未测用均值）加间距之和。虚拟网格按行重写。
    /// 前缀和经 Fenwick 查询 O(log n)（此前逐项扫描 O(index)）。</summary>
    internal virtual float EstimateItemStartPx(int index)
    {
        if (index <= 0)
            return 0f;

        var average = AverageItemSize;
        var cached = CachedCountPrefix(index);
        return CachedSizePrefix(index) + (index - cached) * average + LastSpacing * (index - 1);
    }

    /// <summary>
    /// 立即把指定项滚动到视口起点（对应 Compose 的 <c>scrollToItem</c>）：附加偏移为正时
    /// 项再向上滚出该像素数。索引越界钳到 [0, 项数)；已测过时立即按估算像素落位，
    /// 所属节点在随后测量里以真实尺寸再解析一次项锚（前缀项未实测时以均值估算，
    /// 与总量估算同源——像素偏移模型对项锚的适配代价）。先于首次测量调用时只记项锚、由首测落位。
    /// 会取消一切在途滚动动画。</summary>
    /// <param name="index">目标项索引（须非负）。</param>
    /// <param name="scrollOffsetPx">落位后项起点再偏移的像素（正=沿滚动方向）。</param>
    public void ScrollToItem(int index, float scrollOffsetPx = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        CancelScrollAnimationsHook?.Invoke();

        var count = LastItemCount;
        var clampedIndex = count > 0 ? Math.Min(index, count - 1) : index;
        SetPendingAnchor((clampedIndex, scrollOffsetPx, null));

        if (count > 0)
        {
            Animatable.SnapTo(Math.Clamp(
                EstimateItemStartPx(clampedIndex) + scrollOffsetPx, 0f, MaxValue));
        }
    }

    /// <summary>某项沿滚动轴的尺寸估算：已实测缓存优先，否则已实测均值（与起点估算同源）。</summary>
    internal float EstimateItemSize(int index) =>
        SizeCache.TryGetValue(index, out var measured) ? measured : AverageItemSize;

    /// <summary>
    /// 按对齐方式把某项的估算/实测起点解析为目标滚动偏移（像素，钳制在合法范围内）：
    /// Start 项起点贴视口起点；Center 项中心对齐视口中心；End 项终点对齐视口终点；
    /// Minimal 项已在 [Offset, Offset+视口] 内则保持当前偏移，越界侧贴边，项大于视口时对齐起点。
    /// 视口未知（&lt;=0）时 Start/Minimal 超界退化为项起点、Center/End 按视口 0 计算（调用方通常只在测后调用）。
    /// </summary>
    internal float ResolveAlignmentTarget(int index, ScrollAlignment alignment, float viewportAxis)
    {
        var start = EstimateItemStartPx(index);
        var size = EstimateItemSize(index);
        var target = alignment switch
        {
            ScrollAlignment.Center => start + size / 2 - viewportAxis / 2,
            ScrollAlignment.End => start + size - viewportAxis,
            ScrollAlignment.Start => start,
            _ => viewportAxis <= 0 || size > viewportAxis
                ? start
                : start < Offset
                    ? start
                    : start + size > Offset + viewportAxis
                        ? start + size - viewportAxis
                        : Offset,
        };
        return Math.Clamp(target, 0f, MaxValue);
    }

    /// <summary>项锚偏移的统一解析：对齐口径以当次视口重算，像素口径=start+附加偏移；均钳制。</summary>
    internal float ResolveAnchorOffset(
        int index, float scrollOffsetPx, ScrollAlignment? alignment, float viewportAxis) =>
        alignment is { } align
            ? ResolveAlignmentTarget(index, align, viewportAxis)
            : Math.Clamp(EstimateItemStartPx(index) + scrollOffsetPx, 0f, MaxValue);

    /// <summary>
    /// 立即把指定项按对齐方式放进视口（虚拟化定位的对齐版，替代手工像素偏移换算）：
    /// 已测过且视口已知时立即按估算落位，随后测量里以当次视口/实测尺寸再精炼一次；
    /// 未测过时只记对齐项锚、由首测落位。索引越界钳到 [0, 项数)；会取消一切在途滚动动画。
    /// </summary>
    /// <param name="index">目标项索引（须非负）。</param>
    /// <param name="alignment">该项在视口中的对齐方式（Minimal 最小滚动）。</param>
    public void BringItemIntoView(int index, ScrollAlignment alignment = ScrollAlignment.Minimal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        CancelScrollAnimationsHook?.Invoke();

        var count = LastItemCount;
        var clampedIndex = count > 0 ? Math.Min(index, count - 1) : index;
        var scrollOffsetPx = 0f;
        if (count > 0 && LastViewportAxis > 0)
        {
            var target = ResolveAlignmentTarget(clampedIndex, alignment, LastViewportAxis);
            scrollOffsetPx = target - EstimateItemStartPx(clampedIndex);
            Animatable.SnapTo(target);
        }

        SetPendingAnchor((clampedIndex, scrollOffsetPx, alignment));
    }

    /// <summary>
    /// 平滑滚动到指定项（对应 Compose 的 <c>animateScrollToItem</c>）：目标在可见区时直接动画接近；
    /// 距离超过 100 项且超过 1500px 时先瞬移到目标邻近（对应 Compose 的 teleport）再动画接近，
    /// 避免逐项物化全部中间项。无帧时钟（无宿主）时退化为 <see cref="ScrollToItem"/>。
    /// 新的用户输入/定位请求会取消本动画（抛 <see cref="OperationCanceledException"/>）。
    /// </summary>
    public Task AnimateScrollToItem(
        int index,
        float scrollOffsetPx = 0f,
        AnimationSpec<float>? spec = null,
        CancellationToken cancellationToken = default) =>
        AnimateToAnchor(index, scrollOffsetPx, null, spec, cancellationToken);

    /// <summary>
    /// 平滑滚动使指定项按对齐方式进入视口（对齐版的 <see cref="AnimateScrollToItem"/>）：
    /// 目标在可见区且 Minimal 时直接完成；远距离先瞬移到目标邻近再动画接近；
    /// 未测过/视口未知时退化为记对齐项锚由首测落位。动画终点按当次知识重解析对齐目标补齐残余。
    /// </summary>
    /// <param name="index">目标项索引（须非负）。</param>
    /// <param name="alignment">该项在视口中的对齐方式（Minimal 最小滚动）。</param>
    /// <param name="spec">动画规格；null 用默认弹簧规格。</param>
    /// <param name="cancellationToken">取消令牌（取消抛 OperationCanceledException）。</param>
    public Task AnimateBringItemIntoView(
        int index,
        ScrollAlignment alignment = ScrollAlignment.Minimal,
        AnimationSpec<float>? spec = null,
        CancellationToken cancellationToken = default) =>
        AnimateToAnchor(index, 0f, alignment, spec, cancellationToken);

    private async Task AnimateToAnchor(
        int index,
        float scrollOffsetPx,
        ScrollAlignment? alignment,
        AnimationSpec<float>? spec,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        cancellationToken.ThrowIfCancellationRequested();

        CancelScrollAnimationsHook?.Invoke();

        var count = LastItemCount;
        if (count <= 0)
        {
            // 未测过/已知为空：记项锚由首次测量落位（Compose 此时同样只能等下一次测量）。
            SetPendingAnchor((index, scrollOffsetPx, alignment));
            return;
        }

        var clampedIndex = Math.Min(index, count - 1);
        var target = ResolveAnchorOffset(clampedIndex, scrollOffsetPx, alignment, LastViewportAxis);

        // 对齐口径把解析出的绝对目标回写为附加像素（供动画终点精炼同口径对照），并登记对齐项锚：
        // 测量消费时以当次视口/实测尺寸再精炼（动画在途时不消费，见测量侧 applyAnchor 门）。
        if (alignment is not null)
        {
            scrollOffsetPx = target - EstimateItemStartPx(clampedIndex);
            SetPendingAnchor((clampedIndex, scrollOffsetPx, alignment));
        }

        // 远距离瞬移：跳到目标邻近项（偏移归零），剩余由动画接近（Compose loops>=2 后的 teleport）。
        if (Math.Abs(clampedIndex - FirstVisibleIndex) > TeleportItemThreshold &&
            Math.Abs(target - Offset) > TeleportDistancePx)
        {
            var teleportIndex = target > Offset
                ? Math.Max(0, clampedIndex - TeleportItemThreshold)
                : Math.Min(count - 1, clampedIndex + TeleportItemThreshold);
            Animatable.SnapTo(Math.Clamp(EstimateItemStartPx(teleportIndex), 0f, MaxValue));
        }

        if (Animatable.BoundClock is null)
        {
            Animatable.SnapTo(target);
            return;
        }

        await Animatable.AnimateTo(target, spec ?? DefaultScrollToItemSpec, cancellationToken: cancellationToken);

        // 动画终点对齐项锚（补动画残余误差，对应 Compose 完成后的 snapToItem）：
        // 对齐口径以当前知识重解析，像素口径按估算起点；随后测量仍会按对齐口径精炼一次。
        var exact = ResolveAnchorOffset(clampedIndex, scrollOffsetPx, alignment, LastViewportAxis);
        if (exact != Offset)
            Animatable.SnapTo(exact);
    }
}

/// <summary>
/// 窗口项物化接缝（对应 Compose 的 ItemProvider / SubcomposeLayout 子组合）：
/// 列表节点在测量时只把视口窗口（外加预取缓冲）内的项交给这里同步到内容节点，
/// 窗口外的项根本不生成元素、不建节点。声明层实现之（手里有元素工厂与协调器）。
/// 同步语义：`content` 的子节点须与 [firstIndex, lastIndex] 的项一一对应、顺序一致。
/// </summary>
internal interface ILazyListMaterializer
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
/// 视口模式（M77）：主轴有界时为独立模式（自身视口滚动，与 Compose 相同）；主轴无界时为
/// 内嵌模式——借祖先滚动器/窗口的可见切片只物化交集段，自身偏移恒 0（输入落空透传祖先、
/// 滚动条归祖先），报全量估算尺寸供祖先量测；项定位在排列阶段经祖先链委托最近真实滚动器。
/// 嵌套同向列表须限高才独立滚动（TreeView 形态），不限高则展开内嵌在外层滚动流里。项尺寸
/// 估算用已测均值，刚打开时总量/滚动条比例会随测量逐步修正。
/// </summary>
internal sealed class LazyListNode : Node, IScrollViewport
{
    /// <summary>从未测过任何项时的默认单项估算（像素）：约一行多文字的高度；测过后改用实测均值。</summary>
    internal const float DefaultItemEstimate = 48f;

    /// <summary>窗口重算的最大轮数：真实尺寸修正后窗口一般一轮收敛，二轮兜底。</summary>
    private const int MaxWindowPasses = 3;

    private readonly ScrollBehavior _behavior;
    private readonly Node _content;
    private readonly Semantics _semantics = new();
    private readonly CollectionItemSemanticsTracker _itemSemantics = new();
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

    /// <summary>最近一趟量测的模式：主轴无界时为内嵌（借祖先切片），有界时为独立（自有视口）。</summary>
    private bool _embedded;

    /// <summary>内嵌模式上一趟排列存下的可见切片（本节点内容坐标主轴起点/长度）。</summary>
    private double _sliceStart;
    private double _sliceLength;
    private bool _hasSlice;

    /// <summary>上一趟量测采用的切片起点（缓存窗口方向按切片位移判定）。</summary>
    private double _lastSliceStart;

    // 最近一次排列的槽视口（父级拉伸后的实际槽尺寸）：有界模式量测视口以此为准，
    // 否则「量测按估算钳制、排列按槽拉伸」每趟互斥、守卫逐轮自失效死循环。
    private double _slotViewportAxis = double.NaN;

    /// <summary>项动画规格：位移弹簧（stiffness 400，对应 Compose 放置动画的中低刚度弹簧口径）。</summary>
    private static readonly SpringSpec<float> ItemPlacementSpec = new(dampingRatio: 1f, stiffness: 400f);

    /// <summary>项入场淡入规格（150ms 缓出）。</summary>
    private static readonly TweenSpec<float> ItemFadeSpec = new(150, easing: EasingFunctions.EaseOut);

    /// <summary>上次测量时各存活项节点的文档坐标（主轴绝对起点）：位移动画的检测基线。</summary>
    private readonly Dictionary<Node, float> _prevDocPositions = new();

    /// <summary>在途项动画（节点 → 动画状态；动画对象是命令式同步进来的子节点，引用稳定）。</summary>
    private readonly Dictionary<Node, ItemAnimationState> _itemAnimations = new();

    private bool _hasAnimationBaseline;

    public LazyListNode(
        LazyListState state,
        ILazyListMaterializer materializer,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        double spacing = 0,
        int beyondBoundsItemCount = 0,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null,
        bool animateItems = false)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        state.PendingAnchorHook = OnPendingAnchorSet;
        _behavior = new ScrollBehavior(state, orientation, clock, overscrollEffect)
        {
            Connection = nestedScrollConnection,
        };
        Materializer = materializer;
        Spacing = spacing;
        BeyondBoundsItemCount = beyondBoundsItemCount;
        AnimateItems = animateItems;
        _content = new ContainerNode(CreateContentPolicy(orientation, spacing));
        Add(_content);

        Modifiers.AddPinned(new Clip());
        ScrollPins.Attach(this, _behavior);
        Modifiers.AddPinned(new Focusable { IsTabStop = false });
        Modifiers.AddPinned(_semantics);
        ScrollSemantics.Refresh(_semantics, _behavior);
        _semantics.ScrollToIndex = index =>
        {
            if (index < 0 || index >= Materializer.Count)
                return false;

            State.ScrollToItem(index);
            return true;
        };
    }

    /// <summary>滚动状态（长期持有，与组合行为内部引用同一实例）。</summary>
    public LazyListState State { get; private set; }

    /// <summary>待决项锚登记时唤醒排列（内嵌模式自身偏移恒 0、无值变化可触发，委托祖先靠这次失效）。</summary>
    private void OnPendingAnchorSet()
    {
        Diag.Virtualization.LogVerbose("pending anchor set -> invalidate arrange (list)");
        InvalidateArrange();
    }

    ScrollState IScrollViewport.State => State;

    public ScrollOrientation Orientation
    {
        get => _behavior.Orientation;
        internal set
        {
            _behavior.Orientation = value;
            ScrollSemantics.Refresh(_semantics, _behavior);
        }
    }

    internal ILazyListMaterializer Materializer { get; set; }

    /// <summary>窗口项的容器节点（物化接缝的同步目标；普通滚动容器里这是用户内容）。</summary>
    internal Node Content => _content;

    /// <summary>当前已物化窗口的首项数据索引（虚拟化面板的焦点/居中寻址用，内部）。</summary>
    internal int MaterializedFirstIndex => _materializedFirst;

    /// <summary>当前已物化项节点（文档序，与数据索引 MaterializedFirstIndex 起算对位；内部）。</summary>
    internal IReadOnlyList<Node> MaterializedItems => _content.Children;

    /// <summary>取已物化的指定数据索引项节点；未物化返回 null（内部）。</summary>
    internal Node? MaterializedItemAt(int index)
    {
        var offset = index - _materializedFirst;
        return offset >= 0 && offset < _content.Children.Count ? _content.Children[offset] : null;
    }

    /// <summary>组合的滚动行为（嵌套飞行链的祖先查找）。</summary>
    internal ScrollBehavior Behavior => _behavior;

    ScrollBehavior IScrollViewport.Behavior => _behavior;

    internal double Spacing { get; private set; }

    /// <summary>可见区前后各额外物化并摆放的项数（对应 Compose 的 beyondBoundsItemCount；默认 0，与现行 Compose 默认一致）。</summary>
    internal int BeyondBoundsItemCount { get; private set; }

    /// <summary>是否启用项动画（数据变化引起的位移补间与新项淡入；Compose 的 animateItem 对应物，列表级开关）。</summary>
    internal bool AnimateItems { get; private set; }

    /// <summary>声明层更新配置时调用：换状态/朝向/间距并重建内容布局策略。</summary>
    internal void ApplyConfig(
        LazyListState state,
        ScrollOrientation orientation,
        double spacing,
        int beyondBoundsItemCount,
        ILazyListMaterializer materializer,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null,
        bool animateItems = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        state.PendingAnchorHook = OnPendingAnchorSet;
        _behavior.State = state;
        if (overscrollEffect is not null)
            _behavior.OverscrollEffect = overscrollEffect;
        _behavior.Connection = nestedScrollConnection;
        Materializer = materializer;
        Spacing = spacing;
        BeyondBoundsItemCount = beyondBoundsItemCount;
        AnimateItems = animateItems;
        Orientation = orientation;
        ((ContainerNode)_content).MeasurePolicy = CreateContentPolicy(orientation, spacing);
        _hasMeasured = false;
        _cacheDirection = 1;
        _lastMeasureOffset = state.Offset;
        _hasSlice = false;
        _lastSliceStart = 0;
        InvalidateMeasure();
    }

    static MeasurePolicy CreateContentPolicy(ScrollOrientation orientation, double spacing) =>
        orientation == ScrollOrientation.Vertical
            ? new ColumnLayout(spacing)
            : new RowLayout(spacing);

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var diagWatch = Diag.Virtualization.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        var state = State;
        var count = Math.Max(0, Materializer.Count);
        if (count != _lastCount)
        {
            state.ClearSizeCache();
            _lastCount = count;
            _materializedFirst = 0;
            _materializedLast = -1;
            _hasMeasured = false;
            _cacheDirection = 1;
            _lastMeasureOffset = State.Offset;
            _hasSlice = false;
            _lastSliceStart = 0;
        }

        var vertical = Orientation == ScrollOrientation.Vertical;

        // 双模式（M77）：主轴有界为独立视口（钳估算总量）；主轴无界为内嵌模式——视口取
        // 上一趟排列存下的祖先可见切片（本节点内容坐标），自身无可滚范围（MaxValue=0），
        // 输入剩余量自然透传祖先链。独立模式的偏移口径不变。
        var estimate = EstimateTotal(count, state);
        var (minAxis, maxAxis) = vertical
            ? (constraints.MinHeight, constraints.MaxHeight)
            : (constraints.MinWidth, constraints.MaxWidth);
        _embedded = double.IsInfinity(maxAxis);
        double viewportAxis;
        float offset;
        if (_embedded)
        {
            var (sliceStart, sliceLength) = _hasSlice
                ? (_sliceStart, _sliceLength)
                : InheritedViewport.ProvisionalSlice(this, vertical, estimate);
            viewportAxis = sliceLength;
            offset = (float)Math.Clamp(sliceStart, 0, Math.Max(0, estimate));
            State.MaxValue = 0f;
            _behavior.ContainerAxis = (float)Math.Max(0, sliceLength);
            state.LastViewportAxis = (float)Math.Max(0, sliceLength);
            _behavior.ClampOffset();
            if (_hasMeasured && sliceStart != _lastSliceStart)
                _cacheDirection = Math.Sign(sliceStart - _lastSliceStart);
            _lastSliceStart = sliceStart;
        }
        else
        {
            viewportAxis = double.IsFinite(_slotViewportAxis)
                ? Math.Clamp(_slotViewportAxis, minAxis, maxAxis)
                : Math.Clamp(estimate, minAxis, maxAxis);
            State.MaxValue = Math.Max(0f, (float)(estimate - viewportAxis));
            _behavior.ContainerAxis = (float)viewportAxis;
            state.LastViewportAxis = (float)viewportAxis;
            _behavior.ClampOffset();
            offset = State.Offset;
        }

        // 列表级挂载定位修饰器（BringItemIntoView）：首测登记一次对齐定位请求并消费标记
        //（再次测量同配置不重触发；配置变更经描述符 Update 解禁）。
        BringItemIntoViewConsumption.TryConsume(this, state);

        // 定位 API 的项锚解析（像素偏移模型对 Compose 项锚状态的适配）：
        // 测量开始时若有未决项锚且当前无动画在途，按当前尺寸知识把偏移落到目标项起点；
        // 多趟收敛中随实测尺寸回写再精炼一轮（循环内），本次测量结束清除。
        state.LastItemCount = count;
        state.LastSpacing = (float)Spacing;
        var pendingAnchor = state.PendingScrollToItem;
        var applyAnchor = pendingAnchor is not null && !_embedded &&
            !state.Animatable.IsRunning && !state.ExternalAnimationActive;
        if (_embedded && pendingAnchor is not null)
        {
            // 内嵌模式定位委托祖先（排列阶段执行）：先停掉自身一切动画值，偏移恒 0 不与委托打架；
            // 待决项锚保留到排列闭包消费（取消路径须显式保留待决项，否则被 CancelWheelAnimation 清掉）。
            _behavior.CancelAllScrollAnimations(clearPending: false);
            state.Animatable.SnapTo(0f);
        }
        var anchorIndex = 0;
        var anchorOffsetPx = 0f;
        ScrollAlignment? anchorAlignment = null;
        if (applyAnchor)
        {
            anchorIndex = count > 0 ? Math.Min(pendingAnchor!.Value.Index, count - 1) : pendingAnchor!.Value.Index;
            anchorOffsetPx = pendingAnchor.Value.ScrollOffsetPx;
            anchorAlignment = pendingAnchor.Value.Alignment;
            if (count > 0)
            {
                offset = state.ResolveAnchorOffset(
                    anchorIndex, anchorOffsetPx, anchorAlignment, (float)viewportAxis);
                state.Animatable.SnapTo(offset);
            }
        }

        var contentConstraints = vertical
            ? constraints with { MaxHeight = double.PositiveInfinity }
            : constraints with { MaxWidth = double.PositiveInfinity };

        // 缓存窗口方向：两次测量间的偏移增量（Compose 的 onScroll(delta)）；首趟保持默认向前（初始预取）。
        // 内嵌模式的方向在切片解析处已按切片位移判定（offset 是切片起点而非自身偏移）。
        if (!_embedded && _hasMeasured && offset != _lastMeasureOffset)
            _cacheDirection = Math.Sign(offset - _lastMeasureOffset);

        // 可见区填充以多趟收敛模拟 Compose 的逐项 getAndMeasure：先按估算尺寸定窗口、同步物化、
        // 量真实尺寸并回写缓存，再以真实尺寸重算可见区；窗口每次都按重算结果整窗同步
        // （上趟“只为量尺寸而物化、实际在屏外”的项在此趟被释放——对应 Compose 的 remeasureNeeded）。
        Placeable? placeable = null;
        // 两模式的范围计算统一口径：独立=自身偏移+视口，内嵌=切片起点+切片长度（不再有无界全量）。
        var desired = ComputeDesiredRange(count, offset, viewportAxis, state, false);
        for (var pass = 0; pass < MaxWindowPasses; pass++)
        {
            Materializer.SyncWindow(this, desired.First, desired.Last);
            _materializedFirst = desired.First;
            _materializedLast = desired.Last;
            placeable = scope.Measure(_content, contentConstraints);
            UpdateSizeCache(state, desired.First, desired.Last);

            // 真实尺寸修正后总量/MaxValue 可能变化：钳回偏移再重算（Compose 的 scrollBack 在此的等价处理）。
            var totalNow = EstimateTotal(count, state);
            State.MaxValue = _embedded ? 0f : Math.Max(0f, (float)(totalNow - viewportAxis));
            _behavior.ClampOffset();
            offset = _embedded ? offset : State.Offset;

            // 项锚精炼：本趟量出的真实尺寸可能修正目标起点估算（前缀未测项仍用均值）；
            // 对齐口径下以实测项尺寸与本次视口重解析（ResolveAnchorOffset 内部含钳制）。
            if (applyAnchor && count > 0)
            {
                var refined = state.ResolveAnchorOffset(
                    anchorIndex, anchorOffsetPx, anchorAlignment, (float)viewportAxis);
                if (refined != offset)
                {
                    offset = refined;
                    state.Animatable.SnapTo(offset);
                }
            }

            var next = ComputeDesiredRange(count, offset, viewportAxis, state, false);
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

        // 集合语义自动赋予：容器行列数（项数已知）+ 物化项行/列索引（用户自设值不覆盖）。
        _semantics.CollectionInfo = vertical
            ? new CollectionInfo(count, 1)
            : new CollectionInfo(1, count);
        for (var k = 0; k < _content.Children.Count; k++)
        {
            var index = desired.First + k;
            _itemSemantics.Update(
                _content.Children[k],
                vertical
                    ? new CollectionItemInfo(index, 1, 0, 1)
                    : new CollectionItemInfo(0, 1, index, 1));
        }

        // 窗口首项在全量内容中的绝对起点：摆放时内容子节点从本地 0 堆叠，
        // 须按 (偏移 − 窗口起点) 平移（直接按 -偏移 会把整个窗口再上移一个窗口起点，偏移越大错位越大、窗口全飞出框外）。
        var average = AverageEstimate(state);
        var windowStart = PrefixStartPx(state, average, _materializedFirst);

        // 总量随真实尺寸修正后同步给滚动状态（与循环内最后一次一致，此处确保偏移钳制后的值生效）。
        var total = EstimateTotal(count, state);
        State.MaxValue = _embedded ? 0f : Math.Max(0f, (float)(total - viewportAxis));
        _behavior.ClampOffset();

        if (AnimateItems)
            UpdateItemAnimations(windowStart);
        else if (_itemAnimations.Count > 0)
            ClearAllItemAnimations();

        _hasMeasured = true;
        _lastMeasureOffset = _embedded ? (float)offset : State.Offset;
        if (applyAnchor)
            state.PendingScrollToItem = null;

        // 横轴填满有界约束（Compose LazyLayout 口径）：否则容器只包住最宽项，空白区不进命中路径、
        // 拖动/滚轮落到外层滚动器上（用户实测问题）。滚动轴仍按内容/视口测量结果钳制；
        // 内嵌模式主轴报全量估算（物化窗口只是其中切片，祖先按全量定位切片）。
        var measuredSize = placeable!.MeasuredSize;
        var size = constraints.Constrain(new Size(
            vertical ? (double.IsInfinity(constraints.MaxWidth) ? measuredSize.Width : constraints.MaxWidth) : measuredSize.Width,
            vertical ? measuredSize.Height : (double.IsInfinity(constraints.MaxHeight) ? measuredSize.Height : constraints.MaxHeight)));
        if (_embedded)
        {
            size = constraints.Constrain(vertical
                ? new Size(size.Width, total)
                : new Size(total, size.Height));
        }
        if (diagWatch is not null)
        {
            Diag.Virtualization.LogInfo(
                "measure {ElapsedMs:0.00}ms off={Offset:0} emb={Embedded} slice={SliceStart:0}+{SliceLength:0} win=[{First},{Last}] vis=[{FirstVisible},{LastVisible}] dir={Dir} kids={Kids} count={Count}",
                diagWatch.Elapsed.TotalMilliseconds, State.Offset, _embedded, _sliceStart, _sliceLength,
                _materializedFirst, _materializedLast, desired.FirstVisible, desired.LastVisible,
                _cacheDirection, _content.Children.Count, count);
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            if (_embedded)
            {
                // 内嵌排列守卫：登记祖先滚动/窗口尺寸观察（变化只失效本节点排列），
                // 按当前几何重算切片并存下供下趟量测；目标物化范围变了才失效重测。
                InheritedViewport.ObserveAncestors(this);

                Diag.Virtualization.LogVerbose(
                    "list arrange embedded pending={Pending} running={Running} external={External}",
                    state.PendingScrollToItem?.Index.ToString() ?? "null",
                    state.Animatable.IsRunning, state.ExternalAnimationActive);

                // 待决项锚委托祖先链：以新鲜坐标把目标项矩形滚进最近真实滚动器可见区
                // （内嵌祖先 MaxValue=0 自动跳过，链式逻辑与节点级 BringIntoView 同一套）。
                var pendingAnchor = state.PendingScrollToItem;
                if (pendingAnchor is { } pending && state.Animatable.IsRunning)
                {
                    Diag.Virtualization.LogWarn(
                        "bringinto-view blocked (list) index={Index} animRunning=true external={External}",
                        pending.Index, state.ExternalAnimationActive);
                }
                else if (pendingAnchor is { } pending2 &&
                    !state.Animatable.IsRunning && !state.ExternalAnimationActive)
                {
                    Diag.Virtualization.LogInfo(
                        "bringinto-view consumed (list) index={Index} px={Px:0}",
                        pending2.Index, pending2.ScrollOffsetPx);
                    state.PendingScrollToItem = null;
                    var anchorIndex = count > 0 ? Math.Min(pending2.Index, count - 1) : pending2.Index;
                    var itemStart = state.EstimateItemStartPx(anchorIndex) +
                        (pending2.Alignment is null ? pending2.ScrollOffsetPx : 0f);
                    var itemSize = state.EstimateItemSize(anchorIndex);
                    var rect = vertical
                        ? new Rect(0, itemStart, Size.Width, itemSize)
                        : new Rect(itemStart, 0, itemSize, Size.Height);
                    var mainAlignment = pending2.Alignment ?? ScrollAlignment.Start;
                    ScrollBehavior.BringIntoViewNode(
                        this, rect,
                        vertical ? mainAlignment : ScrollAlignment.Minimal,
                        vertical ? ScrollAlignment.Minimal : mainAlignment);
                }

                var (freshStart, freshLength) = InheritedViewport.SliceInLocal(this, vertical);
                _sliceStart = freshStart;
                _sliceLength = freshLength;
                _hasSlice = true;
                var fresh = ComputeDesiredRange(
                    count, (float)Math.Clamp(freshStart, 0, Math.Max(0, total)), freshLength, state, false);
                if (fresh.First != _materializedFirst || fresh.Last != _materializedLast)
                {
                    Diag.Virtualization.LogWarn(
                        "slice divergence fresh=[{FreshFirst},{FreshLast}] materialized=[{MatFirst},{MatLast}] slice={SliceStart:0}+{SliceLength:0} total={Total:0}",
                        fresh.First, fresh.Last, _materializedFirst, _materializedLast, freshStart, freshLength, total);
                    InvalidateMeasure();
                }

                // 内容按全量坐标摆放：窗口首项子节点本地 0 对应内容坐标 windowStart。
                _behavior.LastPlacedOffset = State.Offset;
                if (vertical)
                    s.Arrange(placeable, 0, windowStart, placeable.MeasuredSize);
                else
                    s.Arrange(placeable, windowStart, 0, placeable.MeasuredSize);
                return;
            }

            // 排列视口与量测视口不一致（父级拉伸改了槽尺寸）：窗口按旧视口物化、当前帧先按旧窗摆放，
            // 触发重测让下一趟以新视口重算窗口（WinUI 虚拟面板同类守卫）。
            var arrangeViewportAxis = vertical ? s.ParentHeight : s.ParentWidth;
            if (!double.IsInfinity(arrangeViewportAxis) && arrangeViewportAxis > 0)
                _slotViewportAxis = arrangeViewportAxis;
            if (!double.IsInfinity(arrangeViewportAxis) && !arrangeViewportAxis.Equals(viewportAxis))
            {
                Diag.Virtualization.LogThrottled(DiagLevel.Warn, "list-viewport-mismatch", 1000,
                    "list viewport mismatch arrange={Arrange:0} measure={Measure:0} size={Measured:0}x{MeasuredH:0} maxAxis={MaxAxis:0}",
                    arrangeViewportAxis, viewportAxis, MeasuredSize.Width, MeasuredSize.Height, maxAxis);
                InvalidateMeasure();
            }

            var shift = State.Offset + _behavior.OverscrollDisplay - windowStart;
            _behavior.LastPlacedOffset = State.Offset;
            if (vertical)
                s.Arrange(placeable, 0, -shift, placeable.MeasuredSize);
            else
                s.Arrange(placeable, -shift, 0, placeable.MeasuredSize);
        });
    }

    /// <summary>某项沿滚动轴的有效占用（含其前的间距；第一项前无间距）。</summary>
    float ItemOccupancy(LazyListState state, float average, int index) =>
        (state.SizeCache.TryGetValue(index, out var size) ? size : average) +
        (index == 0 ? 0f : (float)Spacing);

    float AverageEstimate(LazyListState state) => state.AverageItemSize;

    /// <summary>第 index 项起点的前缀和（其前各项占用之和，经 Fenwick 查询）：与逐项累计 ItemOccupancy 同值。</summary>
    float PrefixStartPx(LazyListState state, float average, int index)
    {
        if (index <= 0)
            return 0f;

        var cached = state.CachedCountPrefix(index);
        return state.CachedSizePrefix(index) + (index - cached) * average + (float)Spacing * (index - 1);
    }

    /// <summary>第 index 项的终点（起点 + 本项占用）。</summary>
    float PrefixEndPx(LazyListState state, float average, int index) =>
        PrefixStartPx(state, average, index) +
        (state.SizeCache.TryGetValue(index, out var size) ? size : average) +
        (index == 0 ? 0f : (float)Spacing);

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
        // 二分搜索（此前从 0 线性扫描，深滚动时主导量测成本）：找首个终点越过 offset 的项；
        // 偏移超过总量时回退末项（与旧线性扫描的 i==count−1 回退同值）。
        var firstVisible = count - 1;
        var lo = 0;
        var hi = count - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (PrefixEndPx(state, average, mid) > offset)
            {
                firstVisible = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        var firstVisibleScrollOffset = offset - PrefixStartPx(state, average, firstVisible);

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

    /// <summary>估算总量 O(1)：已测尺寸和 + 未测项按均值补齐 + 间距 ×(count−1)。
    /// 前提：尺寸缓存的索引都落在 [0,count) 内（项数变化时节点先整表清空，前缀和口径一致；
    /// 此前逐项扫描全表 O(count) 且每趟量测多次调用，是深列表量测线性的主因）。</summary>
    float EstimateTotal(int count, LazyListState state)
    {
        if (count <= 0)
            return 0f;

        var cachedCount = state.CachedCountPrefix(count);
        return state.CachedSizePrefix(count)
            + (count - cachedCount) * AverageEstimate(state)
            + (float)Spacing * (count - 1);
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

            state.SetCachedSize(index, vertical
                ? (float)children[k].MeasuredSize.Height
                : (float)children[k].MeasuredSize.Width);
        }
    }

    /// <summary>单项的在途动画状态（位移与不透明度各一只动画值，共用一个 VisualProperties 与取消令牌）。</summary>
    private sealed class ItemAnimationState(VisualProperties layer)
    {
        public VisualProperties Layer { get; } = layer;

        public Animatable<float, AnimationVector1D> OffsetAnim { get; } = new(0f, TwoWayConverters.Float);

        public Animatable<float, AnimationVector1D> OpacityAnim { get; } = new(1f, TwoWayConverters.Float);

        public CancellationTokenSource? Stop { get; set; }
    }

    /// <summary>
    /// 项动画更新（每次测量末尾）：以文档坐标（窗口起点 + 项前累计占用）为基线比较存活项——
    /// 坐标变化即数据变化引起的位移（纯滚动不改变文档坐标），以弹簧位移补间归位；
    /// 基线外的新项仅在偏移与上次测量相同（数据变化）时淡入，滚动入窗不淡入。
    /// 首测只建基线。在途动画值在本趟写入各自图层（值变化经快照跟踪自动续测，直到停稳）。
    /// </summary>
    void UpdateItemAnimations(float windowStart)
    {
        var vertical = Orientation == ScrollOrientation.Vertical;
        var children = _content.Children;
        var current = new Dictionary<Node, float>(children.Count);
        var pos = windowStart;
        for (var k = 0; k < children.Count; k++)
        {
            var child = children[k];
            current[child] = pos;
            pos += (vertical ? (float)child.MeasuredSize.Height : (float)child.MeasuredSize.Width) +
                   (float)Spacing;
        }

        var offsetUnchanged = Math.Abs(State.Offset - _lastMeasureOffset) < 0.5f;

        if (!_hasAnimationBaseline)
        {
            _prevDocPositions.Clear();
            foreach (var pair in current)
                _prevDocPositions[pair.Key] = pair.Value;

            _hasAnimationBaseline = true;
            return;
        }

        foreach (var pair in current)
        {
            var child = pair.Key;
            if (_prevDocPositions.TryGetValue(child, out var prevPos))
            {
                var delta = prevPos - pair.Value;
                if (Math.Abs(delta) > 0.5f)
                    StartPlacementAnimation(child, delta);
            }
            else if (offsetUnchanged)
            {
                StartFadeIn(child);
            }
        }

        _prevDocPositions.Clear();
        foreach (var pair in current)
            _prevDocPositions[pair.Key] = pair.Value;

        // 离窗项的动画取消并遗忘（节点可能日后以同实例回窗，此时按新项处理）。
        List<Node>? gone = null;
        foreach (var node in _itemAnimations.Keys)
        {
            if (!current.ContainsKey(node))
                (gone ??= []).Add(node);
        }

        if (gone is not null)
        {
            foreach (var node in gone)
            {
                CancelItemAnimation(node);
                _itemAnimations.Remove(node);
            }
        }

        ApplyItemAnimationValues(current);
    }

    void ApplyItemAnimationValues(Dictionary<Node, float> current)
    {
        List<Node>? settled = null;
        foreach (var pair in _itemAnimations)
        {
            if (!current.ContainsKey(pair.Key))
                continue;

            var entry = pair.Value;
            ApplyEntry(entry);
            if (entry.OffsetAnim.Value == 0f && !entry.OffsetAnim.IsRunning &&
                entry.OpacityAnim.Value == 1f && !entry.OpacityAnim.IsRunning)
            {
                entry.Layer.TranslationX = 0;
                entry.Layer.TranslationY = 0;
                entry.Layer.ScaleX = 1;
                entry.Layer.ScaleY = 1;
                entry.Layer.Rotation = 0;
                entry.Layer.Opacity = 1;
                (settled ??= []).Add(pair.Key);
            }
        }

        if (settled is not null)
        {
            foreach (var node in settled)
            {
                CancelItemAnimation(node);
                _itemAnimations.Remove(node);
            }
        }
    }

    void ApplyEntry(ItemAnimationState entry)
    {
        var offset = entry.OffsetAnim.Value;
        entry.Layer.TranslationX = Orientation == ScrollOrientation.Vertical ? 0 : offset;
        entry.Layer.TranslationY = Orientation == ScrollOrientation.Vertical ? offset : 0;
        entry.Layer.Opacity = entry.OpacityAnim.Value;
    }

    ItemAnimationState GetOrCreateEntry(Node item)
    {
        if (_itemAnimations.TryGetValue(item, out var existing))
            return existing;

        // 项自带的 VisualProperties 若已存在则复用之（动画会写其平移/不透明度，项应避免同时声明视觉属性）。
        var layer = item.Modifiers.Find<VisualProperties>() ?? new VisualProperties();
        if (!item.Modifiers.FindAll<VisualProperties>().Contains(layer))
            item.Modifiers.AddPinned(layer);

        var entry = new ItemAnimationState(layer)
        {
            Stop = new CancellationTokenSource(),
        };
        entry.OffsetAnim.BindClock(_behavior.FrameClock);
        entry.OpacityAnim.BindClock(_behavior.FrameClock);
        entry.OffsetAnim.SnapTo(0f);
        entry.OpacityAnim.SnapTo(1f);
        _itemAnimations[item] = entry;
        return entry;
    }

    void StartPlacementAnimation(Node item, float delta)
    {
        var entry = GetOrCreateEntry(item);
        entry.Stop?.Cancel();
        entry.Stop?.Dispose();
        entry.OffsetAnim.SetFromDriver(delta, new AnimationVector1D(0f));
        ApplyEntry(entry);

        var clock = _behavior.FrameClock;
        if (clock is null)
        {
            entry.OffsetAnim.SnapTo(0f);
            ApplyEntry(entry);
            return;
        }

        var stop = new CancellationTokenSource();
        entry.Stop = stop;
        _ = AnimateOffsetAsync(entry, stop.Token);
    }

    void StartFadeIn(Node item)
    {
        var entry = GetOrCreateEntry(item);
        entry.Stop?.Cancel();
        entry.Stop?.Dispose();
        entry.OpacityAnim.SnapTo(0f);
        ApplyEntry(entry);

        var clock = _behavior.FrameClock;
        if (clock is null)
        {
            entry.OpacityAnim.SnapTo(1f);
            ApplyEntry(entry);
            return;
        }

        var stop = new CancellationTokenSource();
        entry.Stop = stop;
        _ = AnimateOpacityAsync(entry, stop.Token);
    }

    async Task AnimateOffsetAsync(ItemAnimationState entry, CancellationToken cancellationToken)
    {
        try
        {
            await entry.OffsetAnim.AnimateTo(0f, ItemPlacementSpec, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    async Task AnimateOpacityAsync(ItemAnimationState entry, CancellationToken cancellationToken)
    {
        try
        {
            await entry.OpacityAnim.AnimateTo(1f, ItemFadeSpec, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    void CancelItemAnimation(Node item)
    {
        if (!_itemAnimations.TryGetValue(item, out var entry))
            return;

        entry.Stop?.Cancel();
        entry.Stop?.Dispose();
        entry.Stop = null;
    }

    void ClearAllItemAnimations()
    {
        foreach (var entry in _itemAnimations.Values)
        {
            entry.Stop?.Cancel();
            entry.Stop?.Dispose();
            entry.Layer.TranslationX = 0;
            entry.Layer.TranslationY = 0;
            entry.Layer.ScaleX = 1;
            entry.Layer.ScaleY = 1;
            entry.Layer.Rotation = 0;
            entry.Layer.Opacity = 1;
        }

        _itemAnimations.Clear();
    }
}
