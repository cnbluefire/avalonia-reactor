using System;

namespace Reactor.Core;

/// <summary>主题变体（对应 WinUI 的 Light/Dark 主题字典）。</summary>
public enum ThemeVariant
{
    Light,
    Dark,
}

/// <summary>
/// WinUI3 Fluent 主题色板（对应 <c>ThemeDictionaries</c> 的语义色资源）：
/// 每个语义色一份，Light/Dark 两套逐项转录自 `Common_themeresources_any.xaml`
/// （Default 段即 Dark）；强调色按 WinUI 规则由基色经明度派生
/// （Dark 填充用 Light2、文字用 Light3/Light2；Light 填充用 Dark1、文字用 Dark2/Dark3/Dark1，
/// 派生算法为明度移位近似）。控件在绘制时读 <see cref="ThemeAmbient.Current"/>。
/// </summary>
public sealed class UiTheme : IEquatable<UiTheme>
{
    private UiTheme(ThemeVariant variant, Color accent)
    {
        Variant = variant;
        Accent = accent;

        var dark = variant == ThemeVariant.Dark;
        TextFillColorPrimary = C(dark, 0xFFFFFFFF, 0xE4000000);
        TextFillColorSecondary = C(dark, 0xC5FFFFFF, 0x9E000000);
        TextFillColorTertiary = C(dark, 0x87FFFFFF, 0x72000000);
        TextFillColorDisabled = C(dark, 0x5DFFFFFF, 0x5C000000);
        TextFillColorInverse = C(dark, 0xE4000000, 0xFFFFFFFF);
        AccentTextFillColorDisabled = C(dark, 0x5DFFFFFF, 0x5C000000);
        TextOnAccentFillColorSelectedText = C(dark, 0xFFFFFFFF, 0xFFFFFFFF);
        TextOnAccentFillColorPrimary = C(dark, 0xFF000000, 0xFFFFFFFF);
        TextOnAccentFillColorSecondary = C(dark, 0x80000000, 0xB3FFFFFF);
        TextOnAccentFillColorDisabled = C(dark, 0x87FFFFFF, 0xFFFFFFFF);

        ControlFillColorDefault = C(dark, 0x0FFFFFFF, 0xB3FFFFFF);
        ControlFillColorSecondary = C(dark, 0x15FFFFFF, 0x80F9F9F9);
        ControlFillColorTertiary = C(dark, 0x08FFFFFF, 0x4DF9F9F9);
        ControlFillColorQuarternary = C(dark, 0x0FFFFFFF, 0xC2F3F3F3);
        ControlFillColorDisabled = C(dark, 0x0BFFFFFF, 0x4DF9F9F9);
        ControlFillColorTransparent = C(dark, 0x00FFFFFF, 0x00FFFFFF);
        ControlFillColorInputActive = C(dark, 0xB31E1E1E, 0xFFFFFFFF);
        ControlAltFillColorSecondary = C(dark, 0x19000000, 0x06000000);
        ControlAltFillColorTertiary = C(dark, 0x0BFFFFFF, 0x0F000000);
        ControlAltFillColorQuarternary = C(dark, 0x12FFFFFF, 0x18000000);
        ControlAltFillColorDisabled = C(dark, 0x00FFFFFF, 0x00FFFFFF);
        ControlStrongFillColorDefault = C(dark, 0x8BFFFFFF, 0x72000000);
        ControlStrongFillColorDisabled = C(dark, 0x3FFFFFFF, 0x51000000);
        ControlStrongStrokeColorDefault = C(dark, 0x8BFFFFFF, 0x72000000);
        ControlStrongStrokeColorDisabled = C(dark, 0x28FFFFFF, 0x37000000);
        ControlSolidFillColorDefault = C(dark, 0xFF454545, 0xFFFFFFFF);

        SubtleFillColorTransparent = C(dark, 0x00FFFFFF, 0x00FFFFFF);
        SubtleFillColorSecondary = C(dark, 0x0FFFFFFF, 0x09000000);
        SubtleFillColorTertiary = C(dark, 0x0AFFFFFF, 0x06000000);
        SubtleFillColorDisabled = C(dark, 0x00FFFFFF, 0x00FFFFFF);

        AccentFillColorSelectedTextBackground = accent;
        AccentFillColorDefault = dark ? Lighten(accent, 0.30) : Darken(accent, 0.15);
        AccentFillColorSecondary = WithAlpha(AccentFillColorDefault, 0.9);
        AccentFillColorTertiary = WithAlpha(AccentFillColorDefault, 0.8);
        AccentFillColorDisabled = C(dark, 0x28FFFFFF, 0x37000000);
        AccentTextFillColorPrimary = dark ? Lighten(accent, 0.45) : Darken(accent, 0.30);
        AccentTextFillColorSecondary = dark ? Lighten(accent, 0.45) : Darken(accent, 0.45);
        AccentTextFillColorTertiary = dark ? Lighten(accent, 0.30) : Darken(accent, 0.15);

        ControlStrokeColorDefault = C(dark, 0x12FFFFFF, 0x0F000000);
        ControlStrokeColorSecondary = C(dark, 0x18FFFFFF, 0x29000000);
        ControlStrokeColorOnAccentDefault = C(dark, 0x14FFFFFF, 0x14FFFFFF);
        ControlStrokeColorOnAccentSecondary = C(dark, 0x23000000, 0x66000000);
        ControlStrokeColorOnAccentTertiary = C(dark, 0x37000000, 0x37000000);
        ControlStrokeColorOnAccentDisabled = C(dark, 0x33000000, 0x0F000000);
        CardStrokeColorDefault = C(dark, 0x19000000, 0x0F000000);
        DividerStrokeColorDefault = C(dark, 0x15FFFFFF, 0x0F000000);
        FocusStrokeColorOuter = C(dark, 0xFFFFFFFF, 0xE4000000);
        FocusStrokeColorInner = C(dark, 0xB3000000, 0xB3FFFFFF);

        CardBackgroundFillColorDefault = C(dark, 0x0DFFFFFF, 0xB3FFFFFF);
        CardBackgroundFillColorSecondary = C(dark, 0x08FFFFFF, 0x80F6F6F6);
        CardBackgroundFillColorTertiary = C(dark, 0x12FFFFFF, 0xFFFFFFFF);
        SmokeFillColorDefault = C(dark, 0x4D000000, 0x4D000000);
        LayerFillColorDefault = C(dark, 0x4C3A3A3A, 0x80FFFFFF);
        LayerFillColorAlt = C(dark, 0x0DFFFFFF, 0xFFFFFFFF);

        SolidBackgroundFillColorBase = C(dark, 0xFF202020, 0xFFF3F3F3);
        SolidBackgroundFillColorSecondary = C(dark, 0xFF1C1C1C, 0xFFEEEEEE);
        SolidBackgroundFillColorTertiary = C(dark, 0xFF282828, 0xFFF9F9F9);
        SolidBackgroundFillColorQuarternary = C(dark, 0xFF2C2C2C, 0xFFFFFFFF);
        SolidBackgroundFillColorQuinary = C(dark, 0xFF333333, 0xFFFDFDFD);
        SolidBackgroundFillColorSenary = C(dark, 0xFF373737, 0xFFFFFFFF);
        SolidBackgroundFillColorBaseAlt = C(dark, 0xFF0A0A0A, 0xFFDADADA);

        SystemFillColorSuccess = C(dark, 0xFF6CCB5F, 0xFF0F7B0F);
        SystemFillColorCaution = C(dark, 0xFFFCE100, 0xFF9D5D00);
        SystemFillColorCritical = C(dark, 0xFFFF99A4, 0xFFC42B1C);
        SystemFillColorNeutral = C(dark, 0x8BFFFFFF, 0x72000000);
        SystemFillColorSolidNeutral = C(dark, 0xFF9D9D9D, 0xFF8A8A8A);
    }

    static Color C(bool dark, uint darkArgb, uint lightArgb)
    {
        var argb = dark ? darkArgb : lightArgb;
        return new Color(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    /// <summary>WinUI 默认基色（系统强调蓝）。</summary>
    public static readonly Color DefaultAccent = Color.FromRgb(0x00, 0x78, 0xD4);

    /// <summary>控件统一圆角（`ControlCornerRadius`）。</summary>
    public const double ControlCornerRadius = 4;

    public ThemeVariant Variant { get; }

    /// <summary>基色强调色。</summary>
    public Color Accent { get; }

    public Color TextFillColorPrimary { get; }
    public Color TextFillColorSecondary { get; }
    public Color TextFillColorTertiary { get; }
    public Color TextFillColorDisabled { get; }
    public Color TextFillColorInverse { get; }
    public Color AccentTextFillColorPrimary { get; }
    public Color AccentTextFillColorSecondary { get; }
    public Color AccentTextFillColorTertiary { get; }
    public Color AccentTextFillColorDisabled { get; }
    public Color TextOnAccentFillColorSelectedText { get; }
    public Color TextOnAccentFillColorPrimary { get; }
    public Color TextOnAccentFillColorSecondary { get; }
    public Color TextOnAccentFillColorDisabled { get; }

    public Color ControlFillColorDefault { get; }
    public Color ControlFillColorSecondary { get; }
    public Color ControlFillColorTertiary { get; }
    public Color ControlFillColorQuarternary { get; }
    public Color ControlFillColorDisabled { get; }
    public Color ControlFillColorTransparent { get; }
    public Color ControlFillColorInputActive { get; }
    public Color ControlAltFillColorSecondary { get; }
    public Color ControlAltFillColorTertiary { get; }
    public Color ControlAltFillColorQuarternary { get; }
    public Color ControlAltFillColorDisabled { get; }
    public Color ControlStrongFillColorDefault { get; }
    public Color ControlStrongFillColorDisabled { get; }
    public Color ControlStrongStrokeColorDefault { get; }
    public Color ControlStrongStrokeColorDisabled { get; }
    public Color ControlSolidFillColorDefault { get; }

    public Color SubtleFillColorTransparent { get; }
    public Color SubtleFillColorSecondary { get; }
    public Color SubtleFillColorTertiary { get; }
    public Color SubtleFillColorDisabled { get; }

    public Color AccentFillColorSelectedTextBackground { get; }
    public Color AccentFillColorDefault { get; }
    public Color AccentFillColorSecondary { get; }
    public Color AccentFillColorTertiary { get; }
    public Color AccentFillColorDisabled { get; }

    public Color ControlStrokeColorDefault { get; }
    public Color ControlStrokeColorSecondary { get; }
    public Color ControlStrokeColorOnAccentDefault { get; }
    public Color ControlStrokeColorOnAccentSecondary { get; }
    public Color ControlStrokeColorOnAccentTertiary { get; }
    public Color ControlStrokeColorOnAccentDisabled { get; }
    public Color CardStrokeColorDefault { get; }
    public Color DividerStrokeColorDefault { get; }
    public Color FocusStrokeColorOuter { get; }
    public Color FocusStrokeColorInner { get; }

    public Color CardBackgroundFillColorDefault { get; }
    public Color CardBackgroundFillColorSecondary { get; }
    public Color CardBackgroundFillColorTertiary { get; }
    public Color SmokeFillColorDefault { get; }
    public Color LayerFillColorDefault { get; }
    public Color LayerFillColorAlt { get; }

    public Color SolidBackgroundFillColorBase { get; }
    public Color SolidBackgroundFillColorSecondary { get; }
    public Color SolidBackgroundFillColorTertiary { get; }
    public Color SolidBackgroundFillColorQuarternary { get; }
    public Color SolidBackgroundFillColorQuinary { get; }
    public Color SolidBackgroundFillColorSenary { get; }
    public Color SolidBackgroundFillColorBaseAlt { get; }

    public Color SystemFillColorSuccess { get; }
    public Color SystemFillColorCaution { get; }
    public Color SystemFillColorCritical { get; }
    public Color SystemFillColorNeutral { get; }
    public Color SystemFillColorSolidNeutral { get; }

    /// <summary>Dark 主题（默认强调色或指定基色）。</summary>
    public static UiTheme Dark(Color? accent = null) => new(ThemeVariant.Dark, accent ?? DefaultAccent);

    /// <summary>Light 主题（默认强调色或指定基色）。</summary>
    public static UiTheme Light(Color? accent = null) => new(ThemeVariant.Light, accent ?? DefaultAccent);

    /// <summary>按变体生成（基色为空沿用当前主题基色）。</summary>
    public UiTheme WithVariant(ThemeVariant variant) =>
        variant == ThemeVariant.Dark ? Dark(Accent) : Light(Accent);

    /// <summary>换基色派生的同变体主题。</summary>
    public UiTheme WithAccent(Color accent) =>
        Variant == ThemeVariant.Dark ? Dark(accent) : Light(accent);

    /// <summary>
    /// 未显式指定样式（<see cref="TextStyle.Default"/> 哨兵、或颜色与画刷全未指定）时的文本色：
    /// 跟随主题主文本色；显式样式原样尊重（调用方在 Render 里按主题现算样式色时走这条）。
    /// </summary>
    public Color TextColorFor(TextStyle style) =>
        style == TextStyle.Default || (style.Color.A == 0 && style.Brush is null)
            ? TextFillColorPrimary
            : style.Color;

    /// <summary>同上，画刷版（TextField 等以 Brush 绘制文本的控件用）。</summary>
    public Brush TextBrushFor(TextStyle style) =>
        style == TextStyle.Default || (style.Color.A == 0 && style.Brush is null)
            ? Brush.Solid(TextFillColorPrimary)
            : style.EffectiveBrush;

    /// <summary>值相等（变体 + 基色相同即等）：主题快照据此判定“无变化不通知”。</summary>
    public bool Equals(UiTheme? other) =>
        other is not null && Variant == other.Variant && Accent == other.Accent;

    public override bool Equals(object? obj) => Equals(obj as UiTheme);

    public override int GetHashCode() => HashCode.Combine(Variant, Accent);

    static Color WithAlpha(Color color, double factor) =>
        color.WithAlpha((byte)Math.Round(color.A * factor));

    /// <summary>明度提亮（fraction 为剩余明度的比例）。</summary>
    static Color Lighten(Color color, double fraction)
    {
        var (h, s, l) = ToHsl(color);
        return FromHsl(h, s, l + (1 - l) * fraction, color.A);
    }

    /// <summary>明度压暗（fraction 为明度缩减比例）。</summary>
    static Color Darken(Color color, double fraction)
    {
        var (h, s, l) = ToHsl(color);
        return FromHsl(h, s, l * (1 - fraction), color.A);
    }

    static (double H, double S, double L) ToHsl(Color color)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max == min)
            return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0)
            : max == g ? (b - r) / d + 2
            : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    static Color FromHsl(double h, double s, double l, byte a)
    {
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        double r, g, b;
        switch (h)
        {
            case < 60: (r, g, b) = (c, x, 0); break;
            case < 120: (r, g, b) = (x, c, 0); break;
            case < 180: (r, g, b) = (0, c, x); break;
            case < 240: (r, g, b) = (0, x, c); break;
            case < 300: (r, g, b) = (x, 0, c); break;
            default: (r, g, b) = (c, 0, x); break;
        }

        return new Color(
            a,
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}

/// <summary>
/// 当前主题环境值（对应 WinUI 的 `Application.Current.RequestedTheme`）：
/// 快照状态，控件在绘制/量测期读取即登记阶段观察，切换主题自动触发对应阶段失效。
/// 默认 Dark（与 Demo 既有深色基调一致）。
/// </summary>
public static class ThemeAmbient
{
    private static readonly SnapshotState<UiTheme> CurrentState = new(UiTheme.Dark());

    /// <summary>当前主题（跟踪读：绘制/量测期读取会登记观察）。</summary>
    public static UiTheme Current => CurrentState.Value;

    /// <summary>当前主题（不登记观察）。</summary>
    public static UiTheme Peek => CurrentState.Peek();

    /// <summary>切换主题（基色为空沿用当前基色）。</summary>
    public static void Set(UiTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        CurrentState.Value = theme;
    }

    /// <summary>切换变体（Light/Dark），基色沿用当前。</summary>
    public static void SetVariant(ThemeVariant variant) => Set(Peek.WithVariant(variant));
}
