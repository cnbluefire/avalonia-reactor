using System;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative.Tests;

/// <summary>LocalTextStyle 环境继承：TextStyleScope 压栈期间子孙文本逐字段继承（更近者胜、自身指定胜过环境）。</summary>
public sealed class LocalTextStyleTests
{
    static (ComponentEngine Engine, ManualRecomposerScheduler Scheduler) Mount(Element root)
    {
        var scheduler = new ManualRecomposerScheduler();
        var engine = new ComponentEngine(root, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        return (engine, scheduler);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static TextNode FindText(Node root, string value)
    {
        if (root is TextNode text && text.Text == value)
            return text;

        foreach (var child in root.Children)
        {
            try { return FindText(child, value); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到文本 {value}。");
    }

    [Fact]
    public void Provider_Family_And_Size_Inherit_To_Plain_Text()
    {
        var (engine, _) = Mount(new Host(
            new TextStyleScope
            {
                Style = new TextStyle("Consolas", 20),
                Children = new Element[] { new Text { Value = "继承文本" } },
            }));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = FindText(root, "继承文本");
        Assert.Equal("Consolas", node.Style.FontFamily);
        Assert.Equal(20, node.Style.FontSize);
    }

    [Fact]
    public void Nested_Provider_Nearer_Wins_Per_Field()
    {
        var (engine, _) = Mount(new Host(
            new TextStyleScope
            {
                Style = new TextStyle("Consolas", 20),
                Children = new Element[]
                {
                    new TextStyleScope
                    {
                        Style = new TextStyle(null, 9),
                        Children = new Element[] { new Text { Value = "嵌套文本" } },
                    },
                },
            }));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = FindText(root, "嵌套文本");
        Assert.Equal("Consolas", node.Style.FontFamily);
        Assert.Equal(9, node.Style.FontSize);
    }

    [Fact]
    public void Own_Specified_Wins_Over_Provider()
    {
        var (engine, _) = Mount(new Host(
            new TextStyleScope
            {
                Style = new TextStyle("Consolas", 20),
                Children = new Element[]
                {
                    new Text
                    {
                        Value = "自有样式",
                        Style = new TextStyle("Arial", 12),
                    },
                },
            }));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = FindText(root, "自有样式");
        Assert.Equal("Arial", node.Style.FontFamily);
        Assert.Equal(12, node.Style.FontSize);
    }

    [Fact]
    public void Builder_Text_Inherits_Provider_Family()
    {
        var (engine, _) = Mount(new Host(
            new TextStyleScope
            {
                Style = new TextStyle("Consolas", 20),
                Children = new Element[]
                {
                    new ButtonHost(),
                },
            }));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        // 按钮标签构建器以 LocalTextStyle.Current 为基底（with 表达式保留未指定字段）。
        var node = FindText(root, "按钮标签");
        Assert.Equal("Consolas", node.Style.FontFamily);
    }

    [Fact]
    public void No_Provider_Leaves_Fields_Unspecified_And_Measures()
    {
        var (engine, _) = Mount(new Host(new Text { Value = "裸文本" }));
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = FindText(root, "裸文本");
        Assert.Null(node.Style.FontFamily);
        Assert.True(node.ArrangedSize.Height > 0);
    }

    private sealed record Host(Element Child) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) => Child;
    }

    private sealed record ButtonHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Button(ButtonVariant.Filled, () => { }, true, false, new Element[] { new Text { Value = "按钮标签" } });
    }
}
