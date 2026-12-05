using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class ReactorRootTests
{
    static ReactorRootTests() => TestPlatform.Initialize();

    [Fact]
    public void Measures_Places_And_Renders_Node_Tree()
    {
        var root = new ContainerNode(new FillMax());
        root.Modifiers.Add(new Background(Color.FromRgb(0, 128, 64)));

        var control = new ReactorRoot(new AvaloniaTextShaper()) { Width = 16, Height = 16 };
        control.SetRoot(root);
        control.Measure(new global::Avalonia.Size(16, 16));
        control.Arrange(new global::Avalonia.Rect(0, 0, 16, 16));

        Assert.Equal(16, root.Size.Width);
        Assert.Equal(16, root.Size.Height);

        using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
            new global::Avalonia.PixelSize(16, 16));
        target.Render(control);

        var pixel = PixelReader.Read(target, 8, 8);

        Assert.InRange(pixel.R, 0, 1);
        Assert.InRange(pixel.G, 127, 129);
        Assert.InRange(pixel.B, 63, 65);
        Assert.InRange(pixel.A, 255, 255);
    }
}
