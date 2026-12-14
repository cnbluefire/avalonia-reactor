using System;
using System.Numerics;
using System.Threading;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// Composition 路径的像素级端到端测试。
///
/// 这些测试不直接调用 <c>NodeContentHandler</c>，而是把真实的
/// <see cref="CompositionRoot"/> 放进 headless 窗口，让 <see cref="CompositionNodeTree"/>
/// 创建视觉对象、合成器排序并输出像素。它覆盖的是“Node → CompositionVisual → 屏幕”的整条链路：
/// 子视觉顺序、相对偏移、覆盖视觉、clip 和 VisualProperties 变换。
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

    /// <summary>面板栈（Clip(r) + Background + Border）：四角半径外的像素必须露出底色——
    /// 背景被裁之外，边框不得以直角尖角探出圆角（Gallery 右键菜单底角方正即边框逃逸裁剪）。</summary>
    [Fact]
    public void Rounded_Clip_Border_Does_Not_Poke_Square_Corners()
    {
        HeadlessComposition.Run(() =>
        {
            var child = new ContainerNode(new FixedSize(20, 20));
            child.Modifiers.Add(new Clip(radius: CornerRadius.All(10)));
            child.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            child.Modifiers.Add(new Border(Color.FromRgb(0, 0, 255), width: 1));

            var padded = new ContainerNode(new BoxLayout());
            padded.Modifiers.Add(new PaddingModifierNode(Thickness.All(10)));
            padded.Add(child);

            var root = new ContainerNode(new BoxLayout());
            root.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            root.Add(padded);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // child 占 (10,10)-(30,30)、r10 即满圆（圆心 (20,20)）：四角半径外必须仍是红色底。
                AssertPixel(PixelReader.Read(frame, 11, 11), 255, 0, 0, tolerance: 4);
                AssertPixel(PixelReader.Read(frame, 28, 11), 255, 0, 0, tolerance: 4);
                AssertPixel(PixelReader.Read(frame, 11, 28), 255, 0, 0, tolerance: 4);
                AssertPixel(PixelReader.Read(frame, 28, 28), 255, 0, 0, tolerance: 4);

                // 圆内仍是白底。
                AssertPixel(PixelReader.Read(frame, 20, 20), 255, 255, 255, tolerance: 4);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Auto 裁决（既定口径）：阴影挂在容器上（哪怕子树含文本后代）走矩形阴影；
    /// 挂在文本叶子本身上才走内容掩膜。面板含文本子节点时误走掩膜，掩膜源（剥 own clip 的
    /// 直角填充轮廓）会让方向投影在面板底角露方（Gallery 右键菜单底角方正即此故）。</summary>
    [Fact]
    public void AutoShadow_Container_With_Text_Child_Uses_Rect_TextLeaf_Uses_Mask()
    {
        HeadlessComposition.Run(() =>
        {
            var shaper = new AvaloniaTextShaper();
            var text = new TextNode(shaper, "Menu", TextStyle.Default);
            text.Modifiers.Add(new DropShadow(CornerRadius.Zero, ThemeShadow.Medium(false)));

            var panel = new ContainerNode(new FixedSize(100, 60, new BoxLayout()));
            panel.Modifiers.Add(new DropShadow(CornerRadius.All(8), ThemeShadow.Medium(false)));
            panel.Modifiers.Add(new Clip(radius: CornerRadius.All(8)));
            panel.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            panel.Add(text);

            var padded = new ContainerNode(new BoxLayout());
            padded.Modifiers.Add(new PaddingModifierNode(Thickness.All(20)));
            padded.Add(panel);

            var root = new ContainerNode(new BoxLayout());
            root.Add(padded);

            var control = new CompositionRoot(shaper);
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 160, 120);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                var panelSlots = control.Tree!.GetNodeVisual(panel)!.ShadowDebugSlots();
                Assert.Single(panelSlots);
                Assert.True(panelSlots[0].HasRect, "容器 Auto 阴影应合成矩形阴影");
                Assert.False(panelSlots[0].HasMask, "容器 Auto 阴影不得走内容掩膜（子树文本不触发）");

                var textSlots = control.Tree!.GetNodeVisual(text)!.ShadowDebugSlots();
                Assert.Single(textSlots);
                Assert.True(textSlots[0].HasMask, "文本叶子 Auto 阴影应走内容掩膜");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>TextBox 聚焦底边（accent 2px）：圆角态两端须按半径内缩（角内为填充色），
    /// 方角态（AutoSuggestBox 展开拼接）才可贯通贴边。方角 accent 矩形顶满时圆角底角被盖方。</summary>
    [Fact]
    public void TextField_FocusAccent_Follows_CornerRadius()
    {
        foreach (var square in new[] { false, true })
        {
            HeadlessComposition.Run(() =>
            {
                var engine = new ComponentEngine(
                    new TextBoxHost(square), new AvaloniaTextShaper(),
                    scheduler: new ManualRecomposerScheduler());
                using var _ = engine;
                engine.Mount();
                var root = engine.Root!;

                var control = new CompositionRoot(new AvaloniaTextShaper());
                control.SetRoot(root);

                var window = HeadlessComposition.Show(control, 200, 80);
                try
                {
                    var input = FindNode<TextInputNode>(root);
                    var owner = new FocusOwner(root);
                    Assert.True(owner.RequestFocus(input.Modifiers.Find<Focusable>()!));
                    control.InvalidateReactor();

                    using var frame = HeadlessComposition.Render(window);
                    if (square)
                    {
                        // 外壳占 (0,0)-(200,32)：直角态左下贴边像素 (1,30) 应在 accent 带上。
                        var pixel = PixelReader.Read(frame, 1, 30);
                        Assert.True(pixel.G > 120, $"直角态底边应贯通贴边（accent 蓝），实际 {pixel}");
                    }
                    else
                    {
                        // 圆角态：accent 带沿圆弧居中于半径 3 路径，弧心内侧像素 (3,29) 应为填充色
                        //（方角矩形 accent 会覆盖该点）。与内缩矩形方案的差别正在弧段跟随角部。
                        var pixel = PixelReader.Read(frame, 3, 29);
                        Assert.True(pixel.G < 80, $"圆角态 accent 应沿弧跟随、弧内为填充色，实际 {pixel}");
                    }
                }
                finally
                {
                    window.Close();
                }
            });
        }
    }

    /// <summary>TextBox 外壳四角圆角（未聚焦、无 accent 干扰）：红底下四角极端像素应露出红色底
    ///（填充弧裁剪），角内应为填充色。底角方正即填充/描边回放丢了底角半径。</summary>
    [Fact]
    public void TextField_FillCorners_Cut_On_Red_Backdrop()
    {
        HeadlessComposition.Run(() =>
        {
            var engine = new ComponentEngine(
                new TextBoxHost(false), new AvaloniaTextShaper(),
                scheduler: new ManualRecomposerScheduler());
            using var _ = engine;
            engine.Mount();
            var root = engine.Root!;

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 200, 80);
            window.Background = new global::Avalonia.Media.SolidColorBrush(
                global::Avalonia.Media.Color.FromRgb(255, 0, 0));
            try
            {
                using var frame = HeadlessComposition.Render(window);
                // 外壳自左上起、宽为内容量测宽（远小于 200）：左两角极端像素在圆弧外应见红底，
                // 右两角以实测外壳宽右缘为准——取文本节点右缘外推的近似列不可靠，故只钉左列并以
                // 角内填充（非纯红）反证描边存在。
                Assert.True(PixelReader.Read(frame, 0, 0).R > 200, $"左上={PixelReader.Read(frame, 0, 0)}");
                Assert.True(PixelReader.Read(frame, 0, 31).R > 200, $"左下={PixelReader.Read(frame, 0, 31)}");
                Assert.True(PixelReader.Read(frame, 10, 16).G > 5, $"角内填充={PixelReader.Read(frame, 10, 16)}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    static T FindNode<T>(Node node) where T : Node
    {
        if (node is T match)
            return match;

        foreach (var child in node.Children)
        {
            try { return FindNode<T>(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    private sealed record TextBoxHost(bool SquareBottomCorners) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Controls.TextBox("x", _ => { }, SquareBottomCorners: SquareBottomCorners);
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
    public void VisualProperties_Scale_Is_Applied_By_Composition()
    {
        HeadlessComposition.Run(() =>
        {
            var red = new ContainerNode(new FixedSize(10, 10));
            red.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            red.Modifiers.Add(new VisualProperties
            {
                ScaleX = 2, ScaleY = 2,
                ScalePivot = PivotFraction.TopLeft,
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
    public void VisualProperties_Opacity_Is_Blended_On_Composition_Path()
    {
        HeadlessComposition.Run(() =>
        {
            var faded = new ContainerNode(new FixedSize(20, 20));
            faded.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            faded.Modifiers.Add(new VisualProperties { Opacity = 0.5 });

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
            var (engine, root) = MountCircularProgress(0.25f);
            using var _ = engine;

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 圆心 (20,20)、半径 17.7、描边约 3.32（ModernWpf 比例公式）：确定型 0.25 从顶部顺时针扫到 3 点钟（端点正中像素在端帽外，避开断言）。
                // 前景色为 Dark 主题 AccentFillColorDefault（基色 #0078D4 提亮派生 = #2EA4FF）。
                AssertPixel(PixelReader.Read(frame, 20, 2), 0x2E, 0xA4, 0xFF, tolerance: 24);
                AssertPixel(PixelReader.Read(frame, 33, 7), 0x2E, 0xA4, 0xFF, tolerance: 24);
                // 下半是轨道色 ControlStrongStrokeColorDefault（Dark=#8BFFFFFF，透在黑底上约 0x8B 灰）。
                AssertPixel(PixelReader.Read(frame, 20, 38), 0x8B, 0x8B, 0x8B, tolerance: 24);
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
            var (engine, root) = MountCircularProgress(0.75f);
            using var _ = engine;

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                AssertPixel(PixelReader.Read(frame, 20, 38), 0x2E, 0xA4, 0xFF, tolerance: 24);
                AssertPixel(PixelReader.Read(frame, 7, 7), 0x8B, 0x8B, 0x8B, tolerance: 24);
                AssertPixel(PixelReader.Read(frame, 2, 20), 0x2E, 0xA4, 0xFF, tolerance: 24);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// 不确定圆环确实按墙钟时间旋转（1600ms 一圈，与 ModernWpf 对齐）：静置 400ms（四分之一周期）后，
    /// 弧应顺时针转过约 90°——顶部离开弧（变轨道灰）、底部进入弧（变 accent）。
    /// 回归护栏：RotationAngle 单位是弧度，若误填 -360（当成角度），一圈会被当成 57 圈。
    /// </summary>
    [Fact]
    public void Circular_Indeterminate_Arc_Rotates_Clockwise_Over_Time()
    {
        HeadlessComposition.Run(() =>
        {
            var (engine, root) = MountCircularProgress(null);
            using var _ = engine;

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 40, 40);
            try
            {
                // 弧中点角（0°=顶部、顺时针为正）由半径 18 圆周采样求 accent 像素的向量和方向。
                // 挂载在 SetRoot 时已启动，首帧绝对相位不作断言，只看两帧之差。
                static double ArcMidpointAngle(WriteableBitmap frame)
                {
                    double sx = 0, sy = 0;
                    for (var deg = 0; deg < 360; deg++)
                    {
                        var rad = deg * Math.PI / 180;
                        var x = (int)Math.Round(20 + 18 * Math.Sin(rad));
                        var y = (int)Math.Round(20 - 18 * Math.Cos(rad));
                        var c = PixelReader.Read(frame, Math.Clamp(x, 0, 39), Math.Clamp(y, 0, 39));
                        if (c.B > 180 && c.G > 100 && c.R < 120)
                        {
                            sx += Math.Sin(rad);
                            sy += -Math.Cos(rad);
                        }
                    }

                    return Math.Atan2(sx, -sy) * 180 / Math.PI;
                }

                double first;
                using (var frame = HeadlessComposition.Render(window))
                    first = ArcMidpointAngle(frame);

                Thread.Sleep(400);

                double delta;
                using (var frame2 = HeadlessComposition.Render(window))
                {
                    delta = ArcMidpointAngle(frame2) - first;
                    while (delta > 180) delta -= 360;
                    while (delta < -180) delta += 360;
                }

                // 1600ms 一圈、静置 400ms ≈ 顺时针 90°（渲染准备抖动留宽容带）。
                Assert.True(delta is > 40 and < 140, $"arc delta={delta:0.#}deg, expected clockwise ~90deg");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// 文本光标由组合动画驱动不透明度闪烁：聚焦后两个时刻（间隔约 600ms，逾半个闪烁周期）
    /// 光标像素明暗应有明显差异；回归护栏：闪烁不走 UI 线程逐帧循环、也不恒亮或恒灭。
    /// </summary>
    [Fact]
    public void Caret_Blinks_Via_Composition_Opacity()
    {
        HeadlessComposition.Run(() =>
        {
            var node = new TextInputNode(new AvaloniaTextShaper(), "hi");
            var owner = new FocusOwner(node);
            Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(node);

            var window = HeadlessComposition.Show(control, 200, 100);
            try
            {
                var rect = node.GetCaretRectInRoot();
                // 左列像素被 caret 全覆盖（rect.X 起宽 1.5），用它采样不被边缘覆盖率压扁峰值。
                var cx = (int)Math.Floor(rect.X);
                var cy = (int)Math.Round(rect.Y + rect.Height / 2);

                // 多帧采样（100ms 步进覆盖两个闪烁周期）：亮灭两相都应采到，极值差足够大；
                // 单帧相位不可靠，故不用两帧点位断言。
                var samples = new System.Collections.Generic.List<int>();
                for (var i = 0; i < 22; i++)
                {
                    using var frame = HeadlessComposition.Render(window);
                    samples.Add(PixelReader.Read(frame, cx, cy).R);
                    Thread.Sleep(100);
                }

                var range = samples.Max() - samples.Min();
                Assert.True(
                    range > 80,
                    $"caret pixel should blink between frames, samples=[{string.Join(",", samples)}]");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>从未聚焦的文本框光标应完全隐藏（左端无常亮竖线）：默认基础不透明度 0、无闪烁动画时不绘制显示。</summary>
    [Fact]
    public void Caret_Hidden_When_Unfocused()
    {
        HeadlessComposition.Run(() =>
        {
            // 空文本：光标位置无字形墨迹干扰，可直接判光标本身是否绘制。
            var node = new TextInputNode(new AvaloniaTextShaper(), "");
            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(node);

            var window = HeadlessComposition.Show(control, 200, 100);
            try
            {
                var rect = node.GetCaretRectInRoot();
                var cx = (int)Math.Floor(rect.X);
                var cy = (int)Math.Round(rect.Y + rect.Height / 2);
                using var frame = HeadlessComposition.Render(window);
                var r = PixelReader.Read(frame, cx, cy).R;
                // Headless 为深色主题：字段底色暗（R≈21）、光标为文本色亮（R≈255），隐藏时应为暗底色。
                Assert.True(r < 100, $"unfocused caret should be hidden (dark background), got R={r} rect={rect}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_Fill_Paints_Heart_Area()
    {
        HeadlessComposition.Run(() =>
        {
            var image = new VectorImageBuilder()
                .AddPath(
                    "M12 21.35l-1.45-1.32C5.4 15.12 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3" +
                    "c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5" +
                    "c0 3.78-3.4 6.62-8.55 11.54L12 21.35z",
                    fill: Color.FromRgb(0x00, 0x78, 0xD4))
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    // viewport (12,13) -> 窗口 (24,26)：心内。
                    AssertPixel(PixelReader.Read(frame, 24, 26), 0x00, 0x78, 0xD4, tolerance: 24);
                    // viewport (12,3)：顶部凹口外。
                    AssertPixel(PixelReader.Read(frame, 24, 6), 0, 0, 0);
                    AssertPixel(PixelReader.Read(frame, 2, 2), 0, 0, 0);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_EvenOdd_Ring_Leaves_Hole()
    {
        HeadlessComposition.Run(() =>
        {
            var image = new VectorImageBuilder()
                .AddPath(
                    "M12 2a10 10 0 1 0 0 20 10 10 0 1 0 0-20z M12 7a5 5 0 1 1 0 10 5 5 0 1 1 0-10z",
                    fill: Color.FromRgb(0x00, 0x78, 0xD4),
                    pathFillType: PathFillType.EvenOdd)
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    // 环上 viewport (12,3) -> (24,6)；中心洞 (12,12) -> (24,24) 为底色。
                    AssertPixel(PixelReader.Read(frame, 24, 6), 0x00, 0x78, 0xD4, tolerance: 24);
                    AssertPixel(PixelReader.Read(frame, 24, 24), 0, 0, 0);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_Stroke_Outlines_Rect()
    {
        HeadlessComposition.Run(() =>
        {
            var image = new VectorImageBuilder()
                .AddPath(
                    "M4 4H20V20H4Z",
                    stroke: Color.FromRgb(0x00, 0x78, 0xD4),
                    strokeLineWidth: 2)
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    // 上边中点 viewport (12,4) -> 窗口 (24,8) 在 4px 描边带内；中心不描。
                    AssertPixel(PixelReader.Read(frame, 24, 8), 0x00, 0x78, 0xD4, tolerance: 24);
                    AssertPixel(PixelReader.Read(frame, 24, 24), 0, 0, 0);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_Group_Clip_Clips_Child_Path()
    {
        HeadlessComposition.Run(() =>
        {
            var image = new VectorImageBuilder()
                .BeginGroup(clipPathData: PathParser.Parse("M6 6H18V18H6Z"))
                .AddPath("M0 0H24V24H0Z", fill: Color.FromRgb(0x00, 0x78, 0xD4))
                .EndGroup()
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    // 裁剪窗 viewport 6..18 -> 窗口 12..36：中心填充，角落被裁。
                    AssertPixel(PixelReader.Read(frame, 24, 24), 0x00, 0x78, 0xD4, tolerance: 24);
                    AssertPixel(PixelReader.Read(frame, 4, 4), 0, 0, 0);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_Reflective_Cubic_Strokes_Smooth_Wave()
    {
        HeadlessComposition.Run(() =>
        {
            // C 后接 S：S 的第一控制点须为上一控制点关于当前点的反射 (14,22)，
            // 第二段中点由此在 viewport (16.25,19.5)；反射缺失时中点会落在 (15.5,15.75)。
            var image = new VectorImageBuilder()
                .AddPath(
                    "M2 12C6 2 10 2 12 12S18 22 22 12",
                    stroke: Color.FromRgb(0x00, 0x78, 0xD4),
                    strokeLineWidth: 2)
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    AssertPixel(PixelReader.Read(frame, 32, 39), 0x00, 0x78, 0xD4, tolerance: 24);
                    AssertPixel(PixelReader.Read(frame, 16, 9), 0x00, 0x78, 0xD4, tolerance: 24);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_Reflective_Quad_Strokes_Smooth_Wave()
    {
        HeadlessComposition.Run(() =>
        {
            // Q 后接 T：反射控制点 (18,22)，第二段中点在 viewport (17.5,17) -> 窗口 (35,34)。
            var image = new VectorImageBuilder()
                .AddPath(
                    "M2 12Q6 2 12 12T22 12",
                    stroke: Color.FromRgb(0x00, 0x78, 0xD4),
                    strokeLineWidth: 2)
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    AssertPixel(PixelReader.Read(frame, 35, 34), 0x00, 0x78, 0xD4, tolerance: 24);
                    // 第一段中点 viewport (6.5,7) -> (13,14)。
                    AssertPixel(PixelReader.Read(frame, 13, 14), 0x00, 0x78, 0xD4, tolerance: 24);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_LinearGradient_Fills_Horizontally()
    {
        HeadlessComposition.Run(() =>
        {
            var image = new VectorImageBuilder()
                .AddPath(
                    "M0 0H24V24H0Z",
                    fill: Brush.HorizontalGradient(
                        new[] { Color.FromRgb(255, 0, 0), Color.FromRgb(0, 0, 255) }))
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    var left = PixelReader.Read(frame, 4, 24);
                    var right = PixelReader.Read(frame, 44, 24);
                    Assert.True(left.R > left.B + 100, $"左端应偏红：{left}");
                    Assert.True(right.B > right.R + 100, $"右端应偏蓝：{right}");
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_RadialGradient_Centers_White_To_Dark_Edge()
    {
        HeadlessComposition.Run(() =>
        {
            var image = new VectorImageBuilder()
                .AddPath(
                    "M12 2a10 10 0 1 0 0 20 10 10 0 1 0 0-20z",
                    fill: Brush.RadialGradient(
                        new[] { Color.FromRgb(255, 255, 255), Color.FromRgb(0, 0, 0) }))
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    var center = PixelReader.Read(frame, 24, 24);
                    var edge = PixelReader.Read(frame, 24, 6);
                    Assert.True(center.R > 200 && center.G > 200 && center.B > 200, $"中心应近白：{center}");
                    Assert.True(edge.R < 80 && edge.G < 80 && edge.B < 80, $"边缘应近黑：{edge}");
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Vector_SweepGradient_Starts_At_Three_Oclock()
    {
        HeadlessComposition.Run(() =>
        {
            // 自 3 点钟顺时针：右=红(0)、下=0.25(红绿间)、左=0.5(绿)。
            var image = new VectorImageBuilder()
                .AddPath(
                    "M0 0H24V24H0Z",
                    fill: Brush.SweepGradient(new[]
                    {
                        Color.FromRgb(255, 0, 0),
                        Color.FromRgb(0, 255, 0),
                        Color.FromRgb(0, 0, 255),
                    }))
                .Build();
            var node = new VectorImageNode(image) { DesiredSize = new Size(48, 48) };
            var (frame, window) = RenderVector(node, 48);
            try
            {
                using (frame)
                {
                    var right = PixelReader.Read(frame, 44, 24);
                    var left = PixelReader.Read(frame, 4, 24);
                    var bottom = PixelReader.Read(frame, 24, 44);
                    Assert.True(right.R > 150 && right.G < 100, $"3 点钟应近红（扫掠起点）：{right}");
                    Assert.True(left.G > 150 && left.R < 100, $"9 点钟应近绿（半周）：{left}");
                    Assert.True(bottom.R > 80 && bottom.G > 80 && bottom.B < 100, $"6 点钟应在红绿之间：{bottom}");
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Text_With_Gradient_Brush_Paints_Left_Red_Right_Blue()
    {
        HeadlessComposition.Run(() =>
        {
            var style = new TextStyle(
                "Segoe UI", 28,
                Color: Color.FromRgb(255, 255, 255),
                Brush: Brush.HorizontalGradient(
                    new[] { Color.FromRgb(255, 0, 0), Color.FromRgb(0, 0, 255) }));
            var text = new TextNode(new AvaloniaTextShaper(), "EEEE", style);
            var root = new ContainerNode(new BoxLayout());
            root.Add(text);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 160, 48);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                (byte B, byte G, byte R, byte A)? first = null;
                (byte B, byte G, byte R, byte A)? last = null;
                for (var x = 0; x < 160; x++)
                {
                    var pixel = PixelReader.Read(frame, x, 24);
                    if (first is null && pixel.R > 120)
                        first = pixel;
                    if (pixel.B > 120)
                        last = pixel;
                }

                Assert.NotNull(first);
                Assert.NotNull(last);
                Assert.True(first!.Value.R > first.Value.B + 40, $"首字应偏红：{first}");
                Assert.True(last!.Value.B > last.Value.R + 40, $"末字应偏蓝：{last}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Hover_Highlight_Follows_Mouse_After_Wheel_Scroll_Settles()
    {
        // 复现（下拉面板形态）：滚轮滚动停稳后，移动鼠标换项，高亮必须跟随到新项——
        // 合成在 Core 层已验证（Enter/Exit 正常派发），这里验证宿主绘制侧是否真上屏。
        HeadlessComposition.Run(() =>
        {
            var control = new CompositionRoot(new AvaloniaTextShaper());
            var state = new ScrollState();
            var scroll = new ScrollNode(state, ScrollOrientation.Vertical, control.FrameClock);
            var column = new ContainerNode(new ColumnLayout());
            for (var i = 0; i < 8; i++)
            {
                var source = new InteractionSource();
                var item = new ContainerNode(new BoxLayout(), NodeKind.Container);
                item.Modifiers.AddPinned(new SizeModifierNode(100, 36));
                item.Modifiers.AddPinned(new StatefulBackgroundModifierNode
                {
                    Source = source,
                    Radius = CornerRadius.All(0),
                    ColorResolver = s => s.Hovered ? Color.FromRgb(200, 40, 40) : Color.FromRgb(40, 40, 40),
                });
                item.Modifiers.AddPinned(new Clickable { InteractionSource = source });
                column.Add(item);
            }

            scroll.Add(column);
            control.SetRoot(scroll);
            var window = HeadlessComposition.Show(control, 200, 200);

            bool IsRed(WriteableBitmap frame, int x, int y)
            {
                var (b, g, r, _) = PixelReader.Read(frame, x, y);
                return r > 150 && g < 100 && b < 100;
            }

            WriteableBitmap Render2()
            {
                WriteableBitmap? frame = null;
                for (var i = 0; i < 3; i++)
                {
                    frame?.Dispose();
                    frame = HeadlessComposition.Render(window);
                }

                return frame!;
            }

            // 基线：悬停首项，高亮上屏。
            window.MouseMove(new global::Avalonia.Point(50, 18));
            var frame = Render2();
            Assert.True(IsRed(frame, 50, 18), "移动到首项应高亮");
            frame.Dispose();

            // 滚轮向下滚一格（偏移 +64，续行尾步走帧钟）：停稳后画面多帧确保尾步播完。
            window.MouseWheel(new global::Avalonia.Point(50, 18), new global::Avalonia.Vector(0, -1));
            for (var i = 0; i < 6; i++)
            {
                frame = Render2();
                frame.Dispose();
            }

            Assert.True(Math.Abs(state.Offset - 64) < 8, $"滚轮一格落点应约 64（尾步停稳阈值容差），实际 {state.Offset}");

            // 停滚后纯移动换项（y=100 → 内容 164 → 第 4 项）：高亮必须跟随，且旧项熄灭。
            window.MouseMove(new global::Avalonia.Point(50, 100));
            frame = Render2();
            var newItemLit = IsRed(frame, 50, 100);
            var oldItemLit = IsRed(frame, 50, 18);
            frame.Dispose();
            Assert.True(newItemLit, "停滚后移动鼠标，新项应高亮");
            Assert.False(oldItemLit, "停滚后移动鼠标，旧项应熄灭");

            window.Close();
        });
    }

    [Fact]
    public void FrameStats_Overlay_Draws_Bars_And_Digits()
    {
        var previous = Environment.GetEnvironmentVariable("REACTOR_FRAME_STATS");
        Environment.SetEnvironmentVariable("REACTOR_FRAME_STATS", "1");
        try
        {
            HeadlessComposition.Run(() =>
            {
                var control = new CompositionRoot(new AvaloniaTextShaper());
                var (engine2, progressRoot) = MountCircularProgress(null);
                using var _ = engine2;
                var progress = progressRoot.Children[0];
                progressRoot.Children.Remove(progress);
                var root = new ContainerNode(new BoxLayout());
                root.Add(new ContainerNode(new FixedSize(900, 500)));
                root.Add(progress);
                control.SetRoot(root);

                // 显式开启（环境变量缺省也走同一路径）：首次开启创建记录器资源。
                control.FrameStatsOverlayEnabled = true;
                // 合成帧数据（16ms 间隔）+ 合成趟数据（总 6ms/树同步 4ms，绿色档）：隔离验证绘制本身，
                // 不依赖 headless RAF 是否喂数；条形图口径已切换为刷新趟耗时。
                Assert.NotNull(control.FrameRecorder);
                for (var i = 0; i < 120; i++)
                    control.FrameRecorder!.Record(i * 16_000_000L);
                Assert.NotNull(control.PassRecorder);
                for (var i = 0; i < 120; i++)
                    control.PassRecorder!.RecordPass(6_000_000L, 4_000_000L);

                var window = HeadlessComposition.Show(control, 900, 500);
                try
                {
                    // 多次强制渲染：帧时钟回调喂记录器，浮层在合成线程画条与数字。
                    WriteableBitmap? frame = null;
                    for (var i = 0; i < 6; i++)
                    {
                        frame?.Dispose();
                        frame = HeadlessComposition.Render(window);
                    }

                    (int Green, int White) CountPixels(Bitmap current)
                    {
                        var greenCount = 0;
                        var whiteCount = 0;
                        for (var y = 0; y < 500; y++)
                        {
                            for (var x = 0; x < 900; x++)
                            {
                                var pixel = PixelReader.Read(current, x, y);
                                if (pixel.G > pixel.R + 30 && pixel.G > 100)
                                    greenCount++;
                                if (pixel.R > 180 && pixel.G > 180 && pixel.B > 180)
                                    whiteCount++;
                            }
                        }

                        return (greenCount, whiteCount);
                    }

                    var handler = control.OverlayHandler;
                    Assert.True(
                        handler is not null && handler.RenderCount > 0,
                        $"浮层 OnRender 应至少被回调一次：renders={handler?.RenderCount} animFrames={handler?.AnimationFrameCount} error={handler?.LastRenderError}");
                    var (green, white) = CountPixels(frame!);
                    Assert.True(green > 20, $"浮层热力条应有绿色帧条：green={green} white={white}");
                    Assert.True(white > 20, $"浮层 FPS 数字应有白色像素：green={green} white={white}");
                    frame!.Dispose();
                    frame = null;

                    // 动态关停：浮层摘除后条形消失（多刷几帧越过摘除瞬间的已提交帧）。
                    var rendersBeforeDisable = handler!.RenderCount;
                    control.FrameStatsOverlayEnabled = false;
                    for (var i = 0; i < 8; i++)
                    {
                        frame?.Dispose();
                        frame = HeadlessComposition.Render(window);
                    }

                    var rendersAfterDisable = handler!.RenderCount;
                    var rootChildrenAfterDisable = control.Tree?.RootVisual is { } rvd
                        ? ((global::Avalonia.Rendering.Composition.CompositionContainerVisual)rvd.Visual).Children.Count
                        : -1;
                    var stillChild = false;
                    if (control.Tree?.RootVisual is { } rvd2)
                    {
                        foreach (var child in ((global::Avalonia.Rendering.Composition.CompositionContainerVisual)rvd2.Visual).Children)
                            stillChild |= ReferenceEquals(child, control.OverlayVisual);
                    }

                    var greenOff = CountPixels(frame!).Green;
                    // 结构性断言：视觉已摘除且不再回调（headless 下空区域可能不重绘、捕获帧残留旧像素）。
                    Assert.True(greenOff == 0 || rendersAfterDisable - rendersBeforeDisable <= 1,
                        $"关停后浮层应停画：green={greenOff} rendersDelta={rendersAfterDisable - rendersBeforeDisable} stillChild={stillChild} rootChildren={rootChildrenAfterDisable}");
                    Assert.False(stillChild, "关停后浮层视觉应已不在根视觉子级中");
                    frame!.Dispose();
                    frame = null;

                    // 再开启：续画（记录器数据保留）。
                    control.FrameStatsOverlayEnabled = true;
                    for (var i = 0; i < 3; i++)
                    {
                        frame?.Dispose();
                        frame = HeadlessComposition.Render(window);
                    }

                    Assert.True(CountPixels(frame!).Green > 20, "重新开启后浮层应恢复绘制");
                    frame!.Dispose();
                }
                finally
                {
                    window.Close();
                }
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("REACTOR_FRAME_STATS", previous);
        }
    }

    static (WriteableBitmap Frame, global::Avalonia.Controls.Window Window) RenderVector(VectorImageNode node, int size)
    {
        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = new CompositionRoot(new AvaloniaTextShaper());
        control.SetRoot(root);

        var window = HeadlessComposition.Show(control, size, size);
        return (HeadlessComposition.Render(window), window);
    }

    /// <summary>经引擎挂载圆形进度组件，返回引擎（须调用方持有以保活）与根节点（组件包装节点）。</summary>
    static (ComponentEngine Engine, Node Root) MountCircularProgress(float? progress)
    {
        var engine = new ComponentEngine(
            new CircularProgressHost(progress), new AvaloniaTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return (engine, engine.Root!);
    }

    private sealed record CircularProgressHost(float? progress) : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.Progress(ProgressKind.Circular, progress);
    }

    /// <summary>
    /// 阴影挖洞回归：outset 盒阴影只应在面板外成环，面板圆角矩形自身被 Difference 裁掉（中间透明）。
    /// 半透明面板内部不得透出阴影压暗（否则内部明显偏暗）；面板下方应有阴影带，远角应干净。
    /// </summary>
    [Fact]
    public void Outset_Shadow_Holes_Out_Panel_Rect()
    {
        HeadlessComposition.Run(() =>
        {
            var panel = new ContainerNode(new FixedSize(200, 100));
            panel.Modifiers.Add(new DropShadow(CornerRadius.All(8), ThemeShadow.Medium(dark: true)));
            // 半透明黑面板（alpha 128）：内部若透出阴影会明显偏暗（白底上纯面板合成约 127）。
            panel.Modifiers.Add(new Background(new Color(128, 0, 0, 0)));

            // 定尺寸行列 + 空位定尺寸叶子把面板放到 (50,50)，四边留 50px 观察阴影带与干净底。
            var rowMid = new ContainerNode(new FixedSize(300, 100, new RowLayout()));
            rowMid.Add(new ContainerNode(new FixedSize(50, 100)), panel);
            var root = new ContainerNode(new FixedSize(300, 200, new ColumnLayout()));
            root.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            root.Add(
                new ContainerNode(new FixedSize(300, 50)),
                rowMid,
                new ContainerNode(new FixedSize(300, 50)));

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 300, 200);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // 面板内部中心（约 150,100）：仅半透明面板自身合成（≈127），阴影不得透入（透入会显著更暗）。
                var center = PixelReader.Read(frame, 150, 100);
                Assert.InRange(center.R, 115, 140);

                // 掏洞关键点：面板下缘内侧 5px（约 150,145）。无洞时偏移模糊形在此alpha接近峰值，
                // 半透明面板下会透出阴影（约 95）；有洞（Difference 裁掉面板矩形自身）时仅面板合成（≈127）。
                var insideEdge = PixelReader.Read(frame, 150, 145);
                Assert.InRange(insideEdge.R, 115, 140);

                // 面板下缘外 10px（约 150,160）：阴影带应使其明显暗于白底。
                var below = PixelReader.Read(frame, 150, 160);
                Assert.True(below.R < 235, $"期望面板下方有阴影带，实际 R={below.R}");

                // 远角（约 10,10）：超出阴影外溢，应为干净白底。
                var corner = PixelReader.Read(frame, 10, 10);
                Assert.True(corner.R > 250, $"期望远角干净白底，实际 R={corner.R}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// 异形掩膜阴影回归：InheritFromVisualContent 以子树内容 alpha 为掩膜——字形外有跟随字形的
    /// 阴影晕，笔画内部（半透明字形）掏洞后无阴影透出，远角干净。内容为半透明字形 "O"。
    /// </summary>
    [Fact]
    public void ContentMask_Shadow_Follows_Glyph_And_Holes()
    {
        HeadlessComposition.Run(() =>
        {
            var style = TextStyle.Default with { FontSize = 72, Color = new Color(128, 0, 0, 0) };
            var text = new TextNode(new AvaloniaTextShaper(), "O", style);

            var maskWrap = new ContainerNode(new FixedSize(200, 140, new BoxLayout()));
            // 强规格（alpha 200）便于像素断言；几何与 Medium 同口径（blur 17、offsetY 8）。
            maskWrap.Modifiers.Add(new DropShadow(CornerRadius.Zero,
                new BoxShadowSpec(0, 8, 17, 0, new Color(200, 0, 0, 0)))
            {
                SourcePolicy = DropShadowSourcePolicy.InheritFromVisualContent,
            });
            maskWrap.Add(text);

            var rowMid = new ContainerNode(new FixedSize(300, 140, new RowLayout()));
            rowMid.Add(new ContainerNode(new FixedSize(50, 140)), maskWrap);
            var root = new ContainerNode(new FixedSize(300, 200, new ColumnLayout()));
            root.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            root.Add(
                new ContainerNode(new FixedSize(300, 30)),
                rowMid,
                new ContainerNode(new FixedSize(300, 30)));

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 300, 200);
            try
            {
                using var frame = HeadlessComposition.Render(window);
                using var frame2 = HeadlessComposition.Render(window);

                var centerY = (int)(text.Position.Y + text.ArrangedSize.Height / 2);
                // 字形墨边外 2px（ArrangedSize 含右侧 bearing，墨边在其内侧）：掩膜阴影晕应使其暗于白底。
                var haloX = (int)(text.Position.X + text.ArrangedSize.Width - 2);
                var halo = PixelReader.Read(frame2, haloX, centerY);
                Assert.True(halo.R < 245, $"期望字形右侧（墨边外 2px）有掩膜阴影晕，实际 R={halo.R}（haloX={haloX}, centerY={centerY}, text={text.Position}/{text.ArrangedSize}）");

                // 字形下缘附近（墨边在 ArrangedSize 高度约 88% 处，采样其下 2px 且在 +8 偏移形体内）：阴影应明显可见。
                var belowText = PixelReader.Read(frame2,
                    (int)(text.Position.X + text.ArrangedSize.Width / 2),
                    (int)(text.Position.Y + text.ArrangedSize.Height * 0.92));
                Assert.True(belowText.R < 240, $"期望字形下方有掩膜阴影，实际 R={belowText.R}");

                // 左侧笔画内 8px：半透明字形自身合成约 127；掏洞后阴影不得透入（无洞将显著偏暗）。
                var strokeX = (int)(text.Position.X + 8);
                var stroke = PixelReader.Read(frame2, strokeX, centerY);
                Assert.InRange(stroke.R, 115, 140);

                // 远角：超出掩膜外溢应干净。
                var corner = PixelReader.Read(frame2, 10, 10);
                Assert.True(corner.R > 250, $"期望远角干净白底，实际 R={corner.R}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// 顺序规则回归（矩形）：同节点 Clip 内缩 20 时，先 shadow 后 clip 的影子在面板下方可见；
    /// 先 clip 后 shadow 的影子被 clip 裁掉（面板下方为白底）。两面板上下叠放于同一窗。
    /// </summary>
    [Fact]
    public void RectShadow_ClipOrder_Decides_Pixel_Clipping()
    {
        HeadlessComposition.Run(() =>
        {
            ContainerNode MakePanel(bool shadowFirst)
            {
                var panel = new ContainerNode(new FixedSize(200, 100));
                var shadow = new DropShadow(CornerRadius.All(8), ThemeShadow.Medium(dark: true))
                {
                    SourcePolicy = DropShadowSourcePolicy.Rect,
                };
                var clip = new Clip(new Thickness(20, 20, 20, 20), CornerRadius.All(4));
                if (shadowFirst)
                {
                    panel.Modifiers.Add(shadow);
                    panel.Modifiers.Add(clip);
                }
                else
                {
                    panel.Modifiers.Add(clip);
                    panel.Modifiers.Add(shadow);
                }

                panel.Modifiers.Add(new Background(Color.FromRgb(0, 0, 0)));
                return panel;
            }

            ContainerNode Row(ContainerNode panel) =>
                new ContainerNode(new FixedSize(300, 100, new RowLayout()))
                {
                    Children = { new ContainerNode(new FixedSize(50, 100)), panel },
                };

            var topPanel = MakePanel(shadowFirst: true);
            var bottomPanel = MakePanel(shadowFirst: false);
            var root = new ContainerNode(new FixedSize(300, 340, new ColumnLayout()));
            root.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            root.Add(
                new ContainerNode(new FixedSize(300, 50)),
                Row(topPanel),
                new ContainerNode(new FixedSize(300, 50)),
                Row(bottomPanel));

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 300, 340);
            try
            {
                using var frame = HeadlessComposition.Render(window);
                using var frame2 = HeadlessComposition.Render(window);

                // 上面板（shadow→clip）：面板下缘外 6px 应有阴影带。
                var topBelowY = (int)(topPanel.Position.Y + topPanel.Size.Height + 6);
                var topBelow = PixelReader.Read(frame2, 150, topBelowY);
                Assert.True(topBelow.R < 235, $"shadow→clip 应不裁影子，实际 R={topBelow.R}（y={topBelowY}）");

                // 下面板（clip→shadow）：同位置应被裁干净（白底）。
                var bottomBelowY = (int)(bottomPanel.Position.Y + bottomPanel.Size.Height + 6);
                var bottomBelow = PixelReader.Read(frame2, 150, bottomBelowY);
                Assert.True(bottomBelow.R > 250, $"clip→shadow 应裁掉影子，实际 R={bottomBelow.R}（y={bottomBelowY}）");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// 顺序规则回归（掩膜）：与矩形同规则——先 shadow 后 clip 时按原尺寸生成且不被裁（面板下方有影），
    /// 先 clip 后 shadow 时被裁（面板下方为白）。掩膜源为面板自身不透明填充。
    /// </summary>
    [Fact]
    public void MaskShadow_ClipOrder_Decides_Pixel_Clipping()
    {
        HeadlessComposition.Run(() =>
        {
            ContainerNode MakePanel(bool shadowFirst)
            {
                var panel = new ContainerNode(new FixedSize(200, 100));
                var shadow = new DropShadow(CornerRadius.Zero, ThemeShadow.Medium(dark: true))
                {
                    SourcePolicy = DropShadowSourcePolicy.InheritFromVisualContent,
                };
                var clip = new Clip(new Thickness(20, 20, 20, 20), CornerRadius.All(4));
                if (shadowFirst)
                {
                    panel.Modifiers.Add(shadow);
                    panel.Modifiers.Add(clip);
                }
                else
                {
                    panel.Modifiers.Add(clip);
                    panel.Modifiers.Add(shadow);
                }

                panel.Modifiers.Add(new Background(Color.FromRgb(0, 0, 0)));
                return panel;
            }

            ContainerNode Row(ContainerNode panel) =>
                new ContainerNode(new FixedSize(300, 100, new RowLayout()))
                {
                    Children = { new ContainerNode(new FixedSize(50, 100)), panel },
                };

            var topPanel = MakePanel(shadowFirst: true);
            var bottomPanel = MakePanel(shadowFirst: false);
            var root = new ContainerNode(new FixedSize(300, 340, new ColumnLayout()));
            root.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            root.Add(
                new ContainerNode(new FixedSize(300, 50)),
                Row(topPanel),
                new ContainerNode(new FixedSize(300, 50)),
                Row(bottomPanel));

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 300, 340);
            try
            {
                using var frame = HeadlessComposition.Render(window);
                using var frame2 = HeadlessComposition.Render(window);

                var topBelowY = (int)(topPanel.Position.Y + topPanel.Size.Height + 6);
                var topBelow = PixelReader.Read(frame2, 150, topBelowY);
                Assert.True(topBelow.R < 235, $"shadow→clip 掩膜应不裁影子，实际 R={topBelow.R}（y={topBelowY}）");

                var bottomBelowY = (int)(bottomPanel.Position.Y + bottomPanel.Size.Height + 6);
                var bottomBelow = PixelReader.Read(frame2, 150, bottomBelowY);
                Assert.True(bottomBelow.R > 250, $"clip→shadow 掩膜应裁掉影子，实际 R={bottomBelow.R}（y={bottomBelowY}）");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>调试快照回归：Node 树含 Clip 与阴影槽（层深），Visual 树含 shadow@0 角色与托管控件尺寸层。</summary>
    [Fact]
    public void DebugSnapshot_NodeAndVisualTrees_ContainClipAndShadowSlots()
    {
        HeadlessComposition.Run(() =>
        {
            var panel = new ContainerNode(new FixedSize(200, 100));
            panel.Modifiers.Add(new DropShadow(CornerRadius.All(8), ThemeShadow.Medium(dark: true))
            {
                SourcePolicy = DropShadowSourcePolicy.Rect,
            });
            panel.Modifiers.Add(new Clip(new Thickness(20, 20, 20, 20), CornerRadius.All(4)));
            panel.Modifiers.Add(new Background(Color.FromRgb(0, 0, 0)));

            var root = new ContainerNode(new FixedSize(300, 200, new ColumnLayout()));
            root.Add(new ContainerNode(new FixedSize(300, 50)));
            var row = new ContainerNode(new FixedSize(300, 100, new RowLayout()));
            row.Add(new ContainerNode(new FixedSize(50, 100)), panel);
            root.Add(row);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);
            var window = HeadlessComposition.Show(control, 300, 200);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                var nodeJson = ReactorDebug.BuildSnapshotJson("node");
                Assert.Contains("\"hostControl\"", nodeJson);
                Assert.Contains("\"topLevel\"", nodeJson);
                Assert.Contains("\"clips\"", nodeJson);
                Assert.Contains("\"shadows\"", nodeJson);
                Assert.Contains("\"depth\": 0", nodeJson);

                var visualJson = ReactorDebug.BuildSnapshotJson("visual");
                Assert.Contains("\"visualTree\"", visualJson);
                Assert.Contains("shadow@0", visualJson);
                Assert.Contains("\"role\"", visualJson);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void SpacerNode_Generates_No_Visual_And_Siblings_Sit_At_Edges()
    {
        HeadlessComposition.Run(() =>
        {
            var red = new ContainerNode(new FixedSize(20, 20));
            red.Modifiers.Add(new Background(Color.FromRgb(255, 0, 0)));
            var spacer = new SpacerNode();
            var blue = new ContainerNode(new FixedSize(20, 20));
            blue.Modifiers.Add(new Background(Color.FromRgb(0, 0, 255)));

            var root = new ContainerNode(new RowLayout());
            root.Add(red, spacer, blue);

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 100, 20);
            try
            {
                using var frame = HeadlessComposition.Render(window);

                // Spacer 不生成 CompositionVisual，兄弟仍按权重分配贴到两端。
                Assert.Null(control.GetNodeVisual(spacer));
                Assert.NotNull(control.GetNodeVisual(red));
                Assert.NotNull(control.GetNodeVisual(blue));
                AssertPixel(PixelReader.Read(frame, 10, 10), 255, 0, 0);
                AssertPixel(PixelReader.Read(frame, 90, 10), 0, 0, 255);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>节点跨页复用后撤掉 DropShadow：旧掩膜阴影槽必须清除，不得在新内容上残留残影。</summary>
    [Fact]
    public void RemovedDropShadow_Leaves_No_Residual_Shadow()
    {
        HeadlessComposition.Run(() =>
        {
            var shaper = new AvaloniaTextShaper();
            var text = new TextNode(shaper, "Elevated", TextStyle.Default);
            var card = new ContainerNode(new BoxLayout());
            card.Modifiers.Add(new Background(Color.FromRgb(255, 255, 255)));
            card.Modifiers.Add(new DropShadow(CornerRadius.All(8), ThemeShadow.Medium(false)));
            card.Add(text);

            var root = new ContainerNode(new BoxLayout());
            root.Add(card);

            var control = new CompositionRoot(shaper);
            control.SetRoot(root);

            var window = HeadlessComposition.Show(control, 200, 120);
            try
            {
                // 白底：黑阴影才可见（黑底上探针恒为 0 无区分度）。
                window.Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(255, 255, 255));
                using var before = HeadlessComposition.Render(window);
                var cardBottom = (int)Math.Ceiling(card.Position.Y + card.ArrangedSize.Height);
                var probeX = (int)(card.Position.X + card.ArrangedSize.Width / 2);
                var probeY = cardBottom + 3;
                var shadowPixel = PixelReader.Read(before, probeX, probeY);
                // 阴影存在时探针点（卡下缘外）应被压暗（非纯白窗底）。
                Assert.False(shadowPixel.R == 255 && shadowPixel.G == 255 && shadowPixel.B == 255,
                    $"expected shadow pixel below card, got {shadowPixel}");

                card.Modifiers.Set(Modifier.Empty);
                card.InvalidateDraw();
                control.InvalidateMeasure();

                using var after = HeadlessComposition.Render(window);
                var clearedPixel = PixelReader.Read(after, probeX, probeY);
                AssertPixel(clearedPixel, 255, 255, 255, tolerance: 0);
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
