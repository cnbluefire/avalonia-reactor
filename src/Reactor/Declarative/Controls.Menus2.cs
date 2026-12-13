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

    [Composable]
    public static Element CommandBar_Render(
        RenderContext ctx, IReadOnlyList<CommandItem> primaryCommands,
        IReadOnlyList<CommandItem>? secondaryCommands = null, bool enabled = true)
    {
        var (open, setOpen) = ctx.UseState(false);
        var theme = ThemeAmbient.Current;
        var scrollState = ctx.UseMemo(() => new ScrollState());

        var children = new List<Element>(primaryCommands.Count + 2);
        foreach (var command in primaryCommands)
        {
            var captured = command;
            children.Add(new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            captured.OnClick?.Invoke();
                    }) { Enabled = enabled })
                    .Then(new MinSizeElement(56, 48))
                    .Then(new PaddingElement(new Thickness(8, 6, 8, 4))),
                Children = new Element[]
                {
                    captured.Icon ?? new Text
                    {
                        Value = captured.Label.Length > 0 ? captured.Label[..1] : "?",
                        Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
                    },
                    new Text
                    {
                        Value = captured.Label,
                        Style = LocalTextStyle.Current with
                        {
                            FontSize = 12,
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        children.Add(new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch });

        if (secondaryCommands is { Count: > 0 })
        {
            var overflow = new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            setOpen(!open);
                    }) { Enabled = enabled })
                    .Then(new MinSizeElement(40, 48)),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "⋯",
                        Style = LocalTextStyle.Current with { FontSize = 18, Color = theme.TextFillColorPrimary },
                    },
                },
            };

            var leaves = new List<Element>(secondaryCommands.Count);
            foreach (var command in secondaryCommands)
            {
                var captured = command;
                leaves.Add(new Controls.DropdownMenuItem(
                    () =>
                    {
                        captured.OnClick?.Invoke();
                        setOpen(false);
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

            children.Add(AttachSelectionPopup(overflow, scrollState, open, leaves,
                onDismissRequest: () => setOpen(false), onClosed: null));
        }

        return new Container
        {
            Layout = LayoutKind.Box,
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
                .Then(new MinSizeElement(null, 48))
                .Then(new PaddingElement(new Thickness(8, 2, 8, 4))),
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Row,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Children = children,
                },
            },
        };
    }
}
