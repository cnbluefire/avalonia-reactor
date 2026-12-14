using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 瀑布流网格状态（对应 Compose 的 <c>LazyStaggeredGridState</c>）：与列表/网格共用尺寸缓存，
/// 项起点估算按最短泳道装箱模拟（节点测量时写入泳道数与 span 选择器）。
/// </summary>
public sealed class LazyStaggeredGridState : LazyListState
{
    /// <summary>最近一次测量的泳道数（节点写入；未测为 0）。</summary>
    internal int LastLaneCount { get; set; }

    /// <summary>最近一次测量的 span 选择器（节点写入）。</summary>
    internal Func<int, int>? LastSpanSelector { get; set; }

    /// <summary>
    /// 按装箱模拟估算：打包到目标项为止，其主轴起点即返回（行尾间距在装箱内统一处理）。
    /// </summary>
    internal override float EstimateItemStartPx(int index)
    {
        if (LastLaneCount <= 0 || index <= 0)
            return LastLaneCount <= 0 ? base.EstimateItemStartPx(index) : 0f;

        var average = AverageItemSize;
        var placements = StaggeredPacking.Pack(
            index + 1,
            LastLaneCount,
            LastSpanSelector,
            i => SizeCache.TryGetValue(i, out var cached) ? cached : average,
            LastSpacing);
        return placements[index].MainStart;
    }
}

/// <summary>
/// 瀑布流装箱共享逻辑（节点测量、布局策略、状态估算共用同一规则）：
/// 项依次装入“当前尾端最小的泳道区间”——span 跨多道时选使区间最大尾端最小的起点（平局取最左）；
/// 每道尾端为已放项终点 + 主轴间距（下一可用起点）；整行跨度（span=泳道数）占满并重置所有道尾端。
/// </summary>
internal static class StaggeredPacking
{
    internal readonly record struct Placement(int LaneStart, int Span, float MainStart, float MainEnd, float NextAvailable);

    internal static int SpanOf(Func<int, int>? selector, int index, int laneCount) =>
        Math.Clamp(selector?.Invoke(index) ?? 1, 1, Math.Max(1, laneCount));

    /// <summary>在给定各道尾端下为 nextSpan 选最优起点泳道，返回 (起点泳道, 该区间最大尾端)。</summary>
    internal static (int LaneStart, float MaxEnd) ChooseLane(float[] laneEnds, int span)
    {
        var bestLane = 0;
        var bestMax = float.MaxValue;
        for (var lane = 0; lane + span <= laneEnds.Length; lane++)
        {
            var max = laneEnds[lane];
            for (var k = lane + 1; k < lane + span; k++)
                max = Math.Max(max, laneEnds[k]);

            if (max < bestMax)
            {
                bestMax = max;
                bestLane = lane;
            }
        }

        return (bestLane, bestMax);
    }

    /// <summary>打包 count 项（尺寸由 sizeOf 给出），返回每项的落位。</summary>
    internal static List<Placement> Pack(
        int count, int laneCount, Func<int, int>? selector, Func<int, float> sizeOf, float spacing) =>
        PackInto(new List<Placement>(count), count, laneCount, selector, sizeOf, spacing);

    /// <summary>同 Pack，但复用传入列表（节点按趟缓存缓冲，避免每趟量测整表分配）。</summary>
    internal static List<Placement> PackInto(
        List<Placement> result, int count, int laneCount, Func<int, int>? selector, Func<int, float> sizeOf, float spacing)
    {
        var laneEnds = new float[Math.Max(1, laneCount)];
        result.Clear();
        if (result.Capacity < count)
            result.Capacity = count;
        for (var i = 0; i < count; i++)
        {
            var span = SpanOf(selector, i, laneCount);
            var (lane, start) = ChooseLane(laneEnds, span);
            var end = start + sizeOf(i);
            var next = end + spacing;
            result.Add(new Placement(lane, span, start, end, next));
            for (var k = lane; k < lane + span; k++)
                laneEnds[k] = next;
        }

        return result;
    }

    /// <summary>打包 [0, beforeCount) 后各道尾端（窗口起点策略的初始尾端）。</summary>
    internal static float[] LaneEndsBefore(
        int beforeCount, int laneCount, Func<int, int>? selector, Func<int, float> sizeOf, float spacing)
    {
        var laneEnds = new float[Math.Max(1, laneCount)];
        for (var i = 0; i < beforeCount; i++)
        {
            var span = SpanOf(selector, i, laneCount);
            var (lane, start) = ChooseLane(laneEnds, span);
            var next = start + sizeOf(i) + spacing;
            for (var k = lane; k < lane + span; k++)
                laneEnds[k] = next;
        }

        return laneEnds;
    }
}

/// <summary>
/// 瀑布流内容布局策略：物化项按测得真实尺寸逐项最短装箱摆放（与 <see cref="StaggeredPacking"/> 同一规则）；
/// 各道初始尾端由节点按窗口起点前的估算装箱给出（<see cref="InitialLaneEnds"/>，含间距的下一可用起点）。
/// 项跨轴被钳到其 span 占的泳道合计（主轴不限）。位置为文档主轴坐标，容器按 −偏移摆放。
/// </summary>
internal sealed class StaggeredGridLayoutPolicy : MeasurePolicy
{
    internal float[] LaneSizes { get; set; } = [];

    internal ScrollOrientation Orientation { get; set; } = ScrollOrientation.Vertical;

    internal double CrossSpacing { get; set; }

    internal double MainSpacing { get; set; }

    internal Func<int, int>? SpanSelector { get; set; }

    internal int StartIndex { get; set; }

    internal float[] InitialLaneEnds { get; set; } = [];

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var laneCount = Math.Max(1, LaneSizes.Length);
        var laneStarts = new double[laneCount];
        for (var k = 1; k < laneCount; k++)
            laneStarts[k] = laneStarts[k - 1] + LaneSizes[k - 1] + CrossSpacing;

        var totalCross = laneCount == 0
            ? 0d
            : laneStarts[laneCount - 1] + LaneSizes[laneCount - 1];

        var vertical = Orientation == ScrollOrientation.Vertical;
        var laneEnds = InitialLaneEnds.Length == laneCount
            ? (float[])InitialLaneEnds.Clone()
            : new float[laneCount];

        var placeables = new Placeable[measurables.Count];
        var positions = new (double X, double Y)[measurables.Count];
        var maxEnd = 0f;

        // 本框架的 GridCells 产出的各道尺寸恒相等（Fixed/Adaptive 均分同值、FixedSize 定值），
        // 故 span 的跨轴合计与起点泳道无关，可先量测再按真实主轴尺寸选道（与节点模拟同一规则）。
        var unitLane = laneCount > 0 ? LaneSizes[0] : 0f;

        for (var k = 0; k < measurables.Count; k++)
        {
            var span = StaggeredPacking.SpanOf(SpanSelector, StartIndex + k, laneCount);
            var crossSize = span * unitLane + CrossSpacing * (span - 1);

            var childConstraints = vertical
                ? new Constraints(crossSize, crossSize, 0, constraints.MaxHeight)
                : new Constraints(0, constraints.MaxWidth, crossSize, crossSize);
            var placeable = scope.Measure(measurables[k], childConstraints);
            placeables[k] = placeable;

            var mainSize = vertical ? placeable.Height : placeable.Width;
            var (lane, start) = StaggeredPacking.ChooseLane(laneEnds, span);
            positions[k] = vertical
                ? (laneStarts[lane], start)
                : (start, laneStarts[lane]);

            var next = (float)(start + mainSize + MainSpacing);
            maxEnd = Math.Max(maxEnd, (float)(start + mainSize));
            for (var l = lane; l < lane + span; l++)
                laneEnds[l] = next;
        }

        var totalMain = measurables.Count == 0 ? 0d : maxEnd;
        var size = constraints.Constrain(vertical
            ? new Size(totalCross, totalMain)
            : new Size(totalMain, totalCross));

        return scope.Layout(size.Width, size.Height, s =>
        {
            for (var k = 0; k < measurables.Count; k++)
                s.Arrange(placeables[k], positions[k].X, positions[k].Y, placeables[k].MeasuredSize);
        });
    }
}

/// <summary>
/// 瀑布流窗口物化接缝（同 <see cref="ILazyGridMaterializer"/> 的瀑布流版）。
/// </summary>
internal interface ILazyStaggeredGridMaterializer
{
    /// <summary>当前项数（每次测量读取；变化时节点清尺寸缓存）。</summary>
    int Count { get; }

    /// <summary>把范围项同步到 owner 的内容节点（顺序与索引一致）。</summary>
    void SyncWindow(LazyStaggeredGridNode owner, int firstIndex, int lastIndex);
}

/// <summary>
/// 瀑布流网格节点（对应 Compose 的 <c>LazyVerticalStaggeredGrid</c>/<c>LazyHorizontalStaggeredGrid</c>）：
/// 项按 span 依次装入当前最短的泳道区间；测量以全量装箱模拟（尺寸取缓存/均值）定可见范围，
/// 同步窗口、量真实尺寸后重算至多三趟收敛（适配理由同虚拟列表）。内容策略按真实尺寸重新装箱摆放，
/// 位置为文档坐标、容器按 −偏移摆放。主轴无界时物化全部项；跨轴无界时泳道退化同网格。
/// 与网格的差别仅在打包规则；滚动行为、缓存窗口、集合语义接缝与网格共用同套口径
///（语义上行数未知记 −1、列数为泳道数，横向对称）。
/// </summary>
internal sealed class LazyStaggeredGridNode : Node, IScrollViewport
{
    private const int MaxWindowPasses = 3;

    private readonly ScrollBehavior _behavior;
    private readonly StaggeredGridLayoutPolicy _contentPolicy;
    private readonly Node _content;
    private readonly Semantics _semantics = new();
    private readonly CollectionItemSemanticsTracker _itemSemantics = new();
    private int _lastCount = -1;
    private int _materializedFirst;

    /// <summary>装箱结果缓冲（PackAll 多趟复用同一列表，免每趟整表分配；同步消费、不用跨趟持有）。</summary>
    private readonly List<StaggeredPacking.Placement> _placementsBuffer = [];
    private int _materializedLast = -1;
    private float _lastMeasureOffset;
    private bool _hasMeasured;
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

    public LazyStaggeredGridNode(
        LazyStaggeredGridState state,
        ILazyStaggeredGridMaterializer materializer,
        GridCells cells,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        double spacing = 0,
        double crossSpacing = 0,
        int beyondBoundsItemCount = 0,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null,
        Func<int, int>? spanSelector = null)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        ArgumentNullException.ThrowIfNull(cells);
        State = state;
        state.PendingAnchorHook = OnPendingAnchorSet;
        _behavior = new ScrollBehavior(state, orientation, clock, overscrollEffect)
        {
            Connection = nestedScrollConnection,
        };
        Materializer = materializer;
        Cells = cells;
        Spacing = spacing;
        CrossSpacing = crossSpacing;
        BeyondBoundsItemCount = beyondBoundsItemCount;
        SpanSelector = spanSelector;
        _contentPolicy = new StaggeredGridLayoutPolicy
        {
            Orientation = orientation,
            MainSpacing = spacing,
            CrossSpacing = crossSpacing,
            SpanSelector = spanSelector,
        };
        _content = new ContainerNode(_contentPolicy);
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

    /// <summary>滚动状态（长期持有；起点估算按装箱模拟）。</summary>
    public LazyStaggeredGridState State { get; private set; }

    /// <summary>待决项锚登记时唤醒排列（内嵌模式自身偏移恒 0、无值变化可触发，委托祖先靠这次失效）。</summary>
    private void OnPendingAnchorSet() => InvalidateArrange();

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

    internal ILazyStaggeredGridMaterializer Materializer { get; set; }

    internal Node Content => _content;

    internal ScrollBehavior Behavior => _behavior;

    ScrollBehavior IScrollViewport.Behavior => _behavior;

    internal GridCells Cells { get; private set; }

    internal double Spacing { get; private set; }

    internal double CrossSpacing { get; private set; }

    internal int BeyondBoundsItemCount { get; private set; }

    internal Func<int, int>? SpanSelector { get; private set; }

    /// <summary>声明层更新配置时调用：换状态/泳道/朝向/间距/span 并重建内容布局参数。</summary>
    internal void ApplyConfig(
        LazyStaggeredGridState state,
        GridCells cells,
        ScrollOrientation orientation,
        double spacing,
        double crossSpacing,
        int beyondBoundsItemCount,
        ILazyStaggeredGridMaterializer materializer,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null,
        Func<int, int>? spanSelector = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        state.PendingAnchorHook = OnPendingAnchorSet;
        _behavior.State = state;
        if (overscrollEffect is not null)
            _behavior.OverscrollEffect = overscrollEffect;
        _behavior.Connection = nestedScrollConnection;
        Materializer = materializer;
        Cells = cells;
        Spacing = spacing;
        CrossSpacing = crossSpacing;
        BeyondBoundsItemCount = beyondBoundsItemCount;
        SpanSelector = spanSelector;
        Orientation = orientation;
        _contentPolicy.Orientation = orientation;
        _contentPolicy.MainSpacing = spacing;
        _contentPolicy.CrossSpacing = crossSpacing;
        _contentPolicy.SpanSelector = spanSelector;
        _hasMeasured = false;
        _cacheDirection = 1;
        _lastMeasureOffset = state.Offset;
        _hasSlice = false;
        _lastSliceStart = 0;
        InvalidateMeasure();
    }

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
        var (minAxis, maxAxis) = vertical
            ? (constraints.MinHeight, constraints.MaxHeight)
            : (constraints.MinWidth, constraints.MaxWidth);
        var crossMax = vertical ? constraints.MaxWidth : constraints.MaxHeight;

        var laneSizes = Cells.CalculateLaneSizes(crossMax, CrossSpacing);
        var laneCount = Math.Max(1, laneSizes.Length);
        _contentPolicy.LaneSizes = laneSizes;
        state.LastLaneCount = laneCount;
        state.LastSpanSelector = SpanSelector;
        state.LastSpacing = (float)Spacing;
        state.LastItemCount = count;

        var placements = PackAll(count, state);
        var estimate = TotalOf(placements);

        // 双模式（M77，同虚拟列表）：主轴有界为独立视口；主轴无界为内嵌——视口取上一趟
        // 排列存下的祖先可见切片，自身无可滚范围，报全量装箱总高供祖先量测。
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

        BringItemIntoViewConsumption.TryConsume(this, state);

        // 项锚定位（同网格）：无动画在途的测量按装箱模拟起点落位。
        var pendingAnchor = state.PendingScrollToItem;
        var applyAnchor = pendingAnchor is not null && !_embedded &&
            !state.Animatable.IsRunning && !state.ExternalAnimationActive;
        if (_embedded && pendingAnchor is not null)
        {
            // 内嵌模式定位委托祖先（排列阶段执行）：先停掉自身一切动画值，待决项锚保留到排列闭包消费
            // （取消路径须显式保留待决项，否则被 CancelWheelAnimation 清掉）。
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

        if (!_embedded && _hasMeasured && offset != _lastMeasureOffset)
            _cacheDirection = Math.Sign(offset - _lastMeasureOffset);

        var contentConstraints = vertical
            ? constraints with { MaxHeight = double.PositiveInfinity }
            : constraints with { MaxWidth = double.PositiveInfinity };

        Placeable? placeable = null;
        // 两模式统一口径：独立=自身偏移+视口，内嵌=切片起点+切片长度（不再有无界全量）。
        var desired = ComputeDesiredRange(count, offset, viewportAxis, state, placements, false);
        for (var pass = 0; pass < MaxWindowPasses; pass++)
        {
            Materializer.SyncWindow(this, desired.First, desired.Last);
            _materializedFirst = desired.First;
            _materializedLast = desired.Last;
            _contentPolicy.StartIndex = desired.First;
            _contentPolicy.InitialLaneEnds = StaggeredPacking.LaneEndsBefore(
                desired.First, laneCount, SpanSelector, i => SizeOf(state, i), (float)Spacing);
            placeable = scope.Measure(_content, contentConstraints);
            UpdateSizeCache(state, desired.First, desired.Last);

            placements = PackAll(count, state);
            var totalNow = TotalOf(placements);
            State.MaxValue = _embedded ? 0f : Math.Max(0f, (float)(totalNow - viewportAxis));
            _behavior.ClampOffset();
            offset = _embedded ? offset : State.Offset;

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

            var next = ComputeDesiredRange(count, offset, viewportAxis, state, placements, false);
            if (next == desired)
                break;

            desired = next;
            if (pass == MaxWindowPasses - 1)
            {
                Materializer.SyncWindow(this, desired.First, desired.Last);
                _materializedFirst = desired.First;
                _materializedLast = desired.Last;
                _contentPolicy.StartIndex = desired.First;
                _contentPolicy.InitialLaneEnds = StaggeredPacking.LaneEndsBefore(
                    desired.First, laneCount, SpanSelector, i => SizeOf(state, i), (float)Spacing);
                placeable = scope.Measure(_content, contentConstraints);
                UpdateSizeCache(state, desired.First, desired.Last);
                placements = PackAll(count, state);
            }
        }

        state.FirstVisibleIndex = desired.FirstVisible;

        // 集合语义：行数未知记 −1（竖直时列=泳道数，横向对称），项位置随装箱（行未知 −1，span 照实）。
        _semantics.CollectionInfo = vertical
            ? new CollectionInfo(-1, laneCount)
            : new CollectionInfo(laneCount, -1);
        for (var k = 0; k < _content.Children.Count; k++)
        {
            var index = desired.First + k;
            var placement = placements[index];
            _itemSemantics.Update(
                _content.Children[k],
                vertical
                    ? new CollectionItemInfo(-1, 1, placement.LaneStart, placement.Span)
                    : new CollectionItemInfo(placement.LaneStart, placement.Span, -1, 1));
        }

        var total = TotalOf(placements);
        State.MaxValue = _embedded ? 0f : Math.Max(0f, (float)(total - viewportAxis));
        _behavior.ClampOffset();

        _hasMeasured = true;
        _lastMeasureOffset = _embedded ? offset : State.Offset;
        if (applyAnchor)
            state.PendingScrollToItem = null;

        // 横轴填满有界约束（同 LazyList：空白区须在命中路径内）；
        // 内嵌模式主轴报全量装箱总高（物化窗口只是其中切片，祖先按全量定位切片）。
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
                "staggered-measure {ElapsedMs:0.00}ms off={Offset:0} emb={Embedded} slice={SliceStart:0}+{SliceLength:0} win=[{First},{Last}] vis=[{FirstVisible},{LastVisible}] lanes={Lanes} dir={Dir} kids={Kids} count={Count}",
                diagWatch.Elapsed.TotalMilliseconds, State.Offset, _embedded, _sliceStart, _sliceLength,
                _materializedFirst, _materializedLast, desired.FirstVisible, desired.LastVisible,
                laneCount, _cacheDirection, _content.Children.Count, count);
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            if (_embedded)
            {
                // 内嵌排列守卫（同虚拟列表）：登记祖先观察、重算切片、范围变了才失效重测。
                InheritedViewport.ObserveAncestors(this);

                if (state.PendingScrollToItem is { } pending &&
                    !state.Animatable.IsRunning && !state.ExternalAnimationActive)
                {
                    state.PendingScrollToItem = null;
                    var anchorIndex = count > 0 ? Math.Min(pending.Index, count - 1) : pending.Index;
                    var placement = anchorIndex >= 0 && anchorIndex < placements.Count
                        ? placements[anchorIndex]
                        : default;
                    var itemStart = placement.MainStart +
                        (pending.Alignment is null ? pending.ScrollOffsetPx : 0f);
                    var itemSize = placement.MainEnd - placement.MainStart;
                    var rect = vertical
                        ? new Rect(0, itemStart, Size.Width, itemSize)
                        : new Rect(itemStart, 0, itemSize, Size.Height);
                    var mainAlignment = pending.Alignment ?? ScrollAlignment.Start;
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
                    count, (float)Math.Clamp(freshStart, 0, Math.Max(0, total)), freshLength,
                    state, placements, false);
                if (fresh.First != _materializedFirst || fresh.Last != _materializedLast)
                {
                    Diag.Virtualization.LogWarn(
                        "slice divergence (staggered) fresh=[{FreshFirst},{FreshLast}] materialized=[{MatFirst},{MatLast}] slice={SliceStart:0}+{SliceLength:0} total={Total:0}",
                        fresh.First, fresh.Last, _materializedFirst, _materializedLast, freshStart, freshLength, total);
                    InvalidateMeasure();
                }

                // 策略位置已是文档坐标：内嵌偏移恒 0，原样摆放。
                _behavior.LastPlacedOffset = State.Offset;
                if (vertical)
                    s.Arrange(placeable, 0, 0, placeable.MeasuredSize);
                else
                    s.Arrange(placeable, 0, 0, placeable.MeasuredSize);
                return;
            }

            var arrangeViewportAxis = vertical ? s.ParentHeight : s.ParentWidth;
            if (!double.IsInfinity(arrangeViewportAxis) && arrangeViewportAxis > 0)
                _slotViewportAxis = arrangeViewportAxis;
            if (!double.IsInfinity(arrangeViewportAxis) && !arrangeViewportAxis.Equals(viewportAxis))
            {
                Diag.Virtualization.LogThrottled(DiagLevel.Warn, "staggered-viewport-mismatch", 1000,
                    "staggered viewport mismatch arrange={Arrange:0} measure={Measure:0} size={Measured:0}x{MeasuredH:0} maxAxis={MaxAxis:0}",
                    arrangeViewportAxis, viewportAxis, MeasuredSize.Width, MeasuredSize.Height, maxAxis);
                InvalidateMeasure();
            }

            // 策略位置已是文档坐标：整体按 −偏移摆放（同列表的窗口起点在文档 0 处）。
            var shift = State.Offset + _behavior.OverscrollDisplay;
            _behavior.LastPlacedOffset = State.Offset;
            if (vertical)
                s.Arrange(placeable, 0, -shift, placeable.MeasuredSize);
            else
                s.Arrange(placeable, -shift, 0, placeable.MeasuredSize);
        });
    }

    float SizeOf(LazyStaggeredGridState state, int index) =>
        state.SizeCache.TryGetValue(index, out var size) ? size : state.AverageItemSize;

    List<StaggeredPacking.Placement> PackAll(int count, LazyStaggeredGridState state) =>
        StaggeredPacking.PackInto(
            _placementsBuffer, count, state.LastLaneCount, SpanSelector, i => SizeOf(state, i), (float)Spacing);

    static float TotalOf(List<StaggeredPacking.Placement> placements) =>
        placements.Count == 0 ? 0f : placements.Max(p => p.MainEnd);

    /// <summary>按装箱位置算目标范围：可见项（起点 &lt; 视口尾且终点 &gt; 偏移）± 越界项数 ± 缓存 ahead（按项累计）。</summary>
    (int First, int Last, int FirstVisible, int LastVisible) ComputeDesiredRange(
        int count, float offset, double viewportAxis, LazyStaggeredGridState state,
        List<StaggeredPacking.Placement> placements, bool unbounded)
    {
        if (count == 0)
            return (0, -1, 0, -1);

        if (unbounded)
            return (0, count - 1, 0, count - 1);

        var firstVisible = count - 1;
        for (var i = 0; i < count; i++)
        {
            if (placements[i].MainEnd > offset)
            {
                firstVisible = i;
                break;
            }
        }

        var lastVisible = firstVisible;
        for (var i = firstVisible; i < count; i++)
        {
            if (placements[i].MainStart < offset + viewportAxis)
                lastVisible = i;
            else
                break;
        }

        var first = Math.Max(0, firstVisible - BeyondBoundsItemCount);
        var last = Math.Min(count - 1, lastVisible + BeyondBoundsItemCount);

        if (viewportAxis > 0)
        {
            var visibleSum = 0f;
            var visibleCount = 0;
            for (var i = firstVisible; i <= lastVisible; i++)
            {
                visibleSum += SizeOf(state, i) + (float)Spacing;
                visibleCount++;
            }

            var visibleAverage = visibleCount > 0 ? visibleSum / visibleCount : 0f;
            var aheadPx = visibleAverage > 0
                ? Math.Clamp(visibleAverage, (float)(viewportAxis * 0.10), (float)(viewportAxis * 0.50))
                : 0f;

            if (aheadPx > 0f && _cacheDirection > 0)
            {
                var cumulative = 0f;
                for (var i = lastVisible + 1; i < count && cumulative < aheadPx; i++)
                {
                    last = Math.Max(last, i);
                    cumulative += SizeOf(state, i) + (float)Spacing;
                }
            }
            else if (aheadPx > 0f)
            {
                var cumulative = 0f;
                for (var i = firstVisible - 1; i >= 0 && cumulative < aheadPx; i--)
                {
                    first = Math.Min(first, i);
                    cumulative += SizeOf(state, i) + (float)Spacing;
                }
            }
        }

        return (first, last, firstVisible, lastVisible);
    }

    void UpdateSizeCache(LazyStaggeredGridState state, int first, int last)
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
}
