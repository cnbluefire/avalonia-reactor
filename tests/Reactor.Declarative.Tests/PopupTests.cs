using System;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>声明层浮层：外点关闭翻转打开状态后内容离开节点树。</summary>
public sealed class PopupTests
{
    [Fact]
    public void Popup_Outside_Press_Closes_Via_Dismiss_Callback()
    {
        var scheduler = new ManualRecomposerScheduler();
        var component = new PopupComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = Find<PopupNode>(root);
        Assert.Single(popup.Children);

        var processor = new PointerInputEventProcessor();
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[]
            {
                // 宿主 200x200，内容在 (10,10) 起 80x40：点 (190,190) 为外点。
                new PointerInputChange(1, new Point(190, 190), new Point(190, 190), pressed: true, previousPressed: false),
            }));
        scheduler.RunFrame();

        Assert.Empty(popup.Children);
    }

    [Fact]
    public void Popup_FocusTrapping_Passes_Through_Factory()
    {
        var scheduler = new ManualRecomposerScheduler();
        var component = new TrappingPopupComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var popup = Find<PopupNode>(engine.Root!);
        Assert.True(popup.FocusTrapping);
    }

    [Fact]
    public void Dialog_Enter_Triggers_Default_Button_Element()
    {
        Confirmed = false;
        OtherClicked = false;
        var scheduler = new ManualRecomposerScheduler();
        var component = new DialogComponent();
        using var engine = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();

        var root = engine.Root!;
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var popup = Find<PopupNode>(root);
        Assert.NotNull(popup.DefaultButton);
        Assert.True(popup.DefaultButton!.IsDefault);

        var handles = FindAllHandles(root);
        Assert.Equal(2, handles.Count);
        var other = handles.Single(b => !ReferenceEquals(b, popup.DefaultButton));

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(other.Focusable));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        scheduler.RunFrame();

        Assert.True(Confirmed);
        Assert.False(OtherClicked);
        Assert.Empty(popup.Children);
    }

    static System.Collections.Generic.List<ButtonHandle> FindAllHandles(Node node)
    {
        var result = new System.Collections.Generic.List<ButtonHandle>();
        Collect(node);
        return result;

        void Collect(Node current)
        {
            if (current.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ButtonHandle handle)
                result.Add(handle);
            foreach (var child in current.Children)
                Collect(child);
        }
    }

    private static bool Confirmed;
    private static bool OtherClicked;

    private sealed class DialogComponent : Component
    {
        private readonly ButtonComponent _confirmButton = new();
        private readonly ButtonComponent _otherButton = new();

        public override Element Render()
        {
            var (open, setOpen) = UseState(true);

            var confirm = new ComponentElement<ButtonProps>(_confirmButton, new ButtonProps(
                ButtonVariant.Filled,
                () =>
                {
                    Confirmed = true;
                    setOpen(false);
                },
                true, true,
                new Element[] { new TextElement { Text = "确定" } }));

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(300, 200),
                Children = new Element[]
                {
                    new PopupElement
                    {
                        IsOpen = open,
                        FocusTrapping = true,
                        DefaultButton = confirm,
                        OnDismissRequest = () => setOpen(false),
                        Content = new ContainerElement
                        {
                            Layout = LayoutKind.Column,
                            Children = new Element[]
                            {
                                new ComponentElement<ButtonProps>(_otherButton, new ButtonProps(
                                    ButtonVariant.Filled, () => OtherClicked = true, true, false,
                                    new Element[] { new TextElement { Text = "其他" } })),
                                confirm,
                            },
                        },
                    },
                },
            };
        }
    }

    private sealed class TrappingPopupComponent : Component
    {
        public override Element Render() =>
            new PopupElement
            {
                IsOpen = true,
                FocusTrapping = true,
                Content = new TextElement { Text = "对话框" },
            };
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

    private sealed class PopupComponent : Component
    {
        public override Element Render()
        {
            var (open, setOpen) = UseState(true);

            return new ContainerElement
            {
                Layout = LayoutKind.Box,
                Modifier = new SizeElement(200, 200),
                Children = new Element[]
                {
                    new PopupElement
                    {
                        IsOpen = open,
                        OffsetX = 10,
                        OffsetY = 10,
                        OnDismissRequest = () => setOpen(false),
                        Content = new TextElement { Text = "浮层内容" },
                    },
                },
            };
        }
    }
}
