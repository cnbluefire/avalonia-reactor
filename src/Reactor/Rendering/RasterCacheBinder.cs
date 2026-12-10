using Avalonia.Media;
using Reactor.Core;
using AvaloniaVisual = global::Avalonia.Visual;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 的层缓存策略翻译成 Avalonia 的 Visual.CacheMode。
/// Bitmap 表示整层栅格化成一张位图；None 表示撤销缓存。
/// </summary>
public static class RasterCacheBinder
{
    public static void Bind(AvaloniaVisual visual, LayerCachePolicy policy)
    {
        visual.CacheMode = policy == LayerCachePolicy.Bitmap
            ? new BitmapCache()
            : null;
    }
}
