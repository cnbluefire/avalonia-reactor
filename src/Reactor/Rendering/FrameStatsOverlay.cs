using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Server;
using Avalonia.Media.Immutable;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaRect = Avalonia.Rect;
using AvaloniaSize = Avalonia.Size;
using AvaloniaVector = Avalonia.Vector;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 帧时间记录器（环形缓冲）：帧时钟在 UI 线程写入，浮层在合成线程读取。
/// 单写单读：写方顺序递增序号，读方以 volatile 快照为准，无锁。
/// 容量 1024 帧，覆盖全宽条形图（3px/条、900px 窗口约 300 条）。
/// 浮层经 REACTOR_FRAME_STATS=1 启用，不走 Reactor 的布局/绘制管道。
/// </summary>
internal sealed class FrameTimeRecorder
{
    private const int Capacity = 1024;

    private readonly long[] _timestampsNanos = new long[Capacity];
    private int _head;
    private long _lastRecordStopwatchNanos;

    /// <summary>已记录帧的总数（浮层用它判断数据是否变化）。</summary>
    internal int Head => Volatile.Read(ref _head);

    public void Record(long frameNanos)
    {
        var index = _head;
        _timestampsNanos[index % Capacity] = frameNanos;
        Volatile.Write(ref _lastRecordStopwatchNanos, StopwatchNanosNow());
        Volatile.Write(ref _head, index + 1);
    }

    private static long StopwatchNanosNow() =>
        (long)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency));

    /// <summary>
    /// 拷贝最近帧间隔（纳秒，旧→新）到 <paramref name="durationsNanos"/>，返回实际帧数。
    /// </summary>
    public int SnapshotDurations(Span<long> durationsNanos)
    {
        var head = Volatile.Read(ref _head);
        var count = Math.Min(Math.Min(head, Capacity), durationsNanos.Length);
        if (count == 0)
            return 0;

        var start = head - count;
        for (var i = 0; i < count; i++)
        {
            var current = _timestampsNanos[(start + i) % Capacity];
            var previous = i == 0 ? current : _timestampsNanos[(start + i - 1) % Capacity];
            durationsNanos[i] = current - previous;
        }

        return count;
    }

    /// <summary>
    /// 最近一秒内的帧数（无帧时为 0）：以最新一帧时间戳加记录后空闲时长为“现在”，
    /// 停止产帧后窗口随空闲平移、满 1 秒归零（不停在最后一次显示数字）。
    /// </summary>
    public int FramesPerSecond() =>
        FramesPerSecond(StopwatchNanosNow() - Volatile.Read(ref _lastRecordStopwatchNanos));

    internal int FramesPerSecond(long idleNanos)
    {
        var head = Volatile.Read(ref _head);
        if (head == 0)
            return 0;

        var latest = _timestampsNanos[(head - 1) % Capacity] + Math.Max(0, idleNanos);
        var count = 0;
        var scan = Math.Min(head, Capacity);
        for (var i = 0; i < scan; i++)
        {
            var t = _timestampsNanos[(head - 1 - i) % Capacity];
            if (latest - t >= 1_000_000_000L)
                break;
            count++;
        }

        return count;
    }
}

/// <summary>
/// 刷新趟记录器（环形缓冲）：宿主在 UI 线程每趟完整刷新后写入（总耗时 + 其中树同步耗时），
/// 浮层在合成线程读取。与 <see cref="FrameTimeRecorder"/> 同构的单写单读无锁结构。
/// 口径：一趟 = 一次 Arrange 全程（摆放+树同步+语义）或一趟独立的绘制刷新（树同步）；
/// 处理节点数为零的空趟不记录（见宿主喂数点）。
/// </summary>
internal sealed class FlushPassRecorder
{
    private const int Capacity = 1024;

    private readonly long[] _timestampsNanos = new long[Capacity];
    private readonly long[] _totalNanos = new long[Capacity];
    private readonly long[] _treeNanos = new long[Capacity];
    private int _head;
    private long _lastRecordStopwatchNanos;

    /// <summary>已记录趟的总数（浮层用它判断数据是否变化）。</summary>
    internal int Head => Volatile.Read(ref _head);

    public void RecordPass(long totalNanos, long treeNanos)
    {
        var index = _head;
        var slot = index % Capacity;
        _timestampsNanos[slot] = StopwatchNanosNow();
        _totalNanos[slot] = totalNanos;
        _treeNanos[slot] = treeNanos;
        Volatile.Write(ref _lastRecordStopwatchNanos, _timestampsNanos[slot]);
        Volatile.Write(ref _head, index + 1);
    }

    private static long StopwatchNanosNow() =>
        (long)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency));

    /// <summary>拷贝最近各趟总耗时与树同步耗时（纳秒，旧→新）到入参，返回实际趟数。</summary>
    public int SnapshotPasses(Span<long> totalsNanos, Span<long> treesNanos)
    {
        var head = Volatile.Read(ref _head);
        var count = Math.Min(Math.Min(head, Capacity), Math.Min(totalsNanos.Length, treesNanos.Length));
        if (count == 0)
            return 0;

        var start = head - count;
        for (var i = 0; i < count; i++)
        {
            var slot = (start + i) % Capacity;
            totalsNanos[i] = _totalNanos[slot];
            treesNanos[i] = _treeNanos[slot];
        }

        return count;
    }

    /// <summary>最近一秒内的趟数（无趟时为 0）：口径与帧率一致，空闲衰减归零。</summary>
    public int PassesPerSecond() =>
        PassesPerSecond(StopwatchNanosNow() - Volatile.Read(ref _lastRecordStopwatchNanos));

    internal int PassesPerSecond(long idleNanos)
    {
        var head = Volatile.Read(ref _head);
        if (head == 0)
            return 0;

        var latest = _timestampsNanos[(head - 1) % Capacity] + Math.Max(0, idleNanos);
        var count = 0;
        var scan = Math.Min(head, Capacity);
        for (var i = 0; i < scan; i++)
        {
            var t = _timestampsNanos[(head - 1 - i) % Capacity];
            if (latest - t >= 1_000_000_000L)
                break;
            count++;
        }

        return count;
    }
}

/// <summary>
/// 帧时间浮层处理器（安卓 GPU Profiler 式）：底部全宽条形热力图（每条 = 一趟刷新耗时，
/// 堆叠：下段树同步、上段摆放+语义；按总高着色：绿 ≤8ms、黄 ≤16.7ms、红更久，带 16.7ms 阈值线）
/// + 左上角像素字体数字：主数字 = 近 1 秒刷新趟数（趟/秒）、小字附带 RAF 帧率（动画节拍诊断）。
/// 在合成（渲染）线程绘制，不占用 UI 线程；数据由宿主写入无锁环形记录器，本处理器只读快照画矩形。
/// </summary>
internal sealed class FrameStatsOverlayHandler : CompositionCustomVisualHandler
{
    /// <summary>单条占位宽（像素，固定：窗口越宽显示的条数越多，与安卓 Profiler 一致）。</summary>
    private const double BarSlotWidth = 3;
    private const double BarWidth = 2;
    private const double StripHeight = 64;
    private const double MaxScaleMs = 50;

    /// <summary>3×5 像素字体（0-9，行序 15 字符/位图：每行 3 位，'1' 为亮点）。字形数据烤进代码，无需抗锯齿。</summary>
    private static readonly string[] DigitGlyphs =
    {
        "111101101101111", // 0
        "010110010010111", // 1
        "111001111100111", // 2
        "111001011001111", // 3
        "101101111001001", // 4
        "111100111001111", // 5
        "111100111101111", // 6
        "111001001010010", // 7
        "111101111101111", // 8
        "111101111001111", // 9
    };

    private const double DigitScale = 4;

    private static readonly object StartMessage = new();

    private static readonly ImmutableSolidColorBrush GreenBrush = new(Color.FromRgb(0x4C, 0xAF, 0x50));
    private static readonly ImmutableSolidColorBrush GreenLightBrush = new(Color.FromRgb(0x81, 0xC7, 0x84));
    private static readonly ImmutableSolidColorBrush YellowBrush = new(Color.FromRgb(0xFF, 0xC1, 0x07));
    private static readonly ImmutableSolidColorBrush YellowLightBrush = new(Color.FromRgb(0xFF, 0xD5, 0x4F));
    private static readonly ImmutableSolidColorBrush RedBrush = new(Color.FromRgb(0xE5, 0x39, 0x35));
    private static readonly ImmutableSolidColorBrush RedLightBrush = new(Color.FromRgb(0xE5, 0x73, 0x73));
    private static readonly ImmutableSolidColorBrush ThresholdBrush = new(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
    private static readonly ImmutableSolidColorBrush DigitOutlineBrush = new(Color.FromRgb(0, 0, 0));
    private static readonly ImmutableSolidColorBrush DigitFillBrush = new(Color.FromRgb(255, 255, 255));

    private readonly FrameTimeRecorder _recorder;
    private readonly FlushPassRecorder _passes;
    private readonly long[] _passTotals = new long[1024];
    private readonly long[] _passTrees = new long[1024];

    /// <summary>诊断：OnRender 被回调次数（测试用）。</summary>
    internal int RenderCount;

    /// <summary>诊断：最近一次 OnRender 异常信息（无异常为空，测试用）。</summary>
    internal string? LastRenderError;

    /// <summary>诊断：OnMessage/OnAnimationFrameUpdate 回调次数（测试用）。</summary>
    internal int MessageCount;
    internal int AnimationFrameCount;

    /// <summary>诊断：服务端看到的浮层尺寸与修剪次数（测试用）。</summary>
    internal int BoundsCount;
    internal string LastBounds = "";

    public FrameStatsOverlayHandler(FrameTimeRecorder recorder, FlushPassRecorder passes)
    {
        _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        _passes = passes ?? throw new ArgumentNullException(nameof(passes));
    }

    public static object Start => StartMessage;

    public override void OnMessage(object message)
    {
        MessageCount++;
        if (ReferenceEquals(message, StartMessage))
            RegisterForNextAnimationFrameUpdate();
    }

    public override void OnAnimationFrameUpdate()
    {
        AnimationFrameCount++;
        RegisterForNextAnimationFrameUpdate();

        // 节流：每帧自注册会让合成器不限速循环产帧；数据照常记录，绘制降到 ~10Hz 足够诊断。
        var now = CompositionNow;
        if (now - _lastInvalidate < TimeSpan.FromMilliseconds(100))
            return;

        // 只标脏实际变化的区域（底部条带 + 左上角数字框），避免整窗重绘；
        // 数据与显示值都没变时不标脏（静止画面零成本）。两个数字都要看：趟数变了或任一速率衰减了都要重画。
        var head = _passes.Head;
        var passRate = _passes.PassesPerSecond();
        var fps = _recorder.FramesPerSecond();
        if (head == _lastRenderedHead && passRate == _lastRenderedPassRate && fps == _lastRenderedFps)
            return;

        _lastRenderedHead = head;
        _lastRenderedPassRate = passRate;
        _lastRenderedFps = fps;
        _lastInvalidate = now;
        var size = EffectiveSize;
        if (size.X > 0 && size.Y > 0)
        {
            Invalidate(new AvaloniaRect(0, Math.Max(0, size.Y - StripHeight), size.X, Math.Min(StripHeight, size.Y)));
            Invalidate(new AvaloniaRect(0, 0, 140, 52));
        }
    }

    private long _lastRenderedHead = -1;
    private int _lastRenderedPassRate = -1;
    private int _lastRenderedFps = -1;
    private TimeSpan _lastInvalidate;

    public override AvaloniaRect GetRenderBounds()
    {
        BoundsCount++;
        LastBounds = EffectiveSize.ToString();
        return new AvaloniaRect(0, 0, EffectiveSize.X, EffectiveSize.Y);
    }

    public override void OnRender(ImmediateDrawingContext drawingContext)
    {
        RenderCount++;
        try
        {
            RenderOverlay(drawingContext);
        }
        catch (Exception ex)
        {
            LastRenderError = ex.ToString();
            throw;
        }
    }

    private void RenderOverlay(ImmediateDrawingContext drawingContext)
    {
        using var context = ImmediateDrawingContextAdapter.Create(drawingContext);
        var size = EffectiveSize;
        if (size.X <= 0 || size.Y <= 0)
            return;

        // 底部条带（无底色，条形直接浮在内容上）。
        var stripHeight = Math.Min(StripHeight, size.Y);

        // 刷新趟条形图：单条宽固定（3px 槽），窗口越宽条数越多，最新趟贴右缘（旧→新自左向右）。
        // 每条堆叠两段：下段 = 树同步耗时（深色）、上段 = 摆放+语义耗时（浅色）；着色按总高：
        // 绿 ≤8ms、黄 ≤16.7ms（一帧@60Hz）、红其余；白线即 16.7ms 帧预算线。
        var count = _passes.SnapshotPasses(_passTotals, _passTrees);
        if (count > 0)
        {
            var visible = Math.Min(count, (int)(size.X / BarSlotWidth));
            var startIndex = count - visible;
            var baseline = size.Y - 6;
            var barAreaHeight = stripHeight - 12;
            const double frameBudgetMs = 16.7;
            for (var i = 0; i < visible; i++)
            {
                var totalMs = _passTotals[startIndex + i] / 1_000_000.0;
                var treeMs = _passTrees[startIndex + i] / 1_000_000.0;
                var totalH = Math.Min(barAreaHeight, totalMs / MaxScaleMs * barAreaHeight);
                if (totalH < 1)
                    totalH = 1;
                var treeH = Math.Min(totalH, treeMs / MaxScaleMs * barAreaHeight);
                var (brush, lightBrush) = totalMs <= 8 ? (GreenBrush, GreenLightBrush)
                    : totalMs <= frameBudgetMs ? (YellowBrush, YellowLightBrush)
                    : (RedBrush, RedLightBrush);
                var x = size.X - (visible - i) * BarSlotWidth;
                // 下段（树同步）深色、上段（摆放+语义）浅色。
                context.DrawRectangle(brush, null, new AvaloniaRect(x, baseline - treeH, BarWidth, treeH));
                if (totalH > treeH)
                    context.DrawRectangle(lightBrush, null, new AvaloniaRect(x, baseline - totalH, BarWidth, totalH - treeH));
            }

            var thresholdY = baseline - frameBudgetMs / MaxScaleMs * barAreaHeight;
            context.DrawRectangle(ThresholdBrush, null, new AvaloniaRect(0, thresholdY, size.X, 1));
        }

        // 左上主数字 = 近 1 秒刷新趟数（趟/秒，覆盖直写与动画两条通路）；小字附带 RAF 帧率（动画节拍）。
        DrawPixelDigits(context, _passes.PassesPerSecond().ToString(CultureInfo.InvariantCulture), 10, 10, DigitScale);
        DrawPixelDigits(context, _recorder.FramesPerSecond().ToString(CultureInfo.InvariantCulture), 10, 36, 2);
    }

    /// <summary>像素字体数字（白字黑边）：先以黑块外扩一格画描边，再以白块画字芯。</summary>
    private static void DrawPixelDigits(DrawingContext context, string text, double x, double y, double s = DigitScale)
    {
        // 描边层：每个亮点外扩一格的黑块。
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] < '0' || text[i] > '9')
                continue;
            var glyph = DigitGlyphs[text[i] - '0'];
            var digitX = x + i * (3 * s + s);
            for (var p = 0; p < glyph.Length; p++)
            {
                if (glyph[p] != '1')
                    continue;
                var col = p % 3;
                var row = p / 3;
                context.DrawRectangle(
                    DigitOutlineBrush,
                    null,
                    new AvaloniaRect(digitX + col * s - s, y + row * s - s, 3 * s, 3 * s));
            }
        }

        // 字芯层：亮点本体白色。
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] < '0' || text[i] > '9')
                continue;
            var glyph = DigitGlyphs[text[i] - '0'];
            var digitX = x + i * (3 * s + s);
            for (var p = 0; p < glyph.Length; p++)
            {
                if (glyph[p] != '1')
                    continue;
                var col = p % 3;
                var row = p / 3;
                context.DrawRectangle(
                    DigitFillBrush,
                    null,
                    new AvaloniaRect(digitX + col * s, y + row * s, s, s));
            }
        }
    }
}
