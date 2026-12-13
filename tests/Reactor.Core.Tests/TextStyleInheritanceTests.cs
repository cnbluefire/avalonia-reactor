using Xunit;

namespace Reactor.Core.Tests;

/// <summary>TextStyle 未指定哨兵 + 字段级合并 + 最终回落（LocalTextStyle 机制的 Core 纯逻辑面）。</summary>
public sealed class TextStyleInheritanceTests
{
    [Fact]
    public void MergeOver_Specified_Wins_Unspecified_Inherits()
    {
        var under = new TextStyle("Consolas", 20, FontWeight.Bold,
            Color: Color.Hex(0x112233), LineHeight: 28);
        var over = new TextStyle(null, 0, FontWeight.Unspecified,
            Color: default, LetterSpacing: 2);

        var merged = over.MergeOver(under);

        Assert.Equal("Consolas", merged.FontFamily);
        Assert.Equal(20, merged.FontSize);
        Assert.Equal(FontWeight.Bold, merged.Weight);
        Assert.Equal(Color.Hex(0x112233), merged.Color);
        Assert.Equal(28, merged.LineHeight);
        Assert.Equal(2, merged.LetterSpacing);
    }

    [Fact]
    public void MergeOver_Own_Specified_Wins_Every_Field()
    {
        var under = new TextStyle("Consolas", 20, FontWeight.Bold,
            Color: Color.Hex(0x112233));
        var over = new TextStyle("Arial", 12, FontWeight.SemiBold,
            Color: Color.Hex(0x445566));

        var merged = over.MergeOver(under);

        Assert.Equal("Arial", merged.FontFamily);
        Assert.Equal(12, merged.FontSize);
        Assert.Equal(FontWeight.SemiBold, merged.Weight);
        Assert.Equal(Color.Hex(0x445566), merged.Color);
    }

    [Fact]
    public void ResolveFallbacks_Fills_Framework_Defaults_Except_Family()
    {
        var resolved = TextStyle.Unspecified.ResolveFallbacks();

        Assert.Null(resolved.FontFamily);
        Assert.Equal(14, resolved.FontSize);
        Assert.Equal(FontWeight.Normal, resolved.Weight);
        Assert.Equal(FontStyle.Normal, resolved.Style);
        Assert.Equal(TextAlignment.Left, resolved.Alignment);
        Assert.Equal(TextWrapping.NoWrap, resolved.Wrapping);
        Assert.NotEqual(0, resolved.Color.A);
    }

    [Fact]
    public void ResolveFallbacks_Preserves_Specified_Values()
    {
        var style = new TextStyle("Consolas", 22, FontWeight.Bold,
            Color: Color.Hex(0x010203));

        var resolved = style.ResolveFallbacks();

        Assert.Equal("Consolas", resolved.FontFamily);
        Assert.Equal(22, resolved.FontSize);
        Assert.Equal(FontWeight.Bold, resolved.Weight);
        Assert.Equal(Color.Hex(0x010203), resolved.Color);
    }
}
