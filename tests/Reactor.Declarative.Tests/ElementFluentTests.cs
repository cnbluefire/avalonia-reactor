using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>元素 fluent 扩展：保持具体类型、链顺序追加、挂载后命中口径与链顺序一致（P4）。</summary>
public sealed class ElementFluentTests
{
    [Fact]
    public void Fluent_Preserves_Type_And_Appends_In_Order_Without_Mutating_Source()
    {
        var source = new ContainerElement();
        var fluent = source.Size(100, 100).Padding(8).Background(Color.FromRgb(1, 2, 3));

        Assert.IsType<ContainerElement>(fluent);
        Assert.Empty(Collect(source.Modifier));
        Assert.Equal(
            new[] { typeof(SizeElement), typeof(PaddingElement), typeof(BackgroundElement) },
            Collect(fluent.Modifier).ConvertAll(m => m.GetType()));

        // Modifier 侧工厂与元素侧 fluent 同源：从空链起链顺序一致。
        var chain = Collect(Modifier.Empty.Padding(8).Clickable(() => { }));
        Assert.Equal(new[] { typeof(PaddingElement), typeof(ClickableElement) },
            chain.ConvertAll(m => m.GetType()));
    }

    [Fact]
    public void CompositionRef_Fluent_And_Chain_Factory_Preserve_Reference_Identity()
    {
        var reference = new CompositionRef();
        var source = new ContainerElement();

        var fluent = source.CompositionRef(reference);
        var fluentDescriptor = Assert.IsType<CompositionRefElement>(Assert.Single(Collect(fluent.Modifier)));
        Assert.Same(reference, fluentDescriptor.Ref);

        var chainDescriptor = Assert.IsType<CompositionRefElement>(
            Assert.Single(Collect(Modifier.Empty.CompositionRef(reference))));
        Assert.Equal(fluentDescriptor, chainDescriptor);
        Assert.NotEqual(fluentDescriptor, new CompositionRefElement(new CompositionRef()));
    }

    [Fact]
    public void Padding_Outside_Clickable_Clickable_Hit_Area_Excludes_Padding()
    {
        var clicks = 0;
        var root = Mount(new FluentComponent(true, () => clicks++));
        var processor = new PointerInputEventProcessor();

        // Padding 在外、Clickable 在内：命中区只剩内容区（20..80），按在边距上不触发。
        Send(processor, root, PointerEventType.Press, new Point(5, 5));
        Send(processor, root, PointerEventType.Release, new Point(5, 5));
        Assert.Equal(0, clicks);

        Send(processor, root, PointerEventType.Press, new Point(50, 50));
        Send(processor, root, PointerEventType.Release, new Point(50, 50));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Clickable_Outside_Padding_Clickable_Hit_Area_Includes_Padding()
    {
        var clicks = 0;
        var root = Mount(new FluentComponent(false, () => clicks++));
        var processor = new PointerInputEventProcessor();

        // Clickable 在外：整块 100×100（含边距）都可点。
        Send(processor, root, PointerEventType.Press, new Point(5, 5));
        Send(processor, root, PointerEventType.Release, new Point(5, 5));
        Assert.Equal(1, clicks);
    }

    static List<Modifier> Collect(Modifier modifier)
    {
        var list = new List<Modifier>();
        modifier.Collect(list);
        return list;
    }

    static Node Mount(Element element)
    {
        var scheduler = new ManualRecomposerScheduler();
        var engine = new ComponentEngine(element, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        return root;
    }

    static void Send(PointerInputEventProcessor processor, Node root, PointerEventType type, Point position)
    {
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            }));
    }

    private sealed record FluentComponent(bool paddingOutside, Action onClick) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var box = new ContainerElement().Size(100, 100);
            return paddingOutside
                ? box.Padding(20).Clickable(onClick)
                : box.Clickable(onClick).Padding(20);
        }
    }
}
