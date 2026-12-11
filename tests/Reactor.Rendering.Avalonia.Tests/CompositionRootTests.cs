using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
public sealed class CompositionRootTests
{
    static CompositionRootTests() => TestPlatform.Initialize();

    [Fact]
    public void Measures_And_Places_Core_Tree_Without_Attaching_Composition()
    {
        var root = new ContainerNode(new FillMax());
        root.Modifiers.Add(new Background(Color.FromRgb(0, 128, 64)));

        var control = new CompositionRoot(new AvaloniaTextShaper())
        {
            Width = 16,
            Height = 16,
        };

        control.SetRoot(root);
        control.Measure(new global::Avalonia.Size(16, 16));
        control.Arrange(new global::Avalonia.Rect(0, 0, 16, 16));

        Assert.Equal(16, root.Size.Width);
        Assert.Equal(16, root.Size.Height);
        Assert.True(root.IsPlaced);

        // 未挂到视觉树时没有合成器，不应创建视觉树；测量/摆放仍必须工作。
        Assert.Null(control.Tree);
    }

    [Fact]
    public void Host_Fills_Available_Size_By_Default()
    {
        var root = new ContainerNode(new BoxLayout()).Add(new ContainerNode(new FixedSize(10, 10)));
        var control = new CompositionRoot(new AvaloniaTextShaper());

        control.SetRoot(root);
        control.Measure(new global::Avalonia.Size(800, 600));

        Assert.Equal(800, control.DesiredSize.Width);
        Assert.Equal(600, control.DesiredSize.Height);
        Assert.Equal(10, root.Size.Width);
    }

    [Fact]
    public void FrameStatsOverlay_Toggle_Creates_Recorder_On_First_Enable()
    {
        var previous = Environment.GetEnvironmentVariable("REACTOR_FRAME_STATS");
        Environment.SetEnvironmentVariable("REACTOR_FRAME_STATS", null);
        try
        {
            var control = new CompositionRoot(new AvaloniaTextShaper());
            Assert.False(control.FrameStatsOverlayEnabled);
            Assert.Null(control.FrameRecorder);

            control.FrameStatsOverlayEnabled = true;
            Assert.NotNull(control.FrameRecorder);
            var recorder = control.FrameRecorder;

            // 未挂树时关停不抛错；记录器保留，再次开启不重建。
            control.FrameStatsOverlayEnabled = false;
            control.FrameStatsOverlayEnabled = true;
            Assert.Same(recorder, control.FrameRecorder);
        }
        finally
        {
            Environment.SetEnvironmentVariable("REACTOR_FRAME_STATS", previous);
        }
    }

    [Fact]
    public void Routes_Tab_To_FocusOwner_After_Root_Is_Laid_Out()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        var second = new ContainerNode(new FixedSize(20, 20));
        var root = new ContainerNode(new RowLayout());
        root.Add(first, second);

        var firstFocus = new Focusable();
        var secondFocus = new Focusable();
        first.Modifiers.Add(firstFocus);
        second.Modifiers.Add(secondFocus);

        var control = new CompositionRoot(new AvaloniaTextShaper())
        {
            Width = 40,
            Height = 20,
        };

        control.SetRoot(root);
        control.Measure(new global::Avalonia.Size(40, 20));
        control.Arrange(new global::Avalonia.Rect(0, 0, 40, 20));

        Assert.NotNull(control.FocusOwner);
        Assert.True(control.FocusOwner!.RequestFocus(firstFocus));

        Assert.True(control.DispatchKey(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));
        Assert.Same(secondFocus, control.FocusOwner.Focused);
    }

    [Fact]
    public void Exposes_Semantics_Snapshot_After_Arrange()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        var second = new ContainerNode(new FixedSize(20, 20));
        second.Modifiers.Add(new Semantics { Name = "second" });

        var root = new ContainerNode(new RowLayout());
        root.Add(first, second);

        var control = new CompositionRoot(new AvaloniaTextShaper())
        {
            Width = 40,
            Height = 20,
        };

        control.SetRoot(root);
        control.Measure(new global::Avalonia.Size(40, 20));
        control.Arrange(new global::Avalonia.Rect(0, 0, 40, 20));

        Assert.NotNull(control.SemanticsOwner);
        var node = Assert.Single(control.SemanticsOwner!.Root.Children);
        Assert.Same(second, node.LayoutNode);
        Assert.Equal("second", node.Config.Get(SemanticsProperties.ContentDescription));
        Assert.Equal(20, node.BoundsInRoot.X, 3);
    }
}
