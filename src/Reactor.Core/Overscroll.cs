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
    /// 返回未被消费的剩余速度，供行为层喂给回弹弹簧初速；默认实现即如此。
    /// </summary>
    float ApplyToFling(float velocity, Func<float, float> performFling)
    {
        var consumed = performFling(velocity);
        return velocity - consumed;
    }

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
    }
}

/// <summary>
/// 内置弹簧越界效果（对应 Compose 的平台默认 OverscrollFactory 产品 / 示例自定义效果）：
/// 持续拖过界时按递减曲线抵抗（渐近上限约容器轴的 35%、至多 96px），
/// 松手后由行为层用弹簧 animation 把越界收回。内部只记原始越界量（未抵抗），展示量经曲线换算。
/// 每容器一份实例（有内部计数，不可共享）。
/// </summary>
public sealed class SpringOverscrollEffect : IOverscrollEffect
{
    private float _rawExcess;
    private float _containerSize;

    public bool IsInProgress => _rawExcess != 0f;

    public float CurrentOverscroll => SignedResisted(_rawExcess);

    public float Resist(float excess, float containerSize)
    {
        if (excess <= 0f)
            return 0f;

        var asymptote = Asymptote(containerSize);
        return asymptote * (1f - MathF.Exp(-excess / asymptote));
    }

    public float ApplyToScroll(float delta, NestedScrollSource source, float containerSize, Func<float, float> performScroll)
    {
        _containerSize = containerSize;
        var consumed = 0f;
        var remaining = delta;

        // 反方向先释放已有越界（回到边界前不进逻辑滚动）。
        if (_rawExcess != 0f && Math.Sign(delta) != Math.Sign(_rawExcess))
        {
            var release = Math.Min(Math.Abs(delta), Math.Abs(_rawExcess));
            _rawExcess -= Math.Sign(_rawExcess) * release;
            remaining -= Math.Sign(delta) * release;
            consumed += release;
        }

        var consumedByScroll = performScroll(remaining);
        consumed += consumedByScroll;

        var leftover = remaining - consumedByScroll;
        if (leftover != 0f && source != NestedScrollSource.Fling)
        {
            var before = CurrentOverscroll;
            _rawExcess += leftover;
            consumed += CurrentOverscroll - before;
        }

        return consumed;
    }

    public void SetOverscroll(float overscroll)
    {
        if (overscroll == 0f)
        {
            _rawExcess = 0f;
            return;
        }

        var asymptote = Asymptote(_containerSize);
        var clamped = Math.Min(Math.Abs(overscroll), asymptote * 0.999f);
        _rawExcess = Math.Sign(overscroll) * (-asymptote * MathF.Log(1f - clamped / asymptote));
    }

    float SignedResisted(float rawExcess) =>
        Math.Sign(rawExcess) * Resist(Math.Abs(rawExcess), _containerSize);

    static float Asymptote(float containerSize) =>
        containerSize > 0f ? Math.Min(96f, containerSize * 0.35f) : 96f;
}
