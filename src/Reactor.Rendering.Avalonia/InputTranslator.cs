using Avalonia.Input;
using Reactor.Core;
using AvaloniaMouseButton = global::Avalonia.Input.MouseButton;
using AvaloniaVisual = global::Avalonia.Visual;
using CorePoint = Reactor.Core.Point;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Avalonia 的原始指针事件翻译成 Core 的坐标和 PointerEvent。
/// Core 只认识自己的 Point / PointerButton，不认识 Avalonia.Input。
/// </summary>
public sealed class InputTranslator
{
    private readonly AvaloniaVisual? _relativeTo;

    public InputTranslator(AvaloniaVisual? relativeTo = null)
    {
        _relativeTo = relativeTo;
    }

    public PointerEvent TranslateMove(PointerEventArgs e) =>
        new(PointerEventKind.Move, Position(e), ButtonOf(e.Properties));

    public PointerEvent TranslateDown(PointerPressedEventArgs e) =>
        new(PointerEventKind.Down, Position(e), ButtonOf(e.Properties));

    public PointerEvent TranslateUp(PointerReleasedEventArgs e) =>
        new(PointerEventKind.Up, Position(e), MapButton(e.InitialPressMouseButton));

    public PointerEvent TranslateCancel(PointerEventArgs e) =>
        new(PointerEventKind.Cancel, Position(e), ButtonOf(e.Properties));

    public PointerEvent TranslateWheel(PointerWheelEventArgs e) =>
        new(PointerEventKind.Wheel, Position(e), ButtonOf(e.Properties), e.Delta.Y);

    public static CorePoint ToCore(global::Avalonia.Point point) => new(point.X, point.Y);

    public static PointerButton MapButton(AvaloniaMouseButton button) => button switch
    {
        AvaloniaMouseButton.Left => PointerButton.Left,
        AvaloniaMouseButton.Middle => PointerButton.Middle,
        AvaloniaMouseButton.Right => PointerButton.Right,
        _ => PointerButton.None,
    };

    public static PointerButton ButtonOf(PointerPointProperties properties)
    {
        if (properties.IsLeftButtonPressed)
            return PointerButton.Left;

        if (properties.IsMiddleButtonPressed)
            return PointerButton.Middle;

        if (properties.IsRightButtonPressed)
            return PointerButton.Right;

        return PointerButton.None;
    }

    private CorePoint Position(PointerEventArgs e) => ToCore(e.GetPosition(_relativeTo));
}
