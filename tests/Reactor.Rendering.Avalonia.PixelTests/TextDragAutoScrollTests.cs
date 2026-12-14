using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>拖选自动滚动端到端（真实 headless 窗口 + 真实 Avalonia 派发链）：
/// 指针按住拖出文本框右缘并静止时，视口须自动滚动把光标带进视口（此前仅在单元直调路径验证）。</summary>
public sealed class TextDragAutoScrollTests
{
    [Fact]
    public void DragBeyondRightEdge_AutoScrollsWhilePointerHeld()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new DragHost());
            var window = new Window
            {
                Width = 500,
                Height = 120,
                Content = host.View,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                var input = Find<TextInputNode>(root);

                void PumpUntil(Func<bool> condition)
                {
                    for (var attempt = 0; attempt < 60 && !condition(); attempt++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Dispatcher.UIThread.RunJobs();
                    }
                }

                PumpUntil(() => root.Size.Width > 0 && input.Size.Width > 0);
                Assert.True(input.Size.Width > 0, "input not laid out");

                var midY = input.Position.Y + input.Size.Height / 2;
                window.MouseDown(new global::Avalonia.Point(input.Position.X + 30, midY), MouseButton.Left);

                // 拖出右缘并保持静止（不再发任何指针事件）：视口须逐帧跟随滚动。
                window.MouseMove(new global::Avalonia.Point(input.Position.X + input.Size.Width + 150, midY));

                PumpUntil(() => input.ActiveScrollX > 0);
                Assert.True(input.ActiveScrollX > 0, "viewport did not auto-scroll while pointer held beyond edge");

                PumpUntil(() => input.CaretOffset == 100);
                Assert.Equal(100, input.CaretOffset);
                var caret = input.GetCaretRectInRoot();
                // 光标在文末时其矩形左缘恰贴视口右缘（1.5 宽，光晕半宽在界外由裁剪处理）。
                Assert.True(
                    caret.X >= input.Position.X && caret.X <= input.Position.X + input.Size.Width + 1,
                    $"caret {caret} outside viewport");

                window.MouseUp(
                    new global::Avalonia.Point(input.Position.X + input.Size.Width + 150, midY), MouseButton.Left);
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

    private sealed record DragHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(new string('a', 100));
            return new global::Reactor.Declarative.Controls.TextBox(value, setValue).Size(220, 32);
        }
    }
}
