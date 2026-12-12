using System;
using System.Collections.Generic;
using Avalonia.Headless;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// 虚拟列表快速甩动的无头端到端回归（真实 RAF 时钟 + 真实布局管线）：
/// 桌面复现为“快拖到约 31 项就停住、慢拖正常”，手动时钟单测测不出；
/// 本测试走完整 CompositionRoot 管线，断言松手后偏移继续前进。
/// </summary>
public sealed class LazyFlingHeadlessTests
{
    [Fact]
    public void FastFlick_Continues_Past_Release_Offset()
    {
        HeadlessComposition.Run(() =>
        {
            var state = new LazyListState();
            var host = new ReactorHost(new LazyComponent(state));
            var window = HeadlessComposition.Show(host.View, 360, 160);
            try
            {
                Pump(6);

                var root = host.Root!;
                var lazy = Find<LazyListNode>(root);
                var processor = ((CompositionRoot)host.View).InputProcessor;

                void Send(PointerEventType type, double x, double y, double px, double py, long ms)
                {
                    processor.Process(root, new PointerEvent(type, new[]
                    {
                        new PointerInputChange(
                            1, new Point(x, y), new Point(px, py),
                            pressed: type == PointerEventType.Press,
                            previousPressed: type != PointerEventType.Press,
                            timestampNanos: ms * 1_000_000L),
                    }));
                }

                // 快拖：8ms 一段、每段 30px（在列表视口内按下，移动越出视口——真实鼠标有捕获）
                Send(PointerEventType.Press, 50, 90, 50, 90, 1000);
                var y = 90.0;
                var py = y;
                for (var k = 1; k <= 10; k++)
                {
                    py = y;
                    y -= 30;
                    Send(PointerEventType.Move, 50, y, 50, py, 1000 + k * 8);
                }

                Send(PointerEventType.Release, 50, y, 50, py, 1096);
                var releaseOffset = state.Offset;
                var trace = new List<string> { $"release off={releaseOffset:0} first={state.FirstVisibleIndex}" };

                for (var frame = 0; frame < 90; frame++)
                {
                    Pump(1);
                    // 无头平台的渲染计时时间戳随真实时间推进（手动泵帧本身不推进时钟），
                    // 睡一小会儿让衰减飞行的时间轴走起来（等价桌面 vsync 连续帧）。
                    System.Threading.Thread.Sleep(16);
                    if (frame % 10 == 9 || !state.IsScrollInProgress)
                    {
                        trace.Add($"f{frame}:off={state.Offset:0} first={state.FirstVisibleIndex} kids={lazy.Children[0].Children.Count}");
                    }

                    if (!state.IsScrollInProgress && frame > 20)
                        break;
                }

                Pump(3);
                trace.Add($"final off={state.Offset:0} max={state.MaxValue:0} first={state.FirstVisibleIndex}");

                Assert.True(
                    state.Offset > releaseOffset + 150,
                    $"飞行应继续前进：{string.Join(" | ", trace)}");
            }
            finally
            {
                window.Close();
                host.Dispose();
            }
        });
    }

    static void Pump(int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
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

    private sealed record LazyComponent(LazyListState state) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(320, 110),
                Children = new Element[]
                {
                    new LazyListElement
                    {
                        State = state,
                        ItemCount = () => 1000,
                        ItemFactory = i => new TextElement
                        {
                            Text = $"虚拟行 {i + 1}",
                            Style = TextStyle.Default with { FontSize = 13 },
                        },
                        KeySelector = i => i,
                        BeyondBoundsItemCount = 6,
                    },
                },
            };
    }
}
