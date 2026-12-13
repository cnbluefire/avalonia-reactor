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

    /// <summary>槽位种类标签（首次占用时写入，如 UseState&lt;Int32&gt;）：调用次序错位时抛明确异常。</summary>
    internal string Kind = "";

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
        var slot = NextSlot($"UseState<{typeof(T).Name}>");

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
        var slot = NextSlot($"UseSnapshotState<{typeof(T).Name}>");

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
        var slot = NextSlot($"UseAnimatable<{typeof(T).Name},{typeof(V).Name}>");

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
        var slot = NextSlot($"UseTransition<{typeof(S).Name}>");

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
        var slot = NextSlot($"UseMemo<{typeof(T).Name}>");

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
        var slot = NextSlot("UseEffect");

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
        var slot = NextSlot("UseEffect");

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
        var slot = NextSlot($"UseRef<{typeof(T).Name}>");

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
        var slot = NextSlot("UseCompositionRef");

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


    // 调用方只拿到元素、不需要持有实例字段。
    // （等效 Compose remember 的位置记忆），调用方只拿到元素、不需要持有实例字段。
    // 第一方简单控件入口（对应 Compose 的可组合函数）：直接返回生成元素类型实例，

    /// <summary>开关（对应 Compose Material3 <c>Switch</c>）。</summary>
    public Element Switch(bool @checked, Action<bool>? onCheckedChange, bool enabled = true) =>
        new Controls.Toggle(ToggleKind.Switch, @checked, false, enabled, onCheckedChange);

    /// <summary>复选框（对应 Compose Material3 <c>Checkbox</c>）。</summary>
    public Element Checkbox(bool @checked, Action<bool>? onCheckedChange, bool indeterminate = false, bool enabled = true) =>
        new Controls.Toggle(ToggleKind.Checkbox, @checked, indeterminate, enabled, onCheckedChange);

    /// <summary>单选按钮（对应 Compose Material3 <c>RadioButton</c>）。</summary>
    public Element RadioButton(bool selected, Action<bool>? onSelectedChange, bool enabled = true) =>
        new Controls.Toggle(ToggleKind.RadioButton, selected, false, enabled, onSelectedChange);

    /// <summary>滑杆（对应 Compose Material3 <c>Slider</c>）。</summary>
    public Element Slider(
        float value, Action<float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true) =>
        new Controls.Slider(value, onValueChange, min, max, steps, onValueChangeFinished, enabled);

    /// <summary>双端滑杆（对应 Compose Material3 <c>RangeSlider</c>）。</summary>
    public Element RangeSlider(
        float startValue, float endValue, Action<float, float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true) =>
        new Controls.RangeSlider(startValue, endValue, onValueChange, min, max, steps, onValueChangeFinished, enabled);

    /// <summary>线性进度指示器（对应 Compose Material3 <c>LinearProgressIndicator</c>；null 为不确定型）。</summary>
    public Element LinearProgress(float? progress) =>
        new Controls.Progress(ProgressKind.Linear, progress);

    /// <summary>圆形进度指示器（对应 Compose Material3 <c>CircularProgressIndicator</c>；null 为不确定型）。</summary>
    public Element CircularProgress(float? progress) =>
        new Controls.Progress(ProgressKind.Circular, progress);

    /// <summary>按钮（对应 Compose Material3 <c>Button</c>，默认实心变体）。</summary>
    public Element Button(Action? onClick, params Element[] content) =>
        Button(ButtonVariant.Filled, onClick, true, false, content);

    /// <summary>按钮（对应 Compose Material3 <c>Button</c>）。</summary>
    public Element Button(
        ButtonVariant variant, Action? onClick, bool enabled = true, bool isDefault = false,
        params Element[] content) =>
        new Controls.Button(variant, onClick, enabled, isDefault, content);

    /// <summary>标签（对应 Compose Material3 <c>Tab</c>）。</summary>
    public Element Tab(bool selected, Action? onClick, bool enabled = true, params Element[] content) =>
        new Controls.Tab(selected, onClick, enabled, content);

    /// <summary>标签行（对应 Compose Material3 <c>TabRow</c>）。</summary>
    public Element TabRow(params Element[] children) => TabRow(0, children);

    /// <summary>标签行（对应 Compose Material3 <c>TabRow</c>）。</summary>
    public Element TabRow(double spacing, params Element[] children) =>
        new Controls.TabRow(spacing, children);

    /// <summary>下拉菜单项（对应 WinUI <c>MenuFlyoutItem</c>，右键菜单与 MenuBar 下拉共用）。
    /// <paramref name="submenuItems"/> 非空时本项带级联子菜单（悬停延时展开、点击切换），箭头自动出现。</summary>
    public Element DropdownMenuItem(
        Action? onClick, bool enabled = true,
        Element? leadingIcon = null, string? shortcutText = null,
        bool? checkedState = null, bool radio = false, bool hasSubmenu = false,
        IReadOnlyList<Element>? submenuItems = null,
        params Element[] content) =>
        // 最小约束透传由 builder 组装根（item 容器）声明，协调器从展开根落到包装——实例不再带标志。
        new Controls.DropdownMenuItem(onClick, enabled, content, leadingIcon, shortcutText, checkedState, radio, hasSubmenu, submenuItems);

    /// <summary>下拉框（对应 WinUI3 <c>ComboBox</c>；展开态组件内部持有）。</summary>
    public Element ComboBox(
        IReadOnlyList<string> options, int selectedIndex, Action<int>? onSelectedIndexChange,
        bool isEditable = false, string? text = null, Action<string>? onTextChange = null,
        bool enabled = true, double width = 200,
        double maxPopupHeight = double.PositiveInfinity, int maxVisibleItems = 0,
        string? placeholderText = null, TextStyle style = default) =>
        new Controls.ComboBox(options, selectedIndex, onSelectedIndexChange, isEditable, text,
            onTextChange, enabled, width, maxPopupHeight, maxVisibleItems, placeholderText, style);

    /// <summary>右键菜单（对应 WinUI3 <c>MenuFlyout</c> 右键形；浮层能力件、开闭自管，不进控件注册表）。</summary>
    public Element ContextMenu(
        Element content, IReadOnlyList<Element> items,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true) =>
        new Controls.ContextMenu(content, items, placementMode, enabled);

    /// <summary>通用浮层（对应 WinUI3 <c>Flyout</c>；浮层能力件、开闭自管，不进控件注册表）。</summary>
    public Element Flyout(
        Element anchor, Element content,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top,
        double offsetX = 0, double offsetY = 0, bool enabled = true) =>
        new Controls.Flyout(anchor, content, placementMode, offsetX, offsetY, enabled);

    /// <summary>工具提示（对应 WinUI3 <c>ToolTip</c>；浮层能力件、悬停延迟自管，不进控件注册表）。</summary>
    public Element Tooltip(
        Element content, string text, int initialDelayMillis = 500,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true) =>
        new Controls.Tooltip(content, text, initialDelayMillis, placementMode, enabled);

    /// <summary>滚动条（对应 Compose Desktop 的 <c>VerticalScrollbar</c>/<c>HorizontalScrollbar</c>）。</summary>
    public Element Scrollbar(
        ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical,
        double thickness = 12, Color? thumbColor = null, Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible) =>
        new Controls.Scrollbar(state, orientation, thickness, thumbColor, trackColor, visibility);

    /// <summary>模态对话框（对应 WinUI <c>ContentDialog</c>；居中、焦点陷阱、默认按钮回车）。</summary>
    public Element ContentDialog(bool isOpen, string? title, Element? content, string? primaryText = null, Action? onPrimaryClick = null, string? secondaryText = null, Action? onSecondaryClick = null, string? closeText = "关闭", Action? onCloseClick = null, Action? onCloseRequest = null, Action? onClosed = null, bool isLightDismissEnabled = false, bool enabled = true, Element? anchorContent = null, double maxHeight = 560) =>
        new Controls.ContentDialog(isOpen, title, content, primaryText, onPrimaryClick, secondaryText, onSecondaryClick, closeText, onCloseClick, onCloseRequest, onClosed, isLightDismissEnabled, enabled, anchorContent, maxHeight);

    /// <summary>教学提示（锚点浮层卡片；对应 WinUI <c>TeachingTip</c>）。</summary>
    public Element TeachingTip(Element anchor, string? title, string? subtitle, Element? content, bool isOpen, Action? onCloseRequest = null, string? actionText = null, Action? onActionClick = null, FlyoutPlacementMode placement = FlyoutPlacementMode.Top, bool enabled = true) =>
        new Controls.TeachingTip(anchor, title, subtitle, content, isOpen, onCloseRequest, actionText, onActionClick, placement, enabled);

    /// <summary>列表项（对应 WinUI <c>ListViewItem</c>；<paramref name="plain"/> 为 ListBox 项形）。</summary>
    public Element ListItem(bool selected, bool enabled = true, bool plain = false, Action? onClick = null, params Element[] children) =>
        new Controls.ListItem(selected, enabled, plain, onClick, children);

    /// <summary>列表视图（虚拟化 + 选中同步 + 方向键；对应 WinUI <c>ListView</c>）。</summary>
    public Element ListView(IReadOnlyList<Element> items, int selectedIndex, Action<int>? onSelectionChanged, bool enabled = true, ScrollOrientation orientation = ScrollOrientation.Vertical) =>
        new Controls.ListView(items, selectedIndex, onSelectionChanged, enabled, orientation);

    /// <summary>列表框（纯底选中形；对应 WinUI <c>ListBox</c>）。</summary>
    public Element ListBox(IReadOnlyList<Element> items, int selectedIndex, Action<int>? onSelectionChanged, bool enabled = true, ScrollOrientation orientation = ScrollOrientation.Vertical) =>
        new Controls.ListBox(items, selectedIndex, onSelectionChanged, enabled, orientation);

    /// <summary>树视图（展开/收起 + 节点选择；对应 WinUI <c>TreeView</c> 简化形）。</summary>
    public Element TreeView(IReadOnlyList<Controls.TreeItem> items, Action<Controls.TreeItem>? onSelectionChanged = null, bool enabled = true) =>
        new Controls.TreeView(items, onSelectionChanged, enabled);

    /// <summary>菜单栏（顶栏下拉；对应 WinUI <c>MenuBar</c>）。</summary>
    public Element MenuBar(IReadOnlyList<MenuBarItem> items, bool enabled = true) =>
        new Controls.MenuBar(items, enabled);

    /// <summary>命令栏（主命令 + 溢出菜单；对应 WinUI <c>CommandBar</c>）。</summary>
    public Element CommandBar(IReadOnlyList<CommandItem> primaryCommands, IReadOnlyList<CommandItem>? secondaryCommands = null, bool enabled = true) =>
        new Controls.CommandBar(primaryCommands, secondaryCommands, enabled);

    /// <summary>自动建议框（输入过滤建议；对应 WinUI <c>AutoSuggestBox</c>）。</summary>
    public Element AutoSuggestBox(string query, Action<string> onQueryChanged, IReadOnlyList<string> suggestions, Action<string>? onSuggestionChosen = null, string? placeholder = null, bool enabled = true, double width = 320) =>
        new Controls.AutoSuggestBox(query, onQueryChanged, suggestions, onSuggestionChosen, placeholder, enabled, width);

    /// <summary>标签视图（标签行 + 内容切换 + 关闭/新增；对应 WinUI <c>TabView</c>）。</summary>
    public Element TabView(IReadOnlyList<TabData> tabs, int selectedIndex, Action<int>? onSelectionChanged, Action? onAddTab = null, Action<int>? onCloseTab = null, bool enabled = true) =>
        new Controls.TabView(tabs, selectedIndex, onSelectionChanged, onAddTab, onCloseTab, enabled);

    /// <summary>轻提示条（自动关闭 + 操作钮；对应 Compose <c>Snackbar</c>）。</summary>
    public Element Snackbar(string message, bool isOpen, Action? onDismissRequest = null, string? actionText = null, Action? onActionClick = null, int durationMillis = 4000, bool enabled = true) =>
        new Controls.Snackbar(message, isOpen, onDismissRequest, actionText, onActionClick, durationMillis, enabled);

    /// <summary>导航视图（窗格 + 内容；对应 WinUI <c>NavigationView</c> 左窗格家族，SelectedTag 受控）。</summary>
    public Element NavigationView(
        IReadOnlyList<NavigationItem> menuItems, Element? content,
        string? selectedTag = null, Action<string?>? onSelectionChanged = null,
        Action<string?>? onItemInvoked = null,
        IReadOnlyList<NavigationItem>? footerMenuItems = null,
        Element? header = null, Element? paneHeader = null, Element? paneFooter = null,
        Element? paneCustomContent = null, Element? autoSuggestBox = null,
        string? paneTitle = null,
        bool isBackButtonVisible = false, bool isBackEnabled = true, Action? onBackRequested = null,
        bool isPaneToggleButtonVisible = true,
        bool isPaneOpen = true, Action<bool>? onPaneOpenChanged = null,
        NavigationViewPaneDisplayMode paneDisplayMode = NavigationViewPaneDisplayMode.Auto,
        double openPaneLength = 320, double compactPaneLength = 48,
        double expandedModeThresholdWidth = 1008, double compactModeThresholdWidth = 641,
        bool isSettingsVisible = false, bool enabled = true) =>
        new Controls.NavigationView(menuItems, content, selectedTag, onSelectionChanged, onItemInvoked,
            footerMenuItems, header, paneHeader, paneFooter, paneCustomContent, autoSuggestBox,
            paneTitle, isBackButtonVisible, isBackEnabled, onBackRequested, isPaneToggleButtonVisible,
            isPaneOpen, onPaneOpenChanged, paneDisplayMode, openPaneLength, compactPaneLength,
            expandedModeThresholdWidth, compactModeThresholdWidth, isSettingsVisible, enabled);

    /// <summary>日历视图元素面（对应 WinUI <c>CalendarView</c>；打开行为由宿主 Popup 承担）。</summary>
    public Element CalendarView(DateOnly? selectedDate, Action<DateOnly>? onDateSelected = null, DateOnly? today = null, bool enabled = true, TextStyle style = default) =>
        new Controls.CalendarView(selectedDate, onDateSelected, today, enabled, style);

    /// <summary>带边框样式的文本字段（对应 WinUI <c>TextBox</c>；纯输入用 <see cref="TextInput"/> 元素）。</summary>
    public Element TextField(
        string value, Action<string> onValueChange, string? placeholder = null,
        TextStyle style = default, bool enabled = true, bool singleLine = true,
        bool password = false, Action? onDone = null) =>
        new Controls.TextField(value, onValueChange, placeholder, style, enabled, singleLine, password, onDone);

    /// <summary>日期选择器（对应 WinUI <c>CalendarDatePicker</c> 只读形；展开态调用方持有）。</summary>
    public Element DatePicker(
        DateOnly? selectedDate, bool expanded, Action onToggleExpand, Action<DateOnly> onDateSelected,
        Action? onDismissRequest = null, Action? onClosed = null, DateOnly? today = null,
        string placeholder = "", double width = 200, bool enabled = true, TextStyle style = default) =>
        new Controls.DatePicker(selectedDate, expanded, onToggleExpand, onDateSelected,
            onDismissRequest, onClosed, today, placeholder, width, enabled, style);

    /// <summary>时间选择器（对应 WinUI <c>TimePicker</c> 只读形；展开态调用方持有）。</summary>
    public Element TimePicker(
        TimeOnly value, bool expanded, Action onToggleExpand, Action<TimeOnly> onValueChange,
        Action? onDismissRequest = null, Action? onClosed = null, int minuteStep = 1,
        double width = 200, bool enabled = true, TextStyle style = default) =>
        new Controls.TimePicker(value, expanded, onToggleExpand, onValueChange,
            onDismissRequest, onClosed, minuteStep, width, enabled, style);

    /// <summary>数值框（对应 WinUI <c>NumberBox</c>；三模式步进钮）。</summary>
    public Element NumberBox(
        float value, Action<float>? onValueChange, float min = 0f, float max = 100f, float step = 1f,
        string? header = null,
        NumberBoxSpinButtonPlacementMode spinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        bool enabled = true, double width = 160, TextStyle style = default) =>
        new Controls.NumberBox(value, onValueChange, min, max, step, header, spinButtonPlacementMode, enabled, width, style);

    /// <summary>日历日期选择器（对应 WinUI <c>CalendarDatePicker</c>；展开态调用方持有，选中默认收起）。</summary>
    public Element CalendarDatePicker(
        DateOnly? date, bool expanded, Action onToggleExpand, Action<DateOnly> onDateSelected,
        Action? onDismissRequest = null, Action? onClosed = null, DateOnly? today = null,
        string placeholder = "", double width = 200, bool enabled = true, bool closeOnSelect = true,
        TextStyle style = default) =>
        new Controls.CalendarDatePicker(date, expanded, onToggleExpand, onDateSelected,
            onDismissRequest, onClosed, today, placeholder, width, enabled, closeOnSelect, style);

    /// <summary>网格项（对应 WinUI <c>GridViewItem</c>；选中强调底 + 边框）。</summary>
    public Element GridViewItem(
        bool selected, bool enabled = true, Action? onClick = null,
        IReadOnlyList<Element>? children = null) =>
        new Controls.GridViewItem(selected, enabled, onClick, children);

    /// <summary>网格视图（虚拟化网格 + 选中同步 + 方向键；对应 WinUI <c>GridView</c>）。</summary>
    public Element GridView(
        IReadOnlyList<Element> items, int selectedIndex, Action<int>? onSelectionChanged,
        int columns = 3, double spacing = 8, double crossSpacing = 8, bool enabled = true,
        ScrollOrientation orientation = ScrollOrientation.Vertical) =>
        new Controls.GridView(items, selectedIndex, onSelectionChanged, columns, spacing, crossSpacing, enabled, orientation);

    /// <summary>拆分视图（窗格 + 内容；对应 WinUI <c>SplitView</c>）。</summary>
    public Element SplitView(
        Element paneContent, Element content, bool isPaneOpen,
        double paneLength = 320, double compactPaneLength = 48,
        SplitViewDisplayMode displayMode = SplitViewDisplayMode.Inline, bool enabled = true) =>
        new Controls.SplitView(paneContent, content, isPaneOpen, paneLength, compactPaneLength, displayMode, enabled);

    /// <summary>辅助芯片（图标 + 标签；对照 Compose AssistChip）。</summary>
    public Element AssistChip(string label, Action? onClick = null, Element? leadingIcon = null, bool enabled = true) =>
        new Controls.AssistChip(label, onClick, leadingIcon, enabled);

    /// <summary>筛选芯片（点击切换选中；对照 Compose FilterChip）。</summary>
    public Element FilterChip(string label, bool selected, Action<bool>? onSelected = null, Element? leadingIcon = null, bool enabled = true) =>
        new Controls.FilterChip(label, selected, onSelected, leadingIcon, enabled);

    /// <summary>输入芯片（前置元素 + 标签 + 关闭钮；对照 Compose InputChip）。</summary>
    public Element InputChip(string label, Action? onClick = null, Action? onClose = null, Element? leadingElement = null, bool enabled = true) =>
        new Controls.InputChip(label, onClick, onClose, leadingElement, enabled);

    /// <summary>建议芯片（纯标签；对照 Compose SuggestionChip）。</summary>
    public Element SuggestionChip(string label, Action? onClick = null, bool enabled = true) =>
        new Controls.SuggestionChip(label, onClick, enabled);

    /// <summary>轮播（分页 + 指示点；对照 Compose Carousel）。</summary>
    public Element Carousel(
        IReadOnlyList<Element> items, int selectedIndex, Action<int>? onSelectionChanged,
        double? itemWidth = null, double itemSpacing = 0, double? width = null, double? height = null,
        bool showIndicator = true, bool enabled = true) =>
        new Controls.Carousel(items, selectedIndex, onSelectionChanged, itemWidth, itemSpacing, width, height, showIndicator, enabled);

    /// <summary>均匀网格（等分行列；对应 WinUI <c>UniformGrid</c>）。</summary>
    public Element UniformGrid(
        IReadOnlyList<Element> children, int columns = 0, int rows = 0, double spacing = 0,
        double? width = null, double? height = null) =>
        new Controls.UniformGrid(children, columns, rows, spacing, width, height);

    /// <summary>标题栏（标题/副标题/头内容/标题栏按钮回调；对应 WinUI <c>TitleBar</c>）。</summary>
    public Element TitleBar(
        string? title = null, string? subtitle = null, Element? icon = null, Element? headerContent = null,
        bool isBackButtonVisible = false, bool isBackEnabled = true, Action? onBackRequested = null,
        bool isPaneToggleButtonVisible = false, bool isPaneToggleEnabled = true, Action? onPaneToggleRequested = null,
        bool showCaptionButtons = false, Action? onMinimize = null, Action? onMaximize = null,
        Action? onClose = null, double height = 48, bool enabled = true) =>
        new Controls.TitleBar(title, subtitle, icon, headerContent, isBackButtonVisible, isBackEnabled,
            onBackRequested, isPaneToggleButtonVisible, isPaneToggleEnabled, onPaneToggleRequested,
            showCaptionButtons, onMinimize, onMaximize, onClose, height, enabled);

    /// <summary>环境文本样式作用域（子树文本逐字段继承；对应 Compose LocalTextStyle 提供者）。</summary>
    public Element TextStyleProvider(TextStyle style, IReadOnlyList<Element> children) =>
        new Controls.TextStyleProvider(style, children);

    /// <summary>图标（矢量图 + 染色；对应 Compose <c>Icon(ImageVector)</c>）。</summary>
    public Element Icon(VectorImage image, double size = 16, Color? tint = null, bool enabled = true, string? contentDescription = null) =>
        new Controls.Icon(image, size, tint, enabled, contentDescription);

    /// <summary>颜色选择器（光谱 + 色相 + 预览 + 通道字段；对应 WinUI <c>ColorPicker</c>，不编辑 Alpha）。</summary>
    public Element ColorPicker(Color value, Action<Color>? onValueChange, bool enabled = true, bool showChannelFields = true) =>
        new Controls.ColorPicker(value, onValueChange, enabled, showChannelFields);

    /// <summary>超链接按钮（强调色文本 + 悬停下划线；对应 WinUI <c>HyperlinkButton</c>）。</summary>
    public Element HyperlinkButton(Action? onClick, bool enabled = true, params Element[] children) =>
        new Controls.HyperlinkButton(onClick, enabled, children);

    /// <summary>内联超链接文本（常下划线强调色；对应 WinUI <c>Hyperlink</c>）。</summary>
    public Element Hyperlink(string text, Action? onClick, bool enabled = true, TextStyle style = default) =>
        new Controls.Hyperlink(text, onClick, enabled, style);

    /// <summary>切换按钮（按下后保持选中态；对应 WinUI <c>ToggleButton</c>）。</summary>
    public Element ToggleButton(bool isChecked, Action<bool>? onCheckedChange, bool enabled = true, params Element[] children) =>
        new Controls.ToggleButton(isChecked, onCheckedChange, enabled, children);

    /// <summary>重复按钮（按住重复触发；对应 WinUI <c>RepeatButton</c>）。</summary>
    public Element RepeatButton(Action? onClick, bool enabled = true, int delayMillis = 400, int intervalMillis = 50, params Element[] children) =>
        new Controls.RepeatButton(onClick, enabled, delayMillis, intervalMillis, children);

    /// <summary>下拉按钮（点击展开浮层内容；对应 WinUI <c>DropDownButton</c>）。</summary>
    public Element DropDownButton(Element? content = null, bool enabled = true, Action? onDismissRequest = null, params Element[] children) =>
        new Controls.DropDownButton(content, enabled, onDismissRequest, children);

    /// <summary>分离按钮（主段点击 + 箭头段展开浮层；对应 WinUI <c>SplitButton</c>）。</summary>
    public Element SplitButton(Action? onClick, Element? content = null, bool enabled = true, params Element[] children) =>
        new Controls.SplitButton(onClick, content, enabled, children);

    /// <summary>单选组（组头 + 纵/横排列单选；对应 WinUI <c>RadioButtons</c>）。</summary>
    public Element RadioButtons(IReadOnlyList<string> options, int selectedIndex, Action<int>? onSelectionChanged, string? header = null, bool enabled = true, bool vertical = true) =>
        new Controls.RadioButtons(options, selectedIndex, onSelectionChanged, header, enabled, vertical);

    /// <summary>密码框（样式壳 TextField 的密码形态；对应 WinUI <c>PasswordBox</c>）。</summary>
    public Element PasswordBox(string value, Action<string> onValueChange, string? placeholder = null, bool enabled = true, Action? onDone = null) =>
        new Controls.PasswordBox(value, onValueChange, placeholder, enabled, onDone);

    /// <summary>分割线（对应 Compose <c>HorizontalDivider/VerticalDivider</c>）。</summary>
    public Element Divider(bool vertical = false, double thickness = 1, Color? color = null) =>
        new Controls.Divider(vertical, thickness, color);

    /// <summary>卡片（投影/填充/描边三变体；对应 WinUI 通用卡面与 Compose <c>Card</c>）。</summary>
    public Element Card(CardVariant variant, Action? onClick = null, bool enabled = true, double padding = 16, params Element[] children) =>
        new Controls.Card(variant, onClick, enabled, padding, children);

    /// <summary>图标按钮（透明底方形按钮；对应 Compose <c>IconButton</c> / WinUI AppBarButton）。</summary>
    public Element IconButton(Action? onClick, bool enabled = true, params Element[] children) =>
        new Controls.IconButton(onClick, enabled, children);

    /// <summary>徽章（内容为空为圆点、否则计数胶囊；对应 WinUI <c>StatusBadge</c>）。</summary>
    public Element Badge(string? content = null, Color? background = null, Color? foreground = null, double dotSize = 8) =>
        new Controls.Badge(content, background, foreground, dotSize);

    /// <summary>头像（圆形底 + 单字缩写；对应 WinUI <c>PersonPicture</c>）。</summary>
    public Element PersonPicture(string? initials = null, double size = 40, Color? background = null) =>
        new Controls.PersonPicture(initials, size, background);

    /// <summary>信息提醒条（对应 WinUI <c>InfoBar</c>）。</summary>
    public Element InfoBar(InfoBarSeverity severity, string title, string? message = null, bool isOpen = true, Action? onCloseRequest = null, string? actionText = null, Action? onActionClick = null, bool enabled = true) =>
        new Controls.InfoBar(severity, title, message, isOpen, onCloseRequest, actionText, onActionClick, enabled);

    /// <summary>面包屑条（对应 WinUI <c>BreadcrumbBar</c>）。</summary>
    public Element BreadcrumbBar(IReadOnlyList<string> items, Action<int>? onItemClick = null, bool enabled = true) =>
        new Controls.BreadcrumbBar(items, onItemClick, enabled);

    /// <summary>选择条（胶囊单选行；对应 WinUI <c>SelectorBar</c>）。</summary>
    public Element SelectorBar(IReadOnlyList<string> items, int selectedIndex, Action<int>? onSelectionChanged, bool enabled = true) =>
        new Controls.SelectorBar(items, selectedIndex, onSelectionChanged, enabled);

    /// <summary>分段按钮（连体单选段；对应 Compose <c>SegmentedButton</c>）。</summary>
    public Element SegmentedButton(IReadOnlyList<string> items, int selectedIndex, Action<int>? onSelectionChanged, bool enabled = true) =>
        new Controls.SegmentedButton(items, selectedIndex, onSelectionChanged, enabled);

    /// <summary>底部导航栏（对应 Compose <c>NavigationBar</c>）。</summary>
    public Element NavigationBar(IReadOnlyList<string> labels, IReadOnlyList<Element?>? icons, int selectedIndex, Action<int>? onSelectedChange, bool enabled = true) =>
        new Controls.NavigationBar(labels, icons, selectedIndex, onSelectedChange, enabled);

    /// <summary>评分（星形行；对应 WinUI <c>RatingControl</c>）。</summary>
    public Element RatingControl(float value, Action<float>? onValueChange = null, bool enabled = true, int starCount = 5, double starSize = 24, double spacing = 4) =>
        new Controls.RatingControl(value, onValueChange, enabled, starCount, starSize, spacing);

    /// <summary>展开器（标题行 + 可展开内容；对应 WinUI <c>Expander</c>）。</summary>
    public Element Expander(string header, Element content, bool expanded, Action<bool>? onExpandedChanged, bool enabled = true) =>
        new Controls.Expander(header, content, expanded, onExpandedChanged, enabled);

    /// <summary>翻页视图（对应 WinUI <c>FlipView</c>，基 Pager）。</summary>
    public Element FlipView(IReadOnlyList<Element> items, int selectedIndex, Action<int>? onSelectionChanged, double? width = null, double? height = null) =>
        new Controls.FlipView(items, selectedIndex, onSelectionChanged, width, height);

    /// <summary>页指示点（对应 WinUI <c>PipsPager</c>，基 PagerState）。</summary>
    public Element PipsPager(PagerState state, int pageCount, double dotSize = 6, double spacing = 5, bool enabled = true) =>
        new Controls.PipsPager(state, pageCount, dotSize, spacing, enabled);

    /// <summary>组件卸载时调用所有已注册的清理函数�?/summary>
    public void DisposeEffects()
    {
        foreach (var slot in _slots)
        {
            slot.Cleanup?.Invoke();
            slot.Cleanup = null;
        }
    }

    private HookSlot NextSlot(string kind)
    {
        if (_cursor == _slots.Count)
        {
            var created = new HookSlot { Kind = kind };
            _slots.Add(created);
            _cursor++;
            return created;
        }

        var existing = _slots[_cursor];
        if (!string.Equals(existing.Kind, kind, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"钩子调用次序错位：槽位 #{_cursor} 首建时是 {existing.Kind}，本渲染调用的是 {kind}。" +
                "钩子必须每次渲染以相同无条件顶层顺序调用（条件分支内调用请改走状态值驱动的单次调用）。");
        }

        _cursor++;
        return existing;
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

