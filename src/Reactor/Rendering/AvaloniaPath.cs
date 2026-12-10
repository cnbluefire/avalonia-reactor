using Avalonia.Media;
using CorePath = Reactor.Core.IPath;
using CoreRect = Reactor.Core.Rect;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// Core 的 IPath 在 Avalonia 后端的包装。Core 只知道包围盒，
/// 真正的几何由这里持有并交给 DrawingContext.DrawGeometry。
/// </summary>
public sealed class AvaloniaPath : CorePath
{
    public AvaloniaPath(Geometry geometry)
    {
        Geometry = geometry;
    }

    public Geometry Geometry { get; }

    public CoreRect Bounds
    {
        get
        {
            var bounds = Geometry.Bounds;
            return new CoreRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
    }
}
