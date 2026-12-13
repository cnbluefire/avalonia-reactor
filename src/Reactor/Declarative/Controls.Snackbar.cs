using System;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>轻提示条（函数组件）：行消息 + 操作钮 + 关闭钮，到时自动请求关闭（帧时钟仅作延时源）。</summary>
public static partial class Controls
{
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
            return new Container { Layout = LayoutKind.Box };

        var theme = ThemeAmbient.Current;

        var children = new System.Collections.Generic.List<Element>
        {
            new Text
            {
                Value = message,
                Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
            },
            new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
        };

        if (actionText is not null)
        {
            children.Add(new Controls.Button(
                ButtonVariant.Text,
                () =>
                {
                    if (enabled)
                    {
                        onActionClick?.Invoke();
                        onDismissRequest?.Invoke();
                    }
                },
                enabled, false,
                new Element[]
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
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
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
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new DropShadowElement(CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.SolidBackgroundFillColorSecondary))
                .Then(new MinSizeElement(null, 48))
                .Then(new PaddingElement(new Thickness(16, 8, 8, 8))),
            Children = children,
        };
    }
}
