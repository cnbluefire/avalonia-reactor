using System.Runtime.InteropServices;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>从离屏位图读一个像素，按 Skia 默认的 BGRA 顺序返回。</summary>
internal static class PixelReader
{
    public static (byte B, byte G, byte R, byte A) Read(
        global::Avalonia.Media.Imaging.RenderTargetBitmap bitmap, int x, int y)
    {
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            bitmap.CopyPixels(new global::Avalonia.PixelRect(x, y, 1, 1), buffer, 4, 4);
            var bytes = new byte[4];
            Marshal.Copy(buffer, bytes, 0, 4);
            return (bytes[0], bytes[1], bytes[2], bytes[3]);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
