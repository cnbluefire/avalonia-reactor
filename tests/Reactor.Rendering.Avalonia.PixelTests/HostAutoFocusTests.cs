using System;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// 宿主自动聚焦（无显式 Avalonia 焦点时）：窗口无明确焦点目标时 ReactorHost 的视图自己拿 Avalonia 焦点，
/// 使直接嵌窗与混排子组件两种形态下键盘事件一开始就进 Core；已有明确 Avalonia 焦点时不抢。
/// </summary>
public sealed class HostAutoFocusTests
{
    static void PumpUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 30 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void PumpJobs(int count = 5)
    {
        for (var attempt = 0; attempt < count; attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void DirectWindowContent_AutoFocusesHost_WhenNothingFocused()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new SimpleHost());
            var window = new Window { Width = 400, Height = 200, Content = host.View };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                var surface = (CompositionRoot)host.View;
                PumpUntil(() => surface.IsFocused);
                Assert.True(surface.IsFocused);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void AvaloniaChild_Embedding_AutoFocusesHost_WhenNothingFocused()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new SimpleHost());
            var panel = new StackPanel();
            panel.Children.Add(new global::Avalonia.Controls.Button { Content = "Ava" });
            panel.Children.Add(host.View);
            var window = new Window { Width = 400, Height = 300, Content = panel };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                var surface = (CompositionRoot)host.View;
                PumpUntil(() => surface.IsFocused);
                Assert.True(surface.IsFocused);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ExplicitAvaloniaFocus_IsNotStolen_WhenHostInsertedLater()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new SimpleHost());
            var button = new global::Avalonia.Controls.Button { Content = "Ava" };
            var panel = new StackPanel();
            panel.Children.Add(button);
            var window = new Window { Width = 400, Height = 300, Content = panel };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                Assert.True(button.Focus());
                Assert.True(button.IsFocused);

                // 明确焦点已在 Avalonia 控件上时插入宿主：宿主不抢。
                panel.Children.Add(host.View);
                PumpJobs();
                Assert.True(button.IsFocused);
                Assert.False(((CompositionRoot)host.View).IsFocused);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed record SimpleHost : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Box,
                Children = new Element[] { new TextElement { Text = "hi" } },
            }.Size(200, 50);
    }
}
