using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Gallery;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>§7.2 内容可见性回归：真实 GalleryComponent 树内每个已排列文本/输入节点
/// 的生效画刷不得透明（ComboBox 头、TextField、PasswordBox 曾整片不可见）。
/// 纯逻辑面：引擎+量测+排列，字体量测走真实 AvaloniaTextShaper（FontTestBootstrap）。</summary>
public sealed class TextVisibilityTests
{
    static void Layout(Node root)
    {
        root.SetTreeViewportSize(new Size(1100, 750));
        root.Measure(Constraints.Loose(1100, 750), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static string BrushDesc(Brush? brush) => brush switch
    {
        SolidColor solid => $"SolidColor(A={solid.Color.A},R={solid.Color.R},G={solid.Color.G},B={solid.Color.B})",
        null => "null",
        var other => other.GetType().Name,
    };

    [Fact]
    public void All_Placed_Text_Has_Visible_Brush()
    {
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new GalleryComponent(_ => { }), new AvaloniaTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        scheduler.RunFrame();
        Layout(root);

        var offenders = new List<string>();
        var textInputCount = 0;
        void Walk(Node node)
        {
            if (node is TextNode text && text.IsPlaced && text.Text.Length > 0)
            {
                var brush = text.Style.EffectiveBrush;
                if (brush is SolidColor solid && solid.Color.A == 0)
                    offenders.Add($"TextNode '{text.Text}' brush={BrushDesc(brush)} styleColor=A{ text.Style.Color.A} brushProp={BrushDesc(text.Style.Brush)}");
            }

            if (node is TextInputNode input)
            {
                textInputCount++;
                if (input.IsPlaced)
                {
                    var brush = input.Style.EffectiveBrush;
                    if (brush is SolidColor solid && solid.Color.A == 0)
                        offenders.Add($"TextInputNode value='{input.Value}' brush={BrushDesc(brush)} styleColor=A{input.Style.Color.A} brushProp={BrushDesc(input.Style.Brush)} fontSize={input.Style.FontSize} family={input.Style.FontFamily ?? "null"}");
                }
            }

            foreach (var child in node.Children)
                Walk(child);
        }

        Walk(root);
        Assert.True(textInputCount > 0, "未找到任何 TextInputNode（探针失效）");
        Assert.True(offenders.Count == 0,
            $"透明文本 {offenders.Count} 处:\n" + string.Join("\n", offenders));
    }
}
