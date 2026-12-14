using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 滚动来源（对应 Compose 的 <c>NestedScrollSource</c>）：越界效果据此决定要不要把剩余量吃成回弹——
/// 拖动与滚轮算用户输入，惯性飞行不吃（飞行触底由回弹弹簧收尾）。
/// </summary>
public enum NestedScrollSource
{
    /// <summary>用户拖动。</summary>
    UserInput,

    /// <summary>滚轮/触控板滚动。</summary>
    Wheel,

    /// <summary>惯性飞行（松手后的自由滚动）。</summary>
    Fling,
}

/// <summary>
/// 越界（回弹）效果（对应 Compose 的 <c>OverscrollEffect</c>）：滚动到边界后继续拖/滚时接管剩余量，
/// 以抵抗曲线换成视觉越界，松手或停滚后由弹簧 animation 收回。
/// Compose 原型是装饰器：<see cref="ApplyToScroll"/> 必须恰好调用一次 performScroll，
/// 并返回（含自身）总共消费的量；<see cref="ApplyToFling"/> 是手势结束信号。
/// 本框架的适配（两处）：其一，效果没有可挂载的布局节点、也不持有独立动画值，
/// 容器轴尺寸由行为层传入，当前越界量经 <see cref="CurrentOverscroll"/> 读出供摆放使用；
/// 其二，调用时机在派发 Final 趟（最外层容器先行，未消费才轮到效果），保证嵌套让位优先于回弹。
/// </summary>
public interface IOverscrollEffect
{
    /// <summary>当前是否处于越界展示中（回弹量非零或正在收回）。</summary>
    bool IsInProgress { get; }

    /// <summary>当前（已抵抗换算后）的越界量（像素，带符号：正=越过末端，负=越过始端）。</summary>
    float CurrentOverscroll { get; }

    /// <summary>把原始越界量 excess（非负）换成实际展示的越界量：输出 ≤ 输入，边际递减。</summary>
    float Resist(float excess, float containerSize);

    /// <summary>
    /// 装饰一次滚动：总位移 delta（偏移增量）先尽量释放已有越界（反方向时），
    /// 再调用 performScroll（返回逻辑滚动实际消费量），剩余量（非 Fling 来源）按抵抗曲线吃成越界。
    /// 返回本次总消费量（逻辑 + 越界）。
    /// </summary>
    float ApplyToScroll(float delta, NestedScrollSource source, float containerSize, Func<float, float> performScroll);

    /// <summary>
    /// 手势结束信号（松手飞行）：先把速度交给 performFling（返回其消费的速度），
    /// 返回未被消费的剩余速度，供行为层决定链式上传或吸收；默认实现即如此。
    /// </summary>
    float ApplyToFling(float velocity, Func<float, float> performFling)
    {
        var consumed = performFling(velocity);
        return velocity - consumed;
    }

    /// <summary>动画回到零越界（滚轮停滚收回时调用；拖动松手走 ApplyToFling 的收尾）。</summary>
    void AnimateBack();

    /// <summary>停掉一切在途回弹动画（被拖动/滚轮接管时调用）。</summary>
    void CancelAnimations();

    /// <summary>同步当前越界量（显示值被外部改动/动画打断时由行为层回写，保持效果内部计数一致）。</summary>
    void SetOverscroll(float overscroll);

    /// <summary>无回弹（硬钳制）：剩余量不吃成越界，嵌套时整事件让给外层容器。</summary>
    static IOverscrollEffect None { get; } = new NoneOverscrollEffect();

    private sealed class NoneOverscrollEffect : IOverscrollEffect
    {
        public bool IsInProgress => false;

        public float CurrentOverscroll => 0f;

        public float Resist(float excess, float containerSize) => 0f;

        public float ApplyToScroll(float delta, NestedScrollSource source, float containerSize, Func<float, float> performScroll) =>
            performScroll(delta);

        public void SetOverscroll(float overscroll)
        {
        }

        public void AnimateBack()
        {
        }

        public void CancelAnimations()
        {
        }
    }
}

/// <summary>
/// 内置弹簧越界效果（对应 Compose 的平台默认 OverscrollFactory 产品 / 示例自定义效果）：
/// 持续拖过界时按递减曲线抵抗（渐近上限至多 48px），松手后由行为层用弹簧收回。
/// 内部只记展示越界量（有界），原始存量经曲线互转；回弹动画由自身动画值驱动，
/// 与逻辑滚动偏移完全分离（不变量：逻辑偏移恒在界内，越界深度只归效果一份）。
/// 每容器一份实例（有内部动画值，不可共享）。
/// </summary>
public sealed class SpringOverscrollEffect : IOverscrollEffect
{
    /// <summary>收回弹簧（欠阻尼、允许轻微过冲 = 回弹感）。</summary>
    private static readonly SpringSpec<float> ReturnSpec = new(dampingRatio: 0.85f, stiffness: 300f);

    /// <summary>展示越界量动画值（带符号，像素；摆放时由行为层读取叠加到逻辑偏移上）。</summary>
    private readonly Animatable<float, AnimationVector1D> _amount = new(0f, TwoWayConverters.Float);

    /// <summary>把帧时钟绑进展示量动画（行为层构造时注入；未绑定时收回直接落零）。</summary>
    internal void BindClock(MonotonicFrameClock? clock) => _amount.BindClock(clock);

    public bool IsInProgress => _amount.IsRunning || _amount.PeekValue() != 0f;

    public float CurrentOverscroll => _amount.Value;

    public float Resist(float excess, float containerSize)
    {
        if (excess <= 0f)
            return 0f;

        var asymptote = Asymptote(containerSize);
        return asymptote * (1f - MathF.Exp(-excess / asymptote));
    }

    public float ApplyToScroll(float delta, NestedScrollSource source, float containerSize, Func<float, float> performScroll)
    {
        var consumed = 0f;
        var remaining = delta;

        // 反方向先释放已有越界（回到边界前不进逻辑滚动）。
        var current = _amount.PeekValue();
        if (current != 0f && Math.Sign(delta) != Math.Sign(current))
        {
            var release = Math.Min(Math.Abs(delta), Math.Abs(current));
            var released = current - Math.Sign(current) * release;
            _amount.SnapTo(released);
            remaining -= Math.Sign(delta) * release;
            // 消费量与 delta 同号（逻辑消费也是带号量）：此前释放计正值使总数正负混加，
            // 调用方按 remaining-consumed 算剩余会错（反向滚出逻辑空间而非结清）。
            consumed += Math.Sign(delta) * release;
            current = released;
        }

        var consumedByScroll = performScroll(remaining);
        consumed += consumedByScroll;

        var leftover = remaining - consumedByScroll;
        if (leftover != 0f && source != NestedScrollSource.Fling)
        {
            var totalRaw = RawFromResisted(current, containerSize) + leftover;
            var target = Math.Sign(totalRaw) * Resist(Math.Abs(totalRaw), containerSize);
            _amount.SnapTo(target);
            consumed += target - current;
        }

        return consumed;
    }

    public float ApplyToFling(float velocity, Func<float, float> performFling)
    {
        var consumed = performFling(velocity);
        var leftover = velocity - consumed;

        // 剩余速度吸收为回弹初速（部分吸收系数避免弹跳过猛）；无剩余时有存量回弹照常收尾。
        if (leftover != 0f)
            SpringBack(leftover * 0.3f);
        else if (_amount.PeekValue() != 0f)
            SpringBack(0f);

        return leftover;
    }

    public void AnimateBack() => SpringBack(0f);

    public void CancelAnimations() => _amount.Stop();

    public void SetOverscroll(float overscroll) => _amount.SnapTo(overscroll);

    void SpringBack(float initialVelocity)
    {
        if (_amount.PeekValue() == 0f && initialVelocity == 0f)
            return;

        if (_amount.BoundClock is null)
        {
            _amount.SnapTo(0f);
            return;
        }

        _amount.SetFromDriver(_amount.PeekValue(), new AnimationVector1D(initialVelocity));
        _ = SpringBackAsync();
    }

    async Task SpringBackAsync()
    {
        try
        {
            await _amount.AnimateTo(0f, ReturnSpec);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>展示量 → 原始越界量（曲线的解析逆；仅内部累计换算用）。</summary>
    static float RawFromResisted(float resisted, float containerSize)
    {
        if (resisted == 0f)
            return 0f;

        var asymptote = Asymptote(containerSize);
        var clamped = Math.Min(Math.Abs(resisted), asymptote * 0.999f);
        return Math.Sign(resisted) * (-asymptote * MathF.Log(1f - clamped / asymptote));
    }

    static float Asymptote(float containerSize) =>
        containerSize > 0f ? Math.Min(48f, containerSize * 0.35f) : 48f;
}
