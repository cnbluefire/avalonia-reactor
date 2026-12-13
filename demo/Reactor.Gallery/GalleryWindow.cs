using System;
using Avalonia.Controls;
using Avalonia.Media;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;

namespace Reactor.Gallery;

/// <summary>Gallery 窗口：仅承载 ReactorHost 并同步窗口底色与主题。</summary>
public sealed class GalleryWindow : Window
{
    private readonly ReactorHost _host;

    public GalleryWindow()
    {
        Title = "Avalonia Reactor Gallery";
        Width = 1080;
        Height = 680;
        Background = new SolidColorBrush(ToAvalonia(UiTheme.Light().SolidBackgroundFillColorBase));

        _host = new ReactorHost(new GalleryComponent(ApplyTheme, value => _host.FrameStatsOverlayEnabled = value));
        _host.Theme = UiTheme.Light();
        Content = _host.View;

        Closed += (_, _) => _host.Dispose();
    }

    private void ApplyTheme(bool dark)
    {
        var theme = dark ? UiTheme.Dark() : UiTheme.Light();
        _host!.Theme = theme;
        Background = new SolidColorBrush(ToAvalonia(theme.SolidBackgroundFillColorBase));
    }

    static Avalonia.Media.Color ToAvalonia(Reactor.Core.Color color) =>
        new(color.A, color.R, color.G, color.B);
}
