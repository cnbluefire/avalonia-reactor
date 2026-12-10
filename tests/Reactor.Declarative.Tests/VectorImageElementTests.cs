using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>矢量图元素：工厂创建与更新同步（Image/Stretch/Tint/DesiredSize）。</summary>
public sealed class VectorImageElementTests
{
    static VectorImage Heart(Color fill) =>
        new VectorImageBuilder("heart").AddPath("M0 0H24V24H0Z", fill: fill).Build();

    [Fact]
    public void Create_Maps_Element_To_Node()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var image = Heart(Color.FromRgb(1, 2, 3));
        var element = new VectorImageElement
        {
            Image = image,
            TintColor = Color.FromRgb(255, 0, 0),
            Stretch = Stretch.Fill,
            DesiredSize = new Size(32, 32),
            ContentDescription = "心形",
        };

        var node = Assert.IsType<VectorImageNode>(factory.Create(element));

        Assert.Same(image, node.Image);
        Assert.Equal(Color.FromRgb(255, 0, 0), node.TintColor);
        Assert.Equal(Stretch.Fill, node.Stretch);
        Assert.Equal(new Size(32, 32), node.DesiredSize);
    }

    [Fact]
    public void Update_Syncs_Changed_Properties()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var first = Heart(Color.FromRgb(1, 2, 3));
        var second = Heart(Color.FromRgb(4, 5, 6));
        var element = new VectorImageElement { Image = first };
        var node = Assert.IsType<VectorImageNode>(factory.Create(element));

        factory.Update(node, element with
        {
            Image = second,
            TintColor = Color.FromRgb(9, 9, 9),
            Stretch = Stretch.None,
            ContentDescription = "更新后",
        });

        Assert.Same(second, node.Image);
        Assert.Equal(Color.FromRgb(9, 9, 9), node.TintColor);
        Assert.Equal(Stretch.None, node.Stretch);
    }
}
