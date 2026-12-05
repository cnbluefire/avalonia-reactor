using System;
using System.Runtime.InteropServices;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class DrawReplayTests
{
    static DrawReplayTests()
    {
        // 纯矩形渲染只需要 Skia 渲染接口；文本相关服务等到实际画文字时再注册。
        global::Avalonia.Skia.SkiaPlatform.Initialize();
    }

    [Fact]
    public void Replay_Draws_Filled_RoundedRect()
    {
        var node = new ContainerNode();
        node.Modifiers.Add(new Background(Color.FromRgb(0, 128, 64)));
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
            new global::Avalonia.PixelSize(16, 16));

        using (var context = target.CreateDrawingContext())
        {
            new DrawReplay().Replay(context, list);
        }

        Assert.Equal(1, list.Count);

        var pixel = ReadPixel(target, 8, 8);

        Assert.InRange(pixel.R, 0, 1);
        Assert.InRange(pixel.G, 127, 129);
        Assert.InRange(pixel.B, 63, 65);
        Assert.InRange(pixel.A, 255, 255);
    }

    private static (byte B, byte G, byte R, byte A) ReadPixel(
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
