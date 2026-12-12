using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>一个可变的引用盒子，跨渲染保留同一个实例�?/summary>
public sealed class Ref<T>
{
    public Ref(T value)
    {
        Value = value;
    }

    public T Value { get; set; }
}

/// <summary>
/// 一个钩子槽位。保�?UseState 的值、UseEffect 的依赖和清理函数、UseMemo 的缓存�?/// </summary>
public sealed class HookSlot
{
    public object? Value;

    public bool HasValue;

    public object?[] Dependencies = Array.Empty<object?>();

    public Action? Cleanup;
}

/// <summary>
/// 每个组件实例一份的钩子上下文。它保证同一位置的钩子跨渲染拿到同一个槽位�?///
/// 状态写入只通知 <see cref="Recomposer"/>“需要重组合”，
/// 具体在本批的哪一次组合里生效由它决定（见 <see cref="Recomposer"/>）�?/// </summary>
/// <summary>预绑定交互状态对：同一帧槽内跨渲染稳定，Source 与 Focusable 互绑。</summary>
public readonly record struct InteractionState(InteractionSource Source, Focusable Focusable);

public sealed class RenderContext
{
    private readonly List<HookSlot> _slots = new();
    private readonly Action _onStateChanged;
    private AnimationSpec<float>? _pendingSpec;
    private int _cursor;

    public RenderContext(Action? onStateChanged = null)
    {
        _onStateChanged = onStateChanged ?? (() => { });
    }

    /// <summary>宿主注入的帧时钟（动画钩子用）；未注入时动画钩子会明确报错。</summary>
    internal MonotonicFrameClock? FrameClock { get; set; }

    internal void BeginRender() => _cursor = 0;

    public (T Value, Action<T> Set) UseState<T>(T initialValue)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = initialValue;
            slot.HasValue = true;
        }

        var set = new Action<T>(value =>
        {
            if (EqualityComparer<T>.Default.Equals((T)slot.Value!, value))
                return;

            slot.Value = value;

            // 状态写下时捕获环境动画规格（微软 spec 042 式）：调度跳板可能丢执行上下文，
            // 把意图快照在这里，下一轮渲染的声明式动画直接消费。
            if (AnimationAmbient.Capture() is { } ambient)
                _pendingSpec = ambient;

            _onStateChanged();
        });

        return ((T)slot.Value!, set);
    }

    /// <summary>
    /// 可观察状态钩子：同一位置跨渲染返回同一�?<see cref="SnapshotState{T}"/>�?    /// 它与 <see cref="UseState{T}"/> 的区别是写入不要求重组合—�?    /// 测量/绘制期间读它的节点会�?Core 的观察关系自动失效�?    /// </summary>
    public SnapshotState<T> UseSnapshotState<T>(T initialValue)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = new SnapshotState<T>(initialValue);
            slot.HasValue = true;
        }

        return (SnapshotState<T>)slot.Value!;
    }

    /// <summary>
    /// 可动画值钩子：同一位置跨渲染返回同一份 <see cref="Animatable{T,V}"/>。
    /// 读取它的 <see cref="Animatable{T,V}.Value"/> 会被快照跟踪（组合/测量/绘制阶段均可），
    /// 因此 <see cref="Animatable{T,V}.AnimateTo"/> 逐帧写值时观察者自动更新，动画停下后不再请求帧。
    /// 组件销毁时自动停止动画。
    /// </summary>
    public Animatable<T, V> UseAnimatable<T, V>(T initialValue, TwoWayConverter<T, V> converter)
        where V : AnimationVector
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            var animatable = new Animatable<T, V>(initialValue, converter, FrameClock);
            slot.Value = animatable;
            slot.HasValue = true;
            slot.Cleanup = animatable.Stop;
        }

        return (Animatable<T, V>)slot.Value!;
    }

    /// <summary>
    /// 声明式动画值（对应 Compose 的 <c>animateValueAsState</c>）：
    /// 每次渲染比较目标值，变了就自动发起动画（朝上次目标的当前速度重定向）。
    /// 第一次渲染直接以目标值为初值，不产生动画。需要在渲染上下文里配置过帧时钟。
    /// </summary>
    public Animatable<T, V> AnimateValueAsState<T, V>(
        T targetValue,
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter)
        where V : AnimationVector
    {
        ArgumentNullException.ThrowIfNull(animationSpec);

        // 环境事务规格（setter 写下时捕获）优先于声明处规格，本轮渲染由首个声明式动画消费。
        var ambientSpec = _pendingSpec as AnimationSpec<T>;
        _pendingSpec = null;

        var animatable = UseAnimatable(targetValue, converter);

        if (!EqualityComparer<T>.Default.Equals(animatable.TargetValue, targetValue))
        {
            var clock = FrameClock ?? animatable.BoundClock ?? throw new InvalidOperationException(
                "AnimateValueAsState 需要帧时钟：请在创建 ComponentEngine 时注入 frameClock" +
                "（生产经渲染层 ReactorHost 自动接好，测试注入手动时钟）。");
            animatable.BindClock(clock);

            _ = animatable.AnimateTo(targetValue, ambientSpec ?? animationSpec);
        }

        return animatable;
    }

    /// <summary>
    /// 状态转换钩子（对应 Compose 的 <c>updateTransition</c>）：
    /// 每次渲染把当前状态同步给转换对象并归零作用域内部游标，随后 <see cref="StateTransitionScope{S}.Animate{T,V}"/>
    /// 等注册按序消费槽位（同槽位返回同一动画对象并更新规格/选择器）；
    /// 状态与已结算值不同时自动重定向其绑定的动画。
    /// </summary>
    public StateTransitionScope<S> UseTransition<S>(S state)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            var clock = FrameClock ?? throw new InvalidOperationException(
                "UseTransition 需要帧时钟：请在创建 ComponentEngine 时注入 frameClock" +
                "（生产经渲染层 ReactorHost 自动接好，测试注入手动时钟）。");

            var transition = new StateTransition<S>(state, clock);
            var scope = new StateTransitionScope<S>(transition);
            slot.Value = scope;
            slot.HasValue = true;
            slot.Cleanup = transition.Dispose;
        }

        var result = (StateTransitionScope<S>)slot.Value!;
        result.ResetCursor();
        if (!EqualityComparer<S>.Default.Equals(result.State, state))
            result.SetTargetState(state);

        return result;
    }

    /// <summary>取当前帧槽位的预绑定交互状态对（Source/Focusable 互绑、跨渲染同实例）。</summary>
    public InteractionState UseInteraction() =>
        UseMemo(() =>
        {
            var source = new InteractionSource();
            return new InteractionState(source, new Focusable { InteractionSource = source });
        });

    public T UseMemo<T>(Func<T> factory, params object?[] dependencies)
    {
        var slot = NextSlot();

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Value = factory();
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }

        return (T)slot.Value!;
    }

    public void UseEffect(Action effect, params object?[] dependencies)
    {
        var slot = NextSlot();

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Cleanup?.Invoke();
            effect();
            slot.Cleanup = null;
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }
    }

    public void UseEffect(Func<Action?> effect, params object?[] dependencies)
    {
        var slot = NextSlot();

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Cleanup?.Invoke();
            slot.Cleanup = effect();
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }
    }

    public Ref<T> UseRef<T>(T initialValue)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = new Ref<T>(initialValue);
            slot.HasValue = true;
        }

        return (Ref<T>)slot.Value!;
    }

    /// <summary>
    /// 合成引用钩子：返回跨渲染稳定的 <see cref="CompositionRef"/>，经 .CompositionRef(ref) 挂到目标元素上后，
    /// 渲染层把元素节点的 `CompositionVisual` 连同绑定变化（挂载/尺寸变化/解绑，见 <see cref="CompositionRefChange"/>）
    /// 一并交给变化回调；回调里可用原始 CompositionVisual 启动合成动画（如转圈），全程不经过快照状态、不通知 UI 更新。
    /// 注意挂载可能早于量测：尺寸相关的配置请在 Resized 时做（或声明 <see cref="CompositionRef.PivotFraction"/> 交给同步兑现）。
    /// 每次渲染传入最新回调即可（令牌同一实例，回调随后更新）。
    /// </summary>
    public CompositionRef UseCompositionRef(
        Action<CompositionRefChange>? onChange = null)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = new CompositionRef(onChange);
            slot.HasValue = true;
        }
        else
        {
            var existing = (CompositionRef)slot.Value!;
            existing.ChangeCallback = onChange;
        }

        return (CompositionRef)slot.Value!;
    }

    /// <summary>控件注册表（引擎注入；未注入时为内置默认表）。换肤在宿主创建时传入覆盖表。</summary>
    internal ControlRegistry Registry { get; set; } = new();

    /// <summary>按槽位从注册表取组件（类型不符时明确报错：注册的组件必须与槽位承诺的参数类型一致）。</summary>
    T ResolveControl<T>(ControlSlot slot) where T : Component =>
        Registry.Create(slot) as T
        ?? throw new InvalidOperationException(
            $"控件注册表槽位 {slot} 注册的组件不是 {typeof(T).Name}（参数类型不匹配）。");

    // 第一方简单控件入口（对应 Compose 的可组合函数）：每次调用按钩子槽位记住组件实例
    // （等效 Compose remember 的位置记忆），调用方只拿到元素、不需要持有实例字段。
    // 实例由注册表工厂创建（可换肤），每次调用占一个槽位，调用顺序须跨渲染稳定（与全部钩子同一规则）。

    /// <summary>开关（对应 Compose Material3 <c>Switch</c>）。</summary>
    public Element Switch(bool @checked, Action<bool>? onCheckedChange, bool enabled = true) =>
        new ComponentElement<ToggleProps>(UseMemo(() => ResolveControl<ToggleComponent>(ControlSlot.Switch)),
            new ToggleProps(ToggleKind.Switch, @checked, false, enabled, onCheckedChange));

    /// <summary>复选框（对应 Compose Material3 <c>Checkbox</c>）。</summary>
    public Element Checkbox(bool @checked, Action<bool>? onCheckedChange, bool indeterminate = false, bool enabled = true) =>
        new ComponentElement<ToggleProps>(UseMemo(() => ResolveControl<ToggleComponent>(ControlSlot.Checkbox)),
            new ToggleProps(ToggleKind.Checkbox, @checked, indeterminate, enabled, onCheckedChange));

    /// <summary>单选按钮（对应 Compose Material3 <c>RadioButton</c>）。</summary>
    public Element RadioButton(bool selected, Action<bool>? onSelectedChange, bool enabled = true) =>
        new ComponentElement<ToggleProps>(UseMemo(() => ResolveControl<ToggleComponent>(ControlSlot.RadioButton)),
            new ToggleProps(ToggleKind.RadioButton, selected, false, enabled, onSelectedChange));

    /// <summary>滑杆（对应 Compose Material3 <c>Slider</c>）。</summary>
    public Element Slider(
        float value, Action<float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true) =>
        new ComponentElement<SliderProps>(UseMemo(() => ResolveControl<SliderComponent>(ControlSlot.Slider)),
            new SliderProps(value, onValueChange, min, max, steps, onValueChangeFinished, enabled));

    /// <summary>双端滑杆（对应 Compose Material3 <c>RangeSlider</c>）。</summary>
    public Element RangeSlider(
        float startValue, float endValue, Action<float, float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true) =>
        new ComponentElement<RangeSliderProps>(UseMemo(() => ResolveControl<RangeSliderComponent>(ControlSlot.RangeSlider)),
            new RangeSliderProps(startValue, endValue, onValueChange, min, max, steps, onValueChangeFinished, enabled));

    /// <summary>线性进度指示器（对应 Compose Material3 <c>LinearProgressIndicator</c>；null 为不确定型）。</summary>
    public Element LinearProgress(float? progress) =>
        new ComponentElement<ProgressProps>(UseMemo(() => ResolveControl<ProgressComponent>(ControlSlot.LinearProgress)),
            new ProgressProps(ProgressKind.Linear, progress));

    /// <summary>圆形进度指示器（对应 Compose Material3 <c>CircularProgressIndicator</c>；null 为不确定型）。</summary>
    public Element CircularProgress(float? progress) =>
        new ComponentElement<ProgressProps>(UseMemo(() => ResolveControl<ProgressComponent>(ControlSlot.CircularProgress)),
            new ProgressProps(ProgressKind.Circular, progress));

    /// <summary>按钮（对应 Compose Material3 <c>Button</c>，默认实心变体）。</summary>
    public Element Button(Action? onClick, params Element[] content) =>
        Button(ButtonVariant.Filled, onClick, true, false, content);

    /// <summary>按钮（对应 Compose Material3 <c>Button</c>）。</summary>
    public Element Button(
        ButtonVariant variant, Action? onClick, bool enabled = true, bool isDefault = false,
        params Element[] content) =>
        new ComponentElement<ButtonProps>(UseMemo(() => ResolveControl<ButtonComponent>(ControlSlot.Button)),
            new ButtonProps(variant, onClick, enabled, isDefault, content));

    /// <summary>标签（对应 Compose Material3 <c>Tab</c>）。</summary>
    public Element Tab(bool selected, Action? onClick, bool enabled = true, params Element[] content) =>
        new ComponentElement<TabProps>(UseMemo(() => ResolveControl<TabComponent>(ControlSlot.Tab)),
            new TabProps(selected, onClick, enabled, content));

    /// <summary>标签行（对应 Compose Material3 <c>TabRow</c>）。</summary>
    public Element TabRow(params Element[] children) => TabRow(0, children);

    /// <summary>标签行（对应 Compose Material3 <c>TabRow</c>）。</summary>
    public Element TabRow(double spacing, params Element[] children) =>
        new ComponentElement<TabRowProps>(UseMemo(() => ResolveControl<TabRowComponent>(ControlSlot.TabRow)),
            new TabRowProps(spacing, children));

    /// <summary>下拉菜单项（对应 WinUI <c>MenuFlyoutItem</c>，右键菜单与 MenuBar 下拉共用）。
    /// <paramref name="submenuItems"/> 非空时本项带级联子菜单（悬停延时展开、点击切换），箭头自动出现。</summary>
    public Element DropdownMenuItem(
        Action? onClick, bool enabled = true,
        Element? leadingIcon = null, string? shortcutText = null,
        bool? checkedState = null, bool radio = false, bool hasSubmenu = false,
        IReadOnlyList<Element>? submenuItems = null,
        params Element[] content) =>
        new ComponentElement<DropdownMenuItemProps>(UseMemo(() => ResolveControl<DropdownMenuItemComponent>(ControlSlot.DropdownMenuItem)),
            new DropdownMenuItemProps(onClick, enabled, content, leadingIcon, shortcutText, checkedState, radio, hasSubmenu, submenuItems));

    /// <summary>下拉框（对应 WinUI3 <c>ComboBox</c>；展开态组件内部持有）。</summary>
    public Element ComboBox(
        IReadOnlyList<string> options, int selectedIndex, Action<int>? onSelectedIndexChange,
        bool isEditable = false, string? text = null, Action<string>? onTextChange = null,
        bool enabled = true, double width = 200,
        double maxPopupHeight = double.PositiveInfinity, int maxVisibleItems = 0,
        string? placeholderText = null, TextStyle style = default) =>
        new ComponentElement<ComboBoxProps>(UseMemo(() => ResolveControl<ComboBoxComponent>(ControlSlot.ComboBox)),
            new ComboBoxProps(options, selectedIndex, onSelectedIndexChange, isEditable, text,
                onTextChange, enabled, width, maxPopupHeight, maxVisibleItems, placeholderText, style));

    /// <summary>右键菜单（对应 WinUI3 <c>MenuFlyout</c> 右键形；浮层能力件、开闭自管，不进控件注册表）。</summary>
    public Element ContextMenu(
        Element content, IReadOnlyList<Element> items,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true) =>
        new ComponentElement<ContextMenuProps>(UseMemo(() => new ContextMenuComponent()),
            new ContextMenuProps(content, items, placementMode, enabled));

    /// <summary>通用浮层（对应 WinUI3 <c>Flyout</c>；浮层能力件、开闭自管，不进控件注册表）。</summary>
    public Element Flyout(
        Element anchor, Element content,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top,
        double offsetX = 0, double offsetY = 0, bool enabled = true) =>
        new ComponentElement<FlyoutProps>(UseMemo(() => new FlyoutComponent()),
            new FlyoutProps(anchor, content, placementMode, offsetX, offsetY, enabled));

    /// <summary>工具提示（对应 WinUI3 <c>ToolTip</c>；浮层能力件、悬停延迟自管，不进控件注册表）。</summary>
    public Element Tooltip(
        Element content, string text, int initialDelayMillis = 500,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true) =>
        new ComponentElement<TooltipProps>(UseMemo(() => new TooltipComponent()),
            new TooltipProps(content, text, initialDelayMillis, placementMode, enabled));

    /// <summary>滚动条（对应 Compose Desktop 的 <c>VerticalScrollbar</c>/<c>HorizontalScrollbar</c>）。</summary>
    public Element Scrollbar(
        ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical,
        double thickness = 12, Color? thumbColor = null, Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible) =>
        new ComponentElement<ScrollbarProps>(UseMemo(() => ResolveControl<ScrollbarComponent>(ControlSlot.Scrollbar)),
            new ScrollbarProps(state, orientation, thickness, thumbColor, trackColor, visibility));

    /// <summary>组件卸载时调用所有已注册的清理函数�?/summary>
    public void DisposeEffects()
    {
        foreach (var slot in _slots)
        {
            slot.Cleanup?.Invoke();
            slot.Cleanup = null;
        }
    }

    private HookSlot NextSlot()
    {
        if (_cursor == _slots.Count)
            _slots.Add(new HookSlot());

        return _slots[_cursor++];
    }

    private static bool DependenciesEqual(object?[] left, object?[] right)
    {
        if (left.Length != right.Length)
            return false;

        for (var i = 0; i < left.Length; i++)
        {
            if (!Equals(left[i], right[i]))
                return false;
        }

        return true;
    }
}

/// <summary>
/// 有状�?UI 逻辑的基类。Render 返回一�?Element 树；
/// 钩子方法只读�?RenderContext，不直接创建或修�?Node�?/// </summary>
public abstract class Component
{
    /// <summary>
    /// 包装层是否把最小约束传给组件根（默认 false：与 Compose Box 一致，根按自然尺寸量）。
    /// 需要“行”语义的组件（如菜单项在拉伸列中整行命中）可声明 true：外层以 MinWidth 拉伸量到时，
    /// 根继承同一下限宽/高；紧约束（Min==Max）下与其它组件一样无从区分，故只适合声明方自知。
    /// </summary>
    internal virtual bool PropagateMinConstraints => false;

    internal RenderContext? Context { get; set; }

    public abstract Element Render();

    protected (T Value, Action<T> Set) UseState<T>(T initialValue) =>
        RequireContext().UseState(initialValue);

    /// <summary>�?<see cref="RenderContext.UseSnapshotState{T}"/>�?/summary>
    protected SnapshotState<T> UseSnapshotState<T>(T initialValue) =>
        RequireContext().UseSnapshotState(initialValue);

    /// <summary>见 <see cref="RenderContext.UseAnimatable{T,V}"/>。</summary>
    protected Animatable<T, V> UseAnimatable<T, V>(T initialValue, TwoWayConverter<T, V> converter)
        where V : AnimationVector =>
        RequireContext().UseAnimatable(initialValue, converter);

    /// <summary>见 <see cref="RenderContext.AnimateValueAsState{T,V}"/>。</summary>
    protected Animatable<T, V> AnimateValueAsState<T, V>(
        T targetValue,
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter)
        where V : AnimationVector =>
        RequireContext().AnimateValueAsState(targetValue, animationSpec, converter);

    /// <summary>见 <see cref="RenderContext.UseTransition{S}"/>。</summary>
    protected StateTransitionScope<S> UseTransition<S>(S state) =>
        RequireContext().UseTransition(state);

    /// <summary>见 <see cref="RenderContext.UseInteraction"/>。</summary>
    protected InteractionState UseInteraction() => RequireContext().UseInteraction();

    protected T UseMemo<T>(Func<T> factory, params object?[] dependencies) =>
        RequireContext().UseMemo(factory, dependencies);

    protected void UseEffect(Action effect, params object?[] dependencies) =>
        RequireContext().UseEffect(effect, dependencies);

    protected void UseEffect(Func<Action?> effect, params object?[] dependencies) =>
        RequireContext().UseEffect(effect, dependencies);

    protected Ref<T> UseRef<T>(T initialValue) =>
        RequireContext().UseRef(initialValue);

    /// <summary>合成引用钩子，见 <see cref="RenderContext.UseCompositionRef"/>。</summary>
    protected CompositionRef UseCompositionRef(
        Action<CompositionRefChange>? onChange = null) =>
        RequireContext().UseCompositionRef(onChange);

    /// <summary>宿主注入的帧时钟（子类构造 Animatable 等动画状态对象时用；引擎未注入时为 null）。</summary>
    protected MonotonicFrameClock? FrameClock => RequireContext().FrameClock;

    // 第一方简单控件入口转发（见 RenderContext 同名方法；内部按槽位记住组件实例）。

    /// <summary>开关，见 <see cref="RenderContext.Switch"/>。</summary>
    protected Element Switch(bool @checked, Action<bool>? onCheckedChange, bool enabled = true) =>
        RequireContext().Switch(@checked, onCheckedChange, enabled);

    /// <summary>复选框，见 <see cref="RenderContext.Checkbox"/>。</summary>
    protected Element Checkbox(bool @checked, Action<bool>? onCheckedChange, bool indeterminate = false, bool enabled = true) =>
        RequireContext().Checkbox(@checked, onCheckedChange, indeterminate, enabled);

    /// <summary>单选按钮，见 <see cref="RenderContext.RadioButton"/>。</summary>
    protected Element RadioButton(bool selected, Action<bool>? onSelectedChange, bool enabled = true) =>
        RequireContext().RadioButton(selected, onSelectedChange, enabled);

    /// <summary>滑杆，见 <see cref="RenderContext.Slider"/>。</summary>
    protected Element Slider(
        float value, Action<float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true) =>
        RequireContext().Slider(value, onValueChange, min, max, steps, onValueChangeFinished, enabled);

    /// <summary>双端滑杆，见 <see cref="RenderContext.RangeSlider"/>。</summary>
    protected Element RangeSlider(
        float startValue, float endValue, Action<float, float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true) =>
        RequireContext().RangeSlider(startValue, endValue, onValueChange, min, max, steps, onValueChangeFinished, enabled);

    /// <summary>线性进度指示器，见 <see cref="RenderContext.LinearProgress"/>。</summary>
    protected Element LinearProgress(float? progress) => RequireContext().LinearProgress(progress);

    /// <summary>圆形进度指示器，见 <see cref="RenderContext.CircularProgress"/>。</summary>
    protected Element CircularProgress(float? progress) => RequireContext().CircularProgress(progress);

    /// <summary>按钮，见 <see cref="RenderContext.Button(Action, Element[])"/>。</summary>
    protected Element Button(Action? onClick, params Element[] content) =>
        RequireContext().Button(onClick, content);

    /// <summary>按钮，见 <see cref="RenderContext.Button(ButtonVariant, Action, bool, bool, Element[])"/>。</summary>
    protected Element Button(
        ButtonVariant variant, Action? onClick, bool enabled = true, bool isDefault = false,
        params Element[] content) =>
        RequireContext().Button(variant, onClick, enabled, isDefault, content);

    /// <summary>标签，见 <see cref="RenderContext.Tab"/>。</summary>
    protected Element Tab(bool selected, Action? onClick, bool enabled = true, params Element[] content) =>
        RequireContext().Tab(selected, onClick, enabled, content);

    /// <summary>标签行，见 <see cref="RenderContext.TabRow(Element[])"/>。</summary>
    protected Element TabRow(params Element[] children) => RequireContext().TabRow(children);

    /// <summary>标签行，见 <see cref="RenderContext.TabRow(double, Element[])"/>。</summary>
    protected Element TabRow(double spacing, params Element[] children) =>
        RequireContext().TabRow(spacing, children);

    /// <summary>下拉菜单项，见 <see cref="RenderContext.DropdownMenuItem"/>。</summary>
    protected Element DropdownMenuItem(
        Action? onClick, bool enabled = true,
        Element? leadingIcon = null, string? shortcutText = null,
        bool? checkedState = null, bool radio = false, bool hasSubmenu = false,
        IReadOnlyList<Element>? submenuItems = null,
        params Element[] content) =>
        RequireContext().DropdownMenuItem(onClick, enabled, leadingIcon, shortcutText, checkedState, radio, hasSubmenu, submenuItems, content);

    /// <summary>下拉框，见 <see cref="RenderContext.ComboBox"/>。</summary>
    protected Element ComboBox(
        IReadOnlyList<string> options, int selectedIndex, Action<int>? onSelectedIndexChange,
        bool isEditable = false, string? text = null, Action<string>? onTextChange = null,
        bool enabled = true, double width = 200,
        double maxPopupHeight = double.PositiveInfinity, int maxVisibleItems = 0,
        string? placeholderText = null, TextStyle style = default) =>
        RequireContext().ComboBox(options, selectedIndex, onSelectedIndexChange, isEditable, text,
            onTextChange, enabled, width, maxPopupHeight, maxVisibleItems, placeholderText, style);

    /// <summary>右键菜单，见 <see cref="RenderContext.ContextMenu"/>。</summary>
    protected Element ContextMenu(
        Element content, IReadOnlyList<Element> items,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true) =>
        RequireContext().ContextMenu(content, items, placementMode, enabled);

    /// <summary>通用浮层，见 <see cref="RenderContext.Flyout"/>。</summary>
    protected Element Flyout(
        Element anchor, Element content,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top,
        double offsetX = 0, double offsetY = 0, bool enabled = true) =>
        RequireContext().Flyout(anchor, content, placementMode, offsetX, offsetY, enabled);

    /// <summary>工具提示，见 <see cref="RenderContext.Tooltip"/>。</summary>
    protected Element Tooltip(
        Element content, string text, int initialDelayMillis = 500,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true) =>
        RequireContext().Tooltip(content, text, initialDelayMillis, placementMode, enabled);

    /// <summary>滚动条，见 <see cref="RenderContext.Scrollbar"/>。</summary>
    protected Element Scrollbar(
        ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical,
        double thickness = 12, Color? thumbColor = null, Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible) =>
        RequireContext().Scrollbar(state, orientation, thickness, thumbColor, trackColor, visibility);

    private RenderContext RequireContext() =>
        Context ?? throw new InvalidOperationException(
            "Component.Render must be called through ComponentEngine/Reconciler.");
}

/// <summary>带参数的组件基类。参数变化时由宿主决定是否重�?Render�?/summary>
public abstract class Component<TProps> : Component
{
    public TProps Props { get; internal set; } = default!;
}

/// <summary>
/// 组件元素的内部访问面：工厂与协调器只认这一面（组件实例 + 参数应用），不关心泛型参数类型。
/// </summary>
internal interface IComponentElementAccess
{
    Component ComponentCore { get; }

    Element ElementCore { get; }

    void ApplyProps();
}

/// <summary>
/// 组件元素：把一个有状态组件作为子树边界放进元素树（对应 Compose 的可组合作用域 / React 的类组件元素）。
/// 组件在协调到该位置时经工厂渲染一次并登记其渲染产物；之后组件内部状态写入只登记该组件脏、
// 只重渲染其子树，不触发整树重组合。父组件重渲染时组件照常经工厂更新路径重新渲染（参数可能已变）。
/// 实例身份即组件身份：必须稳定持有同一组件实例（字段或 UseMemo），每次 Render 传入同一实例；
/// 每帧新建实例会使该子树状态重置。参数变化走带参数的重载，Props 由工厂在渲染前写入。
/// </summary>
public sealed record ComponentElement(Component Component) : Element, IComponentElementAccess
{
    public override ElementKind Kind => ElementKind.Component;

    Component IComponentElementAccess.ComponentCore => Component;

    Element IComponentElementAccess.ElementCore => this;

    void IComponentElementAccess.ApplyProps()
    {
    }
}

/// <summary>带参数的组件元素：渲染前把 <see cref="Props"/> 写入组件实例的 Props。</summary>
public sealed record ComponentElement<TProps>(Component<TProps> Component, TProps Props) : Element, IComponentElementAccess
{
    public override ElementKind Kind => ElementKind.Component;

    Component IComponentElementAccess.ComponentCore => Component;

    Element IComponentElementAccess.ElementCore => this;

    void IComponentElementAccess.ApplyProps() => Component.Props = Props!;
}
