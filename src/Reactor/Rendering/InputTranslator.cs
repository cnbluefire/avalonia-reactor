using System.Collections.Generic;
using Avalonia.Input;
using Reactor.Core;
using AvaloniaKey = global::Avalonia.Input.Key;
using AvaloniaMouseButton = global::Avalonia.Input.MouseButton;
using AvaloniaVisual = global::Avalonia.Visual;
using CoreKey = Reactor.Core.Key;
using CorePoint = Reactor.Core.Point;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Avalonia 的原始指针事件翻译成 Core 的坐标和 PointerEvent。
/// Core 只认识自己的 Point / PointerButtons，不认识 Avalonia.Input。
/// </summary>
public sealed class InputTranslator
{
    private readonly AvaloniaVisual? _relativeTo;
    private readonly Dictionary<int, CorePoint> _lastPositions = new();
    private readonly Dictionary<int, bool> _lastPressed = new();
    private readonly Dictionary<int, PointerButtons> _lastButtons = new();

    public InputTranslator(AvaloniaVisual? relativeTo = null)
    {
        _relativeTo = relativeTo;
    }

    public PointerEvent TranslateMove(PointerEventArgs e) =>
        Create(
            PointerEventType.Move,
            e,
            Position(e),
            pressed: ButtonOf(e.Properties) != PointerButtons.None,
            scrollDelta: CorePoint.Zero,
            usePrevious: true);

    public PointerEvent TranslateDown(PointerPressedEventArgs e) =>
        Create(
            PointerEventType.Press,
            e,
            Position(e),
            pressed: true,
            scrollDelta: CorePoint.Zero,
            usePrevious: false,
            clickCount: e.ClickCount);

    public PointerEvent TranslateUp(PointerReleasedEventArgs e) =>
        Create(
            PointerEventType.Release,
            e,
            Position(e),
            pressed: false,
            scrollDelta: CorePoint.Zero,
            usePrevious: true);

    public PointerEvent TranslateCancel(PointerEventArgs e) =>
        Create(
            PointerEventType.Cancel,
            e,
            Position(e),
            pressed: false,
            scrollDelta: CorePoint.Zero,
            usePrevious: true);

    public PointerEvent TranslateWheel(PointerWheelEventArgs e) =>
        Create(
            PointerEventType.Scroll,
            e,
            Position(e),
            pressed: ButtonOf(e.Properties) != PointerButtons.None,
            scrollDelta: new CorePoint(e.Delta.X, e.Delta.Y),
            usePrevious: false);

    /// <summary>
    /// 捕获丢失时没有位置可读。用该指针最后的位置合成一个 Cancel，避免按下路径永远不结束。
    /// </summary>
    public PointerEvent TranslateCancel(int pointerId)
    {
        var position = _lastPositions.TryGetValue(pointerId, out var last)
            ? last
            : CorePoint.Zero;
        var previousPressed = _lastPressed.TryGetValue(pointerId, out var pressed) && pressed;

        Reset(pointerId);
        return new PointerEvent(
            PointerEventType.Cancel,
            new[]
            {
                new PointerInputChange(
                    pointerId,
                    position,
                    position,
                    pressed: false,
                    previousPressed),
            },
            PointerButtons.None,
            KeyboardModifiers.None);
    }

    /// <summary>释放指针状态；下一次 Down 会重新建立 previousPosition。</summary>
    public void Reset(int pointerId)
    {
        _lastPositions.Remove(pointerId);
        _lastPressed.Remove(pointerId);
        _lastButtons.Remove(pointerId);
    }

    public static CorePoint ToCore(global::Avalonia.Point point) => new(point.X, point.Y);

    /// <summary>
    /// Avalonia 时间戳（ulong 毫秒）→ Core 单调纳秒（×1e6）。拖动速度估算依赖真实 dt，独立成函数锁住比例供回归测试。
    /// </summary>
    internal static long MapTimestamp(ulong timestampMillis) => (long)timestampMillis * 1_000_000L;

    public static PointerButtons MapButton(AvaloniaMouseButton button) => button switch
    {
        AvaloniaMouseButton.Left => PointerButtons.Primary,
        AvaloniaMouseButton.Middle => PointerButtons.Tertiary,
        AvaloniaMouseButton.Right => PointerButtons.Secondary,
        _ => PointerButtons.None,
    };

    /// <summary>把 Avalonia 的统一指针类型映射到 Core。Avalonia 在 Windows 上已把 WM_POINTER 的鼠标/触摸/笔归一化到这里。</summary>
    public static PointerKind MapKind(PointerType type) => type switch
    {
        PointerType.Touch => PointerKind.Touch,
        PointerType.Pen => PointerKind.Pen,
        _ => PointerKind.Mouse,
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

    /// <summary>
    /// 把 Avalonia 的按键映射到 Core 的常用键子集。未覆盖的键返回
    /// <see cref="CoreKey.Unknown"/>，仍会派发，应用可以按原始文本处理。
    /// </summary>
    public static CoreKey MapKey(AvaloniaKey key) => key switch
    {
        AvaloniaKey.Tab => CoreKey.Tab,
        AvaloniaKey.Enter => CoreKey.Enter,
        AvaloniaKey.Escape => CoreKey.Escape,
        AvaloniaKey.Space => CoreKey.Space,
        AvaloniaKey.Back => CoreKey.Backspace,
        AvaloniaKey.Delete => CoreKey.Delete,
        AvaloniaKey.Home => CoreKey.Home,
        AvaloniaKey.End => CoreKey.End,
        AvaloniaKey.PageUp => CoreKey.PageUp,
        AvaloniaKey.PageDown => CoreKey.PageDown,
        AvaloniaKey.Left => CoreKey.Left,
        AvaloniaKey.Right => CoreKey.Right,
        AvaloniaKey.Up => CoreKey.Up,
        AvaloniaKey.Down => CoreKey.Down,
        _ => CoreKey.Unknown,
    };

    public KeyEvent TranslateKey(KeyEventArgs e, KeyEventType type) =>
        new(MapKey(e.Key), type, MapModifiers(e.KeyModifiers), symbol: e.KeySymbol);

    private PointerEvent Create(
        PointerEventType type,
        PointerEventArgs e,
        CorePoint position,
        bool pressed,
        CorePoint scrollDelta,
        bool usePrevious,
        int clickCount = 0)
    {
        var pointerId = e.Pointer.Id;
        var previousPosition = usePrevious && _lastPositions.TryGetValue(pointerId, out var last)
            ? last
            : position;
        var previousPressed = usePrevious &&
                              _lastPressed.TryGetValue(pointerId, out var wasPressed) &&
                              wasPressed;

        var change = new PointerInputChange(
            pointerId,
            position,
            previousPosition,
            pressed,
            previousPressed,
            scrollDelta,
            isInitiallyConsumed: false,
            kind: MapKind(e.Pointer.Type),
            timestampNanos: MapTimestamp(e.Timestamp),
            clickCount: clickCount);

        _lastPositions[pointerId] = position;
        _lastPressed[pointerId] = pressed;

        // 弹起事件的属性在部分平台（含 headless）已不带被释放的按钮位：回落到按下次跟踪的按钮集，
        // 使松手触发（右键菜单/Click）能辨认是哪个键弹起；真实平台属性非空时行为不变。
        var buttons = ButtonOf(e.Properties);
        if (type == PointerEventType.Release)
        {
            if (buttons == PointerButtons.None &&
                _lastButtons.TryGetValue(pointerId, out var lastButtons))
            {
                buttons = lastButtons;
            }

            _lastButtons[pointerId] = PointerButtons.None;
        }
        else
        {
            _lastButtons[pointerId] = buttons;
        }

        return new PointerEvent(
            type,
            new[] { change },
            buttons,
            MapModifiers(e.KeyModifiers));
    }

    private CorePoint Position(PointerEventArgs e) => ToCore(e.GetPosition(_relativeTo));
}
