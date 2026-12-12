using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class FocusTests
{
    [Fact]
    public void RequestFocus_Sets_Active_State_And_Path()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var states = new List<FocusState>();
        firstFocus.FocusStateChanged += states.Add;

        var owner = new FocusOwner(root);

        Assert.True(owner.RequestFocus(firstFocus));
        Assert.Same(firstFocus, owner.Focused);
        Assert.True(firstFocus.IsFocused);
        Assert.Equal(FocusState.Active, firstFocus.FocusState);
        Assert.Equal(FocusState.Inactive, secondFocus.FocusState);
        Assert.Equal(new[] { root, first }, owner.ActiveFocusPath);

        Assert.True(owner.RequestFocus(secondFocus));
        Assert.Same(secondFocus, owner.Focused);
        Assert.False(firstFocus.IsFocused);
        Assert.Equal(FocusState.Inactive, firstFocus.FocusState);
        Assert.Equal(FocusState.Active, secondFocus.FocusState);
        Assert.Equal(new[] { root, second }, owner.ActiveFocusPath);

        Assert.Equal(new[] { FocusState.Active, FocusState.Inactive }, states);
    }

    [Fact]
    public void RequestFocus_Rejects_Hidden_And_NonFocusable_Targets()
    {
        var (root, first, second, third) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);
        var thirdFocus = AddFocusable(third);
        thirdFocus.CanFocus = false;

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        second.IsVisible = false;
        Assert.False(owner.RequestFocus(secondFocus));
        Assert.Same(firstFocus, owner.Focused);

        Assert.False(owner.RequestFocus(thirdFocus));
        Assert.Same(firstFocus, owner.Focused);
    }

    /// <summary>回归：FocusableElement 预置实例（existingNode）构造时接好的 InteractionSource
    /// 不得被描述符 Apply 以 null 覆盖——覆盖会让焦点环永远读不到聚焦态（Tab 无环的根因）。</summary>
    [Fact]
    public void FocusableElement_Preserves_Preset_InteractionSource()
    {
        var source = new InteractionSource();
        var focusable = new Focusable { InteractionSource = source };
        var node = new ContainerNode(new BoxLayout());

        node.Modifiers.Set(new FocusableElement(existingNode: focusable));
        Assert.Same(focusable, node.Modifiers.Find<Focusable>());
        Assert.Same(source, focusable.InteractionSource);

        // 描述符变化触发 Update 后同样不得清掉来源。
        node.Modifiers.Set(new FocusableElement(canFocus: false, existingNode: focusable));
        Assert.Same(source, focusable.InteractionSource);
        Assert.False(focusable.CanFocus);
    }

    [Fact]
    public void Save_And_RestoreSavedFocus_RoundTrips()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);
        var owner = new FocusOwner(root);

        Assert.True(owner.RequestFocus(secondFocus));
        owner.SaveFocusForRestore();
        owner.ClearFocus();
        Assert.False(secondFocus.IsFocused);

        Assert.True(owner.RestoreSavedFocus());
        Assert.True(secondFocus.IsFocused);
        Assert.False(firstFocus.IsFocused);
    }

    /// <summary>焦点来源门控（焦点框只认键盘）：编程式落焦不标键盘位，Tab 遍历与键盘派发标键盘位，
    /// 逻辑焦点（IsFocused）在三种来源下均为真。</summary>
    [Fact]
    public void KeyboardOrigin_Only_Marks_Traversal_And_KeyDispatch()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);
        var owner = new FocusOwner(root);

        Assert.True(owner.RequestFocus(firstFocus));
        Assert.True(firstFocus.IsFocused);
        Assert.False(firstFocus.IsKeyboardFocused);

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.Same(secondFocus, owner.Focused);
        Assert.False(firstFocus.IsKeyboardFocused);
        Assert.True(secondFocus.IsKeyboardFocused);

        // 键盘派发里的 Shift+Tab 同样是键盘来源（回到首项并亮框；末项正向 Tab 是越界不回卷）。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown, KeyboardModifiers.Shift)));
        Assert.Same(firstFocus, owner.Focused);
        Assert.True(firstFocus.IsKeyboardFocused);
        Assert.False(secondFocus.IsKeyboardFocused);
    }

    /// <summary>指针按下是来源：点击落焦不亮框；已键盘亮框的元素被再次点中时框熄灭（同目标来源翻转）。</summary>
    [Fact]
    public void PointerPress_Origin_NoRing_And_Flips_Keyboard_Ring_Off()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);
        // 命中路径只收带指针输入修饰的节点：两行都挂 Clickable 才会被点中。
        first.Modifiers.Add(new Clickable());
        second.Modifiers.Add(new Clickable());
        var owner = new FocusOwner(root);
        var processor = new PointerInputEventProcessor();

        static PointerEvent PressAt(Point position) => new(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, position, position, pressed: true, previousPressed: false) });

        processor.Process(root, PressAt(new Point(10, 10)));
        Assert.Same(firstFocus, owner.Focused);
        Assert.True(firstFocus.IsFocused);
        Assert.False(firstFocus.IsKeyboardFocused);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));
        Assert.Same(secondFocus, owner.Focused);
        Assert.True(secondFocus.IsKeyboardFocused);

        // 再点中同一元素：焦点不变，来源翻为指针，键盘位熄灭。
        processor.Process(root, PressAt(new Point(30, 10)));
        Assert.Same(secondFocus, owner.Focused);
        Assert.True(secondFocus.IsFocused);
        Assert.False(secondFocus.IsKeyboardFocused);
    }

    /// <summary>获取焦点的元素自动移入视口（BringIntoViewOnFocusChange）：视口外元素被聚焦时
    /// 祖先滚动器最小滚动把它带入可见区；已聚焦元素重复请求不再滚动。</summary>
    [Fact]
    public void RequestFocus_Brings_BelowFold_Target_Into_View()
    {
        var first = new FixedNode(new Size(100, 36));
        var second = new FixedNode(new Size(100, 36));
        var secondFocus = AddFocusable(second);
        var column = new ContainerNode(new ColumnLayout());
        column.Add(first, second);
        var state = new ScrollState();
        var scroll = new ScrollNode(state);
        scroll.Add(column);
        scroll.Measure(Constraints.Tight(100, 36), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(scroll);

        Assert.True(owner.RequestFocus(secondFocus));

        Assert.Equal(36, state.Offset);
        scroll.Place(Point.Zero, new PlacementContext());
        Assert.Equal(0, second.Position.Y);

        // 手动滚走后再请求同一目标：不重复滚动（早退路径）。
        state.ScrollTo(0);
        scroll.Place(Point.Zero, new PlacementContext());
        Assert.True(owner.RequestFocus(secondFocus));
        Assert.Equal(0, state.Offset);
    }

    [Fact]
    public void MoveFocus_Next_And_Previous_Follow_Document_Order()
    {
        var (root, first, second, third) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);
        var thirdFocus = AddFocusable(third);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.Same(secondFocus, owner.Focused);

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.Same(thirdFocus, owner.Focused);

        Assert.False(owner.MoveFocus(FocusDirection.Next));

        Assert.True(owner.MoveFocus(FocusDirection.Previous));
        Assert.Same(secondFocus, owner.Focused);
    }

    [Fact]
    public void Tab_And_Shift_Tab_Move_Focus_When_Not_Consumed()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));
        Assert.Same(secondFocus, owner.Focused);

        // KeyUp 不触发遍历。
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyUp)));
        Assert.Same(secondFocus, owner.Focused);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(
            Key.Tab,
            KeyEventType.KeyDown,
            KeyboardModifiers.Shift)));
        Assert.Same(firstFocus, owner.Focused);
    }

    [Fact]
    public void Key_Input_Can_Consume_Tab_And_Prevent_Focus_Move()
    {
        var (root, first, _, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        first.Modifiers.Add(new RecordingKeyInput("first")
        {
            Consume = (_, pass) => pass == KeyEventPass.Main,
        });

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));
        Assert.Same(firstFocus, owner.Focused);
    }

    [Fact]
    public void MoveFocus_Directional_Uses_Placed_Bounds()
    {
        var topLeft = new ContainerNode(new FixedSize(20, 20));
        var topRight = new ContainerNode(new FixedSize(20, 20));
        var bottomLeft = new ContainerNode(new FixedSize(20, 20));
        var bottomRight = new ContainerNode(new FixedSize(20, 20));

        var root = new ContainerNode(new BoxLayout())
            .Add(topLeft, topRight, bottomLeft, bottomRight);

        root.Measure(Constraints.Loose(200, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        topLeft.Place(new Point(0, 0), new PlacementContext());
        topRight.Place(new Point(100, 0), new PlacementContext());
        bottomLeft.Place(new Point(0, 100), new PlacementContext());
        bottomRight.Place(new Point(100, 100), new PlacementContext());

        var topLeftFocus = AddFocusable(topLeft);
        var topRightFocus = AddFocusable(topRight);
        var bottomLeftFocus = AddFocusable(bottomLeft);
        var bottomRightFocus = AddFocusable(bottomRight);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(topLeftFocus));

        Assert.True(owner.MoveFocus(FocusDirection.Right));
        Assert.Same(topRightFocus, owner.Focused);

        Assert.True(owner.MoveFocus(FocusDirection.Down));
        Assert.Same(bottomRightFocus, owner.Focused);

        Assert.True(owner.MoveFocus(FocusDirection.Left));
        Assert.Same(bottomLeftFocus, owner.Focused);

        Assert.True(owner.MoveFocus(FocusDirection.Up));
        Assert.Same(topLeftFocus, owner.Focused);
    }

    [Fact]
    public void MoveFocus_In_And_Out_Walk_Child_And_Parent_Trees()
    {
        var inner = new ContainerNode(new FixedSize(10, 10));
        var outer = new ContainerNode(new BoxLayout()).Add(inner);
        var root = new ContainerNode(new BoxLayout()).Add(outer);

        root.Measure(Constraints.Loose(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var outerFocus = AddFocusable(outer);
        var innerFocus = AddFocusable(inner);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(outerFocus));

        Assert.True(owner.MoveFocus(FocusDirection.In));
        Assert.Same(innerFocus, owner.Focused);

        Assert.True(owner.MoveFocus(FocusDirection.Out));
        Assert.Same(outerFocus, owner.Focused);
    }

    [Fact]
    public void Key_Events_Dispatch_Initial_Root_To_Leaf_And_Main_Back()
    {
        var leaf = new ContainerNode(new FixedSize(10, 10));
        var middle = new ContainerNode(new BoxLayout()).Add(leaf);
        var root = new ContainerNode(new BoxLayout()).Add(middle);

        root.Measure(Constraints.Loose(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var log = new List<string>();
        root.Modifiers.Add(new RecordingKeyInput("root", log));
        middle.Modifiers.Add(new RecordingKeyInput("middle", log));
        leaf.Modifiers.Add(new RecordingKeyInput("leaf", log));
        var leafFocus = AddFocusable(leaf);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(leafFocus));

        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));

        Assert.Equal(
            new[]
            {
                "root:Initial",
                "middle:Initial",
                "leaf:Initial",
                "leaf:Main",
                "middle:Main",
                "root:Main",
            },
            log);
    }

    [Fact]
    public void Key_Event_Consumption_Stops_Both_Passes()
    {
        var leaf = new ContainerNode(new FixedSize(10, 10));
        var middle = new ContainerNode(new BoxLayout()).Add(leaf);
        var root = new ContainerNode(new BoxLayout()).Add(middle);

        root.Measure(Constraints.Loose(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var log = new List<string>();
        root.Modifiers.Add(new RecordingKeyInput("root", log));
        middle.Modifiers.Add(new RecordingKeyInput("middle", log)
        {
            Consume = (_, pass) => pass == KeyEventPass.Initial,
        });
        leaf.Modifiers.Add(new RecordingKeyInput("leaf", log));
        var leafFocus = AddFocusable(leaf);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(leafFocus));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(new[] { "root:Initial", "middle:Initial" }, log);
    }

    [Fact]
    public void FocusRequester_Requests_Focus_For_Its_Target()
    {
        var (root, first, _, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var owner = new FocusOwner(root);

        Assert.True(firstFocus.Requester.RequestFocus());
        Assert.Same(firstFocus, owner.Focused);
    }

    [Fact]
    public void Removing_Focused_Node_Clears_Stale_Focus()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        root.Children.Remove(first);

        // 下一次焦点操作会先重建焦点树，旧目标失效后自动清除。
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.Same(secondFocus, owner.Focused);
        Assert.Equal(FocusState.Inactive, firstFocus.FocusState);
    }

    [Fact]
    public void ClearFocus_Deactivates_All_Targets()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        owner.ClearFocus();

        Assert.False(owner.HasFocus);
        Assert.Equal(FocusState.Inactive, firstFocus.FocusState);
        Assert.Equal(FocusState.Inactive, secondFocus.FocusState);
        Assert.Empty(owner.ActiveFocusPath);
    }

    [Fact]
    public void FocusChanged_Reports_Target_Transitions()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var owner = new FocusOwner(root);
        var changes = new List<Focusable?>();
        owner.FocusChanged += changes.Add;

        Assert.True(owner.RequestFocus(firstFocus));
        Assert.True(owner.RequestFocus(secondFocus));

        // 同一目标重复请求不重复发事件。
        Assert.True(owner.RequestFocus(secondFocus));
        owner.ClearFocus();

        // 已经没有焦点时再 Clear 也不发事件。
        owner.ClearFocus();

        Assert.Equal(new Focusable?[] { firstFocus, secondFocus, null }, changes);
    }

    [Fact]
    public void FocusProperties_CanFocus_False_Rejects_And_Clears_Focus()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        first.Modifiers.Add(new FocusPropertiesModifierNode(properties => properties.CanFocus = false));

        var owner = new FocusOwner(root);

        Assert.False(owner.RequestFocus(firstFocus));
        Assert.True(owner.RequestFocus(secondFocus));
        Assert.Same(secondFocus, owner.Focused);

        // 已聚焦目标改成不可聚焦后，下一次焦点操作重建目标表时会自动清除焦点。
        second.Modifiers.Add(new FocusPropertiesModifierNode(properties => properties.CanFocus = false));

        Assert.False(owner.MoveFocus(FocusDirection.Next));
        Assert.False(owner.HasFocus);
    }

    [Fact]
    public void FocusProperties_Next_Overrides_Default_Order()
    {
        var (root, first, second, third) = BuildRow();
        var firstFocus = AddFocusable(first);
        AddFocusable(second);
        var thirdFocus = AddFocusable(third);

        // 默认 Next 会去 second；显式指向 third 后必须优先使用自定义目标。
        first.Modifiers.Add(new FocusPropertiesModifierNode(
            properties => properties.Next = thirdFocus.Requester));

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.Same(thirdFocus, owner.Focused);
    }

    [Fact]
    public void FocusProperties_Cancel_Blocks_Move()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        AddFocusable(second);

        first.Modifiers.Add(new FocusPropertiesModifierNode(
            properties => properties.Next = FocusRequester.Cancel));

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(firstFocus));

        Assert.False(owner.MoveFocus(FocusDirection.Next));
        Assert.Same(firstFocus, owner.Focused);
    }

    [Fact]
    public void FocusProperties_Enter_And_Exit_Redirect()
    {
        var inner = new ContainerNode(new FixedSize(10, 10));
        var outer = new ContainerNode(new BoxLayout()).Add(inner);
        var outside = new ContainerNode(new FixedSize(10, 10));
        var root = new ContainerNode(new BoxLayout()).Add(outer, outside);

        root.Measure(Constraints.Loose(200, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var outerFocus = AddFocusable(outer);
        var innerFocus = AddFocusable(inner);
        var outsideFocus = AddFocusable(outside);

        outer.Modifiers.Add(new FocusPropertiesModifierNode(
            properties => properties.Enter = _ => outsideFocus.Requester));
        inner.Modifiers.Add(new FocusPropertiesModifierNode(
            properties => properties.Exit = _ => outsideFocus.Requester));

        var owner = new FocusOwner(root);

        Assert.True(owner.RequestFocus(outerFocus));
        Assert.True(owner.MoveFocus(FocusDirection.In));
        Assert.Same(outsideFocus, owner.Focused);

        Assert.True(owner.RequestFocus(innerFocus));
        Assert.True(owner.MoveFocus(FocusDirection.Out));
        Assert.Same(outsideFocus, owner.Focused);
    }

    [Fact]
    public void FocusProperties_On_Ancestor_Applies_To_First_Target_Only()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        var second = new ContainerNode(new FixedSize(20, 20));
        var wrapper = new ContainerNode(new BoxLayout()).Add(first, second);
        var root = new ContainerNode(new BoxLayout()).Add(wrapper);

        root.Measure(Constraints.Loose(200, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        // 和 Compose 一样，父节点上的 focusProperties 只作用于第一个焦点目标子节点。
        wrapper.Modifiers.Add(new FocusPropertiesModifierNode(properties => properties.CanFocus = false));

        var owner = new FocusOwner(root);

        Assert.False(owner.RequestFocus(firstFocus));
        Assert.True(owner.RequestFocus(secondFocus));
        Assert.Same(secondFocus, owner.Focused);
    }

    [Fact]
    public void FocusRequesterModifier_Requests_First_Target_In_Subtree()
    {
        var inner = new ContainerNode(new FixedSize(10, 10));
        var wrapper = new ContainerNode(new BoxLayout()).Add(inner);
        var root = new ContainerNode(new BoxLayout()).Add(wrapper);

        root.Measure(Constraints.Loose(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var innerFocus = AddFocusable(inner);
        var requester = new FocusRequester();
        wrapper.Modifiers.Add(new FocusRequesterModifierNode(requester));

        var owner = new FocusOwner(root);

        Assert.True(requester.RequestFocus());
        Assert.Same(innerFocus, owner.Focused);
    }

    [Fact]
    public void FocusGroup_Prefers_Items_In_Same_Group_Directionally()
    {
        var a1 = new ContainerNode(new FixedSize(20, 20));
        var a2 = new ContainerNode(new FixedSize(20, 20));
        var b1 = new ContainerNode(new FixedSize(20, 20));
        var b2 = new ContainerNode(new FixedSize(20, 20));

        var groupA = new ContainerNode(new BoxLayout()).Add(a1, a2);
        var groupB = new ContainerNode(new BoxLayout()).Add(b1, b2);
        var root = new ContainerNode(new BoxLayout()).Add(groupA, groupB);

        groupA.Modifiers.Add(new FocusGroupNode());
        groupB.Modifiers.Add(new FocusGroupNode());

        root.Measure(Constraints.Loose(400, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        a1.Place(new Point(0, 0), new PlacementContext());
        a2.Place(new Point(300, 0), new PlacementContext());
        b1.Place(new Point(0, 100), new PlacementContext());
        b2.Place(new Point(50, 100), new PlacementContext());

        var a1Focus = AddFocusable(a1);
        var a2Focus = AddFocusable(a2);
        AddFocusable(b1);
        AddFocusable(b2);

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(a1Focus));

        // b2 几何上更近，但它属于另一个焦点组；组优先应选择 a2。
        Assert.True(owner.MoveFocus(FocusDirection.Right));
        Assert.Same(a2Focus, owner.Focused);
    }

    [Fact]
    public void FocusEventNode_Receives_Aggregated_State_Changes()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var rootStates = new List<FocusState>();
        var firstStates = new List<FocusState>();
        var secondStates = new List<FocusState>();
        root.Modifiers.Add(new FocusEventNode(rootStates.Add));
        first.Modifiers.Add(new FocusEventNode(firstStates.Add));
        second.Modifiers.Add(new FocusEventNode(secondStates.Add));

        var owner = new FocusOwner(root);

        Assert.True(owner.RequestFocus(firstFocus));
        Assert.Equal(new[] { FocusState.Active }, rootStates);
        Assert.Equal(new[] { FocusState.Active }, firstStates);

        Assert.True(owner.RequestFocus(secondFocus));

        // 根节点的聚合状态仍然是 Active，不需要重复通知。
        Assert.Equal(new[] { FocusState.Active }, rootStates);
        Assert.Equal(new[] { FocusState.Active, FocusState.Inactive }, firstStates);
        Assert.Equal(new[] { FocusState.Active }, secondStates);

        owner.ClearFocus();

        Assert.Equal(new[] { FocusState.Active, FocusState.Inactive }, rootStates);
        Assert.Equal(new[] { FocusState.Active, FocusState.Inactive }, secondStates);
    }

    [Fact]
    public void FocusTransaction_Batches_Intermediate_Focus_Changes()
    {
        var (root, first, second, _) = BuildRow();
        var firstFocus = AddFocusable(first);
        var secondFocus = AddFocusable(second);

        var rootStates = new List<FocusState>();
        root.Modifiers.Add(new FocusEventNode(rootStates.Add));

        var owner = new FocusOwner(root);
        var changes = new List<Focusable?>();
        owner.FocusChanged += changes.Add;

        using (var transaction = owner.BeginTransaction())
        {
            Assert.True(owner.RequestFocus(firstFocus));
            Assert.True(owner.RequestFocus(secondFocus));
        }

        Assert.Same(secondFocus, owner.Focused);
        Assert.Equal(new Focusable?[] { secondFocus }, changes);
        Assert.Equal(new[] { FocusState.Active }, rootStates);
    }

    private static (ContainerNode Root, ContainerNode First, ContainerNode Second, ContainerNode Third)
        BuildRow()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        var second = new ContainerNode(new FixedSize(20, 20));
        var third = new ContainerNode(new FixedSize(20, 20));
        var root = new ContainerNode(new RowLayout());
        root.Add(first, second, third);

        root.Measure(Constraints.Tight(120, 20), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        return (root, first, second, third);
    }

    private static Focusable AddFocusable(Node node)
    {
        var focusable = new Focusable();
        node.Modifiers.Add(focusable);
        return focusable;
    }

    private sealed class RecordingKeyInput : KeyInputModifierNode
    {
        private readonly string _name;
        private readonly List<string> _log;

        public RecordingKeyInput(string name, List<string>? log = null)
        {
            _name = name;
            _log = log ?? new List<string>();
        }

        public Func<KeyEvent, KeyEventPass, bool>? Consume { get; set; }

        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            _log.Add($"{_name}:{pass}");
            return Consume?.Invoke(keyEvent, pass) == true;
        }
    }
}
