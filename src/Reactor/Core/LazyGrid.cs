using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 虚拟网格状态（对应 Compose 的 <c>LazyGridState</c>）：与虚拟列表同构的状态——实测尺寸缓存、
/// 首个可见项——只是“项起点”的估算按行走（见 <see cref="EstimateItemStartPx"/> 重写：
/// 起点 = 目标项所在行起点，行高取行内最大项尺寸）。泳道数与 span 选择器由节点在测量时写入。
/// </summary>
public sealed class LazyGridState : LazyListState
{
    /// <summary>最近一次测量的泳道数（节点写入；未测过为 0，此时估算退化为列表口径）。</summary>
    internal int LastLaneCount { get; set; }

    /// <summary>最近一次测量的 span 选择器（节点配置写入，供行起点估算复现打包）。</summary>
    internal Func<int, int>? LastSpanSelector { get; set; }

    /// <summary>
    /// 按行估算：打包到目标项为止，目标所在行起点（其前各行行高+行间距之和）即为起点。
    /// 行高用行内项的实测尺寸（未测用均值）的最大值，与节点测量时的行高口径一致。
    /// </summary>
    internal override float EstimateItemStartPx(int index)
    {
        if (LastLaneCount <= 0 || index <= 0)
            return LastLaneCount <= 0 ? base.EstimateItemStartPx(index) : 0f;

        var average = AverageItemSize;
        var rowStart = 0f;
        var rowHeight = 0f;
        var laneCursor = 0;
        for (var i = 0; i <= index; i++)
        {
            var span = GridPacking.SpanOf(LastSpanSelector, i, LastLaneCount);
            if (laneCursor + span > LastLaneCount)
            {
                rowStart += rowHeight + LastSpacing;
                rowHeight = 0f;
                laneCursor = 0;
            }

            if (i == index)
                return rowStart;

            var size = SizeCache.TryGetValue(i, out var cached) ? cached : average;
            rowHeight = Math.Max(rowHeight, size);
            laneCursor += span;
        }

        return rowStart;
    }
}

/// <summary>
/// 网格泳道定义（对应 Compose 的 <c>GridCells</c>）：<see cref="Fixed"/> 定数量均分、
/// <see cref="Adaptive"/> 按最小尺寸尽量多分、<see cref="FixedSize"/> 定尺寸尽量多分（余量留空）。
/// 尺寸均为像素（本框架无密度层）。
/// </summary>
public abstract class GridCells
{
    /// <summary>固定泳道数（须大于 0），跨轴均分（对应 Compose GridCells.Fixed）。</summary>
    public static GridCells Fixed(int count) =>
        count > 0 ? new FixedCells(count) : throw new ArgumentOutOfRangeException(nameof(count));

    /// <summary>每条泳道至少 minSizePx、数量尽量多、余量均分（对应 Compose GridCells.Adaptive）。</summary>
    public static GridCells Adaptive(float minSizePx) =>
        minSizePx > 0 ? new AdaptiveCells(minSizePx) : throw new ArgumentOutOfRangeException(nameof(minSizePx));

    /// <summary>每条泳道恰 sizePx、数量尽量多、余量在尾侧留空（对应 Compose GridCells.FixedSize）。</summary>
    public static GridCells FixedSize(float sizePx) =>
        sizePx > 0 ? new FixedSizeCells(sizePx) : throw new ArgumentOutOfRangeException(nameof(sizePx));

    /// <summary>按可用跨轴尺寸与泳道间距算各道尺寸（长度即泳道数）。</summary>
    internal abstract float[] CalculateLaneSizes(double availableCross, double crossSpacing);

    private sealed class FixedCells(int count) : GridCells
    {
        public override bool Equals(object? obj) => obj is FixedCells other && other.Count == Count;

        public override int GetHashCode() => -Count;

        internal int Count { get; } = count;

        internal override float[] CalculateLaneSizes(double availableCross, double crossSpacing)
        {
            if (double.IsInfinity(availableCross))
                return Enumerable.Repeat(GridPacking.FallbackLaneSize, Count).ToArray();

            var slot = Math.Max(0d, (availableCross - crossSpacing * (Count - 1)) / Count);
            return Enumerable.Repeat((float)slot, Count).ToArray();
        }
    }

    private sealed class AdaptiveCells(float minSizePx) : GridCells
    {
        public override bool Equals(object? obj) => obj is AdaptiveCells other && other.MinSizePx == MinSizePx;

        public override int GetHashCode() => MinSizePx.GetHashCode();

        internal float MinSizePx { get; } = minSizePx;

        internal override float[] CalculateLaneSizes(double availableCross, double crossSpacing)
        {
            if (double.IsInfinity(availableCross))
                return [MinSizePx];

            var count = Math.Max(1, (int)((availableCross + crossSpacing) / (MinSizePx + crossSpacing)));
            var slot = Math.Max(0d, (availableCross - crossSpacing * (count - 1)) / count);
            return Enumerable.Repeat((float)slot, count).ToArray();
        }
    }

    private sealed class FixedSizeCells(float sizePx) : GridCells
    {
        public override bool Equals(object? obj) => obj is FixedSizeCells other && other.SizePx == SizePx;

        public override int GetHashCode() => SizePx.GetHashCode();

        internal float SizePx { get; } = sizePx;

        internal override float[] CalculateLaneSizes(double availableCross, double crossSpacing)
        {
            if (double.IsInfinity(availableCross) || SizePx >= availableCross)
                return [double.IsInfinity(availableCross) ? SizePx : (float)availableCross];

            var count = Math.Max(1, (int)((availableCross + crossSpacing) / (SizePx + crossSpacing)));
            return Enumerable.Repeat(SizePx, count).ToArray();
        }
    }
}

/// <summary>行打包共享逻辑（节点测量、布局策略、状态估算必须用同一套打包规则）：span 行优先装入泳道，装不下则换行。</summary>
internal static class GridPacking
{
    /// <summary>跨轴无界约束时的泳道退化尺寸（与列表默认项估算同值）。</summary>
    internal const float FallbackLaneSize = LazyListNode.DefaultItemEstimate;

    internal static int SpanOf(Func<int, int>? selector, int index, int laneCount)
    {
        var span = selector?.Invoke(index) ?? 1;
        return Math.Clamp(span, 1, Math.Max(1, laneCount));
    }

    /// <summary>把 [0, count) 按 span 打包成行（不含行高信息，调用方按需补）。</summary>
    internal static List<(int Start, int EndExclusive)> PackRows(
        int count, int laneCount, Func<int, int>? selector)
    {
        var rows = new List<(int Start, int EndExclusive)>();
        var start = 0;
        var used = 0;
        for (var i = 0; i < count; i++)
        {
            var span = SpanOf(selector, i, laneCount);
            if (used + span > laneCount)
            {
                rows.Add((start, i));
                start = i;
                used = 0;
            }

            used += span;
            if (used == laneCount)
            {
                rows.Add((start, i + 1));
                start = i + 1;
                used = 0;
            }
        }

        if (start < count)
            rows.Add((start, count));

        return rows;
    }

    /// <summary>index 之前已占用的泳道数（当前未满行已用道数）：窗口起点不在行首时的布局对齐用。</summary>
    internal static int LaneOffsetBefore(int index, int laneCount, Func<int, int>? selector)
    {
        var used = 0;
        for (var i = 0; i < index; i++)
        {
            var span = SpanOf(selector, i, laneCount);
            if (used + span > laneCount)
                used = 0;

            used += span;
            if (used == laneCount)
                used = 0;
        }

        return used;
    }
}

/// <summary>
/// 网格内容布局策略：物化项按行优先打包摆放（与 <see cref="GridPacking"/> 同一套规则）。
/// 须在每次测量前由所属节点写入 <see cref="LaneSizes"/> 与 <see cref="StartIndex"/>
/// （窗口首项的绝对索引——行边界由全量打包决定，窗口起点决定首行已占泳道）。
/// 项的跨轴尺寸被钳到其 span 占的泳道合计（主轴不限），与 Compose 的子项约束一致。
/// </summary>
internal sealed class GridLayoutPolicy : MeasurePolicy
{
    internal float[] LaneSizes { get; set; } = [];

    internal ScrollOrientation Orientation { get; set; } = ScrollOrientation.Vertical;

    internal double MainSpacing { get; set; }

    internal double CrossSpacing { get; set; }

    internal Func<int, int>? SpanSelector { get; set; }

    internal int StartIndex { get; set; }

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
        var placeables = new Placeable[measurables.Count];
        var positions = new (double X, double Y)[measurables.Count];
        var laneCursor = GridPacking.LaneOffsetBefore(StartIndex, laneCount, SpanSelector);
        var rowMainPos = 0d;
        var rowHeight = 0d;

        for (var k = 0; k < measurables.Count; k++)
        {
            var span = GridPacking.SpanOf(SpanSelector, StartIndex + k, laneCount);
            if (laneCursor + span > laneCount)
            {
                rowMainPos += rowHeight + MainSpacing;
                rowHeight = 0d;
                laneCursor = 0;
            }

            var crossSize = CrossSpacing * (span - 1);
            for (var lane = laneCursor; lane < laneCursor + span; lane++)
                crossSize += LaneSizes[lane];

            var childConstraints = vertical
                ? new Constraints(crossSize, crossSize, 0, constraints.MaxHeight)
                : new Constraints(0, constraints.MaxWidth, crossSize, crossSize);
            var placeable = scope.Measure(measurables[k], childConstraints);
            placeables[k] = placeable;

            positions[k] = vertical
                ? (laneStarts[laneCursor], rowMainPos)
                : (rowMainPos, laneStarts[laneCursor]);
            rowHeight = Math.Max(rowHeight, vertical ? placeable.Height : placeable.Width);
            laneCursor += span;
        }

        var totalMain = measurables.Count == 0 ? 0d : rowMainPos + rowHeight;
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
/// 窗口项物化接缝（同 <see cref="ILazyListMaterializer"/> 的网格版，对应 Compose 的 LazyGrid ItemProvider）：
/// 节点测量时只把物化范围内的项同步到内容节点，范围外不建节点。
/// </summary>
internal interface ILazyGridMaterializer
{
    /// <summary>当前项数（每次测量读取；变化时节点清尺寸缓存）。</summary>
    int Count { get; }

    /// <summary>把范围项同步到 owner 的内容节点（顺序与索引一致）。</summary>
    void SyncWindow(LazyGridNode owner, int firstIndex, int lastIndex);
}

/// <summary>
/// 虚拟化网格节点（对应 Compose 的 <c>LazyVerticalGrid</c>/<c>LazyHorizontalGrid</c>）：
/// 与虚拟列表共用状态（<see cref="LazyGridState"/>）、滚动行为与物化接缝，差别只在测量口径——
/// 项按 span 行优先打包成行（行主轴尺寸 = 行内最大项尺寸），以行锚（首行项 + 行内偏移像素）填充可见行，
/// 再加越界项（BeyondBoundsItemCount，项数）与缓存窗口 ahead（可见行平均项主轴尺寸钳制在视口主轴 10%~50%，
/// 方向同虚拟列表）。测量以多趟同步/实测/重算收敛模拟 Compose 的逐项测量（适配理由同虚拟列表类文档）。
/// 无界主轴时物化全部项；跨轴无界时泳道退化（FixedSize 用其尺寸、Adaptive 一条、Fixed 默认估算宽）。
/// </summary>
internal sealed class LazyGridNode : Node, IScrollViewport
{
    /// <summary>窗口重算的最大轮数（同虚拟列表）。</summary>
    private const int MaxWindowPasses = 3;

    private readonly ScrollBehavior _behavior;
    private readonly GridLayoutPolicy _contentPolicy;
    private readonly Node _content;
    private readonly Semantics _semantics = new();
    private readonly CollectionItemSemanticsTracker _itemSemantics = new();
    private int _lastCount = -1;

    /// <summary>行边界缓存（[Start,EndExclusive) 序列）：只依赖项数/泳道数/span 选择器实例，
    /// 三者不变时复用，免每趟量测全量 PackRows 的 O(count) 选择器调用与分配
    /// （10 万项时全量打包主导量测成本）。选择器实例变化即重建。</summary>
    private List<(int Start, int EndExclusive)>? _cachedBoundaries;
    private int _cachedBoundaryCount = -1;
    private int _cachedBoundaryLanes;
    private Func<int, int>? _cachedBoundarySelector;

    private int _materializedFirst;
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

    public LazyGridNode(
        LazyGridState state,
        ILazyGridMaterializer materializer,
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
        _contentPolicy = new GridLayoutPolicy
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

    /// <summary>滚动状态（长期持有；与列表共用同一内存布局，估算按行走）。</summary>
    public LazyGridState State { get; private set; }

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

    internal ILazyGridMaterializer Materializer { get; set; }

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
        LazyGridState state,
        GridCells cells,
        ScrollOrientation orientation,
        double spacing,
        double crossSpacing,
        int beyondBoundsItemCount,
        ILazyGridMaterializer materializer,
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
        var (minCross, maxCross) = vertical
            ? (constraints.MinWidth, constraints.MaxWidth)
            : (constraints.MinHeight, constraints.MaxHeight);

        // 泳道尺寸由跨轴可用尺寸定（与 Compose calculateCrossAxisCellSizes 同源）。
        var laneSizes = Cells.CalculateLaneSizes(maxCross, CrossSpacing);
        var laneCount = Math.Max(1, laneSizes.Length);
        _contentPolicy.LaneSizes = laneSizes;
        state.LastLaneCount = laneCount;
        state.LastSpanSelector = SpanSelector;
        state.LastSpacing = (float)Spacing;
        state.LastItemCount = count;

        var rows = PackRowHeights(count, laneCount, state);
        var estimate = TotalOf(rows);

        // 双模式（M77，同虚拟列表）：主轴有界为独立视口；主轴无界为内嵌——视口取上一趟
        // 排列存下的祖先可见切片，自身无可滚范围，报全量行高供祖先量测。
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

        // 项锚定位解析（同虚拟列表）：无动画在途的测量按行起点估算落位并精炼。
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
        var desired = ComputeDesiredRange(count, offset, viewportAxis, state, rows, laneCount, false);
        for (var pass = 0; pass < MaxWindowPasses; pass++)
        {
            Materializer.SyncWindow(this, desired.First, desired.Last);
            _materializedFirst = desired.First;
            _materializedLast = desired.Last;
            _contentPolicy.StartIndex = desired.First;
            placeable = scope.Measure(_content, contentConstraints);
            UpdateSizeCache(state, desired.First, desired.Last);

            rows = PackRowHeights(count, laneCount, state);
            var totalNow = TotalOf(rows);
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

            var next = ComputeDesiredRange(count, offset, viewportAxis, state, rows, laneCount, false);
            if (next == desired)
                break;

            desired = next;
            if (pass == MaxWindowPasses - 1)
            {
                Materializer.SyncWindow(this, desired.First, desired.Last);
                _materializedFirst = desired.First;
                _materializedLast = desired.Last;
                _contentPolicy.StartIndex = desired.First;
                placeable = scope.Measure(_content, contentConstraints);
                UpdateSizeCache(state, desired.First, desired.Last);
                rows = PackRowHeights(count, laneCount, state);
            }
        }

        state.FirstVisibleIndex = desired.FirstVisible;

        // 集合语义自动赋予：容器总行/列数 + 物化项行列位置（含 span，用户自设值不覆盖）。
        _semantics.CollectionInfo = vertical
            ? new CollectionInfo(rows.Count, laneCount)
            : new CollectionInfo(laneCount, rows.Count);
        // 只遍历窗口所在行（此前全行全项扫描，深列表时每趟量测 O(count) 次 SpanOf 调用）。
        if (rows.Count > 0 && desired.First <= desired.Last)
        {
            // 窗口首项所在行（二分查找 rows 按 Start 升序）。
            var lo = 0;
            var hi = rows.Count - 1;
            var firstRow = -1;
            while (lo <= hi)
            {
                var mid = lo + ((hi - lo) / 2);
                if (rows[mid].Start <= desired.First)
                {
                    firstRow = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            if (firstRow >= 0 && desired.First < rows[firstRow].EndExclusive)
            {
                var laneCursor = 0;
                for (var i = rows[firstRow].Start; i < desired.First; i++)
                    laneCursor += GridPacking.SpanOf(SpanSelector, i, laneCount);

                for (var r = firstRow; r < rows.Count && rows[r].Start <= desired.Last; r++)
                {
                    if (r > firstRow)
                        laneCursor = 0;

                    for (var i = Math.Max(rows[r].Start, desired.First); i < rows[r].EndExclusive && i <= desired.Last; i++)
                    {
                        var span = GridPacking.SpanOf(SpanSelector, i, laneCount);
                        var childIndex = i - desired.First;
                        if (childIndex >= 0 && childIndex < _content.Children.Count)
                        {
                            _itemSemantics.Update(
                                _content.Children[childIndex],
                                vertical
                                    ? new CollectionItemInfo(r, 1, laneCursor, span)
                                    : new CollectionItemInfo(laneCursor, span, r, 1));
                        }

                        laneCursor += span;
                    }
                }
            }
        }

        // 已物化首项所在行起点：摆放平移按 (偏移 − 行起点)，同虚拟列表的窗口起点口径。
        var windowStart = RowStartOfFirst(rows, _materializedFirst);

        var total = TotalOf(rows);
        State.MaxValue = _embedded ? 0f : Math.Max(0f, (float)(total - viewportAxis));
        _behavior.ClampOffset();

        _hasMeasured = true;
        _lastMeasureOffset = _embedded ? offset : State.Offset;
        if (applyAnchor)
            state.PendingScrollToItem = null;

        // 横轴填满有界约束（同 LazyList：空白区须在命中路径内）；
        // 内嵌模式主轴报全量行高（物化窗口只是其中切片，祖先按全量定位切片）。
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
                "grid-measure {ElapsedMs:0.00}ms off={Offset:0} emb={Embedded} slice={SliceStart:0}+{SliceLength:0} win=[{First},{Last}] vis=[{FirstVisible},{LastVisible}] lanes={Lanes} dir={Dir} kids={Kids} count={Count}",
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
                    var itemStart = 0f;
                    var itemSize = state.AverageItemSize;
                    foreach (var row in rows)
                    {
                        if (anchorIndex >= row.Start && anchorIndex < row.EndExclusive)
                        {
                            itemStart = row.StartPx;
                            itemSize = row.Height;
                            break;
                        }
                    }

                    itemStart += pending.Alignment is null ? pending.ScrollOffsetPx : 0f;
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
                    state, rows, laneCount, false);
                if (fresh.First != _materializedFirst || fresh.Last != _materializedLast)
                {
                    Diag.Virtualization.LogWarn(
                        "slice divergence (grid) fresh=[{FreshFirst},{FreshLast}] materialized=[{MatFirst},{MatLast}] slice={SliceStart:0}+{SliceLength:0} total={Total:0}",
                        fresh.First, fresh.Last, _materializedFirst, _materializedLast, freshStart, freshLength, total);
                    InvalidateMeasure();
                }

                _behavior.LastPlacedOffset = State.Offset;
                if (vertical)
                    s.Arrange(placeable, 0, windowStart, placeable.MeasuredSize);
                else
                    s.Arrange(placeable, windowStart, 0, placeable.MeasuredSize);
                return;
            }

            var arrangeViewportAxis = vertical ? s.ParentHeight : s.ParentWidth;
            if (!double.IsInfinity(arrangeViewportAxis) && arrangeViewportAxis > 0)
                _slotViewportAxis = arrangeViewportAxis;
            if (!double.IsInfinity(arrangeViewportAxis) && !arrangeViewportAxis.Equals(viewportAxis))
            {
                Diag.Virtualization.LogThrottled(DiagLevel.Warn, "grid-viewport-mismatch", 1000,
                    "grid viewport mismatch arrange={Arrange:0} measure={Measure:0} size={Measured:0}x{MeasuredH:0} maxAxis={MaxAxis:0}",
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

    /// <summary>一行（行高为当前尺寸知识下的估算/实测行高，StartPx 为行起点）。</summary>
    private readonly record struct GridRowInfo(int Start, int EndExclusive, float Height, float StartPx);

    /// <summary>行边界（PackRows 结果）：项数/泳道数/span 选择器实例不变时复用缓存，
    /// 免每趟量测全量打包的 O(count) 选择器调用与行表分配。</summary>
    List<(int Start, int EndExclusive)> GetBoundaries(int count, int laneCount)
    {
        if (_cachedBoundaries is not null &&
            _cachedBoundaryCount == count &&
            _cachedBoundaryLanes == laneCount &&
            ReferenceEquals(_cachedBoundarySelector, SpanSelector))
        {
            return _cachedBoundaries;
        }

        var packed = GridPacking.PackRows(count, laneCount, SpanSelector);
        _cachedBoundaries = packed;
        _cachedBoundaryCount = count;
        _cachedBoundaryLanes = laneCount;
        _cachedBoundarySelector = SpanSelector;
        return packed;
    }

    /// <summary>按当前尺寸缓存（未测用均值）打包全量行并算行高/行起点。
    /// 行高只扫已缓存项分组求行内最大（再与均值取max当行内有未测项），
    /// 不再逐项全表查缓存——深列表时每趟量测由 O(count) 降为 O(cached + rows)。</summary>
    List<GridRowInfo> PackRowHeights(int count, int laneCount, LazyGridState state)
    {
        var average = state.AverageItemSize;
        var packed = GetBoundaries(count, laneCount);

        // 已缓存项按行分组（数组按行号索引）：行内最大已测尺寸 + 已测项数
        //（行长 − 已测数 > 0 即行内有未测项）。
        var rowMax = new float[packed.Count];
        var rowCachedCount = new int[packed.Count];
        foreach (var (index, size) in state.SizeCache)
        {
            if (index < 0 || index >= count)
                continue;

            var row = RowOfIndex(packed, index);
            if (row < 0)
                continue;

            if (size > rowMax[row])
                rowMax[row] = size;
            rowCachedCount[row]++;
        }

        var rows = new List<GridRowInfo>(packed.Count);
        var pos = 0f;
        for (var r = 0; r < packed.Count; r++)
        {
            var (start, end) = packed[r];
            var height = rowMax[r];
            if (rowCachedCount[r] < end - start)
                height = Math.Max(height, average);

            rows.Add(new GridRowInfo(start, end, height, pos));
            pos += height + (float)Spacing;
        }

        return rows;
    }

    /// <summary>索引所在行在边界表中的下标（二分查找，边界按 Start 升序）。</summary>
    static int RowOfIndex(List<(int Start, int EndExclusive)> packed, int index)
    {
        var lo = 0;
        var hi = packed.Count - 1;
        var result = -1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (packed[mid].Start <= index)
            {
                result = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return result >= 0 && index < packed[result].EndExclusive ? result : -1;
    }

    static float TotalOf(List<GridRowInfo> rows) =>
        rows.Count == 0 ? 0f : rows[^1].StartPx + rows[^1].Height;

    float RowStartOfFirst(List<GridRowInfo> rows, int firstIndex)
    {
        var lo = 0;
        var hi = rows.Count - 1;
        var found = -1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (rows[mid].Start <= firstIndex)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (found >= 0 && firstIndex >= rows[found].Start && firstIndex < rows[found].EndExclusive)
            return rows[found].StartPx;

        return rows.Count > 0 ? rows[^1].StartPx + rows[^1].Height : 0f;
    }

    /// <summary>
    /// 按行锚算目标范围：锚行（偏移落入的行）起填可见行，±越界项数（项数扩边）±缓存窗口 ahead（整行纳入）。
    /// </summary>
    (int First, int Last, int FirstVisible, int LastVisible) ComputeDesiredRange(
        int count, float offset, double viewportAxis, LazyGridState state,
        List<GridRowInfo> rows, int laneCount, bool unbounded)
    {
        if (count == 0)
            return (0, -1, 0, -1);

        if (unbounded)
            return (0, count - 1, 0, count - 1);

        // 锚行：首个行尾越过偏移的行（行内偏移即 Compose 的 firstVisibleItemScrollOffset）。
        // 行尾随行号单调（间距非负时二分；负间距退化线性保持旧语义）。
        var anchorRow = rows.Count - 1;
        if (Spacing >= 0)
        {
            var lo = 0;
            var hi = rows.Count - 1;
            while (lo <= hi)
            {
                var mid = lo + ((hi - lo) / 2);
                if (rows[mid].StartPx + rows[mid].Height > offset)
                {
                    anchorRow = mid;
                    hi = mid - 1;
                }
                else
                {
                    lo = mid + 1;
                }
            }
        }
        else
        {
            for (var r = 0; r < rows.Count; r++)
            {
                if (rows[r].StartPx + rows[r].Height > offset)
                {
                    anchorRow = r;
                    break;
                }
            }
        }

        var firstVisible = rows[anchorRow].Start;
        var lastVisible = rows[anchorRow].EndExclusive - 1;
        var cursor = -(offset - rows[anchorRow].StartPx);
        var lastVisibleRow = anchorRow;
        for (var r = anchorRow; r < rows.Count; r++)
        {
            if (r > anchorRow && cursor >= viewportAxis)
                break;

            lastVisibleRow = r;
            lastVisible = rows[r].EndExclusive - 1;
            cursor += rows[r].Height + (float)Spacing;
        }

        var first = Math.Max(0, firstVisible - BeyondBoundsItemCount);
        var last = Math.Min(count - 1, lastVisible + BeyondBoundsItemCount);

        // 缓存窗口 ahead（像素口径与列表一致；纳入以整行为单位）。
        if (viewportAxis > 0)
        {
            var average = state.AverageItemSize;
            var visibleSum = 0f;
            var visibleCount = 0;
            for (var i = firstVisible; i <= lastVisible; i++)
            {
                visibleSum += (state.SizeCache.TryGetValue(i, out var cached) ? cached : average) + (float)Spacing;
                visibleCount++;
            }

            var visibleAverage = visibleCount > 0 ? visibleSum / visibleCount : 0f;
            var aheadPx = visibleAverage > 0
                ? Math.Clamp(visibleAverage, (float)(viewportAxis * 0.10), (float)(viewportAxis * 0.50))
                : 0f;

            if (aheadPx > 0f && _cacheDirection > 0)
            {
                var cumulative = 0f;
                for (var r = lastVisibleRow + 1; r < rows.Count && cumulative < aheadPx; r++)
                {
                    last = Math.Max(last, rows[r].EndExclusive - 1);
                    cumulative += rows[r].Height + (float)Spacing;
                }
            }
            else if (aheadPx > 0f)
            {
                var cumulative = 0f;
                for (var r = anchorRow - 1; r >= 0 && cumulative < aheadPx; r--)
                {
                    first = Math.Min(first, rows[r].Start);
                    cumulative += rows[r].Height + (float)Spacing;
                }
            }
        }

        return (first, last, firstVisible, lastVisible);
    }

    void UpdateSizeCache(LazyGridState state, int first, int last)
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
