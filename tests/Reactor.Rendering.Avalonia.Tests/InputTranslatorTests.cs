using Avalonia.Input;
using Reactor.Core;
using Xunit;
using AvaloniaMouseButton = global::Avalonia.Input.MouseButton;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class InputTranslatorTests
{
    [Theory]
    [InlineData(AvaloniaMouseButton.Left, PointerButton.Left)]
    [InlineData(AvaloniaMouseButton.Middle, PointerButton.Middle)]
    [InlineData(AvaloniaMouseButton.Right, PointerButton.Right)]
    [InlineData(AvaloniaMouseButton.None, PointerButton.None)]
    public void MapButton_Maps_Avalonia_To_Core(AvaloniaMouseButton source, PointerButton expected)
    {
        Assert.Equal(expected, InputTranslator.MapButton(source));
    }

    [Fact]
    public void ButtonOf_Reads_Pressed_Buttons()
    {
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var right = new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed);
        var none = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);

        Assert.Equal(PointerButton.Left, InputTranslator.ButtonOf(left));
        Assert.Equal(PointerButton.Right, InputTranslator.ButtonOf(right));
        Assert.Equal(PointerButton.None, InputTranslator.ButtonOf(none));
    }

    [Fact]
    public void ToCore_Converts_Point()
    {
        var point = InputTranslator.ToCore(new global::Avalonia.Point(3, 4));

        Assert.Equal(3, point.X);
        Assert.Equal(4, point.Y);
    }
}
