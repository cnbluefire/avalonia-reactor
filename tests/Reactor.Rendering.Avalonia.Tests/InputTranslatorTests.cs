using Avalonia.Input;
using Reactor.Core;
using Xunit;
using AvaloniaKey = global::Avalonia.Input.Key;
using AvaloniaMouseButton = global::Avalonia.Input.MouseButton;
using CoreKey = Reactor.Core.Key;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
public sealed class InputTranslatorTests
{
    static InputTranslatorTests() => TestPlatform.Initialize();
    [Theory]
    [InlineData(AvaloniaMouseButton.Left, PointerButtons.Primary)]
    [InlineData(AvaloniaMouseButton.Middle, PointerButtons.Tertiary)]
    [InlineData(AvaloniaMouseButton.Right, PointerButtons.Secondary)]
    [InlineData(AvaloniaMouseButton.None, PointerButtons.None)]
    public void MapButton_Maps_Avalonia_To_Core(AvaloniaMouseButton source, PointerButtons expected)
    {
        Assert.Equal(expected, InputTranslator.MapButton(source));
    }

    [Fact]
    public void ButtonOf_Reads_Pressed_Buttons()
    {
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var right = new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed);
        var none = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);

        Assert.Equal(PointerButtons.Primary, InputTranslator.ButtonOf(left));
        Assert.Equal(PointerButtons.Secondary, InputTranslator.ButtonOf(right));
        Assert.Equal(PointerButtons.None, InputTranslator.ButtonOf(none));
    }

    [Fact]
    public void ToCore_Converts_Point()
    {
        var point = InputTranslator.ToCore(new global::Avalonia.Point(3, 4));

        Assert.Equal(3, point.X);
        Assert.Equal(4, point.Y);
    }

    [Fact]
    public void MapTimestamp_Converts_Millis_To_Nanos()
    {
        // Avalonia 时间戳是毫秒计数；Core 侧用单调纳秒，16ms 应为 16_000_000ns（速度估算依赖真实 dt）。
        Assert.Equal(16_000_000L, InputTranslator.MapTimestamp(16UL));
        Assert.Equal(1_500_000_000L, InputTranslator.MapTimestamp(1500UL));
    }

    [Theory]
    [InlineData(AvaloniaKey.Tab, CoreKey.Tab)]
    [InlineData(AvaloniaKey.Enter, CoreKey.Enter)]
    [InlineData(AvaloniaKey.Escape, CoreKey.Escape)]
    [InlineData(AvaloniaKey.Space, CoreKey.Space)]
    [InlineData(AvaloniaKey.Back, CoreKey.Backspace)]
    [InlineData(AvaloniaKey.Left, CoreKey.Left)]
    [InlineData(AvaloniaKey.Right, CoreKey.Right)]
    [InlineData(AvaloniaKey.Up, CoreKey.Up)]
    [InlineData(AvaloniaKey.Down, CoreKey.Down)]
    [InlineData(AvaloniaKey.F1, CoreKey.Unknown)]
    public void MapKey_Maps_Avalonia_To_Core(AvaloniaKey source, CoreKey expected)
    {
        Assert.Equal(expected, InputTranslator.MapKey(source));
    }
}
