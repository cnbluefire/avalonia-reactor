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
/// AnimatedClip 必须裁剪子视觉内容（不止自身绘制）：组合层里只有 Clip 节点会为子树建
/// ClipToBounds 容器，单独的 PushClipOp 只裁自身 ops。构造 296x283 白底盒 + AnimatedClip
/// 固定进度 0.25（裁剪窗高 111、轴 121、窗界 y≈65..177），三行黑字分别位于窗外上（y≈40）、
/// 窗内（y≈120）、窗外下（y≈200）：窗外两行应完全看不到（被子视觉裁剪容器裁掉），
/// 窗内行应可见。回归：AnimatedClip 未继承 Clip 时窗外行文字仍会画出来。
/// </summary>
public sealed class AnimatedClipDescendantPixelTests
{
    private sealed record Host : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var progress = ctx.UseMemo(() =>
                new Animatable<float, AnimationVector1D>(0.25f, TwoWayConverters.Float));
            var textStyle = TextStyle.Default with
            {
                FontSize = 20,
                Color = Color.FromRgb(0, 0, 0),
            };

            Element Row(string value) => new Box {
                VerticalContentAlignment = VerticalAlignment.Center,
                Modifier = new SizeElement(null, 80),
                Children = new Element[]
                {
                    new Text { Value = value, Style = textStyle },
                }};

            return new Box {
                Modifier = new AnimatedClipElement(
                        progress, centerFromTop: 121, minHeight: 40, radius: CornerRadius.All(4))
                    .Then(new SizeElement(296, 283))
                    .Then(new BackgroundElement(Color.FromRgb(255, 255, 255))),
                Children = new Element[]
                {
                    new Column { Children = new Element[] { Row("TOPMARKER"), Row("MIDMARKER"), Row("BTMMARKER") } },
                }};
        }
    }

    private static int CountDarkPixels(global::Avalonia.Media.Imaging.WriteableBitmap frame, int x0, int x1, int y0, int y1)
    {
        var count = 0;
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var p = PixelReader.Read(frame, x, y);
            if (p.R < 60 && p.G < 60 && p.B < 60)
                count++;
        }
        return count;
    }

    [Fact]
    public void AnimatedClip_ClipsDescendantContent()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new Host());
            // 窗底白色：深色像素只可能来自黑字本身（窗外黑区不会被误计为文字）。
            var window = new global::Avalonia.Controls.Window {
                Width = 700,
                Height = 520,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(255, 255, 255)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                for (var i = 0; i < 3; i++)
                    HeadlessComposition.Render(window).Dispose();

                using var frame = HeadlessComposition.Render(window);

                // 窗内行（MIDMARKER，中心 y≈120）必须可见：先证文字真的画了。
                var mid = CountDarkPixels(frame, 5, 290, 90, 150);
                Assert.True(mid > 20, $"窗内行文字应可见（深色像素 {mid}）");

                // 窗外上行（TOPMARKER，中心 y≈40；裁剪窗顶 65.5）与窗外下行
                //（BTMMARKER，中心 y≈200；裁剪窗底 176.5）必须被裁掉（无深色像素）。
                var top = CountDarkPixels(frame, 5, 290, 10, 60);
                Assert.Equal(0, top);
                var bottom = CountDarkPixels(frame, 5, 290, 185, 235);
                Assert.Equal(0, bottom);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
