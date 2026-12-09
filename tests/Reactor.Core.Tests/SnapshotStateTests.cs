using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 快照状态的读取跟踪契约：哪个阶段读，就由哪个阶段的执行者失效；
/// 读不到就不登记；不再读了就撤销。
/// </summary>
public sealed class SnapshotStateTests
{
    [Fact]
    public void Measure_Read_Subscribes_And_Change_Invalidates_Measure()
    {
        var state = new SnapshotState<int>(10);
        var node = new MeasureProbeNode(state);

        node.Measure(Constraints.Loose(200, 200));

        Assert.True(node.IsMeasureValid);

        state.Value = 20;

        Assert.False(node.IsMeasureValid);
    }

    [Fact]
    public void Draw_Read_Invalidates_Draw_Only()
    {
        var state = new SnapshotState<int>(1);
        var node = new DrawProbeNode(state);

        node.Measure(Constraints.Loose(200, 200));
        node.DrawSelf(new DrawList(), new DrawContext());

        Assert.True(node.IsSelfDrawValid);
        Assert.True(node.IsMeasureValid);

        state.Value = 2;

        Assert.False(node.IsSelfDrawValid);
        Assert.True(node.IsMeasureValid);
    }

    [Fact]
    public void Arrange_Read_Invalidates_Arrange_Only()
    {
        var state = new SnapshotState<int>(1);
        var node = new ArrangeProbeNode(state);

        node.Measure(Constraints.Loose(200, 200));
        node.PlaceAt(0, 0);

        Assert.True(node.IsArrangeValid);

        state.Value = 2;

        Assert.False(node.IsArrangeValid);
        Assert.True(node.IsMeasureValid);
    }

    [Fact]
    public void Read_Outside_Tracking_Does_Not_Subscribe()
    {
        var state = new SnapshotState<int>(1);
        var node = new MeasureProbeNode(state, readInMeasure: false);

        node.Measure(Constraints.Loose(200, 200));

        // 跟踪上下文外的读取不产生观察关系。
        _ = state.Value;
        state.Value = 2;

        Assert.True(node.IsMeasureValid);
    }

    [Fact]
    public void Peek_Does_Not_Subscribe()
    {
        var state = new SnapshotState<int>(1);
        var node = new MeasureProbeNode(state, peek: true);

        node.Measure(Constraints.Loose(200, 200));
        state.Value = 2;

        Assert.True(node.IsMeasureValid);
    }

    [Fact]
    public void Equal_Write_Is_NoOp()
    {
        var state = new SnapshotState<int>(7);
        var node = new MeasureProbeNode(state);

        node.Measure(Constraints.Loose(200, 200));
        state.Value = 7;

        Assert.True(node.IsMeasureValid);
    }

    [Fact]
    public void Stopping_The_Read_Removes_The_Observation()
    {
        var state = new SnapshotState<int>(1);
        var node = new MeasureProbeNode(state);

        node.Measure(Constraints.Loose(200, 200));

        node.ReadInMeasure = false;
        node.InvalidateMeasure();
        node.Measure(Constraints.Loose(200, 200));

        Assert.True(node.IsMeasureValid);

        state.Value = 2;

        // 已经不读了，变化不应再失效这个节点。
        Assert.True(node.IsMeasureValid);
    }

    [Fact]
    public void Child_Read_Is_Attributed_To_The_Child()
    {
        var state = new SnapshotState<int>(1);
        var child = new MeasureProbeNode(state);
        var parent = new ContainerNode(new BoxLayout()).Add(child);

        parent.Measure(Constraints.Loose(200, 200));

        Assert.True(child.IsMeasureValid);

        state.Value = 2;

        // 归因正确时，子节点被失效（并沿父链冒泡）；归因到父节点则子节点保持有效。
        Assert.False(child.IsMeasureValid);
        Assert.False(parent.IsMeasureValid);
    }

    [Fact]
    public void Measure_And_Draw_Can_Subscribe_To_The_Same_State()
    {
        var state = new SnapshotState<int>(1);
        var node = new MeasureAndDrawProbeNode(state);

        node.Measure(Constraints.Loose(200, 200));
        node.DrawSelf(new DrawList(), new DrawContext());

        node.Measure(Constraints.Loose(200, 200));

        // 第二次测量没有执行（缓存命中），绘制观察不应被测量提交误清。
        state.Value = 2;

        Assert.False(node.IsSelfDrawValid);
    }

    [Fact]
    public void Animatable_SnapTo_Invalidates_Measure_Reader()
    {
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float);
        var node = new AnimatableMeasureProbeNode(animatable);

        node.Measure(Constraints.Loose(200, 200));
        Assert.True(node.IsMeasureValid);

        animatable.SnapTo(2f);

        Assert.False(node.IsMeasureValid);
    }

    [Fact]
    public async Task Animatable_Frame_Write_Invalidates_Draw_Reader()
    {
        var animatable = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float);
        var node = new AnimatableDrawProbeNode(animatable);
        var clock = new ManualFrameClock();

        node.Measure(Constraints.Loose(200, 200));
        node.DrawSelf(new DrawList(), new DrawContext());
        Assert.True(node.IsSelfDrawValid);

        var animation = animatable.AnimateTo(
            1f,
            new TweenSpec<float>(durationMillis: 1000, easing: EasingFunctions.Linear),
            clock);

        // 第一帧只锁时钟起点，值从下一帧开始写；多推进几帧直到绘制被失效。
        for (var i = 0; i < 20 && node.IsSelfDrawValid; i++)
            await clock.AdvanceAsync(100_000_000, animation);

        Assert.False(node.IsSelfDrawValid);
        Assert.True(animatable.Value > 0f);

        animatable.Stop();
    }

    private sealed class AnimatableMeasureProbeNode : Node
    {
        private readonly Animatable<float, AnimationVector1D> _animatable;

        public AnimatableMeasureProbeNode(Animatable<float, AnimationVector1D> animatable)
            : base(NodeKind.Custom) => _animatable = animatable;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            _ = _animatable.Value;
            var size = constraints.Constrain(new Size(50, 50));
            return scope.Layout(size.Width, size.Height, _ => { });
        }
    }

    private sealed class AnimatableDrawProbeNode : Node
    {
        private readonly Animatable<float, AnimationVector1D> _animatable;

        public AnimatableDrawProbeNode(Animatable<float, AnimationVector1D> animatable)
            : base(NodeKind.Custom) => _animatable = animatable;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            var size = constraints.Constrain(new Size(50, 50));
            return scope.Layout(size.Width, size.Height, _ => { });
        }

        protected override void DrawCore(DrawScope scope) => _ = _animatable.Value;
    }

    private sealed class MeasureProbeNode : Node
    {
        private readonly SnapshotState<int> _state;

        public MeasureProbeNode(SnapshotState<int> state, bool readInMeasure = true, bool peek = false)
            : base(NodeKind.Custom)
        {
            _state = state;
            ReadInMeasure = readInMeasure;
            Peek = peek;
        }

        public bool ReadInMeasure { get; set; }

        public bool Peek { get; }

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            if (ReadInMeasure)
            {
                if (Peek)
                    _ = _state.Peek();
                else
                    _ = _state.Value;
            }

            var size = constraints.Constrain(new Size(50, 50));
            return scope.Layout(size.Width, size.Height, _ => { });
        }
    }

    private sealed class DrawProbeNode : Node
    {
        private readonly SnapshotState<int> _state;

        public DrawProbeNode(SnapshotState<int> state) : base(NodeKind.Custom) => _state = state;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            var size = constraints.Constrain(new Size(50, 50));
            return scope.Layout(size.Width, size.Height, _ => { });
        }

        protected override void DrawCore(DrawScope scope) => _ = _state.Value;
    }

    private sealed class ArrangeProbeNode : Node
    {
        private readonly SnapshotState<int> _state;

        public ArrangeProbeNode(SnapshotState<int> state) : base(NodeKind.Custom) => _state = state;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            var size = constraints.Constrain(new Size(50, 50));
            return scope.Layout(size.Width, size.Height, placement => { _ = _state.Value; });
        }
    }

    private sealed class MeasureAndDrawProbeNode : Node
    {
        private readonly SnapshotState<int> _state;

        public MeasureAndDrawProbeNode(SnapshotState<int> state) : base(NodeKind.Custom) => _state = state;

        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
        {
            _ = _state.Value;
            var size = constraints.Constrain(new Size(50, 50));
            return scope.Layout(size.Width, size.Height, _ => { });
        }

        protected override void DrawCore(DrawScope scope) => _ = _state.Value;
    }
}
