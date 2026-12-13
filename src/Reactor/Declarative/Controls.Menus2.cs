using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>菜单栏数据项：顶栏项（标题 + 下拉叶子）。</summary>
public sealed record MenuBarItem(string Header, IReadOnlyList<MenuLeaf>? Items = null);

/// <summary>菜单叶子项：标题 + 点击回调 + 可选子菜单。</summary>
public sealed record MenuLeaf(string Header, Action? OnClick = null, IReadOnlyList<MenuLeaf>? Submenu = null);

/// <summary>命令项（命令栏用）：标签 + 图标元素 + 点击回调。</summary>
public sealed record CommandItem(string Label, Element? Icon = null, Action? OnClick = null);

/// <summary>菜单栏与命令栏（函数组件）：顶栏下拉菜单与主/次命令组 + 溢出菜单。</summary>
public static partial class Controls
{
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

        return new Controls.DropdownMenuItem(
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

            var header = new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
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
                },
            };

            var leaves = items[i].Items;
            Element attached = leaves is { Count: > 0 }
                ? AttachSelectionPopup(header, scrollState, isOpen,
                    BuildLeafElements(leaves, () => setOpenIndex(-1)),
                    onDismissRequest: () => setOpenIndex(-1), onClosed: null)
                : header;
            topItems.Add(attached);
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            // MenuBarItemMargin=4,4,4,4：相邻项间距 8；悬停穿透标记保证菜单打开期间顶栏仍是命中目标。
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.Then(new HoverPassThroughElement()),
            Children = topItems,
        };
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
        children.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch });
        if (content is not null)
        {
            children.Add(content);
            children.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch });
        }

        for (var i = 0; i < visibleCount; i++)
            children.Add(PrimaryCommandElement(slot, primaryCommands[i], i, enabled, theme));

        if (showOverflowButton)
        {
            var leaves = new List<Element>();
            void AddLeaf(CommandItem command)
            {
                var captured = command;
                leaves.Add(new Controls.DropdownMenuItem(
                    () =>
                    {
                        if (enabled)
                        {
                            captured.OnClick?.Invoke();
                            setOpen(false);
                        }
                    },
                    true,
                    Children: new Element[]
                    {
                        captured.Icon is null
                            ? new Text { Value = captured.Label }
                            : new Container
                            {
                                Layout = LayoutKind.Row,
                                Spacing = 8,
                                Children = new Element[]
                                {
                                    captured.Icon,
                                    new Text { Value = captured.Label },
                                },
                            },
                    }));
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

            var overflowButton = new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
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
                    new Controls.Icon(IconImages.More16, 20,
                        enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled, enabled),
                },
            };

            // 溢出呈现器：MinWidth 160 / MaxHeight 198（CommandBarOverflow* 资源），右缘对齐溢出钮（BottomEdgeAlignedRight 的镜像上方版）。
            children.Add(AttachSelectionPopup(overflowButton, scrollState, open, leaves,
                onDismissRequest: () => setOpen(false), onClosed: null,
                maxPopupHeight: 198, minPopupWidth: 160,
                placementMode: FlyoutPlacementMode.TopEdgeAlignedRight));
        }

        return new Container
        {
            Layout = LayoutKind.Box,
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
                new Container
                {
                    Layout = LayoutKind.Row,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Modifier = Modifier.Empty
                        .Then(new WidthObserverElement(width => slot.AvailableWidth.Value = width)),
                    Children = children,
                },
            },
        };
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
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                // 宽度回写（无绘制）：溢出计算的第二趟输入。
                .Then(new CustomDrawElement(null, scope =>
                {
                    if (capturedIndex < slot.ItemWidths.Length)
                        slot.ItemWidths[capturedIndex].Value = scope.SpaceBounds.Width;
                }))
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        command.OnClick?.Invoke();
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(() =>
                {
                    if (enabled)
                        command.OnClick?.Invoke();
                }) { Enabled = enabled, Holder = interaction.Source })
                .Then(new MinSizeElement(56, 48))
                .Then(new PaddingElement(new Thickness(8, 6, 8, 4))),
            Children = new Element[]
            {
                command.Icon ?? new Text
                {
                    Value = command.Label.Length > 0 ? command.Label[..1] : "?",
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
                },
                new Text
                {
                    Value = command.Label,
                    Style = LocalTextStyle.Current with
                    {
                        FontSize = 12,
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                },
            },
        };
    }
}
