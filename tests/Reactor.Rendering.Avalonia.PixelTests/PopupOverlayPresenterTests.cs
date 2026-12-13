using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// 真实呈现器窗口内叠层路径与假呈现器同场景对照（M75）：headless 无原生弹窗窗实现，
/// 建窗失败回退叠层（窗口模式细节由 Demo 手工冒烟补充）。断言与 FakePopupPresenterTests
/// 同口径：开窗延后到投递执行、显示前量测、摆放贴锚点下沿、两阶段关闭、OnClosed 恰一次。
/// </summary>
public sealed class PopupOverlayPresenterTests
{
    [Fact]
    public void Overlay_Open_Is_Deferred_Then_Placed_Below_Anchor_And_Closes_After_Exit()
    {
        HeadlessComposition.Run(() =>
        {
            var mod = new PopupAnchorModifierNode();
            var closed = 0;
            mod.State.OnClosed = () => closed++;
            var content = new ContainerNode(new FixedSize(80, 40));
            mod.ContentRoot.Add(content);
            var anchor = new ContainerNode(new FixedSize(50, 20));
            anchor.Modifiers.Add(mod);
            var root = new ContainerNode(new BoxLayout());
            root.Add(anchor);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            var presenter = new AvaloniaPopupPresenter(control, new AvaloniaTextShaper());
            control.PopupPresenterOverride = presenter;
            control.SetRoot(root);

            // 无主题窗口没有 VisualLayerManager/PopupOverlayLayer，叠层回退无处落脚（真实应用走 Fluent 模板）。
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = control,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                // 布局趟已同步呈现器（开窗延后、显示前量测已发生），投递未跑前尚未真开。
                Assert.False(presenter.IsOpenFor(mod));
                Assert.Equal(new Size(80, 40), mod.ContentRoot.Size);

                // 确定性泵送到开窗（投递/布局帧序不依赖单次 Render 的帧捕获时机）。
                // headless 无原生弹窗实现：CreatePopup 为 null 时 Popup 直接落 OverlayPopupHost，
                // 不进异常回退分支——故不断言 OverlayFallback 标志，只断言已开与摆放。
                for (var attempt = 0; attempt < 20 && !presenter.IsOpenFor(mod); attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }

                using var frame = HeadlessComposition.Render(window);

                Assert.True(presenter.IsOpenFor(mod));
                var rect = presenter.PlacementRectFor(mod)!.Value;
                Assert.Equal(0, rect.X);
                Assert.Equal(20, rect.Y);

                // 退场保留段（节点仍在内容树上置 Exiting）：同步不得真关、不触发 OnClosed。
                content.Exiting = true;
                presenter.SyncPopup(mod);
                Dispatcher.UIThread.RunJobs();
                Assert.True(presenter.IsOpenFor(mod));
                Assert.Equal(0, closed);

                // 退场播完摘除：真关且 OnClosed 恰一次；重复同步不再触发。
                content.Exiting = false;
                mod.ContentRoot.Children.Remove(content);
                presenter.SyncPopup(mod);
                Dispatcher.UIThread.RunJobs();
                Assert.False(presenter.IsOpenFor(mod));
                Assert.Equal(1, closed);

                presenter.SyncPopup(mod);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, closed);
            }
            finally
            {
                presenter.ClosePopup(mod);
                window.Close();
            }
        });
    }

    /// <summary>
    /// 入场滑动 delta 翻面回归：首同步在下方摆放写入 −50，开窗前锚点移至下沿使开窗同步
    /// 翻面上方、字段改写为 +50。修复前字段改写不触发绘制失效、绑定器滞留 −50，
    /// 等待循环永不命中而放弃，面板卡在偏移处空白；修复后偏移写入带失效、
    /// 等待循环以实时字段为靶（或放弃恢复归零），字段终点必须为 0。
    /// </summary>
    [Fact]
    public void Overlay_Slide_DeltaFlip_Recovers_To_Zero()
    {
        HeadlessComposition.Run(() =>
        {
            var mod = new PopupAnchorModifierNode();
            mod.State.EntranceSlide = true;
            var visualProps = new VisualProperties
            {
                TranslationYTransition = PopupAnimations.EntranceSlideSpec,
            };
            var decorated = new ContainerNode(new FixedSize(80, 40));
            decorated.Modifiers.Add(visualProps);
            mod.ContentRoot.Add(decorated);
            var anchor = new ContainerNode(new FixedSize(50, 20));
            anchor.Modifiers.Add(mod);
            var root = new ContainerNode(new BoxLayout());
            root.Add(anchor);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            var presenter = new AvaloniaPopupPresenter(control, new AvaloniaTextShaper());
            control.PopupPresenterOverride = presenter;
            control.SetRoot(root);

            // 窗与屏幕同尺寸：手工 Place 的坐标即屏幕坐标（锚移至 (0,1060) 贴屏幕下沿触发翻面，
            // 与窗界出界关闭守卫（锚在窗内恒可见）口径一致。
            var window = new Window
            {
                Width = 1920,
                Height = 1080,
                Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = control,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                // 布局趟首同步：下方摆放写入 −50（开窗延后，等待循环未启）。
                Assert.Equal(-50, visualProps.TranslationY);
                Assert.False(presenter.IsOpenFor(mod));

                // 锚点移至下沿 → 开窗同步摆放翻面上方，delta 改写为 +50。
                anchor.Place(new Point(0, 1060), new PlacementContext());

                for (var attempt = 0; attempt < 20 && !presenter.IsOpenFor(mod); attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }

                Assert.True(presenter.IsOpenFor(mod));

                // 推进足够帧数让过渡（250ms）与等待循环（或放弃恢复）完成。
                for (var attempt = 0; attempt < 150; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }

                Assert.Equal(0, visualProps.TranslationY);
            }
            finally
            {
                presenter.ClosePopup(mod);
                window.Close();
            }
        });
    }
}
