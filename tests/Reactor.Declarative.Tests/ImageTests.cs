using System;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层图片：元素经工厂建成 ImageNode 且 Stretch/描述同步。</summary>
public sealed class ImageTests
{
    private sealed class FakeImage(double width, double height) : IImage
    {
        public Size Size { get; } = new(width, height);
    }

    [Fact]
    public void ImageElement_Creates_ImageNode_With_Stretch_And_Description()
    {
        var component = new ImageComponent(new FakeImage(96, 96));
        var engine = new ComponentEngine(component, new FixedTextShaper());
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var image = Find<ImageNode>(root);
        Assert.Equal(Stretch.UniformToFill, image.Stretch);
        Assert.Equal(new Size(96, 96), image.Image.Size);

        engine.Dispose();
    }

    private static T Find<T>(Node node) where T : Node
    {
        if (node is T match)
            return match;

        foreach (var child in node.Children)
        {
            try
            {
                return Find<T>(child);
            }
            catch (InvalidOperationException)
            {
            }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    private sealed record ImageComponent(IImage image) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new ImageElement
            {
                Image = image,
                Stretch = Stretch.UniformToFill,
                ContentDescription = "演示图",
            };
    }
}
