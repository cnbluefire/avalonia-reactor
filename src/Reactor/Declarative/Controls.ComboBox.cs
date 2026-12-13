using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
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
        var panelBody = new Container
        {
            Layout = LayoutKind.Box,
            PropagateMinConstraints = true,
            Modifier = panelModifier,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    PropagateMinConstraints = true,
                    Padding = new Thickness(0, 4, 0, 4),
                    Modifier = new KeyHandlerElement(slot.PanelKeyHandler)
                        .Then(new ComboBoxPanelWidthPinElement(pinWidth)),
                    Children = new Element[] { lazy },
                },
            },
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            PropagateMinConstraints = true,
            Padding = ThemeShadow.MediumExtent,
            Modifier = slot.SplitState is not null
                ? new CustomDrawElement(slot.SplitState, slot.SplitState.SyncClip)
                    .Then(new ClipElement(radius: CornerRadius.All(8 + ThemeShadow.MediumExtent.Left)))
                    .Then(new TransitionElement(Transition.Exit(Transition.Fade), ComboBoxExitFadeSpec))
                : Modifier.Empty,
            Children = new Element[] { panelBody },
        };
    }

    static Element ItemElement(ComboBoxSlot slot, int index, IReadOnlyList<string> displayOptions, TextStyle style)
    {
        var option = displayOptions[index];
        return new Controls.ComboBoxItem(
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

        var chevron = new Container
        {
            Layout = LayoutKind.Box,
            Modifier = new CustomDrawElement(slot, slot.ChevronDraw)
                .Then(new SizeElement(12, 12)),
        };
        var spacer = new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        // 无选中项时显示占位符（模板 PlaceholderTextBlock：ComboBoxPlaceHolderForeground = TextFillColorSecondary）。
        var textStyle = slot.SelectedIndex >= 0 && slot.SelectedIndex < slot.Options.Count || style.Color.A != 0
            ? style
            : style with { Color = ThemeAmbient.Current.TextFillColorSecondary };

        var row = new Container
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new Text { Value = slot.DisplayTextNow, Style = textStyle },
                spacer,
                chevron,
            },
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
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
            Children = new Element[] { row },
        };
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

        var field = new TextInput
        {
            Value = slot.CurrentText,
            OnValueChange = slot.EditTextHandler,
            Enabled = slot.Enabled,
            Style = style,
            SingleLine = true,
            OnDone = slot.SubmitHandler,
        };
        var fieldBox = new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            // 原字段节点内边距（10,5,6,6）改由盒 PaddingElement 供应，纯输入节点本身零内边距；
            // 不用容器 Padding 属性（其策略包装会遮蔽 RowLayout 对本盒 Stretch 的判定）。
            Modifier = new PaddingElement(new Thickness(10, 5, 6, 6)),
            Children = new Element[] { field },
        };
        var chevron = new Container
        {
            Layout = LayoutKind.Box,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new ClickableElement(slot.Toggle) { Enabled = slot.Enabled }
                .Then(new CustomDrawElement(slot, slot.EditableChevronDraw))
                .Then(new SizeElement(26, null)),
        };
        var row = new Container
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { fieldBox, chevron },
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new KeyHandlerElement(slot.EditableAnchorKeyHandler)
                .Then(new SemanticsElement(semantics))
                .Then(new ComboBoxPopupModifierElement(slot.Bridge))
                .Then(anchor)
                .Then(new SizeElement(slot.Width > 0 ? slot.Width : 200, null))
                .Then(new MinSizeElement(null, 32))
                .Then(new ComboBoxEditableShellElement(slot.Enabled))
                .Then(new PaddingElement(new Thickness(12, 0, 0, 0))),
            Children = new Element[] { row },
        };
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
}
