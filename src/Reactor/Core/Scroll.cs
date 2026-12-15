using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>滚动方向。对应 Compose 的 <c>verticalScroll</c> / <c>horizontalScroll</c>。</summary>
public enum ScrollOrientation
{
    Vertical,
    Horizontal,
}

/// <summary>
/// 把目标放进滚动视口的对齐方式（沿容器滚动轴；对应 Compose BringIntoViewSpec 的对齐取向）：
/// Minimal 最小滚动（已可见不动、越界侧贴边，矩形大于视口时对齐起点）；
/// Start 起点对齐视口起点；Center 中心对齐视口中心；End 终点对齐视口终点。
/// 目标偏移恒钳制在合法滚动范围内（纯逻辑定位，不产生越界回弹）。
/// </summary>
public enum ScrollAlignment
{
    /// <summary>最小滚动：已完全可见则不动；否则把最近的边滚进视口（矩形大于视口时对齐起点）。</summary>
    Minimal,

    /// <summary>目标起点对齐视口起点。</summary>
    Start,

    /// <summary>目标中心对齐视口中心。</summary>
    Center,

    /// <summary>目标终点对齐视口终点。</summary>
    End,
}

/// <summary>
/// 滚动偏移状态（对应 Compose 的 <c>ScrollState</c>）。
///
/// 偏移背靠一只快照动画值：拖动时逐事件写入（普通写入自动失效摆放阶段），
/// 松手后按速度转入惯性动画，动画期间仍可读当前偏移（按需时钟逐帧推进，停稳即停）。
/// 须由组件长期持有（经钩子保存），不要每次渲染新建。
/// </summary>
public class ScrollState
{
    private readonly Animatable<float, AnimationVector1D> _animatable = new(0f, TwoWayConverters.Float);

    /// <summary>当前偏移（像素）。在跟踪上下文（组合/测量/摆放/绘制）读取会建立观察关系。</summary>
    public float Offset => _animatable.Value;

    /// <summary>是否还有滚动动画在跑（惯性飞行/滚轮速度续行/越界收回中）。</summary>
    public bool IsScrollInProgress => _animatable.IsRunning || ExternalAnimationActive;

    /// <summary>行为层自驱动动画（滚轮速度续行回路）的存活标志，供 IsScrollInProgress 合并读取。</summary>
    internal bool ExternalAnimationActive { get; set; }

    /// <summary>最大偏移（内容超出视口的量），由所属滚动节点在测量时更新。</summary>
    public float MaxValue { get; internal set; }

    /// <summary>立即跳到指定偏移（钳制到 [0, <see cref="MaxValue"/>]，并停止当前惯性动画）。</summary>
    public void ScrollTo(float value)
    {
        OnExternalScrollJump();
        _animatable.SnapTo(Math.Clamp(value, 0f, MaxValue));
    }

    /// <summary>相对滚动（钳制到 [0, <see cref="MaxValue"/>]，并停止当前惯性动画）。</summary>
    public void ScrollBy(float delta) => ScrollTo(_animatable.Value + delta);

    /// <summary>外部直写跳转时的子类收尾（虚拟列表据此取消未决的滚动定位请求）。</summary>
    internal virtual void OnExternalScrollJump()
    {
    }

    /// <summary>停掉行为层一切在途滚动动画的钩子（飞行/滚轮续行/越界收回；由 ScrollBehavior 挂上）。</summary>
    internal Action? CancelScrollAnimationsHook { get; set; }

    internal Animatable<float, AnimationVector1D> Animatable => _animatable;

    internal void ClampOffset()
    {
        var value = _animatable.Value;
        var clamped = Math.Clamp(value, 0f, MaxValue);
        if (clamped != value)
            _animatable.SnapTo(clamped);
    }
}

/// <summary>
/// 可滚动视口的最小契约：普通滚动容器与虚拟列表都组合同一套滚动行为（见 <see cref="ScrollBehavior"/>），
/// 只在“内容怎么来”上不同，故用此接口收口，不用继承。
/// </summary>
internal interface IScrollViewport
{
    ScrollState State { get; }

    ScrollOrientation Orientation { get; }

    /// <summary>组合的滚动行为（祖先飞行取消与余量链按此找最近滚动祖先）。</summary>
    ScrollBehavior Behavior { get; }
}

/// <summary>
/// 指数衰减飞行规格（对应 Compose 的 decay fling）：位移 = v0·τ·(1−e^(−t/τ))，速度连续衰减。
/// 总投影距离 = v0·τ（τ=0.25s，与既有投影系数一致，落点不变）；目标被边界截断时
/// 按到达时间反推剩余速度，供嵌套余量链上传（见 <see cref="ScrollBehavior.BeginFling"/>）。
/// 仅服务一维滚动动画值。
/// </summary>
internal sealed class ExponentialDecayAnimationSpec : AnimationSpec<float>
{
    private const double TauSeconds = 0.25;

    /// <summary>判定停稳的速度阈值（px/s）：到此即写目标值，残余跳变 ≤ 阈值×τ（约 1px）。</summary>
    private const double SettleVelocityPxPerSec = 5.0;

    public override VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<float, V> converter) =>
        typeof(V) == typeof(AnimationVector1D)
            ? (VectorizedAnimationSpec<V>)(object)new VectorizedDecaySpec()
            : throw new NotSupportedException("指数衰减飞行只支持一维动画值。");

    private sealed class VectorizedDecaySpec : VectorizedAnimationSpec<AnimationVector1D>
    {
        public override long GetDurationNanos(AnimationVector1D start, AnimationVector1D target, AnimationVector1D initialVelocity)
        {
            var distance = Math.Abs(target[0] - start[0]);
            var speed = Math.Abs((double)initialVelocity[0]);
            var totalDistance = speed * TauSeconds;

            double seconds;
            if (speed == 0 || totalDistance <= distance)
            {
                seconds = speed == 0 ? 0 : TauSeconds * Math.Log(speed / SettleVelocityPxPerSec);
            }
            else
            {
                seconds = -TauSeconds * Math.Log(1.0 - distance / totalDistance);
            }

            return (long)(seconds * 1_000_000_000.0);
        }

        public override AnimationVector1D GetValueFromNanos(long playTimeNanos, AnimationVector1D start, AnimationVector1D target, AnimationVector1D initialVelocity)
        {
            var t = Math.Max(0, playTimeNanos) / 1_000_000_000.0;
            var travelled = initialVelocity[0] * TauSeconds * (1.0 - Math.Exp(-t / TauSeconds));
            return new AnimationVector1D((float)(start[0] + travelled));
        }

        public override AnimationVector1D GetVelocityFromNanos(long playTimeNanos, AnimationVector1D start, AnimationVector1D target, AnimationVector1D initialVelocity)
        {
            var t = Math.Max(0, playTimeNanos) / 1_000_000_000.0;
            return new AnimationVector1D((float)(initialVelocity[0] * Math.Exp(-t / TauSeconds)));
        }
    }
}

/// <summary>
/// 滚动行为（对应 Compose 的 <c>ScrollableNode</c>）：拖动跟随、滚轮、惯性飞行、越界回弹与钳制共用逻辑。
/// 滚动容器与虚拟列表各持一份实例（组合而非继承——虚拟列表不是滚动容器的子类，
/// 就像 Compose 里 LazyList 是挂了 scrollable 修饰符的懒布局、不是某种滚动列的子类）。
///
/// 模型（Compose 同构）：逻辑偏移恒在 [0, MaxValue] 界内（State.Offset 本身即逻辑位，
///  performScroll 只消费界内位移）；越界深度只归效果自己的动画值（带符号展示量），
/// 摆放展示 = 逻辑位 + 当前越界量。增量经效果装饰结算：先释放已有越界、再逻辑滚动、
/// 剩余吃成回弹（整数格滚轮除外：到界停住、事件留给外层）。松手走 ApplyToFling 收尾。
/// </summary>
internal class ScrollBehavior
{
    /// <summary>滚轮一格对应的像素数：约三行文字高。触控板分数增量按比例折算。</summary>
    private const float WheelPixelsPerNotch = 64f;

    /// <summary>滚轮速度续行的时间常数（秒）：单格总行程 = 脉冲速度 × τ（与格像素数一致）。</summary>
    private const float WheelTauSeconds = 0.08f;

    /// <summary>惯性飞行规格（指数衰减；投影距离 τ·v 与旧 Tween 投影一致）。</summary>
    private static readonly ExponentialDecayAnimationSpec DecaySpec = new();

    /// <summary>滚轮越界停滚多久后自动收回（毫秒）：触控板连续滚动期间不抢。</summary>
    private const long OverscrollIdleNanos = 120_000_000L;

    /// <summary>帧时钟（子类吸附动画用）：行为构造时已绑进当前状态的动画对象，这里取绑定钟，不再自存。</summary>
    protected MonotonicFrameClock? Clock => State.Animatable.BoundClock;

    /// <summary>帧时钟（所属节点驱动项动画等子动画时用；同上，取自状态动画的绑定钟）。</summary>
    internal MonotonicFrameClock? FrameClock => State.Animatable.BoundClock;
    private CancellationTokenSource? _flingStop;
    private CancellationTokenSource? _overscrollIdleStop;

    private int _overscrollGeneration;

    /// <summary>滚轮速度续行的当前速度（px/s）：每格注入 delta/τ 的脉冲，连滚叠加、衰减积分。</summary>
    private float _wheelVelocity;

    private CancellationTokenSource? _wheelLoopStop;

    public ScrollBehavior(ScrollState state, ScrollOrientation orientation, MonotonicFrameClock? clock = null, IOverscrollEffect? overscrollEffect = null)
    {
        _cancelHook = () => CancelAllScrollAnimations();
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        OverscrollEffect = overscrollEffect ?? new SpringOverscrollEffect();
        // 时钟在构造时绑进状态动画与回弹效果（执行环境），行为本身不存钟。
        state.Animatable.BindClock(clock);
        if (OverscrollEffect is SpringOverscrollEffect spring)
            spring.BindClock(clock);
    }

    private ScrollState _state = null!;

    /// <summary>停一切在途滚动动画的委托实例（挂到状态上供定位 API 调用；换状态时随之迁移）。</summary>
    private readonly Action _cancelHook;

    /// <summary>绑定的滚动状态。换状态时把帧时钟与取消钩子一并迁到新状态（旧状态的钩子摘除）。</summary>
    public ScrollState State
    {
        get => _state;
        internal set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_state is not null && ReferenceEquals(_state.CancelScrollAnimationsHook, _cancelHook))
                _state.CancelScrollAnimationsHook = null;

            if (_state is not null)
                value.Animatable.BindClock(_state.Animatable.BoundClock);

            _state = value;
            value.CancelScrollAnimationsHook = _cancelHook;
        }
    }

    /// <summary>停掉飞行、滚轮续行与越界收回（定位 API 与祖先取消共用；虚拟列表的未决定位请求一并取消）。
    /// clearPending=false 供内嵌模式量测分支：停自身动画但保留待决项锚给排列闭包委托祖先消费。</summary>
    internal void CancelAllScrollAnimations(bool clearPending = true)
    {
        CancelFling();
        CancelWheelAnimation(clearPending);
    }

    public ScrollOrientation Orientation { get; internal set; }

    /// <summary>越界效果（null 构造时给默认弹簧效果；显式 <see cref="IOverscrollEffect.None"/> 为无回弹）。</summary>
    public IOverscrollEffect OverscrollEffect { get; internal set; }

    /// <summary>最近一次测量的视口轴尺寸（像素），供抵抗曲线定渐近上限；由所属节点在测量时更新。</summary>
    internal float ContainerAxis { get; set; }

    /// <summary>
    /// 飞行余量链的父级解析器（由节点指针节点在构造时接上，按当时的父链寻找最近滚动祖先）。
    /// 内层飞行被边界截断时，剩余速度经此交给父级继续飞（对应 Compose 的 onPostFling 链）。
    /// </summary>
    internal Func<ScrollBehavior?>? ParentResolver { get; set; }

    /// <summary>滚轮一格的像素距离（指针节点换算用）。</summary>
    internal const float WheelPixelsPerNotchValue = WheelPixelsPerNotch;

    /// <summary>嵌套滚动连接（无则 null）：包裹本容器的逻辑滚动/飞行派发（见 <see cref="INestedScrollConnection"/>）。</summary>
    internal INestedScrollConnection? Connection { get; set; }

    /// <summary>把连接声称的消费量钳到 [0, available]（同号区间）：反号按 0、超幅按 available 计（防御口径）。</summary>
    static float ClampConsumed(float consumed, float available) =>
        available >= 0f
            ? Math.Clamp(consumed, 0f, available)
            : Math.Clamp(consumed, available, 0f);

    /// <summary>当前展示越界量（带符号）：摆放时叠加到逻辑偏移上（节点布局闭包读取，自动跟踪失效）。</summary>
    internal float OverscrollDisplay => OverscrollEffect.CurrentOverscroll;

    /// <summary>是否在越界端绘制发光（默认开；IOverscrollEffect.None 时越界量恒 0、天然无发光）。</summary>
    internal bool OverscrollGlowEnabled { get; set; } = true;

    /// <summary>最近一次摆放（Place）时用的偏移：偏移已变但尚未重新摆放时，BringIntoView 换算据此扣除待摆放增量。</summary>
    internal float LastPlacedOffset { get; set; }

    internal void ScrollBy(float delta) => LogicalScrollBy(delta);

    /// <summary>
    /// 逻辑滚动（performScroll 实现）：把偏移增量钳到界内应用，返回实际消费的逻辑位移。
    /// 逻辑偏移恒在界内（State.Offset 本身），越界深度只归效果一份——不再有第二本账。
    /// 程序化路径（BringIntoView 等）直调本方法：不经连接派发、不结算越界存量。
    /// </summary>
    internal float PerformLogical(float delta)
    {
        var before = State.Offset;
        var after = Math.Clamp(before + delta, 0f, State.MaxValue);
        if (after != before)
            State.Animatable.SnapTo(after);

        return after - before;
    }

    /// <summary>经效果结算的一次滚动：效果先释放已有越界、再调 performScroll、剩余吃成回弹。返回总消费量。</summary>
    internal float ApplyScroll(float delta, NestedScrollSource source) =>
        OverscrollEffect.ApplyToScroll(delta, source, ContainerAxis, PerformLogical);

    /// <summary>链上是否还有同朝向的滚动祖先（经 ParentResolver，PopupNode 屏障已在其内处理）。
    /// 回弹归属规则：仅链顶同轴容器吃回弹（内外都到头时外层回弹）；内层到头而外层可滚时剩余量外传，
    /// 内层不显示回弹。</summary>
    internal bool IsOutermostSameAxisInChain()
    {
        foreach (var ancestor in AncestorBehaviors())
        {
            if (ancestor.Orientation == Orientation)
                return false;
        }

        return true;
    }

    /// <summary>链式派发中本级滚动结算：逻辑滚动钳界内消化，剩余外传。
    /// 有越界存量时：反向先经效果释放（非链顶时以 Fling 来源结算，抑制释放后在反向界外再吃回弹）；
    /// 同向且非链顶不累积本级回弹（剩余外传、本级存量交还弹簧收回），同向且链顶经效果吃成回弹。</summary>
    internal float ApplyScrollInChain(float delta, NestedScrollSource source, bool isOutermostSameAxis)
    {
        var current = OverscrollEffect.CurrentOverscroll;
        if (current == 0f)
            return PerformLogical(delta);

        if (!isOutermostSameAxis && Math.Sign(delta) == Math.Sign(current))
        {
            var consumed = PerformLogical(delta);
            OverscrollEffect.AnimateBack();
            return consumed;
        }

        return ApplyScroll(delta, isOutermostSameAxis ? source : NestedScrollSource.Fling);
    }

    /// <summary>
    /// 拖动逻辑滚动（Main 趟）：经嵌套连接派发（<see cref="DispatchRawDelta"/>，来源 UserInput）。
    /// 无越界存量时逻辑位移只钳界内、越界深度不在此结算——内层先行，到顶不消费留给外层；
    /// 全部滚不动时 Final 趟由最内层效果吃成回弹（连接的后置消费若吃下剩余则事件已消费、不回弹）。
    /// 返回总消费量（前置+逻辑+后置）。
    /// </summary>
    internal float LogicalScrollBy(float delta) => DispatchRawDelta(delta, NestedScrollSource.UserInput);

    /// <summary>键盘滚动的入口（默认同拖动逻辑滚动）；分页行为重写为整页步进（见 PagerScrollBehavior）。</summary>
    internal virtual float KeyboardScrollBy(float delta) => LogicalScrollBy(delta);

    /// <summary>
    /// 键盘滚动键处理（通用键盘处理器转发至此）：Main 趟 PageDown/PageUp 以视口尺寸直滚、
    /// Home/End 到两端（扩展，Compose 无此二键），Ctrl+Page 不处理；实际滚了才消费，到界不消费向外层继续派发。
    /// </summary>
    internal bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.IsCtrlPressed)
        {
            return false;
        }

        var delta = keyEvent.Key switch
        {
            Key.PageDown => ContainerAxis,
            Key.PageUp => -ContainerAxis,
            Key.Home => -State.Offset,
            Key.End => State.MaxValue - State.Offset,
            _ => 0f,
        };
        if (delta == 0f)
            return false;

        CancelFling();
        CancelWheelAnimation();
        return KeyboardScrollBy(delta) != 0f;
    }

    /// <summary>
    /// 把内容坐标矩形按对齐方式滚进可见区（Minimal 为最小滚动，对应 Compose ScrollableNode 的
    /// BringIntoViewSpec 默认实现）：Minimal 已在 [Offset, Offset+视口] 内时不动、越界侧贴边、
    /// 矩形大于视口时对齐起点；Start/Center/End 无条件对齐对应边（含已可见时仍会动）。
    /// 返回实际滚动增量。分页行为重写为整页对齐（见 PagerScrollBehavior）。
    /// </summary>
    internal virtual float BringIntoView(Rect rectInContentSpace, ScrollAlignment alignment = ScrollAlignment.Minimal)
    {
        if (ContainerAxis <= 0)
            return 0f;

        var vertical = Orientation == ScrollOrientation.Vertical;
        var start = vertical ? rectInContentSpace.Y : rectInContentSpace.X;
        var size = vertical ? rectInContentSpace.Height : rectInContentSpace.Width;
        var offset = State.Offset;

        float target = alignment switch
        {
            ScrollAlignment.Start => (float)start,
            ScrollAlignment.Center => (float)(start + size / 2 - ContainerAxis / 2.0),
            ScrollAlignment.End => (float)(start + size - ContainerAxis),
            _ => size > ContainerAxis
                ? (float)start
                : start < offset
                    ? (float)start
                    : start + size > offset + ContainerAxis
                        ? (float)(start + size - ContainerAxis)
                        : offset,
        };

        target = Math.Clamp(target, 0f, State.MaxValue);
        if (target == offset)
            return 0f;

        CancelFling();
        CancelWheelAnimation();
        var before = State.Offset;
        // 程序化定位：纯逻辑滚动（不经连接派发、不触发链式传播与回弹结算，对标 Compose semanticsScrollBy）。
        PerformLogical(target - before);
        return State.Offset - before;
    }

    /// <summary>
    /// 沿祖先链把源节点矩形滚进每个滚动容器的可见区（内层先行，逐层以已滚增量修正根坐标矩形）：
    /// 每层先把矩形换算到该容器内容坐标（本地点 + 当前偏移），最小滚动后按实际增量反向平移根矩形。
    /// 矩形按纯平移换算（旋转/缩放祖先下仅近似，见类文档）；布局变更尚未发生时靠增量修正保持一致。
    /// 返回是否发生过任何滚动。
    /// </summary>
    internal static bool BringIntoViewNode(
        Node source,
        Rect? rectInSourceLocal = null,
        ScrollAlignment verticalAlignment = ScrollAlignment.Minimal,
        ScrollAlignment horizontalAlignment = ScrollAlignment.Minimal)
    {
        ArgumentNullException.ThrowIfNull(source);

        var local = rectInSourceLocal ?? new Rect(0, 0, source.Size.Width, source.Size.Height);
        var corners = new[]
        {
            source.Coordinates.LocalToWindow(new Point(local.X, local.Y)),
            source.Coordinates.LocalToWindow(new Point(local.Right, local.Y)),
            source.Coordinates.LocalToWindow(new Point(local.X, local.Bottom)),
            source.Coordinates.LocalToWindow(new Point(local.Right, local.Bottom)),
        };
        var minX = corners.Min(p => p.X);
        var minY = corners.Min(p => p.Y);
        var maxX = corners.Max(p => p.X);
        var maxY = corners.Max(p => p.Y);
        var rootRect = new Rect(minX, minY, maxX - minX, maxY - minY);

        var scrolled = false;
        for (var ancestor = source.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is not IScrollViewport viewport)
                continue;

            var behavior = viewport.Behavior;
            var vertical = behavior.Orientation == ScrollOrientation.Vertical;

            // 摆放矩阵滞后于逻辑偏移时先扣除待摆放增量（上次摆放后的偏移变化），使连发两次 BringIntoView 也幂等。
            var pendingDelta = viewport.State.Offset - behavior.LastPlacedOffset;
            if (pendingDelta != 0f)
            {
                rootRect = vertical
                    ? new Rect(rootRect.X, rootRect.Y - pendingDelta, rootRect.Width, rootRect.Height)
                    : new Rect(rootRect.X - pendingDelta, rootRect.Y, rootRect.Width, rootRect.Height);
            }

            var localOrigin = ancestor.Coordinates.WindowToLocal(new Point(rootRect.X, rootRect.Y));
            if (localOrigin is null)
                continue;

            var localRect = new Rect(localOrigin.Value.X, localOrigin.Value.Y, rootRect.Width, rootRect.Height);
            var contentRect = vertical
                ? new Rect(localRect.X, localRect.Y + viewport.State.Offset, localRect.Width, localRect.Height)
                : new Rect(localRect.X + viewport.State.Offset, localRect.Y, localRect.Width, localRect.Height);

            var applied = behavior.BringIntoView(
                contentRect, vertical ? verticalAlignment : horizontalAlignment);
            if (applied == 0f)
                continue;

            scrolled = true;
            rootRect = vertical
                ? new Rect(rootRect.X, rootRect.Y - applied, rootRect.Width, rootRect.Height)
                : new Rect(rootRect.X - applied, rootRect.Y, rootRect.Width, rootRect.Height);
        }

        return scrolled;
    }

    /// <summary>
    /// 一次滚动增量的嵌套派发（对应 Compose ScrollableNode 的 dispatchRawDelta 骨架）：
    /// 连接前置消费 → 逻辑滚动（越界存续中经效果结算，否则钳界逻辑位移）→ 连接后置消费剩余。
    /// 返回总消费量。调用方（指针节点）以“消费非零即消费事件”沿用既有嵌套让位：部分消费的
    /// 事件剩余不传给外层（与既有到界交接粒度一致，见类文档适配说明）。
    /// </summary>
    internal float DispatchRawDelta(float delta, NestedScrollSource source)
    {
        var connection = Connection;
        var consumedPre = connection is null
            ? 0f
            : ClampConsumed(connection.OnPreScroll(delta, source), delta);
        var remaining = delta - consumedPre;

        var consumedChild = OverscrollEffect.CurrentOverscroll != 0f
            ? ApplyScrollInChain(remaining, source, IsOutermostSameAxisInChain())
            : PerformLogical(remaining);

        var leftover = remaining - consumedChild;
        var consumedPost = connection is null || leftover == 0f
            ? 0f
            : ClampConsumed(connection.OnPostScroll(consumedChild, leftover, source), leftover);

        return consumedPre + consumedChild + consumedPost;
    }

    /// <summary>祖先滚动行为链（最近在前）：沿 <see cref="ParentResolver"/> 上溯，弹窗屏障在解析器内已处理，防环。</summary>
    List<ScrollBehavior> AncestorBehaviors()
    {
        var result = new List<ScrollBehavior>();
        var seen = new HashSet<ScrollBehavior> { this };
        for (var ancestor = ParentResolver?.Invoke(); ancestor is not null && seen.Add(ancestor); ancestor = ancestor.ParentResolver?.Invoke())
            result.Add(ancestor);

        return result;
    }

    /// <summary>
    /// 链式派发一次滚动增量（对标 Compose performScroll 的祖先派发次序）：
    /// 前置由外向内——最外层祖先的连接先有消费机会（折叠头类场景），逐层递减可用量；
    /// 本容器经 <see cref="DispatchRawDelta"/> 滚动；后置由内向外——每层祖先先连接后置、后自身逻辑滚动消化剩余（对标祖先连接的 onPostScroll 转发到自身 performRawScroll）。
    /// 供拖动与滚轮直落路径（整数格即时截、触控板分数增量）使用；滚轮速度续行尾步仍走本容器派发（触底剩余速度吃掉，后续滚轮事件自然向上路由）。
    /// 传 <paramref name="change"/> 时在入口标记已链处理，祖先追踪器据此跳过重复驱动。
    /// </summary>
    internal float DispatchChainDelta(float delta, NestedScrollSource source, PointerInputChange? change = null)
    {
        if (change is not null)
            change.ScrollChainHandled = true;

        var ancestors = AncestorBehaviors();
        var consumed = 0f;
        var remaining = delta;

        for (var i = ancestors.Count - 1; i >= 0 && remaining != 0f; i--)
        {
            var pre = ancestors[i].Connection is { } connection
                ? ClampConsumed(connection.OnPreScroll(remaining, source), remaining)
                : 0f;
            consumed += pre;
            remaining -= pre;
        }

        // 反向释放前置：链上唯一的越界存量（无论在哪一级持有）先反向释放再逻辑滚动。
        // 否则内层逻辑滚动先吃掉全部反向增量，外层回弹量被冻结（松手后又突然弹回，
        // 或继续同向拖时内外两层一起回弹）。
        if (remaining != 0f)
        {
            ScrollBehavior? holder = null;
            if (OverscrollEffect.CurrentOverscroll != 0f &&
                Math.Sign(OverscrollEffect.CurrentOverscroll) != Math.Sign(remaining))
            {
                holder = this;
            }
            else
            {
                foreach (var ancestor in ancestors)
                {
                    // 只释放同轴祖先持有的回弹：横向拖动不得用其增量去释放纵向祖先的回弹存量
                    //（Pager 横滑时纵向页面回弹莫名变化即源于此——跨轴祖先的回弹归其自身手势结算）。
                    if (ancestor.Orientation != Orientation)
                        continue;

                    var amount = ancestor.OverscrollEffect.CurrentOverscroll;
                    if (amount != 0f && Math.Sign(amount) != Math.Sign(remaining))
                    {
                        holder = ancestor;
                        break;
                    }
                }
            }

            if (holder is not null)
            {
                var release = Math.Min(
                    Math.Abs(remaining), Math.Abs(holder.OverscrollEffect.CurrentOverscroll));
                var released = holder.ApplyScroll(
                    Math.Sign(remaining) * release, NestedScrollSource.Fling);
                consumed += released;
                remaining -= released;
            }
        }

        var ownConsumed = DispatchRawDelta(remaining, source);
        consumed += ownConsumed;
        remaining -= ownConsumed;

        foreach (var ancestor in ancestors)
        {
            if (remaining == 0f)
                break;

            var post = ancestor.Connection is { } connection
                ? ClampConsumed(connection.OnPostScroll(consumed, remaining, source), remaining)
                : 0f;
            consumed += post;
            remaining -= post;
            if (remaining == 0f)
                break;

            // 跨轴祖先不参与逻辑/回弹结算（其连接后置机会已在上方给过）：本轴剩余量不得
            // 按数值落到另一轴容器的偏移上（横滑 Pager 带动纵向页面滚动即源于此）。
            if (ancestor.Orientation != Orientation)
                continue;

            var outermost = true;
            for (var j = ancestors.IndexOf(ancestor) + 1; j < ancestors.Count; j++)
            {
                if (ancestors[j].Orientation == ancestor.Orientation)
                {
                    outermost = false;
                    break;
                }
            }

            var scrolled = ancestor.OverscrollEffect.CurrentOverscroll != 0f
                ? ancestor.ApplyScrollInChain(remaining, source, outermost)
                : ancestor.PerformLogical(remaining);
            consumed += scrolled;
            remaining -= scrolled;
        }

        return consumed;
    }

    /// <summary>
    /// 滚轮逻辑滚动：鼠标整数格走速度脉冲（即时一截+衰减续行，连滚叠加）、触控板分数经效果直落；
    /// 直落部分（分数增量、整数格即时截）经祖先链式派发，已在边界时整数格不消费（事件留给外层容器），
    /// 分数增量由效果吃成回弹（停滚后自动收回）。<paramref name="change"/> 供链式派发标记已处理（防祖先追踪器重复驱动）。
    /// </summary>
    internal virtual bool ScrollByWheel(float deltaPixels, bool animate, PointerInputChange? change = null)
    {
        if (State is LazyListState lazy)
            lazy.PendingScrollToItem = null;

        if (Diag.Scroll.IsEnabled(DiagLevel.Verbose))
        {
            Diag.Scroll.LogVerbose(
                "wheel-in delta={Delta:0.0} animate={Animate} off={Offset:0} amt={Overscroll:0}",
                deltaPixels, animate, State.Offset, OverscrollEffect.CurrentOverscroll);
        }

        CancelFling();

        var amountAtEntry = OverscrollEffect.CurrentOverscroll;

        if (!animate || State.Animatable.BoundClock is null)
        {
            // 越界存续中：增量经效果结算（释放/累积）；否则只做逻辑位移（越界深度留给 Final 趟）。
            // 两条路径统一经祖先链式派发（无祖先/无连接时行为与旧本容器派发一致）。
            if (amountAtEntry != 0f)
            {
                var consumed = DispatchChainDelta(deltaPixels, NestedScrollSource.Wheel, change);
                if (OverscrollEffect.CurrentOverscroll != 0f)
                    ScheduleOverscrollReturn();

                return consumed != 0f;
            }

            return DispatchChainDelta(deltaPixels, NestedScrollSource.Wheel, change) != 0f;
        }
        if (amountAtEntry != 0f)
        {
            // 越界存续中的整数格：只允许反向释放（经效果结算），同向外推不继续回弹、留给外层。
            if (Math.Sign(deltaPixels) == Math.Sign(amountAtEntry))
                return false;

            return DispatchChainDelta(deltaPixels, NestedScrollSource.Wheel, change) != 0f;
        }

        // 鼠标整数格：速度脉冲模型（WinUI ScrollView 的 AddScrollVelocity 同款）——
        // 先即时落一截（消除迟钝感），剩余行程转速度脉冲由衰减回路续行；连滚时脉冲叠加、速度连续，不断帧。
        var logicalDelta = Math.Clamp(State.Offset + deltaPixels, 0f, State.MaxValue) - State.Offset;
        if (logicalDelta == 0f)
            return false; // 已在边界：整数格不回弹，事件留给外层

        var immediate = logicalDelta * 0.35f;
        // 即时一截经祖先链式派发（此前直调 PerformLogical：整数格完全绕过连接，拦截连接挡不住滚轮）。
        var consumedImmediate = DispatchChainDelta(immediate, NestedScrollSource.Wheel, change);
        _wheelVelocity = Math.Clamp(
            _wheelVelocity + (logicalDelta - immediate) / WheelTauSeconds,
            -20000f, 20000f);
        if (Diag.Scroll.IsEnabled(DiagLevel.Verbose))
        {
            Diag.Scroll.LogVerbose(
                "wheel delta={Delta:0} logical={Logical:0} imm={Immediate:0} vel={Velocity:0} off={Offset:0}",
                deltaPixels, logicalDelta, immediate, _wheelVelocity, State.Offset);
        }

        EnsureWheelLoop();
        return consumedImmediate != 0f || _wheelVelocity != 0f;
    }

    void EnsureWheelLoop()
    {
        if (_wheelLoopStop is not null)
            return;

        var stop = new CancellationTokenSource();
        _wheelLoopStop = stop;
        State.ExternalAnimationActive = true;
        _ = WheelLoopAsync(stop.Token);
    }

    async Task WheelLoopAsync(CancellationToken cancellationToken)
    {
        var clock = State.Animatable.BoundClock;
        if (clock is null)
            return;

        try
        {
            var last = await clock.WithFrameNanos(time => time, cancellationToken);
            while (_wheelVelocity != 0f)
            {
                var now = await clock.WithFrameNanos(time => time, cancellationToken);
                var dt = (now - last) / 1_000_000_000f;
                last = now;
                if (dt <= 0f)
                    continue;

                // 解析积分步长（非 v·dt 左端点近似，后者会系统性高估总行程 ~dt/τ 量级）。
                var decay = MathF.Exp(-dt / WheelTauSeconds);
                var step = _wheelVelocity * WheelTauSeconds * (1f - decay);
                // 续行步同样经嵌套连接（拦截连接逐帧吃下时子项不动、速度自然衰减走完）。
                var applied = DispatchRawDelta(step, NestedScrollSource.Wheel);
                if (Diag.Scroll.IsEnabled(DiagLevel.Verbose))
                {
                    Diag.Scroll.LogVerbose(
                        "wloop dt={DtMs:0.0}ms step={Step:0.0} applied={Applied:0.0} vel={Velocity:0} off={Offset:0}",
                        dt * 1000, step, applied, _wheelVelocity, State.Offset);
                }
                if (applied == 0f && Math.Sign(step) == Math.Sign(_wheelVelocity))
                {
                    // 顶住边界：速度清零（整数格无回弹，立即停住）。
                    _wheelVelocity = 0f;
                    break;
                }

                _wheelVelocity *= decay;
                if (Math.Abs(_wheelVelocity) < 5f)
                    _wheelVelocity = 0f;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _wheelLoopStop = null;
            State.ExternalAnimationActive = false;
            _wheelVelocity = 0f;
        }
    }

    /// <summary>停掉在途的滚轮/回弹动画（拖动按下时调用）；逻辑位与越界量各自停在原地。
    /// clearPending=false 时不取消虚拟列表未决定位请求（内嵌量测分支停自身动画须保留它给排列委托）。</summary>
    internal void CancelWheelAnimation(bool clearPending = true)
    {
        _wheelVelocity = 0f;
        _wheelLoopStop?.Cancel();
        _overscrollIdleStop?.Cancel();
        State.Animatable.Stop();
        OverscrollEffect.CancelAnimations();
        if (clearPending && State is LazyListState lazy)
            lazy.PendingScrollToItem = null;
    }

    /// <summary>
    /// 越界回弹（Final 趟，路径中无更深滚动容器时由最内层调用）：事件增量已在 Main 趟尝试逻辑滚动且未生效，
    /// performScroll 不再重复（回 0），剩余量按来源经效果累积成回弹；滚轮来源另行安排停滚收回。
    /// </summary>
    internal bool TryApplyOverscroll(float deltaPixels, NestedScrollSource source)
    {
        // 回弹只归链顶同轴容器：链上还有同朝向祖先时本级不吃回弹（内外都到头时外层回弹，
        // 内层到头而外层可滚时剩余量已在 Main 趟交给外层逻辑滚动）。
        if (!IsOutermostSameAxisInChain())
            return false;

        var beyond = OverscrollEffect.CurrentOverscroll != 0f ||
            (deltaPixels > 0f && State.Offset >= State.MaxValue) ||
            (deltaPixels < 0f && State.Offset <= 0f);
        if (!beyond)
            return false;

        var consumed = OverscrollEffect.ApplyToScroll(deltaPixels, source, ContainerAxis, _ => 0f);
        if (consumed == 0f)
            return false;

        if (source == NestedScrollSource.Wheel)
            ScheduleOverscrollReturn();

        return true;
    }

    void ScheduleOverscrollReturn()
    {
        _overscrollGeneration++;
        _overscrollIdleStop?.Cancel();
        _overscrollIdleStop?.Dispose();

        var clock = State.Animatable.BoundClock;
        if (clock is null)
            return;

        var stop = new CancellationTokenSource();
        _overscrollIdleStop = stop;
        _ = ReturnOverscrollWhenIdleAsync(_overscrollGeneration, clock, stop.Token);
    }

    async Task ReturnOverscrollWhenIdleAsync(int generation, MonotonicFrameClock clock, CancellationToken cancellationToken)
    {
        try
        {
            var start = await clock.WithFrameNanos(time => time, cancellationToken);
            while (true)
            {
                var now = await clock.WithFrameNanos(time => time, cancellationToken);
                if (generation != _overscrollGeneration)
                    return;
                if (now - start >= OverscrollIdleNanos)
                    break;
            }

            if (generation == _overscrollGeneration)
                OverscrollEffect.AnimateBack();
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal virtual void CancelFling()
    {
        _flingStop?.Cancel();
        _flingStop?.Dispose();
        _flingStop = null;
    }

    /// <summary>
    /// 松手（Compose 的 applyToFling 信号位）：连接在前后包裹——前置先行消费速度、飞行派发后
    /// 后置消费被边界截断的剩余速度（在 <see cref="StartLogicalFling"/> 的剩余量变换点统一生效）；
    /// 越界存续中先过效果（逻辑飞行由 performFling 执行、剩余速度吸收为回弹初速，未吸收的剩余再链式上传父级）；
    /// 界内时按指数衰减飞行（投影距离 v·τ 与旧 Tween 一致，落点不变；被边界截断的剩余速度在飞行结束后上传父级，
    /// 无父级时由效果吸收成一次回弹脉冲）。零速且无越界存量时直接返回（不取消在途飞行，见核心注释）。
    /// </summary>
    internal void BeginFling(float offsetVelocityPxPerSec)
    {
        var connection = Connection;
        if (connection is null || offsetVelocityPxPerSec == 0f)
        {
            BeginFlingCore(offsetVelocityPxPerSec, leftoverTransform: null);
            return;
        }

        var consumedPre = ClampConsumed(
            connection.OnPreFling(offsetVelocityPxPerSec), offsetVelocityPxPerSec);
        var remaining = offsetVelocityPxPerSec - consumedPre;
        BeginFlingCore(remaining, leftover =>
        {
            var consumedPost = ClampConsumed(
                connection.OnPostFling(remaining - leftover, leftover), leftover);
            return leftover - consumedPost;
        });
    }

    /// <summary>飞行核心（连接前置已扣减时以剩余速度调用；子类可重写替换飞行策略，如分页吸附）；leftoverTransform 在剩余速度确定时变换之（连接后置在此生效），null 表示不变换、照旧链上传。</summary>
    internal virtual void BeginFlingCore(float offsetVelocityPxPerSec, Func<float, float>? leftoverTransform)
    {
        if (OverscrollEffect.CurrentOverscroll != 0f)
        {
            if (NearestSameAxisAncestor() is not null)
            {
                // 有同轴父级链：剩余速度只上传、不在本级吸收为回弹（回弹只在链顶端出现一次，
                // 否则内外两层同时回弹）；本级已有存量零速收回。跨轴祖先不算父级（见 ChainToParent）。
                var chainedLeftover = StartLogicalFling(
                    offsetVelocityPxPerSec, chainOnComplete: false, leftoverTransform: null);
                OverscrollEffect.AnimateBack();
                ChainToParent(leftoverTransform?.Invoke(chainedLeftover) ?? chainedLeftover);
                return;
            }

            float leftover = 0f;
            OverscrollEffect.ApplyToFling(offsetVelocityPxPerSec, v =>
            {
                leftover = StartLogicalFling(v, chainOnComplete: false, leftoverTransform: null);
                return v - leftover;
            });
            ChainToParent(leftoverTransform?.Invoke(leftover) ?? leftover);
            return;
        }

        // 零速直接返回（不取消任何在途飞行：可能是内层刚链上来的飞行，
        // 外层 Release 的零速调用不该把它误杀；真正的接管取消由 Press 负责）。
        if (offsetVelocityPxPerSec == 0f)
            return;

        StartLogicalFling(offsetVelocityPxPerSec, chainOnComplete: true, leftoverTransform);
    }

    /// <summary>
    /// 逻辑衰减飞行：返回被边界截断的剩余速度（同向连续）；chainOnComplete 时完成后链式上传/回弹吸收，
    /// 此时先把剩余量过 leftoverTransform（连接后置消费在此扣除）再传给链/在途飞行收尾。
    /// </summary>
    float StartLogicalFling(float velocity, bool chainOnComplete, Func<float, float>? leftoverTransform = null)
    {
        CancelFling();
        if (velocity == 0f)
            return 0f;

        var start = State.Offset;
        const float tau = 0.25f;
        var projected = start + velocity * tau;
        var target = Math.Clamp(projected, 0f, State.MaxValue);
        var distance = Math.Abs(target - start);
        if (distance < 1f)
        {
            // 已贴在边界且速度指向界外：投影全额成为余量。
            if (chainOnComplete)
                ChainToParent(leftoverTransform?.Invoke(velocity) ?? velocity);
            return velocity;
        }

        var leftoverVelocity = 0f;
        if (target != projected)
        {
            // 衰减模型：到达边界时剩余速度 = v·(1 − 已飞距离/总投影距离)，同向连续。
            var totalDistance = Math.Abs(velocity) * tau;
            leftoverVelocity = velocity * (1f - distance / totalDistance);
        }

        var chainLeftover = leftoverTransform?.Invoke(leftoverVelocity) ?? leftoverVelocity;

        if (State.Animatable.BoundClock is null)
        {
            State.ScrollTo(target);
            if (chainOnComplete)
                ChainToParent(chainLeftover);
            return leftoverVelocity;
        }

        var stop = new CancellationTokenSource();
        _flingStop = stop;
        _ = FlingAsync(target, chainOnComplete ? chainLeftover : 0f, velocity, stop.Token);
        return leftoverVelocity;
    }

    /// <summary>最近的同轴滚动祖先（沿 ParentResolver 上溯，跳过跨轴容器，防环）。</summary>
    internal ScrollBehavior? NearestSameAxisAncestor()
    {
        var seen = new HashSet<ScrollBehavior> { this };
        for (var ancestor = ParentResolver?.Invoke(); ancestor is not null && seen.Add(ancestor); ancestor = ancestor.ParentResolver?.Invoke())
        {
            if (ancestor.Orientation == Orientation)
                return ancestor;
        }

        return null;
    }

    internal void ChainToParent(float leftoverVelocity)
    {
        if (leftoverVelocity == 0f)
            return;

        // 飞行余量只传给同轴祖先：Pager 横向飞行的剩余速度不得让纵向页面跟着飞
        //（此前按数值直传最近祖先，横滑到页缘后纵向滚动器被带飞）。
        var parent = NearestSameAxisAncestor();
        if (parent is not null)
            parent.BeginFling(leftoverVelocity);
        else
            OverscrollEffect.ApplyToFling(leftoverVelocity, _ => 0f);
    }

    async Task FlingAsync(float target, float leftoverVelocity, float initialVelocity, CancellationToken cancellationToken)
    {
        try
        {
            // 松手速度显式传入（拖动直写后动画值速度为 0，衰减曲线以此为初速）。
            await State.Animatable.AnimateTo(
                target, DecaySpec, cancellationToken: cancellationToken, initialVelocity: initialVelocity);
        }
        catch (OperationCanceledException)
        {
            // 新拖动或新飞行取代，正常结束（取消的飞行不接续余量）。
            return;
        }

        ChainToParent(leftoverVelocity);
    }

    /// <summary>
    /// 测量期钳制（内容缩水/总量重估时）：逻辑偏移钳回界内；
    /// 越界展示量由效果持有（下次结算/弹簧收0时自然归位），测量不打断。
    /// </summary>
    internal void ClampOffset()
    {
        var clamped = Math.Clamp(State.Offset, 0f, State.MaxValue);
        if (clamped != State.Offset)
            State.Animatable.SnapTo(clamped);
    }
}

/// <summary>
/// 滚动拖动追踪器（纯状态对象）：拖动跟随——按下记录起点，移动按轴向增量滚动并估速，
/// 松手按速度交接惯性飞行（或越界弹簧收尾）；滚轮滚动——同一 Main 趟逻辑滚动；
/// 移动/滚轮的越界回弹在 Final 趟经效果装饰结算（链顶同轴容器吃下剩余量）。
/// 嵌套规则：按下内外两层都登记；移动实际滚了才消费（内层先行），到顶不消费留给外层；
/// 全部滚不动时回弹只归链顶同轴容器一层（内层到头而外层可滚时外层继续逻辑滚动、内层不回弹；
/// 内外都到头时外层回弹；反向增量先释放链上唯一的回弹存量再逻辑滚动）。
/// 事件经通用 <see cref="PointerHandlerModifierNode"/> 转发至此（宿主节点由针脚闭包捕获）。
/// </summary>
internal sealed class ScrollDragTracker
{
    private readonly ScrollBehavior _behavior;

    private bool _dragging;
    private long _trackedId;
    private float _lastAxisPos;

    // 松手速度样本环（对标 Compose VelocityTracker1D）：按下与每次实际滚动的移动各记一帧
    // (时间, 轴向位置)，松手时再补一帧；速度只从最近 100ms 窗口内、间隔不超过 40ms 的
    // 连续样本估算——静止久了中间出现大间隔即断点，速度归零，不再拿停留前的旧速度起飞。
    private const int VelocityHistorySize = 20;
    private const long VelocityHorizonNanos = 100_000_000;
    private const long VelocityAssumeStoppedNanos = 40_000_000;

    private readonly long[] _sampleTimes = new long[VelocityHistorySize];
    private readonly float[] _samplePositions = new float[VelocityHistorySize];
    private int _sampleIndex = -1;
    private int _sampleCount;

    /// <summary>触摸/笔拖动的滑动阈值（像素，距按下点的累计轴向位移；鼠标不设阈值——桌面鼠标拖动即时跟手）。</summary>
    private const float TouchSlopPx = 18f;

    private float _accumulatedAxisDelta;
    private bool _slopExceeded;

    internal ScrollDragTracker(ScrollBehavior behavior)
    {
        _behavior = behavior ?? throw new ArgumentNullException(nameof(behavior));
    }

    /// <summary>
    /// 宿主是否在某个 PopupNode 子树内：弹窗内的滚动不与宿主页面级联——
    /// 到界不再向外传（拖动转回弹、滚轮到界即止、飞行余量不跨界），外部普通嵌套维持让位老语义。
    /// </summary>
    static bool IsInsidePopup(Node host)
    {
        for (var p = host.Parent; p is not null; p = p.Parent)
        {
            if (p is PopupNode)
                return true;
        }

        return false;
    }

    /// <summary>沿父链找最近的滚动祖先行为（飞行余量链与祖先取消共用）；PopupNode 是屏障，不跨界上链。</summary>
    internal ScrollBehavior? ResolveParentBehavior(Node host)
    {
        for (var p = host.Parent; p is not null; p = p.Parent)
        {
            if (p is PopupNode)
                return null;

            if (p is IScrollViewport viewport)
                return viewport.Behavior;
        }

        return null;
    }

    /// <summary>停掉所有祖先滚动器的在途飞行/滚轮/回弹（内层被抓起时祖先不许继续在其下方滑动）；不跨 PopupNode 界。</summary>
    void CancelAncestorScrolling(Node host)
    {
        for (var p = host.Parent; p is not null; p = p.Parent)
        {
            if (p is PopupNode)
                return;

            if (p is IScrollViewport viewport)
            {
                viewport.Behavior.CancelFling();
                viewport.Behavior.CancelWheelAnimation();
            }
        }
    }

    internal void OnPointer(Node host, PointerInputModifierNode selfNode, PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pointerEvent.Changes.Count == 0)
            return;

        var change = pointerEvent.Changes[0];

        // 越界回弹：Main 趟逻辑让位（内→外）全部滚不动时，Final 趟（外→内）由链顶同轴容器的效果吃下
        // （TryApplyOverscroll 内按祖先链守卫：内层到头不回弹、内外都到头外层回弹，全链只有一个回弹）。
        // BeginFling/停滚收回收尾见行为层。
        if (pass == PointerEventPass.Final)
        {
            if (change.IsConsumed)
                return;

            var vertical = _behavior.Orientation == ScrollOrientation.Vertical;
            if (pointerEvent.Type == PointerEventType.Move && _dragging && change.Id == _trackedId && _slopExceeded)
            {
                // 回弹增量同样用根坐标差：本地坐标在滚动后漂移（Main 趟已滚过时本地增量会被节点位移抵消）。
                var curRoot = host.Coordinates.LocalToWindow(change.Position);
                var prevRoot = host.Coordinates.LocalToWindow(change.PreviousPosition);
                var axisChange = vertical ? curRoot.Y - prevRoot.Y : curRoot.X - prevRoot.X;
                if (_behavior.TryApplyOverscroll((float)-axisChange, NestedScrollSource.UserInput))
                {
                    // 回弹接管同样取消路径可点击压下（到界拖动不许松手误发点击）。
                    HitPathTracker.CurrentDispatch?.CancelClickablePresses();
                    change.Consume();
                }
            }
            else if (pointerEvent.Type == PointerEventType.Scroll)
            {
                var notchDelta = WheelAxisDelta(pointerEvent, change);
                // 鼠标整数格不吃回弹（只有触控板分数增量/拖动才回弹）；整数格到界直接停住。
                var isNotch = Math.Abs(notchDelta) >= 1 && notchDelta == Math.Round(notchDelta);
                if (!isNotch && notchDelta != 0 &&
                    _behavior.TryApplyOverscroll(
                        (float)(-notchDelta * ScrollBehavior.WheelPixelsPerNotchValue),
                        NestedScrollSource.Wheel))
                {
                    change.Consume();
                }
            }

            return;
        }

        if (pass != PointerEventPass.Main)
            return;

        // 轴向位置一律用根坐标（本地坐标在祖先/自身滚动后漂移）：用本地坐标算拖动增量时，
        // 内容跟手移动的部分会被误判为手指没动，隔一格 delta=0、行程只剩一半
        //（嵌套拖动不可滚内层时外层行程远小于拖拽行程即源于此）。
        // 本地位置往返根坐标的常量偏移（入口修饰器偏移）在作差时抵消，不影响增量与速度。
        var rootPoint = host.Coordinates.LocalToWindow(change.Position);
        var axisPos = _behavior.Orientation == ScrollOrientation.Vertical
            ? (float)rootPoint.Y
            : (float)rootPoint.X;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Press:
                // 次键（右键）不启动拖拽滚动（仅菜单唤起归 ContextMenu 一类处理器；次键专有判定同 Clickable）。
                if (pointerEvent.Buttons.HasFlag(PointerButtons.Secondary) &&
                    !pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    break;

                // 不看消费标记：嵌套时内外都要登记起点，后续交接靠 Move 的实际滚动与否决定。
                _dragging = true;
                _trackedId = change.Id;
                _lastAxisPos = axisPos;
                ResetVelocitySamples();
                AddVelocitySample(change.TimestampNanos, axisPos);
                _accumulatedAxisDelta = 0;
                _slopExceeded = change.Kind == PointerKind.Mouse;
                _behavior.CancelFling();
                _behavior.CancelWheelAnimation();
                CancelAncestorScrolling(host);
                change.Consume();
                break;

            case PointerEventType.Move:
                if (!_dragging || change.Id != _trackedId)
                    break;

                var delta = axisPos - _lastAxisPos;
                _lastAxisPos = axisPos;

                if (!_slopExceeded)
                    _accumulatedAxisDelta += delta;

                // 内层已消费这次移动（或内层链式派发已跑完整条祖先链）：只保持跟踪（位置与阈值累计已更新，不跳变），不滚动、不更新松手速度。
                if (change.IsConsumed || change.ScrollChainHandled)
                    break;

                if (!_slopExceeded)
                {
                    // 未过滑动阈值的触摸移动不滚动也不消费（点击仍可由内层控件受理）；越过阈值时只滚超额部分。
                    if (Math.Abs(_accumulatedAxisDelta) <= TouchSlopPx)
                    {
                        break;
                    }

                    _slopExceeded = true;
                    delta = _accumulatedAxisDelta - Math.Sign(_accumulatedAxisDelta) * TouchSlopPx;
                }

                // 链式派发（祖先连接前置机会 + 本容器 + 祖先消化剩余）；标记已链处理，祖先追踪器本帧跳过重复驱动。
                var applied = _behavior.DispatchChainDelta(-delta, NestedScrollSource.UserInput, change);
                AddVelocitySample(change.TimestampNanos, axisPos);

                // 实际滚了才消费；到顶滚不动把事件留给 Final 趟回弹（链已跑完，祖先追踪器不再重复接手）。
                if (applied != 0f)
                {
                    // 滚动接管：取消捕获路径的可点击压下，松手不再误发点击（本地坐标跟手恒界内，Clickable 自身分不出拖动）。
                    HitPathTracker.CurrentDispatch?.CancelClickablePresses();
                    change.Consume();
                }
                else if (IsInsidePopup(host))
                {
                    // 弹窗内到界：剩余增量在本窗内结算为回弹并消费，不穿透宿主页面
                    //（外部普通嵌套仍走“未消费→外层接住、Final 回弹归最内层”的老路径）。
                    if (_behavior.TryApplyOverscroll((float)-delta, NestedScrollSource.UserInput))
                        HitPathTracker.CurrentDispatch?.CancelClickablePresses();
                    change.Consume();
                }

                break;

            case PointerEventType.Scroll:
                // 内层已消费时外层不再重复滚；内层链式派发已跑完时祖先追踪器同样跳过；本容器滚不动（到顶）时不消费，外层在同一趟接住。
                if (change.IsConsumed || change.ScrollChainHandled)
                    break;

                var notchDelta = WheelAxisDelta(pointerEvent, change);
                if (notchDelta == 0)
                    break;

                // Avalonia 的 PointerType 分不出触摸板（统一报 Mouse）：棘轮鼠标发整数格、
                // 触控板发分数增量。整数格走动画补间、分数增量直接落点跟手——动画追连续小增量只会拖尾。
                var animate = Math.Abs(notchDelta) >= 1 && notchDelta == Math.Round(notchDelta);
                if (_behavior.ScrollByWheel((float)(-notchDelta * ScrollBehavior.WheelPixelsPerNotchValue), animate, change))
                {
                    change.Consume();
                    CancelAncestorScrolling(host);
                }
                else if (IsInsidePopup(host))
                {
                    // 弹窗内滚轮到界：不穿透宿主页面（整数格无回弹、分数增量已由效果吃下）。
                    change.Consume();
                }
                break;

            case PointerEventType.Release:
                if (_dragging && change.Id == _trackedId)
                {
                    _dragging = false;
                    _accumulatedAxisDelta = 0;
                    _slopExceeded = false;
                    _behavior.BeginFling(-CalculateReleaseVelocity(change.TimestampNanos, axisPos));
                }

                break;

            case PointerEventType.Cancel:
                _dragging = false;
                _accumulatedAxisDelta = 0;
                _slopExceeded = false;
                break;
        }
    }

    internal void OnPointerCancelled() => _dragging = false;

    /// <summary>
    /// 滚轮在本容器的轴向增量：按住 Shift 时与 WinUI 惯例一致交换轴向
    ///（竖直容器的 Shift+滚轮读横向增量——通常为 0 而不消费，事件留给横向容器；横向容器读竖直增量）。
    /// </summary>
    float WheelAxisDelta(PointerEvent pointerEvent, PointerInputChange change)
    {
        var vertical = _behavior.Orientation == ScrollOrientation.Vertical;
        if ((pointerEvent.KeyboardModifiers & KeyboardModifiers.Shift) != 0)
            return vertical ? (float)change.ScrollDelta.X : (float)change.ScrollDelta.Y;

        return vertical ? (float)change.ScrollDelta.Y : (float)change.ScrollDelta.X;
    }

    void ResetVelocitySamples()
    {
        _sampleIndex = -1;
        _sampleCount = 0;
    }

    void AddVelocitySample(long timestampNanos, float axisPosition)
    {
        _sampleIndex = (_sampleIndex + 1) % VelocityHistorySize;
        _sampleTimes[_sampleIndex] = timestampNanos;
        _samplePositions[_sampleIndex] = axisPosition;
        if (_sampleCount < VelocityHistorySize)
            _sampleCount++;
    }

    /// <summary>
    /// 松手速度（手指轴向，px/s）：先补松手帧样本，再按 Compose VelocityTracker1D 口径估算——
    /// 从最新样本回溯收集，年龄超过 100ms 或与前一帧间隔超过 40ms 即截断（间隔大 = 已停稳的
    /// 证据，样本不足 2 帧直接归零）；速度本体用 Impulse 策略（动能加权，近期段权重更高）。
    /// </summary>
    float CalculateReleaseVelocity(long releaseTimestampNanos, float releaseAxisPosition)
    {
        AddVelocitySample(releaseTimestampNanos, releaseAxisPosition);
        if (_sampleCount < 2)
            return 0f;

        var newestTime = _sampleTimes[_sampleIndex];
        var dataPoints = new float[VelocityHistorySize];
        var times = new float[VelocityHistorySize];
        var sampleCount = 0;
        var index = _sampleIndex;
        var previousTime = newestTime;
        for (var examined = 0; examined < _sampleCount; examined++)
        {
            var time = _sampleTimes[index];
            var ageNanos = newestTime - time;
            var deltaNanos = Math.Abs(time - previousTime);
            previousTime = time;
            if (ageNanos > VelocityHorizonNanos || deltaNanos > VelocityAssumeStoppedNanos)
                break;

            dataPoints[sampleCount] = _samplePositions[index];
            times[sampleCount] = -ageNanos / 1_000_000f;
            sampleCount++;
            index = (index + VelocityHistorySize - 1) % VelocityHistorySize;
        }

        if (sampleCount < 2)
            return 0f;

        return CalculateImpulseVelocity(dataPoints, times, sampleCount) * 1000f;
    }

    /// <summary>Compose calculateImpulseVelocity 的非差分（绝对位置）口径，输入为最新在前、时间以毫秒计且原点在最新帧。</summary>
    static float CalculateImpulseVelocity(float[] dataPoints, float[] time, int sampleCount)
    {
        var work = 0f;
        var start = sampleCount - 1;
        var nextTime = time[start];
        for (var i = start; i >= 1; i--)
        {
            var currentTime = nextTime;
            nextTime = time[i - 1];
            if (currentTime == nextTime)
                continue;

            var dataDelta = dataPoints[i] - dataPoints[i - 1];
            var vCurr = dataDelta / (currentTime - nextTime);
            var vPrev = KineticEnergyToVelocity(work);
            work += (vCurr - vPrev) * Math.Abs(vCurr);
            if (i == start)
                work *= 0.5f;
        }

        return KineticEnergyToVelocity(work);
    }

    static float KineticEnergyToVelocity(float kineticEnergy) =>
        Math.Sign(kineticEnergy) * MathF.Sqrt(2f * Math.Abs(kineticEnergy));
}

/// <summary>
/// 滚动容器统一针脚（组装层）：指针拖动/滚轮（通用处理器→追踪器）、越界发光（通用绘制节点的内容后委托）、
/// 键盘滚动（通用键盘处理器→行为对象）三件一次接齐；五种滚动容器共用同一套接线。
/// </summary>
internal static class ScrollPins
{
    internal static void Attach(Node host, ScrollBehavior behavior)
    {
        var tracker = new ScrollDragTracker(behavior);
        behavior.ParentResolver = () => tracker.ResolveParentBehavior(host);

        PointerHandlerModifierNode? handler = null;
        handler = new PointerHandlerModifierNode
        {
            Handler = (pointerEvent, pass, size) => tracker.OnPointer(host, handler!, pointerEvent, pass, size),
            Cancelled = tracker.OnPointerCancelled,
        };

        host.Modifiers.AddPinned(handler);
        host.Modifiers.AddPinned(new CustomDrawModifierNode
        {
            DrawAfterAction = scope => DrawGlow(behavior, scope),
        });
        host.Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = behavior.OnKey });
    }

    /// <summary>
    /// 越界发光绘制（对应 Android EdgeEffect 的 glow）：在内容之后（叠层）于越界端画 24px 渐变带，
    /// 不透明度随越界展示量线性缩放（48px 满）。方向：竖直时负越界在顶边、正越界在底边，横向同理左右。
    /// </summary>
    static void DrawGlow(ScrollBehavior behavior, DrawScope scope)
    {
        const double glowHeightPx = 24;
        const double fullGlowPx = 48;
        const double maxAlpha = 0.35;

        if (!behavior.OverscrollGlowEnabled)
            return;

        var overscroll = behavior.OverscrollDisplay;
        if (overscroll == 0f)
            return;

        var bounds = scope.SpaceBounds;
        var vertical = behavior.Orientation == ScrollOrientation.Vertical;
        var alpha = (byte)Math.Round(255 * maxAlpha * Math.Min(1d, Math.Abs(overscroll) / fullGlowPx));
        if (alpha == 0)
            return;

        // 发光色跟主题主文本色（Dark 白 / Light 黑）：浅色下白光看不见，黑光等效为边缘阴影。
        var glowRgb = ThemeAmbient.Current.TextFillColorPrimary;
        var glow = Color.FromArgb(alpha, glowRgb.R, glowRgb.G, glowRgb.B);
        var transparent = Color.FromArgb(0, glowRgb.R, glowRgb.G, glowRgb.B);
        var radius = CornerRadius.Zero;

        if (vertical)
        {
            if (overscroll < 0)
            {
                var rect = new Rect(bounds.X, bounds.Y, bounds.Width, glowHeightPx);
                scope.Fill(rect, radius, Brush.LinearGradient(
                    new[] { glow, transparent },
                    start: new Point(rect.Width / 2, 0),
                    end: new Point(rect.Width / 2, rect.Height)));
            }
            else
            {
                // 最强色在起点（带底边=越界边沿）、向内容侧淡出——与顶边支对称（色标不可反，
                // 反了发光最强处落在带顶边沿里侧，视觉上渐变画反）。
                var rect = new Rect(bounds.X, bounds.Bottom - glowHeightPx, bounds.Width, glowHeightPx);
                scope.Fill(rect, radius, Brush.LinearGradient(
                    new[] { glow, transparent },
                    start: new Point(rect.Width / 2, rect.Height),
                    end: new Point(rect.Width / 2, 0)));
            }
        }
        else
        {
            if (overscroll < 0)
            {
                var rect = new Rect(bounds.X, bounds.Y, glowHeightPx, bounds.Height);
                scope.Fill(rect, radius, Brush.LinearGradient(
                    new[] { glow, transparent },
                    start: new Point(0, rect.Height / 2),
                    end: new Point(rect.Width, rect.Height / 2)));
            }
            else
            {
                var rect = new Rect(bounds.Right - glowHeightPx, bounds.Y, glowHeightPx, bounds.Height);
                scope.Fill(rect, radius, Brush.LinearGradient(
                    new[] { glow, transparent },
                    start: new Point(rect.Width, rect.Height / 2),
                    end: new Point(0, rect.Height / 2)));
            }
        }
    }
}

/// <summary>滚动容器的语义接线共享逻辑：按当前朝向设置轴范围与滚动动作（换朝向时刷新，另一轴置空）。</summary>
internal static class ScrollSemantics
{
    internal static void Refresh(Semantics semantics, ScrollBehavior behavior)
    {
        var range = new ScrollAxisRange(() => behavior.State.Offset, () => behavior.State.MaxValue);
        if (behavior.Orientation == ScrollOrientation.Vertical)
        {
            semantics.HorizontalScrollAxisRange = null;
            semantics.VerticalScrollAxisRange = range;
        }
        else
        {
            semantics.VerticalScrollAxisRange = null;
            semantics.HorizontalScrollAxisRange = range;
        }

        semantics.ScrollBy = (x, y) =>
        {
            var delta = behavior.Orientation == ScrollOrientation.Vertical ? y : x;
            return delta != 0f && behavior.LogicalScrollBy(delta) != 0f;
        };
    }
}

/// <summary>
/// 单子节点滚动容器（对应 Compose 的 <c>Modifier.verticalScroll</c>/<c>horizontalScroll</c>）：
/// 内容在滚动方向上以无限约束测量，自身尺寸钳制到父约束（视口），内容按负偏移摆放并裁剪到视口。
/// 偏移变化只失效摆放阶段（不重测内容）；拖动跟手，松手后按速度进入惯性飞行（帧时钟由宿主注入，
/// 未注入时惯性退化为直接落到预测位置）；滚轮同为组合的滚动行为（鼠标动画补间、触控板直通）；
/// 拖到/滚到边界继续推时按 <see cref="IOverscrollEffect"/> 回弹（默认弹簧效果，可显式关）。
/// </summary>
internal sealed class ScrollNode : Node, IScrollViewport
{
    private readonly ScrollBehavior _behavior;
    private readonly Semantics _semantics = new();

    public ScrollNode(
        ScrollState state,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        MonotonicFrameClock? clock = null,
        IOverscrollEffect? overscrollEffect = null,
        INestedScrollConnection? nestedScrollConnection = null)
        : base(NodeKind.Custom)
    {
        _behavior = new ScrollBehavior(state, orientation, clock, overscrollEffect)
        {
            Connection = nestedScrollConnection,
        };

        Modifiers.AddPinned(new Clip());
        ScrollPins.Attach(this, _behavior);
        // 滚动容器可点击聚焦（键盘滚动的落点），但不是 Tab 停靠点（WinUI ScrollViewer IsTabStop 默认关）：
        // 首个 Tab 应落到第一个真实控件上，而非这个无环的容器本身。
        Modifiers.AddPinned(new Focusable { IsTabStop = false });
        Modifiers.AddPinned(_semantics);
        ScrollSemantics.Refresh(_semantics, _behavior);
    }

    public ScrollState State
    {
        get => _behavior.State;
        internal set => _behavior.State = value;
    }

    public ScrollOrientation Orientation
    {
        get => _behavior.Orientation;
        internal set
        {
            _behavior.Orientation = value;
            ScrollSemantics.Refresh(_semantics, _behavior);
        }
    }

    /// <summary>横轴是否填满有界约束（默认 true：空白区进命中路径可拖；菜单面板等内容自适应宽场景设 false）。</summary>
    public bool FillCrossAxis { get; internal set; } = true;

    /// <summary>组合的滚动行为（同包节点与工厂接缝）。</summary>
    internal ScrollBehavior Behavior => _behavior;

    ScrollBehavior IScrollViewport.Behavior => _behavior;

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count != 1)
        {
            throw new InvalidOperationException(
                $"ScrollNode 需要恰好一个子节点（当前 {Children.Count} 个）。");
        }

        var content = Children[0];
        var contentConstraints = Orientation == ScrollOrientation.Vertical
            ? constraints with { MaxHeight = double.PositiveInfinity }
            : constraints with { MaxWidth = double.PositiveInfinity };

        var placeable = scope.Measure(content, contentConstraints);
        // 横轴填满有界约束（同虚拟列表）：否则空白区不在命中路径，拖动/滚轮落到外层。
        var measuredSize = placeable.MeasuredSize;
        var viewport = constraints.Constrain(new Size(
            Orientation == ScrollOrientation.Vertical
                ? (FillCrossAxis && !double.IsInfinity(constraints.MaxWidth) ? constraints.MaxWidth : measuredSize.Width)
                : measuredSize.Width,
            Orientation == ScrollOrientation.Vertical
                ? measuredSize.Height
                : (FillCrossAxis && !double.IsInfinity(constraints.MaxHeight) ? constraints.MaxHeight : measuredSize.Height)));

        _behavior.ContainerAxis = (float)AxisOf(viewport);
        State.MaxValue = Math.Max(0f, AxisOf(placeable.MeasuredSize) - AxisOf(viewport));
        _behavior.ClampOffset();

        return scope.Layout(viewport.Width, viewport.Height, s =>
        {
            // 排列尺寸为准：父级给的槽尺寸若与量测视口不同（拉伸），视口量由排列尺寸推导（WinUI ScrollViewer 语义）。
            var arrangeAxis = AxisOf(new Size(s.ParentWidth, s.ParentHeight));
            if (!arrangeAxis.Equals(_behavior.ContainerAxis))
            {
                _behavior.ContainerAxis = (float)arrangeAxis;
                State.MaxValue = Math.Max(0f, (float)(AxisOf(placeable.MeasuredSize) - arrangeAxis));
                _behavior.ClampOffset();
            }

            // 展示偏移 = 逻辑位 + 越界量（越界动画值独立，变化只失效摆放）。
            Behavior.LastPlacedOffset = State.Offset;
            var offset = State.Offset + Behavior.OverscrollDisplay;
            // FillCrossAxis 横轴按视口槽宽排列内容（否则内容列只按期望宽，拉伸对齐无槽可伸、
            // 空白区不进命中路径，与量测期视口取全宽的注释口径一致）。
            if (Orientation == ScrollOrientation.Vertical)
            {
                var w = FillCrossAxis && double.IsFinite(s.ParentWidth)
                    ? s.ParentWidth
                    : placeable.MeasuredSize.Width;
                s.Arrange(placeable, 0, -offset, new Size(w, placeable.MeasuredSize.Height));
            }
            else
            {
                var h = FillCrossAxis && double.IsFinite(s.ParentHeight)
                    ? s.ParentHeight
                    : placeable.MeasuredSize.Height;
                s.Arrange(placeable, -offset, 0, new Size(placeable.MeasuredSize.Width, h));
            }
        });
    }

    float AxisOf(Size size) => Orientation == ScrollOrientation.Vertical ? (float)size.Height : (float)size.Width;
}
