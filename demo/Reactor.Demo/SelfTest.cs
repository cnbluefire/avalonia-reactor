using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Demo;

/// <summary>
/// <c>--selftest</c>：不创建窗口、不启动 Avalonia，只用 Core + 声明层验证
/// 布局、命中、指针手势、绘制指令和示例树。输出与进程退出码适合 CI 直接判断。
/// </summary>
public static class SelfTest
{
    private static int _checks;
    private static int _failures;

    public static int Run()
    {
        _checks = 0;
        _failures = 0;

        ColumnStacking();
        PaddingLayout();
        ClickThroughPointerProcessor();
        ModifierOrderChangesHitArea();
        ClipExcludesOutside();
        DrawListHasTextAndFill();
        DemoTreeLaysOutAndClicks();
        RecomposerBatching();

        Console.WriteLine();
        Console.WriteLine(_failures == 0
            ? $"PASS  {_checks} checks"
            : $"FAIL  {_failures} of {_checks} checks failed");

        return _failures == 0 ? 0 : 1;
    }

    private static void ColumnStacking()
    {
        var column = new ContainerNode(new ColumnLayout(10)).Add(
            new ContainerNode(new FixedSize(50, 20)),
            new ContainerNode(new FixedSize(50, 30)));

        LayoutLoose(column, 200, 200);

        Check("column.size", Near(column.Size.Width, 50) && Near(column.Size.Height, 60), column.Size.ToString());
        Check("column.child1.y", Near(column.Children[1].Position.Y, 30), column.Children[1].Position.Y.ToString("0.#"));
    }

    private static void PaddingLayout()
    {
        var box = new ContainerNode(new BoxLayout())
            .Add(new ContainerNode(new FixedSize(100, 40)));
        box.Modifiers.Add(new PaddingModifierNode(Thickness.All(10)));

        LayoutLoose(box, 400, 400);

        Check("padding.size", Near(box.Size.Width, 120) && Near(box.Size.Height, 60), box.Size.ToString());
        Check(
            "padding.child.offset",
            Near(box.Children[0].Position.X, 10) && Near(box.Children[0].Position.Y, 10));
    }

    private static void ClickThroughPointerProcessor()
    {
        var clicks = 0;
        var button = new ContainerNode(new FixedSize(80, 32));
        button.Modifiers.Add(new Clickable(() => clicks++));
        Layout(button, 80, 32);

        var processor = new PointerInputEventProcessor();
        Press(processor, button, new Point(10, 10));
        Release(processor, button, new Point(10, 10));

        Check("click.count", clicks == 1, clicks.ToString());
        Check("click.released", !processor.HasPointerPath);
    }

    private static void ModifierOrderChangesHitArea()
    {
        // Padding(8).Clickable{}：点击区是内容区 (8,8)-(32,32)。
        var insidePadding = new ContainerNode(new FixedSize(40, 40));
        insidePadding.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        insidePadding.Modifiers.Add(new Clickable());
        Layout(insidePadding, 40, 40);

        // Clickable{}.Padding(8)：点击区是整个 40×40，包含内边距。
        var outsidePadding = new ContainerNode(new FixedSize(40, 40));
        outsidePadding.Modifiers.Add(new Clickable());
        outsidePadding.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        Layout(outsidePadding, 40, 40);

        Check("hit.padding-outer", insidePadding.HitTest(new Point(4, 4)).Paths.Count == 0);
        Check("hit.clickable-outer", outsidePadding.HitTest(new Point(4, 4)).Paths.Count == 1);
        Check(
            "hit.both-center",
            insidePadding.HitTest(new Point(20, 20)).Paths.Count == 1 &&
            outsidePadding.HitTest(new Point(20, 20)).Paths.Count == 1);
    }

    private static void ClipExcludesOutside()
    {
        var container = new ContainerNode(new FixedSize(50, 50));
        container.Modifiers.Add(new Clickable());
        container.Modifiers.Add(new Clip(Thickness.All(10)));
        Layout(container, 50, 50);

        Check("clip.inside", container.HitTest(new Point(20, 20)).Paths.Count == 1);
        Check("clip.outside", container.HitTest(new Point(2, 2)).Paths.Count == 0);
    }

    private static void DrawListHasTextAndFill()
    {
        var host = new ReactorHost(new DemoComponent(), new FixedTextShaper());
        host.Mount();
        var root = host.Root!;
        Layout(root, 900, 640);

        var list = new DrawList();
        root.Draw(list, new DrawContext());

        Check("draw.count", list.Count > 5, list.Count.ToString());
        Check("draw.text", list.Ops.OfType<DrawTextOp>().Any());
        Check("draw.fill", list.Ops.OfType<FillRoundedRectOp>().Any());
        Check("draw.balanced", Balanced(list), "push/pop mismatch");
    }

    private static void DemoTreeLaysOutAndClicks()
    {
        var host = new ReactorHost(new DemoComponent(), new FixedTextShaper());
        host.Mount();
        var root = host.Root!;
        Layout(root, 900, 640);

        Check("demo.root.size", Near(root.Size.Width, 900) && Near(root.Size.Height, 640), root.Size.ToString());

        var button = FindAll(root).FirstOrDefault(n => n.Modifiers.Find<Clickable>() is not null);
        Check("demo.button.found", button is not null);
        if (button is null)
            return;

        var center = new Point(
            button.Position.X + button.Size.Width / 2,
            button.Position.Y + button.Size.Height / 2);

        var processor = new PointerInputEventProcessor();
        Press(processor, root, center);
        Release(processor, root, center);

        var counter = FindAll(root).OfType<TextNode>().FirstOrDefault(t => t.Text.StartsWith("点击：", StringComparison.Ordinal));
        Check("demo.counter.changed", counter?.Text == "点击：1 次", counter?.Text ?? "<missing>");
    }

    private static void RecomposerBatching()
    {
        var component = new TickComponent();
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ReactorHost(component, new FixedTextShaper(), scheduler: scheduler);
        host.Mount();

        var afterMount = host.CompositionCount;

        component.Bump();
        component.Bump();
        component.Bump();

        var beforeFrame = host.CompositionCount;
        var pendingBeforeFrame = host.HasPendingRecomposition;

        scheduler.RunFrame();

        var afterFrame = host.CompositionCount;

        Check(
            "recomposer.batch",
            afterMount == 1 && beforeFrame == 1 && pendingBeforeFrame && afterFrame == 2,
            $"mount={afterMount} before={beforeFrame} pending={pendingBeforeFrame} after={afterFrame}");
    }

    private static void Press(PointerInputEventProcessor processor, Node root, Point point) =>
        processor.Process(
            root,
            new PointerEvent(
                PointerEventType.Press,
                new[] { new PointerInputChange(1, point, point, true, false) }));

    private static void Release(PointerInputEventProcessor processor, Node root, Point point) =>
        processor.Process(
            root,
            new PointerEvent(
                PointerEventType.Release,
                new[] { new PointerInputChange(1, point, point, false, true) }));

    private static IEnumerable<Node> FindAll(Node root)
    {
        yield return root;
        foreach (var child in root.Children)
        foreach (var node in FindAll(child))
            yield return node;
    }

    private static void Layout(Node root, double width, double height)
    {
        root.Measure(Constraints.Tight(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private static void LayoutLoose(Node root, double width, double height)
    {
        root.Measure(Constraints.Loose(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private static bool Balanced(DrawList list)
    {
        var depth = 0;
        foreach (var op in list.Ops)
        {
            if (op is PushClipOp or PushTransformOp)
                depth++;
            else if (op is PopOp)
                depth--;

            if (depth < 0)
                return false;
        }

        return depth == 0;
    }

    /// <summary>计数组件：供 <see cref="RecomposerBatching"/> 验证同批多次写入只组合一次。</summary>
    private sealed class TickComponent : Component
    {
        private Action<int>? _setCount;

        public void Bump()
        {
            if (_setCount is null)
                throw new InvalidOperationException("尚未挂载");
            _setCount(_count + 1);
        }

        private int _count;

        public override Element Render()
        {
            var (count, setCount) = UseState(0);
            _count = count;
            _setCount = setCount;
            return new TextElement { Text = count.ToString() };
        }
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.01;

    private static void Check(string name, bool ok, string detail = "")
    {
        _checks++;
        if (ok)
        {
            Console.WriteLine($"  ok   {name}");
            return;
        }

        _failures++;
        Console.WriteLine($"  FAIL {name}  {detail}");
    }
}
