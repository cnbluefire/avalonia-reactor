using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// 从离屏位图读一个像素，统一返回 BGR(A) 语义。
///
/// Avalonia 的两条离屏路径格式不同：<see cref="RenderTargetBitmap"/> 是 BGRA，
/// headless 窗口帧（<see cref="WriteableBitmap"/>）是 RGBA。这里按 <see cref="Bitmap.Format"/>
/// 转换，避免测试因为通道顺序而误判颜色。
/// </summary>
internal static class PixelReader
{
    public static (byte B, byte G, byte R, byte A) Read(Bitmap bitmap, int x, int y)
    {
        var buffer = Marshal.AllocHGlobal(4);
        try
        {
            bitmap.CopyPixels(new global::Avalonia.PixelRect(x, y, 1, 1), buffer, 4, 4);
            var bytes = new byte[4];
            Marshal.Copy(buffer, bytes, 0, 4);

            return bitmap.Format == PixelFormat.Rgba8888
                ? (bytes[2], bytes[1], bytes[0], bytes[3])
                : (bytes[0], bytes[1], bytes[2], bytes[3]);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
