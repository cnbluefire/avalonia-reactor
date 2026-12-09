using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;

namespace Reactor.Demo;

/// <summary>
/// <c>--layerlab</c>：受控实验，验证“改层变换不重录内容”。
///
/// 在 headless 窗口里挂真实的 <see cref="CompositionRoot"/>，给一个节点加
/// <see cref="GraphicsLayer"/> 和计数 modifier，然后分三段统计该节点自身内容的录制次数：
/// <list type="number">
/// <item>稳态：反复同步合成树，不应重录；</item>
/// <item>只改 <see cref="GraphicsLayer.Transform"/>，不应重录；</item>
/// <item>显式 <see cref="Node.InvalidateDraw"/>，应重录一次且之后稳定。</item>
/// </list>
/// </summary>
public static class LayerLab
{
    private const int Frames = 24;

    public static int Run()
    {
        var exit = 1;
        HeadlessUnitTestSession.StartNew(typeof(HeadlessAppBuilder))
            .Dispatch(() => exit = RunCore(), CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        return exit;
    }

    private static int RunCore()
    {
        var host = new ReactorHost(new DemoComponent(), new AvaloniaTextShaper());
        host.Mount();

        var surface = new CompositionRoot(new AvaloniaTextShaper());
        surface.SetRoot(host.Root!);

        var window = new Window
        {
            Width = 900,
            Height = 640,
            Background = new SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
            Content = surface,
        };

        window.Show();
        try
        {
            // 先让窗口挂上 compositor，CompositionNodeTree 才会存在。
            PumpFrame();

            var target = FindAll(host.Root!).FirstOrDefault(n => n.Modifiers.Find<Clickable>() is not null);
            if (target is null)
            {
                Console.WriteLine("FAIL 找不到示例按钮节点。");
                return 1;
            }

            var counter = new DrawCounter();
            target.Modifiers.Add(counter);

            var layer = new GraphicsLayer();
            target.Modifiers.Add(layer);
            surface.InvalidateReactor();

            // phase 0：只同步，不改任何失效状态。
            var baseline = counter.Count;
            for (var i = 0; i < Frames; i++)
                surface.InvalidateReactor();

            var steady = counter.Count;

            // phase 1：只改合成层变换，不碰 Node 的内容/测量失效。
            for (var i = 0; i < Frames; i++)
            {
                layer.Transform = Matrix3x2.CreateTranslation(0, (float)Math.Sin(i * 0.35) * 10);
                surface.InvalidateReactor();
            }

            var transformed = counter.Count;

            // phase 2：显式要求重录自身内容。
            target.InvalidateDraw();
            surface.InvalidateReactor();
            var invalidated = counter.Count;

            // 再同步若干次，确认重录后回到稳态。
            for (var i = 0; i < Frames; i++)
                surface.InvalidateReactor();
            var settled = counter.Count;

            Console.WriteLine($"phase 0 steady      records={steady - baseline}");
            Console.WriteLine($"phase 1 transform   records={transformed - steady}");
            Console.WriteLine($"phase 2 invalidate  records={invalidated - transformed}");
            Console.WriteLine($"phase 3 settle      records={settled - invalidated}");
            Console.WriteLine();
            Console.WriteLine($"RESULT baseline={baseline} steady={steady} transform={transformed} invalidate={invalidated} settled={settled}");
            Console.WriteLine("EXPECT steady=0, transform=0, invalidate=1, settle=0");

            var ok = steady == baseline &&
                transformed == steady &&
                invalidated == transformed + 1 &&
                settled == invalidated;

            Console.WriteLine(ok ? "PASS" : "FAIL");
            return ok ? 0 : 1;
        }
        finally
        {
            window.Close();
            host.Dispose();
        }
    }

    private static void PumpFrame()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static System.Collections.Generic.IEnumerable<Node> FindAll(Node root)
    {
        yield return root;
        foreach (var child in root.Children)
        foreach (var node in FindAll(child))
            yield return node;
    }

    /// <summary>只统计“这个节点的自身内容被录制了多少次”，不改变绘制结果。</summary>
    private sealed class DrawCounter : ModifierNode
    {
        public int Count;

        public override void Draw(DrawScope scope, DrawNext next)
        {
            Count++;
            next(scope);
        }
    }
}
