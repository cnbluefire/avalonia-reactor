using System;

namespace Reactor.Core;

public enum PointerEventKind
{
    Move,
    Down,
    Up,
    Cancel,
    Wheel,
}

public enum PointerButton
{
    None,
    Left,
    Middle,
    Right,
}

public readonly record struct PointerEvent(
    PointerEventKind Kind,
    Point Position,
    PointerButton Button = PointerButton.Left,
    double WheelDelta = 0);

/// <summary>
/// 平台指针事件源。Avalonia 后端实现它；Core 测试可以 mock 它。
/// </summary>
public interface IPointerSource
{
    event Action<PointerEvent>? PointerEvent;
}

/// <summary>
/// 指针路由：hover / press / capture / click，全部在 Core 内完成。
/// 它只依赖 IHitTester，不依赖任何 UI 框架。
/// </summary>
public sealed class PointerRouter
{
    private readonly IHitTester _hitTester;
    private IPointerSource? _source;

    public PointerRouter(IHitTester? hitTester = null)
    {
        _hitTester = hitTester ?? new HitTester();
    }

    public Node? Root { get; set; }

    public IClickable? Hovered { get; private set; }

    public IClickable? Captured { get; private set; }

    public event Action? Changed;

    public void Attach(IPointerSource source)
    {
        Detach(_source);
        _source = source;
        if (_source != null)
            _source.PointerEvent += Dispatch;
    }

    public void Detach(IPointerSource? source)
    {
        if (source != null)
            source.PointerEvent -= Dispatch;

        if (ReferenceEquals(_source, source))
            _source = null;
    }

    public void Dispatch(PointerEvent e)
    {
        var hit = Root == null ? null : _hitTester.HitTest(Root, e.Position);
        hit?.FindAncestor<PointerInput>()?.OnPointerEvent?.Invoke(e);

        var clickable = hit?.FindClickable();

        switch (e.Kind)
        {
            case PointerEventKind.Move:
                UpdateHover(clickable);
                break;

            case PointerEventKind.Down:
                Capture(clickable);
                break;

            case PointerEventKind.Up:
                Release(clickable);
                break;

            case PointerEventKind.Cancel:
                Cancel();
                break;

            case PointerEventKind.Wheel:
                break;
        }
    }

    public void Move(Point position) => Dispatch(new PointerEvent(PointerEventKind.Move, position));

    public void Down(Point position) => Dispatch(new PointerEvent(PointerEventKind.Down, position));

    public void Up(Point position) => Dispatch(new PointerEvent(PointerEventKind.Up, position));

    public void Cancel() => Dispatch(new PointerEvent(PointerEventKind.Cancel, Point.Zero));

    private void UpdateHover(IClickable? hit)
    {
        if (ReferenceEquals(hit, Hovered))
            return;

        Hovered?.SetHovered(false);
        Hovered = hit;
        Hovered?.SetHovered(true);
        Changed?.Invoke();
    }

    private void Capture(IClickable? hit)
    {
        Captured?.SetPressed(false);
        Captured = hit;
        Captured?.SetPressed(true);
        Changed?.Invoke();
    }

    private void Release(IClickable? hit)
    {
        var captured = Captured;
        Captured = null;

        if (captured == null)
            return;

        captured.SetPressed(false);

        if (ReferenceEquals(hit, captured))
            captured.Invoke();

        Changed?.Invoke();
    }

    private void Clear()
    {
        Hovered?.SetHovered(false);
        Captured?.SetPressed(false);
        Hovered = null;
        Captured = null;
        Changed?.Invoke();
    }
}
