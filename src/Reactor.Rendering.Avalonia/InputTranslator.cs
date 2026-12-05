using Avalonia.Input;
using Reactor.Core;
using AvaloniaMouseButton = global::Avalonia.Input.MouseButton;
using AvaloniaVisual = global::Avalonia.Visual;
using CorePoint = Reactor.Core.Point;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Avalonia 的原始指针事件翻译成 Core 的坐标和 PointerEvent。
/// Core 只认识自己的 Point / PointerButtons，不认识 Avalonia.Input。
/// </summary>
public sealed class InputTranslator
{
    private readonly AvaloniaVisual? _relativeTo;

    public InputTranslator(AvaloniaVisual? relativeTo = null)
    {
        _relativeTo = relativeTo;
    }

    public PointerEvent TranslateMove(PointerEventArgs e) =>
        Create(PointerEventType.Move, e, Position(e), pressed: false, scrollDelta: CorePoint.Zero);

    public PointerEvent TranslateDown(PointerPressedEventArgs e) =>
        Create(PointerEventType.Press, e, Position(e), pressed: true, scrollDelta: CorePoint.Zero);

    public PointerEvent TranslateUp(PointerReleasedEventArgs e) =>
        Create(PointerEventType.Release, e, Position(e), pressed: false, scrollDelta: CorePoint.Zero);

    public PointerEvent TranslateCancel(PointerEventArgs e) =>
        Create(PointerEventType.Cancel, e, Position(e), pressed: false, scrollDelta: CorePoint.Zero);

    public PointerEvent TranslateWheel(PointerWheelEventArgs e) =>
        Create(
            PointerEventType.Scroll,
            e,
            Position(e),
            pressed: false,
            scrollDelta: new CorePoint(e.Delta.X, e.Delta.Y));

    public static CorePoint ToCore(global::Avalonia.Point point) => new(point.X, point.Y);

    public static PointerButtons MapButton(AvaloniaMouseButton button) => button switch
    {
        AvaloniaMouseButton.Left => PointerButtons.Primary,
        AvaloniaMouseButton.Middle => PointerButtons.Tertiary,
        AvaloniaMouseButton.Right => PointerButtons.Secondary,
        _ => PointerButtons.None,
    };

    public static PointerButtons ButtonOf(PointerPointProperties properties)
    {
        var buttons = PointerButtons.None;

        if (properties.IsLeftButtonPressed)
            buttons |= PointerButtons.Primary;

        if (properties.IsMiddleButtonPressed)
            buttons |= PointerButtons.Tertiary;

        if (properties.IsRightButtonPressed)
            buttons |= PointerButtons.Secondary;

        return buttons;
    }

    public static KeyboardModifiers MapModifiers(KeyModifiers modifiers)
    {
        var result = KeyboardModifiers.None;

        if (modifiers.HasFlag(KeyModifiers.Shift))
            result |= KeyboardModifiers.Shift;

        if (modifiers.HasFlag(KeyModifiers.Control))
            result |= KeyboardModifiers.Ctrl;

        if (modifiers.HasFlag(KeyModifiers.Alt))
            result |= KeyboardModifiers.Alt;

        if (modifiers.HasFlag(KeyModifiers.Meta))
            result |= KeyboardModifiers.Meta;

        return result;
    }

    private PointerEvent Create(
        PointerEventType type,
        PointerEventArgs e,
        CorePoint position,
        bool pressed,
        CorePoint scrollDelta)
    {
        var change = new PointerInputChange(
            e.Pointer.Id,
            position,
            position,
            pressed,
            previousPressed: false,
            scrollDelta);

        return new PointerEvent(
            type,
            new[] { change },
            ButtonOf(e.Properties),
            MapModifiers(e.KeyModifiers));
    }

    private CorePoint Position(PointerEventArgs e) => ToCore(e.GetPosition(_relativeTo));
}
