namespace Reactor.Core;

/// <summary>滑动过渡的边缘。对应微软 Reactor 的 <c>Edge</c>。</summary>
public enum TransitionEdge
{
    Left,
    Top,
    Right,
    Bottom,
}

/// <summary>
/// 进场/离场过渡描述（对应微软 Reactor 的 <c>Transition</c> 形状）：
/// 预设可组合（<c>Fade + Slide(...)</c> 并行），也可非对称（入场与离场不同动画）。
/// 它只描述“播什么”，时长与曲线由元素上的动画规格决定（见 <c>TransitionElement</c>）。
/// </summary>
public abstract record Transition
{
    /// <summary>淡入/淡出（不透明度 0 ↔ 自然值）。</summary>
    public static readonly Transition Fade = new FadeTransition();

    /// <summary>从边缘滑入/滑出。</summary>
    public static Transition Slide(TransitionEdge edge = TransitionEdge.Bottom, double distance = 24) =>
        new SlideTransition(edge, distance);

    /// <summary>从指定缩放值放大进入/缩小离开。</summary>
    public static Transition Scale(float from = 0.85f) => new ScaleTransition(from);

    /// <summary>
    /// 从指定枢轴行竖向缩放进入/离开（近似裂开）：内容竖向从 <paramref name="fromScaleY"/>
    /// 以枢轴行为不动点放大到自然尺寸。注：WinUI 原版 <c>SplitOpenThemeAnimation</c> 是裁剪窗动画而非缩放，
    /// 面板级裂开应用 <see cref="SplitClipState"/>；本预设保留给一般元素的竖向缩放过渡。
    /// </summary>
    public static Transition Split(double pivotFractionY, float fromScaleY = 0.1f) =>
        new SplitTransition(pivotFractionY, fromScaleY);

    /// <summary>只入场（离场立即移除）。</summary>
    public static Transition Enter(Transition enter) => new DirectionalTransition(enter, null);

    /// <summary>只离场（入场直接就位）。</summary>
    public static Transition Exit(Transition exit) => new DirectionalTransition(null, exit);

    /// <summary>并行组合（如 Fade + Slide）。</summary>
    public static Transition operator +(Transition a, Transition b) => new CombinedTransition(a, b);

    /// <summary>非对称：左侧入场、右侧离场。</summary>
    public static Transition operator |(Transition enter, Transition exit) => new AsymmetricTransition(enter, exit);

    /// <summary>入场侧过渡（没有对应侧时为 null）。</summary>
    internal abstract Transition? GetEnterTransition();

    /// <summary>离场侧过渡（没有对应侧时为 null）。</summary>
    internal abstract Transition? GetExitTransition();
}

public sealed record FadeTransition : Transition
{
    internal override Transition? GetEnterTransition() => this;

    internal override Transition? GetExitTransition() => this;
}

public sealed record SlideTransition(TransitionEdge Edge, double Distance = 24) : Transition
{
    internal override Transition? GetEnterTransition() => this;

    internal override Transition? GetExitTransition() => this;
}

public sealed record ScaleTransition(float From) : Transition
{
    internal override Transition? GetEnterTransition() => this;

    internal override Transition? GetExitTransition() => this;
}

/// <summary>竖向裂开过渡：以枢轴行（面板高占比）为不动点竖直缩放（见 <see cref="Transition.Split"/>）。</summary>
public sealed record SplitTransition(double PivotFractionY, float FromScaleY) : Transition
{
    internal override Transition? GetEnterTransition() => this;

    internal override Transition? GetExitTransition() => this;
}

public sealed record CombinedTransition(Transition First, Transition Second) : Transition
{
    internal override Transition? GetEnterTransition() =>
        Combine(First.GetEnterTransition(), Second.GetEnterTransition());

    internal override Transition? GetExitTransition() =>
        Combine(First.GetExitTransition(), Second.GetExitTransition());

    static Transition? Combine(Transition? a, Transition? b) => (a, b) switch
    {
        (null, null) => null,
        (null, _) => b,
        (_, null) => a,
        _ => new CombinedTransition(a!, b!),
    };
}

public sealed record AsymmetricTransition(Transition EnterTransition, Transition ExitTransition) : Transition
{
    internal override Transition? GetEnterTransition() => EnterTransition;

    internal override Transition? GetExitTransition() => ExitTransition;
}

public sealed record DirectionalTransition(Transition? EnterTransition, Transition? ExitTransition) : Transition
{
    internal override Transition? GetEnterTransition() => EnterTransition;

    internal override Transition? GetExitTransition() => ExitTransition;
}

/// <summary>
/// 进/出过渡运行时节点：携带入场与离场描述和共享动画规格。
/// 挂载后后端据此播放入场动画；从树中移除时协调器先标记离场保留，
/// 动画播完（同规格时长）后才真正摘除。
/// </summary>
public sealed class EnterExitTransitionNode : ModifierNode
{
    public EnterExitTransitionNode(Transition transition, AnimationSpec<float>? animation = null)
    {
        Combined = transition ?? throw new ArgumentNullException(nameof(transition));
        Animation = animation;
    }

    /// <summary>整体过渡描述（可能是不对称组合）。</summary>
    public Transition Combined { get; internal set; }

    /// <summary>入场侧过渡；无对应侧时为 null（直接就位）。</summary>
    public Transition? Enter => Combined.GetEnterTransition();

    /// <summary>离场侧过渡；无对应侧时为 null（立即移除）。</summary>
    public Transition? Exit => Combined.GetExitTransition();

    /// <summary>播放用的动画规格（Tween 走组合层；为空或其它规格按立即生效处理，保留时长按规格计算）。</summary>
    public AnimationSpec<float>? Animation { get; internal set; }

    /// <summary>
    /// 离场保留时长（纳秒）：规格时长（不含入场延迟——离场无延迟、基值先行写终点，保留时长只需覆盖离场动画本身）；
    /// 无限规格钳到 300ms，无规格为 0。
    /// </summary>
    internal long GetExitDurationNanos()
    {
        if (Animation is null)
            return 0;

        var duration = Animation.Vectorize(TwoWayConverters.Float)
            .GetDurationNanos(new AnimationVector1D(0), new AnimationVector1D(1), new AnimationVector1D(0));
        if (duration == long.MaxValue)
            return 300_000_000L;

        var delayNanos = Animation is TweenSpec<float> tween ? tween.DelayMillis * 1_000_000L : 0L;
        return Math.Max(0, duration - delayNanos);
    }
}

/// <summary>
/// 进/出过渡的不可变描述符。声明层用它把过渡挂到元素上；
/// 规格实例应共享（相等性按引用），每次新建会使描述符不等。
/// </summary>
public sealed class TransitionElement : ModifierNodeElement<EnterExitTransitionNode>
{
    public TransitionElement(Transition transition, AnimationSpec<float>? animation = null)
    {
        Transition = transition ?? throw new ArgumentNullException(nameof(transition));
        Animation = animation;
    }

    public Transition Transition { get; }

    public AnimationSpec<float>? Animation { get; }

    protected override EnterExitTransitionNode Create() => new(Transition, Animation);

    protected override void Update(EnterExitTransitionNode node)
    {
        node.Combined = Transition;
        node.Animation = Animation;
    }

    public override bool Equals(object? obj) =>
        obj is TransitionElement other &&
        Equals(other.Transition, Transition) &&
        ReferenceEquals(other.Animation, Animation);

    public override int GetHashCode() => HashCode.Combine(Transition, Animation);
}
