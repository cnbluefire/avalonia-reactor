using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Reactor.Rendering.Avalonia;
using CoreColor = Reactor.Core.Color;
using CoreTextStyle = Reactor.Core.TextStyle;

namespace Reactor.Demo;

/// <summary>
/// <c>--textbench</c>：量文本从“整形”到“提交绘制指令”的终段成本。
///
/// 分两组数据：
/// <list type="number">
/// <item>整形：<see cref="AvaloniaTextShaper.Create(string, TextStyle, double)"/>（框架真实入口）、
/// 裸 <see cref="FormattedText"/>、裸 <see cref="TextLayout"/> 各自建一次要多久；</item>
/// <item>绘制：字形缓存已热之后，一次 <c>DrawText(FormattedText)</c> / <c>TextLayout.Draw</c> /
/// <c>DrawGlyphRun</c> / 位图 blit / 矩形提交各要多久。</item>
/// </list>
///
/// 用 headless 平台 + Skia 和 <see cref="RenderTargetBitmap"/>，所以是 CPU Skia 软件渲染口径。
/// <see cref="RenderTargetBitmap.CreateDrawingContext"/> 返回的是立即执行的平台上下文，
/// 因此这里的耗时已经包含栅格化，而不是只算把指令记进列表。
/// </summary>
public static class TextBench
{
    private const int Width = 512;
    private const int Height = 256;
    private const int N = 2000;
    private const string Text = "The quick brown fox jumps over the lazy dog 0123456789";

    public static int Run()
    {
        var exit = 1;
        HeadlessUnitTestSession.StartNew(typeof(HeadlessAppBuilder))
            .Dispatch(() => exit = RunCore(), CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        return exit;
    }

    private static int RunCore()
    {
        var style = CoreTextStyle.Default with
        {
            FontSize = 16,
            Color = CoreColor.FromRgb(255, 255, 255),
        };

        // ---- 整形 --------------------------------------------------------
        var shaper = new AvaloniaTextShaper();
        var typeface = new Typeface("Segoe UI");
        var foreground = new SolidColorBrush(Colors.Black);

        // 先建一份，后面既做正确性检查，也作为绘制阶段的输入。
        var shaped = shaper.Create(Text, style, double.PositiveInfinity);
        var formatted = new FormattedText(
            Text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            16,
            foreground);

        var layout = new TextLayout(Text, typeface, 16, foreground);
        var shapedRun = layout.TextLines.Count > 0
            ? layout.TextLines[0].TextRuns.Count > 0
                ? layout.TextLines[0].TextRuns[0] as ShapedTextRun
                : null
            : null;

        var results = new TimingResults();

        Measure(results, "shape.shaper    ", N, () => shaper.Create(Text, style, double.PositiveInfinity));
        Measure(results, "shape.formatted ", N, () => new FormattedText(
            Text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            16,
            foreground));
        Measure(results, "shape.textlayout", N, () => new TextLayout(Text, typeface, 16, foreground));

        // ---- 绘制 --------------------------------------------------------
        // 文字大小的位图，模拟“整层文本缓存”的 blit。
        var bitmapWidth = Math.Max(1, (int)Math.Ceiling(layout.Width) + 16);
        var bitmapHeight = Math.Max(1, (int)Math.Ceiling(layout.Height) + 16);

        using var textBitmap = new RenderTargetBitmap(
            new PixelSize(bitmapWidth, bitmapHeight), new Vector(96, 96));
        using (var context = textBitmap.CreateDrawingContext())
            context.DrawText(formatted, new Point(8, 8));

        using var target = new RenderTargetBitmap(new PixelSize(Width, Height), new Vector(96, 96));

        using (var context = target.CreateDrawingContext())
        {
            // 预热：让字形进入 Skia strike/atlas，避免第一遍承担栅格化缓存的构建成本。
            context.DrawText(formatted, new Point(8, 8));
            if (shapedRun is not null)
                context.DrawGlyphRun(foreground, shapedRun.GlyphRun);
        }

        using (var context = target.CreateDrawingContext())
        {
            Measure(results, "draw.formatted  ", N, () => context.DrawText(formatted, new Point(8, 8)));
            Measure(results, "draw.textlayout ", N, () => layout.Draw(context, new Point(8, 8)));

            if (shapedRun is not null)
            {
                Measure(results, "draw.glyphrun   ", N, () =>
                    context.DrawGlyphRun(foreground, shapedRun.GlyphRun));
                Measure(results, "draw.glyph.scale", N, () =>
                {
                    using (context.PushTransform(Matrix.CreateScale(1.25, 1.25)))
                        context.DrawGlyphRun(foreground, shapedRun.GlyphRun);
                });
            }

            Measure(results, "draw.image.text ", N, () =>
                context.DrawImage(textBitmap, new Rect(8, 8, bitmapWidth, bitmapHeight)));
            Measure(results, "draw.rect       ", N, () =>
                context.DrawRectangle(foreground, null, new Rect(8, 72, 240, 20)));
        }

        Console.WriteLine($"N={N}  {Width}x{Height} @96dpi, CPU Skia");
        Console.WriteLine($"text={Text.Length} chars, bitmap={bitmapWidth}x{bitmapHeight}");
        Console.WriteLine();

        // ---- 正确性检查 --------------------------------------------------
        var checks = 0;
        var failures = 0;

        Check("shaper.size", shaped.Size.Width > 0 && shaped.Size.Height > 0,
            shaped.Size.ToString(), ref checks, ref failures);
        Check("formatted.size", formatted.Width > 0 && formatted.Height > 0,
            $"{formatted.Width:0.#}x{formatted.Height:0.#}", ref checks, ref failures);
        Check("textlayout.size", layout.Width > 0 && layout.Height > 0,
            $"{layout.Width:0.#}x{layout.Height:0.#}", ref checks, ref failures);
        Check("glyphrun", shapedRun is not null,
            shapedRun is null ? "<null>" : shapedRun.GlyphRun.GlyphInfos.Count + " glyphs",
            ref checks, ref failures);
        Check("draw.timings", results.AllPositive,
            results.AllPositive ? "all > 0" : "non-positive measurement",
            ref checks, ref failures);

        Console.WriteLine();
        Console.WriteLine(failures == 0
            ? $"PASS  {checks} checks"
            : $"FAIL  {failures} of {checks} checks failed");

        return failures == 0 ? 0 : 1;
    }

    /// <summary>跑两遍取第二遍，排除第一遍的分支预测/JIT 抖动。</summary>
    private static void Measure(TimingResults results, string name, int count, Action action)
    {
        for (var i = 0; i < count; i++)
            action();

        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < count; i++)
            action();
        var end = Stopwatch.GetTimestamp();

        var microseconds = (end - start) * 1_000_000.0 / Stopwatch.Frequency;
        results.Add(name, count, microseconds);
    }

    private static void Check(
        string name,
        bool ok,
        string detail,
        ref int checks,
        ref int failures)
    {
        checks++;
        if (ok)
        {
            Console.WriteLine($"  ok   {name}  {detail}");
            return;
        }

        failures++;
        Console.WriteLine($"  FAIL {name}  {detail}");
    }

    private sealed class TimingResults
    {
        private bool _allPositive = true;

        public bool AllPositive => _allPositive;

        public void Add(string name, int count, double microseconds)
        {
            var per = microseconds / count;
            if (!(per > 0) || !double.IsFinite(per))
                _allPositive = false;

            Console.WriteLine($"{name}  total={microseconds,10:0.0}us  per={per,8:0.000}us");
        }
    }
}
