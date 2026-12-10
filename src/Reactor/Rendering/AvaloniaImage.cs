using Avalonia.Media;
using CoreImage = Reactor.Core.IImage;
using CoreSize = Reactor.Core.Size;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// Core 的 IImage 在 Avalonia 后端的包装。Core 只知道尺寸，
/// 真正的位图/绘制由这里持有并交给 DrawingContext。
/// </summary>
public sealed class AvaloniaImage : CoreImage
{
    public AvaloniaImage(IImage source)
    {
        Source = source;
    }

    public IImage Source { get; }

    public CoreSize Size => new(Source.Size.Width, Source.Size.Height);
}
