using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>浮层节点契约：摆放/钳制、外点关闭与模态拦截、Escape、关闭态零拦截。</summary>
public sealed class PopupTests
{
    [Fact]
    public void Placement_BottomRight_Positions_Content_At_Host_Corner()
    {
        var dismissed = 0;
        var (root, popup, content, _) = Build(placement: PopupPlacement.BottomRight, onDismiss: () => dismissed++);
        Layout(root);

        Assert.Equal(new Size(200, 200), popup.MeasuredSize);
        Assert.Equal(120, content.Position.X);
        Assert.Equal(160, content.Position.Y);
    }

    [Fact]
    public void Outside_Press_Dismisses_And_Blocks_Underlying()
    {
        var dismissed = 0;
        var (root, _, _, underLog) = Build(onDismiss: () => dismissed++);
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Press(processor, root, new Point(190, 190));

        Assert.Equal(1, dismissed);
        Assert.Empty(underLog); // 模态：下层兄弟不在命中路径，收不到任何事件。
    }

    [Fact]
    public void Inside_Press_Does_Not_Dismiss()
    {
        var dismissed = 0;
        var (root, _, _, _) = Build(onDismiss: () => dismissed++);
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Press(processor, root, new Point(40, 20));

        Assert.Equal(0, dismissed);
    }

    [Fact]
    public void Outside_Press_Ignored_When_DismissOnOutsideClick_False()
    {
        var dismissed = 0;
        var (root, popup, _, underLog) = Build(onDismiss: () => dismissed++, dismissOnOutsideClick: false);
        Layout(root);

        Press(new PointerInputEventProcessor(), root, new Point(190, 190));

        Assert.Equal(0, dismissed);
        Assert.NotNull(popup);
        Assert.Empty(underLog); // 仍模态拦截，只是没被请求关闭。
    }

    [Fact]
    public void Escape_Dismisses_When_Focus_Inside_Popup()
    {
        var dismissed = 0;
        var (root, _, content, _) = Build(onDismiss: () => dismissed++);
        Layout(root);

        var focusable = new Focusable();
        content.Modifiers.Add(focusable);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(focusable));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void Closed_Popup_Does_Not_Block_Underlying()
    {
        var dismissed = 0;
        var (root, popup, _, underLog) = Build(onDismiss: () => dismissed++, withContent: false);
        Layout(root);

        Assert.Equal(new Size(0, 0), popup.MeasuredSize);

        Press(new PointerInputEventProcessor(), root, new Point(100, 100));

        Assert.Equal(0, dismissed);
        Assert.Contains(underLog, e => e.Pass == PointerEventPass.Main && e.Type == PointerEventType.Press);
    }

    static (ContainerNode Root, PopupNode Popup, FixedNode Content, List<(PointerEventPass Pass, PointerEventType Type)> UnderLog)
        Build(
            Action onDismiss,
            PopupPlacement placement = PopupPlacement.TopLeft,
            bool dismissOnOutsideClick = true,
            bool withContent = true)
    {
        var underLog = new List<(PointerEventPass, PointerEventType)>();
        var under = new FixedNode(new Size(200, 200));
        under.Modifiers.Add(new RecordingPointerNode(underLog));

        var content = new FixedNode(new Size(80, 40));
        var popup = new PopupNode
        {
            Placement = placement,
            OffsetX = 10,
            OffsetY = 10,
            DismissOnOutsideClick = dismissOnOutsideClick,
            OnDismissRequest = onDismiss,
        };
        if (withContent)
            popup.Add(content);

        var root = new ContainerNode(new BoxLayout());
        root.Add(under, popup);
        return (root, popup, content, underLog);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Tight(200, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void Press(PointerInputEventProcessor processor, Node root, Point point) =>
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[]
            {
                new PointerInputChange(1, point, point, pressed: true, previousPressed: false),
            }));

    /// <summary>记录指针节点（下层是否收到事件的探针）。</summary>
    private sealed class RecordingPointerNode(
        List<(PointerEventPass Pass, PointerEventType Type)> log) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size) =>
            log.Add((pass, pointerEvent.Type));
    }
}
