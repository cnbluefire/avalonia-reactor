using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative;

public static partial class Controls
{
    private static readonly Thickness DropdownItemPadding = new(15, 6, 15, 7);
    private const double DropdownItemMinHeight = 32;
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
        IReadOnlyList<Element>? submenuItems = null)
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
            itemChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = new MinSizeElement(DropdownPlaceholderWidth, 16),
            });
        }

        if (leadingIcon is not null)
        {
            itemChildren.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Modifier = new MinSizeElement(DropdownPlaceholderWidth, 16),
                Children = new Element[] { leadingIcon },
            });
        }

        itemChildren.AddRange(children);

        if (shortcutText is not null || hasSubmenuVisual)
        {
            itemChildren.Add(new Container { HorizontalAlignment = HorizontalAlignment.Stretch });
            if (shortcutText is not null)
            {
                itemChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = new PaddingElement(new Thickness(24, 0, 0, 0)),
                    Children = new Element[]
                    {
                        new Text
                        {
                            Value = shortcutText,
                            Style = LocalTextStyle.Current with { FontSize = 12, Color = theme.TextFillColorSecondary },
                        },
                    },
                });
            }

            if (hasSubmenuVisual)
            {
                itemChildren.Add(new Container
                {
                    Layout = LayoutKind.Box,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = new PaddingElement(new Thickness(24, 0, 0, 0)),
                    Children = new Element[]
                    {
                        new Controls.Icon(IconImages.ChevronRight12, 12, theme.TextFillColorSecondary, enabled),
                    },
                });
            }
        }

        var item = new Container
        {
            Layout = LayoutKind.Row,
            // 最小宽须穿透到文本/快捷键：旧 DropdownMenuItemComponent 的无条件 override 落点（§6.4 核对）。
            PropagateMinConstraints = true,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty.CustomDraw(slot, slot.Draw)
                .Then(new ClickableElement(slot.Activate) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new SemanticsElement(semantics))
                .Then(new KeyActivateElement(slot.Activate) { Enabled = enabled, Holder = slot })
                .Then(new MinSizeElement(null, DropdownItemMinHeight))
                .Then(new PointerHandlerElement(slot.ItemHandler))
                .Then(new PaddingElement(DropdownItemPadding)),
            Children = itemChildren,
        };

        if (!slot.HasSubmenuContent)
            return item;

        var panel = new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 2, 0, 2),
            Modifier = new DropShadowElement(CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = submenuItems!,
        };
        var decorated = new Container
        {
            Layout = LayoutKind.Box,
            Padding = ThemeShadow.MediumExtent,
            Modifier = new VisualPropertiesElement(
                    translationXTransition: PopupAnimations.EntranceSlideSpec,
                    translationYTransition: PopupAnimations.EntranceSlideSpec)
                .Then(new PointerHandlerElement(slot.PanelHandler)),
            Children = new Element[] { panel },
        };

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
                DecorationInsets = ThemeShadow.MediumExtent,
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

    private sealed class ContextMenuSlot
    {
        public Action<bool>? SetOpen { get; set; }
        public Action<Point>? SetPoint { get; set; }
        public bool Open { get; set; }
        public bool Enabled { get; set; } = true;
        public Action<PointerEvent, PointerEventPass, Size> Handler { get; }
        public ContextMenuSlot()
        {
            Handler = (e, p, s) => OnContextMenuPointer(this, e, p, s);
        }
    }

    [Composable]
    public static Element ContextMenu_Render(
        RenderContext ctx, Element content, IReadOnlyList<Element> items,
        FlyoutPlacementMode placementMode = FlyoutPlacementMode.Top, bool enabled = true)
    {
        var slot = ctx.UseMemo(() => new ContextMenuSlot());
        var (open, setOpen) = ctx.UseState(false);
        var (point, setPoint) = ctx.UseState(Point.Zero);
        slot.SetOpen = setOpen;
        slot.SetPoint = setPoint;
        slot.Open = open;
        slot.Enabled = enabled;

        var theme = ThemeAmbient.Current;

        Element[] wrappedItems = new Element[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var hasSubmenu = items[i] switch
            {
                Controls.DropdownMenuItem generated => generated.SubmenuItems is { Count: > 0 },
                _ => false,
            };
            wrappedItems[i] = new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                PropagateMinConstraints = true,
                Modifier = new PointerHandlerElement((pointerEvent, pass, size) =>
                {
                    if (!hasSubmenu &&
                        pass == PointerEventPass.Final &&
                        pointerEvent.Type == PointerEventType.Release &&
                        pointerEvent.Buttons.HasFlag(PointerButtons.Primary))
                    {
                        setOpen(false);
                    }
                }),
                Children = new[] { items[i] },
            };
        }

        var panel = new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 2, 0, 2),
            Modifier = new DropShadowElement(CornerRadius.All(8), ThemeShadow.Medium(theme.Variant == ThemeVariant.Dark))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = wrappedItems,
        };
        var decorated = new Container
        {
            Layout = LayoutKind.Box,
            Padding = ThemeShadow.MediumExtent,
            Modifier = new VisualPropertiesElement(
                translationX: 0, translationY: 0,
                translationXTransition: PopupAnimations.EntranceSlideSpec,
                translationYTransition: PopupAnimations.EntranceSlideSpec),
            Children = new Element[] { panel },
        };

        var anchoredContent = content with
        {
            Modifier = content.Modifier.Then(new PopupAnchorElement
            {
                Content = decorated,
                IsOpen = open,
                IsLightDismissEnabled = true,
                OnDismissRequest = () => setOpen(false),
                PlacementMode = placementMode,
                AnchorPoint = point,
                DecorationInsets = ThemeShadow.MediumExtent,
                EntranceSlide = true,
            }),
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = new PointerHandlerElement(slot.Handler),
            Children = new Element[] { anchoredContent },
        };
    }

    static void OnContextMenuPointer(ContextMenuSlot slot, PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (!slot.Enabled || pass != PointerEventPass.Main)
            return;

        if (pointerEvent.Type == PointerEventType.Press &&
            pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            if (slot.Open)
                slot.SetOpen?.Invoke(false);
            return;
        }

        if (pointerEvent.Type == PointerEventType.Release &&
            pointerEvent.Buttons.HasFlag(PointerButtons.Secondary))
        {
            var point = pointerEvent.Position;
            if (point.X < 0 || point.Y < 0 || point.X >= size.Width || point.Y >= size.Height)
                return;

            slot.SetPoint?.Invoke(point);
            slot.SetOpen?.Invoke(true);
        }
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
        bool shadow = true, double? minHeight = null)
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
        if (maxWidth is not null)
            modifier = modifier.Then(new MaxSizeElement(maxWidth, null));
        return modifier.Then(new PaddingElement(padding));
    }

    // 模板通用时长：ControlFastAnimationDuration(167ms) 淡入淡出 / ControlNormalAnimationDuration(250ms)（Common_themeresources_any）。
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
        var presenter = new Container
        {
            Layout = LayoutKind.Box,
            Modifier = PanelSurface(theme, 8, new Thickness(16, 15, 16, 17))
                .Then(new TransitionElement(
                    Transition.Enter(Transition.Fade) | Transition.Exit(Transition.Fade), PopupFadeFastSpec)),
            Children = new Element[] { content },
        };
        var decorated = new Container
        {
            Layout = LayoutKind.Box,
            Padding = ThemeShadow.MediumExtent,
            Children = new Element[] { presenter },
        };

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
                DecorationInsets = ThemeShadow.MediumExtent,
            }),
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Box,
                    Modifier = new PointerHandlerElement(slot.ToggleHandler),
                    Children = new[] { anchored },
                },
            },
        };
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
                // ToolTip 无阴影无尾巴：装饰边距由内容手填为 0（窗口即面板），不沿用 Medium 边距。
                Content = new Container
                {
                    Layout = LayoutKind.Box,
                    Children = new Element[]
                    {
                        new Container
                        {
                            Layout = LayoutKind.Box,
                            // ToolTip themeresources：Padding (9,6,9,8)、MaxWidth 320、ControlCornerRadius、无阴影（模板只有 Acrylic 底+描边），
                            // 进出场 FadeIn/FadeOutThemeAnimation（167ms）。
                            Modifier = PanelSurface(
                                    theme, UiTheme.ControlCornerRadius, new Thickness(9, 6, 9, 8), maxWidth: 320, shadow: false)
                                .Then(new TransitionElement(
                                    Transition.Enter(Transition.Fade) | Transition.Exit(Transition.Fade), PopupFadeFastSpec)),
                            Children = new Element[] { new Text { Value = text } },
                        },
                    },
                },
                IsOpen = visible,
                IsLightDismissEnabled = false,
                PlacementMode = placementMode,
            }),
        };

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = new PointerHandlerElement(slot.Handler),
            Children = new Element[] { anchoredContent },
        };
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
}
