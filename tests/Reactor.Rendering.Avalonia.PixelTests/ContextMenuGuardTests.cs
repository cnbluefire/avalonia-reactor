using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// 右键菜单宿主守卫端到端（Win32/WinUI 口径，M77 后续）：菜单开着时——
/// 左键点元素：关菜单 + 吞事件（元素不激活）；右键按下：关旧菜单但放行派发；
/// 右键松手才开新菜单。走真实 headless 窗口 + 真实呈现器叠层路径。
/// </summary>
public sealed class ContextMenuGuardTests
{
    [Fact]
    public void OutsideGuards_LeftSwallows_RightForwards()
    {
        HeadlessComposition.Run(() =>
        {
            var counter = 0;
            var guardHost = new GuardHost(() => counter++);
            var host = new ReactorHost(guardHost);
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Content = host.View,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();

            // 宿主不画 Avalonia 默认焦点装饰框（整窗一圈选中框）：显式置空模板。
            var surface = (CompositionRoot)host.View;
            Assert.True(surface.IsSet(global::Avalonia.Controls.Control.FocusAdornerProperty));
            Assert.Null(surface.FocusAdorner);
            try
            {
                var root = host.Root!;
                var popup = FindPopupAnchor(root);
                var contentRoot = popup.ContentRoot!;

                void PumpUntil(Func<bool> condition)
                {
                    for (var attempt = 0; attempt < 30 && !condition(); attempt++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Dispatcher.UIThread.RunJobs();
                    }
                }

                // 先让窗口完成首趟布局再注入鼠标（未排列的树命不中）。
                PumpUntil(() => root.Size.Width > 0 && root.Size.Height > 0);

                // 右键完整手势（按下+弹起）开菜单。
                window.MouseDown(new global::Avalonia.Point(60, 40), MouseButton.Right);
                window.MouseUp(new global::Avalonia.Point(60, 40), MouseButton.Right);
                PumpUntil(() => contentRoot.Children.Count == 1);
                Assert.Single(contentRoot.Children);

                // 左键点计数元素：菜单关闭且事件被吞（计数不增）。
                window.MouseDown(new global::Avalonia.Point(50, 125), MouseButton.Left);
                window.MouseUp(new global::Avalonia.Point(50, 125), MouseButton.Left);
                PumpUntil(() => contentRoot.Children.Count == 0);
                Assert.Empty(contentRoot.Children);
                Assert.Equal(0, counter);

                // 再次右键完整手势开菜单。
                window.MouseDown(new global::Avalonia.Point(60, 40), MouseButton.Right);
                window.MouseUp(new global::Avalonia.Point(60, 40), MouseButton.Right);
                PumpUntil(() => contentRoot.Children.Count == 1);
                Assert.Single(contentRoot.Children);

                // 菜单开着（轻Dismiss 开启）：底层计数元素不合成悬停。
                window.MouseMove(new global::Avalonia.Point(50, 125));
                PumpUntil(() => guardHost.CounterSource.IsHovered);
                Assert.False(guardHost.CounterSource.IsHovered);

                // 右键按下（仅按下）：旧菜单立即消失，且按下被放行到元素。
                // 按下点须在盒子内且不落在已开菜单面板上（面板自 (60,40) 向下展开，取其左上未遮区）。
                window.MouseDown(new global::Avalonia.Point(20, 15), MouseButton.Right);
                PumpUntil(() => contentRoot.Children.Count == 0);
                Assert.Empty(contentRoot.Children);

                // 右键松手：新菜单出现。
                window.MouseUp(new global::Avalonia.Point(30, 20), MouseButton.Right);
                PumpUntil(() => contentRoot.Children.Count == 1);
                Assert.Single(contentRoot.Children);
                Assert.Equal(0, counter);

                // 左键点计数元素：菜单关闭且被吞（计数不增）；关后悬停恢复。
                window.MouseDown(new global::Avalonia.Point(50, 125), MouseButton.Left);
                window.MouseUp(new global::Avalonia.Point(50, 125), MouseButton.Left);
                PumpUntil(() => contentRoot.Children.Count == 0);
                Assert.Empty(contentRoot.Children);
                Assert.Equal(0, counter);

                window.MouseMove(new global::Avalonia.Point(50, 125));
                PumpUntil(() => guardHost.CounterSource.IsHovered);
                Assert.True(guardHost.CounterSource.IsHovered);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>开窗后 Avalonia 键盘焦点落到弹窗内容宿主（ReactorHost 的弹窗根），关窗后回到主宿主根：
    /// 独立弹窗窗不激活时若无人聚焦，键盘事件根本进不了 Core（对话框按钮按 Tab/Enter 无反应）。</summary>
    [Fact]
    public void PopupOpen_Focuses_PopupContentRoot_AndClose_ReturnsToHost()
    {
        HeadlessComposition.Run(() =>
        {
            var guardHost = new GuardHost(() => { });
            var host = new ReactorHost(guardHost);
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Content = host.View,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                var surface = (CompositionRoot)host.View;
                var root = host.Root!;
                var popup = FindPopupAnchor(root);
                var contentRoot = popup.ContentRoot!;

                void PumpUntil(Func<bool> condition)
                {
                    for (var attempt = 0; attempt < 30 && !condition(); attempt++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Dispatcher.UIThread.RunJobs();
                    }
                }

                PumpUntil(() => root.Size.Width > 0 && root.Size.Height > 0);

                CompositionRoot? PopupSurface() =>
                    window.GetVisualDescendants().OfType<CompositionRoot>()
                        .FirstOrDefault(static candidate => candidate.IsPopupContentRoot);

                // 右键完整手势开菜单。
                window.MouseDown(new global::Avalonia.Point(60, 40), MouseButton.Right);
                window.MouseUp(new global::Avalonia.Point(60, 40), MouseButton.Right);
                PumpUntil(() => contentRoot.Children.Count == 1);
                Assert.Single(contentRoot.Children);

                var popupSurface = PopupSurface();
                Assert.NotNull(popupSurface);
                PumpUntil(() => popupSurface!.IsFocused);
                Assert.True(popupSurface!.IsFocused);
                Assert.False(surface.IsFocused);

                // 左键点外关闭：焦点回主宿主根（后续键盘仍直达框架）。
                window.MouseDown(new global::Avalonia.Point(50, 125), MouseButton.Left);
                window.MouseUp(new global::Avalonia.Point(50, 125), MouseButton.Left);
                PumpUntil(() => contentRoot.Children.Count == 0);
                Assert.Empty(contentRoot.Children);
                PumpUntil(() => surface.IsFocused);
                Assert.True(surface.IsFocused);
            }
            finally
            {
                window.Close();
            }
        });
    }

    static PopupAnchorModifierNode FindPopupAnchor(Node node)
    {
        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } found)
            return found;

        foreach (var child in node.Children)
        {
            try { return FindPopupAnchor(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 PopupAnchorModifierNode。");
    }

    private sealed record GuardHost(Action onCounter) : Element
    {
        /// <summary>计数元素的悬停源（守卫断言用）。</summary>
        public readonly InteractionSource CounterSource = new();
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    ctx.ContextMenu(
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Modifier = new SizeElement(200, 100),
                            Children = new Element[] { new TextElement { Text = "box" } },
                        },
                        new Element[]
                        {
                            ctx.DropdownMenuItem(() => { }, content: new TextElement { Text = "甲" }),
                        }),
                    new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new SizeElement(100, 50)
                            .Then(new ClickableElement(onCounter) { InteractionSource = CounterSource }),
                        Children = new Element[] { new TextElement { Text = "counter" } },
                    },
                },
            };
    }
}
