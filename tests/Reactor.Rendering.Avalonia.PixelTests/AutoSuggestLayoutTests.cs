using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>AutoSuggestBox 建议面板布局回归（真实字体量测）：展开后面板高 = 各行高之和 + 上下内边距，
/// 行与行紧密排列（无均匀拉伸/多余间距），面板宽恒等于输入框宽，且每行沾满面板内宽（面板宽 − 左右内边距）。</summary>
public sealed class AutoSuggestLayoutTests
{
    [Fact]
    public void PanelItems_ArePackedWithoutDistribution()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new ProbeHost());
            var window = new Window
            {
                Width = 500,
                Height = 500,
                Content = host.View,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;

                void PumpUntil(Func<bool> condition)
                {
                    for (var attempt = 0; attempt < 60 && !condition(); attempt++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Dispatcher.UIThread.RunJobs();
                    }
                }

                PumpUntil(() => root.Size.Width > 0);
                var input = Find<TextInputNode>(root);
                var midY = input.Position.Y + input.Size.Height / 2;
                window.MouseDown(new global::Avalonia.Point(input.Position.X + 20, midY), MouseButton.Left);
                window.MouseUp(new global::Avalonia.Point(input.Position.X + 20, midY), MouseButton.Left);
                PumpUntil(() => input.IsFocused);
                window.KeyTextInput("butt");
                PumpUntil(() => FindPopupAnchor(root).ContentRoot!.Children.Count == 1);

                var anchor = FindPopupAnchor(root);
                var decorated = anchor.ContentRoot!.Children[0];
                var panel = decorated.Children[0];
                var column = panel.Children[0].Children[0];

                // 面板宽 = 输入框宽（WinUI put_Width(ActualWidth)）。
                Assert.Equal(anchor.Host!.Size.Width, panel.Size.Width, 1);

                // 行紧密排列：每行顶边 = 前一行底边（面板内边距 4 起排）。
                var expectedTop = panel.Bounds.Y + 4;
                var sum = 0.0;
                foreach (var row in column.Children)
                {
                    Assert.Equal(expectedTop, row.Bounds.Y, 1);
                    Assert.Equal(panel.Bounds.X + 4, row.Bounds.X, 1);
                    // 行沾满面板内宽（此前 Scroll FillCrossAxis=false 时行只按最宽项宽、右边留空）。
                    Assert.Equal(panel.Bounds.Width - 8, row.Bounds.Width, 1);
                    expectedTop += row.Bounds.Height;
                    sum += row.Bounds.Height;
                }

                Assert.Equal(sum + 8, panel.Bounds.Height, 1);
            }
            finally
            {
                window.Close();
            }
        });
    }

    static T Find<T>(Node node) where T : Node
    {
        if (node is T match)
            return match;

        foreach (var child in node.Children)
        {
            try
            {
                return Find<T>(child);
            }
            catch (InvalidOperationException)
            {
            }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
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

    private sealed record ProbeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (query, setQuery) = ctx.UseState("");
            return new Controls.AutoSuggestBox(
                query, setQuery,
                new[]
                {
                    // 过滤词 "butt" 后最宽项（DropDownButton / SplitButton）仍窄于面板宽 320：
                    // 行宽断言只有在「行按最宽项排列」的旧行为下才会失败（长项折行撑满会掩盖该 bug）。
                    "Button", "HyperlinkButton / Hyperlink", "ToggleButton / RepeatButton",
                    "DropDownButton / SplitButton", "IconButton", "TextBlock",
                },
                Width: 320);
        }
    }
}
