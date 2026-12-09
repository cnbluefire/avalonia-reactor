using System;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;

namespace Reactor.Demo;

/// <summary>
/// 桌面窗口。它只做三件事：把声明层根节点交给 <see cref="CompositionRoot"/>、
/// 在提交后同步根节点、用计时器驱动一个示例状态。
/// 没有任何 Avalonia 布局或绘制逻辑。
/// </summary>
public sealed class DemoWindow : Window
{
    private readonly DemoComponent _component = new();
    private readonly ReactorHost _host;
    private readonly CompositionRoot _surface;
    private readonly DispatcherTimer _timer;

    public DemoWindow()
    {
        Title = "Reactor on Avalonia — 新项目";
        Width = 900;
        Height = 640;
        Background = new SolidColorBrush(Color.Parse("#1E1E1E"));

        _surface = new CompositionRoot(new AvaloniaTextShaper());
        _host = new ReactorHost(
            _component,
            new AvaloniaTextShaper(),
            scheduler: _surface.CreateRecomposerScheduler());
        _host.Committed += _ => SyncRoot();
        _host.Mount();
        SyncRoot();

        Content = _surface;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => _component.AdvancePulse();
        _timer.Start();

        Closed += (_, _) =>
        {
            _timer.Stop();
            _host.Dispose();
        };
    }

    private void SyncRoot()
    {
        if (_host.Root is { } root)
            _surface.SetRoot(root);
    }
}
