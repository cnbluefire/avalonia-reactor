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
/// 嵌套拖动行程比（真实宿主）：拖拽不可滚内层（ListView 220×160、四行恰好装满）向上移动，
/// 外层页面行程必须等于手指行程。曾因追踪器用本地坐标算增量、节点被外层滚动带动后增量被吞，
/// 行程只剩一半（Core 夹具两帧间不重排故测不出，见 ScrollTests 对应帧间重排用例）。
/// </summary>
public sealed class NestedDragHandoffTests
{
    private static readonly ScrollState OuterState = new();

    [Fact]
    public void Drag_OverNonScrollableListView_OuterTravelMatchesFingerTravel()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new ProbeHost());
            var window = HeadlessComposition.Show(host.View, 500, 400);
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }

                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }

                RenderFrames(3);
                Assert.Equal(0, OuterState.Offset);

                var start = new global::Avalonia.Point(170, 147);
                window.MouseMove(start);
                window.MouseDown(start, MouseButton.Left);
                RenderFrames(2);

                // 上拖 100px：5 步 × 20px，每步渲染让布局/量测跟上（拟真手拖，帧间内层节点位置漂移）。
                for (var k = 1; k <= 5; k++)
                {
                    window.MouseMove(new global::Avalonia.Point(170, 147 - 20 * k));
                    RenderFrames(3);
                }

                var traveled = OuterState.Offset;
                window.MouseUp(new global::Avalonia.Point(170, 47), MouseButton.Left);
                RenderFrames(3);

                Assert.True(traveled > 80,
                    $"拖拽 100px 后外层行程应 ≈100（修复前 60），实际 {traveled}（外层 max={OuterState.MaxValue}）");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed record ProbeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (sel, setSel) = ctx.UseState(0);
            var filler = new System.Collections.Generic.List<Element>();
            for (var i = 0; i < 20; i++)
                filler.Add(new Text { Value = $"页填充 {i}" });

            var pageColumn = new Column {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Children = new Element[]
                {
                    new Text { Value = "标题" },
                    new Box {
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Modifier = Modifier.Empty
                            .Then(new ClipElement(radius: new CornerRadius(8, 8, 0, 0)))
                            .Then(new BackgroundElement(new Color(255, 249, 249, 249)))
                            .Then(new PaddingElement(new Thickness(24, 24, 24, 24))),
                        Children = new Element[]
                        {
                            new ListView(new Element[]
                            {
                                new Text { Value = "行甲" },
                                new Text { Value = "行乙" },
                                new Text { Value = "行丙" },
                                new Text { Value = "行丁" },
                            }, sel, i => setSel(i)).Size(220, 160),
                        }},
                    new Column { Children = filler },
                }};
            return new Scroll {
                State = OuterState,
                Children = new Element[] { pageColumn.Padding(new Thickness(36, 24, 36, 36)) },
            }.FillMax();
        }
    }
}
