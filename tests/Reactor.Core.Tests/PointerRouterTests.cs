using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class PointerRouterTests
{
    [Fact]
    public void PointerRouter_Uses_Injected_HitTester()
    {
        var button = new FixedNode(new Size(100, 40));
        var clickable = new Clickable();
        button.Modifiers.Add(clickable);

        var hitTester = new FakeHitTester { Result = button };
        var router = new PointerRouter(hitTester) { Root = button };

        router.Move(new Point(10, 10));
        Assert.True(clickable.Hovered);
        Assert.Equal(1, hitTester.CallCount);

        router.Down(new Point(10, 10));
        Assert.True(clickable.Pressed);

        router.Up(new Point(10, 10));
        Assert.False(clickable.Pressed);
    }

    [Fact]
    public void Click_Invokes_When_Down_And_Up_Hit_Same_Target()
    {
        var button = new FixedNode(new Size(100, 40));
        var clicks = 0;
        var clickable = new Clickable(() => clicks++);
        button.Modifiers.Add(clickable);

        var hitTester = new FakeHitTester { Result = button };
        var router = new PointerRouter(hitTester) { Root = button };

        router.Down(new Point(10, 10));
        router.Up(new Point(10, 10));

        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Click_Does_Not_Invoke_When_Up_Misses()
    {
        var button = new FixedNode(new Size(100, 40));
        var clicks = 0;
        var clickable = new Clickable(() => clicks++);
        button.Modifiers.Add(clickable);

        var hitTester = new FakeHitTester { Result = button };
        var router = new PointerRouter(hitTester) { Root = button };

        router.Down(new Point(10, 10));
        hitTester.Result = null;
        router.Up(new Point(500, 500));

        Assert.Equal(0, clicks);
    }

    [Fact]
    public void PointerInput_Receives_Event()
    {
        var node = new FixedNode(new Size(100, 40));
        PointerEvent? received = null;
        node.Modifiers.Add(new PointerInput
        {
            OnPointerEvent = e => received = e,
        });

        var hitTester = new FakeHitTester { Result = node };
        var router = new PointerRouter(hitTester) { Root = node };

        var wheel = new PointerEvent(PointerEventKind.Wheel, new Point(1, 2), WheelDelta: 3);
        router.Dispatch(wheel);

        Assert.Equal(wheel, received);
    }

    [Fact]
    public void Attach_Forwards_Source_Events()
    {
        var button = new FixedNode(new Size(100, 40));
        var clickable = new Clickable();
        button.Modifiers.Add(clickable);

        var hitTester = new FakeHitTester { Result = button };
        var router = new PointerRouter(hitTester) { Root = button };
        var source = new TestPointerSource();

        router.Attach(source);
        source.Emit(new PointerEvent(PointerEventKind.Move, new Point(5, 5)));

        Assert.True(clickable.Hovered);

        router.Detach(source);
        source.Emit(new PointerEvent(PointerEventKind.Move, new Point(50, 50)));

        Assert.True(clickable.Hovered);
    }
}
