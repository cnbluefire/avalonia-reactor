using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class HitTestTests
{
    private static T WithPointerInput<T>(T node, PointerInputModifierNode pointerInput)
        where T : Node
    {
        node.Modifiers.Add(pointerInput);
        return node;
    }

    private static void Layout(Node root, double width, double height)
    {
        root.Measure(Constraints.Tight(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    /// <summary>故意让子节点在无界约束下测量，用来测试“父不裁剪时越界子节点仍可命中”。</summary>
    private sealed class OverflowPolicy : MeasurePolicy
    {
        public override MeasureResult Measure(
            MeasureScope scope,
            IReadOnlyList<Measurable> measurables,
            Constraints constraints)
        {
            var placeables = new List<Placeable>();
            var width = 0.0;
            var height = 0.0;

            foreach (var measurable in measurables)
            {
                var placeable = scope.Measure(measurable, Constraints.Infinity);
                placeables.Add(placeable);
                width = Math.Max(width, placeable.Width);
                height = Math.Max(height, placeable.Height);
            }

            var size = constraints.Constrain(new Size(width, height));
            return scope.Layout(size.Width, size.Height, s =>
            {
                foreach (var placeable in placeables)
                    s.Place(placeable, 0, 0);
            });
        }
    }

    [Fact]
    public void HitTest_Returns_Deepest_Pointer_Input()
    {
        var first = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var second = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var root = new ContainerNode(new ColumnLayout()).Add(first, second);

        Layout(root, 100, 100);

        var path = Assert.Single(root.HitTest(new Point(10, 10)).Paths);

        Assert.Same(first, path[0].Node);
    }

    [Fact]
    public void Plain_Layout_Node_Is_Not_A_Hit_Target()
    {
        var child = new FixedNode(new Size(50, 50));
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 100, 100);

        Assert.Empty(root.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void Higher_ZIndex_Wins_When_Nodes_Overlap()
    {
        var bottom = WithPointerInput(new FixedNode(new Size(100, 100)), new RecordingPointerInput());
        var top = WithPointerInput(new FixedNode(new Size(100, 100)) { ZIndex = 1 }, new RecordingPointerInput());
        var root = new ContainerNode(new BoxLayout()).Add(bottom, top);

        Layout(root, 100, 100);

        var path = Assert.Single(root.HitTest(new Point(10, 10)).Paths);

        Assert.Same(top, path[0].Node);
    }

    [Fact]
    public void Sibling_Sharing_Produces_Multiple_Paths()
    {
        var sharing = WithPointerInput(new FixedNode(new Size(100, 100)), new RecordingPointerInput());
        var top = WithPointerInput(new FixedNode(new Size(100, 100)) { ZIndex = 1 }, new RecordingPointerInput
        {
            ShareWithSiblings = true,
        });
        var root = new ContainerNode(new BoxLayout()).Add(sharing, top);

        Layout(root, 100, 100);

        var result = root.HitTest(new Point(10, 10));

        Assert.Equal(2, result.PathCount);
        Assert.Contains(result.Paths, p => ReferenceEquals(p[0].Node, sharing));
        Assert.Contains(result.Paths, p => ReferenceEquals(p[0].Node, top));
    }

    [Fact]
    public void Clip_Excludes_Points_Outside_And_Descendants()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new BoxLayout()).Add(child);
        root.Modifiers.Add(new Clip());

        Layout(root, 50, 50);

        Assert.Single(root.HitTest(new Point(10, 10)).Paths);
        Assert.Empty(root.HitTest(new Point(100, 100)).Paths);
    }

    [Fact]
    public void Out_Of_Bounds_Child_Is_Hit_When_Parent_Does_Not_Clip()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new OverflowPolicy()).Add(child);

        Layout(root, 50, 50);

        var path = Assert.Single(root.HitTest(new Point(100, 100)).Paths);

        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void Intercept_Out_Of_Bounds_Child_Keeps_Parent_In_Path()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new OverflowPolicy()).Add(child);
        root.Modifiers.Add(new RecordingPointerInput { InterceptOutOfBounds = true });

        Layout(root, 50, 50);

        var path = Assert.Single(root.HitTest(new Point(100, 100)).Paths);

        Assert.Equal(2, path.Count);
        Assert.Same(root, path[0].Node);
        Assert.Same(child, path[1].Node);
    }

    [Fact]
    public void Without_Interception_Out_Of_Bounds_Child_Is_The_Only_Path_Entry()
    {
        var child = WithPointerInput(new FixedNode(new Size(200, 200)), new RecordingPointerInput());
        var root = new ContainerNode(new OverflowPolicy()).Add(child);
        root.Modifiers.Add(new RecordingPointerInput());

        Layout(root, 50, 50);

        var path = Assert.Single(root.HitTest(new Point(100, 100)).Paths);

        Assert.Single(path);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void HitTest_Does_Not_Look_At_Opacity()
    {
        var node = WithPointerInput(
            new FixedNode(new Size(50, 50)) { Opacity = 0 },
            new RecordingPointerInput());

        Layout(node, 50, 50);

        Assert.Single(node.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void Half_Open_Edge_Hits_Next_Sibling()
    {
        var first = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var second = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        var root = new ContainerNode(new RowLayout()).Add(first, second);

        Layout(root, 100, 50);

        var path = Assert.Single(root.HitTest(new Point(50, 10)).Paths);

        Assert.Same(second, path[0].Node);
    }

    [Fact]
    public void HitTestVisible_False_Removes_Node_From_Path()
    {
        var node = WithPointerInput(
            new FixedNode(new Size(50, 50)) { IsHitTestVisible = false },
            new RecordingPointerInput());

        Layout(node, 50, 50);

        Assert.Empty(node.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void Touch_Expands_Hit_Bounds_To_Minimum_Target()
    {
        var node = WithPointerInput(new FixedNode(new Size(10, 10)), new RecordingPointerInput());

        Layout(node, 10, 10);

        Assert.Empty(node.HitTest(new Point(15, 15)).Paths);
        Assert.Single(node.HitTest(new Point(15, 15), new HitTestContext
        {
            IsTouchEvent = true,
            MinimumTouchTargetSize = 48,
        }).Paths);
    }

    [Fact]
    public void VisualProperties_Translation_Moves_Hit_Area()
    {
        var child = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        child.Modifiers.Add(new VisualProperties
        {
            TranslationX = 100, TranslationY = 0,
        });
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 200, 100);

        Assert.Empty(root.HitTest(new Point(50, 10)).Paths);
        var path = Assert.Single(root.HitTest(new Point(110, 10)).Paths);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void VisualProperties_Scale_Expands_Hit_Area_Around_Center()
    {
        var child = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        child.Modifiers.Add(new VisualProperties { ScaleX = 2, ScaleY = 2 });
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 200, 200);

        // 默认绕中心 (25,25) 放大 2 倍：命中区是 [-25,75] × [-25,75]。
        Assert.Empty(root.HitTest(new Point(-30, -30)).Paths);
        var path = Assert.Single(root.HitTest(new Point(70, 70)).Paths);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void VisualProperties_TransformOrigin_TopLeft_Scales_From_Origin()
    {
        var child = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        child.Modifiers.Add(new VisualProperties
        {
            ScaleX = 2, ScaleY = 2,
            ScalePivot = PivotFraction.TopLeft,
        });
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 200, 200);

        Assert.Empty(root.HitTest(new Point(110, 10)).Paths);
        var path = Assert.Single(root.HitTest(new Point(90, 90)).Paths);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void VisualProperties_Rotation_Maps_Point_Back_To_Local()
    {
        var child = WithPointerInput(new FixedNode(new Size(40, 20)), new RecordingPointerInput());
        child.Modifiers.Add(new VisualProperties
        {
            Rotation = MathF.PI / 2,
        });
        var root = new ContainerNode(new PlaceAtPolicy(10, 10)).Add(child);

        Layout(root, 200, 200);

        // 围绕中心 (20,10) 旋转 90°：本地中心映射到根 (30,20)。
        var path = Assert.Single(root.HitTest(new Point(30, 20)).Paths);
        Assert.Same(child, path[0].Node);

        Assert.Empty(root.HitTest(new Point(0, 30)).Paths);
    }

    [Fact]
    public void Clip_Is_Checked_In_Transformed_Local_Space()
    {
        var child = WithPointerInput(new FixedNode(new Size(100, 100)), new RecordingPointerInput());
        child.Modifiers.Add(new Clip(Thickness.All(20)));
        child.Modifiers.Add(new VisualProperties { ScaleX = 2, ScaleY = 2 });
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 300, 300);

        // 绕中心 (50,50) 放大 2 倍：根坐标 x 映射到本地 x/2 + 25。
        // (130,130) 逆变换后是 (90,90)：在节点边界内，但不在内缩 20 的裁剪矩形里。
        Assert.Empty(root.HitTest(new Point(130, 130)).Paths);

        // (20,20) 逆变换后是 (35,35)：进入裁剪矩形。
        var path = Assert.Single(root.HitTest(new Point(20, 20)).Paths);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void Nested_Layer_Transforms_Are_Applied_From_Inner_To_Outer()
    {
        var child = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        child.Modifiers.Add(new VisualProperties
        {
            TranslationX = 20, TranslationY = 0,
        });

        var parent = new ContainerNode(new BoxLayout()).Add(child);
        parent.Modifiers.Add(new VisualProperties
        {
            TranslationX = 100, TranslationY = 0,
        });

        var root = new ContainerNode(new BoxLayout()).Add(parent);

        Layout(root, 200, 100);

        Assert.Empty(root.HitTest(new Point(110, 10)).Paths);
        var path = Assert.Single(root.HitTest(new Point(130, 10)).Paths);
        Assert.Same(child, path[0].Node);
    }

    [Fact]
    public void Singular_Layer_Transform_Has_No_Hit_Area()
    {
        var child = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        child.Modifiers.Add(new VisualProperties { ScaleX = 0, ScaleY = 1 });
        var root = new ContainerNode(new BoxLayout()).Add(child);

        Layout(root, 100, 100);

        Assert.Null(child.Coordinates.WindowToLocal(new Point(10, 10)));
        Assert.Empty(root.HitTest(new Point(10, 10)).Paths);
    }

    [Fact]
    public void HitTester_Returns_Path()
    {
        var node = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());

        Layout(node, 50, 50);

        var tester = new HitTester();

        Assert.Single(tester.HitTest(node, new Point(10, 10)).Paths);
        Assert.Empty(tester.HitTest(node, new Point(100, 100)).Paths);
    }

    [Fact]
    public void Dispatch_Tolerates_Reentrant_AddHitPath_From_Handler()
    {
        // 回归：派发回调中重入指针处理（如开/关窗口）调用 AddHitPath 修改跟踪树时，
        // 活动枚举会抛“集合已修改”；派发须按快照路径走完。
        var input = new RecordingPointerInput();
        var node = WithPointerInput(new FixedNode(new Size(50, 50)), input);
        Layout(node, 50, 50);

        var tester = new HitTester();
        var path = tester.HitTest(node, new Point(10, 10)).Paths.Single();
        var tracker = new HitPathTracker();
        tracker.AddHitPath(path, new[] { 7L });

        // 重入时登记的是另一棵命中路径（新根节点加入 _roots），足以让无快照枚举抛错。
        var otherNode = WithPointerInput(new FixedNode(new Size(50, 50)), new RecordingPointerInput());
        Layout(otherNode, 50, 50);
        var otherPath = tester.HitTest(otherNode, new Point(10, 10)).Paths.Single();

        var dispatched = false;
        input.OnEvent = (pointerEvent, pass, size) =>
        {
            if (pass == PointerEventPass.Main && !dispatched)
            {
                dispatched = true;
                tracker.AddHitPath(otherPath, new[] { 8L });
            }
        };

        var release = new PointerEvent(
            PointerEventType.Release,
            new[]
            {
                new PointerInputChange(
                    7, new Point(10, 10), new Point(10, 10),
                    pressed: false, previousPressed: true),
            });

        Assert.True(tracker.Dispatch(release, node));
        Assert.True(dispatched);
        Assert.Equal(2, tracker.NodeCount);
    }

    [Fact]
    public void Offset_Wrapper_Child_Receives_Pointer_At_Visual_Position()
    {
        // Demo 弹簧方块同形结构：外层 wrapper 只挂 OffsetElement 定位，内层节点挂指针处理与尺寸。
        // 命中须落在偏移后的视觉位置（内层本地中心映射到根坐标偏移+半尺寸），而非 wrapper 原点。
        var received = new List<PointerEventType>();
        var inner = new ContainerNode(new BoxLayout());
        inner.Modifiers.Set(
            Modifier.Empty
                .Then(new PointerHandlerElement((_, _, _) => received.Add(PointerEventType.Press)))
                .Then(new SizeElement(40, 40)));
        var wrapper = new ContainerNode(new BoxLayout()).Add(inner);
        wrapper.Modifiers.Set(new OffsetElement(new Point(60, 30)));
        var big = new ContainerNode(new BoxLayout()).Add(wrapper);

        Layout(big, 300, 200);

        var center = inner.Coordinates.LocalToWindow(new Point(20, 20));
        Assert.Equal(80, center.X, 3);
        Assert.Equal(50, center.Y, 3);

        var processor = new PointerInputEventProcessor();
        processor.Process(big, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, new Point(80, 50), new Point(80, 50), pressed: true, previousPressed: false) }));

        Assert.Contains(PointerEventType.Press, received);
    }
}

internal sealed class RecordingPointerInput : PointerInputModifierNode
{
    public bool ShareWithSiblings { get; set; }

    public bool InterceptOutOfBounds { get; set; }

    public List<(PointerEventType Type, PointerEventPass Pass, bool Consumed, Point Position)> Events { get; } = new();

    public int CancelCount { get; private set; }

    public Action<PointerEvent, PointerEventPass, Size>? OnEvent { get; set; }

    public override bool SharePointerInputWithSiblings => ShareWithSiblings;

    public override bool InterceptOutOfBoundsChildEvents => InterceptOutOfBounds;

    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        OnEvent?.Invoke(pointerEvent, pass, size);

        Events.Add((
            pointerEvent.Type,
            pass,
            pointerEvent.Changes.Count > 0 && pointerEvent.Changes[0].IsConsumed,
            pointerEvent.Position));
    }

    public override void OnCancelPointerInput() => CancelCount++;
}
