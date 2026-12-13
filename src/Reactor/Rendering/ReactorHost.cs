using System;
using Avalonia.Controls;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 组装成品：把逻辑引擎（<see cref="ComponentEngine"/>）与显示控件（<see cref="CompositionRoot"/>）
/// 接线成一个可直接放进窗口的对象。
///
/// 这是生产场景的唯一入口：用户只传根元素，调度器、帧时钟与文本整形器都在内部创建并接好，
/// 不需要手动传入或创建。无窗口/测试场景才直接使用 <see cref="ComponentEngine"/> 并注入手动调度。
/// </summary>
public sealed class ReactorHost : IDisposable
{
    private readonly ComponentEngine _engine;
    private readonly CompositionRoot _surface;

    public ReactorHost(Element rootElement)
    {
        ArgumentNullException.ThrowIfNull(rootElement);

        _surface = new CompositionRoot();
        _engine = new ComponentEngine(
            rootElement,
            scheduler: _surface.CreateRecomposerScheduler(),
            frameClock: _surface.FrameClock,
            clipboardProvider: _surface.GetClipboard);
        _engine.Committed += OnEngineCommitted;
        ReactorDebug.AssociateEngine(_surface, _engine);
        _engine.Mount();
        SyncRoot();
    }

    /// <summary>可直接放进窗口的显示控件。</summary>
    public Control View => _surface;

    /// <summary>
    /// 当前主题（切换即经快照观察让全部控件重绘）：默认 Dark，可换
    /// <see cref="UiTheme.Light"/> / <see cref="UiTheme.Dark"/> 并指定基色强调色。
    /// </summary>
    public UiTheme Theme
    {
        get => ThemeAmbient.Peek;
        set => ThemeAmbient.Set(value);
    }

    /// <summary>
    /// 帧时间浮层开关（底部全宽热力条 + 左上角 FPS 数字，合成线程绘制、不占 UI 线程）：
    /// 默认跟随环境变量 <c>REACTOR_FRAME_STATS=1</c>，可动态开关；首次开启才加载浮层资源。
    /// </summary>
    public bool FrameStatsOverlayEnabled
    {
        get => _surface.FrameStatsOverlayEnabled;
        set => _surface.FrameStatsOverlayEnabled = value;
    }

    /// <summary>当前根节点（未挂载完成前为引擎的最新提交结果）。</summary>
    internal Node? Root => _engine.Root;

    /// <summary>每轮组合结束后触发一次（引擎的转发）。</summary>
    internal event Action<Commit>? Committed
    {
        add => _engine.Committed += value;
        remove => _engine.Committed -= value;
    }

    public void Dispose()
    {
        ReactorDebug.UnregisterRoot(_surface);
        _engine.Committed -= OnEngineCommitted;
        _engine.Dispose();
    }

    private void OnEngineCommitted(Commit commit) => SyncRoot();

    private void SyncRoot()
    {
        if (_engine.Root is { } root)
            _surface.SetRoot(root);
    }
}
