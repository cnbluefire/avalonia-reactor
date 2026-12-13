using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 分页状态（对应 Compose 的 <c>PagerState</c>）：偏移仍是像素值（与列表共用滚动行为），
/// 页语义由偏移与页步长现算——当前页为最近吸附边界页，页偏移比例在 [−0.5, 0.5]。
/// 须由组件长期持有（经钩子保存）。
/// </summary>
public sealed class PagerState : LazyListState
{
    /// <summary>Compose 动画定位的远距瞬移页数阈值（MaxPagesForAnimateScroll）。</summary>
    private const int TeleportPageThreshold = 3;

    /// <summary>位置阈值（像素，对应 Compose DefaultPositionThreshold 56dp 在 1:1 密度下）。</summary>
    private const float DefaultPositionThresholdPx = 56f;

    private int _settledPage;
    private int _programmaticTargetPage = -1;

    /// <summary>
    /// 分页状态。[initialPage] 在首次测量时落位（经项锚请求，与 ScrollToPage 首测前调用同路）；
    /// 页数由所属节点在每次测量时写入。
    /// </summary>
    public PagerState(int initialPage = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialPage);
        if (initialPage > 0)
            PendingScrollToItem = (initialPage, 0f, null);
    }

    /// <summary>最近一次测量的页步长（页尺寸+页距，像素；节点写入，未测为 0）。</summary>
    internal float LastPageStep { get; set; }

    /// <summary>最近一次测量的页尺寸（像素；节点写入）。</summary>
    internal float LastPageSize { get; set; }

    /// <summary>最近一次测量的页数（节点写入；未测为 −1）。</summary>
    internal int LastPageCount { get; set; } = -1;

    /// <summary>最近滚动方向是否向前（偏移增大；节点在测量间增量时更新，供 TargetPage 判定）。</summary>
    internal bool LastScrolledForward { get; set; } = true;

    /// <summary>首个可见页（偏移所在页；未测尺寸时为 0）。</summary>
    internal int FirstVisiblePage => LastPageStep > 0 && LastPageCount > 0
        ? Math.Clamp((int)MathF.Floor(Offset / LastPageStep), 0, LastPageCount - 1)
        : 0;

    /// <summary>距吸附位置最近的页（滚动中实时变化，对应 Compose currentPage）。</summary>
    public int CurrentPage => LastPageStep > 0 && LastPageCount > 0
        ? Math.Clamp((int)MathF.Floor(Offset / LastPageStep + 0.5f), 0, LastPageCount - 1)
        : 0;

    /// <summary>当前页偏离吸附位置的比例（[−0.5, 0.5]，正为尚未滚满本页）。</summary>
    public float CurrentPageOffsetFraction => LastPageStep > 0
        ? Math.Clamp((Offset - CurrentPage * LastPageStep) / LastPageStep, -0.5f, 0.5f)
        : 0f;

    /// <summary>停止滚动后settled的页：滚动中保持上一个静止页，停稳后等于当前页（对应 Compose settledPage）。</summary>
    public int SettledPage => IsScrollInProgress ? _settledPage : CurrentPage;

    /// <summary>
    /// 预计停靠的页：静止时为当前页；动画定位中为程序化目标；手势滚动中按位置阈值
    /// （偏离超过 DefaultPositionThreshold 与半页的较小者）判向下一页/当前页（对应 Compose targetPage）。
    /// </summary>
    public int TargetPage
    {
        get
        {
            if (LastPageCount <= 0)
                return 0;

            if (!IsScrollInProgress)
                return CurrentPage;

            if (_programmaticTargetPage >= 0)
                return Math.Clamp(_programmaticTargetPage, 0, LastPageCount - 1);

            if (Math.Abs(CurrentPageOffsetFraction) >= Math.Abs(PositionThresholdFraction))
            {
                var candidate = LastScrolledForward ? FirstVisiblePage + 1 : FirstVisiblePage;
                return Math.Clamp(candidate, 0, LastPageCount - 1);
            }

            return CurrentPage;
        }
    }

    /// <summary>位置阈值比例（Compose：min(56px, 页尺寸/2) / 页尺寸）。</summary>
    internal float PositionThresholdFraction => LastPageSize > 0
        ? Math.Min(DefaultPositionThresholdPx, LastPageSize / 2f) / LastPageSize
        : 0f;

    /// <summary>节点在测量结束、滚动已停时刷新 settled 页（滚动中不更新）。</summary>
    internal void UpdateSettledPage()
    {
        if (!IsScrollInProgress)
            _settledPage = CurrentPage;
    }

    /// <summary>页起点估算：页号 × 步长（吸附边界；ScrollToItem 的像素落位据此）。</summary>
    internal override float EstimateItemStartPx(int index) =>
        LastPageStep > 0 ? index * LastPageStep : base.EstimateItemStartPx(index);

    /// <summary>
    /// 立即跳到指定页（对应 Compose <c>scrollToPage</c>）：pageOffsetFraction ∈ [−0.5, 0.5]，
    /// 为正时目标页再偏离吸附位置该比例（沿滚动方向）。页号越界钳制。
    /// 已测过时立即像素落位，未测时只记项锚由首测落位；会取消一切在途动画。
    /// </summary>
    public void ScrollToPage(int page, float pageOffsetFraction = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        if (pageOffsetFraction is < -0.5f or > 0.5f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageOffsetFraction), pageOffsetFraction,
                "pageOffsetFraction must be within -0.5..0.5.");
        }

        CancelScrollAnimationsHook?.Invoke();

        var count = LastPageCount;
        var clamped = count > 0 ? Math.Min(page, count - 1) : page;
        var offsetPx = pageOffsetFraction * LastPageStep;
        PendingScrollToItem = (clamped, offsetPx, null);

        if (LastPageStep > 0 && count > 0)
        {
            Animatable.SnapTo(Math.Clamp(clamped * LastPageStep + offsetPx, 0f, MaxValue));
        }
    }

    /// <summary>
    /// 平滑滚动到指定页（对应 Compose <c>animateScrollToPage</c>，默认弹簧规格）：
    /// 相距超过 3 页时先瞬移到目标邻近页再动画接近（Compose 的 teleport）；终点对齐吸附边界。
    /// 无帧时钟时退化为直接落位；新用户输入/定位会取消（抛 OperationCanceledException）。
    /// </summary>
    public async Task AnimateScrollToPage(
        int page,
        float pageOffsetFraction = 0f,
        AnimationSpec<float>? spec = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        if (pageOffsetFraction is < -0.5f or > 0.5f)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageOffsetFraction), pageOffsetFraction,
                "pageOffsetFraction must be within -0.5..0.5.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var count = LastPageCount;
        if (count <= 0 || LastPageStep <= 0)
        {
            ScrollToPage(page, pageOffsetFraction);
            return;
        }

        var clamped = Math.Min(page, count - 1);
        if (clamped == CurrentPage && CurrentPageOffsetFraction == pageOffsetFraction)
            return;

        CancelScrollAnimationsHook?.Invoke();
        _programmaticTargetPage = clamped;
        try
        {
            var target = Math.Clamp(
                clamped * LastPageStep + pageOffsetFraction * LastPageStep, 0f, MaxValue);

            var pageDiff = clamped - CurrentPage;
            if (Math.Abs(pageDiff) > TeleportPageThreshold)
            {
                var teleportPage = clamped - Math.Sign(pageDiff) * TeleportPageThreshold;
                Animatable.SnapTo(Math.Clamp(teleportPage * LastPageStep, 0f, MaxValue));
            }

            if (Animatable.BoundClock is null)
            {
                Animatable.SnapTo(target);
                return;
            }

            await Animatable.AnimateTo(
                target, spec ?? new SpringSpec<float>(), cancellationToken: cancellationToken);

            var exact = Math.Clamp(
                clamped * LastPageStep + pageOffsetFraction * LastPageStep, 0f, MaxValue);
            if (exact != Offset)
                Animatable.SnapTo(exact);
        }
        finally
        {
            _programmaticTargetPage = -1;
        }
    }
}

/// <summary>
/// 页尺寸策略（对应 Compose 的 <c>PageSize</c>）：<see cref="Fill"/> 页填满视口主轴；
/// <see cref="Fixed"/> 页恰为给定像素（视口可能露出下一页一部分）。
/// </summary>
public abstract class PageSize
{
    /// <summary>页尺寸等于视口主轴尺寸（Compose 默认）。</summary>
    public static PageSize Fill { get; } = new FillPageSize();

    /// <summary>页尺寸固定为 sizePx 像素（须大于 0）。</summary>
    public static PageSize Fixed(float sizePx) =>
        sizePx > 0 ? new FixedPageSize(sizePx) : throw new ArgumentOutOfRangeException(nameof(sizePx));

    /// <summary>按视口主轴尺寸（可能无界）解析页尺寸；无界时 Fill 返回 0（由节点退化处理）。</summary>
    internal abstract float ResolveMainSize(double viewportMain);

    private sealed class FillPageSize : PageSize
    {
        internal override float ResolveMainSize(double viewportMain) =>
            double.IsInfinity(viewportMain) ? 0f : (float)viewportMain;
    }

    private sealed class FixedPageSize(float sizePx) : PageSize
    {
        internal override float ResolveMainSize(double viewportMain) => sizePx;
    }
}

/// <summary>
/// 吸附距离限制（对应 Compose 的 <c>PagerSnapDistance</c>）：限制一次飞行最多跨的页数，
/// 在衰减预测目标页与当前页之间钳制。默认 <see cref="AtMost"/>(1)：一次手势至多翻一页。
/// </summary>
public interface IPagerSnapDistance
{
    /// <summary>按起始页与建议目标页算最终目标页（须在 [0, 页数) 内，越界由调用方钳制）。</summary>
    int CalculateTargetPage(int startPage, int suggestedTargetPage, float velocity, float pageSize, float pageSpacing);

    /// <summary>一次至多跨 pages 页（pages ≥ 0；对应 Compose PagerSnapDistance.atMost）。</summary>
    static IPagerSnapDistance AtMost(int pages)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pages);
        return new MaxPagesSnapDistance(pages);
    }

    private sealed class MaxPagesSnapDistance(int pages) : IPagerSnapDistance
    {
        public int CalculateTargetPage(
            int startPage, int suggestedTargetPage, float velocity, float pageSize, float pageSpacing)
        {
            var minRange = Math.Max(0, startPage - pages);
            var maxRange = startPage + pages;
            return Math.Clamp(suggestedTargetPage, minRange, maxRange);
        }
    }
}

/// <summary>
/// 分页吸附滚动行为（对应 Compose 的 SnapFlingBehavior + PagerSnapLayoutInfoProvider 适配）：
/// 拖动松手时按衰减投影预测目标页（我们的指数衰减 τ=0.25 与既有飞行一致），经 SnapDistance 修正，
/// 再以速度阈值（400px/s，对应 Compose MinFlingVelocityDp 1:1）与位置阈值判定最终页，
/// 最后以弹簧动画（stiffness 400，对应 Compose spring(StiffnessMediumLow)）吸附到位——
/// Compose 的 approach+snap 两段在可观察落点上等价为这一段。整数格滚轮直接步进一页；
/// 分数增量直落后停滚 120ms 自动吸附最近页。
/// </summary>
internal sealed class PagerScrollBehavior : ScrollBehavior
{
    /// <summary>高/低速度分界（px/s，对应 Compose MinFlingVelocityDp=400dp 的 1:1 像素口径）。</summary>
    private const float MinFlingVelocityPxPerSec = 400f;

    /// <summary>既有衰减飞行的 τ（目标页预测与既有飞行模型一致）。</summary>
    private const float DecayTauSeconds = 0.25f;

    /// <summary>分数滚轮停滚多久后自动吸附（毫秒，与越界停滚收回同一节奏）。</summary>
    private const long IdleSnapNanos = 120_000_000L;

    private static readonly SpringSpec<float> SnapSpec = new(dampingRatio: 1f, stiffness: 400f);

    private CancellationTokenSource? _snapStop;
    private CancellationTokenSource? _snapIdleStop;
    private int _snapGeneration;

    public PagerScrollBehavior(
        ScrollState state,
        ScrollOrientation orientation,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null)
        : base(state, orientation, clock, overscrollEffect)
    {
        Connection = nestedScrollConnection;
    }

    /// <summary>最近测量的页步长（像素，节点写入）。</summary>
    internal float PageStepPx { get; set; }

    /// <summary>最近测量的页尺寸（像素，节点写入）。</summary>
    internal float PageSizePx { get; set; }

    /// <summary>最近测量的页间距（像素，节点写入）。</summary>
    internal float PageSpacingPx { get; set; }

    /// <summary>最近测量的页数（节点写入）。</summary>
    internal int PageCount { get; set; }

    /// <summary>低速释放时的位置阈值比例（0..1，默认 0.5：越过半页才翻页）。</summary>
    internal float SnapPositionalThreshold { get; set; } = 0.5f;

    /// <summary>吸附距离限制（默认至多一页，Compose 默认同）。</summary>
    internal IPagerSnapDistance SnapDistance { get; set; } = IPagerSnapDistance.AtMost(1);

    /// <summary>当前首个可见页（偏移所在页）。</summary>
    internal int FirstVisiblePage => PageStepPx > 0 && PageCount > 0
        ? Math.Clamp((int)MathF.Floor(State.Offset / PageStepPx), 0, PageCount - 1)
        : 0;

    internal override void CancelFling()
    {
        _snapStop?.Cancel();
        _snapStop?.Dispose();
        _snapStop = null;
        _snapIdleStop?.Cancel();
        _snapIdleStop?.Dispose();
        _snapIdleStop = null;
        base.CancelFling();
    }

    internal override void BeginFlingCore(float offsetVelocityPxPerSec, Func<float, float>? leftoverTransform)
    {
        if (OverscrollEffect.CurrentOverscroll != 0f || PageStepPx <= 0 || PageCount <= 0)
        {
            base.BeginFlingCore(offsetVelocityPxPerSec, leftoverTransform);
            return;
        }

        var targetPage = CalculateSnapTargetPage(offsetVelocityPxPerSec);
        var targetPx = Math.Clamp(targetPage * PageStepPx, 0f, State.MaxValue);

        // 后置飞行剩余量：仅当目标贴在边界且衰减行程会越过它时剩余才成立（与既有衰减口径同式）。
        var leftover = 0f;
        var decayDistance = offsetVelocityPxPerSec * DecayTauSeconds;
        var distanceToTarget = targetPx - State.Offset;
        var atBound = targetPx <= 0f || targetPx >= State.MaxValue;
        if (atBound && Math.Sign(distanceToTarget) == Math.Sign(offsetVelocityPxPerSec) &&
            Math.Abs(decayDistance) > Math.Abs(distanceToTarget) && decayDistance != 0f)
        {
            leftover = offsetVelocityPxPerSec *
                (1f - Math.Abs(distanceToTarget) / Math.Abs(decayDistance));
        }

        var chainLeftover = leftoverTransform?.Invoke(leftover) ?? leftover;
        StartSnapAnimation(targetPx, offsetVelocityPxPerSec, chainLeftover);
    }

    /// <summary>
    /// 吸附目标页计算（对齐 PagerSnapLayoutInfoProvider）：衰减行程折算页数得建议页，
    /// SnapDistance 钳制；低速（&lt;400px/s）再以位置阈值在起始页与邻页间判定，
    /// 高速时建议页即停靠页（建议未离开起始页时至少翻一页，与 Next/PreviousItem 语义一致）。
    /// </summary>
    internal int CalculateSnapTargetPage(float velocity)
    {
        var startPage = velocity < 0
            ? Math.Min(FirstVisiblePage + 1, PageCount - 1)
            : FirstVisiblePage;

        var decayPages = (int)(velocity * DecayTauSeconds / PageStepPx);
        var suggested = Math.Clamp(startPage + decayPages, 0, PageCount - 1);
        var corrected = Math.Clamp(
            SnapDistance.CalculateTargetPage(startPage, suggested, velocity, PageSizePx, PageSpacingPx),
            0, PageCount - 1);

        if (Math.Abs(velocity) < MinFlingVelocityPxPerSec)
        {
            var rel = (State.Offset - startPage * PageStepPx) / PageStepPx;
            var target = velocity >= 0
                ? (rel > SnapPositionalThreshold ? startPage + 1 : startPage)
                : (rel < -SnapPositionalThreshold ? startPage - 1 : startPage);
            return Math.Clamp(target, 0, PageCount - 1);
        }

        return corrected != startPage
            ? corrected
            : Math.Clamp(startPage + Math.Sign(velocity), 0, PageCount - 1);
    }

    /// <summary>
    /// 键盘滚动改为整页步进：PageUp/PageDown 翻一页，Home/End 到首末页（以吸附边界像素为落点，经连接派发）。
    /// </summary>
    internal override float KeyboardScrollBy(float delta)
    {
        if (PageStepPx <= 0 || PageCount <= 0 || delta == 0f)
            return base.KeyboardScrollBy(delta);

        int targetPage;
        if (delta == -State.Offset)
            targetPage = 0;
        else if (delta == State.MaxValue - State.Offset)
            targetPage = PageCount - 1;
        else
            targetPage = Math.Clamp(FirstVisiblePage + Math.Sign(delta), 0, PageCount - 1);

        var targetPx = Math.Clamp(targetPage * PageStepPx, 0f, State.MaxValue);
        var applied = targetPx - State.Offset;
        return applied == 0f ? 0f : LogicalScrollBy(applied);
    }

    /// <summary>
    /// 分页的 BringIntoView：滚到与矩形重叠最多的那一页（完全可见时不动）；
    /// 矩形跨页时优先当前已部分可见的那页。
    /// </summary>
    // 分页无连续对齐语义：alignment 不参与（整页对齐即分页的 Start）；参数仅为签名统一。
    internal override float BringIntoView(Rect rectInContentSpace, ScrollAlignment alignment = ScrollAlignment.Minimal)
    {
        if (PageStepPx <= 0 || PageCount <= 0)
            return base.BringIntoView(rectInContentSpace, alignment);

        var vertical = Orientation == ScrollOrientation.Vertical;
        var start = vertical ? rectInContentSpace.Y : rectInContentSpace.X;
        var size = vertical ? rectInContentSpace.Height : rectInContentSpace.Width;

        var firstPage = Math.Clamp((int)Math.Floor(start / PageStepPx), 0, PageCount - 1);
        var lastPage = Math.Clamp(
            (int)Math.Floor((start + Math.Max(size - 1, 0)) / PageStepPx), 0, PageCount - 1);

        var viewStart = State.Offset;
        var viewEnd = viewStart + ContainerAxis;
        var bestPage = firstPage;
        var bestOverlap = float.NegativeInfinity;
        for (var page = firstPage; page <= lastPage; page++)
        {
            var pageStart = page * PageStepPx;
            var pageEnd = pageStart + PageSizePx;
            var overlap = Math.Min(pageEnd, viewEnd) - Math.Max(pageStart, viewStart);
            if (overlap > bestOverlap)
            {
                bestOverlap = overlap;
                bestPage = page;
            }
        }

        var targetPx = Math.Clamp(bestPage * PageStepPx, 0f, State.MaxValue);
        if (targetPx == State.Offset)
            return 0f;

        CancelFling();
        CancelWheelAnimation();
        var before = State.Offset;
        // 程序化定位：纯逻辑滚动（不经连接派发、不触发链式传播与回弹结算）。
        PerformLogical(targetPx - before);
        return State.Offset - before;
    }

    internal override bool ScrollByWheel(float deltaPixels, bool animate, PointerInputChange? change = null)
    {
        if (PageStepPx <= 0 || PageCount <= 0 || OverscrollEffect.CurrentOverscroll != 0f)
            return base.ScrollByWheel(deltaPixels, animate, change);

        if (!animate)
        {
            var consumed = base.ScrollByWheel(deltaPixels, animate: false, change);
            if (consumed)
                ScheduleIdleSnap();

            return consumed;
        }

        // 鼠标整数格：步进一页（方向为滚轮增量方向，偏移增量为正 → 下一页）。
        CancelFling();
        if (State is LazyListState lazy)
            lazy.PendingScrollToItem = null;

        var direction = Math.Sign(deltaPixels);
        if (direction == 0)
            return false;

        var targetPage = Math.Clamp(FirstVisiblePage + direction, 0, PageCount - 1);
        var targetPx = Math.Clamp(targetPage * PageStepPx, 0f, State.MaxValue);
        if (targetPx == State.Offset)
            return false; // 已在边界页：不消费，留给外层（与既有整数格到界口径一致）

        StartSnapAnimation(targetPx, State.Animatable.Velocity, chainLeftover: 0f);
        return true;
    }

    void ScheduleIdleSnap()
    {
        _snapGeneration++;
        _snapIdleStop?.Cancel();
        _snapIdleStop?.Dispose();

        if (Clock is null)
            return;

        var stop = new CancellationTokenSource();
        _snapIdleStop = stop;
        _ = IdleSnapAsync(_snapGeneration, stop.Token);
    }

    async Task IdleSnapAsync(int generation, CancellationToken cancellationToken)
    {
        var clock = Clock;
        if (clock is null)
            return;

        try
        {
            var start = await clock.WithFrameNanos(time => time, cancellationToken);
            while (true)
            {
                var now = await clock.WithFrameNanos(time => time, cancellationToken);
                if (generation != _snapGeneration)
                    return;
                if (now - start >= IdleSnapNanos)
                    break;
            }

            if (generation != _snapGeneration || PageStepPx <= 0 || PageCount <= 0)
                return;

            var targetPage = CalculateSnapTargetPage(0f);
            var targetPx = Math.Clamp(targetPage * PageStepPx, 0f, State.MaxValue);
            if (targetPx != State.Offset)
                StartSnapAnimation(targetPx, 0f, chainLeftover: 0f);
        }
        catch (OperationCanceledException)
        {
        }
    }

    void StartSnapAnimation(float targetPx, float initialVelocity, float chainLeftover)
    {
        CancelFling();
        if (Clock is null)
        {
            State.ScrollTo(targetPx);
            ChainToParent(chainLeftover);
            return;
        }

        if (initialVelocity != 0f)
            State.Animatable.SetFromDriver(State.Offset, new AnimationVector1D(initialVelocity));

        var stop = new CancellationTokenSource();
        _snapStop = stop;
        _ = SnapAsync(targetPx, chainLeftover, stop.Token);
    }

    async Task SnapAsync(float targetPx, float chainLeftover, CancellationToken cancellationToken)
    {
        try
        {
            await State.Animatable.AnimateTo(targetPx, SnapSpec, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        ChainToParent(chainLeftover);
    }
}

/// <summary>分页布局策略：每页以紧约束（页尺寸 × 跨轴视口宽）测量、按步长顺序摆放。</summary>
internal sealed class PagerLayoutPolicy : MeasurePolicy
{
    internal ScrollOrientation Orientation { get; set; } = ScrollOrientation.Horizontal;

    internal float PageSizePx { get; set; }

    internal float PageSpacingPx { get; set; }

    internal double CrossSizePx { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var vertical = Orientation == ScrollOrientation.Vertical;
        var placeables = new Placeable[measurables.Count];
        var step = PageSizePx + PageSpacingPx;

        for (var k = 0; k < measurables.Count; k++)
        {
            var childConstraints = vertical
                ? new Constraints(CrossSizePx, CrossSizePx, PageSizePx, PageSizePx)
                : new Constraints(PageSizePx, PageSizePx, CrossSizePx, CrossSizePx);
            placeables[k] = scope.Measure(measurables[k], childConstraints);
        }

        var totalMain = measurables.Count == 0
            ? 0d
            : measurables.Count * step - PageSpacingPx;
        var size = constraints.Constrain(vertical
            ? new Size(CrossSizePx, totalMain)
            : new Size(totalMain, CrossSizePx));

        return scope.Layout(size.Width, size.Height, s =>
        {
            for (var k = 0; k < measurables.Count; k++)
            {
                var mainPos = k * step;
                if (vertical)
                    s.Arrange(placeables[k], 0, mainPos, placeables[k].MeasuredSize);
                else
                    s.Arrange(placeables[k], mainPos, 0, placeables[k].MeasuredSize);
            }
        });
    }
}

/// <summary>
/// 分页物化接缝（同 <see cref="ILazyListMaterializer"/> 的分页版）：节点只物化窗口页
/// （可见页 ± 越界页数 ± 缓存 ahead 一页），窗口外不建节点。
/// </summary>
internal interface IPagerPageMaterializer
{
    /// <summary>当前页数（每次测量读取；变化时节点重置滚动位置基线）。</summary>
    int PageCount { get; }

    /// <summary>把范围页同步到 owner 的内容节点（顺序与索引一致）。</summary>
    void SyncWindow(PagerNode owner, int firstPage, int lastPage);
}

/// <summary>
/// 分页节点（对应 Compose 的 <c>HorizontalPager</c>/<c>VerticalPager</c>）：
/// 与虚拟列表共用滚动行为（拖动/滚轮/回弹/嵌套连接），差别在测量与吸附——
/// 每页恰为页尺寸、按步长排布；测量窗口为可见页集合 ± 越界页数 + 缓存 ahead 一页
///（Compose 分页缓存窗口 ahead 恰为一页步长、behind 为 0，方向随滚动增量）。
/// 吸附逻辑在 <see cref="PagerScrollBehavior"/>。主轴无界时退化为全部页物化、页尺寸用默认估算。
/// </summary>
internal sealed class PagerNode : Node, IScrollViewport
{
    private readonly PagerScrollBehavior _behavior;
    private readonly PagerLayoutPolicy _contentPolicy;
    private readonly Node _content;
    private readonly Semantics _semantics = new();
    private readonly CollectionItemSemanticsTracker _itemSemantics = new();
    private int _lastCount = -1;
    private int _materializedFirst;
    private int _materializedLast = -1;
    private float _lastMeasureOffset;
    private bool _hasMeasured;

    // 最近一次排列的槽视口（父级拉伸后的实际槽尺寸）：有界模式量测视口以此为准，
    // 否则「量测按估算钳制、排列按槽拉伸」每趟互斥、守卫逐轮自失效死循环。
    private double _slotViewportAxis = double.NaN;
    private int _cacheDirection = 1;

    public PagerNode(
        PagerState state,
        IPagerPageMaterializer materializer,
        ScrollOrientation orientation = ScrollOrientation.Horizontal,
        PageSize? pageSize = null,
        double pageSpacing = 0,
        int beyondBoundsPageCount = 0,
        float snapPositionalThreshold = 0.5f,
        IPagerSnapDistance? snapDistance = null,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null)
        : base(NodeKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        _behavior = new PagerScrollBehavior(state, orientation, clock, overscrollEffect, nestedScrollConnection)
        {
            SnapPositionalThreshold = snapPositionalThreshold,
            SnapDistance = snapDistance ?? IPagerSnapDistance.AtMost(1),
        };
        Materializer = materializer;
        PageSize = pageSize ?? PageSize.Fill;
        PageSpacing = pageSpacing;
        BeyondBoundsPageCount = beyondBoundsPageCount;
        _contentPolicy = new PagerLayoutPolicy
        {
            Orientation = orientation,
            PageSpacingPx = (float)pageSpacing,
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
            if (index < 0 || index >= Materializer.PageCount)
                return false;

            State.ScrollToPage(index);
            return true;
        };
    }

    /// <summary>滚动状态（长期持有；页语义属性见 <see cref="PagerState.CurrentPage"/>）。</summary>
    public PagerState State { get; private set; }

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

    internal IPagerPageMaterializer Materializer { get; set; }

    internal Node Content => _content;

    internal ScrollBehavior Behavior => _behavior;

    ScrollBehavior IScrollViewport.Behavior => _behavior;

    internal PageSize PageSize { get; private set; }

    internal double PageSpacing { get; private set; }

    internal int BeyondBoundsPageCount { get; private set; }

    /// <summary>声明层更新配置时调用：换状态/朝向/页尺寸/间距/阈值并重建内容布局参数。</summary>
    internal void ApplyConfig(
        PagerState state,
        ScrollOrientation orientation,
        PageSize pageSize,
        double pageSpacing,
        int beyondBoundsPageCount,
        float snapPositionalThreshold,
        IPagerSnapDistance? snapDistance,
        IPagerPageMaterializer materializer,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(materializer);
        State = state;
        _behavior.State = state;
        if (overscrollEffect is not null)
            _behavior.OverscrollEffect = overscrollEffect;
        _behavior.Connection = nestedScrollConnection;
        _behavior.SnapPositionalThreshold = snapPositionalThreshold;
        _behavior.SnapDistance = snapDistance ?? IPagerSnapDistance.AtMost(1);
        Materializer = materializer;
        PageSize = pageSize;
        PageSpacing = pageSpacing;
        BeyondBoundsPageCount = beyondBoundsPageCount;
        Orientation = orientation;
        _contentPolicy.Orientation = orientation;
        _contentPolicy.PageSpacingPx = (float)pageSpacing;
        _hasMeasured = false;
        _cacheDirection = 1;
        _lastMeasureOffset = state.Offset;
        InvalidateMeasure();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var diagWatch = Diag.Virtualization.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        var state = State;
        var count = Math.Max(0, Materializer.PageCount);
        if (count != _lastCount)
        {
            _lastCount = count;
            _materializedFirst = 0;
            _materializedLast = -1;
            _hasMeasured = false;
            _cacheDirection = 1;
            _lastMeasureOffset = State.Offset;
        }

        var vertical = Orientation == ScrollOrientation.Vertical;
        var (minAxis, maxAxis) = vertical
            ? (constraints.MinHeight, constraints.MaxHeight)
            : (constraints.MinWidth, constraints.MaxWidth);
        var crossMax = vertical ? constraints.MaxWidth : constraints.MaxHeight;

        var unbounded = double.IsInfinity(maxAxis);
        var pageSizePx = PageSize.ResolveMainSize(maxAxis);
        if (pageSizePx <= 0)
            pageSizePx = LazyListNode.DefaultItemEstimate;

        var step = pageSizePx + (float)PageSpacing;
        var viewportAxis = unbounded
            ? TotalMain(count, pageSizePx)
            : double.IsFinite(_slotViewportAxis)
                ? Math.Clamp(_slotViewportAxis, minAxis, maxAxis)
                : Math.Clamp(TotalMain(count, pageSizePx), minAxis, maxAxis);

        state.LastPageStep = step;
        state.LastPageSize = pageSizePx;
        state.LastPageCount = count;
        state.LastSpacing = (float)PageSpacing;
        state.LastItemCount = count;
        _behavior.PageStepPx = step;
        _behavior.PageSizePx = pageSizePx;
        _behavior.PageSpacingPx = (float)PageSpacing;
        _behavior.PageCount = count;

        State.MaxValue = Math.Max(0f, TotalMain(count, pageSizePx) - (float)viewportAxis);
        _behavior.ContainerAxis = (float)viewportAxis;
        state.LastViewportAxis = (float)viewportAxis;
        _behavior.ClampOffset();
        var offset = State.Offset;

        BringItemIntoViewConsumption.TryConsume(this, state);

        // 项锚定位（ScrollToPage 首测前调用时）：按当前步长解析页起点。
        var pendingAnchor = state.PendingScrollToItem;
        var applyAnchor = pendingAnchor is not null &&
            !state.Animatable.IsRunning && !state.ExternalAnimationActive;
        if (applyAnchor && count > 0)
        {
            var anchorIndex = Math.Min(pendingAnchor!.Value.Index, count - 1);
            offset = state.ResolveAnchorOffset(
                anchorIndex, pendingAnchor.Value.ScrollOffsetPx,
                pendingAnchor.Value.Alignment, (float)viewportAxis);
            state.Animatable.SnapTo(offset);
        }

        if (_hasMeasured && offset != _lastMeasureOffset)
        {
            _cacheDirection = Math.Sign(offset - _lastMeasureOffset);
            state.LastScrolledForward = _cacheDirection > 0;
        }

        var desired = ComputeDesiredRange(count, offset, viewportAxis, unbounded);
        Materializer.SyncWindow(this, desired.First, desired.Last);
        _materializedFirst = desired.First;
        _materializedLast = desired.Last;

        _contentPolicy.PageSizePx = pageSizePx;
        _contentPolicy.CrossSizePx = double.IsInfinity(crossMax) ? pageSizePx : crossMax;

        var contentConstraints = vertical
            ? constraints with { MaxHeight = double.PositiveInfinity }
            : constraints with { MaxWidth = double.PositiveInfinity };
        var placeable = scope.Measure(_content, contentConstraints);

        state.FirstVisibleIndex = desired.FirstVisible;

        // 集合语义自动赋予：容器页数行/列 + 物化页的索引（用户自设值不覆盖）。
        _semantics.CollectionInfo = vertical
            ? new CollectionInfo(count, 1)
            : new CollectionInfo(1, count);
        for (var k = 0; k < _content.Children.Count; k++)
        {
            var page = desired.First + k;
            _itemSemantics.Update(
                _content.Children[k],
                vertical
                    ? new CollectionItemInfo(page, 1, 0, 1)
                    : new CollectionItemInfo(0, 1, page, 1));
        }
        state.UpdateSettledPage();

        _hasMeasured = true;
        _lastMeasureOffset = State.Offset;
        if (applyAnchor)
            state.PendingScrollToItem = null;

        // 横轴填满有界约束（同 LazyList：空白区须在命中路径内）。
        var measuredSize = placeable.MeasuredSize;
        var size = constraints.Constrain(new Size(
            vertical ? (double.IsInfinity(constraints.MaxWidth) ? measuredSize.Width : constraints.MaxWidth) : measuredSize.Width,
            vertical ? measuredSize.Height : (double.IsInfinity(constraints.MaxHeight) ? measuredSize.Height : constraints.MaxHeight)));
        if (diagWatch is not null)
        {
            Diag.Virtualization.LogInfo(
                "pager-measure {ElapsedMs:0.00}ms off={Offset:0} win=[{First},{Last}] vis={FirstVisible} page={Page} step={Step:0} dir={Dir} kids={Kids} count={Count}",
                diagWatch.Elapsed.TotalMilliseconds, State.Offset,
                _materializedFirst, _materializedLast, desired.FirstVisible, state.CurrentPage, step,
                _cacheDirection, _content.Children.Count, count);
        }

        var windowStart = _materializedFirst * step;
        return scope.Layout(size.Width, size.Height, s =>
        {
            var arrangeViewportAxis = vertical ? s.ParentHeight : s.ParentWidth;
            if (!double.IsInfinity(arrangeViewportAxis) && arrangeViewportAxis > 0)
                _slotViewportAxis = arrangeViewportAxis;
            if (!double.IsInfinity(arrangeViewportAxis) && !arrangeViewportAxis.Equals(viewportAxis))
            {
                Diag.Virtualization.LogThrottled(DiagLevel.Warn, "pager-viewport-mismatch", 1000,
                    "pager viewport mismatch arrange={Arrange:0} measure={Measure:0} size={Measured:0}x{MeasuredH:0} maxAxis={MaxAxis:0}",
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

    float TotalMain(int count, float pageSizePx) =>
        count <= 0 ? 0f : count * pageSizePx + (count - 1) * (float)PageSpacing;

    /// <summary>目标物化范围：可见页（与 [offset, offset+视口] 重叠的页）± 越界页数 + 缓存 ahead 一页。</summary>
    (int First, int Last, int FirstVisible) ComputeDesiredRange(
        int count, float offset, double viewportAxis, bool unbounded)
    {
        if (count == 0)
            return (0, -1, 0);

        if (unbounded)
            return (0, count - 1, 0);

        var step = _behavior.PageStepPx;
        var pageSizePx = _behavior.PageSizePx;
        if (step <= 0)
            return (0, count - 1, 0);

        var firstVisible = Math.Clamp((int)MathF.Floor(offset / step), 0, count - 1);
        var lastVisible = firstVisible;
        for (var i = firstVisible; i < count; i++)
        {
            if (i * step >= offset + viewportAxis)
                break;

            lastVisible = i;
        }

        var first = Math.Max(0, firstVisible - BeyondBoundsPageCount);
        var last = Math.Min(count - 1, lastVisible + BeyondBoundsPageCount);

        // 缓存窗口：运动方向多一页（Compose 分页 ahead 恰一页步长），反方向不保留。
        if (_cacheDirection > 0 && lastVisible + 1 < count)
            last = Math.Max(last, lastVisible + 1);
        else if (_cacheDirection < 0 && firstVisible > 0)
            first = Math.Min(first, firstVisible - 1);

        return (first, last, firstVisible);
    }
}
