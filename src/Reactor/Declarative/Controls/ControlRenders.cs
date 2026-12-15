using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative.Controls;

/// <summary>全部函数组件渲染体（自原 *.cs 并入本文件）：生成 Element 类型经生成器落到本命名空间
/// （Reactor.Declarative.Controls.* 顶级类型）；本类 internal 仅作渲染体容器，不对外。</summary>
/// <summary>NavigationView 设置项标记（框架与 Gallery 外壳约定键）。</summary>
public static class NavigationViewTags
{
    /// <summary>设置项 Tag 值（选中映射用）。</summary>
    public const string Settings = "__settings";
}

internal static class ControlRenders
{
    /// <summary>AutoSuggestBox 键盘导航与失焦隐藏槽位：方向键在输入框与建议项间移焦
    /// （项非 Tab 停靠，Tab 移出两者即关下拉），宿主节点由头绘制回填。</summary>
    private sealed class AutoSuggestSlot
    {
        public Node? HeaderHost { get; set; }
        public Action<bool>? SetOpen { get; set; }
        public ScrollState? ScrollState { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>方向键导航（头与项共用）：Down 进/下移项、Up 上移、首项再 Up 回输入框；滚入视口。</summary>
        public bool OnNavKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            return keyEvent.Key switch
            {
                Key.Down => Navigate(down: true),
                Key.Up => Navigate(down: false),
                _ => false,
            };
        }

        public void OnFocusChanged(FocusState state)
        {
            if (state == FocusState.Inactive)
                CheckHide();
        }

        /// <summary>失焦隐藏：焦点既不在输入框也不在下拉内时关下拉
        /// （焦点事件在事务提交后派发，此刻所有者已是最终焦点，无需延迟判定）。</summary>
        void CheckHide()
        {
            if (HeaderHost is null || SetOpen is null)
                return;

            var focused = ResolveOwner(HeaderHost)?.FocusedNode;
            if (focused is not null &&
                (IsWithin(focused, HeaderHost) ||
                 (HeaderHost.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor && IsWithin(focused, anchor.ContentRoot))))
                return;

            SetOpen(false);
        }

        bool Navigate(bool down)
        {
            var anchor = HeaderHost?.Modifiers.Find<PopupAnchorModifierNode>();
            if (anchor is null || !anchor.IsOpen)
                return false;

            var items = CollectItemFocusables(anchor.ContentRoot);
            if (items.Count == 0)
                return false;

            var owner = ResolveOwner(HeaderHost!);
            // 目标表须在请求前包含刚展开的弹窗项（宿主布局趟会重建，导航手势可能赶在布局前到达）。
            owner?.RebuildTargets();
            var focused = owner?.Focused;
            var idx = focused is null ? -1 : items.FindIndex(f => ReferenceEquals(f, focused));
            if (!down && idx <= 0)
                return FocusHeaderInput();

            var next = down ? Math.Min(idx + 1, items.Count - 1) : idx - 1;
            if (next == idx)
                return false;

            items[next].RequestFocus();
            ScrollItemIntoView(items[next].Host);
            return true;
        }

        bool FocusHeaderInput()
        {
            var input = FindInput(HeaderHost);
            return input?.Modifiers.Find<Focusable>()?.RequestFocus() ?? false;
        }

        void ScrollItemIntoView(Node? itemHost)
        {
            if (itemHost is null || ScrollState is null)
                return;

            ScrollNode? scroll = null;
            for (var n = itemHost.Parent; n is not null; n = n.Parent)
            {
                if (n is ScrollNode found)
                {
                    scroll = found;
                    break;
                }
            }

            if (scroll is null)
                return;

            var item = itemHost.Bounds;
            var view = scroll.Bounds;
            if (item.Bottom > view.Bottom)
                ScrollState.ScrollTo(ScrollState.Offset + (float)(item.Bottom - view.Bottom));
            else if (item.Top < view.Top)
                ScrollState.ScrollTo(ScrollState.Offset - (float)(view.Top - item.Top));
        }

        static List<Focusable> CollectItemFocusables(Node root)
        {
            var result = new List<Focusable>();

            void Walk(Node n)
            {
                // 滚动容器自身的可聚焦不算项（键盘滚动用），其内容子层照常收集。
                if (n is not ScrollNode && n.Modifiers.Find<Focusable>() is { } f)
                    result.Add(f);

                foreach (var c in n.Children)
                    Walk(c);
            }

            Walk(root);
            return result;
        }

        static TextInputNode? FindInput(Node? root)
        {
            if (root is null)
                return null;

            if (root is TextInputNode input)
                return input;

            foreach (var c in root.Children)
            {
                if (FindInput(c) is { } found)
                    return found;
            }

            return null;
        }

        static FocusOwner? ResolveOwner(Node from)
        {
            var top = from;
            while (top.Parent is not null)
                top = top.Parent;

            return FocusOwner.Registry.TryGetValue(top, out var owner) ? owner : null;
        }

        static bool IsWithin(Node node, Node ancestor)
        {
            for (Node? n = node; n is not null; n = n.Parent)
            {
                if (ReferenceEquals(n, ancestor))
                    return true;
            }

            return false;
        }
    }

    [Composable]
    public static Element AutoSuggestBox_Render(
        RenderContext ctx, string query, Action<string> onQueryChanged,
        IReadOnlyList<string> suggestions, Action<string>? onSuggestionChosen = null,
        string? placeholder = null, bool enabled = true, double width = 320)
    {
        var (open, setOpen) = ctx.UseState(false);
        var slot = ctx.UseMemo(() => new AutoSuggestSlot());
        slot.SetOpen = setOpen;
        slot.Enabled = enabled;

        var filtered = new List<Element>();
        foreach (var suggestion in suggestions)
        {
            if (query.Length > 0 && !suggestion.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            var captured = suggestion;
            var item = new DropdownMenuItem(
                () =>
                {
                    if (!enabled)
                        return;
                    onSuggestionChosen?.Invoke(captured);
                    onQueryChanged(captured);
                    setOpen(false);
                },
                enabled,
                Children: new Element[] { new Text { Value = captured } },
                IsTabStop: false);
            filtered.Add(item with
            {
                Modifier = item.Modifier
                    .Then(new KeyHandlerElement(slot.OnNavKey))
                    .Then(new FocusEventElement(slot.OnFocusChanged)),
            });
        }

        var scrollState = ctx.UseMemo(() => new ScrollState());
        slot.ScrollState = scrollState;
        var expanded = open && filtered.Count > 0;

        // 不挂开焦桥接：展开时逻辑焦点保留在文本框（继续输入）；方向键导航与失焦隐藏经槽位（附加在头本身）。
        var headerBase = new TextBox(
            query,
            value =>
            {
                onQueryChanged(value);
                setOpen(true);
            },
            placeholder, default, enabled, true, null, SquareBottomCorners: expanded)
        {
            Modifier = Modifier.Empty
                .Then(new SizeElement(width, null)),
        };
        var header = headerBase.OnFocusEvent(slot.OnFocusChanged);
        header = header with
        {
            Modifier = header.Modifier
                .Then(new CustomDrawElement(slot, scope => slot.HeaderHost = scope.Node))
                .Then(new KeyHandlerElement(slot.OnNavKey)),
        };

        // WinUI：建议容器宽恒等于控件宽（原生代码 put_Width(ActualWidth)），列表高封顶
        // AutoSuggestListMaxHeight 374（容器上下内边距 2+2 另计）；展开时输入框底角与
        // 面板顶角同去圆角，拼成视觉整块（接缝底边一条直线贯通）。
        return AttachSelectionPopup(header, scrollState, expanded, filtered,
            onDismissRequest: () => setOpen(false), onClosed: null,
            maxPopupHeight: 378, anchorWidthExact: true, squareTopCorners: true);
    }

    [Composable]
    public static Element BreadcrumbBar_Render(
        RenderContext ctx, IReadOnlyList<string> items,
        Action<int>? onItemClick = null, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        var children = new System.Collections.Generic.List<Element>(items.Count * 2);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            if (i > 0)
            {
                children.Add(new Icon(
                    IconImages.ChevronRight12, 12, theme.TextFillColorTertiary, enabled));
            }

            children.Add(new Box {
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onItemClick?.Invoke(index);
                    }) { Enabled = enabled })
                    .Then(new PaddingElement(new Thickness(4, 2, 4, 2))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[i],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                }});
        }

        return new Row {
            Spacing = 4,
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = children};
    }

    private sealed class SelectorSlot
    {
        public int SelectedIndex { get; set; } = -1;
        public bool Enabled { get; set; } = true;
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        /// <summary>perf2026 选中指示 pill 的进度动画（每项一份；选中翻转时在渲染期启停，与模板 Storyboard 同步）。</summary>
        private readonly Dictionary<int, Animatable<float, AnimationVector1D>> _pillAnims = new();
        public HashSet<int> PillWasSelected { get; } = new();

        public Animatable<float, AnimationVector1D> PillAnimFor(int index, MonotonicFrameClock? clock)
        {
            if (!_pillAnims.TryGetValue(index, out var anim))
            {
                anim = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
                _pillAnims[index] = anim;
            }

            return anim;
        }

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }
    }

    [Composable]
    public static Element SelectorBar_Render(
        RenderContext ctx, IReadOnlyList<string> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled = true,
        SelectorBarStyle style = SelectorBarStyle.SelectorBar, Element? content = null)
    {
        var theme = ThemeAmbient.Current;
        var slot = ctx.UseMemo(() => new SelectorSlot());
        slot.SelectedIndex = selectedIndex;
        slot.Enabled = enabled;

        // perf2026 DefaultSelectorBarItemStyle：背景/边框全透明，选中仅底部 pill
        // （4×3→ScaleX 4=16px 宽、Opacity 0→1，167ms Spline(0,0,0,1)）；前景：常态/选中 Primary、
        // Hover Secondary、Pressed Tertiary（文本色在元素层定型，悬停/按下不随态变——与框架内其它控件一致，
        // 仅 pill 与焦点环随态）；内边距 12,10,12,7 + pill 行 3 = 底 10；焦点环内缩 2（FocusVisualMargin=-2）。
        Element SelectorItem(int index, bool selected)
        {
            var interaction = slot.For(index);
            var pillAnim = slot.PillAnimFor(index, ctx.FrameClock);
            if (selected && slot.PillWasSelected.Add(index))
            {
                pillAnim.SnapTo(0f);
                _ = RunSelectorPill(pillAnim);
            }
            else if (!selected && slot.PillWasSelected.Remove(index))
            {
                pillAnim.Stop();
            }

            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
            semantics.Set(SemanticsProperties.Selected, selected);

            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .CustomDraw(interaction, scope => DrawSelectorItem(scope, selected, enabled, interaction.Source, pillAnim))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, Holder = interaction })
                    .Then(new PaddingElement(new Thickness(12, 10, 12, 10))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[index],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                }};
        }

        Element SegmentedItem(int index, bool selected)
        {
            var interaction = slot.For(index);
            var radius = new CornerRadius(
                index == 0 ? 4 : 0,
                index == items.Count - 1 ? 4 : 0,
                index == items.Count - 1 ? 4 : 0,
                index == 0 ? 4 : 0);
            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
            semantics.Set(SemanticsProperties.Selected, selected);

            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .CustomDraw(interaction, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        // 分段选中态对标 ToggleButton 状态表（perf2026）：选中 Accent 族
                        //（Default/Secondary/Tertiary/Disabled），未选中 Control 族
                        //（Default/Secondary/Tertiary/Disabled）。此前选中误用未选中的悬停色
                        // ControlFillColorSecondary（亮色 F9@50% 叠在 #F3F3F3 底上几乎同色，选中不可见）。
                        var fill = !enabled
                            ? (selected ? theme.AccentFillColorDisabled : theme.ControlFillColorDisabled)
                            : selected
                                ? (state.Pressed ? theme.AccentFillColorTertiary
                                   : state.Hovered ? theme.AccentFillColorSecondary
                                   : theme.AccentFillColorDefault)
                                : (state.Pressed ? theme.ControlFillColorTertiary
                                   : state.Hovered ? theme.ControlFillColorSecondary
                                   : theme.ControlFillColorDefault);
                        scope.Fill(bounds, radius, fill);
                        scope.Stroke(bounds, radius, theme.CardStrokeColorDefault, 1);
                        if (state.KeyboardFocused)
                        {
                            var ringRadius = new CornerRadius(
                                radius.TopLeft + 1, radius.TopRight + 1, radius.BottomRight + 1, radius.BottomLeft + 1);
                            scope.Stroke(bounds.Inflate(Thickness.All(1)), ringRadius, theme.FocusStrokeColorOuter, 1);
                            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
                        }
                    })
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, Holder = interaction })
                    .Then(new MinSizeElement(null, 36))
                    .Then(new PaddingElement(new Thickness(12, 6, 12, 7))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[index],
                        Style = LocalTextStyle.Current with
                        {
                            // 选中段底为 Accent 填充，文本须用 TextOnAccent（ToggleButtonForegroundChecked）。
                            Color = selected
                                ? (enabled ? theme.TextOnAccentFillColorPrimary : theme.TextOnAccentFillColorDisabled)
                                : (enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled),
                        },
                    },
                }};
        }

        Element TabRowItem(int index, bool selected)
        {
            var interaction = slot.For(index);
            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
            semantics.Set(SemanticsProperties.Selected, selected);
            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .CustomDraw(interaction, scope => DrawTab(scope, selected, enabled, interaction.Source))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, Holder = interaction })
                    .Then(new MinSizeElement(null, 32))
                    .Then(new PaddingElement(new Thickness(16, 12, 16, 12))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[index],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled
                                ? (selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary)
                                : theme.TextFillColorDisabled,
                        },
                    },
                }};
        }

        var children = new System.Collections.Generic.List<Element>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var selected = i == selectedIndex;
            children.Add(style switch
            {
                SelectorBarStyle.Segmented => SegmentedItem(i, selected),
                SelectorBarStyle.TabRow => TabRowItem(i, selected),
                _ => SelectorItem(i, selected),
            });
        }

        Element bar;
        if (style == SelectorBarStyle.TabRow)
        {
            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.SelectableGroup, true);
            bar = new Row {
                Spacing = 0,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = new SemanticsElement(semantics),
                Children = children};
        }
        else
        {
            var groupSemantics = new SemanticsConfiguration();
            groupSemantics.Set(SemanticsProperties.SelectableGroup, true);
            Modifier barModifier = new SemanticsElement(groupSemantics);
            // perf2026：ItemsView Padding=SelectorBarPadding(0,4)，StackLayout 项间距 0。
            if (style == SelectorBarStyle.SelectorBar)
                barModifier = barModifier.Then(new PaddingElement(new Thickness(0, 4, 0, 4)));

            bar = new Row {
                Spacing = 0,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = barModifier,
                Children = children};
        }

        return content is null
            ? bar
            : new Column {
                Spacing = 8,
                Children = new Element[] { bar, content }};
    }

    /// <summary>胶囊展示动画规格（三控件共用，源自 perf2026 ComboBoxItemScaleAnimationDuration）：
    /// 167ms、Spline(0,0,0,1)（WinUiFastOutSlowIn）；进度同时驱动缩放（4px 基线→16px 满宽/高）与不透明度 0→1。
    /// SelectorBar 默认 pill 沿 X 轴、NavigationViewItem/ListViewItem 指示胶囊沿 Y 轴。</summary>
    private static readonly TweenSpec<float> CapsuleRevealSpec = new(167, easing: EasingFunctions.WinUiFastOutSlowIn);

    private static async Task RunCapsuleReveal(Animatable<float, AnimationVector1D> anim)
    {
        try
        {
            await anim.AnimateTo(1f, CapsuleRevealSpec);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task RunSelectorPill(Animatable<float, AnimationVector1D> anim) =>
        await RunCapsuleReveal(anim);

    /// <summary>
    /// 默认样式项绘制：仅选中 pill（底边居中 4→16 宽 ×3 高，Accent 默认/禁用色，透明度随进度）
    /// 与内缩 2 的键盘焦点环；背景/边框按模板恒透明。
    /// </summary>
    private static void DrawSelectorItem(
        DrawScope scope, bool selected, bool enabled, InteractionSource source,
        Animatable<float, AnimationVector1D> pillAnim)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;

        if (selected)
        {
            var progress = Math.Clamp(pillAnim.Value, 0f, 1f);
            if (progress > 0f)
            {
                var width = 4 + 12 * progress;
                var rect = new Rect(bounds.X + (bounds.Width - width) / 2, bounds.Bottom - 3, width, 3);
                var fill = (enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled)
                    .WithAlpha((byte)(255 * progress));
                // 胶囊：半径取高的一半（模板 RadiusX/Y 限幅后的满圆端视觉），此前半径 1 在真机上看不出圆角。
                scope.Fill(rect, CornerRadius.All(rect.Height / 2), fill);
            }
        }

        if (state.KeyboardFocused)
        {
            var ringRadius = Math.Max(0, UiTheme.ControlCornerRadius - 2);
            scope.Stroke(bounds.Inflate(Thickness.All(-2)), CornerRadius.All(ringRadius), theme.FocusStrokeColorOuter, 1);
        }
    }

    private sealed class NavigationBarSlot
    {
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }
    }

    /// <summary>
    /// 底部导航栏（对照 Fluent bottom-nav 规范：图标+标签+选中指示胶囊；无 WinUI 源）。
    /// 选中指示胶囊包住图标+标签整体（MinWidth 56、长标签撑宽；Accent 次级色），
    /// 未选中悬停/按下给胶囊 subtle 状态层；标签必须留在胶囊里（此前只包图标 56×32、
    /// 标签掉在胶囊外）；
    /// 每项可聚焦（键盘环 + Enter/Space 选中），语义 Tab+Selected、条容器 SelectableGroup。
    /// 指示胶囊滑动动画与 SelectorBar 胶囊移动一并留待后续（见 Plan §7.3）。
    /// </summary>
    [Composable]
    public static Element NavigationBar_Render(
        RenderContext ctx, IReadOnlyList<string> labels, IReadOnlyList<Element?>? icons,
        int selectedIndex, Action<int>? onSelectedChange, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        var slot = ctx.UseMemo(() => new NavigationBarSlot());

        var destinations = new System.Collections.Generic.List<Element>(labels.Count);
        for (var i = 0; i < labels.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var interaction = slot.For(i);

            var textColor = !enabled
                ? theme.TextFillColorDisabled
                : selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary;
            // 无图标时胶囊留空（此前拿标签首字兜底当图标：胶囊里一个「第」字、其余在胶囊外，
            // 与下方标签重复的观感即出于此）。图标由调用方经 Icons 传入（Segoe 字形）。
            var icon = icons is not null && i < icons.Count ? icons[i] : null;

            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
            semantics.Set(SemanticsProperties.Selected, selected);

            var label = new Text
            {
                Value = labels[i],
                Style = LocalTextStyle.Current with
                {
                    FontSize = 12,
                    Color = textColor,
                },
            };

            destinations.Add(new Box {
                Modifier = Modifier.Empty
                    .CustomDraw(interaction, scope =>
                    {
                        var state = interaction.Source.CaptureState(theme, enabled);
                        if (state.KeyboardFocused)
                        {
                            var bounds = scope.SpaceBounds;
                            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(6), theme.FocusStrokeColorOuter, 1);
                        }
                    })
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectedChange?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onSelectedChange?.Invoke(index);
                    }) { Enabled = enabled, Holder = interaction })
                    .Then(new PaddingElement(new Thickness(4, 4, 4, 4))),
                Children = new Element[]
                {
                    // 指示胶囊包图标+标签整体（此前只包图标的 56×32 盒、标签在其下方成列，
                    // 截图即标签全掉在胶囊外）：宽 MinSize 56（长标签时撑宽）、高随内容
                    // （图标16+间距2+标签行高+上下内边距 6+6），半径取高半即满圆端。
                    new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .CustomDraw(interaction, scope =>
                            {
                                if (!enabled)
                                    return;
                                var state = interaction.Source.CaptureState(theme, enabled);
                                var bounds = scope.SpaceBounds;
                                var pillRadius = CornerRadius.All(bounds.Height / 2);
                                if (selected)
                                    scope.Fill(bounds, pillRadius, theme.AccentFillColorSecondary);
                                else if (state.Pressed)
                                    scope.Fill(bounds, pillRadius, theme.SubtleFillColorTertiary);
                                else if (state.Hovered)
                                    scope.Fill(bounds, pillRadius, theme.SubtleFillColorSecondary);
                            })
                            .Then(new MinSizeElement(56, null))
                            .Then(new PaddingElement(new Thickness(10, 6, 10, 6))),
                        Children = new Element[]
                        {
                            new Column {
                                HorizontalContentAlignment = HorizontalAlignment.Center,
                                Spacing = 2,
                                Children = icon is null
                                    ? new Element[] { label }
                                    : new Element[] { icon, label },
                            },
                        }},
                }});
        }

        var groupSemantics = new SemanticsConfiguration();
        groupSemantics.Set(SemanticsProperties.SelectableGroup, true);

        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.Zero, theme.SolidBackgroundFillColorBase);
                    scope.Stroke(
                        new Rect(bounds.X, bounds.Y, bounds.Width, 1),
                        CornerRadius.Zero,
                        theme.DividerStrokeColorDefault,
                        1);
                }))
                .Then(new MinSizeElement(null, 64))
                .Then(new PaddingElement(new Thickness(8, 4, 8, 6))),
            Children = new Element[]
            {
                new Row {
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = new SemanticsElement(groupSemantics),
                    Children = destinations},
            }};
    }

    /// <summary>超链接槽位：共享交互源 + 激活回调；下划线绘制按模式（按钮：悬停/聚焦时下划线；内联链接：常下划线）。</summary>
    private sealed class HyperlinkSlot
    {
        public required InteractionState Interaction { get; init; }
        public Action? Activate { get; set; }
        public bool Enabled { get; set; } = true;
        public bool AlwaysUnderline { get; set; }

        public void Draw(DrawScope scope)
        {
            if (!Enabled)
                return;

            var theme = ThemeAmbient.Current;
            var state = Interaction.Source.CaptureState(theme, Enabled);
            if (!AlwaysUnderline && !state.Hovered && !state.KeyboardFocused)
                return;

            var bounds = scope.SpaceBounds;
            scope.Fill(
                new Rect(bounds.X + 1, bounds.Bottom - 1, Math.Max(0, bounds.Width - 2), 1),
                CornerRadius.Zero,
                theme.AccentTextFillColorPrimary);
        }
    }

    [Composable]
    public static Element HyperlinkButton_Render(
        RenderContext ctx, Action? onClick, bool enabled = true,
        IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new HyperlinkSlot { Interaction = interaction });
        slot.Enabled = enabled;
        slot.AlwaysUnderline = false;
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot })
                .Then(new PaddingElement(new Thickness(0, 2, 0, 2))),
            Children = children ?? Array.Empty<Element>()};
    }

    // 原名 Hyperlink_Render（生成 Controls.Hyperlink）与 RichInline 超链接（Reactor.Declarative.Hyperlink，
    // WinUI Hyperlink 内联）命名冲突，且 WinUI 中 Hyperlink 仅为内联、独立控件是 HyperlinkButton，
    // 故文本型独立链接改名 HyperlinkText。
    [Composable]
    public static Element HyperlinkText_Render(
        RenderContext ctx, string text, Action? onClick,
        bool enabled = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new HyperlinkSlot { Interaction = interaction });
        slot.Enabled = enabled;
        slot.AlwaysUnderline = true;
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var theme = ThemeAmbient.Current;
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot }),
            Children = new Element[]
            {
                new Text { Value = text, Style = effectiveStyle.WithColor(theme.AccentTextFillColorPrimary) },
            }};
    }

    /// <summary>切换按钮槽位（兼作 KeyActivate 持有者）。</summary>
    private sealed class ToggleButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool IsChecked { get; set; }
        public bool Enabled { get; set; } = true;
        public Action? Activate { get; set; }
    }

    [Composable]
    public static Element ToggleButton_Render(
        RenderContext ctx, bool isChecked, Action<bool>? onCheckedChange,
        bool enabled = true, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ToggleButtonSlot { Interaction = interaction });
        slot.IsChecked = isChecked;
        slot.Enabled = enabled;
        slot.Activate = () =>
        {
            if (enabled)
                onCheckedChange?.Invoke(!isChecked);
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(
            SemanticsProperties.ToggleableState,
            isChecked ? ToggleableState.On : ToggleableState.Off);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawButton(scope, isChecked ? ButtonVariant.Filled : ButtonVariant.Outlined, enabled, false, interaction.Source))
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = children ?? Array.Empty<Element>()};
    }

    /// <summary>重复按钮槽位：按住期间按延迟+间隔重复触发（代次防串扰，帧时钟驱动）。</summary>
    private sealed class RepeatButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public Animatable<float, AnimationVector1D>? DelayAnimatable { get; set; }
        public Action? OnClick { get; set; }
        public bool Enabled { get; set; } = true;
        public int DelayMillis { get; set; } = 400;
        public int IntervalMillis { get; set; } = 50;
        public Node? Host { get; set; }
        public bool Pressed { get; set; }
        public int Generation { get; set; }

        public void Draw(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);
            var pressed = Enabled && Pressed;
            var background = !Enabled ? theme.ControlFillColorDisabled
                : pressed ? theme.ControlFillColorTertiary
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, background);
            scope.Stroke(bounds, radius, Enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled, 1);
            if (state.KeyboardFocused)
            {
                scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
            }
        }

        public void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (!Enabled || !change.Pressed)
                        return;
                    Pressed = true;
                    var generation = ++Generation;
                    OnClick?.Invoke();
                    change.Consume();
                    _ = RepeatLoopAsync(generation);
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    if (Pressed)
                    {
                        Pressed = false;
                        Generation++;
                        DelayAnimatable?.Stop();
                        Host?.InvalidateDraw();
                    }
                    break;
            }
        }

        async Task RepeatLoopAsync(int generation)
        {
            var animatable = DelayAnimatable;
            if (animatable is null)
                return;

            try
            {
                animatable.SnapTo(0f);
                await animatable.AnimateTo(1f, new TweenSpec<float>(1, DelayMillis, EasingFunctions.Linear));
                while (Pressed && Enabled && generation == Generation)
                {
                    OnClick?.Invoke();
                    animatable.SnapTo(0f);
                    await animatable.AnimateTo(1f, new TweenSpec<float>(1, IntervalMillis, EasingFunctions.Linear));
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    [Composable]
    public static Element RepeatButton_Render(
        RenderContext ctx, Action? onClick, bool enabled = true,
        int delayMillis = 400, int intervalMillis = 50,
        IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new RepeatButtonSlot { Interaction = interaction });
        slot.DelayAnimatable = ctx.UseAnimatable(0f, TwoWayConverters.Float);
        slot.Enabled = enabled;
        slot.OnClick = onClick;
        slot.DelayMillis = delayMillis;
        slot.IntervalMillis = intervalMillis;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new PointerHandlerElement(slot.OnPointer))
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = children ?? Array.Empty<Element>()};
    }

    /// <summary>下拉按钮槽位（兼作 KeyActivate 持有者）。</summary>
    private sealed class DropDownButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public Action? Activate { get; set; }
    }

    static Container ChevronBox(bool expanded, bool enabled, InteractionSource? source = null,
        HorizontalAlignment horizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment verticalAlignment = VerticalAlignment.Top)
    {
        return new Box {
            HorizontalContentAlignment = horizontalAlignment,
            VerticalContentAlignment = verticalAlignment,
            Modifier = new CustomDrawElement(null, scope =>
            {
                var theme = ThemeAmbient.Current;
                var bounds = scope.SpaceBounds;
                // 箭头段前景（SplitButton 模板）：按下/浮层打开时为三级文本色，其余为二级文本色。
                var color = !enabled ? theme.TextFillColorDisabled
                    : source is not null && (expanded || source.CaptureState(theme, enabled).Pressed)
                        ? theme.TextFillColorTertiary
                        : theme.TextFillColorSecondary;
                scope.FillGlyph(
                    expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                    new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                    color);
            }).Then(new SizeElement(12, 12))};
    }

    [Composable]
    public static Element DropDownButton_Render(
        RenderContext ctx, Element? content = null, bool enabled = true,
        Action? onDismissRequest = null, IReadOnlyList<Element>? children = null)
    {
        var (open, setOpen) = ctx.UseState(false);
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new DropDownButtonSlot { Interaction = interaction });
        slot.Activate = () =>
        {
            if (enabled)
                setOpen(!open);
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, open);

        var rowChildren = new System.Collections.Generic.List<Element>();
        if (children is not null)
            rowChildren.AddRange(children);
        rowChildren.Add(new Box {
            Modifier = new SizeElement(4, 1)});
        rowChildren.Add(ChevronBox(open, enabled));

        var button = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawButton(scope, ButtonVariant.Outlined, enabled, false, interaction.Source))
                .Then(new ClickableElement(slot.Activate!) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = new Element[]
            {
                new Row {
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Spacing = 4,
                    Children = rowChildren},
            }};

        var scrollState = ctx.UseMemo(() => new ScrollState());
        if (content is null)
            return button;

        return AttachSelectionPopup(button, scrollState, open, new Element[] { content }, () =>
        {
            setOpen(false);
            onDismissRequest?.Invoke();
        }, onClosed: null);
    }

    /// <summary>分离按钮槽位：主段与箭头段各一份交互源。</summary>
    private sealed class SplitButtonSlot
    {
        public required InteractionState Primary { get; init; }
        public required InteractionState Chevron { get; init; }
        public Action? OnPrimary { get; set; }
        public Action? Toggle { get; set; }
        public bool FlyoutOpen { get; set; }
        public bool Enabled { get; set; } = true;
    }

    // SplitButton 模板尺寸（SplitButton_themeresources.xaml）：主段 MinWidth 35、箭头段宽 35、Padding 11,6,11,7、箭头右距 12。
    private static readonly Thickness SplitButtonPadding = new(11, 6, 11, 7);
    private const double SplitButtonPrimaryMinWidth = 35;
    private const double SplitButtonSecondaryWidth = 35;

    /// <summary>
    /// 分段绘制（对照 SplitButton.xaml 模板）：每段独立背景（ControlFill 状态色）+ 半边框（主段 1,1,0,1 / 箭头段 0,1,1,1，
    /// 圆角 4,0,0,4 / 0,4,4,0），接缝由 1px 分割列承担。边框色各状态在主题资源中同为 ControlElevationBorder/ControlStrokeColorDefault，
    /// 按现有按钮口径取 ControlStrokeColorDefault 实色近似。FlyoutOpen 时两段同为按下色。
    /// </summary>
    static void DrawSplitSegment(DrawScope scope, VisualState state, bool isPrimary, bool flyoutOpen)
    {
        var theme = state.Theme;
        var bounds = scope.SpaceBounds;
        var r = UiTheme.ControlCornerRadius;
        var radius = isPrimary
            ? new CornerRadius(r, 0, 0, r)
            : new CornerRadius(0, r, r, 0);

        if (state.Enabled)
        {
            var background = state.Pressed || flyoutOpen ? theme.ControlFillColorTertiary
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, background);
        }

        // 边框中心线矩形：内缩 0.5 使 1px 描边完整落在段内（接缝侧端点止于分割列前）。
        var borderRect = new Rect(bounds.X + 0.5, bounds.Y + 0.5, bounds.Width - 1, bounds.Height - 1);
        StrokeSplitBorder(scope, borderRect, isPrimary, r, theme.ControlStrokeColorDefault);

        if (state.KeyboardFocused)
        {
            // 焦点外环只向外侧扩张（接缝侧不越界），内环与边框同矩形。
            var outerRect = isPrimary
                ? new Rect(bounds.X - 1, bounds.Y - 1, bounds.Width + 1, bounds.Height + 2)
                : new Rect(bounds.X, bounds.Y - 1, bounds.Width + 1, bounds.Height + 2);
            StrokeSplitBorder(scope, outerRect, isPrimary, r + 1, theme.FocusStrokeColorOuter);
            StrokeSplitBorder(scope, borderRect, isPrimary, r, theme.FocusStrokeColorInner);
        }
    }

    /// <summary>描外侧三边（主段左/上/下，箭头段右/上/下），接缝侧开口；rect 为描边中心线矩形。</summary>
    static void StrokeSplitBorder(DrawScope scope, Rect bounds, bool isPrimary, double radius, Color color)
    {
        var x0 = bounds.X;
        var x1 = bounds.X + bounds.Width;
        var y0 = bounds.Y;
        var y1 = bounds.Y + bounds.Height;
        var r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
        PathNode[] path = isPrimary
            ? new PathNode[]
            {
                new PathNode.MoveTo(x1, y0),
                new PathNode.LineTo(x0 + r, y0),
                new PathNode.QuadTo(x0, y0, x0, y0 + r),
                new PathNode.LineTo(x0, y1 - r),
                new PathNode.QuadTo(x0, y1, x0 + r, y1),
                new PathNode.LineTo(x1, y1),
            }
            : new PathNode[]
            {
                new PathNode.MoveTo(x0, y0),
                new PathNode.LineTo(x1 - r, y0),
                new PathNode.QuadTo(x1, y0, x1, y0 + r),
                new PathNode.LineTo(x1, y1 - r),
                new PathNode.QuadTo(x1, y1, x1 - r, y1),
                new PathNode.LineTo(x0, y1),
            };
        scope.StrokePath(path, color, 1);
    }

    [Composable]
    public static Element SplitButton_Render(
        RenderContext ctx, Action? onClick, Element? content = null, bool enabled = true,
        IReadOnlyList<Element>? children = null)
    {
        var (open, setOpen) = ctx.UseState(false);
        var primaryInteraction = ctx.UseInteraction();
        var chevronInteraction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SplitButtonSlot { Primary = primaryInteraction, Chevron = chevronInteraction });
        slot.Enabled = enabled;
        slot.FlyoutOpen = open;
        slot.OnPrimary = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };
        slot.Toggle = () =>
        {
            if (enabled)
                setOpen(!open);
        };

        var primarySemantics = new SemanticsConfiguration();
        primarySemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        var chevronSemantics = new SemanticsConfiguration();
        chevronSemantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        chevronSemantics.Set(SemanticsProperties.Expanded, open);

        var primary = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawSplitSegment(scope,
                    slot.Primary.Source.CaptureState(ThemeAmbient.Current, slot.Enabled), true, slot.FlyoutOpen))
                .Then(new ClickableElement(slot.OnPrimary!) { Enabled = enabled, InteractionSource = primaryInteraction.Source })
                .Then(new FocusableElement(existingNode: primaryInteraction.Focusable))
                .Then(new SemanticsElement(primarySemantics))
                .Then(new KeyActivateElement(slot.OnPrimary!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(SplitButtonPrimaryMinWidth, ButtonMinHeight))
                .Then(new PaddingElement(SplitButtonPadding)),
            Children = children ?? Array.Empty<Element>()};

        // 分割列（模板 Separator 列宽 1，DividerBackgroundGrid 全高描线）。
        var divider = new Box {
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope =>
                {
                    var b = scope.SpaceBounds;
                    scope.Fill(new Rect(b.X, b.Y, 1, b.Height), CornerRadius.Zero, ThemeAmbient.Current.ControlStrokeColorDefault);
                })
                .Then(new SizeElement(1, null))};

        var chevron = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawSplitSegment(scope,
                    slot.Chevron.Source.CaptureState(ThemeAmbient.Current, slot.Enabled), false, slot.FlyoutOpen))
                .Then(new ClickableElement(slot.Toggle!) { Enabled = enabled, InteractionSource = chevronInteraction.Source })
                .Then(new FocusableElement(existingNode: chevronInteraction.Focusable))
                .Then(new SemanticsElement(chevronSemantics))
                .Then(new KeyActivateElement(slot.Toggle!) { Enabled = enabled, Holder = slot })
                .Then(new SizeElement(SplitButtonSecondaryWidth, null))
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(new Thickness(0, 0, 12, 0))),
            Children = new Element[]
            {
                ChevronBox(open, enabled, chevronInteraction.Source, HorizontalAlignment.Right, VerticalAlignment.Center),
            }};

        var row = new Row {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { primary, divider, chevron }};

        var scrollState = ctx.UseMemo(() => new ScrollState());
        if (content is null)
            return row;

        return AttachSelectionPopup(row, scrollState, open, new Element[] { content },
            onDismissRequest: () => setOpen(false), onClosed: null);
    }

    [Composable]
    public static Element CalendarView_Render(
        RenderContext ctx, DateOnly? selectedDate, Action<DateOnly>? onDateSelected = null,
        DateOnly? today = null, bool enabled = true, TextStyle style = default)
    {
        return new CalendarGrid
        {
            SelectedDate = selectedDate,
            Today = today,
            OnDateSelected = date => onDateSelected?.Invoke(date),
            Enabled = enabled,
            Style = style,
        };
    }

    /// <summary>芯片槽位（持有关闭钮交互对，供绘制读悬停/按下态）。</summary>
    private sealed class ChipSlot
    {
        public required InteractionState Interaction { get; init; }
        public InteractionState? CloseInteraction { get; init; }
        public bool Selected { get; set; }
        public bool Enabled { get; set; } = true;
    }

    static Element ChipCore(
        InteractionState interaction, string label, bool selected, bool selectable, bool enabled,
        Action? onClick, Element? leading, Action? onClose, InteractionState? closeInteraction)
    {
        var theme = ThemeAmbient.Current;
        var slot = new ChipSlot { Interaction = interaction, CloseInteraction = closeInteraction, Selected = selected, Enabled = enabled };

        // 前导视觉：可选型选中时对勾替换前导图标（Material3 FilterChip/InputChip 语义）。
        Element? leadVisual = selected && selectable
            ? new Icon(IconImages.Check16, 16, theme.TextOnAccentFillColorPrimary, true)
            : leading;
        var hasLead = leadVisual is not null;

        var children = new System.Collections.Generic.List<Element>();
        if (leadVisual is not null)
            children.Add(leadVisual);

        children.Add(new Text
        {
            Value = label,
            Style = LocalTextStyle.Current with
            {
                Color = !enabled ? theme.TextFillColorDisabled
                    : selected ? theme.TextOnAccentFillColorPrimary
                    : theme.TextFillColorPrimary,
            },
        });

        if (onClose is not null)
        {
            var closeSemantics = new SemanticsConfiguration();
            closeSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            children.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .CustomDraw(slot, scope =>
                    {
                        var b = scope.SpaceBounds;
                        var st = closeInteraction?.Source.CaptureState(ThemeAmbient.Current, enabled)
                            ?? new VisualState(false, false, false, enabled, ThemeAmbient.Current);
                        if (enabled && (st.Hovered || st.Pressed))
                        {
                            scope.Fill(
                                new Rect(b.X, b.Y, b.Width, b.Height),
                                CornerRadius.All(Math.Min(b.Width, b.Height) / 2),
                                st.Pressed ? ThemeAmbient.Current.SubtleFillColorTertiary : ThemeAmbient.Current.SubtleFillColorSecondary);
                        }

                        scope.FillGlyph(
                            IconGlyphs.Close16,
                            new Point(b.X + b.Width / 2, b.Y + b.Height / 2),
                            enabled ? ThemeAmbient.Current.TextFillColorSecondary : ThemeAmbient.Current.TextFillColorDisabled,
                            0.75);
                    })
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onClose.Invoke();
                    }) { Enabled = enabled, InteractionSource = closeInteraction?.Source })
                    .Then(new SemanticsElement(closeSemantics))
                    .Then(new SizeElement(24, 24))});
        }

        Action activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, selected);

        // 内边距（Material3）：无前导 16；有前导左 8；带关闭钮右 8。
        var padding = new Thickness(
            hasLead ? 8 : 16,
            5,
            onClose is not null ? 8 : 16,
            6);

        Modifier modifier = Modifier.Empty
            .CustomDraw(slot, scope => DrawChip(scope, slot))
            .Then(new ClickableElement(activate) { Enabled = enabled, InteractionSource = interaction.Source })
            .Then(new FocusableElement(existingNode: interaction.Focusable))
            .Then(new SemanticsElement(semantics))
            .Then(new KeyActivateElement(activate) { Enabled = enabled })
            .Then(new MinSizeElement(null, 32))
            .Then(new PaddingElement(padding));

        return new Row {
            Spacing = 6,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = modifier,
            Children = children};
    }

    /// <summary>芯片绘制：选中强调底（悬停/按下加深）、未选透明底+描边（悬停/按下应用 Subtle 底），键盘聚焦环。</summary>
    static void DrawChip(DrawScope scope, ChipSlot slot)
    {
        var theme = ThemeAmbient.Current;
        var state = slot.Interaction.Source.CaptureState(theme, slot.Enabled);
        var bounds = scope.SpaceBounds;
        // Material3 芯片圆角 8dp。
        var radius = CornerRadius.All(8);

        if (slot.Selected)
        {
            var fill = !slot.Enabled ? theme.AccentFillColorDisabled
                : state.Pressed ? theme.AccentFillColorTertiary
                : state.Hovered ? theme.AccentFillColorSecondary
                : theme.AccentFillColorDefault;
            scope.Fill(bounds, radius, fill);
        }
        else
        {
            if (slot.Enabled && state.Pressed)
                scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);
            else if (slot.Enabled && state.Hovered)
                scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);
            scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);
        }

        if (slot.Enabled && state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(9), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    /// <summary>辅助芯片（Compose AssistChip）：图标 + 标签，无选中态。</summary>
    [Composable]
    public static Element AssistChip_Render(
        RenderContext ctx, string label, Action? onClick = null,
        Element? leadingIcon = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, selectable: false, enabled, onClick, leadingIcon, onClose: null, closeInteraction: null);
    }

    /// <summary>筛选芯片（Compose FilterChip）：点击切换选中（回调收新值），选中带勾且勾替换前导图标。</summary>
    [Composable]
    public static Element FilterChip_Render(
        RenderContext ctx, string label, bool selected, Action<bool>? onSelected = null,
        Element? leadingIcon = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected, selectable: true, enabled,
            () =>
            {
                if (enabled)
                    onSelected?.Invoke(!selected);
            },
            leadingIcon, onClose: null, closeInteraction: null);
    }

    /// <summary>输入芯片（Compose InputChip）：前置元素 + 标签 + 关闭钮（回调与主体点击分离，关闭钮独立交互源与语义）。</summary>
    [Composable]
    public static Element InputChip_Render(
        RenderContext ctx, string label, Action? onClick = null, Action? onClose = null,
        Element? leadingElement = null, bool enabled = true, bool selected = false)
    {
        var interaction = ctx.UseInteraction();
        var closeInteraction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected, selectable: true, enabled, onClick, leadingElement, onClose, closeInteraction);
    }

    /// <summary>建议芯片（Compose SuggestionChip）：纯标签建议项。</summary>
    [Composable]
    public static Element SuggestionChip_Render(
        RenderContext ctx, string label, Action? onClick = null, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        return ChipCore(interaction, label, selected: false, selectable: false, enabled, onClick, leading: null, onClose: null, closeInteraction: null);
    }

    private sealed class ColorPickerSlot
    {
        public Color Current;
        public bool Enabled = true;
        public Action<Color>? OnValueChange;
        public Node? Host;
        public bool DraggingSpectrum;
        public bool DraggingHue;
        public int TrackedId;
        public (double S, double V)? DragSv;
        public double? DragHue;

        public (double H, double S, double V) EffectiveHsv()
        {
            var (h, s, v) = ColorPickerHsv.FromRgb(Current);
            if (DragHue is { } dh)
                h = dh;
            if (DragSv is { } sv)
                (s, v) = sv;
            return (h, s, v);
        }

        void Commit(double h, double s, double v) =>
            OnValueChange?.Invoke(ColorPickerHsv.ToRgb(h, s, v, Current.A));

        public void OnSpectrumPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (!Enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (change.IsConsumed)
                        break;
                    DraggingSpectrum = true;
                    TrackedId = (int)change.Id;
                    UpdateSpectrum(change.Position, size);
                    change.Consume();
                    break;
                case PointerEventType.Move:
                    if (DraggingSpectrum && change.Id == TrackedId)
                    {
                        UpdateSpectrum(change.Position, size);
                        change.Consume();
                    }
                    break;
                case PointerEventType.Release:
                    if (DraggingSpectrum && change.Id == TrackedId)
                    {
                        DraggingSpectrum = false;
                        DragSv = null;
                        Host?.InvalidateDraw();
                        change.Consume();
                    }
                    break;
                case PointerEventType.Cancel:
                    DraggingSpectrum = false;
                    DragSv = null;
                    Host?.InvalidateDraw();
                    break;
            }
        }

        void UpdateSpectrum(Point pos, Size size)
        {
            if (size.Width <= 0 || size.Height <= 0)
                return;

            var h = DragHue ?? ColorPickerHsv.FromRgb(Current).H;
            var s = Math.Clamp(pos.X / size.Width, 0, 1);
            var v = Math.Clamp(1 - pos.Y / size.Height, 0, 1);
            DragSv = (s, v);
            Commit(h, s, v);
            Host?.InvalidateDraw();
        }

        public void OnHuePointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (!Enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (change.IsConsumed)
                        break;
                    DraggingHue = true;
                    TrackedId = (int)change.Id;
                    UpdateHue(change.Position, size);
                    change.Consume();
                    break;
                case PointerEventType.Move:
                    if (DraggingHue && change.Id == TrackedId)
                    {
                        UpdateHue(change.Position, size);
                        change.Consume();
                    }
                    break;
                case PointerEventType.Release:
                    if (DraggingHue && change.Id == TrackedId)
                    {
                        DraggingHue = false;
                        DragHue = null;
                        Host?.InvalidateDraw();
                        change.Consume();
                    }
                    break;
                case PointerEventType.Cancel:
                    DraggingHue = false;
                    DragHue = null;
                    Host?.InvalidateDraw();
                    break;
            }
        }

        void UpdateHue(Point pos, Size size)
        {
            if (size.Width <= 0)
                return;

            var (_, s, v) = ColorPickerHsv.FromRgb(Current);
            if (DragSv is { } sv)
                (s, v) = sv;
            var h = Math.Clamp(pos.X / size.Width, 0, 1) * 360;
            DragHue = h;
            Commit(h, s, v);
            Host?.InvalidateDraw();
        }

        public void OnSpectrumCancelled()
        {
            DraggingSpectrum = false;
            DragSv = null;
            Host?.InvalidateDraw();
        }

        public void OnHueCancelled()
        {
            DraggingHue = false;
            DragHue = null;
            Host?.InvalidateDraw();
        }

        public bool OnSpectrumKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var (h, s, v) = EffectiveHsv();
            var step = keyEvent.IsShiftPressed ? 0.1 : 0.02;
            switch (keyEvent.Key)
            {
                case Key.Left: s = Math.Max(0, s - step); break;
                case Key.Right: s = Math.Min(1, s + step); break;
                case Key.Up: v = Math.Min(1, v + step); break;
                case Key.Down: v = Math.Max(0, v - step); break;
                default: return false;
            }

            Commit(h, s, v);
            return true;
        }

        public void DrawSpectrum(DrawScope scope)
        {
            Host = scope.Node;
            var bounds = scope.SpaceBounds;
            var (h, s, v) = EffectiveHsv();
            var radius = CornerRadius.All(4);

            // Core 渐变端点为相对绘制区原点的像素偏移（非分数，见 DrawReplay.RelativePointResolve）。
            scope.Fill(bounds, radius, new LinearGradientBrush(
                new[]
                {
                    ColorPickerHsv.ToRgb(h, 0, 1, 255),
                    ColorPickerHsv.ToRgb(h, 0.25, 1, 255),
                    ColorPickerHsv.ToRgb(h, 0.5, 1, 255),
                    ColorPickerHsv.ToRgb(h, 0.75, 1, 255),
                    ColorPickerHsv.ToRgb(h, 1, 1, 255),
                },
                stops: null, new Point(0, 0), new Point(bounds.Width, 0)));
            scope.Fill(bounds, radius, new LinearGradientBrush(
                new[] { new Color(0, 0, 0, 0), new Color(255, 0, 0, 0) },
                stops: null, new Point(0, 0), new Point(0, bounds.Height)));

            var thumb = new Rect(
                bounds.X + s * bounds.Width - 7.5,
                bounds.Y + (1 - v) * bounds.Height - 7.5, 15, 15);
            var circle = CornerRadius.All(7.5);
            scope.Stroke(thumb, circle, Color.FromRgb(0, 0, 0), 3);
            scope.Stroke(thumb, circle, Color.FromRgb(255, 255, 255), 2);
        }

        public void DrawHue(DrawScope scope)
        {
            Host = scope.Node;
            var bounds = scope.SpaceBounds;
            var (h, _, _) = EffectiveHsv();
            var radius = CornerRadius.All(7);

            scope.Fill(bounds, radius, new LinearGradientBrush(
                new[]
                {
                    ColorPickerHsv.ToRgb(0, 1, 1, 255),
                    ColorPickerHsv.ToRgb(60, 1, 1, 255),
                    ColorPickerHsv.ToRgb(120, 1, 1, 255),
                    ColorPickerHsv.ToRgb(180, 1, 1, 255),
                    ColorPickerHsv.ToRgb(240, 1, 1, 255),
                    ColorPickerHsv.ToRgb(300, 1, 1, 255),
                    ColorPickerHsv.ToRgb(360, 1, 1, 255),
                },
                stops: null, new Point(0, 0), new Point(bounds.Width, 0)));

            var x = bounds.X + (h / 360) * bounds.Width;
            var thumb = new Rect(x - 6, bounds.Y - 2, 12, bounds.Height + 4);
            scope.Stroke(thumb, CornerRadius.All(6), Color.FromRgb(0, 0, 0), 3);
            scope.Stroke(thumb, CornerRadius.All(6), Color.FromRgb(255, 255, 255), 2);
        }

        public void DrawPreview(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.Fill(bounds, CornerRadius.All(4), Current);
            scope.Stroke(bounds, CornerRadius.All(4), theme.CardStrokeColorDefault, 1);
        }
    }

    [Composable]
    public static Element ColorPicker_Render(
        RenderContext ctx, Color value, Action<Color>? onValueChange,
        bool enabled = true, bool showChannelFields = true)
    {
        var spectrumInteraction = ctx.UseInteraction();
        var hueInteraction = ctx.UseInteraction();
        var (hexOverride, setHexOverride) = ctx.UseState<string?>(null);
        var slot = ctx.UseMemo(() => new ColorPickerSlot());
        slot.Current = value;
        slot.Enabled = enabled;
        slot.OnValueChange = onValueChange;

        // 外部值变化（光谱拖动/字段提交之外）时收敛 Hex 文本到当前值。
        ctx.UseEffect(() =>
        {
            if (hexOverride is not null &&
                TryParseHex(hexOverride, out var parsed) &&
                parsed != value)
            {
                setHexOverride(null);
            }
        }, value);

        void Commit(Color color)
        {
            if (enabled)
                onValueChange?.Invoke(color);
        }

        var spectrum = new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.DrawSpectrum))
                .Then(new FocusableElement(existingNode: spectrumInteraction.Focusable))
                .Then(new PointerHandlerElement(slot.OnSpectrumPointer) { Cancelled = slot.OnSpectrumCancelled })
                .Then(new KeyHandlerElement(slot.OnSpectrumKey))
                .Then(new SizeElement(256, 160))};

        var hue = new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.DrawHue))
                .Then(new FocusableElement(existingNode: hueInteraction.Focusable))
                .Then(new PointerHandlerElement(slot.OnHuePointer) { Cancelled = slot.OnHueCancelled })
                .Then(new SizeElement(272, 16))};

        var left = new Column {
            Spacing = 10,
            Children = new Element[] { spectrum, hue }};

        if (!showChannelFields)
            return left;

        var theme = ThemeAmbient.Current;
        Element ChannelField(string label, float channel, Action<float> setChannel) =>
            new Row {
                Spacing = 6,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    new Box {
                        Modifier = Modifier.Empty.Then(new SizeElement(14, null)),
                        Children = new Element[]
                        {
                            new Text
                            {
                                Value = label,
                                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                            },
                        }},
                    new NumberBox(
                        channel, v => setChannel(Math.Clamp(v, 0, 255)),
                        0, 255, 1, null,
                        NumberBoxSpinButtonPlacementMode.Hidden, enabled, 92, default),
                }};

        var hexText = hexOverride ?? $"{value.R:X2}{value.G:X2}{value.B:X2}";
        var hexRow = new Row {
            Spacing = 6,
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new Text
                {
                    Value = "Hex",
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                },
                new TextBox(hexText, text =>
                {
                    setHexOverride(text);
                    if (TryParseHex(text, out var parsed) && parsed != value)
                        Commit(parsed);
                }, Enabled: enabled),
            }};

        var withPreview = new Column {
            Spacing = 8,
            Children = new Element[]
            {
                new Box {
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(slot, slot.DrawPreview))
                        .Then(new SizeElement(64, 48))},
                ChannelField("R", value.R, v => Commit(Color.FromArgb(value.A, (byte)Math.Round(v), value.G, value.B))),
                ChannelField("G", value.G, v => Commit(Color.FromArgb(value.A, value.R, (byte)Math.Round(v), value.B))),
                ChannelField("B", value.B, v => Commit(Color.FromArgb(value.A, value.R, value.G, (byte)Math.Round(v)))),
                hexRow,
            }};

        return new Row {
            Spacing = 16,
            VerticalContentAlignment = VerticalAlignment.Top,
            Children = new Element[] { left, withPreview }};
    }

    static bool TryParseHex(string text, out Color color)
    {
        color = default;
        var t = text.Trim().TrimStart('#');
        try
        {
            if (t.Length == 6 && uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            {
                color = Color.Hex(rgb);
                return true;
            }

            if (t.Length == 8 && uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var argb))
            {
                color = Color.FromArgb(
                    (byte)((argb >> 24) & 0xFF), (byte)((argb >> 16) & 0xFF),
                    (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
                return true;
            }

            if (t.Length == 3)
            {
                var r = Convert.ToByte($"{t[0]}{t[0]}", 16);
                var g = Convert.ToByte($"{t[1]}{t[1]}", 16);
                var b = Convert.ToByte($"{t[2]}{t[2]}", 16);
                color = Color.FromRgb(r, g, b);
                return true;
            }
        }
        catch (FormatException)
        {
            return false;
        }

        return false;
    }

    // 模板 OverlayClosingAnimation：ControlFastAnimationDuration(167ms) + FastOutSlowIn(0,0,0,1)。
    private static readonly TweenSpec<float> ComboBoxExitFadeSpec = new(167);

    /// <summary>ComboBox 的槽位状态（头焦点对、桥、列表状态、展开会话与当前参数镜像）。</summary>
    private sealed class ComboBoxSlot
    {
        public ComboBoxSlot(InteractionState interaction)
        {
            HeaderSource = interaction.Source;
            HeaderFocusable = interaction.Focusable;
            Toggle = () =>
            {
                if (ExpandedState is { } state)
                    state.Value = !state.Value;
            };
            Close = () =>
            {
                if (ExpandedState is { } state)
                    state.Value = false;
            };
            HandleClosed = () => SetClosedTick?.Invoke(ClosedTickNow + 1);
            HeaderDraw = scope => DrawHeader(scope, this);
            ChevronDraw = scope => DrawChevron(scope, this);
            EditableChevronDraw = scope => DrawEditableChevron(scope, this);
            HeaderKeyHandler = (keyEvent, pass) => OnHeaderKey(this, keyEvent, pass);
            PanelKeyHandler = (keyEvent, pass) => OnPanelKey(this, keyEvent, pass);
            EditableAnchorKeyHandler = (keyEvent, pass) => OnEditableAnchorKey(this, keyEvent, pass);
            EditTextHandler = text => OnEditText(this, text);
            SubmitHandler = () => Submit(this);
        }

        public LazyListState LazyState { get; } = new();
        public InteractionSource HeaderSource { get; }
        public Focusable HeaderFocusable { get; }
        public ComboBoxPopupBridge Bridge { get; } = new();

        public Action Toggle { get; }
        public Action Close { get; }
        public Action HandleClosed { get; }

        public SnapshotState<bool>? ExpandedState { get; set; }
        public Action<int>? SetClosedTick { get; set; }
        public int ClosedTickNow { get; set; }
        public bool WasExpanded { get; set; }
        public int LastKnownFocusIndex { get; set; } = -1;

        public SplitClipState? SplitState { get; set; }
        public ShadowFadeState? ShadowFade { get; set; }

        public string DisplayTextNow { get; set; } = string.Empty;
        public string CurrentText { get; set; } = string.Empty;
        public IReadOnlyList<string> CurrentDisplay { get; set; } = Array.Empty<string>();

        public Action<DrawScope> HeaderDraw { get; }
        public Action<DrawScope> ChevronDraw { get; }
        public Action<DrawScope> EditableChevronDraw { get; }
        public Func<KeyEvent, KeyEventPass, bool> HeaderKeyHandler { get; }
        public Func<KeyEvent, KeyEventPass, bool> PanelKeyHandler { get; }
        public Func<KeyEvent, KeyEventPass, bool> EditableAnchorKeyHandler { get; }
        public Action<string> EditTextHandler { get; }
        public Action SubmitHandler { get; }

        // 当前参数镜像(每趟渲染由 Builder 刷新, 供槽内委托与静态助手读)
        public IReadOnlyList<string> Options { get; set; } = Array.Empty<string>();
        public int SelectedIndex { get; set; }
        public Action<int>? OnSelectedIndexChange { get; set; }
        public bool IsEditable { get; set; }
        public string? Text { get; set; }
        public Action<string>? OnTextChange { get; set; }
        public bool Enabled { get; set; } = true;
        public double Width { get; set; }
        public double MaxPopupHeight { get; set; }
        public int MaxVisibleItems { get; set; }
        public string? PlaceholderText { get; set; }
        public TextStyle Style { get; set; }
    }

    [Composable]
    public static Element ComboBox_Render(
        RenderContext ctx,
        IReadOnlyList<string> options, int selectedIndex, Action<int>? onSelectedIndexChange,
        bool isEditable = false, string? text = null, Action<string>? onTextChange = null,
        bool enabled = true, double width = 200,
        double maxPopupHeight = double.PositiveInfinity, int maxVisibleItems = 0,
        string? placeholderText = null, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ComboBoxSlot(interaction));
        slot.Options = options;
        slot.SelectedIndex = selectedIndex;
        slot.OnSelectedIndexChange = onSelectedIndexChange;
        slot.IsEditable = isEditable;
        slot.Text = text;
        slot.OnTextChange = onTextChange;
        slot.Enabled = enabled;
        slot.Width = width;
        slot.MaxPopupHeight = maxPopupHeight;
        slot.MaxVisibleItems = maxVisibleItems;
        slot.PlaceholderText = placeholderText;
        slot.Style = style;

        var expandedState = ctx.UseSnapshotState(false);
        slot.ExpandedState = expandedState;
        var expanded = expandedState.Value;

        var (closedTick, setClosedTick) = ctx.UseState(0);
        slot.ClosedTickNow = closedTick;
        slot.SetClosedTick = setClosedTick;

        var maxHeight = double.IsFinite(maxPopupHeight)
            ? maxPopupHeight
            : maxVisibleItems > 0
                ? maxVisibleItems * 36.0
                : 504.0;
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);
        var valid = selectedIndex >= 0 && selectedIndex < options.Count;

        int centerIndex;
        IReadOnlyList<string> displayOptions;
        if (isEditable)
        {
            slot.CurrentText = text ?? (valid ? options[selectedIndex] : string.Empty);
            slot.DisplayTextNow = slot.CurrentText;
            var filter = slot.CurrentText;
            displayOptions = filter.Length == 0
                ? options
                : FilterOptions(options, filter);
            centerIndex = -1;
        }
        else
        {
            slot.CurrentText = string.Empty;
            slot.DisplayTextNow = valid ? options[selectedIndex] : (placeholderText ?? string.Empty);
            displayOptions = options;
            centerIndex = valid ? selectedIndex : (options.Count > 0 ? 0 : -1);
        }

        slot.CurrentDisplay = displayOptions;

        ctx.UseEffect(() =>
        {
            if (closedTick > 0)
                expandedState.Value = false;
        }, closedTick);

        ctx.UseEffect(() =>
        {
            if (expanded && !isEditable && centerIndex >= 0)
                slot.LazyState.BringItemIntoView(centerIndex, ScrollAlignment.Center);
        }, expanded);

        if (expanded && !slot.WasExpanded)
        {
            var clock = ctx.FrameClock;
            slot.SplitState = !isEditable && centerIndex >= 0 && displayOptions.Count > 0
                ? new SplitClipState(clock, centerIndex)
                : null;
            slot.ShadowFade = slot.SplitState is not null ? new ShadowFadeState(clock) : null;
            slot.LastKnownFocusIndex = centerIndex;
            if (isEditable)
                slot.LazyState.ScrollToItem(0);
        }

        slot.WasExpanded = expanded;

        var panel = BuildPanel(slot, displayOptions, centerIndex, effectiveStyle);
        var anchor = new PopupAnchorElement
        {
            Content = panel,
            IsOpen = expanded,
            PlacementMode = FlyoutPlacementMode.Top,
            CenterItemIndex = centerIndex,
            MaxPopupHeight = maxHeight,
            DecorationInsets = ThemeShadow.MediumExtent,
            MatchAnchorWidth = true,
            IsLightDismissEnabled = true,
            OnDismissRequest = slot.Close,
            OnClosed = slot.HandleClosed,
        };

        return isEditable
            ? BuildEditableHeader(slot, anchor, effectiveStyle)
            : BuildReadonlyHeader(slot, anchor, expanded, effectiveStyle);
    }

    static List<string> FilterOptions(IReadOnlyList<string> options, string filter)
    {
        var matches = new List<string>();
        foreach (var option in options)
        {
            if (option.Contains(filter, StringComparison.OrdinalIgnoreCase))
                matches.Add(option);
        }

        return matches;
    }

    static void SelectOption(ComboBoxSlot slot, string option)
    {
        var options = slot.Options;
        var index = -1;
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i] == option)
            {
                index = i;
                break;
            }
        }

        if (index >= 0)
            slot.OnSelectedIndexChange?.Invoke(index);

        if (slot.IsEditable)
            slot.OnTextChange?.Invoke(option);

        slot.Close();
    }

    static Element BuildPanel(ComboBoxSlot slot, IReadOnlyList<string> displayOptions, int centerIndex, TextStyle style)
    {
        var theme = ThemeAmbient.Current;

        Modifier panelModifier = slot.ShadowFade is not null
            ? new CustomDrawElement(slot.ShadowFade, slot.ShadowFade.SyncAlpha)
            : Modifier.Empty;
        panelModifier = panelModifier.Then(new DropShadowElement(
            CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)));
        panelModifier = panelModifier
            .Then(new ClipElement(radius: CornerRadius.All(8)))
            // 模板 ComboBoxDropDownBackground = AcrylicInAppFillColorDefault，按面板基线口径取 SolidBackgroundFillColorBase。
            .Then(new BackgroundElement(theme.SolidBackgroundFillColorBase))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1));
        if (slot.SplitState is not null)
            panelModifier = panelModifier.Then(
                new TransitionElement(Transition.Exit(Transition.Fade), ComboBoxExitFadeSpec));

        var lazy = new LazyList
        {
            State = slot.LazyState,
            ItemCount = () => displayOptions.Count,
            ItemFactory = index => ItemElement(slot, index, displayOptions, style),
            BeyondBoundsItemCount = 4,
        };

        var pinWidth = slot.Width > 0 ? slot.Width : 200;
        var panelBody = new Box {
            PropagateMinConstraints = true,
            Modifier = panelModifier,
            Children = new Element[]
            {
                new Column {
                    PropagateMinConstraints = true,
                    Modifier = new KeyHandlerElement(slot.PanelKeyHandler)
                        .Then(new ComboBoxPanelWidthPinElement(pinWidth)),
                    Children = new Element[] { lazy }}.Padding(new Thickness(0, 4, 0, 4)),
            }};

        return new Box {
            PropagateMinConstraints = true,
            Modifier = slot.SplitState is not null
                ? new CustomDrawElement(slot.SplitState, slot.SplitState.SyncClip)
                    .Then(new ClipElement(radius: CornerRadius.All(8 + ThemeShadow.MediumExtent.Left)))
                    .Then(new TransitionElement(Transition.Exit(Transition.Fade), ComboBoxExitFadeSpec))
                : Modifier.Empty,
            Children = new Element[] { panelBody }}.Padding(ThemeShadow.MediumExtent);
    }

    static Element ItemElement(ComboBoxSlot slot, int index, IReadOnlyList<string> displayOptions, TextStyle style)
    {
        var option = displayOptions[index];
        return new ComboBoxItem(
            () => SelectOption(slot, option),
            slot.Enabled,
            new Element[] { new Text { Value = option, Style = style } },
            Selected: !slot.IsEditable && index == slot.SelectedIndex);
    }

    static Element BuildReadonlyHeader(ComboBoxSlot slot, PopupAnchorElement anchor, bool expanded, TextStyle style)
    {
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.Text, slot.DisplayTextNow);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (slot.ExpandedState is { Value: false })
                slot.ExpandedState.Value = true;
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (slot.ExpandedState is { Value: true })
                slot.ExpandedState.Value = false;
        }));

        var chevron = new Box {
            Modifier = new CustomDrawElement(slot, slot.ChevronDraw)
                .Then(new SizeElement(12, 12))};
        var spacer = new Spacer();
        // 无选中项时显示占位符（模板 PlaceholderTextBlock：ComboBoxPlaceHolderForeground = TextFillColorSecondary）。
        var textStyle = slot.SelectedIndex >= 0 && slot.SelectedIndex < slot.Options.Count || style.Color.A != 0
            ? style
            : style with { Color = ThemeAmbient.Current.TextFillColorSecondary };

        var row = new Row {
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new Text { Value = slot.DisplayTextNow, Style = textStyle },
                spacer,
                chevron,
            }};

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = new ClickableElement(slot.Toggle) { Enabled = slot.Enabled, InteractionSource = slot.HeaderSource }
                .Then(new FocusableElement(existingNode: slot.HeaderFocusable))
                .Then(new KeyHandlerElement(slot.HeaderKeyHandler))
                .Then(new SemanticsElement(semantics))
                .Then(new ComboBoxPopupModifierElement(slot.Bridge))
                .Then(anchor)
                .Then(new SizeElement(slot.Width > 0 ? slot.Width : 200, null))
                // 模板：MinWidth 64（ComboBoxThemeMinWidth）、MinHeight 32、Padding 12,5,0,7 + 字形右距 14（38 列内 Margin 0,0,14,0）。
                .Then(new MinSizeElement(64, 32))
                .Then(new CustomDrawElement(slot, slot.HeaderDraw))
                .Then(new PaddingElement(new Thickness(12, 5, 14, 7))),
            Children = new Element[] { row }}.Align(HorizontalAlignment.Stretch);
    }

    static Element BuildEditableHeader(ComboBoxSlot slot, PopupAnchorElement anchor, TextStyle style)
    {
        var expanded = slot.ExpandedState?.Value ?? false;
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (slot.ExpandedState is { Value: false })
                slot.ExpandedState.Value = true;
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (slot.ExpandedState is { Value: true })
                slot.ExpandedState.Value = false;
        }));

        var field = new EditableText
        {
            Value = slot.CurrentText,
            OnValueChange = slot.EditTextHandler,
            Enabled = slot.Enabled,
            Style = style,
            SingleLine = true,
            OnDone = slot.SubmitHandler,
        };
        var fieldBox = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            // 原字段节点内边距（10,5,6,6）改由盒 PaddingElement 供应，纯输入节点本身零内边距；
            // 本盒在 Row 内挂 Weight(1) 吃剩余宽（字段填满、箭头贴右缘）。
            Modifier = new PaddingElement(new Thickness(10, 5, 6, 6)),
            Children = new Element[] { field }}.Weight(1);
        var chevron = new Box {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = new ClickableElement(slot.Toggle) { Enabled = slot.Enabled }
                .Then(new CustomDrawElement(slot, slot.EditableChevronDraw))
                .Then(new SizeElement(26, null))};
        var row = new Row {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { fieldBox, chevron }};

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = new KeyHandlerElement(slot.EditableAnchorKeyHandler)
                .Then(new SemanticsElement(semantics))
                .Then(new ComboBoxPopupModifierElement(slot.Bridge))
                .Then(anchor)
                .Then(new SizeElement(slot.Width > 0 ? slot.Width : 200, null))
                .Then(new MinSizeElement(64, 32))
                .Then(new ComboBoxEditableShellElement(slot.Enabled))
                .Then(new PaddingElement(new Thickness(12, 0, 0, 0))),
            Children = new Element[] { row }}.Align(HorizontalAlignment.Stretch);
    }

    static void OnEditText(ComboBoxSlot slot, string text)
    {
        slot.OnTextChange?.Invoke(text);
        if (slot.ExpandedState is { } state)
            state.Value = true;
        slot.LazyState.ScrollToItem(0);
    }

    static void Submit(ComboBoxSlot slot)
    {
        if (!slot.Enabled)
            return;

        var filter = slot.CurrentText ?? string.Empty;
        string? first = null;
        foreach (var option in slot.Options)
        {
            if (option.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                first = option;
                break;
            }
        }

        SelectOption(slot, first ?? filter);
    }

    static bool OnHeaderKey(ComboBoxSlot slot, KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            !slot.Enabled)
        {
            return false;
        }

        var expanded = slot.ExpandedState?.Value ?? false;
        if (!expanded && !slot.IsEditable &&
            keyEvent.Text is { Length: 1 } typed && !char.IsControl(typed[0]))
        {
            var options = slot.Options;
            if (options.Count == 0)
                return false;

            var current = -1;
            for (var i = 0; i < options.Count; i++)
            {
                if (options[i] == slot.DisplayTextNow)
                {
                    current = i;
                    break;
                }
            }

            for (var step = 1; step <= options.Count; step++)
            {
                var index = (current + step) % options.Count;
                if (options[index].StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                {
                    if (index != current)
                        SelectOption(slot, options[index]);

                    return true;
                }
            }

            return false;
        }

        switch (keyEvent.Key)
        {
            case Key.Space:
            case Key.Enter:
                slot.Toggle();
                return true;
            case Key.Down when !expanded:
                if (slot.ExpandedState is { } state)
                    state.Value = true;
                return true;
            default:
                return false;
        }
    }

    static bool OnEditableAnchorKey(ComboBoxSlot slot, KeyEvent keyEvent, KeyEventPass pass)
    {
        if (!slot.Enabled ||
            keyEvent.Type != KeyEventType.KeyDown ||
            pass != KeyEventPass.Initial)
        {
            return false;
        }

        if (keyEvent.Key == Key.Down && !(slot.ExpandedState?.Value ?? false))
        {
            if (slot.ExpandedState is { } state)
                state.Value = true;
            return true;
        }

        return false;
    }

    static bool OnPanelKey(ComboBoxSlot slot, KeyEvent keyEvent, KeyEventPass pass)
    {
        if (slot.IsEditable ||
            pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.Text is not { Length: 1 } typed ||
            char.IsControl(typed[0]))
        {
            return false;
        }

        var display = slot.CurrentDisplay;
        if (display.Count == 0)
            return false;

        var from = slot.Bridge.State?.LastFocusedItemIndex ?? slot.LastKnownFocusIndex;
        for (var step = 1; step <= display.Count; step++)
        {
            var index = (from + step) % display.Count;
            if (!display[index].StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                continue;

            if (index != from)
            {
                slot.LazyState.ScrollToItem(index, 4f);
                slot.Bridge.SetPendingFocus(index);
                slot.LastKnownFocusIndex = index;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// 只读头绘制（ComboBox perf2026 模板）：底 ComboBoxBackground* = ControlFillColorDefault/Secondary(悬停)/Tertiary(按下)，
    /// 边 ComboBoxBorderBrush* 统一 ControlStrokeColorDefault（elevation 渐变实色近似）；键盘聚焦时 HighlightBackground
    /// （外扩 4、圆角 7、2px FocusStrokeColorOuter）与左侧 Pill（3×16，Margin 1,0,0,0）现身，按下时 Pill 缩至 0.625。
    /// </summary>
    static void DrawHeader(DrawScope scope, ComboBoxSlot slot)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        var state = slot.HeaderSource.CaptureState(theme, slot.Enabled);

        if (slot.Enabled && state.KeyboardFocused)
        {
            var highlight = bounds.Inflate(Thickness.All(4));
            scope.Stroke(highlight, CornerRadius.All(7), theme.FocusStrokeColorOuter, 2);
        }

        var fill = !slot.Enabled ? theme.ControlFillColorDisabled
            : state.Pressed ? theme.ControlFillColorTertiary
            : state.Hovered ? theme.ControlFillColorSecondary
            : theme.ControlFillColorDefault;
        scope.Fill(bounds, radius, fill);
        scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);

        if (slot.Enabled && state.KeyboardFocused)
        {
            var pillHeight = state.Pressed ? 16 * 0.625 : 16;
            var pill = new Rect(
                bounds.X + 1,
                bounds.Y + (bounds.Height - pillHeight) / 2,
                3,
                pillHeight);
            scope.Fill(pill, CornerRadius.All(1.5), theme.AccentFillColorDefault);
        }
    }

    static Color ChevronColor(ComboBoxSlot slot, VisualState state)
    {
        var theme = state.Theme;
        if (!slot.Enabled)
            return theme.TextFillColorDisabled;

        // 模板字形前景：常规/聚焦为二级文本色，聚焦按下为高亮主体色（近似取主文本色）。
        return state.Pressed && state.KeyboardFocused ? theme.TextFillColorPrimary : theme.TextFillColorSecondary;
    }

    static void DrawChevron(DrawScope scope, ComboBoxSlot slot)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var state = slot.HeaderSource.CaptureState(theme, slot.Enabled);
        scope.FillGlyph(
            (slot.ExpandedState?.Value ?? false) ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
            new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
            ChevronColor(slot, state));
    }

    static void DrawEditableChevron(DrawScope scope, ComboBoxSlot slot)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        scope.FillGlyph(
            (slot.ExpandedState?.Value ?? false) ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
            new Point(bounds.X + 6, bounds.Y + bounds.Height / 2),
            slot.Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
    }

    private static readonly Thickness ComboBoxItemPadding = new(16, 7, 16, 9);
    private const double ComboBoxItemMinHeight = 36;

    [Composable]
    public static Element ComboBoxItem_Render(
        RenderContext ctx, Action? onClick, bool enabled,
        IReadOnlyList<Element> children, bool selected = false)
    {
        var interaction = ctx.UseInteraction();

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, selected);

        return new Row {
            // 最小宽穿透到文本：旧 ComboBoxItemComponent 的无条件 override 落点（§6.4 核对）。
            PropagateMinConstraints = true,
            Spacing = 8,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(interaction.Source, scope => DrawComboBoxItem(scope, selected, enabled, interaction.Source))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, Holder = interaction.Source })
                .Then(new FillMaxWidthElement())
                .Then(new MinSizeElement(null, ComboBoxItemMinHeight))
                .Then(new PaddingElement(ComboBoxItemPadding)),
            Children = children};
    }

    static void DrawComboBoxItem(DrawScope scope, bool selected, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;

        var fillBounds = new Rect(
            bounds.X + 5,
            bounds.Y + 2,
            Math.Max(0, bounds.Width - 10),
            Math.Max(0, bounds.Height - 4));

        Color? background;
        if (selected)
        {
            if (!state.Enabled || state.Pressed)
                background = theme.SubtleFillColorSecondary;
            else if (state.Hovered)
                background = theme.SubtleFillColorTertiary;
            else if (state.Focused)
                background = theme.SubtleFillColorSecondary;
            else
                background = theme.SubtleFillColorTertiary;
        }
        else if (!state.Enabled)
        {
            background = theme.SubtleFillColorDisabled;
        }
        else if (state.Pressed)
        {
            background = theme.SubtleFillColorTertiary;
        }
        else if (state.Hovered || state.Focused)
        {
            background = theme.SubtleFillColorSecondary;
        }
        else
        {
            background = null;
        }

        if (background is { } color)
            scope.Fill(fillBounds, CornerRadius.All(3), color);

        // 模板 FocusVisualMargin=-3：键盘聚焦项在高亮区内描焦点环。
        if (state.KeyboardFocused)
        {
            scope.Stroke(fillBounds, CornerRadius.All(3), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(fillBounds.Deflate(Thickness.All(1)), CornerRadius.All(2), theme.FocusStrokeColorInner, 1);
        }

        if (selected)
        {
            var pillHeight = state.Pressed ? 16 * 0.625 : 16;
            var pill = new Rect(
                fillBounds.X,
                fillBounds.Y + (fillBounds.Height - pillHeight) / 2,
                3,
                pillHeight);
            scope.Fill(pill, CornerRadius.All(1.5), theme.AccentFillColorDefault);
        }
    }

    private sealed class ContentDialogSlot
    {
        public Action? OnCloseRequest { get; set; }

        public bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown || keyEvent.Key != Key.Escape)
                return false;

            OnCloseRequest?.Invoke();
            return true;
        }
    }

    [Composable]
    public static Element ContentDialog_Render(
        RenderContext ctx, bool isOpen, string? title, Element? content,
        string? primaryText = null, Action? onPrimaryClick = null,
        string? secondaryText = null, Action? onSecondaryClick = null,
        string? closeText = "关闭", Action? onCloseClick = null,
        Action? onCloseRequest = null, Action? onClosed = null,
        bool isLightDismissEnabled = false, bool enabled = true,
        Element? anchorContent = null, double maxHeight = 756)
    {
        var slot = ctx.UseMemo(() => new ContentDialogSlot());
        slot.OnCloseRequest = onCloseRequest;
        var scrollState = ctx.UseMemo(() => new ScrollState());
        var theme = ThemeAmbient.Current;

        Element? primaryButton = primaryText is null ? null
            : new Button(ButtonVariant.Filled, () =>
            {
                if (enabled)
                {
                    onPrimaryClick?.Invoke();
                    onCloseRequest?.Invoke();
                }
            }, enabled, IsDefault: true, new Element[] { TxtElement(primaryText, theme.TextOnAccentFillColorPrimary) });

        Element? secondaryButton = secondaryText is null ? null
            : new Button(ButtonVariant.Outlined, () =>
            {
                if (enabled)
                {
                    onSecondaryClick?.Invoke();
                    onCloseRequest?.Invoke();
                }
            }, enabled, false, new Element[] { TxtElement(secondaryText, theme.TextFillColorPrimary) });

        Element? closeButton = closeText is null ? null
            : new Button(ButtonVariant.Outlined, () =>
            {
                if (enabled)
                {
                    onCloseClick?.Invoke();
                    onCloseRequest?.Invoke();
                }
            }, enabled, false, new Element[] { TxtElement(closeText, theme.TextFillColorPrimary) });

        // 模板两层（ContentDialog_themeresources）：内容区（TopOverlay 底 + Padding 24 + 底分隔线）
        // 与命令区（SolidBackground 底 + Padding 24）是两个独立区域，标题下边距 12，按钮星格均分。
        var contentChildren = new System.Collections.Generic.List<Element>();
        if (!string.IsNullOrEmpty(title))
            contentChildren.Add(new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { FontSize = 20, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            });

        contentChildren.Add(new Scroll
        {
            State = scrollState,
            FillCrossAxis = false,
            Children = content is null ? Array.Empty<Element>() : new Element[] { content },
        });

        var contentArea = new Box {
            Modifier = Modifier.Empty.Background(theme.LayerFillColorAlt),
            Children = new Element[]
            {
                new Column {
                    Spacing = 12,
                    Children = contentChildren},
            }}.Padding(new Thickness(24, 24, 24, 24))
            .Align(HorizontalAlignment.Stretch);

        var panelParts = new System.Collections.Generic.List<Element> { contentArea };

        // 命令区按钮网格（模板 ButtonsVisibilityStates）：列 = [Primary*, FirstSpacer, Secondary*, SecondSpacer8, Close*]，
        // 三钮齐全时三等分星格拉满；缺钮时按状态把在场按钮放到对应星格（单钮在最右星格），FirstSpacer 只在三钮齐全时为 8。
        var hasPrimary = primaryButton is not null;
        var hasSecondary = secondaryButton is not null;
        var hasClose = closeButton is not null;
        if (hasPrimary || hasSecondary || hasClose)
        {
            panelParts.Add(new Box {
                Modifier = Modifier.Empty
                    .Then(new BackgroundElement(theme.CardStrokeColorDefault))
                    .Then(new SizeElement(null, 1))}.Align(HorizontalAlignment.Stretch));

            var allThree = hasPrimary && hasSecondary && hasClose;
            var columnDefinitions = new[]
            {
                GridTrack.Star(1),
                GridTrack.Pixel(allThree ? 8 : 0),
                allThree ? GridTrack.Star(1) : GridTrack.Pixel(0),
                GridTrack.Pixel(8),
                GridTrack.Star(1),
            };
            var commandChildren = new System.Collections.Generic.List<Element>();
            if (hasPrimary)
            {
                var column = hasSecondary && hasClose ? 0 : hasSecondary || hasClose ? 0 : 4;
                commandChildren.Add(primaryButton!.GridCell(0, column));
            }

            if (hasSecondary)
            {
                var column = allThree ? 2 : hasPrimary || hasClose ? 4 : 4;
                if (hasClose && !hasPrimary)
                    column = 0;
                commandChildren.Add(secondaryButton!.GridCell(0, column));
            }

            if (hasClose)
                commandChildren.Add(closeButton!.GridCell(0, 4));

            panelParts.Add((Element)new Grid {
                RowDefinitions = new[] { GridTrack.Auto },
                ColumnDefinitions = columnDefinitions,
                Children = commandChildren}
                .Background(theme.SolidBackgroundFillColorBase)
                .Padding(new Thickness(24, 24, 24, 24))
                .Align(HorizontalAlignment.Stretch));
        }

        // 模板指标（ContentDialog_themeresources）：MinWidth 320 / MaxWidth 548、MinHeight 184 / MaxHeight 756、
        // 圆角 OverlayCornerRadius(8)；内容根为全窗 LayoutRoot 两层结构：SmokeLayerBackground 烟雾层打底 +
        // 对话框本体居中（应用内 Popup 铺满客户区）；进场本体 Scale 1.05→1（250ms FastOutSlowIn）、
        // 整根 Opacity 0→1（83ms Linear），退场 Scale 1→1.05（167ms）、Opacity→0（83ms）。
        var panelBody = new Column {
            Modifier = PanelSurface(theme, 8, new Thickness(0, 0, 0, 0), minWidth: 320, maxWidth: 548, minHeight: 184, maxHeight: maxHeight)
                .Then(new KeyHandlerElement(slot.OnKey))
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Scale(1.05f)), ContentDialogMotion.ScaleEnter))
                .Then(new TransitionElement(
                    Transition.Exit(Transition.Scale(1.05f)), ContentDialogMotion.ScaleExit)),
            Children = panelParts};

        var decoratedPanel = new Box {
            Children = new Element[] { panelBody }}.Padding(ThemeShadow.MediumExtent)
            .Align(HorizontalAlignment.Center, VerticalAlignment.Center);

        var smokeLayer = new Box {
            Modifier = Modifier.Empty.Background(theme.SmokeFillColorDefault)};

        var decorated = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Fade), ContentDialogMotion.Opacity))
                .Then(new TransitionElement(
                    Transition.Exit(Transition.Fade), ContentDialogMotion.Opacity)),
            Children = new Element[] { smokeLayer, decoratedPanel }}.FillMax();

        return new Box {
            Modifier = new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = isOpen,
                PlacementMode = FlyoutPlacementMode.Center,
                FocusTrapping = true,
                IsLightDismissEnabled = isLightDismissEnabled,
                OnDismissRequest = onCloseRequest,
                OnClosed = onClosed,
                DefaultButton = primaryButton ?? closeButton,
            },
            Children = anchorContent is null ? Array.Empty<Element>() : new Element[] { anchorContent }};
    }

    static Element TxtElement(string value, Color color) =>
        new Text { Value = value, Style = LocalTextStyle.Current with { Color = color } };

    private sealed class ExpanderSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Expanded { get; set; }
        public bool Enabled { get; set; } = true;
        public Node? Host { get; set; }

        public void DrawChevron(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.FillGlyph(
                Expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
        }
    }

    [Composable]
    public static Element Expander_Render(
        RenderContext ctx, string header, Element content, bool expanded,
        Action<bool>? onExpandedChanged, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ExpanderSlot { Interaction = interaction });
        slot.Expanded = expanded;
        slot.Enabled = enabled;

        var theme = ThemeAmbient.Current;
        var headerRow = new Row {
            Spacing = 8,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onExpandedChanged?.Invoke(!expanded);
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new PaddingElement(new Thickness(8, 6, 8, 6))),
            Children = new Element[]
            {
                new Text
                {
                    Value = header,
                    Style = LocalTextStyle.Current with
                    {
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                },
                new Spacer(),
                new Box {
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(slot, slot.DrawChevron))
                        .Then(new SizeElement(12, 12))},
            }};

        var children = new System.Collections.Generic.List<Element> { headerRow };
        if (expanded)
            children.Add(content);

        return new Column {
            Children = children};
    }

    private sealed class GridViewItemSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Selected { get; set; }
        public bool Enabled { get; set; } = true;

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);

            if (Selected)
                scope.Fill(bounds, radius, theme.AccentFillColorSecondary);
            else if (Enabled && state.Hovered)
                scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);

            if (Selected)
                scope.Stroke(bounds, radius, theme.AccentFillColorDefault, 1);

            if (state.KeyboardFocused)
            {
                scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
            }
        }
    }

    [Composable]
    public static Element GridViewItem_Render(
        RenderContext ctx, bool selected, bool enabled = true,
        Action? onClick = null, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new GridViewItemSlot { Interaction = interaction });
        slot.Selected = selected;
        slot.Enabled = enabled;
        Action activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new ClickableElement(activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new KeyActivateElement(activate) { Enabled = enabled, Holder = slot })
                .Then(new PaddingElement(new Thickness(8, 20, 8, 20))),
            Children = children ?? Array.Empty<Element>()};
    }

    [Composable]
    public static Element GridView_Render(
        RenderContext ctx, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, int columns = 3,
        double spacing = 8, double crossSpacing = 8, bool enabled = true,
        ScrollOrientation orientation = ScrollOrientation.Vertical)
    {
        var state = ctx.UseMemo(() => new LazyGridState());

        ctx.UseEffect(() =>
        {
            if (selectedIndex >= 0 && selectedIndex < items.Count)
                state.ScrollToItem(selectedIndex);
        }, selectedIndex);

        bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var delta = orientation == ScrollOrientation.Vertical
                ? keyEvent.Key switch
                {
                    Key.Right => 1,
                    Key.Left => -1,
                    Key.Down => Math.Max(1, columns),
                    Key.Up => -Math.Max(1, columns),
                    _ => 0,
                }
                : keyEvent.Key switch
                {
                    Key.Down => 1,
                    Key.Up => -1,
                    Key.Right => Math.Max(1, columns),
                    Key.Left => -Math.Max(1, columns),
                    _ => 0,
                };
            if (delta == 0 || items.Count == 0)
                return false;

            onSelectionChanged?.Invoke(Math.Clamp(selectedIndex + delta, 0, items.Count - 1));
            return true;
        }

        var grid = new LazyGrid
        {
            State = state,
            Cells = GridCells.Fixed(Math.Max(1, columns)),
            Orientation = orientation,
            ItemCount = () => items.Count,
            ItemFactory = i => new GridViewItem(
                selectedIndex == i, enabled,
                () =>
                {
                    if (enabled)
                        onSelectionChanged?.Invoke(i);
                },
                new Element[] { items[i] }),
            KeySelector = i => i,
            Spacing = spacing,
            CrossSpacing = crossSpacing,
        };
        var scrollbar = new Scrollbar(state, orientation);

        Element core = orientation == ScrollOrientation.Vertical
            ? new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { grid, scrollbar }}
            : new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Children = new Element[] { grid, scrollbar }};

        return new Box {
            Modifier = Modifier.Empty.Then(new KeyHandlerElement(OnKey)),
            Children = new Element[] { core }};
    }

    [Composable]
    public static Element Icon_Render(
        RenderContext ctx, VectorImage image, double size = 16,
        Color? tint = null, bool enabled = true, string? contentDescription = null)
    {
        _ = ctx;
        var theme = ThemeAmbient.Current;
        return new VectorImageElement
        {
            Image = image,
            TintColor = tint ?? (enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled),
            DesiredSize = new Size(size, size),
            ContentDescription = contentDescription,
        };
    }

    private sealed class InfoBarSlot
    {
        public InfoBarSeverity Severity { get; set; }

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var accent = SeverityColor(theme, Severity);
            scope.Fill(bounds, CornerRadius.All(4), accent.WithAlpha(0x2E));
            scope.Fill(new Rect(bounds.X, bounds.Y, 3, bounds.Height), CornerRadius.Zero, accent);
        }

        internal static Color SeverityColor(UiTheme theme, InfoBarSeverity severity) => severity switch
        {
            InfoBarSeverity.Success => theme.SystemFillColorSuccess,
            InfoBarSeverity.Warning => theme.SystemFillColorCaution,
            InfoBarSeverity.Error => theme.SystemFillColorCritical,
            _ => theme.AccentFillColorDefault,
        };

        internal static string SeverityGlyph(InfoBarSeverity severity) => severity switch
        {
            InfoBarSeverity.Success => "✓",
            InfoBarSeverity.Warning => "!",
            InfoBarSeverity.Error => "✕",
            _ => "i",
        };
    }

    [Composable]
    public static Element InfoBar_Render(
        RenderContext ctx, InfoBarSeverity severity, string title,
        string? message = null, bool isOpen = true,
        Action? onCloseRequest = null, string? actionText = null,
        Action? onActionClick = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new InfoBarSlot());
        slot.Severity = severity;

        if (!isOpen)
            return new Box {};

        var theme = ThemeAmbient.Current;
        var accent = InfoBarSlot.SeverityColor(theme, severity);

        var rowChildren = new System.Collections.Generic.List<Element>
        {
            new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), accent);
                    }))
                    .Then(new SizeElement(20, 20)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = InfoBarSlot.SeverityGlyph(severity),
                        Style = LocalTextStyle.Current with { FontSize = 12, Color = theme.TextOnAccentFillColorPrimary },
                    },
                }},
        };

        var texts = new System.Collections.Generic.List<Element>
        {
            new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            },
        };
        if (!string.IsNullOrEmpty(message))
        {
            texts.Add(new Text
            {
                Value = message,
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
            });
        }

        rowChildren.Add(new Column { Spacing = 2, Children = texts });
        rowChildren.Add(new Spacer());

        if (!string.IsNullOrEmpty(actionText))
        {
            rowChildren.Add(new Button(ButtonVariant.Text, onActionClick, enabled, false, new Element[]
                {
                    new Text
                    {
                        Value = actionText,
                        Style = LocalTextStyle.Current with { Color = theme.AccentTextFillColorPrimary },
                    },
                }));
        }

        if (onCloseRequest is not null)
        {
            var closeSemantics = new SemanticsConfiguration();
            closeSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            rowChildren.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onCloseRequest.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SemanticsElement(closeSemantics))
                    .Then(new SizeElement(32, 32)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "✕",
                        Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                    },
                }});
        }

        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new PaddingElement(new Thickness(12, 10, 8, 10))),
            Children = new Element[]
            {
                new Row {
                    Spacing = 10,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Children = rowChildren},
            }};
    }

    private sealed class ListItemSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Selected { get; set; }
        public bool Plain { get; set; }
        public bool Enabled { get; set; } = true;
        public Action? Activate { get; set; }

        /// <summary>左侧指示胶囊的展示动画（与 SelectorBar/NavigationViewItem 共用 CapsuleRevealSpec，沿 Y 轴）。</summary>
        public Animatable<float, AnimationVector1D>? Reveal { get; set; }
        public bool WasSelected { get; set; }

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var state = Interaction.Source.CaptureState(theme, Enabled);

            // 模板（ListViewItem perf2026）：底内缩 5,2、圆角 4；状态色 Selected/SelectedPressed=SubtleSecondary、
            // SelectedPointerOver=Tertiary、PointerOver=Secondary、Pressed=Tertiary。选中指示器为左侧胶囊
            // （3×16、圆角 1.5、强调色居中），选中翻转时沿 Y 轴展示动画（167ms，同 SelectorBar pill 的 X 轴版），
            // 按下时纵向缩至 0.625（Presenter 动画口径，同 ComboBoxItem）。
            var fillBounds = new Rect(
                bounds.X + 5,
                bounds.Y + 2,
                Math.Max(0, bounds.Width - 10),
                Math.Max(0, bounds.Height - 4));

            Color? background = null;
            if (Enabled)
            {
                if (Selected)
                    background = state.Pressed ? theme.SubtleFillColorSecondary
                        : state.Hovered ? theme.SubtleFillColorTertiary
                        : theme.SubtleFillColorSecondary;
                else if (state.Pressed)
                    background = theme.SubtleFillColorTertiary;
                else if (state.Hovered)
                    background = theme.SubtleFillColorSecondary;
            }

            if (background is { } color)
                scope.Fill(fillBounds, CornerRadius.All(4), color);

            if (!Plain && Selected && Reveal is not null)
            {
                // 展示动画：高度 4→16 沿 Y 轴 + 不透明度（CapsuleRevealSpec）；按下再纵向缩至 0.625。
                var progress = Math.Clamp(Reveal.Value, 0f, 1f);
                if (progress > 0f)
                {
                    var pillHeight = (4 + 12 * progress) * (state.Pressed ? 0.625f : 1f);
                    var pill = new Rect(
                        fillBounds.X,
                        fillBounds.Y + (fillBounds.Height - pillHeight) / 2,
                        3,
                        pillHeight);
                    scope.Fill(pill, CornerRadius.All(1.5),
                        (Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled)
                            .WithAlpha((byte)(255 * progress)));
                }
            }

            if (state.KeyboardFocused)
            {
                scope.Stroke(fillBounds.Inflate(Thickness.All(1)), CornerRadius.All(5), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(fillBounds, CornerRadius.All(4), theme.FocusStrokeColorInner, 1);
            }
        }
    }

    [Composable]
    public static Element ListItem_Render(
        RenderContext ctx, bool selected, bool enabled = true, bool plain = false,
        Action? onClick = null, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ListItemSlot { Interaction = interaction });
        slot.Selected = selected;
        slot.Plain = plain;
        slot.Enabled = enabled;
        if (!plain)
        {
            var reveal = slot.Reveal ??= new Animatable<float, AnimationVector1D>(
                0f, TwoWayConverters.Float, ctx.FrameClock);
            if (selected && !slot.WasSelected)
            {
                reveal.SnapTo(0f);
                _ = RunCapsuleReveal(reveal);
            }
            else if (!selected)
            {
                reveal.Stop();
            }

            slot.WasSelected = selected;
        }
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, selected);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new ClickableElement(slot.Activate!) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, 40))
                .Then(new PaddingElement(new Thickness(12, 8, 12, 9))),
            Children = children ?? Array.Empty<Element>()};
    }

    static Element ListCore(
        LazyListState state, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled, ScrollOrientation orientation, bool plain)
    {
        var list = new LazyList
        {
            State = state,
            Orientation = orientation,
            ItemCount = () => items.Count,
            ItemFactory = i => new ListItem(selectedIndex == i, enabled, plain, () =>
                {
                    if (enabled)
                        onSelectionChanged?.Invoke(i);
                }, new Element[] { items[i] }),
            KeySelector = i => i,
        };

        var scrollbar = new Scrollbar(state, orientation);

        return orientation == ScrollOrientation.Vertical
            ? new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { list, scrollbar }}
            : new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Children = new Element[] { list, scrollbar }};
    }

    static bool ListSelectKey(
        KeyEvent keyEvent, KeyEventPass pass, ScrollOrientation orientation,
        int selectedIndex, int count, bool enabled, Action<int>? onSelectionChanged)
    {
        if (!enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
            return false;

        var delta = orientation == ScrollOrientation.Vertical
            ? keyEvent.Key switch { Key.Down => 1, Key.Up => -1, _ => 0 }
            : keyEvent.Key switch { Key.Right => 1, Key.Left => -1, _ => 0 };
        if (delta == 0 || count == 0)
            return false;

        onSelectionChanged?.Invoke(Math.Clamp(selectedIndex + delta, 0, count - 1));
        return true;
    }

    [Composable]
    public static Element ListView_Render(
        RenderContext ctx, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled = true,
        ScrollOrientation orientation = ScrollOrientation.Vertical)
    {
        var state = ctx.UseMemo(() => new LazyListState());
        ctx.UseEffect(() =>
        {
            if (selectedIndex >= 0 && selectedIndex < items.Count)
                state.ScrollToItem(selectedIndex);
        }, selectedIndex);

        return new Box {
            Modifier = Modifier.Empty
                .Then(new KeyHandlerElement((keyEvent, pass) =>
                    ListSelectKey(keyEvent, pass, orientation, selectedIndex, items.Count, enabled, onSelectionChanged))),
            Children = new Element[]
            {
                ListCore(state, items, selectedIndex, onSelectionChanged, enabled, orientation, plain: false),
            }};
    }

    [Composable]
    public static Element ListBox_Render(
        RenderContext ctx, IReadOnlyList<Element> items, int selectedIndex,
        Action<int>? onSelectionChanged, bool enabled = true,
        ScrollOrientation orientation = ScrollOrientation.Vertical)
    {
        var state = ctx.UseMemo(() => new LazyListState());
        ctx.UseEffect(() =>
        {
            if (selectedIndex >= 0 && selectedIndex < items.Count)
                state.ScrollToItem(selectedIndex);
        }, selectedIndex);

        return new Box {
            Modifier = Modifier.Empty
                .Then(new KeyHandlerElement((keyEvent, pass) =>
                    ListSelectKey(keyEvent, pass, orientation, selectedIndex, items.Count, enabled, onSelectionChanged))),
            Children = new Element[]
            {
                ListCore(state, items, selectedIndex, onSelectionChanged, enabled, orientation, plain: true),
            }};
    }



    private sealed class TreeSlot
    {
        public Dictionary<string, InteractionState> Interactions { get; } = new();

        public InteractionState For(string path)
        {
            if (!Interactions.TryGetValue(path, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[path] = interaction;
            }

            return interaction;
        }
    }

    private sealed record TreeRow(string Label, int Depth, string Path, bool HasChildren, bool IsExpanded, TreeItem Item);

    [Composable]
    public static Element TreeView_Render(
        RenderContext ctx, IReadOnlyList<TreeItem> items,
        Action<TreeItem>? onSelectionChanged = null, bool enabled = true)
    {
        var (expanded, setExpanded) = ctx.UseState(new HashSet<string>());
        var (selectedPath, setSelectedPath) = ctx.UseState<string?>(null);
        var slot = ctx.UseMemo(() => new TreeSlot());
        var theme = ThemeAmbient.Current;

        var rows = new List<TreeRow>();
        void Walk(IReadOnlyList<TreeItem> nodes, string prefix, int depth)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                var path = prefix + i;
                var item = nodes[i];
                var hasChildren = item.Children is { Count: > 0 };
                var isExpanded = hasChildren && expanded.Contains(path);
                rows.Add(new TreeRow(item.Header, depth, path, hasChildren, isExpanded, item));
                if (isExpanded)
                    Walk(item.Children!, path + "/", depth + 1);
            }
        }
        Walk(items, "", 0);

        var rowElements = new List<Element>(rows.Count);
        foreach (var row in rows)
        {
            var captured = row;
            var interaction = slot.For(captured.Path);
            var selected = selectedPath == captured.Path;

            var chevron = captured.HasChildren
                ? new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(null, scope =>
                        {
                            var bounds = scope.SpaceBounds;
                            scope.FillGlyph(
                                captured.IsExpanded ? IconGlyphs.ChevronDown12 : IconGlyphs.ChevronRight12,
                                new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                                enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
                        }))
                        .Then(new ClickableElement(() =>
                        {
                            if (!enabled)
                                return;
                            var next = new HashSet<string>(expanded);
                            if (!next.Remove(captured.Path))
                                next.Add(captured.Path);
                            setExpanded(next);
                        }) { Enabled = enabled })
                        .Then(new SizeElement(20, 20))}
                : new Box {
                    Modifier = Modifier.Empty.Then(new SizeElement(20, 20))};

            rowElements.Add(new Row {
                Spacing = 4,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new BackgroundElement(selected ? theme.SubtleFillColorSecondary : theme.SubtleFillColorTransparent))
                    .Then(new ClickableElement(() =>
                    {
                        if (!enabled)
                            return;
                        setSelectedPath(captured.Path);
                        onSelectionChanged?.Invoke(captured.Item);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new PaddingElement(new Thickness(12 + captured.Depth * 16, 6, 12, 7))),
                Children = new Element[]
                {
                    chevron,
                    new Text
                    {
                        Value = captured.Label,
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                }});
        }

        return new Column {
            Children = rowElements};
    }

    // 菜单项模板（MenuFlyoutItem，perf2026）：Margin 4,2,4,2 + Padding 分两态——
    // DefaultPadding 11,8,11,9（仅触摸调用）与 NarrowPadding 11,4,11,5（模板注释明示：
    // 「only applied when flyout was invoked with pen, mouse or keyboard」）。
    // 本框架为桌面形态恒用窄态折叠内边距（15,6,15,7 = 外边距 4,2 + 窄内边距 11,4,11,5）：
    // 项行 pitch 36（视觉MinHeight 32+边距 4），此前用默认态恒大一圈（ContextMenu/MenuBar/CommandBar 同受影响）。
    // 触摸调用时与 WinUI 差每项 4px 高，桌面端无此场景。
    private static readonly Thickness DropdownItemPadding = new(15, 6, 15, 7);
    // 菜单项本身无 MinHeight（MenuFlyoutThemeMinHeight 32 是呈现器下限、只用于面板 MinSize）：
    // 项高 = 窄内边距上下 4+5 + 文本行高，pitch 再加外边距 2+2（已折叠进 DropdownItemPadding 上下 6+7）。
    // 此前误把呈现器下限当项下限硬加 36，是菜单「大一圈」的最后一处来源。
    private const double DropdownMinWidth = 96;      // FlyoutThemeMinWidth（presenter MinWidth）
    private const double DropdownPanelMinHeight = 32; // MenuFlyoutThemeMinHeight（presenter MinHeight）
    private const double DropdownPlaceholderWidth = 28;
    private const int DropdownSubmenuOpenDelayMillis = 200;
    private const int DropdownSubmenuCloseDelayMillis = 300;

    private static readonly ConditionalWeakTable<PopupAnchorModifierNode, DropdownMenuItemSlot> DropdownAnchorOwners = new();

    internal sealed class DropdownMenuItemSlot
    {
        public DropdownMenuItemSlot(InteractionState interaction)
        {
            Source = interaction.Source;
            Focusable = interaction.Focusable;
            Draw = scope => DrawDropdownItem(scope, this);
            Activate = () => ActivateItem(this);
            ItemHandler = (e, p, s) => OnItemPointer(this, e, p, s);
            PanelHandler = (e, p, s) => OnPanelPointer(this, e, p, s);
        }

        public InteractionSource Source { get; }
        public Focusable Focusable { get; }
        public Action<DrawScope> Draw { get; }
        public Action Activate { get; }
        public Action<PointerEvent, PointerEventPass, Size> ItemHandler { get; }
        public Action<PointerEvent, PointerEventPass, Size> PanelHandler { get; }

        public Action<bool>? SetSubmenuOpen { get; set; }
        public Animatable<float, AnimationVector1D>? DelayAnimatable { get; set; }
        public int Generation { get; set; }
        public bool SubmenuOpen { get; set; }
        public int HoverCount { get; set; }

        // 当前参数镜像(每趟渲染刷新)
        public Action? OnClick { get; set; }
        public bool Enabled { get; set; } = true;
        public bool? Checked { get; set; }
        public bool Radio { get; set; }
        public IReadOnlyList<Element>? SubmenuItems { get; set; }

        public bool HasSubmenuContent => SubmenuItems is { Count: > 0 };
    }

    [Composable]
    public static Element DropdownMenuItem_Render(
        RenderContext ctx, Action? onClick, bool enabled,
        IReadOnlyList<Element> children, Element? leadingIcon = null,
        string? shortcutText = null, bool? checkedState = null,
        bool radio = false, bool hasSubmenu = false,
        IReadOnlyList<Element>? submenuItems = null, bool isTabStop = true)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new DropdownMenuItemSlot(interaction));
        slot.OnClick = onClick;
        slot.Enabled = enabled;
        slot.Checked = checkedState;
        slot.Radio = radio;
        slot.SubmenuItems = submenuItems;

        var (submenuOpen, setSubmenuOpen) = ctx.UseState(false);
        slot.SetSubmenuOpen = setSubmenuOpen;
        slot.SubmenuOpen = submenuOpen;
        if (!submenuOpen)
            slot.HoverCount = 0;
        slot.DelayAnimatable = ctx.UseAnimatable(0f, TwoWayConverters.Float);

        var theme = ThemeAmbient.Current;
        var hasSubmenuVisual = hasSubmenu || slot.HasSubmenuContent;
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        if (checkedState is { } checkedValue)
            semantics.Set(SemanticsProperties.ToggleableState, checkedValue ? ToggleableState.On : ToggleableState.Off);
        if (radio && checkedState == true)
            semantics.Set(SemanticsProperties.Selected, true);

        var itemChildren = new List<Element>();
        if (checkedState is not null || radio)
        {
            itemChildren.Add(new Box {
                Modifier = new MinSizeElement(DropdownPlaceholderWidth, 16)});
        }

        if (leadingIcon is not null)
        {
            itemChildren.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = new MinSizeElement(DropdownPlaceholderWidth, 16),
                Children = new Element[] { leadingIcon }});
        }

        itemChildren.AddRange(children);

        if (shortcutText is not null || hasSubmenuVisual)
        {
            itemChildren.Add(new Spacer());
            if (shortcutText is not null)
            {
                itemChildren.Add(new Box {
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = new PaddingElement(new Thickness(24, 0, 0, 0)),
                    Children = new Element[]
                    {
                        new Text
                        {
                            Value = shortcutText,
                            Style = LocalTextStyle.Current with { FontSize = 12, Color = theme.TextFillColorSecondary },
                        },
                    }});
            }

            if (hasSubmenuVisual)
            {
                itemChildren.Add(new Box {
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = new PaddingElement(new Thickness(24, 0, 0, 0)),
                    Children = new Element[]
                    {
                        new Icon(IconImages.ChevronRight12, 12, theme.TextFillColorSecondary, enabled),
                    }});
            }
        }

        var item = new Row {
            // 最小宽须穿透到文本/快捷键：旧 DropdownMenuItemComponent 的无条件 override 落点（§6.4 核对）。
            PropagateMinConstraints = true,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(slot, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable, isTabStop: isTabStop))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot })
                .Then(new PointerHandlerElement(slot.ItemHandler))
                .Then(new PaddingElement(DropdownItemPadding)),
            Children = itemChildren};

        if (!slot.HasSubmenuContent)
            return item;

        var panel = new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Modifier = new DropShadowElement(CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new MinSizeElement(DropdownMinWidth, DropdownPanelMinHeight)),
            Children = submenuItems!}.Padding(new Thickness(0, 2, 0, 2));
        var decorated = new Box {
            Modifier = new VisualPropertiesElement(
                    translationXTransition: PopupAnimations.EntranceSlideSpec,
                    translationYTransition: PopupAnimations.EntranceSlideSpec)
                .Then(new PointerHandlerElement(slot.PanelHandler)),
            Children = new Element[] { panel }}.Padding(ThemeShadow.WindowedPopupExtent);

        return item with
        {
            Modifier = item.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = submenuOpen,
                PlacementMode = FlyoutPlacementMode.Left,
                OffsetX = -4,
                IsLightDismissEnabled = false,
                OnDismissRequest = () => setSubmenuOpen(false),
                DecorationInsets = ThemeShadow.WindowedPopupExtent,
                EntranceSlide = true,
                MatchAnchorWidth = true,
            }),
        };
    }

    static void ActivateItem(DropdownMenuItemSlot slot)
    {
        LogDropdownDiag(slot, "activate hasSubmenuContent={Has} submenuOpen={Open}", slot.HasSubmenuContent, slot.SubmenuOpen);
        if (!slot.Enabled)
            return;

        if (slot.HasSubmenuContent)
        {
            BumpDropdownGeneration(slot);
            slot.SetSubmenuOpen?.Invoke(!slot.SubmenuOpen);
            return;
        }

        slot.OnClick?.Invoke();
    }

    static void BumpDropdownGeneration(DropdownMenuItemSlot slot)
    {
        slot.Generation++;
        slot.DelayAnimatable?.Stop();
    }

    static void BeginDropdownOpen(DropdownMenuItemSlot slot)
    {
        var generation = ++slot.Generation;
        LogDropdownDiag(slot, "begin-open gen={Gen}", generation);
        _ = DelayDropdownThen(slot, generation, DropdownSubmenuOpenDelayMillis, () =>
        {
            LogDropdownDiag(slot, "open-fire gen={Gen}", generation);
            slot.SetSubmenuOpen?.Invoke(true);
        });
    }

    static void ScheduleDropdownClose(DropdownMenuItemSlot slot)
    {
        var generation = ++slot.Generation;
        LogDropdownDiag(slot, "schedule-close gen={Gen}", generation);
        _ = DelayDropdownThen(slot, generation, DropdownSubmenuCloseDelayMillis, () =>
        {
            if (slot.HoverCount > 0)
            {
                LogDropdownDiag(slot, "close-suppressed-by-pointer gen={Gen} hoverCount={Hover}", generation, slot.HoverCount);
                return;
            }

            LogDropdownDiag(slot, "close-fire gen={Gen}", generation);
            slot.SetSubmenuOpen?.Invoke(false);
        });
    }

    static PopupAnchorModifierNode? OwnDropdownAnchor(DropdownMenuItemSlot slot) =>
        slot.Focusable.Host?.Modifiers.Find<PopupAnchorModifierNode>();

    static void ChangeDropdownHover(DropdownMenuItemSlot slot, int delta)
    {
        slot.HoverCount += delta;
        if (OwnDropdownAnchor(slot) is { } own)
        {
            DropdownAnchorOwners.GetValue(own, _ => slot);
            var visited = new HashSet<PopupAnchorModifierNode> { own };
            var anchor = own;
            while (anchor.Host is { } host)
            {
                Node root = host;
                while (root.Parent is { } parent)
                    root = parent;

                if (root is not PopupNode popupNode || popupNode.AnchorModifier is not { } parentAnchor ||
                    !visited.Add(parentAnchor))
                    break;

                if (DropdownAnchorOwners.TryGetValue(parentAnchor, out var owner) &&
                    !ReferenceEquals(owner, slot))
                {
                    owner.HoverCount += delta;
                    if (delta < 0 && owner.HoverCount == 0 && owner.SubmenuOpen)
                        ScheduleDropdownClose(owner);
                }

                anchor = parentAnchor;
            }
        }
    }

    static void LogDropdownDiag(DropdownMenuItemSlot slot, string template, params object?[] args)
    {
        if (!Diag.Popup.Enabled)
            return;

        var all = new object?[args.Length + 2];
        args.CopyTo(all, 0);
        all[^2] = RuntimeHelpers.GetHashCode(slot);
        all[^1] = slot.SubmenuOpen;
        Diag.Popup.LogInfo("diag-submenu " + template + " self={Self} open={Open}", all);
    }

    static async Task DelayDropdownThen(DropdownMenuItemSlot slot, int generation, int delayMillis, Action action)
    {
        var animatable = slot.DelayAnimatable;
        if (animatable is null)
        {
            action();
            return;
        }

        animatable.SnapTo(0f);
        await animatable.AnimateTo(1f, new TweenSpec<float>(1, delayMillis, EasingFunctions.Linear));
        if (generation == slot.Generation)
            action();
    }

    static void OnItemPointer(DropdownMenuItemSlot slot, PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!slot.Enabled || !slot.HasSubmenuContent || pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                ChangeDropdownHover(slot, +1);
                if (slot.SubmenuOpen)
                    BumpDropdownGeneration(slot);
                else
                    BeginDropdownOpen(slot);
                break;
            case PointerEventType.Exit:
                ChangeDropdownHover(slot, -1);
                ScheduleDropdownClose(slot);
                break;
        }
    }

    static void OnPanelPointer(DropdownMenuItemSlot slot, PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                ChangeDropdownHover(slot, +1);
                BumpDropdownGeneration(slot);
                break;
            case PointerEventType.Exit:
                ChangeDropdownHover(slot, -1);
                ScheduleDropdownClose(slot);
                break;
            case PointerEventType.Release when pointerEvent.Buttons.HasFlag(PointerButtons.Primary):
                LogDropdownDiag(slot, "panel-release-close");
                BumpDropdownGeneration(slot);
                slot.SetSubmenuOpen?.Invoke(false);
                break;
        }
    }

    static void DrawDropdownItem(DrawScope scope, DropdownMenuItemSlot slot)
    {
        var theme = ThemeAmbient.Current;
        var state = slot.Source.CaptureState(theme, slot.Enabled);
        var bounds = scope.SpaceBounds;

        var fillBounds = new Rect(
            bounds.X + 4,
            bounds.Y + 2,
            Math.Max(0, bounds.Width - 8),
            Math.Max(0, bounds.Height - 4));

        var submenuOpened = slot.SubmenuOpen && slot.HasSubmenuContent;
        Color? background = !state.Enabled ? null
            : submenuOpened ? theme.SubtleFillColorSecondary
            : state.Pressed ? theme.SubtleFillColorTertiary
            : state.Hovered || state.Focused ? theme.SubtleFillColorSecondary
            : null;

        if (background is { } color)
            scope.Fill(fillBounds, CornerRadius.All(UiTheme.ControlCornerRadius), color);

        if (slot.Checked == true)
        {
            var glyphColor = !state.Enabled ? theme.TextFillColorDisabled
                : state.Hovered || state.Pressed || submenuOpened ? theme.TextFillColorPrimary
                : theme.TextFillColorSecondary;
            var slotX = bounds.X + DropdownItemPadding.Left;
            var centerY = bounds.Y + bounds.Height / 2;
            if (slot.Radio)
            {
                var dot = new Rect(slotX + 1, centerY - 5, 10, 10);
                scope.Fill(dot, CornerRadius.All(5), glyphColor);
            }
            else
            {
                var path = new PathNode[]
                {
                    new PathNode.MoveTo(slotX + 1.5, centerY),
                    new PathNode.LineTo(slotX + 5, centerY + 3.5),
                    new PathNode.LineTo(slotX + 11, centerY - 4),
                };
                scope.StrokePath(path, glyphColor, 1.6, StrokeLineCap.Round, StrokeLineJoin.Round);
            }
        }
    }

    // ---------------- 右键菜单 ----------------

    /// <summary>右键菜单面构建：项包装（叶子项点击关菜单）+ 面板 + 阴影装饰层（入场滑动）。
    /// 挂载形态见 fluent 附加 <c>Element.ContextMenu</c>（WinUI ContextFlyout 对等），此处只造面。</summary>
    internal static Element BuildContextMenuSurface(IReadOnlyList<Element> items, Action close)
    {
        var theme = ThemeAmbient.Current;

        Element[] wrappedItems = new Element[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var hasSubmenu = items[i] switch
            {
                DropdownMenuItem generated => generated.SubmenuItems is { Count: > 0 },
                _ => false,
            };
            wrappedItems[i] = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                PropagateMinConstraints = true,
                Modifier = new PointerHandlerElement((pointerEvent, pass, size) =>
                {
                    if (!hasSubmenu &&
                        pass == PointerEventPass.Final &&
                        pointerEvent.Type == PointerEventType.Release &&
                        pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    {
                        close();
                    }
                }),
                Children = new[] { items[i] }};
        }

        var panel = new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Modifier = new DropShadowElement(CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new MinSizeElement(DropdownMinWidth, DropdownPanelMinHeight)),
            Children = wrappedItems}.Padding(new Thickness(0, 2, 0, 2));
        return new Box {
            Modifier = new VisualPropertiesElement(
                translationX: 0, translationY: 0,
                translationXTransition: PopupAnimations.EntranceSlideSpec,
                translationYTransition: PopupAnimations.EntranceSlideSpec),
            Children = new Element[] { panel }}.Padding(ThemeShadow.WindowedPopupExtent);
    }

    /// <summary>右键菜单（附加式）：菜单挂到内容元素本身（锚 + 检测修饰器），无包装层——
    /// 等价于 fluent <c>content.ContextMenu(items, enabled, placementMode)</c>，签名保留以兼容既有调用面。</summary>
    [Composable]
    public static Element ContextMenu_Render(
        RenderContext ctx, Element content, IReadOnlyList<Element> items,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true)
    {
        _ = ctx;
        return content.ContextMenu(items, enabled, placementMode);
    }

    // ---------------- 通用浮层 ----------------

    private sealed class FlyoutSlot
    {
        public Action<bool>? SetOpen { get; set; }
        public bool OpenState { get; set; }
        public bool Enabled { get; set; } = true;
        public Action<PointerEvent, PointerEventPass, Size> ToggleHandler { get; }
        public FlyoutSlot()
        {
            ToggleHandler = (e, p, s) => ObserveAnchorRelease(this, e, p, s);
        }
    }

    /// <summary>通用浮层面板面（FlyoutPresenter/ToolTip/ContentDialog 共用基线）：
    /// Medium 阴影 + 圆角裁剪 + 底色 + 描边 + 可选 Min/Max 宽高 + 内边距，
    /// Acrylic 底以 SolidBackgroundFillColorBase 等值（既定等价口径）。</summary>
    internal static Modifier PanelSurface(
        UiTheme theme, double radius, Thickness padding,
        double? minWidth = null, double? maxWidth = null, Color? background = null,
        bool shadow = true, double? minHeight = null, double? maxHeight = null)
    {
        var corner = CornerRadius.All(radius);
        var modifier = Modifier.Empty;
        if (shadow)
            modifier = modifier.Then(new DropShadowElement(corner, ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)));
        modifier = modifier
            .Then(new ClipElement(radius: corner))
            .Then(new BackgroundElement(background ?? theme.SolidBackgroundFillColorBase))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1));
        if (minWidth is not null || minHeight is not null)
            modifier = modifier.Then(new MinSizeElement(minWidth, minHeight));
        if (maxWidth is not null || maxHeight is not null)
            modifier = modifier.Then(new MaxSizeElement(maxWidth, maxHeight));
        return modifier.Then(new PaddingElement(padding));
    }

    // 模板通用时长：ControlFasterAnimationDuration(83ms, Linear) / ControlFastAnimationDuration(167ms) 淡入淡出 /
    // ControlNormalAnimationDuration(250ms)（Common_themeresources_any）。
    private static readonly TweenSpec<float> PopupFadeFasterSpec = new(83, easing: EasingFunctions.Linear);
    private static readonly TweenSpec<float> PopupFadeFastSpec = new(167);
    private static readonly TweenSpec<float> PopupFadeNormalSpec = new(250);

    [Composable]
    public static Element Flyout_Render(
        RenderContext ctx, Element anchor, Element content,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top,
        double offsetX = 0, double offsetY = 0, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new FlyoutSlot());
        var (open, setOpen) = ctx.UseState(false);
        slot.OpenState = open;
        slot.SetOpen = setOpen;
        slot.Enabled = enabled;
        var theme = ThemeAmbient.Current;

        // FlyoutPresenter 面：内容不再裸传（无底色时浮层面板透明不可见）。入场/退场淡入淡出 167ms（Flyout.cpp 的 PopupThemeAnimation 口径）。
        var presenter = new Box {
            Modifier = PanelSurface(theme, 8, new Thickness(16, 15, 16, 17))
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Fade) | Transition.Exit(Transition.Fade), PopupFadeFastSpec)),
            Children = new Element[] { content }};
        var decorated = new Box {
            Children = new Element[] { presenter }}.Padding(ThemeShadow.WindowedPopupExtent);

        var anchored = anchor with
        {
            Modifier = anchor.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = open,
                IsLightDismissEnabled = true,
                OnDismissRequest = () => setOpen(false),
                PlacementMode = placementMode,
                OffsetX = offsetX,
                OffsetY = offsetY,
                DecorationInsets = ThemeShadow.WindowedPopupExtent,
            }),
        };

        return new Box {
            Children = new Element[]
            {
                new Box {
                    Modifier = new PointerHandlerElement(slot.ToggleHandler),
                    Children = new[] { anchored }},
            }};
    }

    static void ObserveAnchorRelease(FlyoutSlot slot, PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!slot.Enabled ||
            pass != PointerEventPass.Final ||
            pointerEvent.Type != PointerEventType.Release ||
            !pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
        {
            return;
        }

        slot.OpenState = !slot.OpenState;
        slot.SetOpen?.Invoke(slot.OpenState);
    }

    // ---------------- 工具提示 ----------------

    private sealed class TooltipSlot
    {
        public Action<bool>? SetVisible { get; set; }
        public Animatable<float, AnimationVector1D>? DelayAnimatable { get; set; }
        public int Generation { get; set; }
        public bool Enabled { get; set; } = true;
        public int InitialDelayMillis { get; set; } = 500;
        public Action<PointerEvent, PointerEventPass, Size> Handler { get; }
        public TooltipSlot()
        {
            Handler = (e, p, s) => OnTooltipPointer(this, e, p, s);
        }
    }

    [Composable]
    public static Element Tooltip_Render(
        RenderContext ctx, Element content, string text,
        int initialDelayMillis = 500,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new TooltipSlot());
        var (visible, setVisible) = ctx.UseState(false);
        slot.SetVisible = setVisible;
        slot.DelayAnimatable = ctx.UseAnimatable(0f, TwoWayConverters.Float);
        slot.Enabled = enabled;
        slot.InitialDelayMillis = initialDelayMillis;

        var theme = ThemeAmbient.Current;
        var anchoredContent = content with
        {
            Modifier = content.Modifier.Then(new PopupAnchorElement
            {
                // ToolTip 面同通用浮层基线带 Medium 阴影：装饰边距由内容 Padding(MediumExtent)
                // 手填并经 DecorationInsets 声明（窗口含阴影空间、定位按面板口径，同选择器飞层）。
                Content = new Box {
                    Children = new Element[]
                    {
                        new Box {
                            // ToolTip 样式以 DefaultToolTipStyle 为准
                            // （CommonStyles/ToolTip_themeresources.xaml，WASDK shipped generic.xaml 同源）：
                            // CornerRadius={ThemeResource ControlCornerRadius} 且模板绑定到
                            // ContentPresenter.CornerRadius，Padding={StaticResource ToolTipBorderPadding}
                            // =(9,6,9,8)、MaxWidth 320；阴影由 ToolTip 代码 ApplyElevationEffect
                            // (baseElevation=16) 施加，与 PanelSurface Medium 同档；
                            // 进出场 FadeIn/FadeOutThemeAnimation（167ms）。
                            Modifier = PanelSurface(
                                    theme, UiTheme.ControlCornerRadius, new Thickness(9, 6, 9, 8), maxWidth: 320)
                                .Then(new TransitionElement(
                                    Transition.Enter(Transition.Fade) | Transition.Exit(Transition.Fade), PopupFadeFastSpec)),
                            Children = new Element[] { new Text { Value = text } }},
                    }}.Padding(ThemeShadow.MediumExtent),
                IsOpen = visible,
                IsLightDismissEnabled = false,
                PlacementMode = placementMode,
                DecorationInsets = ThemeShadow.MediumExtent,
            }),
        };

        return new Box {
            Modifier = new PointerHandlerElement(slot.Handler),
            Children = new Element[] { anchoredContent }};
    }

    static void OnTooltipPointer(TooltipSlot slot, PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!slot.Enabled || pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                BeginTooltipShow(slot);
                break;
            case PointerEventType.Exit:
            case PointerEventType.Press:
                CancelTooltipShow(slot);
                slot.SetVisible?.Invoke(false);
                break;
        }
    }

    static void BeginTooltipShow(TooltipSlot slot)
    {
        var generation = ++slot.Generation;
        _ = ShowTooltipAfterDelay(slot, generation);
    }

    static void CancelTooltipShow(TooltipSlot slot)
    {
        slot.Generation++;
        slot.DelayAnimatable?.Stop();
    }

    static async Task ShowTooltipAfterDelay(TooltipSlot slot, int generation)
    {
        var animatable = slot.DelayAnimatable;
        if (animatable is null)
            return;

        var delay = Math.Max(0, slot.InitialDelayMillis);
        animatable.SnapTo(0f);
        await animatable.AnimateTo(1f, new TweenSpec<float>(1, delay, EasingFunctions.Linear));

        if (generation == slot.Generation)
            slot.SetVisible?.Invoke(true);
    }

    private sealed class MenuBarSlot
    {
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        /// <summary>当前打开索引镜像（供悬停/键盘委托读最新值，不靠渲染闭包）。</summary>
        public int OpenIndexNow { get; set; } = -1;

        /// <summary>打开索引写入器镜像（UseState 的 setter，渲染期刷新）。</summary>
        public Action<int>? SetOpenIndex { get; set; }

        public bool[] HasItems { get; set; } = Array.Empty<bool>();
        public int Count { get; set; }
        public bool Enabled { get; set; } = true;

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }
    }

    static Element LeafElement(MenuLeaf leaf, Action onPicked)
    {
        Element[]? submenu = null;
        if (leaf.Submenu is { Count: > 0 })
        {
            var list = new List<Element>(leaf.Submenu.Count);
            foreach (var child in leaf.Submenu)
                list.Add(LeafElement(child, onPicked));
            submenu = list.ToArray();
        }

        return new DropdownMenuItem(
            () =>
            {
                leaf.OnClick?.Invoke();
                onPicked();
            },
            true,
            Children: new Element[] { new Text { Value = leaf.Header } },
            SubmenuItems: submenu);
    }

    [Composable]
    public static Element MenuBar_Render(
        RenderContext ctx, IReadOnlyList<MenuBarItem> items, bool enabled = true)
    {
        var (openIndex, setOpenIndex) = ctx.UseState(-1);
        var slot = ctx.UseMemo(() => new MenuBarSlot());
        var theme = ThemeAmbient.Current;
        var scrollState = ctx.UseMemo(() => new ScrollState());

        // 镜像最新值供悬停/键盘委托读（闭包捕获的是渲染期值，事件迟到时以槽为准）。
        slot.OpenIndexNow = openIndex;
        slot.SetOpenIndex = setOpenIndex;
        slot.Enabled = enabled;
        slot.Count = items.Count;
        slot.HasItems = items.Select(item => item.Items is { Count: > 0 }).ToArray();

        var topItems = new List<Element>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var interaction = slot.For(i);
            var isOpen = openIndex == i;
            var hasItems = slot.HasItems[i];

            var semantics = new SemanticsConfiguration();
            semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            semantics.Set(SemanticsProperties.Expanded, isOpen);

            var header = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        // MenuBarItem 状态色：Pressed/Selected=Tertiary、PointerOver=Secondary（themeresources）。
                        if (enabled && state.Pressed)
                            scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorTertiary);
                        else if (enabled && isOpen)
                            scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorTertiary);
                        else if (enabled && state.Hovered)
                            scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorSecondary);
                        if (state.KeyboardFocused)
                            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(5), theme.FocusStrokeColorOuter, 1);
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled && hasItems)
                            setOpenIndex(isOpen ? -1 : index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new PointerHandlerElement((pointerEvent, pass, _) =>
                    {
                        // hover-switch（MenuBarItem.cpp OnPointerEntered）：任意菜单打开时悬停兄弟顶栏即展开其菜单；
                        // 无菜单项悬停是空操作（不关当前菜单，与 ShowMenuFlyout 的 Size==0 早退一致）。
                        if (!enabled || pass != PointerEventPass.Main || pointerEvent.Type != PointerEventType.Enter)
                            return;
                        if (slot.OpenIndexNow >= 0 && slot.OpenIndexNow != index && slot.HasItems[index])
                            slot.SetOpenIndex?.Invoke(index);
                    }))
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new SemanticsElement(semantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        // Enter/Space 打开（ShowMenuFlyout 语义：只开不关，关由再次点击/外点负责）。
                        if (enabled && hasItems)
                            setOpenIndex(index);
                    }) { Enabled = enabled && hasItems, Holder = interaction.Source })
                    .Then(new KeyHandlerElement((keyEvent, pass) => OnMenuBarKey(slot, index, keyEvent, pass)))
                    .Then(new MinSizeElement(null, 32))
                    .Then(new PaddingElement(new Thickness(12, 5, 12, 6))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = items[i].Header,
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                }};

            var leaves = items[i].Items;
            Element attached = leaves is { Count: > 0 }
                ? AttachSelectionPopup(header, scrollState, isOpen,
                    BuildLeafElements(leaves, () => setOpenIndex(-1)),
                    onDismissRequest: () => setOpenIndex(-1), onClosed: null,
                    minPopupWidth: DropdownMinWidth,
                    panelPadding: new Thickness(0, 2, 0, 2), entranceSlide: true)
                : header;
            topItems.Add(attached);
        }

        return new Row {
            // MenuBarItemMargin=4,4,4,4：相邻项间距 8；悬停穿透标记保证菜单打开期间顶栏仍是命中目标。
            Spacing = 8,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.Then(new HoverPassThroughElement()),
            Children = topItems};
    }

    /// <summary>顶栏键盘（MenuBarItem::OnMenuBarItemKeyDown）：Down 开菜单、左右移焦（开菜单时跟随切换，无菜单项则关闭）。</summary>
    private static bool OnMenuBarKey(MenuBarSlot slot, int index, KeyEvent keyEvent, KeyEventPass pass)
    {
        if (!slot.Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
            return false;

        switch (keyEvent.Key)
        {
            case Key.Down:
                if (slot.HasItems[index])
                {
                    slot.SetOpenIndex?.Invoke(index);
                    return true;
                }

                return false;
            case Key.Right:
                return MoveTopFocus(slot, index, +1);
            case Key.Left:
                return MoveTopFocus(slot, index, -1);
            default:
                return false;
        }
    }

    private static bool MoveTopFocus(MenuBarSlot slot, int from, int dir)
    {
        if (slot.Count == 0)
            return false;

        var wasOpen = slot.OpenIndexNow >= 0;
        var next = from;
        for (var step = 0; step < slot.Count; step++)
        {
            next = (next + dir + slot.Count) % slot.Count;
            if (next == from)
                return wasOpen;
            if (!slot.For(next).Focusable.RequestFocus())
                continue;
            if (wasOpen)
                slot.SetOpenIndex?.Invoke(slot.HasItems[next] ? next : -1);
            return true;
        }

        return wasOpen;
    }

    static Element[] BuildLeafElements(IReadOnlyList<MenuLeaf> leaves, Action onPicked)
    {
        var list = new List<Element>(leaves.Count);
        foreach (var leaf in leaves)
            list.Add(LeafElement(leaf, onPicked));
        return list.ToArray();
    }

    private sealed class CommandBarSlot
    {
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        public InteractionState OverflowInteraction { get; } = CreateInteraction();

        /// <summary>内层行可用宽度（WidthObserver 测量回写）。</summary>
        public SnapshotState<double> AvailableWidth { get; } = new(0);

        /// <summary>各主命令排列宽（绘制期回写，两趟收敛动态溢出；未量到时按 MinWidth 56 估算）。</summary>
        public SnapshotState<double>[] ItemWidths { get; set; } = Array.Empty<SnapshotState<double>>();

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }

        private static InteractionState CreateInteraction()
        {
            var source = new InteractionSource();
            return new InteractionState(source, new Focusable { InteractionSource = source });
        }
    }

    [Composable]
    public static Element CommandBar_Render(
        RenderContext ctx, IReadOnlyList<CommandItem> primaryCommands,
        IReadOnlyList<CommandItem>? secondaryCommands = null, bool enabled = true, Element? content = null)
    {
        var (open, setOpen) = ctx.UseState(false);
        var slot = ctx.UseMemo(() => new CommandBarSlot());
        var theme = ThemeAmbient.Current;
        var scrollState = ctx.UseMemo(() => new ScrollState());

        if (slot.ItemWidths.Length != primaryCommands.Count)
        {
            slot.ItemWidths = new SnapshotState<double>[primaryCommands.Count];
            for (var i = 0; i < slot.ItemWidths.Length; i++)
                slot.ItemWidths[i] = new SnapshotState<double>(0);
        }

        var hasSecondary = secondaryCommands is { Count: > 0 };
        var visibleCount = ComputeVisibleCount(slot, primaryCommands.Count, hasSecondary);
        var showOverflowButton = hasSecondary || visibleCount < primaryCommands.Count;

        var children = new List<Element>(primaryCommands.Count + 3);
        // 模板：PrimaryItemsControl 靠右、Content 居中、溢出钮最右；闭合态整条透明（CommandBarBackground=Transparent）。
        children.Add(new Spacer());
        if (content is not null)
        {
            children.Add(content);
            children.Add(new Spacer());
        }

        for (var i = 0; i < visibleCount; i++)
            children.Add(PrimaryCommandElement(slot, primaryCommands[i], i, enabled, theme));

        if (showOverflowButton)
        {
            var leaves = new List<Element>();
            void AddLeaf(CommandItem command)
            {
                var captured = command;
                var capturedToggle = captured.OnCheckedChanged is not null || captured.IsChecked;
                leaves.Add(new DropdownMenuItem(
                    () =>
                    {
                        if (enabled)
                        {
                            captured.OnClick?.Invoke();
                            captured.OnCheckedChanged?.Invoke(!captured.IsChecked);
                            setOpen(false);
                        }
                    },
                    true,
                    Children: new Element[]
                    {
                        captured.Icon is null
                            ? new Text { Value = captured.Label }
                            : new Row {
                                Spacing = 8,
                                Children = new Element[]
                                {
                                    captured.Icon,
                                    new Text { Value = captured.Label },
                                }},
                    },
                    // 溢出中的切换项带勾选框（AppBarToggleButton OverflowCheckGlyph）。
                    CheckedState: capturedToggle ? captured.IsChecked : null));
            }

            // 溢出菜单构成：次命令在前、被动态溢出的主命令在后。
            if (secondaryCommands is not null)
            {
                foreach (var command in secondaryCommands)
                    AddLeaf(command);
            }

            for (var i = visibleCount; i < primaryCommands.Count; i++)
                AddLeaf(primaryCommands[i]);

            var overflowInteraction = slot.OverflowInteraction;
            var overflowSemantics = new SemanticsConfiguration();
            overflowSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            overflowSemantics.Set(SemanticsProperties.Expanded, open);

            var overflowButton = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        if (!enabled)
                            return;
                        var bounds = scope.SpaceBounds;
                        var state = overflowInteraction.Source.CaptureState(theme, enabled);
                        if (state.Pressed || open)
                            scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorTertiary);
                        else if (state.Hovered)
                            scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorSecondary);
                        if (state.KeyboardFocused)
                            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(5), theme.FocusStrokeColorOuter, 1);
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            setOpen(!open);
                    }) { Enabled = enabled, InteractionSource = overflowInteraction.Source })
                    .Then(new FocusableElement(existingNode: overflowInteraction.Focusable))
                    .Then(new SemanticsElement(overflowSemantics))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            setOpen(!open);
                    }) { Enabled = enabled, Holder = overflowInteraction.Source })
                    .Then(new MinSizeElement(48, 48)),
                Children = new Element[]
                {
                    new Icon(IconImages.More16, 20,
                        enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled, enabled),
                }};

            // 溢出呈现器：MinWidth 160 / MaxHeight 198（CommandBarOverflow* 资源），右缘对齐溢出钮（BottomEdgeAlignedRight 的镜像上方版）。
            children.Add(AttachSelectionPopup(overflowButton, scrollState, open, leaves,
                onDismissRequest: () => setOpen(false), onClosed: null,
                maxPopupHeight: 198, minPopupWidth: 160,
                placementMode: FlyoutPlacementMode.TopEdgeAlignedRight,
                panelPadding: new Thickness(0, 2, 0, 2), entranceSlide: true));
        }

        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    // 打开态才有实底+边框（CommandBarBackgroundOpen/BorderThicknessOpen），闭合透明无边。
                    if (!open)
                        return;
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.Zero, theme.SolidBackgroundFillColorBase);
                    scope.Stroke(bounds, CornerRadius.Zero, theme.CardStrokeColorDefault, 1);
                }))
                .Then(new MinSizeElement(null, 48))
                .Then(new PaddingElement(new Thickness(4, 0, 0, 0))),
            Children = new Element[]
            {
                new Row {
                    Spacing = 4,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty
                        .Then(new WidthObserverElement(width => slot.AvailableWidth.Value = width)),
                    Children = children},
            }};
    }

    /// <summary>动态溢出可见计数：按已量到的项宽前缀装箱（首趟宽度未知时全显，第二趟收敛）。</summary>
    private static int ComputeVisibleCount(CommandBarSlot slot, int total, bool hasSecondary)
    {
        var available = slot.AvailableWidth.Value;
        if (available <= 0 || total == 0)
            return total;

        const double spacing = 4;
        const double overflowButtonWidth = 48;
        var acc = 0.0;
        var visible = 0;
        for (var i = 0; i < total; i++)
        {
            var measured = i < slot.ItemWidths.Length ? slot.ItemWidths[i].Peek() : 0;
            var itemWidth = measured > 0 ? measured : 56;
            var needsButton = hasSecondary || i + 1 < total;
            var reserved = needsButton ? overflowButtonWidth + spacing : 0;
            if (acc + itemWidth + reserved > available)
                break;
            acc += itemWidth + (visible > 0 ? spacing : 0);
            visible++;
        }

        return visible;
    }

    private static Element PrimaryCommandElement(CommandBarSlot slot, CommandItem command, int index, bool enabled, UiTheme theme)
    {
        var interaction = slot.For(index);
        var capturedIndex = index;
        var isToggle = command.OnCheckedChanged is not null || command.IsChecked;
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        if (isToggle)
            semantics.Set(SemanticsProperties.ToggleableState,
                command.IsChecked ? ToggleableState.On : ToggleableState.Off);

        void Activate()
        {
            if (!enabled)
                return;
            command.OnClick?.Invoke();
            command.OnCheckedChanged?.Invoke(!command.IsChecked);
        }

        // 前景：选中时反白（强调底）、禁用灰、常态主文本色（AppBarToggleButton Checked 前景口径）。
        var foreground = !enabled
            ? theme.TextFillColorDisabled
            : command.IsChecked ? theme.TextOnAccentFillColorPrimary : theme.TextFillColorPrimary;

        return new Column {
            Spacing = 2,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Modifier = Modifier.Empty
                // 状态底（AppBarButton/AppBarToggleButton 模板）：悬停 Secondary、按下 Tertiary、
                // 选中强调色（禁用为 AccentDisabled）；键盘焦点描外环。同时回写宽度供溢出计算。
                .Then(new CustomDrawElement(null, scope =>
                {
                    if (capturedIndex < slot.ItemWidths.Length)
                        slot.ItemWidths[capturedIndex].Value = scope.SpaceBounds.Width;

                    if (!enabled && !command.IsChecked)
                        return;

                    var bounds = scope.SpaceBounds;
                    var state = interaction.Source.CaptureState(theme, enabled);
                    if (command.IsChecked)
                        scope.Fill(bounds, CornerRadius.All(4),
                            enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled);
                    else if (enabled && state.Pressed)
                        scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorTertiary);
                    else if (enabled && state.Hovered)
                        scope.Fill(bounds, CornerRadius.All(4), theme.SubtleFillColorSecondary);

                    if (state.KeyboardFocused)
                        scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(5), theme.FocusStrokeColorOuter, 1);
                }))
                .Then(new ClickableElement(Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(Activate) { Enabled = enabled, Holder = interaction.Source })
                .Then(new MinSizeElement(56, 48))
                .Then(new PaddingElement(new Thickness(8, 6, 8, 4))),
            Children = new Element[]
            {
                command.Icon ?? new Text
                {
                    Value = command.Label.Length > 0 ? command.Label[..1] : "?",
                    Style = LocalTextStyle.Current with { Color = foreground },
                },
                new Text
                {
                    Value = command.Label,
                    Style = LocalTextStyle.Current with
                    {
                        FontSize = 12,
                        Color = foreground,
                    },
                },
            }};
    }

    /// <summary>内置设置项的保留 Tag（isSettingsVisible 时脚部生成）。</summary>
    

    private enum NavDisplayMode
    {
        Expanded,
        Compact,
        Minimal,
    }

    private sealed class NavItemDrawState
    {
        public required InteractionState Interaction { get; init; }
        public bool Selected { get; set; }
        public bool ItemEnabled { get; set; } = true;

        /// <summary>项深度（深度≥1 时指示胶囊左缘 = 一级图标右边缘 + (深度-1)×31；深度0 贴 LayoutRoot 左缘。
        /// 2026-12-15 用户以 WinUI Gallery 截图两次纠正：先撤回“贴内容起点”，再明确胶囊与图标右缘对齐、
        /// 二级文字与一级文字对齐，以此为准）。</summary>
        public int Depth { get; set; }

        /// <summary>左侧指示胶囊的展示动画（与 SelectorBar/ListViewItem 共用 CapsuleRevealSpec，沿 Y 轴）。</summary>
        public Animatable<float, AnimationVector1D>? Reveal { get; set; }
        public bool WasSelected { get; set; }

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            // 项按钮边距 (4,2)：底画在内缩矩形上（NavigationViewItemButtonMargin）。
            var rect = new Rect(bounds.X + 4, bounds.Y + 2,
                Math.Max(0, bounds.Width - 8), Math.Max(0, bounds.Height - 4));
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, ItemEnabled);

            // 底色按 themeresources 状态表：常态透明 / 悬停 Secondary / 按下 Tertiary；
            // 选中：Secondary / 悬停 Tertiary / 按下 Secondary（Checked 与 Selected 同表）。
            Color? fill = null;
            if (Selected)
                fill = !ItemEnabled || state.Pressed ? theme.SubtleFillColorSecondary
                    : state.Hovered ? theme.SubtleFillColorTertiary
                    : theme.SubtleFillColorSecondary;
            else if (ItemEnabled)
                fill = state.Pressed ? theme.SubtleFillColorTertiary
                    : state.Hovered ? theme.SubtleFillColorSecondary
                    : null;

            if (fill is { } color)
                scope.Fill(rect, radius, color);

            // 左侧指示胶囊（3×16、半径 1.5 满圆端、强调色居中）：选中翻转时沿 Y 轴展示动画
            // （高度 4→16 + 不透明度，CapsuleRevealSpec），按下纵向缩至 0.625（与 ListViewItem 同口径）。
            // 胶囊左缘：深度0 恒贴 LayoutRoot 左缘（rect.X = 行左+4）；深度>=1 对齐一级图标右边缘
            // （行左+4+12 居中左距+16 图标宽 = 行左+32）再随深度逐级 +31——WinUI Gallery 实测：
            // 二级胶囊左缘与一级图标右缘同线、二级文字与一级文字同线（文本在行左+47）。
            if (Selected && Reveal is not null)
            {
                var progress = Math.Clamp(Reveal.Value, 0f, 1f);
                if (progress > 0f)
                {
                    var pillHeight = (4 + 12 * progress) * (state.Pressed ? 0.625f : 1f);
                    var pillX = Depth == 0 ? rect.X : rect.X + 28 + (Depth - 1) * 31;
                    var pill = new Rect(
                        pillX,
                        rect.Y + (rect.Height - pillHeight) / 2,
                        3,
                        pillHeight);
                    scope.Fill(pill, CornerRadius.All(1.5),
                        (ItemEnabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled)
                            .WithAlpha((byte)(255 * progress)));
                }
            }

            if (state.KeyboardFocused)
            {
                scope.Stroke(rect.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
                scope.Stroke(rect, radius, theme.FocusStrokeColorInner, 1);
            }
        }
    }

    private sealed class NavigationViewSlot
    {
        public Dictionary<string, InteractionState> Interactions { get; } = new();
        public Dictionary<string, NavItemDrawState> DrawStates { get; } = new();
        public ScrollState MenuScroll { get; } = new();
        public SnapshotState<double> Width { get; } = new(0);
        public NavDisplayMode LastMode { get; set; } = NavDisplayMode.Compact;
        public bool ModeInitialized { get; set; }
        public bool ForceClosed { get; set; }

        public InteractionState For(string key)
        {
            if (!Interactions.TryGetValue(key, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[key] = interaction;
            }

            return interaction;
        }

        public NavItemDrawState DrawFor(string key)
        {
            if (!DrawStates.TryGetValue(key, out var state))
            {
                state = new NavItemDrawState { Interaction = For(key) };
                DrawStates[key] = state;
            }

            return state;
        }
    }

    [Composable]
    public static Element NavigationView_Render(
        RenderContext ctx,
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
        bool isSettingsVisible = false, string? settingsItemLabel = null,
        bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new NavigationViewSlot());
        var (expandedTags, setExpandedTags) = ctx.UseState(new HashSet<string>());
        var (flyoutTag, setFlyoutTag) = ctx.UseState<string?>(null);
        var theme = ThemeAmbient.Current;

        var observedWidth = slot.Width.Value;
        var mode = paneDisplayMode switch
        {
            NavigationViewPaneDisplayMode.Left => NavDisplayMode.Expanded,
            NavigationViewPaneDisplayMode.LeftCompact => NavDisplayMode.Compact,
            NavigationViewPaneDisplayMode.LeftMinimal => NavDisplayMode.Minimal,
            NavigationViewPaneDisplayMode.Auto =>
                observedWidth >= expandedModeThresholdWidth ? NavDisplayMode.Expanded
                : observedWidth > 0 && observedWidth < compactModeThresholdWidth ? NavDisplayMode.Minimal
                : NavDisplayMode.Compact,
            var other => throw new ArgumentOutOfRangeException(
                nameof(paneDisplayMode), other, "Top/TopCompact pane modes are not supported (Left family + Auto only)."),
        };

        // 模式切换的窗格开合（镜像 WinUI UpdatePaneDisplayMode）：进 Compact/Minimal 关窗格；
        // 回到 Expanded 且曾被强制关时重开。经回调同步受控状态，不本地吞。
        ctx.UseEffect(() =>
        {
            if (!slot.ModeInitialized)
            {
                slot.ModeInitialized = true;
                slot.LastMode = mode;
                // 首挂即 Compact/Minimal 时 WinUI 同样收起窗格（initial non-forced update）。
                if (mode != NavDisplayMode.Expanded && isPaneOpen)
                {
                    slot.ForceClosed = true;
                    onPaneOpenChanged?.Invoke(false);
                }

                return;
            }

            if (mode == slot.LastMode)
                return;

            slot.LastMode = mode;
            if (mode != NavDisplayMode.Expanded && isPaneOpen)
            {
                slot.ForceClosed = true;
                onPaneOpenChanged?.Invoke(false);
            }
            else if (mode == NavDisplayMode.Expanded && slot.ForceClosed && !isPaneOpen)
            {
                slot.ForceClosed = false;
                onPaneOpenChanged?.Invoke(true);
            }
        }, mode);

        var expandedStyle = mode == NavDisplayMode.Expanded || isPaneOpen;
        var settingsItem = isSettingsVisible
            ? new NavigationItem(settingsItemLabel ?? "Settings", Tag: NavigationViewTags.Settings,
                Icon: new Icon(IconImages.NavSettings16, 16, theme.TextFillColorPrimary, true))
            : null;

        void Select(NavigationItem item)
        {
            if (!enabled || !item.IsEnabled || item.IsHeader)
                return;

            var tag = item.EffectiveTag;
            onItemInvoked?.Invoke(tag);
            if (!string.Equals(tag, selectedTag, StringComparison.Ordinal))
                onSelectionChanged?.Invoke(tag);
        }

        void ToggleGroup(string tag)
        {
            var next = new HashSet<string>(expandedTags);
            if (!next.Remove(tag))
                next.Add(tag);
            setExpandedTags(next);
        }

        // 选中子项的祖先组始终展开（WinUI 语义：选中项必可见）：派生集合不回写状态，
        // 手动收起在下一次渲染仍被覆盖——与 WinUI 从卡片/搜索直达深层项时自动展开父组一致。
        var effectiveExpanded = new HashSet<string>(expandedTags);
        if (selectedTag is not null)
        {
            void AddSelectedAncestors(IReadOnlyList<NavigationItem> items)
            {
                foreach (var item in items)
                {
                    if (item.Children is not { Count: > 0 })
                        continue;
                    if (item.Children.Any(c => string.Equals(c.EffectiveTag, selectedTag, StringComparison.Ordinal)))
                        effectiveExpanded.Add(item.EffectiveTag);
                    else
                        AddSelectedAncestors(item.Children);
                }
            }

            AddSelectedAncestors(menuItems);
        }

        // 可见行扁平表（键盘导航/焦点移动）：组头跳过，展开组的子项计入。
        var flatRows = new List<(NavigationItem Item, string Key, int Depth)>();
        void Flatten(IReadOnlyList<NavigationItem> items, int depth, string prefix)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.IsHeader)
                    continue;

                var key = prefix + "/" + item.EffectiveTag;
                flatRows.Add((item, key, depth));
                if (item.Children is { Count: > 0 } && effectiveExpanded.Contains(item.EffectiveTag))
                    Flatten(item.Children, depth + 1, key);
            }
        }

        Flatten(menuItems, 0, "");
        if (footerMenuItems is not null)
            Flatten(footerMenuItems, 0, "footer");
        if (settingsItem is not null && settingsItem.IsEnabled)
            flatRows.Add((settingsItem, "/__settings", 0));

        bool OnNavKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var focusedIndex = -1;
            for (var i = 0; i < flatRows.Count; i++)
            {
                if (slot.Interactions.TryGetValue(flatRows[i].Key, out var interaction) &&
                    interaction.Focusable.IsFocused)
                {
                    focusedIndex = i;
                    break;
                }
            }

            switch (keyEvent.Key)
            {
                case Key.Down when focusedIndex >= 0 && focusedIndex + 1 < flatRows.Count:
                    slot.For(flatRows[focusedIndex + 1].Key).Focusable.RequestFocus();
                    return true;
                case Key.Up when focusedIndex > 0:
                    slot.For(flatRows[focusedIndex - 1].Key).Focusable.RequestFocus();
                    return true;
                case Key.Right when focusedIndex >= 0:
                {
                    var (item, _, _) = flatRows[focusedIndex];
                    if (item.Children is { Count: > 0 } && !effectiveExpanded.Contains(item.EffectiveTag))
                    {
                        ToggleGroup(item.EffectiveTag);
                        return true;
                    }
                    return false;
                }
                case Key.Left when focusedIndex >= 0:
                {
                    var (item, _, _) = flatRows[focusedIndex];
                    if (item.Children is { Count: > 0 } && effectiveExpanded.Contains(item.EffectiveTag))
                    {
                        ToggleGroup(item.EffectiveTag);
                        return true;
                    }
                    return false;
                }
                default:
                    return false;
            }
        }

        Element NavIcon(NavigationItem item) =>
            item.Icon ?? new Text
            {
                Value = item.Label.Length > 0 ? item.Label[..1] : "?",
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
            };

        Element BuildItem(NavigationItem item, string key, int depth, bool inFlyout)
        {
            var tag = item.EffectiveTag;
            var hasChildren = item.Children is { Count: > 0 };
            var isExpandedGroup = hasChildren && effectiveExpanded.Contains(tag);
            var selected = string.Equals(tag, selectedTag, StringComparison.Ordinal);
            var itemEnabled = enabled && item.IsEnabled;
            var drawState = slot.DrawFor(key);
            drawState.Selected = selected;
            drawState.ItemEnabled = itemEnabled;
            drawState.Depth = depth;
            var reveal = drawState.Reveal ??= new Animatable<float, AnimationVector1D>(
                0f, TwoWayConverters.Float, ctx.FrameClock);
            if (selected && !drawState.WasSelected)
            {
                reveal.SnapTo(0f);
                _ = RunCapsuleReveal(reveal);
            }
            else if (!selected)
            {
                reveal.Stop();
            }

            drawState.WasSelected = selected;

            void OnRowActivate()
            {
                if (!itemEnabled)
                    return;

                if (inFlyout)
                {
                    Select(item);
                    setFlyoutTag(null);
                    return;
                }

                if (hasChildren && !expandedStyle)
                {
                    // 紧凑列父项：开飞出子菜单（不选中父项）。
                    setFlyoutTag(tag);
                    return;
                }

                if (hasChildren)
                    ToggleGroup(tag);
                Select(item);
            }

            // 项行结构（对照 NavigationViewItem 模板）：指示条在 LayoutRoot 左缘（Margin 4,2 内 x=0..3）、
            // 与 ContentGrid 叠放、不占布局宽（条由 NavItemDrawState 绘制，见胶囊左缘）；
            // ContentGrid.Margin.Left = Depth*31（c_itemIndentation=31）、IconColumn 宽 40（有图标时）、
            // ContentPresenter 左距 4。此前顺序槽位+8 间距叠加使二级项文本深约 15px、指示条离文本过远。
            var contentChildren = new List<Element>();
            var hasIconBox = false;
            if (expandedStyle)
            {
                if (item.Icon is not null || hasChildren || depth == 0)
                {
                    hasIconBox = true;
                    contentChildren.Add(new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty.Then(new SizeElement(40, 16)),
                        Children = new Element[] { NavIcon(item) }});
                }

                contentChildren.Add(new Text
                {
                    Value = item.Label,
                    Style = LocalTextStyle.Current with
                    {
                        Color = itemEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                });
                contentChildren.Add(new Spacer());
                if (hasChildren)
                {
                    // 对照 WinUI 模板：chevron 居中于 40 宽槽、槽右缘负边距 -14（ExpandChevronMargin 0,0,-14,0）；
                    // 字形用细 chevron E76C/E70D（12px 画幅），禁用 EDDA 粗箭头。
                    contentChildren.Add(new Box {
                        VerticalContentAlignment = VerticalAlignment.Stretch,
                        Modifier = Modifier.Empty
                            .Then(new OffsetElement(new Point(14, 0)))
                            .Then(new SizeElement(40, null)),
                        Children = new Element[]
                        {
                            new Icon(
                                isExpandedGroup ? IconImages.ChevronDown12 : IconImages.ChevronRight12,
                                12, theme.TextFillColorSecondary, enabled),
                        }});
                }
            }
            else
            {
                hasIconBox = true;
                contentChildren.Add(new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty.Then(new SizeElement(40, 16)),
                    Children = new Element[] { NavIcon(item) }});
            }

            // 内容行：左缩进 = Depth*31 +（无图标列时 IconColumn 折叠宽 8 + ContentPresenter 左距 4）；
            // 图标→文本间距 4。深度1 无图标文本位 = 4+31+8+4 = 行左+47，与一级文本位 +48 对齐（WinUI 模板原值）。
            var contentRow = new Row {
                Spacing = 4,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = contentChildren}.Padding(new Thickness(depth * 31 + (hasIconBox ? 0 : 12), 0, 0, 0)).Weight(1);

            var inner = new Row {
                Spacing = 0,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = new Element[] { contentRow }}.Padding(new Thickness(4, 0, 8, 0));

            var boxChildren = new List<Element> { inner };

            Element row = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                // 纵向拉满本行（MinHeight 36）：内层 Row 按自身量测高顶对齐时指示条/图标/文本贴顶非居中。
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(drawState, drawState.Draw))
                    .Then(new ClickableElement(OnRowActivate) { Enabled = itemEnabled, InteractionSource = drawState.Interaction.Source })
                    .Then(new FocusableElement(existingNode: drawState.Interaction.Focusable))
                    .Then(new KeyActivateElement(OnRowActivate) { Enabled = itemEnabled, Holder = drawState })
                    .Then(new MinSizeElement(null, 36)),
                Children = boxChildren};

            if (hasChildren && !expandedStyle && !inFlyout)
            {
                var flyoutChildren = new List<Element>();
                foreach (var child in item.Children!)
                    flyoutChildren.Add(BuildItem(child, key + "/" + child.EffectiveTag, 0, inFlyout: true));

                var panel = new Column {
                    Modifier = Modifier.Empty
                        .Then(new DropShadowElement(
                            CornerRadius.All(8),
                            ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)))
                        .Then(new ClipElement(radius: CornerRadius.All(8)))
                        .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                        .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                        .Then(new PaddingElement(new Thickness(0, 2, 0, 2))),
                    Children = flyoutChildren};
                var decorated = new Box {
                    Children = new Element[] { panel }}.Padding(ThemeShadow.MediumExtent);

                row = row with
                {
                    Modifier = row.Modifier.Then(new PopupAnchorElement
                    {
                        Content = decorated,
                        IsOpen = string.Equals(flyoutTag, tag, StringComparison.Ordinal),
                        PlacementMode = FlyoutPlacementMode.Left,
                        OffsetX = -4,
                        IsLightDismissEnabled = true,
                        DecorationInsets = ThemeShadow.MediumExtent,
                        OnDismissRequest = () => setFlyoutTag(null),
                    }),
                };
            }

            var result = new List<Element> { row };
            if (hasChildren && expandedStyle && isExpandedGroup)
            {
                foreach (var child in item.Children!)
                    result.AddRange(BuildItemRows(child, key + "/" + child.EffectiveTag, depth + 1, inFlyout));
            }

            return new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Children = result};
        }

        // 一行在集合中的展开形式（行 + 展开时的子行集合）；顶层调用与组内统一此口径。
        List<Element> BuildItemRows(NavigationItem item, string key, int depth, bool inFlyout)
        {
            if (item.IsHeader)
            {
                if (item.Label.Length == 0)
                {
                    return new List<Element>
                    {
                        new Box {
                            Modifier = Modifier.Empty
                                .Then(new BackgroundElement(theme.DividerStrokeColorDefault))
                                .Then(new SizeElement(null, 1)),
                            Children = Array.Empty<Element>()},
                    };
                }

                return new List<Element>
                {
                    new Box {
                        Children = new Element[]
                        {
                            new Text
                            {
                                Value = item.Label,
                                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                            },
                        }}.Padding(new Thickness(16, 8, 16, 6)),
                };
            }

            var built = BuildItem(item, key, depth, inFlyout);
            // BuildItem 已含展开子行（Column 包裹），集合口径直接取之。
            return new List<Element> { built };
        }

        Element ToggleButtonCell()
        {
            var interaction = slot.For("__toggle");
            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        if (enabled && state.Pressed)
                            scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorTertiary);
                        else if (enabled && state.Hovered)
                            scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorSecondary);
                        if (state.KeyboardFocused)
                            scope.Stroke(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.FocusStrokeColorOuter, 1);
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onPaneOpenChanged?.Invoke(!isPaneOpen);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new KeyActivateElement(() =>
                    {
                        if (enabled)
                            onPaneOpenChanged?.Invoke(!isPaneOpen);
                    }) { Enabled = enabled })
                    .Then(new SizeElement(40, 36)),
                Children = new Element[]
                {
                    new Icon(IconImages.NavHamburger16, 16,
                        enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled, enabled),
                }};
        }

        Element? BackButtonCell()
        {
            if (!isBackButtonVisible)
                return null;

            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled && isBackEnabled)
                            onBackRequested?.Invoke();
                    }) { Enabled = enabled && isBackEnabled })
                    // 返回钮宽 = SmallerPaneToggleButtonWidth 40（模板 TemplateSettings 口径），高随头行 40。
                    .Then(new SizeElement(40, 40)),
                Children = new Element[]
                {
                    new Icon(IconImages.NavBack16, 16,
                        enabled && isBackEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        enabled && isBackEnabled),
                }};
        }

        Element BuildPane(bool paneExpandedStyle)
        {
            var paneChildren = new List<Element>();

            // 窗格头行：返回（48 列）+ 切换钮（40×36）+ 标题 + 窗格头内容。
            var headerRow = new List<Element>();
            if (paneExpandedStyle && BackButtonCell() is { } back)
                headerRow.Add(back);
            if (isPaneToggleButtonVisible)
            {
                headerRow.Add(new Box {
                    Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(4, 2, 4, 2))),
                    Children = new Element[] { ToggleButtonCell() }});
            }

            if (paneExpandedStyle && !string.IsNullOrEmpty(paneTitle))
            {
                headerRow.Add(new Box {
                    Children = new Element[]
                    {
                        new Text
                        {
                            Value = paneTitle,
                            Style = LocalTextStyle.Current with
                            {
                                Weight = FontWeight.SemiBold,
                                Color = theme.TextFillColorPrimary,
                            },
                        },
                    }}.Padding(new Thickness(8, 4, 0, 0)));
            }

            if (paneExpandedStyle && paneHeader is not null)
            {
                headerRow.Add(new Spacer());
                headerRow.Add(paneHeader);
            }

            // 模板：头行 MinHeight 40 只在切换钮可见时设定；无任何头内容时整行不存在（不留空白行）。
            if (headerRow.Count > 0)
            {
                paneChildren.Add(new Row {
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = isPaneToggleButtonVisible
                        ? Modifier.Empty.Then(new MinSizeElement(null, 40))
                        : Modifier.Empty,
                    Children = headerRow});
            }

            // 检索行：展开式 ASB（边距 16）/ 紧凑式检索钮（点击开窗格）。
            if (paneExpandedStyle && autoSuggestBox is not null)
            {
                paneChildren.Add(new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Modifier = Modifier.Empty
                        .Then(new MinSizeElement(null, 40))
                        .Then(new PaddingElement(new Thickness(16, 0, 16, 8))),
                    Children = new Element[] { autoSuggestBox }});
            }
            else if (!paneExpandedStyle && autoSuggestBox is not null)
            {
                paneChildren.Add(new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty
                        .Then(new ClickableElement(() =>
                        {
                            if (enabled)
                                onPaneOpenChanged?.Invoke(true);
                        }) { Enabled = enabled })
                        .Then(new SizeElement(48, 40)),
                    Children = new Element[]
                    {
                        new Icon(IconImages.NavSearch16, 16, theme.TextFillColorPrimary, enabled),
                    }});
            }

            if (paneExpandedStyle && paneCustomContent is not null)
                paneChildren.Add(paneCustomContent);

            var menuRows = new List<Element>();
            for (var i = 0; i < menuItems.Count; i++)
                menuRows.AddRange(BuildItemRows(menuItems[i], "/" + menuItems[i].EffectiveTag, 0, inFlyout: false));

            var itemsColumn = new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty.Then(new KeyHandlerElement(OnNavKey)),
                Children = menuRows};
            paneChildren.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = slot.MenuScroll,
                        Children = new Element[] { itemsColumn },
                    },
                }}.Weight(1));

            if (paneFooter is not null)
            {
                paneChildren.Add(new Box {
                    Children = new Element[] { paneFooter }}.Padding(new Thickness(0, 0, 0, 4)));
            }

            var footerRows = new List<Element>();
            if (footerMenuItems is not null)
            {
                for (var i = 0; i < footerMenuItems.Count; i++)
                    footerRows.AddRange(BuildItemRows(footerMenuItems[i], "footer/" + footerMenuItems[i].EffectiveTag, 0, inFlyout: false));
            }

            if (settingsItem is not null)
                footerRows.AddRange(BuildItemRows(settingsItem, "/__settings", 0, inFlyout: false));

            if (footerRows.Count > 0)
            {
                paneChildren.Add(new Column {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Children = footerRows});
            }

            Modifier paneModifier = Modifier.Empty;
            if (paneExpandedStyle || mode == NavDisplayMode.Compact)
            {
                // 窗格底：Default 态 AcrylicInAppFill——主题无 Acrylic 令牌，以实色底等价（展开态模板为透明，见下）；
                // Expanded 内嵌窗格透明（透窗口底），Compact/覆盖为实色底（Acrylic 等价面）。
                if (mode != NavDisplayMode.Expanded || isPaneOpen == false)
                {
                    paneModifier = paneModifier.Then(new BackgroundElement(theme.SolidBackgroundFillColorBase));
                }
            }

            return new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Modifier = paneModifier
                    .Then(new SizeElement(
                        paneExpandedStyle ? openPaneLength : compactPaneLength, null)),
                Children = paneChildren}.Padding(new Thickness(0, 3, 0, 4));
        }

        Element BuildContentCard()
        {
            var cardChildren = new List<Element>();

            // 收起态内容卡头行：Minimal 与 Expanded 收起都需要（WinUI PaneToggleButtonGrid 覆盖层口径）——
            // Expanded 收起若无此行，窗格头的切换钮随窗格一起消失、无路重开（#20）。
            if ((mode == NavDisplayMode.Minimal || mode == NavDisplayMode.Expanded) && !isPaneOpen)
            {
                var minimalHeader = new List<Element>();
                if (BackButtonCell() is { } back)
                    minimalHeader.Add(back);
                if (isPaneToggleButtonVisible)
                {
                    minimalHeader.Add(new Box {
                        Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(4, 2, 4, 2))),
                        Children = new Element[] { ToggleButtonCell() }});
                }

                if (!string.IsNullOrEmpty(paneTitle))
                {
                    minimalHeader.Add(new Box {
                        Children = new Element[]
                        {
                            new Text
                            {
                                Value = paneTitle,
                                Style = LocalTextStyle.Current with
                                {
                                    Weight = FontWeight.SemiBold,
                                    Color = theme.TextFillColorPrimary,
                                },
                            },
                        }}.Padding(new Thickness(8, 4, 0, 0)));
                }

                if (paneHeader is not null)
                {
                    minimalHeader.Add(new Spacer());
                    minimalHeader.Add(paneHeader);
                }

                if (minimalHeader.Count > 0)
                {
                    cardChildren.Add(new Row {
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Modifier = isPaneToggleButtonVisible
                            ? Modifier.Empty.Then(new MinSizeElement(null, 40))
                            : Modifier.Empty,
                        Children = minimalHeader});
                }
            }

            if (header is not null)
            {
                cardChildren.Add(new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Children = new Element[] { header }}.Padding(mode == NavDisplayMode.Minimal
                        ? new Thickness(56, 6, 24, 8)
                        : new Thickness(24, 16, 24, 8)));
            }

            cardChildren.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = content is not null
                    ? new Element[] { content }
                    : Array.Empty<Element>()});

            var radius = mode == NavDisplayMode.Minimal
                ? CornerRadius.Zero
                : new CornerRadius(8, 0, 0, 0);

            return new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new ClipElement(radius: radius))
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(bounds, radius, theme.LayerFillColorDefault);
                        // 内容卡边框：仅上 + 左 1px（ContentGridBorderThickness 1,1,0,0）。
                        if (bounds.Width > 0 && bounds.Height > 0)
                        {
                            scope.Stroke(
                                new Rect(bounds.X, bounds.Y, bounds.Width, 1),
                                CornerRadius.Zero, theme.CardStrokeColorDefault, 1);
                            scope.Stroke(
                                new Rect(bounds.X, bounds.Y, 1, bounds.Height),
                                CornerRadius.Zero, theme.CardStrokeColorDefault, 1);
                        }
                    })),
                Children = cardChildren};
        }

        Element root;
        if (mode == NavDisplayMode.Expanded)
        {
            root = isPaneOpen
                ? new Row {
                    VerticalContentAlignment = VerticalAlignment.Stretch,
                    Children = new Element[] { BuildPane(paneExpandedStyle: true), BuildContentCard() }}
                : BuildContentCard();
        }
        else if (mode == NavDisplayMode.Compact && !isPaneOpen)
        {
            root = new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { BuildPane(paneExpandedStyle: false), BuildContentCard() }};
        }
        else if (mode == NavDisplayMode.Minimal && !isPaneOpen)
        {
            root = BuildContentCard();
        }
        else
        {
            // 覆盖形态（Compact/Minimal 开窗格）：内容 + 轻Dismiss 背板 + 窗格覆盖（阴影）。
            var overlayChildren = new List<Element> { BuildContentCard() };
            overlayChildren.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onPaneOpenChanged?.Invoke(false);
                    }) { Enabled = enabled })});
            var pane = BuildPane(paneExpandedStyle: true);
            pane = pane with
            {
                Modifier = pane.Modifier.Then(new DropShadowElement(
                    CornerRadius.Zero,
                    ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark))),
            };
            // 单子左对齐包裹：根 Box 的 Stretch 排列只拉宽包裹层，窗格本体按期望宽（320）排列，
            // 底色/阴影矩形随窗格本体收口（BoxLayout 按容器对齐排列全部子项的既定语义）。
            overlayChildren.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { pane }});
            root = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = overlayChildren};
        }

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new WidthObserverElement(width => slot.Width.Value = width)),
            Children = new Element[] { root }};
    }

    [Composable]
    public static Element NumberBox_Render(
        RenderContext ctx, float value, Action<float>? onValueChange,
        float min = 0f, float max = 100f, float step = 1f,
        string? header = null,
        NumberBoxSpinButtonPlacementMode spinButtonPlacementMode =
            NumberBoxSpinButtonPlacementMode.Compact,
        bool enabled = true, double width = 160, TextStyle style = default)
    {
        _ = ctx;
        var input = new NumericUpDown
        {
            Value = value,
            OnValueChange = onValueChange ?? (_ => { }),
            Min = min,
            Max = max,
            Step = step,
            Enabled = enabled,
            Width = width,
            Style = style,
            SpinButtonPlacementMode = spinButtonPlacementMode,
        };

        if (string.IsNullOrEmpty(header))
            return input;

        var theme = ThemeAmbient.Current;
        return new Column {
            // 模板头边距 TextBoxTopHeaderMargin = 0,0,0,8。
            Spacing = 8,
            Children = new Element[]
            {
                new Text
                {
                    Value = header,
                    Style = LocalTextStyle.Current with
                    {
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                },
                input,
            }};
    }

    [Composable]
    public static Element PasswordBox_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, bool enabled = true, Action? onDone = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new TextBoxSlot(interaction));
        var scrollState = ctx.UseMemo(() => new ScrollState());

        // 显示切换（模板 RevealButton）：有文本时帧内眼钮切换掩码，清空即复位。
        var revealInteraction = ctx.UseInteraction();
        var (revealed, setRevealed) = ctx.UseState(false);
        ctx.UseEffect(() =>
        {
            if (value.Length == 0 && revealed)
                setRevealed(false);
        }, value.Length == 0);

        // 尾随槽恒在（空值时零宽占位）：输入行结构不随首字输入增删，输入节点身份/焦点/光标不丢
        // （显钮出现换掉整行曾导致首字后失焦）。
        Element trailing = value.Length > 0
            ? BuildRevealButton(revealInteraction, enabled, revealed, () => setRevealed(!revealed))
            : new Box();

        return BuildTextControlShell(
            slot, scrollState, value, onValueChange, placeholder, default,
            enabled, singleLine: true, masked: !revealed, onDone,
            squareBottomCorners: false, trailing,
            BuildEditMenuItems(slot, passwordOnly: true, enabled));
    }

    /// <summary>显示/隐藏切换钮（帧内）：32 宽、无边框（模板 Margin 0,4,4,4 的眼钮改由行拉伸给出高度，字形 U+F78D 16px）。</summary>
    static Element BuildRevealButton(
        InteractionState revealInteraction, bool enabled, bool revealed, Action toggle)
    {
        var revealSemantics = new SemanticsConfiguration();
        revealSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        return new Box {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .CustomDraw(revealInteraction.Source, scope =>
                {
                    var b = scope.SpaceBounds;
                    var st = revealInteraction.Source.CaptureState(ThemeAmbient.Current, enabled);
                    if (enabled && (st.Hovered || st.Pressed))
                    {
                        scope.Fill(
                            new Rect(b.X + 2, b.Y + 4, Math.Max(0, b.Width - 6), Math.Max(0, b.Height - 8)),
                            CornerRadius.All(UiTheme.ControlCornerRadius),
                            st.Pressed ? ThemeAmbient.Current.SubtleFillColorTertiary : ThemeAmbient.Current.SubtleFillColorSecondary);
                    }

                    scope.FillGlyph(
                        IconGlyphs.Eye16,
                        new Point(b.X + b.Width / 2, b.Y + b.Height / 2),
                        !enabled ? ThemeAmbient.Current.TextFillColorDisabled
                            : revealed ? ThemeAmbient.Current.AccentFillColorDefault
                            : ThemeAmbient.Current.TextFillColorSecondary,
                        1);
                })
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        toggle();
                }) { Enabled = enabled, InteractionSource = revealInteraction.Source })
                .Then(new SemanticsElement(revealSemantics))
                .Then(new SizeElement(32, null))};
    }

    [Composable]
    public static Element DatePicker_Render(
        RenderContext ctx, DateOnly? selectedDate, bool expanded,
        Action onToggleExpand, Action<DateOnly> onDateSelected,
        Action? onDismissRequest = null, Action? onClosed = null,
        DateOnly? today = null, string placeholder = "", double width = 0,
        bool enabled = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SelectionHeaderSlot(interaction));
        slot.Enabled = enabled;
        slot.Expanded = expanded;
        if (expanded && !slot.WasExpanded)
        {
            slot.OpenTick++;
            // 展开动画与 ComboBox 共用 SplitClipState（同一动画组件）：枢轴=高亮带中心（装饰层坐标）。
            slot.SplitState = new SplitClipState(ctx.FrameClock,
                DateTimeFlyoutPanelNode.BandCenterFromPanelTop + ThemeShadow.MediumExtent.Top);
            slot.ShadowFade = new ShadowFadeState(ctx.FrameClock);
        }
        slot.WasExpanded = expanded;
        slot.OnToggle = onToggleExpand;

        var headerText = selectedDate is { } date
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : placeholder;

        // 分段头（DatePicker 模板 FlyoutButton）：Day 78* / Month 132* / Year 78* + 1px 分隔，
        // 无日期时三段显示 Day/Month/Year 占位词（HasNoDate 前景转次级色）。
        var theme = ThemeAmbient.Current;
        var (dayText, monthText, yearText, segColor) = selectedDate is { } sel
            ? (sel.Day.ToString(CultureInfo.InvariantCulture),
               sel.ToString("MMMM", CultureInfo.InvariantCulture),
               sel.Year.ToString(CultureInfo.InvariantCulture),
               enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled)
            : ("Day", "Month", "Year",
               enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
        var headerContent = new Row {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Children = new Element[]
            {
                PickerSegment(dayText, 78, false, segColor, style),
                PickerSegmentSpacer(theme),
                PickerSegment(monthText, 132, true, segColor, style),
                PickerSegmentSpacer(theme),
                PickerSegment(yearText, 78, false, segColor, style),
            }};
        // 头宽（模板 FlyoutButton）：MinWidth 296（DatePickerThemeMinWidth）、MaxWidth 456（DatePickerThemeMaxWidth）。
        var header = SelectionHeader(slot, headerText, expanded, enabled, width, 296, style, FocusSelectedCell, headerContent, maxWidth: 456);
        // 飞层（DatePickerFlyoutPresenter，Width 296）：Day/Month/Year 三轮 + Accept/Dismiss——
        // 滚动只改待选值，Accept 才经 onDateSelected 提交并关闭（WinUI 语义，非点选即定）。
        // 打开动画为 ComboBox 式展开（面板内进度驱动，见 DateTimeFlyoutPanel）：放置重叠使高亮带与头对齐，
        // 故不再叠加呈现器整板滑动（entranceSlide 关）。
        var items = new Element[]
        {
            new DateTimePickerFlyoutPanel
            {
                IsDate = true,
                DateValue = selectedDate,
                Today = today,
                OnDateAccepted = date =>
                {
                    onDateSelected(date);
                    onToggleExpand();
                },
                OnTimeAccepted = _ => { },
                OnDismissed = () => onToggleExpand(),
                Enabled = enabled,
                Style = style,
                OpenTick = slot.OpenTick,
                PanelWidth = slot.LastWidth,
            },
        };
        var scrollState = ctx.UseMemo(() => new ScrollState());
        return AttachSelectionPopup(header, scrollState, expanded, items, onDismissRequest, onClosed,
            maxPopupHeight: 398, panelPadding: new Thickness(0, 0, 0, 0), panelCornerRadius: 4,
            entranceSlide: false, scrollable: false, popupOffsetY: PickerFlyoutOverlapOffsetY,
            openSplitClip: slot.SplitState, openShadowFade: slot.ShadowFade);
    }

    [Composable]
    public static Element TimePicker_Render(
        RenderContext ctx, TimeOnly value, bool expanded,
        Action onToggleExpand, Action<TimeOnly> onValueChange,
        Action? onDismissRequest = null, Action? onClosed = null,
        int minuteStep = 1, double width = 0,
        bool enabled = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SelectionHeaderSlot(interaction));
        slot.Enabled = enabled;
        slot.Expanded = expanded;
        if (expanded && !slot.WasExpanded)
        {
            slot.OpenTick++;
            // 展开动画与 ComboBox 共用 SplitClipState（同一动画组件）：枢轴=高亮带中心（装饰层坐标）。
            slot.SplitState = new SplitClipState(ctx.FrameClock,
                DateTimeFlyoutPanelNode.BandCenterFromPanelTop + ThemeShadow.MediumExtent.Top);
            slot.ShadowFade = new ShadowFadeState(ctx.FrameClock);
        }
        slot.WasExpanded = expanded;
        slot.OnToggle = onToggleExpand;

        var headerText = value.ToString("HH:mm", CultureInfo.InvariantCulture);

        // 分段头（TimePicker 模板）：Hour/Minute/Period 三等分 + 1px 分隔，12 小时制显示
        // （模板 ThirdTextBlockColumn 恒在，ClockIdentifier 默认 TwelveHour）。
        var theme = ThemeAmbient.Current;
        var segColor = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled;
        var hour12 = value.Hour % 12 == 0 ? 12 : value.Hour % 12;
        var headerContent = new Row {
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Children = new Element[]
            {
                PickerSegment(hour12.ToString(CultureInfo.InvariantCulture), 1, false, segColor, style),
                PickerSegmentSpacer(theme),
                PickerSegment(value.Minute.ToString("00", CultureInfo.InvariantCulture), 1, false, segColor, style),
                PickerSegmentSpacer(theme),
                PickerSegment(value.Hour < 12 ? "AM" : "PM", 1, false, segColor, style),
            }};
        // 头宽（模板 FlyoutButton）：MinWidth 242（TimePickerThemeMinWidth）、MaxWidth 456（TimePickerThemeMaxWidth）。
        var header = SelectionHeader(slot, headerText, expanded, enabled, width, 242, style, FocusFirstColumn, headerContent, maxWidth: 456);
        // 飞层（TimePickerFlyoutPresenter，Width 242）：时/分/AM-PM 三轮 + Accept/Dismiss——
        // 连续滚动不关闭，Accept 才经 onValueChange 提交（修复点一下箭头即消失）。
        // 展开动画与放置重叠同 DatePicker（见 PickerFlyoutOverlapOffsetY）。
        var items = new Element[]
        {
            new DateTimePickerFlyoutPanel
            {
                IsDate = false,
                TimeValue = value,
                MinuteStep = minuteStep,
                OnDateAccepted = _ => { },
                OnTimeAccepted = picked =>
                {
                    onValueChange(picked);
                    onToggleExpand();
                },
                OnDismissed = () => onToggleExpand(),
                Enabled = enabled,
                Style = style,
                OpenTick = slot.OpenTick,
                PanelWidth = slot.LastWidth,
            },
        };
        var scrollState = ctx.UseMemo(() => new ScrollState());
        return AttachSelectionPopup(header, scrollState, expanded, items, onDismissRequest, onClosed,
            maxPopupHeight: 398, panelPadding: new Thickness(0, 0, 0, 0), panelCornerRadius: 4,
            entranceSlide: false, scrollable: false, popupOffsetY: PickerFlyoutOverlapOffsetY,
            openSplitClip: slot.SplitState, openShadowFade: slot.ShadowFade);
    }

    /// <summary>日历日期选择器（函数组件，对应 WinUI <c>CalendarDatePicker</c>）：选择头 + 月历浮层面板；
    /// 选中默认收起（WinUI 语义，closeOnSelect 可关）。与 DatePicker 的差别只在头占位与选中收起。</summary>
    [Composable]
    public static Element CalendarDatePicker_Render(
        RenderContext ctx, DateOnly? date, bool expanded,
        Action onToggleExpand, Action<DateOnly> onDateSelected,
        Action? onDismissRequest = null, Action? onClosed = null,
        DateOnly? today = null, string placeholder = "", double width = 0,
        bool enabled = true, bool closeOnSelect = true, TextStyle style = default)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new SelectionHeaderSlot(interaction));
        slot.Enabled = enabled;
        slot.Expanded = expanded;
        slot.OnToggle = onToggleExpand;

        var headerText = date is { } selected
            ? selected.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : placeholder;

        // CalendarDatePicker 头（模板）：文本左（内边距 12,0,0,2）+ 右 32 列日历字形 E787（12px）。
        // 本体默认：模板无 MinWidth/Width 定值、HorizontalAlignment=Left → 内容宽（日期文本+32 列）；
        // 仅显式 width>0 时定宽并以 Spacer 把字形推到右缘。
        var theme = ThemeAmbient.Current;
        var headerChildren = new System.Collections.Generic.List<Element>
        {
            new Box {
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(12, 0, 0, 2))),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = headerText,
                        Style = style with { Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled },
                    },
                }},
        };
        if (width > 0)
            headerChildren.Add(new Spacer());
        headerChildren.Add(new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.Then(new SizeElement(32, null)),
            Children = new Element[]
            {
                new Icon(IconImages.Calendar12, 12,
                    enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled, enabled),
            }});
        var headerContent = new Row {
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = headerChildren};
        var header = SelectionHeader(slot, headerText, expanded, enabled, width, null, style, FocusSelectedCell, headerContent, stretch: false);
        var items = new Element[]
        {
            new CalendarGrid
            {
                SelectedDate = date,
                Today = today,
                OnDateSelected = picked =>
                {
                    onDateSelected(picked);
                    if (closeOnSelect && expanded)
                        onToggleExpand();
                },
                Enabled = enabled,
                Style = style,
            },
        };
        var scrollState = ctx.UseMemo(() => new ScrollState());
        return AttachSelectionPopup(header, scrollState, expanded, items, onDismissRequest, onClosed,
            panelPadding: new Thickness(0, 0, 0, 0), entranceSlide: true, scrollable: false);
    }

    /// <summary>富文本面槽位：选区快照（驱动右键菜单复制可用态）+ 宿主节点引用（菜单动作反查）。</summary>
    private sealed class RichTextSlot
    {
        public SnapshotState<RichSelection> Selection { get; } = new(new RichSelection(TextRange.Zero, string.Empty));

        public RichTextNode? Host { get; set; }
    }

    /// <summary>
    /// 富文本（对应 Avalonia TextBlock + SelectableTextBlock）：行内模型（Run/Span/LineBreak/InlineUIContainer）
    /// 经 Avalonia TextLayout 引擎排版（断行/行高/基线与 Avalonia 一致）。默认换行（Wrap，用户未指定时）；
    /// selectable 时支持拖选/双击选词/三击选行（右键菜单复制/全选 + Ctrl+C/Ctrl+A）。
    /// </summary>
    [Composable]
    public static Element RichText_Render(
        RenderContext ctx, IReadOnlyList<RichInline> inlines, TextStyle style = default, bool selectable = true,
        RichTextSelectionGroup? selectionGroup = null)
    {
        var slot = ctx.UseMemo(() => new RichTextSlot());
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);
        // 默认换行：default(TextStyle) 的 Wrapping 零值即 NoWrap，与显式 NoWrap 无法区分，
        // 故整样式为 default 时按“用户未指定”处理给 Wrap；显式 Unspecified 同样给 Wrap。
        if (style.Wrapping == TextWrapping.Unspecified || style.Equals(default(TextStyle)))
            effectiveStyle = effectiveStyle with { Wrapping = TextWrapping.Wrap };

        // 复制用纯文本与节点扁平文本同索引（行内容器占位 '\uFFFC'，复制时剔除）。
        var plainText = FlattenRichPlainText(inlines);
        var selection = slot.Selection.Value;

        var surface = new RichTextSurface {
            Inlines = inlines,
            Style = effectiveStyle,
            Selectable = selectable,
            OnSelectionChanged = range =>
            {
                var text = range.Collapsed
                    ? string.Empty
                    : SafeSubstring(plainText, range).Replace("\uFFFC", string.Empty);
                slot.Selection.Value = new RichSelection(range.Normalized, text);
            },
            NodeCreated = node =>
            {
                slot.Host = node as RichTextNode;
                if (selectionGroup is not null && node is RichTextNode rich)
                    selectionGroup.Register(rich);
            },
        };
        if (!selectable)
            return surface;

        var hasSelection = selection.Range.Length > 0;
        Element Item(string text, string shortcut, Action action, bool itemEnabled = true) =>
            new DropdownMenuItem(action, itemEnabled,
                Children: new Element[] { new Text { Value = text } }, ShortcutText: shortcut);

        return surface.ContextMenu(new Element[]
        {
            Item("复制", "Ctrl+C", () =>
            {
                var current = slot.Selection.Value;
                if (current.Text.Length > 0)
                    ctx.TrySetClipboardText(current.Text);
            }, hasSelection),
            Item("全选", "Ctrl+A", () => slot.Host?.SelectAll()),
        }, true);
    }

    static string SafeSubstring(string text, TextRange range)
    {
        var start = Math.Clamp(range.Min, 0, text.Length);
        var end = Math.Clamp(range.Max, start, text.Length);
        return text[start..end];
    }

    /// <summary>行内模型 → 纯文本（索引与节点扁平文本一致：行内容器以 '\uFFFC' 占位）。</summary>
    internal static string FlattenRichPlainText(IReadOnlyList<RichInline> inlines)
    {
        var sb = new System.Text.StringBuilder();
        AppendRichPlainText(sb, inlines);
        return sb.ToString();
    }

    static void AppendRichPlainText(System.Text.StringBuilder sb, IReadOnlyList<RichInline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    sb.Append(run.Text);
                    break;
                case Span span:
                    AppendRichPlainText(sb, span.Children);
                    break;
                case Hyperlink link:
                    AppendRichPlainText(sb, link.Children);
                    break;
                case LineBreak:
                    sb.Append('\n');
                    break;
                case InlineUIContainer:
                    sb.Append('\uFFFC');
                    break;
            }
        }
    }

    /// <summary>
    /// Markdown 文本（对应 CommunityToolkit Labs <c>MarkdownTextBlock</c> 的渲染模型，但解析器为内置子集实现）：
    /// 块（标题/段落/列表/引用/代码块/分隔线）映射为 RichText 与容器元素，行内（强调/加粗/删除线/行内代码 chip/
    /// 链接）映射为 RichInline 树。主题口径取 Toolkit MarkdownThemes 默认值（标题 SemiBold 与字号阶梯、
    /// Bold=SemiBold、段落边距 (0,8,0,8)、代码块内边距 8/圆角 4、引用左条 4px、分隔线边距 (0,12,0,12)）。
    /// 链接为 Hyperlink 内联（强调色+下划线默认样式）：点击经 onLinkClicked 回调（Handled 不导航），
    /// 未处理时经宿主 URL 打开面导航（宿主默认实现用系统浏览器打开）。
    /// </summary>
    /// <param name="onLinkClicked">链接点击回调（返回 true 视为已处理、不再默认导航；为 null 时点链接经宿主 URL 打开面导航）。</param>
    [Composable]
    public static Element MarkdownText_Render(
        RenderContext ctx, string text, TextStyle style = default, Func<string, bool>? onLinkClicked = null)
    {
        var theme = ThemeAmbient.Current;
        var blocks = ctx.UseMemo(() => MarkdownParser.Parse(text), text);
        // 选区组：整篇 Markdown 至多一处选区——任意块按下时清除其他块选区（同单个 RichTextBlock 语义）。
        var selectionGroup = ctx.UseMemo(() => new RichTextSelectionGroup());
        var children = new System.Collections.Generic.List<Element>(blocks.Count);
        foreach (var block in blocks)
            children.Add(RenderMdBlock(block, style, theme, level: 0, onLinkClicked, selectionGroup));
        return new Column { Children = children };
    }

    private static Element RenderMdBlock(MdBlock block, TextStyle baseStyle, UiTheme theme, int level, Func<string, bool>? onLinkClicked, RichTextSelectionGroup selectionGroup)
    {
        switch (block)
        {
            case MdParagraph paragraph:
                return BoxOf(new RichText(ConvertMdInlines(paragraph.Inlines, theme, onLinkClicked), baseStyle, SelectionGroup: selectionGroup), new Thickness(0, 8, 0, 8));
            case MdHeading heading:
            {
                var (size, topMargin) = heading.Level switch
                {
                    1 => (22.0, 16.0),
                    2 => (20.0, 16.0),
                    3 => (18.0, 16.0),
                    4 => (16.0, 16.0),
                    5 => (14.0, 8.0),
                    _ => (12.0, 8.0),
                };
                var headingStyle = baseStyle with { FontSize = size, Weight = FontWeight.SemiBold };
                return BoxOf(new RichText(ConvertMdInlines(heading.Inlines, theme, onLinkClicked), headingStyle, SelectionGroup: selectionGroup), new Thickness(0, topMargin, 0, 0));
            }
            case MdListBlock list:
            {
                var itemElements = new System.Collections.Generic.List<Element>(list.Items.Count);
                for (var i = 0; i < list.Items.Count; i++)
                {
                    var item = list.Items[i];
                    var marker = list.Ordered ? (list.Start + i).ToString(System.Globalization.CultureInfo.InvariantCulture) + "." : "•";
                    // 任务列表项：标记槽改为 16px 复选框（勾选时强调底 + 白勾，未勾空框），不显示项目符号。
                    Element markerElement;
                    if (item.Checked.HasValue)
                    {
                        var checkModifier = Modifier.Empty
                            .Then(new SizeElement(16, 16))
                            .Then(new BorderElement(theme.CardStrokeColorDefault, 1, CornerRadius.All(2)));
                        if (item.Checked.Value)
                            checkModifier = checkModifier.Then(new BackgroundElement(theme.AccentFillColorDefault));
                        markerElement = new Box {
                            HorizontalContentAlignment = HorizontalAlignment.Center,
                            VerticalContentAlignment = VerticalAlignment.Center,
                            Modifier = checkModifier,
                            Children = item.Checked.Value
                                ? new Element[] { new Text { Value = "✓", Style = baseStyle with { FontSize = 12, Color = theme.TextOnAccentFillColorPrimary } } }
                                : Array.Empty<Element>()};
                    }
                    else
                    {
                        markerElement = new Text { Value = marker, Style = baseStyle };
                    }
                    var contentChildren = new System.Collections.Generic.List<Element>(1 + item.Children.Count);
                    contentChildren.Add(new RichText(ConvertMdInlines(item.Inlines, theme, onLinkClicked), baseStyle, SelectionGroup: selectionGroup).Weight(1));
                    foreach (var child in item.Children)
                        contentChildren.Add(RenderMdBlock(child, baseStyle, theme, level + 1, onLinkClicked, selectionGroup));
                    // 嵌套缩进：内容列已在标记槽（24）之后，嵌套项标记应对齐父文本起点（再逐级 +24），
                    // 不再每级 +32 叠加槽宽（此前嵌套标记离父标记 56px，过大）。
                    itemElements.Add(new Box {
                        Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(level <= 1 ? 0 : (level - 1) * 24, 0, 0, 0))),
                        Children = new Element[]
                        {
                            new Row {
                                Children = new Element[]
                                {
                                    new Box {
                                        // 标记槽：一级 24（标记+间距），嵌套级 16（嵌套文字离父文字 16，不再叠满槽宽）
                                        Modifier = Modifier.Empty.Then(new SizeElement(level == 0 ? 24 : 16, null)),
                                        Children = new Element[] { markerElement }},
                                    new Column { Children = contentChildren }.Weight(1),
                                }},
                        }});
                }

                return BoxOf(new Column { Children = itemElements }, new Thickness(0, 4, 0, 4));
            }
            case MdQuote quote:
            {
                var inner = new System.Collections.Generic.List<Element>(quote.Blocks.Count);
                foreach (var child in quote.Blocks)
                    inner.Add(RenderMdBlock(child, baseStyle, theme, level, onLinkClicked, selectionGroup));
                return BoxOf(
                    new Row {
                        Children = new Element[]
                        {
                            new Box { Modifier = Modifier.Empty
                                .Then(new BackgroundElement(theme.CardStrokeColorDefault))
                                .Then(new SizeElement(4, null)) }.Align(vertical: VerticalAlignment.Stretch),
                            new Box {
                                Modifier = Modifier.Empty.Then(new PaddingElement(Thickness.All(4))),
                                Children = new Element[] { new Column { Children = inner } }},
                        }},
                    new Thickness(0, 4, 0, 4));
            }
            case MdCodeBlock code:
            {
                var codeInlines = new System.Collections.Generic.List<RichInline>();
                var codeLines = code.Text.Split('\n');
                for (var i = 0; i < codeLines.Length; i++)
                {
                    if (i > 0)
                        codeInlines.Add(new LineBreak());
                    codeInlines.Add(new Run(codeLines[i]));
                }

                var monoStyle = baseStyle with { FontFamily = "Consolas" };
                return BoxOf(
                    new Box {
                        Modifier = Modifier.Empty
                            .Then(new ClipElement(radius: CornerRadius.All(4)))
                            .Then(new BackgroundElement(theme.CardBackgroundFillColorSecondary, CornerRadius.All(4)))
                            .Then(new BorderElement(theme.CardStrokeColorDefault, 1, CornerRadius.All(4)))
                            .Then(new PaddingElement(Thickness.All(8))),
                        Children = new Element[] { new RichText(codeInlines, monoStyle, SelectionGroup: selectionGroup) }},
                    new Thickness(0, 8, 0, 8));
            }
            case MdTable table:
            {
                // 列宽按内容自然宽（Toolkit Labs MyTableUIElement 同思路）：各列取表头/各行
                // 单元格自然宽最大值 + 内边距 16；表格按内容总宽收缩（不撑满父宽），
                // 超宽时由父容器裁剪（水填封顶为后续增强）。
                var columnWidths = new double[table.Headers.Count];
                var measureShaper = new AvaloniaTextShaper();
                double CellNaturalWidth(IReadOnlyList<MdInline> cell, bool header)
                {
                    var style = baseStyle.ResolveFallbacks();
                    if (header)
                        style = style with { Weight = FontWeight.SemiBold };
                    var plain = FlattenRichPlainText(ConvertMdInlines(cell, theme, onLinkClicked))
                        .Replace("\uFFFC", "    ");
                    return measureShaper.Create(plain, style, double.PositiveInfinity).Size.Width;
                }
                for (var c = 0; c < table.Headers.Count; c++)
                {
                    var w = CellNaturalWidth(table.Headers[c], header: true);
                    foreach (var row in table.Rows)
                    {
                        if (c < row.Count)
                            w = Math.Max(w, CellNaturalWidth(row[c], header: false));
                    }
                    columnWidths[c] = w + 16;
                }

                var rowElements = new System.Collections.Generic.List<Element>(table.Rows.Count + 1);
                rowElements.Add(RenderMdTableRow(table.Headers, table.Alignments, columnWidths, baseStyle, theme, onLinkClicked, selectionGroup, isHeader: true));
                foreach (var row in table.Rows)
                    rowElements.Add(RenderMdTableRow(row, table.Alignments, columnWidths, baseStyle, theme, onLinkClicked, selectionGroup, isHeader: false));

                return new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(0, 8, 0, 8))),
                    Children = new Element[]
                    {
                        new Box {
                            Modifier = Modifier.Empty
                                .Then(new ClipElement(radius: CornerRadius.All(4)))
                                .Then(new PaddingElement(new Thickness(0, 1, 0, 1))),
                            Children = new Element[] { new Column { HorizontalContentAlignment = HorizontalAlignment.Left, Children = rowElements } }},
                    }};
            }
            case MdThematicBreak:
                return BoxOf(new Divider(Color: theme.DividerStrokeColorDefault), new Thickness(0, 12, 0, 12));
            default:
                throw new InvalidOperationException($"未知 Markdown 块类型：{block.GetType().Name}");
        }
    }

    /// <summary>表格行：列宽由调用方按内容自然宽+16 定宽（SizeElement），单元格内边距 (8,4)；
    /// 表头 SemiBold + 次级卡底，对齐取分隔行。</summary>
    private static Element RenderMdTableRow(
        IReadOnlyList<IReadOnlyList<MdInline>> cells, IReadOnlyList<MdAlign> aligns, double[] columnWidths,
        TextStyle baseStyle, UiTheme theme, Func<string, bool>? onLinkClicked, RichTextSelectionGroup selectionGroup, bool isHeader)
    {
        var cellElements = new System.Collections.Generic.List<Element>(cells.Count);
        for (var idx = 0; idx < cells.Count; idx++)
        {
            var alignment = idx < aligns.Count
                ? aligns[idx] switch
                {
                    MdAlign.Center => TextAlignment.Center,
                    MdAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left,
                }
                : TextAlignment.Left;
            var cellStyle = baseStyle with { Alignment = alignment };
            if (isHeader)
                cellStyle = cellStyle with { Weight = FontWeight.SemiBold };
            var cellModifier = Modifier.Empty
                .Then(new SizeElement(idx < columnWidths.Length ? columnWidths[idx] : null, null))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1, CornerRadius.Zero))
                .Then(new PaddingElement(new Thickness(8, 4, 8, 4)));
            if (isHeader)
                cellModifier = cellModifier.Then(new BackgroundElement(theme.CardBackgroundFillColorSecondary));
            cellElements.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Modifier = cellModifier,
                Children = new Element[] { new RichText(ConvertMdInlines(cells[idx], theme, onLinkClicked), cellStyle, SelectionGroup: selectionGroup) },
            });
        }

        return new Row { Children = cellElements };
    }

    private static Element BoxOf(Element content, Thickness margin)
    {
        if (margin.Left == 0 && margin.Top == 0 && margin.Right == 0 && margin.Bottom == 0)
            return content;
        return new Box {
            Modifier = Modifier.Empty.Then(new PaddingElement(margin)),
            Children = new Element[] { content }};
    }

    /// <summary>Markdown 行内中间模型 → RichInline 树（主题着色在此注入：链接强调色、行内代码 chip）。</summary>
    private static IReadOnlyList<RichInline> ConvertMdInlines(IReadOnlyList<MdInline> inlines, UiTheme theme, Func<string, bool>? onLinkClicked)
    {
        var result = new System.Collections.Generic.List<RichInline>(inlines.Count);
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MdText text:
                    result.Add(new Run(text.Text));
                    break;
                case MdEmphasis emphasis:
                    result.Add(new Span(new SpanStyle(Style: FontStyle.Italic), ConvertMdInlines(emphasis.Children, theme, onLinkClicked)));
                    break;
                case MdStrong strong:
                    result.Add(new Span(new SpanStyle(Weight: FontWeight.SemiBold), ConvertMdInlines(strong.Children, theme, onLinkClicked)));
                    break;
                case MdStrikethrough strike:
                    result.Add(new Span(new SpanStyle(Decoration: TextDecoration.LineThrough), ConvertMdInlines(strike.Children, theme, onLinkClicked)));
                    break;
                case MdHighlight highlight:
                    result.Add(new Span(new SpanStyle(Background: theme.AccentFillColorDefault.WithAlpha(0x4D)), ConvertMdInlines(highlight.Children, theme, onLinkClicked)));
                    break;
                case MdSuperscript sup:
                    result.Add(new Span(new SpanStyle(BaselineShift: 4), ConvertMdInlines(sup.Children, theme, onLinkClicked)));
                    break;
                case MdSubscript sub:
                    result.Add(new Span(new SpanStyle(BaselineShift: -2), ConvertMdInlines(sub.Children, theme, onLinkClicked)));
                    break;
                case MdCode code:
                {
                    // Toolkit 行内代码为带边框 chip（InlineUIContainer + Border），非样式 Run。
                    var chip = new Box {
                        Modifier = Modifier.Empty
                            .Then(new ClipElement(radius: CornerRadius.All(2)))
                            .Then(new BackgroundElement(theme.CardBackgroundFillColorSecondary, CornerRadius.All(2)))
                            .Then(new BorderElement(theme.CardStrokeColorDefault, 1, CornerRadius.All(2))),
                        Children = new Element[]
                        {
                            new Text {
                                Value = code.Text,
                                Style = new TextStyle(FontFamily: "Consolas", FontSize: 10, Color: theme.TextFillColorPrimary),
                            }}};
                    result.Add(new InlineUIContainer(chip, PlaceholderVerticalAlign.TextBottom));
                    break;
                }
                case MdLink link:
                    // 超链接内联（WinUI Hyperlink 口径）：点击经回调/导航面，Handled 时不默认导航。
                    result.Add(new Hyperlink(
                        ConvertMdInlines(link.Children, theme, onLinkClicked),
                        NavigateUri: link.Url,
                        OnClick: onLinkClicked is null ? null : () => onLinkClicked(link.Url)));
                    break;
                case MdLineBreak:
                    result.Add(new LineBreak());
                    break;
            }
        }

        return result;
    }

    /// <summary>Date/Time 选择头分段（模板 FlyoutButtonContentGrid）：分段内边距 HostPadding(0,3,0,6)、
    /// 月段 MonthPadding(9,3,0,6)+左外边距 1；权重按模板星比（Date：78/132/78，Time 三等分）。</summary>
    static Element PickerSegment(string text, float weight, bool leftAligned, Color color, TextStyle style) =>
        new Box {
            HorizontalContentAlignment = leftAligned ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(leftAligned ? 10 : 0, 3, 0, 6))),
            Children = new Element[] { new Text { Value = text, Style = style with { Color = color } } },
        }.Weight(weight);

    /// <summary>分段间 1px 竖分隔线（SpacerFill = ControlStrokeColorDefault，拉满行高）。</summary>
    static Element PickerSegmentSpacer(UiTheme theme) => new Box {
        VerticalContentAlignment = VerticalAlignment.Stretch,
        Modifier = Modifier.Empty
            .Then(new BackgroundElement(theme.ControlStrokeColorDefault))
            .Then(new SizeElement(1, null)) };

    /// <summary>选择头合成：内容行由各选择器按模板自建（Date/Time 分段行、CalendarDatePicker 文本+日历字形），
    /// 本函数只叠点击/聚焦/键盘/语义件 + 开焦桥接（排在浮层修饰器之前）。
    /// 头样式按 WinUI FlyoutButton 口径（ControlFill 底色族 + Elevation 边框 + FocusVisualMargin −3 全环，
    /// 见 SelectionHeaderSlot.DrawHeader）；外层不再加内边距（各分段自带模板内边距）。</summary>
    /// <summary>Date/Time 飞层重叠偏移（ComboBox 式展开）：飞层定位使高亮带中心与选择头中心对齐。
    /// 带中心距面板顶 = BorderInset(1) + 视口高 240/2 = 121（DateTimeFlyoutPanelNode 常量）；
    /// 头高 32：OffsetY = 头半高 16 − 带中心 121 − 头高 32 = −137（Top 放置以锚底为基准）。</summary>
    const double PickerFlyoutOverlapOffsetY = -137;

    static Element SelectionHeader(
        SelectionHeaderSlot slot, string text, bool expanded, bool enabled, double width, double? minWidth, TextStyle style,
        Func<Node, bool> focusOnOpen, Element headerContent, double? maxWidth = null, bool stretch = false)
    {
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.Text, text);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (!expanded)
                slot.OnToggle?.Invoke();
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (expanded)
                slot.OnToggle?.Invoke();
        }));

        // 宽度口径（对齐 WinUI FlyoutButton：MinWidth/MaxWidth 钳制 + 控件默认 HorizontalAlignment=Left，
        // 故头默认按内容/MinWidth 左对齐定宽、不随父宽拉伸；width>0 时作期望宽（Size 定宽），
        // width<=0 时不加 Size——纯 Min/Max 钳制（Date/Time 默认宽即模板 MinWidth 296/242、上限 456；
        // CalendarDatePicker 无模板 MinWidth、默认内容宽）。stretch:true 仅显式拉伸场景使用。
        // MaxSize 钳量测、Node.ArrangeAt 钳排列（拉伸槽位也不越过上限）。
        Modifier headerModifier = new ClickableElement(slot.OnToggle!) { Enabled = enabled, InteractionSource = slot.Interaction.Source }
            .Then(new FocusableElement(interactionSource: slot.Interaction.Source, existingNode: slot.Interaction.Focusable))
            .Then(new KeyHandlerElement(slot.OnKey))
            .Then(new SemanticsElement(semantics))
            .Then(new PopupFocusBridgeElement(focusOnOpen))
            .Then(new MinSizeElement(minWidth, 32));
        if (maxWidth is { } mw)
            headerModifier = headerModifier.Then(new MaxSizeElement(mw, null));
        // 左对齐默认宽 = MinWidth 定宽量测（加权内容行在宽松约束下会按可用宽量满，
        // 仅靠排列左对齐救不回期望宽）；显式 width 优先，其次 MinWidth。
        var exactWidth = width > 0 ? width : (!stretch && minWidth is { } mwExact ? mwExact : 0);
        if (exactWidth > 0)
            headerModifier = headerModifier.Then(new SizeElement(exactWidth, null));
        headerModifier = headerModifier.Then(new CustomDrawElement(slot, slot.DrawHeader));

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = headerModifier,
            Children = new Element[] { headerContent }}.Align(stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left);
    }

    /// <summary>浮层组装：锚点 + 模态浮层面板（竖排、阴影/圆角裁剪、装饰边距归内容），
    /// 面板本体实色底（独立弹窗窗背后是桌面，半透明会透出底色发灰）。</summary>
    static Element AttachSelectionPopup(
        Element anchor, ScrollState scrollState, bool expanded, IReadOnlyList<Element> items,
        Action? onDismissRequest, Action? onClosed,
        double maxPopupHeight = double.PositiveInfinity, double minPopupWidth = 0,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool matchAnchorWidth = false,
        bool anchorWidthExact = false, bool squareTopCorners = false,
        Thickness? panelPadding = null, double panelCornerRadius = 8, bool entranceSlide = false,
        bool scrollable = true, double popupOffsetY = 0,
        SplitClipState? openSplitClip = null, ShadowFadeState? openShadowFade = null)
    {
        var theme = ThemeAmbient.Current;

        // 与锚点拼成整块（AutoSuggestBox 展开）：面板顶角直角，与输入框底角直角以同一接缝相接。
        var panelCorner = squareTopCorners
            ? new CornerRadius(0, 0, panelCornerRadius, panelCornerRadius)
            : CornerRadius.All(panelCornerRadius);
        Modifier panelModifier = Modifier.Empty;
        // 展开动画裁剪不挂面板本体：挂在外层装饰 Box 上（见下方 decoratedModifier），
        // 与 ComboBox 的 SplitClip 同落点——阴影若在被裁剪的面板本体链上，
        // 其子视觉会落进本体大小的裁剪容器、外溢阴影被裁没。
        // 阴影延迟淡入同 ComboBox：ShadowFadeState 挂链首（DropShadow 之前）按进度缩放阴影 alpha。
        if (openShadowFade is not null)
            panelModifier = panelModifier.Then(new CustomDrawElement(openShadowFade, openShadowFade.SyncAlpha));
        panelModifier = panelModifier.Then(new DropShadowElement(
            panelCorner, ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)));
        panelModifier = panelModifier
            .Then(new ClipElement(radius: panelCorner))
            .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary, panelCorner))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1, panelCorner));
        if (minPopupWidth > 0)
            panelModifier = panelModifier.Then(new MinSizeElement(minPopupWidth, null));

        var panelColumn = new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Children = items}.Padding(panelPadding ?? new Thickness(4, 4, 4, 4));
        var panelBody = new Box {
            // 水平 Stretch 必填：MinWidth 顶宽（160 等）时 Scroll 须按面板槽宽排列、内容列据此横向填满；
            // 缺省左对齐会让 Scroll 按固有宽（最宽项）停住、项不沾满面板宽（CommandBar 溢出实测）。
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = panelModifier,
            // scrollable=false（Date/Time/CalendarDatePicker 飞层）：面板内容自带内部滚动/定高，
            // 不套外层滚动器（外层 Scroll 的拖拽追踪器会与内部选择器抢手势、且视口高与面板高错位
            // 致面板被推偏/裁边，实测三选择器同症状）。菜单等可滚长列表保持默认套 Scroll+浮条。
            Children = scrollable
                ? new Element[]
                {
                    new Scroll
                    {
                        State = scrollState,
                        // 面板宽可能大于内容固有宽：精确/跟随锚宽（AutoSuggest）、或 MinWidth 顶宽
                        //（CommandBar 溢出 160、MenuBar 96）时内容列必须横向填满视口槽宽，
                        // 否则项只按最宽项排列、右边留空（「下拉项没沾满框宽」两例同源）；
                        // 纯内容自适应形态保持 false（无界量测下视口回落固有宽，行为不变）。
                        FillCrossAxis = anchorWidthExact || matchAnchorWidth || minPopupWidth > 0,
                        Children = new Element[] { panelColumn },
                    },
                    // 覆盖式竖滚动条（Auto 空时折叠）：压在内容右缘之上，不占面板宽（WinUI ScrollView 浮条口径）。
                    new Scrollbar(scrollState, ScrollOrientation.Vertical, 12, null, null, ScrollbarVisibility.Auto)
                        .AlignRight(),
                }
                : new Element[] { panelColumn }};
        // Stretch：精确锚宽（AutoSuggest）时面板须按装饰层排列宽收口（短项不缩窄、长项不溢出）；
        // 其余形态装饰层量测宽即面板固有宽，Stretch 与固有宽同值、无行为变化。
        // 展开动画裁剪挂装饰层最外（与 ComboBox 共用 SplitClipState 组件）：裁剪窗含装饰阴影边距，
        // 背景/阴影/边框/内容一同按生长窗揭示，播完 Insets 归零、阴影恢复完整外溢。
        // Clip 半径放大装饰边距，避免全开时圆角切到面板角（同 ComboBox 口径）。
        // （ComboBox 的离场淡出是其模板 OverlayClosingAnimation 专属，飞层关闭不做，Picker 不加。）
        Modifier decoratedModifier = Modifier.Empty;
        if (openSplitClip is not null)
            decoratedModifier = decoratedModifier
                .Then(new CustomDrawElement(openSplitClip, openSplitClip.SyncClip))
                .Then(new ClipElement(
                    radius: CornerRadius.All(panelCorner.TopLeft + ThemeShadow.MediumExtent.Left)));
        // 入场滑动（WinUI Flyout PopupThemeTransition）：装饰层挂 VisualProperties 平移通道（呈现器驱动写值）。
        if (entranceSlide)
            decoratedModifier = decoratedModifier.Then(new VisualPropertiesElement(
                translationXTransition: PopupAnimations.EntranceSlideSpec,
                translationYTransition: PopupAnimations.EntranceSlideSpec));
        var decorated = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Modifier = decoratedModifier,
            Children = new Element[] { panelBody }}.Padding(ThemeShadow.MediumExtent);

        return anchor with
        {
            Modifier = anchor.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = expanded,
                IsLightDismissEnabled = true,
                OnDismissRequest = onDismissRequest,
                OnClosed = onClosed,
                PlacementMode = placementMode,
                CenterItemIndex = -1,
                MaxPopupHeight = maxPopupHeight,
                DecorationInsets = ThemeShadow.MediumExtent,
                OffsetY = popupOffsetY,
                EntranceSlide = entranceSlide,
                MatchAnchorWidth = matchAnchorWidth || anchorWidthExact,
                AnchorWidthExact = anchorWidthExact,
            }),
        };
    }

    /// <summary>开浮层落焦：选中日格优先，其次今天格，其次首格。</summary>
    static bool FocusSelectedCell(Node subtree)
    {
        CalendarGridNode.CalendarDayCellNode? first = null;
        CalendarGridNode.CalendarDayCellNode? todayCell = null;
        CalendarGridNode.CalendarDayCellNode? selectedCell = null;
        CollectCells(subtree);

        void CollectCells(Node node)
        {
            foreach (var child in node.Children)
            {
                if (child is CalendarGridNode.CalendarDayCellNode cell)
                {
                    first ??= cell;
                    if (cell.IsToday)
                        todayCell = cell;
                    if (cell.Selected)
                        selectedCell = cell;
                }

                CollectCells(child);
            }
        }

        var target = selectedCell ?? todayCell ?? first;
        return target is not null && target.Focusable.RequestFocus();
    }

    /// <summary>开浮层落焦：TimePicker 轮选面板本身（单焦点、默认首列）。</summary>
    static bool FocusFirstColumn(Node subtree)
    {
        if (subtree is DateTimeFlyoutPanelNode panel)
            return panel.TryFocus();

        foreach (var child in subtree.Children)
        {
            if (FocusFirstColumn(child))
                return true;
        }

        return false;
    }

    /// <summary>选择头槽位：交互对跨渲染稳定；开关回调/展开态/启用态每渲染刷新，绘制与键盘委托稳定。</summary>
    internal sealed class SelectionHeaderSlot
    {
        internal SelectionHeaderSlot(InteractionState interaction) => Interaction = interaction;

        internal InteractionState Interaction { get; }

        internal bool Enabled { get; set; } = true;

        internal bool Expanded { get; set; }

        /// <summary>展开沿计数（每次 false→true 打开 +1）：Date/Time 飞层展开动画的重启触发，
        /// 经元素 OpenTick 传给面板节点（签名含 tick → 重开重置待选并重播展开动画）。</summary>
        internal int OpenTick { get; set; }

        internal bool WasExpanded { get; set; }

        /// <summary>展开动画（与 ComboBox 共用 SplitClipState）：每次展开沿新建，装饰层裁剪窗用。</summary>
        internal SplitClipState? SplitState { get; set; }

        /// <summary>阴影延迟淡入（与 ComboBox 同款 ShadowFadeState）：面板本体绘制链首用。</summary>
        internal ShadowFadeState? ShadowFade { get; set; }

        /// <summary>选择头最近一帧绘制宽（飞层面板宽跟随本体实际宽的依据，WinUI 取 FlyoutButton.ActualWidth）。</summary>
        internal double LastWidth { get; set; }

        internal Action? OnToggle { get; set; }

        internal bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            switch (keyEvent.Key)
            {
                case Key.Space:
                case Key.Enter:
                    OnToggle?.Invoke();
                    return true;
                case Key.Down when !Expanded:
                    OnToggle?.Invoke();
                    return true;
                default:
                    return false;
            }
        }

        internal void DrawHeader(DrawScope scope)
        {
            // WinUI FlyoutButton 口径（Date/Time/CalendarDatePicker 三头同刷表）：
            // 底 ControlFillColorDefault/Hover Secondary/Pressed Tertiary/Disabled Disabled；
            // 边框常态 Elevation（本框架以 ControlStrokeColorDefault 同值代用）、Pressed/Disabled StrokeDefault；
            // 焦点全环（FocusVisualMargin=-3：外环外扩 3 描 2px FocusStrokeColorOuter、内环贴边 1px Inner）。
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            LastWidth = bounds.Width;
            var state = Interaction.Source.CaptureState(theme, Enabled);
            var fill = !Enabled ? theme.ControlFillColorDisabled
                : state.Pressed ? theme.ControlFillColorTertiary
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, fill);
            scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);
            if (Enabled && state.KeyboardFocused)
            {
                scope.Stroke(bounds.Inflate(Thickness.All(3)), CornerRadius.All(UiTheme.ControlCornerRadius + 3), theme.FocusStrokeColorOuter, 2);
                scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
            }
        }
    }

    [Composable]
    public static Element PipsPager_Render(
        RenderContext ctx, PagerState state, int pageCount,
        double dotSize = 6, double spacing = 5, bool enabled = true)
    {
        _ = state.Offset;
        var current = state.CurrentPage;
        var theme = ThemeAmbient.Current;

        var dots = new System.Collections.Generic.List<Element>(pageCount);
        for (var i = 0; i < pageCount; i++)
        {
            var index = i;
            var selected = i == current;
            var w = selected ? dotSize * 2.4 : dotSize;
            dots.Add(new Box {
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(
                            bounds,
                            CornerRadius.All(bounds.Height / 2),
                            selected ? theme.AccentFillColorDefault : theme.ControlStrongStrokeColorDefault);
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            state.ScrollToItem(index);
                    }) { Enabled = enabled })
                    .Then(new SizeElement(w, dotSize))});
        }

        return new Row {
            Spacing = spacing,
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = dots};
    }

    /// <summary>进度指示器的槽位状态（ProgressState 本体 + 绘制委托 + 宿主节点）。</summary>
    private sealed class ProgressSlot
    {
        public required ProgressState State { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> IndicatorDraw { get; set; } = _ => { };
    }

    [Composable]
    public static Element Progress_Render(RenderContext ctx, ProgressKind progressKind, float? fraction)
    {
        var slot = ctx.UseMemo(() =>
        {
            var state = new ProgressState(progressKind, fraction);
            var s = new ProgressSlot { State = state };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.Draw(scope);
            };
            s.IndicatorDraw = scope =>
            {
                if (!state.IndicatorsActive)
                    return;

                var bounds = scope.SpaceBounds;
                scope.Fill(
                    bounds,
                    CornerRadius.All(bounds.Height / 2),
                    ThemeAmbient.Current.AccentFillColorDefault);
            };
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();

            if (state.Kind == ProgressKind.Linear)
            {
                state.Indicator1Ref = new CompositionRef();
                state.Indicator2Ref = new CompositionRef();
            }
            else
            {
                state.ForegroundRef = new CompositionRef(change =>
                {
                    if (change.Type == CompositionRefUpdateType.Unmounted)
                    {
                        if (change.OldVisual is { } old)
                            state.StopRotation(old);
                    }
                    else if (change.NewVisual is { } visual)
                    {
                        state.StartRotation(visual);
                    }
                });
            }

            return s;
        });
        var state = slot.State;
        state.Progress = fraction;

        var semantics = new SemanticsConfiguration();
        if (state.Progress is { } value)
            semantics.Set(SemanticsProperties.ProgressBarRangeInfo, new ProgressBarRangeInfo(value, 0f, 1f));

        Modifier chain = new SemanticsElement(semantics);
        if (state.Kind == ProgressKind.Linear)
            chain = chain.Then(new ClipElement());

        chain = chain.CustomDraw(state, slot.Draw, state.Measure);

        Element[] children = state.Kind == ProgressKind.Linear
            ? new Element[]
            {
                Indicator(slot, ProgressState.LinearIndicator1WidthFraction, state.Indicator1Ref!),
                Indicator(slot, ProgressState.LinearIndicator2WidthFraction, state.Indicator2Ref!),
            }
            : new Element[]
            {
                new Box {
                    Modifier = Modifier.Empty.CustomDraw(state, state.DrawForegroundArc, MeasureForeground)
                        .Then(new CompositionRefElement(state.ForegroundRef!))},
            };

        return new Box {
            Modifier = chain,
            Children = children};
    }

    static Box Indicator(ProgressSlot slot, double widthFraction, CompositionRef reference) => new()
    {
        Modifier = Modifier.Empty.CustomDraw(
                slot.State, slot.IndicatorDraw,
                (scope, content, constraints) => MeasureIndicator(scope, constraints, widthFraction))
            .Then(new CompositionRefElement(reference)),
    };

    static MeasureResult MeasureIndicator(MeasureScope scope, Constraints constraints, double widthFraction)
    {
        var width = double.IsFinite(constraints.MaxWidth)
            ? constraints.MaxWidth * widthFraction
            : 200 * widthFraction;
        var height = double.IsFinite(constraints.MaxHeight)
            ? Math.Min(3.0, constraints.MaxHeight)
            : 3.0;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    static MeasureResult MeasureForeground(MeasureScope scope, Measurable content, Constraints constraints)
    {
        var width = double.IsFinite(constraints.MaxWidth) ? constraints.MaxWidth : 40;
        var height = double.IsFinite(constraints.MaxHeight) ? constraints.MaxHeight : 40;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    [Composable]
    public static Element RadioButtons_Render(
        RenderContext ctx, IReadOnlyList<string> options, int selectedIndex,
        Action<int>? onSelectionChanged, string? header = null,
        bool enabled = true, bool vertical = true)
    {
        var theme = ThemeAmbient.Current;

        var items = new System.Collections.Generic.List<Element>(options.Count);
        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            items.Add(new Row {
                Spacing = 8,
                VerticalContentAlignment = VerticalAlignment.Center,
                // 整行可点选（标签区亦命中；单选钮自身先消费，不重复触发）。
                Modifier = new ClickableElement(() =>
                {
                    if (enabled)
                        onSelectionChanged?.Invoke(index);
                }) { Enabled = enabled },
                Children = new Element[]
                {
                    new Toggle(
                        ToggleKind.RadioButton, selectedIndex == i, false, enabled,
                        _ => onSelectionChanged?.Invoke(index)),
                    new Text
                    {
                        Value = options[i],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                }});
        }

        Element group = vertical
            ? new Column {
                Spacing = 8,
                Children = items}
            : new Row {
                Spacing = 16,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = items};

        if (string.IsNullOrEmpty(header))
            return group;

        return new Column {
            Spacing = 6,
            Children = new Element[]
            {
                new Text
                {
                    Value = header,
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
                },
                group,
            }};
    }

    private sealed class RatingSlot
    {
        public required InteractionState Interaction { get; init; }
        public float Value { get; set; }
        public bool Enabled { get; set; } = true;
        public int StarCount { get; set; } = 5;
        public double StarSize { get; set; } = 24;
        public double Spacing { get; set; } = 4;
        public Action<float>? OnValueChange { get; set; }
        public Node? Host { get; set; }
        public float Hover { get; set; } = -1;
        public bool Dragging { get; set; }

        public double TotalWidth => StarCount * StarSize + (StarCount - 1) * Spacing;

        static float ClampValue(float v, int count) => Math.Clamp(v, 0, count);

        float IndexFromX(double x)
        {
            var step = StarSize + Spacing;
            var idx = (int)Math.Floor(x / step) + 1;
            return Math.Clamp(idx, 1, StarCount);
        }

        public void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0 || !Enabled)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    Dragging = true;
                    Hover = IndexFromX(change.Position.X);
                    OnValueChange?.Invoke(Hover);
                    change.Consume();
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Move:
                    if (Dragging)
                    {
                        var next = IndexFromX(change.Position.X);
                        if (next != Hover)
                        {
                            Hover = next;
                            OnValueChange?.Invoke(next);
                            Host?.InvalidateDraw();
                        }
                        change.Consume();
                    }
                    break;
                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    Dragging = false;
                    Hover = -1;
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Enter:
                    Hover = IndexFromX(change.Position.X);
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Exit:
                    if (!Dragging)
                    {
                        Hover = -1;
                        Host?.InvalidateDraw();
                    }
                    break;
            }
        }

        public bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var delta = keyEvent.Key switch
            {
                Key.Right or Key.Up => 1f,
                Key.Left or Key.Down => -1f,
                _ => 0f,
            };
            if (delta == 0)
                return false;

            OnValueChange?.Invoke(ClampValue(Value + delta, StarCount));
            return true;
        }

        public void Draw(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var shown = Hover >= 0 ? Hover : Value;
            for (var i = 0; i < StarCount; i++)
            {
                var center = new Point(
                    bounds.X + i * (StarSize + Spacing) + StarSize / 2,
                    bounds.Y + bounds.Height / 2);
                var filled = i + 1 <= shown;
                scope.FillGlyph(
                    StarPath,
                    center,
                    filled ? theme.AccentFillColorDefault : theme.TextFillColorTertiary,
                    StarSize / 24.0);
            }
        }

        // 单位星形轮廓（中心原点、外径 12）：20 个交替顶点多边形。
        static PathNode[] BuildStar()
        {
            var nodes = new PathNode[21];
            for (var i = 0; i < 10; i++)
            {
                var radius = i % 2 == 0 ? 12.0 : 5.2;
                var angle = -Math.PI / 2 + i * Math.PI / 5;
                var x = radius * Math.Cos(angle);
                var y = radius * Math.Sin(angle);
                nodes[i] = i == 0 ? new PathNode.MoveTo(x, y) : new PathNode.LineTo(x, y);
            }
            nodes[10] = PathNode.Close.Instance;
            Array.Resize(ref nodes, 11);
            return nodes;
        }

        static readonly PathNode[] StarPath = BuildStar();
    }

    [Composable]
    public static Element RatingControl_Render(
        RenderContext ctx, float value, Action<float>? onValueChange = null,
        bool enabled = true, int starCount = 5, double starSize = 24, double spacing = 4)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new RatingSlot { Interaction = interaction });
        slot.Value = value;
        slot.Enabled = enabled;
        slot.StarCount = starCount;
        slot.StarSize = starSize;
        slot.Spacing = spacing;
        slot.OnValueChange = onValueChange;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Slider);

        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new PointerHandlerElement(slot.OnPointer))
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new KeyHandlerElement(slot.OnKey))
                .Then(new SemanticsElement(semantics))
                .Then(new SizeElement(slot.TotalWidth, starSize))};
    }

    private sealed class ScrollbarSlot
    {
        public required ScrollbarState State { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Func<MeasureScope, Measurable, Constraints, MeasureResult> Measure { get; set; } =
            static (scope, content, constraints) => scope.Layout(0, 0, _ => { });
    }

    [Composable]
    public static Element Scrollbar_Render(
        RenderContext ctx, ScrollState state, ScrollOrientation orientation = ScrollOrientation.Vertical,
        double thickness = 12, Color? thumbColor = null, Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
    {
        var slot = ctx.UseMemo(() =>
        {
            var s = new ScrollbarSlot
            {
                State = new ScrollbarState(
                    state, orientation, ctx.FrameClock, thickness, thumbColor, trackColor, visibility),
            };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                s.State.Draw(scope);
            };
            s.Measure = s.State.Measure;
            s.State.InvalidateDraw = () => s.Host?.InvalidateDraw();
            s.State.InvalidateMeasure = () => s.Host?.InvalidateMeasure();
            return s;
        });

        slot.State.ApplyConfig(state, orientation, thickness, thumbColor, trackColor, visibility);

        return new Box {
            Modifier = Modifier.Empty.CustomDraw(slot.State, slot.Draw, slot.Measure)
                .Then(new PointerHandlerElement(slot.State.OnPointer) { Cancelled = slot.State.OnPointerCancelled })};
    }

    static PathNode[] EllipsePath(Rect bounds)
    {
        // 四段三次贝塞尔近似整圆：kappa 是三次曲线的控制点系数
        // （二次曲线须用切线交点系数，此前误用 kappa 致角部严重内陷）。
        const double kappa = 0.5522848;
        var cx = bounds.X + bounds.Width / 2;
        var cy = bounds.Y + bounds.Height / 2;
        var rx = bounds.Width / 2;
        var ry = bounds.Height / 2;
        return new PathNode[]
        {
            new PathNode.MoveTo(cx - rx, cy),
            new PathNode.CurveTo(
                cx - rx, cy - ry * kappa,
                cx - rx * kappa, cy - ry,
                cx, cy - ry),
            new PathNode.CurveTo(
                cx + rx * kappa, cy - ry,
                cx + rx, cy - ry * kappa,
                cx + rx, cy),
            new PathNode.CurveTo(
                cx + rx, cy + ry * kappa,
                cx + rx * kappa, cy + ry,
                cx, cy + ry),
            new PathNode.CurveTo(
                cx - rx * kappa, cy + ry,
                cx - rx, cy + ry * kappa,
                cx - rx, cy),
            PathNode.Close.Instance,
        };
    }

    /// <summary>把局部坐标点平移到根坐标（绘制空间是根坐标，局部点须加空间原点）。
    /// 此前 Polygon/Path/Line 直接拿局部点绘制，形状落到窗口左上角被裁掉。</summary>
    static Point[] OffsetPoints(IReadOnlyList<Point> points, Point origin) =>
        points.Select(p => new Point(p.X + origin.X, p.Y + origin.Y)).ToArray();

    /// <summary>把路径数据的绝对命令平移到根坐标（相对命令不变；首个相对起点在回放层以 (0,0) 为基，
    /// 故首命令是相对移动时须先平移为绝对——由回放层初始当前点决定，此处对首相对命令同样平移处理：
    /// 保持相对形式仅当其后跟在绝对命令之后才正确，首命令相对则等价于绝对偏移 origin）。</summary>
    static PathNode[] OffsetPath(IReadOnlyList<PathNode> path, Point origin)
    {
        if (origin.X == 0 && origin.Y == 0)
            return path.ToArray();

        var result = new PathNode[path.Count];
        var seenAbsolute = false;
        for (var i = 0; i < path.Count; i++)
        {
            result[i] = path[i] switch
            {
                PathNode.MoveTo m => Mark(new PathNode.MoveTo(m.X + origin.X, m.Y + origin.Y)),
                PathNode.LineTo l => Mark(new PathNode.LineTo(l.X + origin.X, l.Y + origin.Y)),
                PathNode.HorizontalTo h => Mark(new PathNode.HorizontalTo(h.X + origin.X)),
                PathNode.VerticalTo v => Mark(new PathNode.VerticalTo(v.Y + origin.Y)),
                PathNode.CurveTo c => Mark(new PathNode.CurveTo(
                    c.X1 + origin.X, c.Y1 + origin.Y,
                    c.X2 + origin.X, c.Y2 + origin.Y,
                    c.X3 + origin.X, c.Y3 + origin.Y)),
                PathNode.ReflectiveCurveTo c => Mark(new PathNode.ReflectiveCurveTo(
                    c.X1 + origin.X, c.Y1 + origin.Y, c.X2 + origin.X, c.Y2 + origin.Y)),
                PathNode.QuadTo q => Mark(new PathNode.QuadTo(
                    q.X1 + origin.X, q.Y1 + origin.Y, q.X2 + origin.X, q.Y2 + origin.Y)),
                PathNode.ReflectiveQuadTo q => Mark(new PathNode.ReflectiveQuadTo(
                    q.X + origin.X, q.Y + origin.Y)),
                PathNode.ArcTo a => Mark(new PathNode.ArcTo(
                    a.HorizontalEllipseRadius, a.VerticalEllipseRadius, a.ThetaDegrees,
                    a.IsMoreThanHalf, a.IsPositiveArc, a.ArcStartX + origin.X, a.ArcStartY + origin.Y)),
                PathNode.RelativeMoveTo m when !seenAbsolute =>
                    Mark(new PathNode.MoveTo(m.Dx + origin.X, m.Dy + origin.Y)),
                var other => other,
            };
        }

        return result;

        PathNode Mark(PathNode node)
        {
            seenAbsolute = true;
            return node;
        }
    }

    static PathNode[] PolyPath(IReadOnlyList<Point> points, bool close)
    {
        var nodes = new System.Collections.Generic.List<PathNode>(points.Count + 1);
        for (var i = 0; i < points.Count; i++)
            nodes.Add(i == 0
                ? new PathNode.MoveTo(points[i].X, points[i].Y)
                : new PathNode.LineTo(points[i].X, points[i].Y));
        if (close)
            nodes.Add(PathNode.Close.Instance);
        return nodes.ToArray();
    }

    static (double Width, double Height) PointsSize(IReadOnlyList<Point> points)
    {
        var w = 1.0;
        var h = 1.0;
        foreach (var p in points)
        {
            w = Math.Max(w, p.X);
            h = Math.Max(h, p.Y);
        }
        return (w, h);
    }

    [Composable]
    public static Element Rectangle_Render(
        RenderContext ctx, double width = 100, double height = 100,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1, double cornerRadius = 0)
    {
        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    var radius = CornerRadius.All(cornerRadius);
                    if (fill is { } f)
                        scope.Fill(bounds, radius, f);
                    if (stroke is { } s)
                        scope.Stroke(bounds, radius, s, strokeWidth);
                }))
                .Then(new SizeElement(width, height))};
    }

    [Composable]
    public static Element Ellipse_Render(
        RenderContext ctx, double width = 100, double height = 100,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1)
    {
        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var path = EllipsePath(scope.SpaceBounds);
                    if (fill is { } f)
                        scope.FillPath(path, f);
                    if (stroke is { } s)
                        scope.StrokePath(path, s, strokeWidth);
                }))
                .Then(new SizeElement(width, height))};
    }

    [Composable]
    public static Element Line_Render(
        RenderContext ctx, Point start, Point end,
        Color? stroke = null, double strokeWidth = 1)
    {
        var (w, h) = PointsSize(new[] { start, end });
        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var theme = ThemeAmbient.Current;
                    var path = PolyPath(OffsetPoints(new[] { start, end }, scope.SpaceOrigin), close: false);
                    scope.StrokePath(path, stroke ?? theme.TextFillColorPrimary, strokeWidth);
                }))
                .Then(new SizeElement(w, h))};
    }

    [Composable]
    public static Element Polyline_Render(
        RenderContext ctx, IReadOnlyList<Point> points,
        Color? stroke = null, double strokeWidth = 1)
    {
        var (w, h) = PointsSize(points);
        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var theme = ThemeAmbient.Current;
                    scope.StrokePath(PolyPath(OffsetPoints(points, scope.SpaceOrigin), close: false), stroke ?? theme.TextFillColorPrimary, strokeWidth);
                }))
                .Then(new SizeElement(w, h))};
    }

    [Composable]
    public static Element Polygon_Render(
        RenderContext ctx, IReadOnlyList<Point> points,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1)
    {
        var (w, h) = PointsSize(points);
        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var path = PolyPath(OffsetPoints(points, scope.SpaceOrigin), close: true);
                    if (fill is { } f)
                        scope.FillPath(path, f);
                    if (stroke is { } s)
                        scope.StrokePath(path, s, strokeWidth);
                }))
                .Then(new SizeElement(w, h))};
    }

    private sealed class ShapePathSlot
    {
        public string? DataText { get; set; }
        public System.Collections.Generic.IReadOnlyList<PathNode>? Data { get; set; }
    }

    [Composable]
    public static Element Path_Render(
        RenderContext ctx, string data, double width, double height,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1)
    {
        var slot = ctx.UseMemo(() => new ShapePathSlot());
        if (!string.Equals(slot.DataText, data, StringComparison.Ordinal))
        {
            slot.DataText = data;
            slot.Data = PathParser.Parse(data);
        }

        var pathData = slot.Data!;
        return new Box {
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, scope =>
                {
                    var offset = OffsetPath(pathData, scope.SpaceOrigin);
                    if (fill is { } f)
                        scope.FillPath(offset, f);
                    if (stroke is { } s)
                        scope.StrokePath(offset, s, strokeWidth);
                }))
                .Then(new SizeElement(width, height))};
    }

    [Composable]
    public static Element Divider_Render(
        RenderContext ctx, bool vertical = false, double thickness = 1, Color? color = null)
    {
        var theme = ThemeAmbient.Current;
        var resolved = color ?? theme.DividerStrokeColorDefault;
        // 交叉轴填满可用尺寸（Compose HorizontalDivider/VerticalDivider 口径）：
        // 空 Box 仅厚度 Size 时交叉轴量测为 0，线缩成 0 完全看不到（Gallery 样例即此）。
        // 量测期以有界交叉轴上限为准、无界回落内容宽高；厚度轴走 Size 定值。
        return new Box {
            Modifier = Modifier.Empty
                .Then(vertical ? (Modifier)new FillMaxHeightElement() : new FillMaxWidthElement())
                .Then(new SizeElement(vertical ? thickness : null, vertical ? null : thickness))
                .Then(new BackgroundElement(resolved))};
    }

    /// <summary>卡片槽位：交互源 + 启用态（无点击时仅静态绘制）。</summary>
    private sealed class CardSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Enabled { get; set; } = true;
    }

    [Composable]
    public static Element Card_Render(
        RenderContext ctx, CardVariant variant, Action? onClick = null,
        bool enabled = true, double padding = 16, IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new CardSlot { Interaction = interaction });
        slot.Enabled = enabled;

        var modifier = Modifier.Empty;
        if (variant == CardVariant.Elevated)
        {
            var theme = ThemeAmbient.Current;
            modifier = modifier.Then(new DropShadowElement(
                CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)));
        }

        modifier = modifier
            .Then(new CustomDrawElement(slot, scope => DrawCard(scope, variant, enabled, interaction.Source)))
            .Then(new ClipElement(radius: CornerRadius.All(8)));

        if (onClick is not null)
        {
            modifier = modifier
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        onClick.Invoke();
                }) { Enabled = enabled, Holder = slot });
        }

        modifier = modifier.Then(new PaddingElement(new Thickness(padding, padding, padding, padding)));

        return new Box {
            Modifier = modifier,
            Children = children ?? Array.Empty<Element>()};
    }

    static void DrawCard(DrawScope scope, CardVariant variant, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(8);
        var state = source.CaptureState(theme, enabled);

        var fill = variant switch
        {
            CardVariant.Filled => enabled ? theme.ControlFillColorDefault : theme.ControlFillColorDisabled,
            CardVariant.Outlined => enabled ? theme.CardBackgroundFillColorDefault : theme.ControlFillColorDisabled,
            _ => enabled ? theme.SolidBackgroundFillColorBase : theme.ControlFillColorDisabled,
        };
        if (enabled && state.Pressed)
            fill = theme.SubtleFillColorTertiary;
        else if (enabled && state.Hovered)
            fill = theme.SubtleFillColorSecondary;

        scope.Fill(bounds, radius, fill);
        if (variant == CardVariant.Outlined)
            scope.Stroke(bounds, radius, theme.CardStrokeColorDefault, 1);

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(9), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    /// <summary>图标按钮槽位（兼作 KeyActivate 持有者）。</summary>
    private sealed class IconButtonSlot
    {
        public required InteractionState Interaction { get; init; }
        public Action? Activate { get; set; }
    }

    [Composable]
    public static Element IconButton_Render(
        RenderContext ctx, Action? onClick, bool enabled = true,
        IReadOnlyList<Element>? children = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new IconButtonSlot { Interaction = interaction });
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(slot, scope => DrawIconButton(scope, enabled, interaction.Source))
                .Then(new ClickableElement(slot.Activate!) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(40, 40))
                .Then(new PaddingElement(new Thickness(8, 8, 8, 8))),
            Children = children ?? Array.Empty<Element>()};
    }

    static void DrawIconButton(DrawScope scope, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        var state = source.CaptureState(theme, enabled);
        if (enabled && state.Pressed)
            scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);
        else if (enabled && state.Hovered)
            scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    [Composable]
    public static Element Badge_Render(
        RenderContext ctx, string? content = null, Color? background = null,
        Color? foreground = null, double dotSize = 8)
    {
        var theme = ThemeAmbient.Current;
        var fill = background ?? theme.SystemFillColorCritical;

        if (string.IsNullOrEmpty(content))
        {
            return new Box {
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), fill);
                    }))
                    .Then(new SizeElement(dotSize, dotSize))};
        }

        var textColor = foreground ?? theme.TextOnAccentFillColorPrimary;
        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), fill);
                }))
                .Then(new MinSizeElement(18, 18))
                .Then(new PaddingElement(new Thickness(6, 1, 6, 1))),
            Children = new Element[]
            {
                new Text
                {
                    Value = content,
                    Style = LocalTextStyle.Current with { FontSize = 11, Color = textColor },
                },
            }};
    }

    [Composable]
    public static Element PersonPicture_Render(
        RenderContext ctx, string? initials = null, double size = 40, Color? background = null)
    {
        var theme = ThemeAmbient.Current;
        var fill = background ?? theme.AccentFillColorDefault;
        var label = string.IsNullOrWhiteSpace(initials) ? "?" : initials.Trim()[..1].ToUpperInvariant();

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    scope.Fill(bounds, CornerRadius.All(bounds.Height / 2), fill);
                }))
                .Then(new SizeElement(size, size)),
            Children = new Element[]
            {
                new Text
                {
                    Value = label,
                    Style = LocalTextStyle.Current with { FontSize = size * 0.42, Color = theme.TextOnAccentFillColorPrimary },
                },
            }};
    }

    // 内点缩放规格两档（模板时长：常态/禁用 Fast 167ms，悬停/按下 Normal 250ms；缓动同为 FastOutSlowIn）。
    private static readonly TweenSpec<float> SliderInnerFastSpec = new(167, easing: EasingFunctions.FastOutSlowIn);
    private static readonly TweenSpec<float> SliderInnerNormalSpec = new(250, easing: EasingFunctions.FastOutSlowIn);

    private sealed class SliderSlot
    {
        public required SliderState State { get; init; }
        public required Focusable Focusable { get; init; }
        public required Semantics Semantics { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> DotDraw { get; set; } = _ => { };
    }

    [Composable]
    public static Element Slider_Render(
        RenderContext ctx, float value, Action<float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() =>
        {
            var focusable = new Focusable();
            var semantics = new Semantics();
            var state = new SliderState(
                value, onValueChange, min, max, steps,
                onValueChangeFinished, enabled, focusable, semantics);
            var s = new SliderSlot { State = state, Focusable = focusable, Semantics = semantics };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.Draw(scope);
            };
            s.DotDraw = state.DrawDot;
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();
            return s;
        });
        var state = slot.State;
        state.Min = min;
        state.Max = max;
        state.Steps = steps;
        state.OnValueChange = onValueChange;
        state.OnValueChangeFinished = onValueChangeFinished;
        state.Enabled = enabled;
        state.Value = value;

        var range = max - min;
        var fraction = range > 0 ? (state.Value - min) / range : 0f;
        var dotOffsetX = 11 + 178 * fraction - 6;
        var innerSpec = state.InnerThumbFast ? SliderInnerFastSpec : SliderInnerNormalSpec;

        return new Box {
            Children = new Element[]
            {
                new Box {
                    Modifier = Modifier.Empty.CustomDraw(state, slot.Draw)
                        .Then(new FocusableElement(existingNode: slot.Focusable))
                        .Then(new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled })
                        .Then(new KeyHandlerElement(state.OnKey))
                        .Then(new SemanticsElement(new SemanticsConfiguration(), slot.Semantics))
                        .Then(new SizeElement(200, 24))},
                new Box {
                    Modifier = new OffsetElement(new Point(dotOffsetX, 6)),
                    Children = new Element[]
                    {
                        new Box {
                            Modifier = new VisualPropertiesElement(
                                    scaleX: state.InnerThumbScale,
                                    scaleY: state.InnerThumbScale,
                                    scaleXTransition: innerSpec,
                                    scaleYTransition: innerSpec,
                                    translationXTransition: innerSpec,
                                    translationYTransition: innerSpec)
                                .Then(new CustomDrawElement(state, slot.DotDraw))
                                .Then(new SizeElement(12, 12))},
                    }},
            }};
    }

    private sealed class RangeSliderSlot
    {
        public required RangeSliderState State { get; init; }
        public required Focusable StartFocusable { get; init; }
        public required Focusable EndFocusable { get; init; }
        public required Semantics StartSemantics { get; init; }
        public required Semantics EndSemantics { get; init; }
        public required Func<KeyEvent, KeyEventPass, bool> StartThumbKey { get; init; }
        public required Func<KeyEvent, KeyEventPass, bool> EndThumbKey { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> StartDotDraw { get; set; } = _ => { };
        public Action<DrawScope> EndDotDraw { get; set; } = _ => { };
        public Func<MeasureScope, Measurable, Constraints, MeasureResult> Measure { get; set; } =
            static (scope, content, constraints) => scope.Layout(0, 0, _ => { });
    }

    [Composable]
    public static Element RangeSlider_Render(
        RenderContext ctx, float startValue, float endValue, Action<float, float>? onValueChange,
        float min = 0f, float max = 1f, int steps = 0,
        Action? onValueChangeFinished = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() =>
        {
            var startFocusable = new Focusable();
            var endFocusable = new Focusable();
            var startSemantics = new Semantics();
            var endSemantics = new Semantics();
            var state = new RangeSliderState(
                startValue, endValue, onValueChange, min, max, steps,
                onValueChangeFinished, enabled,
                startFocusable, endFocusable, startSemantics, endSemantics);
            var s = new RangeSliderSlot
            {
                State = state,
                StartFocusable = startFocusable,
                EndFocusable = endFocusable,
                StartSemantics = startSemantics,
                EndSemantics = endSemantics,
                StartThumbKey = (keyEvent, pass) => state.OnThumbKey(isEnd: false, keyEvent, pass),
                EndThumbKey = (keyEvent, pass) => state.OnThumbKey(isEnd: true, keyEvent, pass),
            };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.Draw(scope);
            };
            s.StartDotDraw = scope => state.DrawDot(scope, 0);
            s.EndDotDraw = scope => state.DrawDot(scope, 1);
            s.Measure = MeasureRange;
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();
            return s;

            MeasureResult MeasureRange(MeasureScope scope, Measurable content, Constraints constraints)
            {
                const double thumbDiameter = 22;
                var size = constraints.Constrain(new Size(200, 24));
                return scope.Layout(size.Width, size.Height, place =>
                {
                    var childConstraints = Constraints.Tight(thumbDiameter, thumbDiameter);
                    var startPlaceable = scope.Measure(place.Owner.Children[0], childConstraints);
                    var endPlaceable = scope.Measure(place.Owner.Children[1], childConstraints);
                    var startCenter = state.ThumbCenterX(state.StartValue, 0, size.Width);
                    var endCenter = state.ThumbCenterX(state.EndValue, 0, size.Width);
                    place.Arrange(startPlaceable, startCenter - thumbDiameter / 2, (size.Height - thumbDiameter) / 2, startPlaceable.MeasuredSize);
                    place.Arrange(endPlaceable, endCenter - thumbDiameter / 2, (size.Height - thumbDiameter) / 2, endPlaceable.MeasuredSize);
                    var dotConstraints = Constraints.Tight(12, 12);
                    var startDot = scope.Measure(place.Owner.Children[2], dotConstraints);
                    var endDot = scope.Measure(place.Owner.Children[3], dotConstraints);
                    place.Arrange(startDot, startCenter - 6, (size.Height - 12) / 2, startDot.MeasuredSize);
                    place.Arrange(endDot, endCenter - 6, (size.Height - 12) / 2, endDot.MeasuredSize);
                });
            }
        });
        var state = slot.State;
        state.Min = min;
        state.Max = max;
        state.Steps = steps;
        state.OnValueChange = onValueChange;
        state.OnValueChangeFinished = onValueChangeFinished;
        state.Enabled = enabled;
        state.StartValue = startValue;
        state.EndValue = endValue;

        return new Box {
            Modifier = new PointerHandlerElement(state.OnPointer) { Cancelled = state.OnPointerCancelled }
                .CustomDraw(state, slot.Draw, slot.Measure)
                .Then(new FocusRingElement { FocusedProbe = () => slot.StartFocusable.IsKeyboardFocused || slot.EndFocusable.IsKeyboardFocused }),
            Children = new Element[]
            {
                Thumb(slot.StartFocusable, slot.StartThumbKey, slot.StartSemantics),
                Thumb(slot.EndFocusable, slot.EndThumbKey, slot.EndSemantics),
                Dot(slot, 0, slot.StartDotDraw),
                Dot(slot, 1, slot.EndDotDraw),
            }};
    }

    static Box Thumb(Focusable focusable, Func<KeyEvent, KeyEventPass, bool> keyHandler, Semantics semantics) => new()
    {
        Modifier = new FocusableElement(existingNode: focusable)
            .Then(new KeyHandlerElement(keyHandler))
            .Then(new SemanticsElement(new SemanticsConfiguration(), semantics)),
    };

    static Container Dot(RangeSliderSlot slot, int thumb, Action<DrawScope> draw)
    {
        var state = slot.State;
        var spec = state.InnerFastFor(thumb) ? SliderInnerFastSpec : SliderInnerNormalSpec;
        var scale = state.InnerScaleFor(thumb);
        return new Box {
            Modifier = new VisualPropertiesElement(
                    scaleX: scale, scaleY: scale,
                    scaleXTransition: spec, scaleYTransition: spec,
                    translationXTransition: spec, translationYTransition: spec)
                .Then(new CustomDrawElement(state, draw))
                .Then(new SizeElement(12, 12))};
    }

    private sealed class SnackbarSlot
    {
        public Animatable<float, AnimationVector1D>? DelayAnimatable { get; set; }
        public Action? OnDismissRequest { get; set; }
        public int Generation { get; set; }
        public bool IsOpenNow { get; set; }

        public void ScheduleAutoClose(int durationMillis)
        {
            var generation = ++Generation;
            _ = AutoCloseAsync(generation, durationMillis);
        }

        async Task AutoCloseAsync(int generation, int durationMillis)
        {
            var animatable = DelayAnimatable;
            if (animatable is null || durationMillis <= 0)
                return;

            try
            {
                animatable.SnapTo(0f);
                await animatable.AnimateTo(1f, new TweenSpec<float>(1, durationMillis, EasingFunctions.Linear));
                if (generation == Generation && IsOpenNow)
                    OnDismissRequest?.Invoke();
            }
            catch (OperationCanceledException)
            {
            }
        }

        public void Cancel()
        {
            Generation++;
            DelayAnimatable?.Stop();
        }
    }

    [Composable]
    public static Element Snackbar_Render(
        RenderContext ctx, string message, bool isOpen,
        Action? onDismissRequest = null, string? actionText = null,
        Action? onActionClick = null, int durationMillis = 4000, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new SnackbarSlot());
        slot.DelayAnimatable = ctx.UseAnimatable(0f, TwoWayConverters.Float);
        slot.OnDismissRequest = onDismissRequest;
        slot.IsOpenNow = isOpen;

        ctx.UseEffect(() =>
        {
            if (isOpen)
                slot.ScheduleAutoClose(durationMillis);
            else
                slot.Cancel();
        }, isOpen);

        if (!isOpen)
            return new Box {};

        var theme = ThemeAmbient.Current;

        var children = new System.Collections.Generic.List<Element>
        {
            new Text
            {
                Value = message,
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
            },
            new Spacer(),
        };

        if (actionText is not null)
        {
            children.Add(new Button(ButtonVariant.Text, () =>
                {
                    if (enabled)
                    {
                        onActionClick?.Invoke();
                        onDismissRequest?.Invoke();
                    }
                }, enabled, false, new Element[]
                {
                    new Text
                    {
                        Value = actionText,
                        Style = LocalTextStyle.Current with { Color = theme.AccentTextFillColorPrimary },
                    },
                }));
        }

        if (onDismissRequest is not null)
        {
            children.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onDismissRequest.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SizeElement(28, 28)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "✕",
                        Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                    },
                }});
        }

        return new Row {
            Spacing = 10,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new DropShadowElement(CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorSecondary))
                .Then(new MinSizeElement(null, 48))
                .Then(new PaddingElement(new Thickness(16, 8, 8, 8))),
            Children = children};
    }

    [Composable]
    public static Element SplitView_Render(
        RenderContext ctx, Element paneContent, Element content, bool isPaneOpen,
        double paneLength = 320, double compactPaneLength = 48,
        SplitViewDisplayMode displayMode = SplitViewDisplayMode.Inline, bool enabled = true)
    {
        _ = ctx;
        _ = enabled;
        var theme = ThemeAmbient.Current;

        Element Pane(double width, bool shadow)
        {
            Modifier modifier = Modifier.Empty
                .Then(new SizeElement(width, null));
            if (shadow)
            {
                modifier = modifier.Then(new DropShadowElement(
                    CornerRadius.Zero,
                    ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)));
            }

            // 内层本体承担尺寸/阴影，外层单子左对齐包裹：根 Box 的 Stretch 只拉宽包裹层，
            // 本体按期望宽排列（覆盖形态下阴影矩形随窗格宽收口）。
            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        VerticalContentAlignment = VerticalAlignment.Stretch,
                        Modifier = modifier,
                        Children = new Element[] { paneContent }},
                }};
        }

        Element stretchedContent = new Box {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { content }};

        return displayMode switch
        {
            SplitViewDisplayMode.Overlay => new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = isPaneOpen
                    ? new Element[] { stretchedContent, Pane(paneLength, shadow: true) }
                    : new Element[] { stretchedContent }},
            SplitViewDisplayMode.CompactInline => new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    Pane(isPaneOpen ? paneLength : compactPaneLength, shadow: false),
                    stretchedContent,
                }},
            SplitViewDisplayMode.CompactOverlay => isPaneOpen
                ? new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch,
                    Children = new Element[] { stretchedContent, Pane(paneLength, shadow: true) }}
                : new Row {
                    VerticalContentAlignment = VerticalAlignment.Stretch,
                    Children = new Element[] { Pane(compactPaneLength, shadow: false), stretchedContent }},
            _ => new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = isPaneOpen
                    ? new Element[] { Pane(paneLength, shadow: false), stretchedContent }
                    : new Element[] { stretchedContent }},
        };
    }

    private static readonly Thickness TabPadding = new(16, 12, 16, 12);
    private const double TabMinHeight = 32;
    private const double TabIndicatorHeight = 3;

    /// <summary>Tab 的槽位状态（焦点目标 + 当前激活委托，键盘激活持有人）。</summary>
    internal sealed class TabState
    {
        public required Focusable Focusable { get; init; }
        public Action Activate { get; set; } = () => { };
        public bool Enabled { get; set; }
    }

    [Composable]
    public static Element Tab_Render(
        RenderContext ctx, bool selected, Action? onClick, bool enabled,
        IReadOnlyList<Element> children)
    {
        var interaction = ctx.UseInteraction();
        var state = ctx.UseMemo(() => new TabState { Focusable = interaction.Focusable });
        state.Enabled = enabled;
        state.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Tab);
        semantics.Set(SemanticsProperties.Selected, selected);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(state, scope => DrawTab(scope, selected, enabled, interaction.Source))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() => state.Activate()) { Enabled = enabled, Holder = state })
                .Then(new MinSizeElement(null, TabMinHeight))
                .Then(new PaddingElement(TabPadding)),
            Children = children};
    }

    static void DrawTab(DrawScope scope, bool selected, bool enabled, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        Color? background = !state.Enabled ? null
            : state.Pressed ? theme.SubtleFillColorTertiary
            : state.Hovered ? theme.SubtleFillColorSecondary
            : null;
        if (background is { } color)
            scope.Fill(bounds, radius, color);

        if (selected)
        {
            var indicator = new Rect(bounds.X, bounds.Bottom - TabIndicatorHeight, bounds.Width, TabIndicatorHeight);
            scope.Fill(
                indicator,
                CornerRadius.All(TabIndicatorHeight / 2),
                state.Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled);
        }

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    private sealed class TabViewSlot
    {
        public Dictionary<int, InteractionState> Interactions { get; } = new();

        public InteractionState For(int index)
        {
            if (!Interactions.TryGetValue(index, out var interaction))
            {
                var source = new InteractionSource();
                interaction = new InteractionState(source, new Focusable { InteractionSource = source });
                Interactions[index] = interaction;
            }

            return interaction;
        }
    }

    [Composable]
    public static Element TabView_Render(
        RenderContext ctx, IReadOnlyList<TabData> tabs, int selectedIndex,
        Action<int>? onSelectionChanged, Action? onAddTab = null,
        Action<int>? onCloseTab = null, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new TabViewSlot());
        var theme = ThemeAmbient.Current;

        var headers = new List<Element>(tabs.Count + 1);
        for (var i = 0; i < tabs.Count; i++)
        {
            var index = i;
            var selected = i == selectedIndex;
            var interaction = slot.For(i);
            var tab = tabs[i];

            var headerChildren = new List<Element>
            {
                new Text
                {
                    Value = tab.Header,
                    Style = LocalTextStyle.Current with
                    {
                        Color = enabled
                            ? (selected ? theme.TextFillColorPrimary : theme.TextFillColorSecondary)
                            : theme.TextFillColorDisabled,
                    },
                },
            };
            if (tab.Closable && onCloseTab is not null)
            {
                headerChildren.Add(new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty
                        .Then(new ClickableElement(() =>
                        {
                            if (enabled)
                                onCloseTab.Invoke(index);
                        }) { Enabled = enabled })
                        .Then(new SizeElement(18, 18)),
                    Children = new Element[]
                    {
                        new Text
                        {
                            Value = "✕",
                            Style = LocalTextStyle.Current with { FontSize = 10, Color = theme.TextFillColorSecondary },
                        },
                    }});
            }

            headers.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        if (selected)
                            scope.Fill(bounds, CornerRadius.Zero, theme.SolidBackgroundFillColorBase);
                        else if (enabled && state.Hovered)
                            scope.Fill(bounds, CornerRadius.Zero, theme.SubtleFillColorTertiary);
                        if (selected)
                        {
                            scope.Fill(
                                new Rect(bounds.X, bounds.Y, bounds.Width, 2),
                                CornerRadius.Zero,
                                theme.AccentFillColorDefault);
                        }
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onSelectionChanged?.Invoke(index);
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new FocusableElement(existingNode: interaction.Focusable))
                    .Then(new MinSizeElement(null, 36))
                    .Then(new PaddingElement(new Thickness(12, 6, 12, 7))),
                Children = new Element[]
                {
                    new Row {
                        Spacing = 6,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Children = headerChildren},
                }});
        }

        if (onAddTab is not null)
        {
            headers.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onAddTab.Invoke();
                    }) { Enabled = enabled })
                    .Then(new SizeElement(28, 28)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "+",
                        Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                    },
                }});
        }

        var content = selectedIndex >= 0 && selectedIndex < tabs.Count
            ? tabs[selectedIndex].Content
            : new Box {};

        return new Column {
            Spacing = 10,
            Children = new Element[]
            {
                new Row {
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Children = headers},
                new Box {
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(null, scope =>
                        {
                            var bounds = scope.SpaceBounds;
                            scope.Stroke(
                                new Rect(bounds.X, bounds.Y, bounds.Width, 1),
                                CornerRadius.Zero,
                                theme.DividerStrokeColorDefault,
                                1);
                        }))},
                content,
            }};
    }

    [Composable]
    public static Element TeachingTip_Render(
        RenderContext ctx, Element anchor, string? title, string? subtitle,
        Element? content, bool isOpen, Action? onCloseRequest = null,
        string? actionText = null, Action? onActionClick = null,
        FlyoutPlacementMode placement = FlyoutPlacementMode.Top, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;

        var cardChildren = new System.Collections.Generic.List<Element>();
        if (!string.IsNullOrEmpty(title))
        {
            cardChildren.Add(new Text
            {
                Value = title,
                Style = LocalTextStyle.Current with { FontSize = 16, Weight = FontWeight.SemiBold, Color = theme.TextFillColorPrimary },
            });
        }

        if (!string.IsNullOrEmpty(subtitle))
        {
            cardChildren.Add(new Text
            {
                Value = subtitle,
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
            });
        }

        if (content is not null)
            cardChildren.Add(content);

        if (actionText is not null || onCloseRequest is not null)
        {
            var actions = new System.Collections.Generic.List<Element>
            {
                new Spacer(),
            };
            if (actionText is not null)
            {
                actions.Add(new Button(ButtonVariant.Filled, onActionClick, enabled, false, new Element[] { TxtElement(actionText, theme.TextOnAccentFillColorPrimary) }));
            }

            if (onCloseRequest is not null)
            {
                actions.Add(new Button(ButtonVariant.Outlined, () =>
                    {
                        if (enabled)
                            onCloseRequest.Invoke();
                    }, enabled, false, new Element[] { TxtElement("关闭", theme.TextFillColorPrimary) }));
            }

            cardChildren.Add(new Row {
                Spacing = 8,
                VerticalContentAlignment = VerticalAlignment.Center,
                Children = actions});
        }

        // 模板指标（TeachingTip_themeresources）：MinWidth 320 / MaxWidth 336、内容边距 12、圆角 OverlayCornerRadius(8)；
        // 尾巴为卡片朝锚一侧的三角（20×10，居中），装饰边距在尾侧加出尾巴空间。
        var baseInsets = ThemeShadow.MediumExtent;
        var insets = placement switch
        {
            FlyoutPlacementMode.Top => new Thickness(baseInsets.Left, baseInsets.Top + 10, baseInsets.Right, baseInsets.Bottom),
            FlyoutPlacementMode.Bottom => new Thickness(baseInsets.Left, baseInsets.Top, baseInsets.Right, baseInsets.Bottom + 10),
            FlyoutPlacementMode.Left => new Thickness(baseInsets.Left + 10, baseInsets.Top, baseInsets.Right, baseInsets.Bottom),
            FlyoutPlacementMode.Right => new Thickness(baseInsets.Left, baseInsets.Top, baseInsets.Right + 10, baseInsets.Bottom),
            _ => baseInsets,
        };

        var card = new Column {
            Spacing = 6,
            Modifier = PanelSurface(theme, 8, new Thickness(12, 12, 12, 12), minWidth: 320, maxWidth: 336)
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Fade) | Transition.Exit(Transition.Fade), PopupFadeFastSpec)),
            Children = cardChildren};

        var decorated = new Box {
            Modifier = new CustomDrawElement(null, scope => DrawTeachingTipTail(scope, insets, placement, theme)),
            Children = new Element[] { card }}.Padding(insets);

        return new Box {
            Children = new Element[]
            {
                anchor,
                new PopupContainer
                {
                    IsOpen = isOpen,
                    Content = decorated,
                    PlacementMode = placement,
                    PlacementStrategy = TeachingTipPlacement,
                    IsLightDismissEnabled = false,
                    OnDismissRequest = onCloseRequest,
                    DecorationInsets = insets,
                },
            }};
    }

    /// <summary>TeachingTip 摆放策略：卡片主轴居中于锚（模板行为），尾巴朝锚；钳进界矩形（入坐标系为面板口径）。</summary>
    static Point TeachingTipPlacement(PopupPlacementContext c)
    {
        var w = c.DesiredSize.Width;
        var h = c.DesiredSize.Height;
        var a = c.AnchorRect;
        var b = c.Bounds;
        double x, y;
        switch (c.Mode)
        {
            case FlyoutPlacementMode.Bottom:
                x = a.X + a.Width / 2 - w / 2;
                y = a.Y - h - 2;
                break;
            case FlyoutPlacementMode.Left:
                x = a.Right + 2;
                y = a.Y + a.Height / 2 - h / 2;
                break;
            case FlyoutPlacementMode.Right:
                x = a.X - w - 2;
                y = a.Y + a.Height / 2 - h / 2;
                break;
            case FlyoutPlacementMode.Center:
                x = a.X + a.Width / 2 - w / 2;
                y = a.Y + a.Height / 2 - h / 2;
                break;
            default:
                x = a.X + a.Width / 2 - w / 2;
                y = a.Bottom + 2;
                break;
        }

        x = w >= b.Width ? b.X : Math.Clamp(x, b.X, b.Right - w);
        y = h >= b.Height ? b.Y : Math.Clamp(y, b.Y, b.Bottom - h);
        return new Point(x + c.OffsetX, y + c.OffsetY);
    }

    /// <summary>TeachingTip 尾巴（模板 TailPolygon 20×10）：朝锚侧卡片边缘居中，底边与卡边重合，斜边描边同卡描边色。</summary>
    static void DrawTeachingTipTail(DrawScope scope, Thickness insets, FlyoutPlacementMode placement, UiTheme theme)
    {
        var b = scope.SpaceBounds;
        var card = new Rect(
            b.X + insets.Left, b.Y + insets.Top,
            Math.Max(0, b.Width - insets.Left - insets.Right),
            Math.Max(0, b.Height - insets.Top - insets.Bottom));

        Point tip, base1, base2;
        switch (placement)
        {
            case FlyoutPlacementMode.Bottom:
            {
                var cx = card.X + card.Width / 2;
                tip = new Point(cx, card.Bottom + 10);
                base1 = new Point(cx - 10, card.Bottom);
                base2 = new Point(cx + 10, card.Bottom);
                break;
            }
            case FlyoutPlacementMode.Left:
            {
                var cy = card.Y + card.Height / 2;
                tip = new Point(card.X - 10, cy);
                base1 = new Point(card.X, cy - 10);
                base2 = new Point(card.X, cy + 10);
                break;
            }
            case FlyoutPlacementMode.Right:
            {
                var cy = card.Y + card.Height / 2;
                tip = new Point(card.Right + 10, cy);
                base1 = new Point(card.Right, cy + 10);
                base2 = new Point(card.Right, cy - 10);
                break;
            }
            case FlyoutPlacementMode.Top:
            case FlyoutPlacementMode.TopEdgeAlignedRight:
            case FlyoutPlacementMode.BottomEdgeAlignedRight:
            {
                var cx = card.X + card.Width / 2;
                tip = new Point(cx, card.Y - 10);
                base1 = new Point(cx - 10, card.Y);
                base2 = new Point(cx + 10, card.Y);
                break;
            }
            default:
                return;
        }

        scope.FillPath(new PathNode[]
        {
            new PathNode.MoveTo(base1.X, base1.Y),
            new PathNode.LineTo(tip.X, tip.Y),
            new PathNode.LineTo(base2.X, base2.Y),
            PathNode.Close.Instance,
        }, theme.SolidBackgroundFillColorBase);
        scope.StrokePath(new PathNode[]
        {
            new PathNode.MoveTo(base1.X, base1.Y),
            new PathNode.LineTo(tip.X, tip.Y),
            new PathNode.LineTo(base2.X, base2.Y),
        }, theme.CardStrokeColorDefault, 1);
    }

    // WinUI TextControlThemePadding / TextControlThemeMinHeight（原 TextFieldNode 内置几何，拆分后归壳层）。
    private static readonly Thickness TextFieldPadding = new(10, 5, 6, 6);
    private const double TextFieldMinHeight = 32;

    [Composable]
    public static Element TextBox_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, TextStyle style = default,
        bool enabled = true, bool singleLine = true,
        Action? onDone = null, bool squareBottomCorners = false)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new TextBoxSlot(interaction));
        // 滚动状态归壳持有：纯输入 EditableText 只消费偏移，壳据此挂滚动条
        // （单行永不显示、多行按需竖条；无壳直用 EditableText 时节点内部自持）。
        var scrollState = ctx.UseMemo(() => new ScrollState());

        return BuildTextControlShell(
            slot, scrollState, value, onValueChange, placeholder, style,
            enabled, singleLine, masked: false, onDone, squareBottomCorners,
            trailing: null, BuildEditMenuItems(slot, passwordOnly: false, enabled));
    }

    /// <summary>文本控件共用壳组装（TextBox/PasswordBox 共用）：边框槽 + 圆角裁剪 + 内边距、
    /// 纯输入 <see cref="EditableText"/>、占位符、多行滚动条与右键菜单挂载。
    /// 形态差异（掩码、尾随钮、菜单项集）由调用方传入，本件不感知明文/密码概念。
    /// <paramref name="trailing"/> 非空时输入行包 Row（尾随元素恒在：密码框空值传零宽占位保结构恒定）。</summary>
    internal static Element BuildTextControlShell(
        TextBoxSlot slot, ScrollState scrollState,
        string value, Action<string> onValueChange, string? placeholder,
        TextStyle style, bool enabled, bool singleLine, bool masked,
        Action? onDone, bool squareBottomCorners,
        Element? trailing, IReadOnlyList<Element> menuItems)
    {
        slot.Enabled = enabled;
        if (slot.SquareBottomCorners != squareBottomCorners)
        {
            slot.SquareBottomCorners = squareBottomCorners;
            // 角半径变了必须失效绘制（仅改字段不重绘会留住上次的直角/圆角填充缓存）。
            slot.Host?.InvalidateDraw();
        }

        var theme = ThemeAmbient.Current;
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);

        var input = new EditableText
        {
            Value = value,
            OnValueChange = onValueChange,
            Style = effectiveStyle,
            Enabled = enabled,
            SingleLine = singleLine,
            Password = masked,
            OnDone = onDone,
            InteractionSource = slot.Interaction.Source,
            ScrollState = scrollState,
        };

        Element content = input;
        if (trailing is not null)
        {
            // 输入槽占满剩余宽（Weight 1）：显示钮恒贴最右侧（WinUI RevealButton 右内边距布局），不跟文本走位。
            var inputSlot = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { input }}.Weight(1);
            content = new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { inputSlot, trailing }};
        }

        var childList = new List<Element> { content };
        if (value.Length == 0 && placeholder is not null)
        {
            Element placeholderElement = new Text { Value = placeholder, Style = effectiveStyle.WithColor(theme.TextFillColorSecondary) };
            if (singleLine)
            {
                // 单行占位纵向居中：与输入文本同心（TextInputNode 单行在内容区居中绘制行盒，
                // 裸 Text 顶对齐会比输入行高出约 (内容高−行高)/2，截图即因此显得不居中）。
                // 多行占位贴首行顶（模板口径），不居中。
                placeholderElement = new Box {
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Children = new Element[] { placeholderElement } };
            }

            childList.Add(placeholderElement);
        }

        // 滚动条（WinUI TextBox 口径）：单行模式永不显示（横向溢出仅内部滚动跟随光标）；
        // 多行模式按需显示右侧竖滚动条（Auto 空时折叠、覆盖式压边不占位）。
        if (!singleLine)
        {
            var scrollbar = new Scrollbar(
                scrollState, ScrollOrientation.Vertical, 12, null, null, ScrollbarVisibility.Auto);
            childList.Add(scrollbar.AlignRight());
        }

        // 内容裁剪到边框圆角内（溢出文本/滚动条不画出框外，与边框绘制同半径口径）。
        var shellCorner = squareBottomCorners
            ? new CornerRadius(UiTheme.ControlCornerRadius, UiTheme.ControlCornerRadius, 0, 0)
            : CornerRadius.All(UiTheme.ControlCornerRadius);
        Element shell = new Box {
            // Stretch 排列：输入子层填满内容区（bounds 为整框、空白处点击亦聚焦），量测仍取自然尺寸；
            // 文本纵向居中由 TextInputNode 内部承担（拉高时居中、空文本亦占一行命中区）。
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new PointerHandlerElement((pointerEvent, pass, size) =>
                {
                    // 边框/内边距区点击转发（整框可点，对照 WinUI 模板整控件命中）：落在内容区内由
                    // 输入节点自己处理（不在此重复落点，避免点击链双计）；区外转发落点并就近钳制。
                    // 主键判定用按下标记（右键按下时 Pressed 为假、只带 Secondary 位）。
                    if (pass != PointerEventPass.Main ||
                        pointerEvent.Type != PointerEventType.Press ||
                        pointerEvent.Changes.Count == 0 ||
                        !pointerEvent.Changes[0].Pressed)
                    {
                        return;
                    }

                    var change = pointerEvent.Changes[0];
                    var innerX = change.Position.X - TextFieldPadding.Left;
                    var innerY = change.Position.Y - TextFieldPadding.Top;
                    var contentWidth = Math.Max(0, size.Width - TextFieldPadding.Left - TextFieldPadding.Right);
                    var contentHeight = Math.Max(0, size.Height - TextFieldPadding.Top - TextFieldPadding.Bottom);
                    if (innerX >= 0 && innerY >= 0 && innerX < contentWidth && innerY < contentHeight)
                        return;

                    var input = FindInputNode(slot.Host);
                    if (input is null || !input.Enabled)
                        return;

                    input.OnPointerPress(new Point(
                        Math.Clamp(innerX, 0, contentWidth),
                        Math.Clamp(innerY, 0, contentHeight)));
                    change.Consume();
                }))
                .Then(new ClipElement(radius: shellCorner))
                .Then(new MinSizeElement(null, TextFieldMinHeight))
                .Then(new PaddingElement(TextFieldPadding)),
            Children = childList.ToArray()};

        // 右键菜单附加到壳本身（无包装层；菜单项集由调用方按形态构建）。
        return shell.ContextMenu(menuItems, enabled);
    }

    /// <summary>编辑右键菜单项构建：动作经壳宿主子树找到纯输入节点执行（菜单点击时节点必已绘制挂载）。
    /// passwordOnly 时仅粘贴/全选（PasswordBox 口径，剪切/复制在结构上不存在）；否则剪切/复制/粘贴/全选。</summary>
    internal static Element[] BuildEditMenuItems(TextBoxSlot slot, bool passwordOnly, bool enabled)
    {
        Element Item(string text, string? shortcut, Action action) =>
            new DropdownMenuItem(action, enabled,
                Children: new Element[] { new Text { Value = text } }, ShortcutText: shortcut);

        if (passwordOnly)
        {
            return new Element[]
            {
                Item("粘贴", "Ctrl+V", () => { _ = FindInputNode(slot.Host)?.PasteAsync(); }),
                Item("全选", "Ctrl+A", () => FindInputNode(slot.Host)?.SelectAll()),
            };
        }

        return new Element[]
        {
            Item("剪切", "Ctrl+X", () => FindInputNode(slot.Host)?.CutSelection()),
            Item("复制", "Ctrl+C", () => FindInputNode(slot.Host)?.CopySelection()),
            Item("粘贴", "Ctrl+V", () => { _ = FindInputNode(slot.Host)?.PasteAsync(); }),
            Item("全选", "Ctrl+A", () => FindInputNode(slot.Host)?.SelectAll()),
        };
    }

    /// <summary>在壳子树中找纯输入节点（深搜；显钮行等包装层不影响）。</summary>
    static TextInputNode? FindInputNode(Node? root)
    {
        if (root is null)
            return null;

        if (root is TextInputNode input)
            return input;

        foreach (var child in root.Children)
        {
            if (FindInputNode(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>样式壳槽位：交互源跨渲染稳定，边框绘制读其快照（聚焦/悬停/禁用）。</summary>
    internal sealed class TextBoxSlot
    {
        internal TextBoxSlot(InteractionState interaction) => Interaction = interaction;

        internal InteractionState Interaction { get; }

        internal bool Enabled { get; set; } = true;

        /// <summary>底角直角（AutoSuggestBox 展开与建议面板拼成整块时，由组装层置位）。</summary>
        internal bool SquareBottomCorners { get; set; }

        /// <summary>绘制宿主节点（状态变化时失效绘制用，绘制期回填）。</summary>
        internal Node? Host { get; set; }

        internal void Draw(DrawScope scope)
        {
            Host = scope.Node;
            // 边框/底色/聚焦下边：自原 TextFieldNode chrome 绘制逐条移植（WinUI TextBox 模板令牌）。
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = SquareBottomCorners
                ? new CornerRadius(UiTheme.ControlCornerRadius, UiTheme.ControlCornerRadius, 0, 0)
                : CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);
            // TextControl 状态底（perf2026）：常态 Default / 悬停 Secondary / 聚焦 InputActive / 禁用 Disabled。
            var fill = !Enabled ? theme.ControlFillColorDisabled
                : state.Focused ? theme.ControlFillColorInputActive
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, fill);
            scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);
            if (state.Focused && Enabled)
            {
                // 聚焦底边加粗为 Accent（对照 WinUI BorderElement：同一圆角边框、聚焦只加厚底边 2px，
                // 底边随圆角弧收尾）：裁底部 2px 条 + 内缩圆角路径描边随弧收尾，弧段自然跟随底角；
                // 方角拼接态底半径为 0，条带内底边贯通贴边。
                var accentRadius = new CornerRadius(
                    Math.Max(0, radius.TopLeft - 1),
                    Math.Max(0, radius.TopRight - 1),
                    Math.Max(0, radius.BottomRight - 1),
                    Math.Max(0, radius.BottomLeft - 1));
                scope.PushClip(
                    new Rect(bounds.X, bounds.Bottom - 2, bounds.Width, 2),
                    CornerRadius.Zero);
                try
                {
                    scope.Stroke(bounds.Inflate(Thickness.All(-1)), accentRadius, theme.AccentFillColorDefault, 2);
                }
                finally
                {
                    scope.Pop();
                }
            }
        }
    }

    [Composable]
    public static Element TitleBar_Render(
        RenderContext ctx, string? title = null, string? subtitle = null,
        Element? icon = null, Element? headerContent = null,
        bool isBackButtonVisible = false, bool isBackEnabled = true, Action? onBackRequested = null,
        bool isPaneToggleButtonVisible = false, bool isPaneToggleEnabled = true, Action? onPaneToggleRequested = null,
        bool showCaptionButtons = false, Action? onMinimize = null, Action? onMaximize = null,
        Action? onClose = null, double height = 48, bool enabled = true)
    {
        var theme = ThemeAmbient.Current;
        // 标题栏按钮的交互态无条件登记（钩子纪律），未显示时闲置。
        var paneToggleInteraction = ctx.UseInteraction();
        var minInteraction = ctx.UseInteraction();
        var maxInteraction = ctx.UseInteraction();
        var closeInteraction = ctx.UseInteraction();

        Element CaptionButton(string glyph, Action? action, bool isClose, InteractionState interaction)
        {
            return new Box {
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        var state = interaction.Source.CaptureState(theme, enabled);
                        // 标题栏按钮底：常态透明；悬停灰、关闭悬停系统红 #E81123 / 按下 #F1707A（WinUI 模板口径）。
                        if (enabled && state.Pressed)
                        {
                            scope.Fill(bounds, CornerRadius.Zero,
                                isClose ? Color.FromRgb(241, 112, 122) : theme.SubtleFillColorTertiary);
                        }
                        else if (enabled && state.Hovered)
                        {
                            scope.Fill(bounds, CornerRadius.Zero,
                                isClose ? Color.FromRgb(232, 17, 35) : theme.SubtleFillColorSecondary);
                        }
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            action?.Invoke();
                    }) { Enabled = enabled, InteractionSource = interaction.Source })
                    .Then(new SizeElement(46, height)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = glyph,
                        Style = LocalTextStyle.Current with
                        {
                            FontSize = 11,
                            Color = theme.TextFillColorPrimary,
                        },
                    },
                }};
        }

        var children = new List<Element>();

        if (isBackButtonVisible)
        {
            // 返回钮：宽 40（TitleBarBackButtonWidth）、Margin 2、纵向拉伸满栏高（模板口径）。
            children.Add(new Box {
                Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(2, 2, 2, 2))),
                Children = new Element[]
                {
                    new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .Then(new ClickableElement(() =>
                            {
                                if (enabled && isBackEnabled)
                                    onBackRequested?.Invoke();
                            }) { Enabled = enabled && isBackEnabled })
                            .Then(new SizeElement(40, height - 4)),
                        Children = new Element[]
                        {
                            new Icon(IconImages.NavBack16, 16,
                                enabled && isBackEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                                enabled && isBackEnabled),
                        }},
                }});
        }

        if (isPaneToggleButtonVisible)
        {
            // 窗格切换钮：宽 40（TitleBarPaneToggleButtonWidth）、Margin 2、纵向拉伸满栏高。
            children.Add(new Box {
                Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(2, 2, 2, 2))),
                Children = new Element[]
                {
                    new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty
                            .Then(new CustomDrawElement(null, scope =>
                            {
                                var bounds = scope.SpaceBounds;
                                var state = paneToggleInteraction.Source.CaptureState(theme, enabled && isPaneToggleEnabled);
                                if (enabled && isPaneToggleEnabled && state.Pressed)
                                    scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorTertiary);
                                else if (enabled && isPaneToggleEnabled && state.Hovered)
                                    scope.Fill(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.SubtleFillColorSecondary);
                                if (state.KeyboardFocused)
                                    scope.Stroke(bounds, CornerRadius.All(UiTheme.ControlCornerRadius), theme.FocusStrokeColorOuter, 1);
                            }))
                            .Then(new ClickableElement(() =>
                            {
                                if (enabled && isPaneToggleEnabled)
                                    onPaneToggleRequested?.Invoke();
                            }) { Enabled = enabled && isPaneToggleEnabled, InteractionSource = paneToggleInteraction.Source })
                            .Then(new FocusableElement(existingNode: paneToggleInteraction.Focusable))
                            .Then(new KeyActivateElement(() =>
                            {
                                if (enabled && isPaneToggleEnabled)
                                    onPaneToggleRequested?.Invoke();
                            }) { Enabled = enabled && isPaneToggleEnabled })
                            .Then(new SizeElement(40, height - 4)),
                        Children = new Element[]
                        {
                            new Icon(IconImages.NavHamburger16, 16,
                                enabled && isPaneToggleEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                                enabled && isPaneToggleEnabled),
                        }},
                }});
        }

        if (icon is not null)
            children.Add(icon);

        if (title is not null || subtitle is not null)
        {
            var textChildren = new List<Element>();
            if (!string.IsNullOrEmpty(title))
            {
                textChildren.Add(new Text
                {
                    Value = title,
                    Style = LocalTextStyle.Current with
                    {
                        Weight = FontWeight.SemiBold,
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                });
            }

            if (!string.IsNullOrEmpty(subtitle))
            {
                textChildren.Add(new Text
                {
                    Value = subtitle,
                    Style = LocalTextStyle.Current with
                    {
                        FontSize = 12,
                        Color = enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled,
                    },
                });
            }

            children.Add(new Column {
                Spacing = 1,
                Children = textChildren});
        }

        children.Add(new Spacer());

        if (headerContent is not null)
            children.Add(headerContent);

        if (showCaptionButtons)
        {
            children.Add(CaptionButton("─", onMinimize, isClose: false, minInteraction));
            children.Add(CaptionButton("▢", onMaximize, isClose: false, maxInteraction));
            children.Add(CaptionButton("✕", onClose, isClose: true, closeInteraction));
        }

        return new Row {
            Spacing = 8,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new MinSizeElement(null, height))
                .Then(new PaddingElement(new Thickness(12, 0, 0, 0))),
            Children = children};
    }

    /// <summary>开关三件套的槽位状态（ToggleState 本体 + 绘制委托 + 宿主节点）。</summary>
    private sealed class ToggleSlot
    {
        public required ToggleState State { get; init; }
        public Node? Host { get; set; }
        public Action<DrawScope> Draw { get; set; } = _ => { };
        public Action<DrawScope> RadioDotDraw { get; set; } = _ => { };
        public Action<DrawScope> PressedDotDraw { get; set; } = _ => { };
        public Action<DrawScope> CheckDraw { get; set; } = _ => { };
        public Action<DrawScope> DashDraw { get; set; } = _ => { };
        public Action Activate { get; set; } = () => { };
    }

    [Composable]
    public static Element Toggle_Render(
        RenderContext ctx, ToggleKind toggleKind, bool isChecked, bool indeterminate,
        bool enabled, Action<bool>? onCheckedChange)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() =>
        {
            var state = new ToggleState(toggleKind, isChecked, indeterminate, enabled, ctx.FrameClock, interaction.Source);
            var s = new ToggleSlot { State = state };
            s.Draw = scope =>
            {
                s.Host = scope.Node;
                state.SyncInteraction();
                state.Draw(scope);
            };
            s.RadioDotDraw = state.DrawRadioDot;
            s.PressedDotDraw = state.DrawPressedDot;
            s.CheckDraw = state.DrawCheckGlyph;
            s.DashDraw = state.DrawIndeterminateDash;
            s.Activate = () => ToggleControl.Activate(state);
            state.InvalidateDraw = () => s.Host?.InvalidateDraw();
            return s;
        });
        var state = slot.State;
        state.Kind = toggleKind;
        state.Checked = isChecked;
        state.Indeterminate = indeterminate;
        state.Enabled = enabled;
        state.OnCheckedChange = onCheckedChange;
        state.RefreshState();

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, ToggleControl.Role(toggleKind));
        semantics.Set(
            SemanticsProperties.ToggleableState,
            ToggleControl.State(toggleKind, isChecked, indeterminate));

        return new Box {
            Modifier = new SizeElement(ToggleControl.Width(toggleKind), ToggleControl.Height(toggleKind))
                .CustomDraw(state, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(interaction.Source))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = state })
                .Then(new FocusRingElement { Source = interaction.Source }),
            Children = toggleKind switch
            {
                ToggleKind.RadioButton => new Element[] { RadioDot(slot), PressedDot(slot) },
                ToggleKind.Checkbox => new Element[] { CheckGlyph(slot), Dash(slot) },
                _ => Array.Empty<Element>(),
            }};
    }

    static Container RadioDot(ToggleSlot slot)
    {
        var state = slot.State;
        var glyphSpec = state.GlyphFast ? ToggleState.GlyphFastSpec : ToggleState.GlyphNormalSpec;
        var scale = state.GlyphScaleTarget;
        return new Box {
            Modifier = new OffsetElement(new Point(4, 4)),
            Children = new Element[]
            {
                new Box {
                    Modifier = new VisualPropertiesElement(
                            scaleX: scale, scaleY: scale,
                            scaleXTransition: glyphSpec, scaleYTransition: glyphSpec,
                            translationXTransition: glyphSpec, translationYTransition: glyphSpec,
                            opacity: state.DotOpacityTarget,
                            opacityTransition: ToggleState.DotFadeSpec)
                        .Then(new CustomDrawElement(state, slot.RadioDotDraw))
                        .Then(new SizeElement(12, 12))},
            }};
    }

    static Container PressedDot(ToggleSlot slot)
    {
        var state = slot.State;
        var scale = state.PressedDotScaleTarget;
        return new Box {
            Modifier = new OffsetElement(new Point(5, 5)),
            Children = new Element[]
            {
                new Box {
                    Modifier = new VisualPropertiesElement(
                            scaleX: scale, scaleY: scale,
                            scaleXTransition: ToggleState.PressedGlyphSpec,
                            scaleYTransition: ToggleState.PressedGlyphSpec,
                            translationXTransition: ToggleState.PressedGlyphSpec,
                            translationYTransition: ToggleState.PressedGlyphSpec)
                        .Then(new CustomDrawElement(state, slot.PressedDotDraw))
                        .Then(new SizeElement(10, 10))},
            }};
    }

    static Container CheckGlyph(ToggleSlot slot)
    {
        var state = slot.State;
        return new Box {
            Modifier = new VisualPropertiesElement(
                    opacity: state.CheckOpacityTarget,
                    opacityTransition: ToggleState.CheckFadeSpec)
                .Then(new CustomDrawElement(state, slot.CheckDraw))
                .Then(new SizeElement(20, 20))};
    }

    static Container Dash(ToggleSlot slot)
    {
        var state = slot.State;
        return new Box {
            Modifier = new VisualPropertiesElement(opacity: state.DashOpacityTarget)
                .Then(new CustomDrawElement(state, slot.DashDraw))
                .Then(new SizeElement(20, 20))};
    }

    [Composable]
    public static Element UniformGrid_Render(
        RenderContext ctx, IReadOnlyList<Element> children,
        int columns = 0, int rows = 0, double spacing = 0,
        double? width = null, double? height = null)
    {
        _ = ctx;
        var count = children.Count;
        var cols = columns > 0 ? columns
            : count > 0 ? (int)Math.Ceiling(Math.Sqrt(count))
            : 1;
        var rowCount = rows > 0 ? rows
            : count > 0 ? (int)Math.Ceiling(count / (double)cols)
            : 1;

        var colTracks = new GridTrack[cols];
        for (var c = 0; c < cols; c++)
            colTracks[c] = GridTrack.Star(1);
        var rowTracks = new GridTrack[rowCount];
        for (var r = 0; r < rowCount; r++)
            rowTracks[r] = GridTrack.Star(1);

        var cells = new List<Element>(count);
        for (var i = 0; i < count; i++)
        {
            var row = i / cols;
            var col = i % cols;
            cells.Add(new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Modifier = new GridCellElement(row: row, column: col),
                Children = new Element[] { children[i] }});
        }

        Modifier modifier = Modifier.Empty;
        if (width is not null || height is not null)
            modifier = modifier.Then(new SizeElement(width, height));

        return new Grid {
            ColumnDefinitions = colTracks,
            RowDefinitions = rowTracks,
            RowSpacing = spacing,
            ColumnSpacing = spacing,
            Modifier = modifier,
            Children = cells};
    }

    private static readonly Thickness ButtonPadding = new(11, 5, 11, 6);
    private const double ButtonMinHeight = 32;

    /// <summary>新 Button 的槽位状态（弹窗默认按钮解析与键盘激活用）。</summary>
    internal sealed class ButtonState
    {
        public required Focusable Focusable { get; init; }
        public Action Activate { get; set; } = () => { };
        public bool Enabled { get; set; }
        public bool IsDefault { get; set; }
    }

    [Composable]
    public static Element Button_Render(
        RenderContext ctx, ButtonVariant variant, Action? onClick,
        bool enabled, bool isDefault, IReadOnlyList<Element> children)
    {
        var interaction = ctx.UseInteraction();
        var state = ctx.UseMemo(() => new ButtonState { Focusable = interaction.Focusable });
        state.Enabled = enabled;
        state.IsDefault = isDefault;
        state.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Box {
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .CustomDraw(state, scope => DrawButton(scope, variant, enabled, isDefault, interaction.Source))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() => state.Activate()) { Enabled = enabled, Holder = state })
                .Then(new MinSizeElement(null, ButtonMinHeight))
                .Then(new PaddingElement(ButtonPadding)),
            Children = children};
    }

    static void DrawButton(
        DrawScope scope, ButtonVariant variant, bool enabled, bool isDefault, InteractionSource source)
    {
        var theme = ThemeAmbient.Current;
        var state = source.CaptureState(theme, enabled);
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        if (ResolveButtonBackground(variant, state) is { } background)
            scope.Fill(bounds, radius, background);

        if (ResolveButtonBorder(variant, state) is { } border)
            scope.Stroke(bounds, radius, border, 1);

        if (isDefault)
        {
            var inner = bounds.Deflate(new Thickness(2, 2, 2, 2));
            scope.Stroke(
                inner,
                CornerRadius.All(Math.Max(0, UiTheme.ControlCornerRadius - 2)),
                theme.AccentFillColorDefault,
                1);
        }

        if (state.KeyboardFocused)
        {
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }
    }

    static Color? ResolveButtonBackground(ButtonVariant variant, VisualState state)
    {
        var theme = state.Theme;
        var hovered = state.Enabled && state.Hovered;
        var pressed = state.Enabled && state.Pressed;
        if (!state.Enabled)
        {
            return variant switch
            {
                ButtonVariant.Filled => theme.AccentFillColorDisabled,
                ButtonVariant.Outlined => theme.ControlFillColorDisabled,
                _ => null,
            };
        }

        return variant switch
        {
            ButtonVariant.Filled => pressed ? theme.AccentFillColorTertiary
                : hovered ? theme.AccentFillColorSecondary
                : theme.AccentFillColorDefault,
            ButtonVariant.Outlined => pressed ? theme.ControlFillColorTertiary
                : hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault,
            _ => pressed ? theme.SubtleFillColorTertiary
                : hovered ? theme.SubtleFillColorSecondary
                : null,
        };
    }

    static Color? ResolveButtonBorder(ButtonVariant variant, VisualState state)
    {
        var theme = state.Theme;
        var pressed = state.Enabled && state.Pressed;
        return variant switch
        {
            ButtonVariant.Filled => pressed || !state.Enabled ? null : theme.ControlStrokeColorOnAccentDefault,
            ButtonVariant.Outlined => theme.ControlStrokeColorDefault,
            _ => null,
        };
    }

    [Composable]
    public static Element TextStyleProvider_Render(
        RenderContext ctx, TextStyle style, IReadOnlyList<Element> children)
    {
        _ = ctx;
        return new TextStyleScope { Style = style, Children = children };
    }
}
