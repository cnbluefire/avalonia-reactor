using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>导航项数据（对应 WinUI <c>NavigationViewItem</c>）：标签 + Tag + 图标 + 内容 + 子项（组）。
/// Tag 为空时以 Label 作选择键。IsHeader 为 true 时是分组头（Label 空为分隔线）。</summary>
public sealed record NavigationItem(
    string Label,
    string? Tag = null,
    Element? Icon = null,
    Element? Content = null,
    IReadOnlyList<NavigationItem>? Children = null,
    bool IsHeader = false,
    bool IsEnabled = true)
{
    /// <summary>有效选择键（Tag 缺省回落 Label）。</summary>
    public string EffectiveTag => Tag ?? Label;
}

/// <summary>导航窗格显示模式（对应 WinUI <c>NavigationViewPaneDisplayMode</c>；Left 家族 + Auto）。</summary>
public enum NavigationViewPaneDisplayMode
{
    /// <summary>左侧展开窗格（DisplayMode=Expanded）。</summary>
    Left,

    /// <summary>左侧紧凑窗格（DisplayMode=Compact：48 图标列，开时覆盖）。</summary>
    LeftCompact,

    /// <summary>左侧极简（DisplayMode=Minimal：无常驻窗格，头行只留切换钮，开时覆盖）。</summary>
    LeftMinimal,

    /// <summary>顶部窗格（本实现未提供，请求即抛异常）。</summary>
    Top,

    /// <summary>顶部紧凑（本实现未提供，请求即抛异常）。</summary>
    TopCompact,

    /// <summary>按宽自动（≥展开阈值 Expanded；&lt;紧凑阈值 Minimal；其间 Compact）。</summary>
    Auto,
}

/// <summary>导航视图（函数组件，对应 WinUI <c>NavigationView</c> 左窗格家族）：
/// 窗格头行（返回/切换/标题/窗格头）+ 检索行（AutoSuggestBox 或紧凑检索钮）+ 窗格自定义内容 +
/// 菜单项滚动区（组头/分隔/可展开组）+ 窗格脚 + 脚项/设置项；内容卡片（LayerFill + 左上圆角 + 左上边框）。
/// 选择受控（SelectedTag），OnItemInvoked 为用户单击（回显安全的导航入口，同 microsoft-ui-reactor Gallery 外壳用法）。</summary>
public static partial class Controls
{
    /// <summary>内置设置项的保留 Tag（isSettingsVisible 时脚部生成）。</summary>
    public const string NavigationViewSettingsTag = "__settings";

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
            ? new NavigationItem(settingsItemLabel ?? "Settings", Tag: NavigationViewSettingsTag,
                Icon: new Controls.Icon(IconImages.NavSettings16, 16, theme.TextFillColorPrimary, true))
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

            var rowChildren = new List<Element>();

            // 选中指示条占位（常驻 3 宽槽防标签跳动；选中时才涂强调色，矩形圆角 2，视觉右移 4 到底色左缘）。
            rowChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new ClipElement(radius: CornerRadius.All(2)))
                    .Then(new BackgroundElement(selected
                        ? theme.AccentFillColorDefault
                        : theme.SubtleFillColorTransparent))
                    .Then(new OffsetElement(new Point(4, 0)))
                    .Then(new SizeElement(3, 16)),
            });

            if (expandedStyle)
            {
                if (item.Icon is not null || hasChildren || depth == 0)
                {
                    rowChildren.Add(new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Modifier = Modifier.Empty.Then(new SizeElement(40, 16)),
                        Children = new Element[] { NavIcon(item) },
                    });
                }

                rowChildren.Add(new Text
                {
                    Value = item.Label,
                    Style = LocalTextStyle.Current with
                    {
                        Color = itemEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                });
                rowChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                });
                if (hasChildren)
                {
                    // 对照 WinUI 模板：chevron 居中于 40 宽槽、槽右缘负边距 -14（ExpandChevronMargin 0,0,-14,0）；
                    // 字形用细 chevron E76C/E70D（12px 画幅），禁用 EDDA 粗箭头。
                    rowChildren.Add(new Container
                    {
                        Layout = LayoutKind.Box,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        Modifier = Modifier.Empty
                            .Then(new OffsetElement(new Point(14, 0)))
                            .Then(new SizeElement(40, null)),
                        Children = new Element[]
                        {
                            new Controls.Icon(
                                isExpandedGroup ? IconImages.ChevronDown12 : IconImages.ChevronRight12,
                                12, theme.TextFillColorSecondary, enabled),
                        },
                    });
                }
            }
            else
            {
                rowChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty.Then(new SizeElement(40, 16)),
                    Children = new Element[] { NavIcon(item) },
                });
            }

            var inner = new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(depth * 36, 0, 8, 0),
                Children = rowChildren,
            };

            var boxChildren = new List<Element> { inner };

            Element row = new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                // 纵向拉满本行（MinHeight 36）：内层 Row 按自身量测高顶对齐时指示条/图标/文本贴顶非居中。
                VerticalAlignment = VerticalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(drawState, drawState.Draw))
                    .Then(new ClickableElement(OnRowActivate) { Enabled = itemEnabled, InteractionSource = drawState.Interaction.Source })
                    .Then(new FocusableElement(existingNode: drawState.Interaction.Focusable))
                    .Then(new KeyActivateElement(OnRowActivate) { Enabled = itemEnabled, Holder = drawState })
                    .Then(new MinSizeElement(null, 36)),
                Children = boxChildren,
            };

            if (hasChildren && !expandedStyle && !inFlyout)
            {
                var flyoutChildren = new List<Element>();
                foreach (var child in item.Children!)
                    flyoutChildren.Add(BuildItem(child, key + "/" + child.EffectiveTag, 0, inFlyout: true));

                var panel = new Container
                {
                    Layout = LayoutKind.Column,
                    Modifier = Modifier.Empty
                        .Then(new DropShadowElement(
                            CornerRadius.All(8),
                            ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark)))
                        .Then(new ClipElement(radius: CornerRadius.All(8)))
                        .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                        .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                        .Then(new PaddingElement(new Thickness(0, 2, 0, 2))),
                    Children = flyoutChildren,
                };
                var decorated = new Container
                {
                    Layout = LayoutKind.Box,
                    Padding = ThemeShadow.MediumExtent,
                    Children = new Element[] { panel },
                };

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

            return new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = result,
            };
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
                        new Container
                        {
                            Layout = LayoutKind.Box,
                            Modifier = Modifier.Empty
                                .Then(new BackgroundElement(theme.DividerStrokeColorDefault))
                                .Then(new SizeElement(null, 1)),
                            Children = Array.Empty<Element>(),
                        },
                    };
                }

                return new List<Element>
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        Padding = new Thickness(16, 8, 16, 6),
                        Children = new Element[]
                        {
                            new Text
                            {
                                Value = item.Label,
                                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                            },
                        },
                    },
                };
            }

            var built = BuildItem(item, key, depth, inFlyout);
            // BuildItem 已含展开子行（Column 包裹），集合口径直接取之。
            return new List<Element> { built };
        }

        Element ToggleButtonCell()
        {
            var interaction = slot.For("__toggle");
            return new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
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
                    new Controls.Icon(IconImages.NavHamburger16, 16,
                        enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled, enabled),
                },
            };
        }

        Element? BackButtonCell()
        {
            if (!isBackButtonVisible)
                return null;

            return new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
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
                    new Controls.Icon(IconImages.NavBack16, 16,
                        enabled && isBackEnabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        enabled && isBackEnabled),
                },
            };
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
                headerRow.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(4, 2, 4, 2))),
                    Children = new Element[] { ToggleButtonCell() },
                });
            }

            if (paneExpandedStyle && !string.IsNullOrEmpty(paneTitle))
            {
                headerRow.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    Padding = new Thickness(8, 4, 0, 0),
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
                    },
                });
            }

            headerRow.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            });
            if (paneExpandedStyle && paneHeader is not null)
                headerRow.Add(paneHeader);

            paneChildren.Add(new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = Modifier.Empty.Then(new MinSizeElement(null, 40)),
                Children = headerRow,
            });

            // 检索行：展开式 ASB（边距 16）/ 紧凑式检索钮（点击开窗格）。
            if (paneExpandedStyle && autoSuggestBox is not null)
            {
                paneChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Modifier = Modifier.Empty
                        .Then(new MinSizeElement(null, 40))
                        .Then(new PaddingElement(new Thickness(16, 0, 16, 8))),
                    Children = new Element[] { autoSuggestBox },
                });
            }
            else if (!paneExpandedStyle && autoSuggestBox is not null)
            {
                paneChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty
                        .Then(new ClickableElement(() =>
                        {
                            if (enabled)
                                onPaneOpenChanged?.Invoke(true);
                        }) { Enabled = enabled })
                        .Then(new SizeElement(48, 40)),
                    Children = new Element[]
                    {
                        new Controls.Icon(IconImages.NavSearch16, 16, theme.TextFillColorPrimary, enabled),
                    },
                });
            }

            if (paneExpandedStyle && paneCustomContent is not null)
                paneChildren.Add(paneCustomContent);

            var menuRows = new List<Element>();
            for (var i = 0; i < menuItems.Count; i++)
                menuRows.AddRange(BuildItemRows(menuItems[i], "/" + menuItems[i].EffectiveTag, 0, inFlyout: false));

            var itemsColumn = new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Modifier = Modifier.Empty.Then(new KeyHandlerElement(OnNavKey)),
                Children = menuRows,
            };
            paneChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = slot.MenuScroll,
                        Children = new Element[] { itemsColumn },
                    },
                },
            });

            if (paneFooter is not null)
            {
                paneChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    Padding = new Thickness(0, 0, 0, 4),
                    Children = new Element[] { paneFooter },
                });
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
                paneChildren.Add(new Container
                {
                    Layout = LayoutKind.Column,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Children = footerRows,
                });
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

            return new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(0, 3, 0, 4),
                Modifier = paneModifier
                    .Then(new SizeElement(
                        paneExpandedStyle ? openPaneLength : compactPaneLength, null)),
                Children = paneChildren,
            };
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
                    minimalHeader.Add(new Container
                    {
                        Layout = LayoutKind.Box,
                        Modifier = Modifier.Empty.Then(new PaddingElement(new Thickness(4, 2, 4, 2))),
                        Children = new Element[] { ToggleButtonCell() },
                    });
                }

                if (!string.IsNullOrEmpty(paneTitle))
                {
                    minimalHeader.Add(new Container
                    {
                        Layout = LayoutKind.Box,
                        Padding = new Thickness(8, 4, 0, 0),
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
                        },
                    });
                }

                minimalHeader.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch,
                });
                if (paneHeader is not null)
                    minimalHeader.Add(paneHeader);

                cardChildren.Add(new Container
                {
                    Layout = LayoutKind.Row,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = Modifier.Empty.Then(new MinSizeElement(null, 40)),
                    Children = minimalHeader,
                });
            }

            if (header is not null)
            {
                cardChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = mode == NavDisplayMode.Minimal
                        ? new Thickness(56, 6, 24, 8)
                        : new Thickness(24, 16, 24, 8),
                    Children = new Element[] { header },
                });
            }

            cardChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = content is not null
                    ? new Element[] { content }
                    : Array.Empty<Element>(),
            });

            var radius = mode == NavDisplayMode.Minimal
                ? CornerRadius.Zero
                : new CornerRadius(8, 0, 0, 0);

            return new Container
            {
                Layout = LayoutKind.Column,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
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
                Children = cardChildren,
            };
        }

        Element root;
        if (mode == NavDisplayMode.Expanded)
        {
            root = isPaneOpen
                ? new Container
                {
                    Layout = LayoutKind.Row,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Children = new Element[] { BuildPane(paneExpandedStyle: true), BuildContentCard() },
                }
                : BuildContentCard();
        }
        else if (mode == NavDisplayMode.Compact && !isPaneOpen)
        {
            root = new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = new Element[] { BuildPane(paneExpandedStyle: false), BuildContentCard() },
            };
        }
        else if (mode == NavDisplayMode.Minimal && !isPaneOpen)
        {
            root = BuildContentCard();
        }
        else
        {
            // 覆盖形态（Compact/Minimal 开窗格）：内容 + 轻Dismiss 背板 + 窗格覆盖（阴影）。
            var overlayChildren = new List<Element> { BuildContentCard() };
            overlayChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            onPaneOpenChanged?.Invoke(false);
                    }) { Enabled = enabled }),
            });
            var pane = BuildPane(paneExpandedStyle: true);
            pane = pane with
            {
                Modifier = pane.Modifier.Then(new DropShadowElement(
                    CornerRadius.Zero,
                    ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark))),
            };
            // 单子左对齐包裹：根 Box 的 Stretch 排列只拉宽包裹层，窗格本体按期望宽（320）排列，
            // 底色/阴影矩形随窗格本体收口（BoxLayout 按容器对齐排列全部子项的既定语义）。
            overlayChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { pane },
            });
            root = new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = overlayChildren,
            };
        }

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new WidthObserverElement(width => slot.Width.Value = width)),
            Children = new Element[] { root },
        };
    }
}
