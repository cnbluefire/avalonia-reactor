using System;
using System.Numerics;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// Composition 路径的像素级端到端测试。
///
/// 这些测试不直接调用 <c>NodeContentHandler</c>，而是把真实的
/// <see cref="CompositionRoot"/> 放进 headless 窗口，让 <see cref="CompositionNodeTree"/>
/// 创建视觉对象、合成器排序并输出像素。它覆盖的是“Node → CompositionVisual → 屏幕”的整条链路：
/// 子视觉顺序、相对偏移、覆盖视觉、clip 和 GraphicsLayer 变换。
/// </summary>
public sealed class CompositionPixelTests
{
    [Fact]
    public void Nested_Children_Paint_In_Row_Order_With_Relative_Offsets()
    {
        HeadlessComposition.Run(() =>
        {
            var red = new ContainerNode(new FixedSize(20, 20));
            red.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));

            var blue = new ContainerNode(new FixedSize(20, 20));
            blue.Modifiers.Add(new Background(Color.FromRgb(0, 0, 255)));

            var root = new ContainerNode(new RowLayout());
            root.Modifiers.Add(new Background(Color.FromRgb(0, 255, 0)));
            root.Add(red, blue);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 20);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 第二个子节点相对父节点偏移 20，像素应落在右侧。
                AssertPixel(PixelReader.Read(frame, 10, 10), 255, 0, 0);
                AssertPixel(PixelReader.Read(frame, 30, 10), 0, 0, 255);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ZIndex_Reorders_Composition_Children_And_Changes_Pixels()
    {
        HeadlessComposition.Run(() =>
        {
            var red = new ContainerNode(new FixedSize(20, 20));
            red.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));

            var blue = new ContainerNode(new FixedSize(20, 20));
            blue.Modifiers.Add(new Background(Color.FromRgb(0, 0, 255)));

            var root = new ContainerNode(new BoxLayout());
            root.Add(red, blue);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 20, 20);
            try
            {
                using (var frame = HeadlessComposition.Render(window))
                {
                    // z 相同时保持文档顺序，后一个子节点画在上面。
                    AssertPixel(PixelReader.Read(frame, 10, 10), 0, 0, 255);
                }

                red.ZIndex = 1;
                control.InvalidateReactor();

                using (var frame = HeadlessComposition.Render(window))
                {
                    AssertPixel(PixelReader.Read(frame, 10, 10), 255, 0, 0);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Rounded_Clip_Cuts_Pixels_On_Composition_Path()
    {
        HeadlessComposition.Run(() =>
        {
            var child = new ContainerNode(new FixedSize(20, 20));
            child.Modifiers.Add(new Clip(radius: CornerRadius.All(10)));
            child.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));

            var padded = new ContainerNode(new BoxLayout());
            padded.Modifiers.Add(new PaddingModifierNode(Thickness.All(10)));
            padded.Add(child);

            var root = new ContainerNode(new BoxLayout());
            root.Add(padded);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 圆心在窗口 (20,20)，半径 10；中心仍是红色，左上角已被圆角裁掉。
                AssertPixel(PixelReader.Read(frame, 20, 20), 255, 0, 0);
                AssertPixel(PixelReader.Read(frame, 11, 11), 0, 0, 0, tolerance: 3);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Post_Content_Border_Paints_Above_Child_Visuals()
    {
        HeadlessComposition.Run(() =>
        {
            var child = new ContainerNode(new FixedSize(20, 20));
            child.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));

            var root = new ContainerNode(new BoxLayout());
            root.Add(child);
            root.Modifiers.Add(new Border(Color.FromRgb(255, 255, 255), width: 4));

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 20, 20);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // Border 必须在子视觉之上；如果只留在主视觉里，这里会读到子节点的红色。
                AssertPixel(PixelReader.Read(frame, 1, 10), 255, 255, 255);
                AssertPixel(PixelReader.Read(frame, 10, 10), 255, 0, 0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void GraphicsLayer_Scale_Is_Applied_By_Composition()
    {
        HeadlessComposition.Run(() =>
        {
            var red = new ContainerNode(new FixedSize(10, 10));
            red.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            red.Modifiers.Add(new GraphicsLayer
            {
                Transform = Matrix3x2.CreateScale(2, 2),
                TransformOrigin = TransformOrigin.TopLeft,
            });

            var root = new ContainerNode(new BoxLayout());
            root.Add(red);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 20);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 10×10 放大到 20×20；左上角是枢轴，右侧 20..40 不受影响。
                AssertPixel(PixelReader.Read(frame, 15, 15), 255, 0, 0);
                AssertPixel(PixelReader.Read(frame, 35, 15), 0, 0, 0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void GraphicsLayer_Opacity_Is_Blended_On_Composition_Path()
    {
        HeadlessComposition.Run(() =>
        {
            var faded = new ContainerNode(new FixedSize(20, 20));
            faded.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            faded.Modifiers.Add(new GraphicsLayer { Opacity = 0.5 });

            var root = new ContainerNode(new BoxLayout());
            root.Add(faded);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 20, 20);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 0.5 不透明度落在黑色窗口上，红色大约减半。
                var pixel = PixelReader.Read(frame, 10, 10);
                Assert.InRange(pixel.R, 125, 130);
                Assert.InRange(pixel.G, 0, 3);
                Assert.InRange(pixel.B, 0, 3);
                Assert.Equal(255, pixel.A);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Background_Before_Clip_Paints_Outside_Clip_Rect()
    {
        HeadlessComposition.Run(() =>
        {
            var node = new ContainerNode(new FixedSize(40, 40));
            node.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            node.Modifiers.Add(new Clip(Thickness.All(10)));

            var root = new ContainerNode(new BoxLayout());
            root.Add(node);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // Background 在 clip 之前绘制，必须保持不裁剪：clip 矩形是 (10,10,20,20)，
                // 但 (5,5) 仍然应该是红色，而不是窗口底色。
                AssertPixel(PixelReader.Read(frame, 5, 5), 255, 0, 0);
                AssertPixel(PixelReader.Read(frame, 20, 20), 255, 0, 0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Child_Visuals_Are_Clipped_By_Node_Clip()
    {
        HeadlessComposition.Run(() =>
        {
            var child = new ContainerNode(new FixedSize(40, 40));
            child.Modifiers.Add(new Background(Color.FromRgb(0, 0, 255)));

            var node = new ContainerNode(new BoxLayout());
            node.Modifiers.Add(new Clip(Thickness.All(10)));
            node.Add(child);

            var root = new ContainerNode(new BoxLayout());
            root.Add(node);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 子视觉挂在 clip 容器里，超出 (10,10,20,20) 的部分不可见。
                AssertPixel(PixelReader.Read(frame, 20, 20), 0, 0, 255);
                AssertPixel(PixelReader.Read(frame, 5, 5), 0, 0, 0);
                AssertPixel(PixelReader.Read(frame, 35, 35), 0, 0, 0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Overlay_Border_After_Clip_Paints_Outside_Clip_Rect()
    {
        HeadlessComposition.Run(() =>
        {
            var child = new ContainerNode(new FixedSize(40, 40));
            child.Modifiers.Add(new Background(Color.FromRgb(0, 0, 255)));

            var node = new ContainerNode(new BoxLayout());
            node.Modifiers.Add(new Border(Color.FromRgb(255, 255, 255), width: 4));
            node.Modifiers.Add(new Clip(Thickness.All(10)));
            node.Add(child);

            var root = new ContainerNode(new BoxLayout());
            root.Add(node);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // Border 是 clip 之后的覆盖绘制，覆盖视觉在 clip 容器之外：
                // 节点边缘的白色可见，说明它没有被 (10,10,20,20) 裁掉。
                AssertPixel(PixelReader.Read(frame, 1, 20), 255, 255, 255);
                AssertPixel(PixelReader.Read(frame, 5, 5), 0, 0, 0);
                AssertPixel(PixelReader.Read(frame, 20, 20), 0, 0, 255);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Nested_Clips_Intersect_Instead_Of_Replacing()
    {
        HeadlessComposition.Run(() =>
        {
            var child = new ContainerNode(new FixedSize(40, 40));
            child.Modifiers.Add(new Background(Color.FromRgb(0, 0, 255)));

            var node = new ContainerNode(new BoxLayout());

            // 第一个 clip 只保留上半部分：(0,0,40,20)。
            node.Modifiers.Add(new Clip(new Thickness(0, 0, 0, 20)));

            // 第二个 clip 只保留中间竖条：(10,0,20,40)。
            node.Modifiers.Add(new Clip(new Thickness(10, 0, 10, 0)));
            node.Add(child);

            var root = new ContainerNode(new BoxLayout());
            root.Add(node);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 交集是 (10,0,20,20)。只满足其中一个 clip 的位置都不可见。
                AssertPixel(PixelReader.Read(frame, 20, 10), 0, 0, 255);
                AssertPixel(PixelReader.Read(frame, 5, 10), 0, 0, 0);
                AssertPixel(PixelReader.Read(frame, 30, 10), 0, 0, 0);
                AssertPixel(PixelReader.Read(frame, 20, 30), 0, 0, 0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Circular_Progress_Arc_Paints_Top_And_Right_Active_Quadrant()
    {
        HeadlessComposition.Run(() =>
        {
            var node = new CircularProgressNode(0.25f);
            var root = new ContainerNode(new BoxLayout());
            root.Add(node);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 圆心 (20,20)、半径 18、描边 4：确定型 0.25 从顶部顺时针扫到 3 点钟（端点正中像素在端帽外，避开断言）。
                AssertPixel(PixelReader.Read(frame, 20, 2), 0x00, 0x78, 0xD4, tolerance: 24);
                AssertPixel(PixelReader.Read(frame, 33, 7), 0x00, 0x78, 0xD4, tolerance: 24);
                // 下半是轨道灰（0x3A3A40）。
                AssertPixel(PixelReader.Read(frame, 20, 38), 0x3A, 0x3A, 0x40, tolerance: 24);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Circular_Progress_Large_Arc_Paints_Three_Quadrants()
    {
        HeadlessComposition.Run(() =>
        {
            // 0.75 从顶部顺时针扫 270°，覆盖右/下/左象限，西北象限仍是轨道灰。
            var node = new CircularProgressNode(0.75f);
            var root = new ContainerNode(new BoxLayout());
            root.Add(node);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                AssertPixel(PixelReader.Read(frame, 20, 38), 0x00, 0x78, 0xD4, tolerance: 24);
                AssertPixel(PixelReader.Read(frame, 7, 7), 0x3A, 0x3A, 0x40, tolerance: 24);
                AssertPixel(PixelReader.Read(frame, 2, 20), 0x00, 0x78, 0xD4, tolerance: 24);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void AssertPixel(
        (byte B, byte G, byte R, byte A) pixel,
        byte r,
        byte g,
        byte b,
        int tolerance = 2)
    {
        Assert.InRange(pixel.R, Math.Max(0, r - tolerance), Math.Min(255, r + tolerance));
        Assert.InRange(pixel.G, Math.Max(0, g - tolerance), Math.Min(255, g + tolerance));
        Assert.InRange(pixel.B, Math.Max(0, b - tolerance), Math.Min(255, b + tolerance));
        Assert.Equal(255, pixel.A);
    }
}
