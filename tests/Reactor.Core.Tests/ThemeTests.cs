using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// WinUI3 主题契约：Light/Dark 语义色逐项转录自 WinUI 资源、强调色由基色派生、
/// 主题切换经快照观察让读过主题的节点绘制失效（且同值切换不通知）。
/// 本文件会临时改进程级 ThemeAmbient，恢复 Dark 后退出；程序集已串行（见 AssemblyInfo）。
/// </summary>
public sealed class ThemeTests
{
    [Fact]
    public void Palette_Matches_Winui_Resources()
    {
        var dark = UiTheme.Dark();
        Assert.Equal(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), dark.TextFillColorPrimary);
        Assert.Equal(Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF), dark.ControlFillColorDefault);
        Assert.Equal(Color.FromArgb(0xFF, 0x20, 0x20, 0x20), dark.SolidBackgroundFillColorBase);
        Assert.Equal(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF), dark.ControlStrongStrokeColorDisabled);

        var light = UiTheme.Light();
        Assert.Equal(Color.FromArgb(0xE4, 0x00, 0x00, 0x00), light.TextFillColorPrimary);
        Assert.Equal(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF), light.ControlFillColorDefault);
        Assert.Equal(Color.FromArgb(0xFF, 0xF3, 0xF3, 0xF3), light.SolidBackgroundFillColorBase);
        Assert.Equal(Color.FromArgb(0x37, 0x00, 0x00, 0x00), light.ControlStrongStrokeColorDisabled);
    }

    [Fact]
    public void Accent_Derivation_Follows_Winui_Direction()
    {
        var baseBlue = UiTheme.DefaultAccent;

        var dark = UiTheme.Dark();
        // Dark 填充用提亮后的 Light2：明度高于基色；Hover/Pressed 为其 90%/80% 不透明度。
        Assert.True(Luminance(dark.AccentFillColorDefault) > Luminance(baseBlue));
        Assert.Equal((byte)System.Math.Round(dark.AccentFillColorDefault.A * 0.9), dark.AccentFillColorSecondary.A);
        Assert.Equal((byte)System.Math.Round(dark.AccentFillColorDefault.A * 0.8), dark.AccentFillColorTertiary.A);
        Assert.Equal(baseBlue, dark.AccentFillColorSelectedTextBackground);

        var light = UiTheme.Light();
        // Light 填充用压暗后的 Dark1：明度低于基色。
        Assert.True(Luminance(light.AccentFillColorDefault) < Luminance(baseBlue));

        // 自定义基色全链路派生（基色原样保留在 Accent 与 SelectedTextBackground）。
        var custom = Color.FromRgb(0xD8, 0x3B, 0x01);
        var customDark = UiTheme.Dark(custom);
        Assert.Equal(custom, customDark.Accent);
        Assert.Equal(custom, customDark.AccentFillColorSelectedTextBackground);
        Assert.NotEqual(dark.AccentFillColorDefault, customDark.AccentFillColorDefault);

        // 变体切换保留基色。
        Assert.Equal(custom, customDark.WithVariant(ThemeVariant.Light).Accent);
        Assert.Equal(custom, customDark.WithAccent(custom).Accent);
    }

    [Fact]
    public void Theme_Equality_Is_By_Variant_And_Accent()
    {
        Assert.Equal(UiTheme.Dark(), UiTheme.Dark());
        Assert.Equal(UiTheme.Dark().GetHashCode(), UiTheme.Dark().GetHashCode());
        Assert.NotEqual(UiTheme.Dark(), UiTheme.Light());
        Assert.NotEqual(UiTheme.Dark(), UiTheme.Dark(Color.FromRgb(1, 2, 3)));
    }

    [Fact]
    public void Default_Text_Style_Follows_Theme_Explicit_Style_Respected()
    {
        Assert.Equal(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), UiTheme.Dark().TextColorFor(TextStyle.Default));
        Assert.Equal(Color.FromArgb(0xE4, 0x00, 0x00, 0x00), UiTheme.Light().TextColorFor(TextStyle.Default));

        var explicitStyle = TextStyle.Default with { Color = Color.FromRgb(0xE7, 0x48, 0x56) };
        Assert.Equal(Color.FromRgb(0xE7, 0x48, 0x56), UiTheme.Light().TextColorFor(explicitStyle));
        Assert.Equal(explicitStyle.EffectiveBrush, UiTheme.Dark().TextBrushFor(explicitStyle));
        Assert.Equal(
            Brush.Solid(Color.FromArgb(0xE4, 0x00, 0x00, 0x00)),
            UiTheme.Light().TextBrushFor(TextStyle.Default));
    }

    [Fact]
    public void Theme_Switch_Invalidates_Draw_And_Same_Value_Is_NoOp()
    {
        ThemeAmbient.Set(UiTheme.Dark());
        try
        {
            var (buttonEngine, button) = MountButton();
            using var _ = buttonEngine;
            Layout(button, 120, 40);

            var darkFill = Assert.Single(DrawOps(button).OfType<FillRoundedRectOp>());
            Assert.Equal(UiTheme.Dark().AccentFillColorDefault, SolidColorOf(darkFill.Fill));
            Assert.True(button.IsSelfDrawValid);

            // 同值主题（新实例但值相等）：快照判定无变化，不失效。
            ThemeAmbient.Set(UiTheme.Dark());
            Assert.True(button.IsSelfDrawValid);

            // 切浅色：绘制期读过主题的节点立刻失效，重绘得到浅色主题的强调填充。
            ThemeAmbient.SetVariant(ThemeVariant.Light);
            Assert.False(button.IsSelfDrawValid);

            var lightFill = Assert.Single(DrawOps(button).OfType<FillRoundedRectOp>());
            Assert.Equal(UiTheme.Light().AccentFillColorDefault, SolidColorOf(lightFill.Fill));
            Assert.True(button.IsSelfDrawValid);
        }
        finally
        {
            ThemeAmbient.Set(UiTheme.Dark());
        }
    }

    [Fact]
    public void Switch_Off_Track_Uses_ControlAltFill()
    {
        ThemeAmbient.Set(UiTheme.Dark());
        try
        {
            var (engine, node) = MountSwitch();
            using var _ = engine;
            Layout(node, 40, 20);

            var darkOps = DrawOps(node);
            var darkFill = Assert.IsType<FillRoundedRectOp>(darkOps[0]);
            Assert.Equal(UiTheme.Dark().ControlAltFillColorSecondary, SolidColorOf(darkFill.Fill));
            var darkStroke = Assert.IsType<StrokeRoundedRectOp>(darkOps[1]);
            Assert.Equal(UiTheme.Dark().ControlStrongStrokeColorDefault, SolidColorOf(darkStroke.Stroke));
            Assert.Equal(1, darkStroke.Width);

            // Light 关闭轨道近透明（ControlAltFillColorSecondary=#06000000），不再是误用的强填充灰。
            ThemeAmbient.SetVariant(ThemeVariant.Light);
            var lightOps = DrawOps(node);
            var lightFill = Assert.IsType<FillRoundedRectOp>(lightOps[0]);
            Assert.Equal(UiTheme.Light().ControlAltFillColorSecondary, SolidColorOf(lightFill.Fill));
        }
        finally
        {
            ThemeAmbient.Set(UiTheme.Dark());
        }
    }

    [Fact]
    public void Winui_Control_Metrics()
    {
        // ToggleSwitch 轨道 40×20（拇指直径 12 由绘制比例保证，尺寸只断言轨道）。
        var (swEngine, sw) = MountSwitch();
        using var _ = swEngine;
        sw.Measure(Constraints.Loose(200, 100), new MeasureContext());
        Assert.Equal(40, sw.Size.Width);
        Assert.Equal(20, sw.Size.Height);

        // Button：内边距 11,5,11,6 + 最小高 32（内容 40×16 → 62×32）。
        var (buttonEngine, button) = MountButton();
        using var _2 = buttonEngine;
        button.Measure(Constraints.Loose(200, 100), new MeasureContext());
        Assert.Equal(62, button.Size.Width);
        Assert.Equal(32, button.Size.Height);
    }

    static double Luminance(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    static Color SolidColorOf(Brush brush) => Assert.IsType<SolidColor>(brush).Color;

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    static void Layout(Node node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static (ComponentEngine Engine, ContainerNode Node) MountSwitch()
    {
        var engine = new ComponentEngine(
            new SwitchHost(), new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return (engine, FindToggle(engine.Root!));
    }

    static ContainerNode FindToggle(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ToggleState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindToggle(child); }
            catch (System.InvalidOperationException) { }
        }

        throw new System.InvalidOperationException("开关组装根未找到。");
    }

    private sealed record SwitchHost : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) => ctx.Switch(false, null);
    }

    static (ComponentEngine Engine, ContainerNode Node) MountButton()
    {
        var engine = new ComponentEngine(
            new ButtonHost(), new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return (engine, FindButton(engine.Root!));
    }

    static ContainerNode FindButton(Node root)
    {
        if (root.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.ButtonState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindButton(child); }
            catch (System.InvalidOperationException) { }
        }

        throw new System.InvalidOperationException("按钮组装根未找到。");
    }

    private sealed record ButtonHost : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            ctx.Button(ButtonVariant.Filled, null, true, false,
                new ContainerElement { Modifier = new SizeElement(40, 16) });
    }
}
