using System;
using System.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// ComboBox 选最后一项再展开：期望面板顶与选择头顶对齐（最后一项中心压头中心，
/// 面板顶 = 头中心 202 − 冻结中心 202 = 0），面板左缘与头左缘对齐（x=0）。
/// 回归：Avalonia PopupPositioner 的 CalculateAnchorRect 会把摆放点与目标 Bounds
/// 做 Intersect——点在客户区外（负坐标）时交集为空 → 锚点变 (0,0)，整窗被挪到
/// 宿主原点（x≈18+、y≈10+ 处才出现面板）。真实窗口像素扫描钉住面板左上亮边位置。
/// </summary>
public sealed class ComboBoxPopupPixelTests
{
    private sealed record Host : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (sel, setSel) = ctx.UseState(5);
            Element combo = new ComboBox(
                new[] { "苹果", "香蕉", "橙子", "葡萄", "芒果", "草莓" },
                sel, i => setSel(i));
            return new Box {
                Modifier = new PaddingElement(new Thickness(0, 186, 0, 0)),
                Children = new[] { combo }};
        }
    }

    [Fact]
    public void LastItemSelected_PanelTopLeft_AtHostOrigin()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new Host());
            // 浅色主题：面板底 #F3F3F3 与深色宿主底（约 44）可由亮度区分（finally 恢复默认深色）。
            host.Theme = UiTheme.Light();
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
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                for (var i = 0; i < 3; i++)
                    HeadlessComposition.Render(window).Dispose();

                // 选择头在 (0,186) 200x32，中心 (100,202)。
                var headerPoint = new global::Avalonia.Point(100, 202);
                window.MouseDown(headerPoint, MouseButton.Left);
                window.MouseUp(headerPoint, MouseButton.Left);

                // 等 SplitClip 展开动画（250ms，真实帧钟）播完：泵队列 + 真实睡眠。
                var deadline = DateTime.UtcNow.AddMilliseconds(700);
                while (DateTime.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Thread.Sleep(16);
                }

                using var frame = HeadlessComposition.Render(window);

                // 面板底为亮色（SolidBackgroundFillColorBase），窗口底为深色（约 44）。
                // 面板左上亮边应贴宿主原点：列 x=100 首个亮像素行 ≈0；行 y=5 首个亮像素列 ≈0。
                // 旧行为（锚点被 Intersect 吞成 (0,0)）：行≈10、列≈18。
                var firstBrightRow = -1;
                for (var y = 0; y < 60; y++)
                {
                    var p = PixelReader.Read(frame, 100, y);
                    if (p.R > 180 && p.G > 180 && p.B > 180)
                    {
                        firstBrightRow = y;
                        break;
                    }
                }

                // 诊断：左上 300x300 区亮像素包围盒（失败时看面板实际落在哪）。
                var (bbMinX, bbMinY, bbMaxX, bbMaxY) = (int.MaxValue, int.MaxValue, -1, -1);
                for (var y = 0; y < 300; y++)
                for (var x = 0; x < 300; x++)
                {
                    var p = PixelReader.Read(frame, x, y);
                    if (p.R > 180 && p.G > 180 && p.B > 180)
                    {
                        bbMinX = Math.Min(bbMinX, x);
                        bbMinY = Math.Min(bbMinY, y);
                        bbMaxX = Math.Max(bbMaxX, x);
                        bbMaxY = Math.Max(bbMaxY, y);
                    }
                }

                Assert.True(firstBrightRow >= 0 && firstBrightRow < 5,
                    $"面板顶亮边行应≈0（面板顶对齐宿主原点），实际 firstBrightRow={firstBrightRow} brightBBox=({bbMinX},{bbMinY})-({bbMaxX},{bbMaxY})");

                var firstBrightCol = -1;
                for (var x = 0; x < 60; x++)
                {
                    var p = PixelReader.Read(frame, x, 5);
                    if (p.R > 180 && p.G > 180 && p.B > 180)
                    {
                        firstBrightCol = x;
                        break;
                    }
                }

                Assert.True(firstBrightCol >= 0 && firstBrightCol < 5,
                    $"面板左亮边列应≈0（面板左缘对齐选择头左缘），实际 firstBrightCol={firstBrightCol}");
            }
            finally
            {
                window.Close();
                host.Theme = UiTheme.Dark();
            }
        });
    }
}
