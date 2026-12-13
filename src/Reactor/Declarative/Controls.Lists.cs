using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>列表项（函数组件）：选中底色 + 左侧强调条（ListView 形）或纯底色（ListBox 形）。</summary>
public static partial class Controls
{
    private sealed class ListItemSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Selected { get; set; }
        public bool Plain { get; set; }
        public bool Enabled { get; set; } = true;
        public Action? Activate { get; set; }

        public void Draw(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var state = Interaction.Source.CaptureState(theme, Enabled);

            // 模板（ListViewItem perf2026）：底内缩 5,2、圆角 4；状态色 Selected/SelectedPressed=SubtleSecondary、
            // SelectedPointerOver=Tertiary、PointerOver=Secondary、Pressed=Tertiary。选中指示器为左侧胶囊
            // （3×16、圆角 1.5、强调色居中），按下时纵向缩至 0.625（Presenter 的 167ms 动画瞬时近似，同 ComboBoxItem）。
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

            if (!Plain && Selected)
            {
                var pillHeight = state.Pressed ? 16 * 0.625 : 16;
                var pill = new Rect(
                    fillBounds.X,
                    fillBounds.Y + (fillBounds.Height - pillHeight) / 2,
                    3,
                    pillHeight);
                scope.Fill(pill, CornerRadius.All(1.5),
                    Enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled);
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
        slot.Activate = () =>
        {
            if (enabled)
                onClick?.Invoke();
        };

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        semantics.Set(SemanticsProperties.Selected, selected);

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new ClickableElement(slot.Activate!) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate!) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, 40))
                .Then(new PaddingElement(new Thickness(12, 8, 12, 9))),
            Children = children ?? Array.Empty<Element>(),
        };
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
            ItemFactory = i => new Controls.ListItem(
                selectedIndex == i, enabled, plain,
                () =>
                {
                    if (enabled)
                        onSelectionChanged?.Invoke(i);
                },
                new Element[] { items[i] }),
            KeySelector = i => i,
        };

        var scrollbar = new Controls.Scrollbar(state, orientation);

        return orientation == ScrollOrientation.Vertical
            ? new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { list, scrollbar },
            }
            : new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = new Element[] { list, scrollbar },
            };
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

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new KeyHandlerElement((keyEvent, pass) =>
                    ListSelectKey(keyEvent, pass, orientation, selectedIndex, items.Count, enabled, onSelectionChanged))),
            Children = new Element[]
            {
                ListCore(state, items, selectedIndex, onSelectionChanged, enabled, orientation, plain: false),
            },
        };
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

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new KeyHandlerElement((keyEvent, pass) =>
                    ListSelectKey(keyEvent, pass, orientation, selectedIndex, items.Count, enabled, onSelectionChanged))),
            Children = new Element[]
            {
                ListCore(state, items, selectedIndex, onSelectionChanged, enabled, orientation, plain: true),
            },
        };
    }

    /// <summary>树节点数据（TreeView 用）：标题 + 可选子节点。</summary>
    public sealed record TreeItem(string Header, IReadOnlyList<TreeItem>? Children = null);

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
                ? new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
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
                        .Then(new SizeElement(20, 20)),
                }
                : new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = Modifier.Empty.Then(new SizeElement(20, 20)),
                };

            rowElements.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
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
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Column,
            Children = rowElements,
        };
    }
}
