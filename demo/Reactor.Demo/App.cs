using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Reactor.Demo;

public sealed class App : Application
{
    public override void Initialize()
    {
        // 窗口模板来自 FluentTheme；界面内容全部由 CompositionRoot + Reactor 渲染。
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new DemoWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
