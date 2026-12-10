using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>下拉框契约：展开选中项居中对齐、点选回写索引并关闭、锚点再点关闭、可编辑形态点选回写文本。</summary>
public sealed class ComboBoxTests
{
    [Fact]
    public void Expand_Centers_Selected_Item_On_Anchor_Center()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 1, padded: true), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        // 点选择头展开（上方 100 内边距使锚点中心在 y=116）。
        Click(processor, root, new Point(100, 116));
        scheduler.RunFrame();
        Layout(root);

        var popup = Find<PopupNode>(root);
        Assert.Single(popup.Children);
        var panel = popup.Children[0];
        // 选中项（第二项）中心压住锚点中心 116：面板顶 = 116 − (36 + 18) = 62。
        Assert.Equal(62, panel.Position.Y);
        Assert.Equal(98, panel.Children[1].Position.Y);
    }

    [Fact]
    public void Click_Item_Selects_And_Closes()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();
        Layout(root);

        // 选中项 0 居中：面板顶 = 16 − 18 = −2 → 钳 0；第二项中心 y = 36 + 18 = 54。
        Click(processor, root, new Point(10, 54));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        Assert.Empty(Find<PopupNode>(root).Children);
        Assert.Equal("乙", Find<ExposedDropdownAnchorNode>(root).Text);
    }

    [Fact]
    public void Click_Anchor_Again_Closes()
    {
        Selected = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new Host(initial: 0), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();
        Layout(root);
        Assert.Single(Find<PopupNode>(root).Children);

        Click(processor, root, new Point(100, 16));
        scheduler.RunFrame();

        Assert.Empty(Find<PopupNode>(root).Children);
    }

    [Fact]
    public void Editable_Click_Option_Selects_Index_And_Text()
    {
        Selected = null;
        TypedText = null;
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new EditableHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        Layout(root);
        var processor = new PointerInputEventProcessor();

        // 点选择头右侧箭头区展开（文本为空、不过滤）。
        Click(processor, root, new Point(180, 16));
        scheduler.RunFrame();
        Layout(root);

        var popup = Find<PopupNode>(root);
        Assert.Single(popup.Children);

        // 贴边下落：面板顶 = 选择头下沿 32；第二项中心 y = 32 + 36 + 18 = 86。
        Click(processor, root, new Point(10, 86));
        scheduler.RunFrame();

        Assert.Equal(1, Selected);
        Assert.Equal("乙", TypedText);
        Assert.Empty(popup.Children);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position);
        Send(processor, root, PointerEventType.Release, position);
    }

    static void Send(PointerInputEventProcessor processor, Node root, PointerEventType type, Point position) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            }));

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

    private static int? Selected;
    private static string? TypedText;

    private sealed class Host(int initial, bool padded = false) : Component
    {
        public override Element Render()
        {
            var (selected, setSelected) = UseState(initial);
            Element combo = ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                });

            return padded
                ? new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new PaddingElement(new Thickness(0, 100, 0, 0)),
                    Children = new[] { combo },
                }
                : combo;
        }
    }

    private sealed class EditableHost : Component
    {
        public override Element Render()
        {
            var (selected, setSelected) = UseState(-1);
            var (text, setText) = UseState(string.Empty);

            return ComboBox(
                new[] { "甲", "乙", "丙" }, selected,
                index =>
                {
                    Selected = index;
                    setSelected(index);
                },
                isEditable: true,
                text: text,
                onTextChange: value =>
                {
                    TypedText = value;
                    setText(value);
                });
        }
    }
}
