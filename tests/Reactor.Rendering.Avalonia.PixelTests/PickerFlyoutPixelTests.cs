using System;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// DatePicker 飞层展开动画：呈现器层动画裁剪须连背景/阴影一同裁剪——动画首帧面板
/// 裁剪窗外区域应透出宿主底色（黑），播完恢复面板底色（亮）。
/// </summary>
public sealed class PickerFlyoutPixelTests
{
    private sealed record Host : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            var (selected, setSelected) = ctx.UseState<DateOnly?>(new DateOnly(2026, 12, 15));
            return new DatePicker(selected, open, () => setOpen(!open), date =>
                {
                    setSelected(date);
                    setOpen(false);
                },
                Today: new DateOnly(2026, 12, 10),
                Placeholder: "选择日期");
        }
    }

    private static DateTimeFlyoutPanelNode? FindPanel(Node node)
    {
        if (node is DateTimeFlyoutPanelNode panel)
            return panel;
        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { ContentRoot: { } contentRoot })
        {
            var found = FindPanel(contentRoot);
            if (found is not null)
                return found;
        }

        foreach (var child in node.Children)
        {
            var found = FindPanel(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    [Fact]
    public void Flyout_OpenFirstFrame_BackgroundClippedToBand()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new Host());
            var window = new global::Avalonia.Controls.Window {
                Width = 700,
                Height = 520,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                RenderFrames(3);

                // 点选择头打开飞层（头在左上 296x32）。
                var headerPoint = new global::Avalonia.Point(150, 16);
                window.MouseDown(headerPoint, MouseButton.Left);
                window.MouseUp(headerPoint, MouseButton.Left);

                // 首帧（动画刚启动）：面板底部区域（带中心下方 250px）应在裁剪窗外 → 透出窗口黑底。
                using (var firstFrame = HeadlessComposition.Render(window))
                {
                    var panel = FindPanel(root);
                    Assert.NotNull(panel);
                    var px = (int)(panel!.Position.X + 20);
                    var py = (int)(panel.Position.Y + 250);
                    var p = PixelReader.Read(firstFrame, px, py);
                    // 宿主底色为深灰（约 44），面板底色为亮色（>200）：阈值 80 足以区分“被裁透出底色”与“面板底色可见”。
                    Assert.True(p.R < 80 && p.G < 80 && p.B < 80,
                        $"动画首帧面板底部应被裁掉透出宿主底色，像素=({p.R},{p.G},{p.B}) @({px},{py}) panelPos={panel.Position} size={panel.ArrangedSize}");
                    firstFrame.Dispose();
                }

                // 注：动画由真实帧钟驱动（250ms），headless 瞬时连帧内播不完，
                // 静止态外观由 Declarative 尺寸断言 + Gallery 截图覆盖，此处只钉首帧裁剪。
            }
            finally
            {
                window.Close();
            }
        });
    }
}
