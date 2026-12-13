using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Reactor.Core;

/// <summary>诊断级别（低到高）：Verbose 逐节点明细，Warn/Error 为异常信号。</summary>
internal enum DiagLevel
{
    Verbose,
    Info,
    Warn,
    Error,
}

/// <summary>
/// 分功能诊断日志器（运行时开关，发布版保留）：关闭时调用点只剩一次 <see cref="Enabled"/>
/// 判断与参数求值，模板渲染（命名占位解析+格式化）只在启用时发生。
/// 模板语法：<c>{Name}</c> / <c>{Name:Format}</c>，<c>{{</c>/<c>}}</c> 为字面括号；
/// 同一模板首次解析后缓存。手写解析、无反射，Trim/AOT 安全。
/// </summary>
internal sealed class DiagLogger
{
    internal DiagLogger(string name) => Name = name;

    public string Name { get; }

    /// <summary>本 area 是否开启（开时由 <see cref="Diag.Enable"/> 按环境配置置位）。</summary>
    public bool Enabled { get; internal set; }

    /// <summary>本 area 的最低输出级别。</summary>
    public DiagLevel MinLevel { get; internal set; } = DiagLevel.Info;

    public bool IsEnabled(DiagLevel level) => Enabled && level >= MinLevel;

    public void Log(DiagLevel level, string template, params object?[] args)
    {
        if (IsEnabled(level))
            Diag.Write(this, level, template, args);
    }

    public void LogVerbose(string template, params object?[] args) => Log(DiagLevel.Verbose, template, args);

    public void LogInfo(string template, params object?[] args) => Log(DiagLevel.Info, template, args);

    public void LogWarn(string template, params object?[] args) => Log(DiagLevel.Warn, template, args);

    public void LogError(string template, params object?[] args) => Log(DiagLevel.Error, template, args);

    /// <summary>节流日志：同一 key 在 minIntervalMs 内最多一条（节流表在系统内）。</summary>
    public void LogThrottled(DiagLevel level, string key, int minIntervalMs, string template, params object?[] args)
    {
        if (IsEnabled(level) && Diag.TryPassThrottle(Name + "/" + key, minIntervalMs))
            Diag.Write(this, level, template, args);
    }
}

/// <summary>
/// 诊断系统门面：按功能分 <see cref="DiagLogger"/>，单文件汇聚落盘。
/// 启用方式：环境变量 <c>REACTOR_DIAG</c>（<c>1</c>/<c>all</c>/逗号分隔 area 名单如 <c>layout,popup</c>）
/// + <c>REACTOR_DIAG_LEVEL</c>（verbose/info/warn/error，缺省 info）；
/// 兼容旧 <c>REACTOR_SCROLL_DIAG=1</c>（全 area Verbose）。也可由宿主代码直接 <see cref="Enable"/>。
/// </summary>
internal static class Diag
{
    public static DiagLogger Layout { get; } = new("layout");
    public static DiagLogger Invalidation { get; } = new("invalidate");
    public static DiagLogger Virtualization { get; } = new("virtualization");
    public static DiagLogger Popup { get; } = new("popup");
    public static DiagLogger Input { get; } = new("input");
    public static DiagLogger Recompose { get; } = new("recompose");
    public static DiagLogger Visual { get; } = new("visual");
    public static DiagLogger Frame { get; } = new("frame");
    public static DiagLogger Scroll { get; } = new("scroll");
    internal static DiagLogger Legacy { get; } = new("legacy");

    static readonly DiagLogger[] AllLoggers =
    {
        Layout, Invalidation, Virtualization, Popup, Input, Recompose, Visual, Frame, Scroll, Legacy,
    };

    static readonly object Gate = new();
    static StreamWriter? _writer;

    /// <summary>任一 area 已开启且出口可用（旧 <c>ScrollDiagnostics.Enabled</c> 兼容口径转此）。</summary>
    public static bool Enabled
    {
        get
        {
            lock (Gate)
            {
                if (_writer is null)
                    return false;

                foreach (var logger in AllLoggers)
                {
                    if (logger.Enabled)
                        return true;
                }

                return false;
            }
        }
    }

    /// <summary>开启并打开日志文件（截断重写）；areas=null 为全开。重复调用先关旧流。</summary>
    public static void Enable(string path, IEnumerable<string>? areas = null, DiagLevel level = DiagLevel.Info)
    {
        lock (Gate)
        {
            _writer?.Dispose();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            _writer = new StreamWriter(path, append: false) { AutoFlush = true };

            HashSet<string>? wanted = null;
            if (areas is not null)
            {
                wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var area in areas)
                    wanted.Add(area);
            }

            foreach (var logger in AllLoggers)
            {
                logger.Enabled = wanted is null || wanted.Contains(logger.Name);
                logger.MinLevel = level;
            }
        }
    }

    /// <summary>关闭出口并复位全部 area（测试隔离用）。</summary>
    internal static void Disable()
    {
        lock (Gate)
        {
            _writer?.Dispose();
            _writer = null;
            foreach (var logger in AllLoggers)
                logger.Enabled = false;
        }
    }

    /// <summary>按环境变量启用：REACTOR_DIAG 优先，未设时兼容 REACTOR_SCROLL_DIAG=1。未启用返回 false。</summary>
    internal static bool EnableFromEnvironment(string path)
    {
        var spec = Environment.GetEnvironmentVariable("REACTOR_DIAG");
        if (string.IsNullOrWhiteSpace(spec))
        {
            if (Environment.GetEnvironmentVariable("REACTOR_SCROLL_DIAG") == "1")
            {
                Enable(path, null, DiagLevel.Verbose);
                return true;
            }

            return false;
        }

        spec = spec.Trim();
        if (spec is "0" or "off")
            return false;

        var level = DiagLevel.Info;
        var levelText = Environment.GetEnvironmentVariable("REACTOR_DIAG_LEVEL");
        if (!string.IsNullOrWhiteSpace(levelText))
        {
            level = levelText.Trim().ToLowerInvariant() switch
            {
                "verbose" => DiagLevel.Verbose,
                "warn" => DiagLevel.Warn,
                "error" => DiagLevel.Error,
                _ => DiagLevel.Info,
            };
        }

        if (spec is "1" or "all")
        {
            Enable(path, null, level);
            return true;
        }

        Enable(path, spec.Split(','), level);
        return true;
    }

    // —— 模板渲染（系统内拼接；解析结果按模板字符串缓存）——

    readonly struct Segment
    {
        public Segment(string literal)
        {
            Literal = literal;
            ArgIndex = -1;
            Format = null;
        }

        public Segment(int argIndex, string? format)
        {
            Literal = null;
            ArgIndex = argIndex;
            Format = format;
        }

        public string? Literal { get; }
        public int ArgIndex { get; }
        public string? Format { get; }
    }

    static readonly Dictionary<string, Segment[]> TemplateCache = new();

    static Segment[] ParseTemplate(string template)
    {
        lock (TemplateCache)
        {
            if (TemplateCache.TryGetValue(template, out var cached))
                return cached;
        }

        var segments = new List<Segment>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        var literal = new StringBuilder();

        void FlushLiteral()
        {
            if (literal.Length > 0)
            {
                segments.Add(new Segment(literal.ToString()));
                literal.Clear();
            }
        }

        for (var i = 0; i < template.Length; i++)
        {
            var c = template[i];
            if (c == '{' && i + 1 < template.Length && template[i + 1] == '{')
            {
                literal.Append('{');
                i++;
                continue;
            }

            if (c == '}' && i + 1 < template.Length && template[i + 1] == '}')
            {
                literal.Append('}');
                i++;
                continue;
            }

            if (c == '{')
            {
                var close = template.IndexOf('}', i + 1);
                if (close < 0)
                {
                    literal.Append(c);
                    continue;
                }

                var inner = template.Substring(i + 1, close - i - 1);
                var colon = inner.IndexOf(':');
                var name = colon >= 0 ? inner.Substring(0, colon) : inner;
                var format = colon >= 0 ? inner.Substring(colon + 1) : null;
                if (name.Length == 0 || !char.IsLetter(name[0]) && name[0] != '_')
                {
                    literal.Append(template, i, close - i + 1);
                    i = close;
                    continue;
                }

                FlushLiteral();
                if (!names.TryGetValue(name, out var index))
                {
                    index = names.Count;
                    names[name] = index;
                }

                segments.Add(new Segment(index, format));
                i = close;
                continue;
            }

            literal.Append(c);
        }

        FlushLiteral();
        var result = segments.ToArray();
        lock (TemplateCache)
            TemplateCache[template] = result;
        return result;
    }

    static string Render(string template, object?[] args)
    {
        var segments = ParseTemplate(template);
        var sb = new StringBuilder(template.Length + 32);
        foreach (var segment in segments)
        {
            if (segment.Literal is not null)
            {
                sb.Append(segment.Literal);
                continue;
            }

            var value = segment.ArgIndex < args.Length ? args[segment.ArgIndex] : null;
            if (value is null)
                continue;
            sb.Append(value is IFormattable formattable
                ? formattable.ToString(segment.Format, CultureInfo.InvariantCulture)
                : value.ToString());
        }

        return sb.ToString();
    }

    internal static void Write(DiagLogger logger, DiagLevel level, string template, object?[] args)
    {
        var levelTag = level switch
        {
            DiagLevel.Verbose => "VRB",
            DiagLevel.Warn => "WRN",
            DiagLevel.Error => "ERR",
            _ => "INF",
        };
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{logger.Name}] [{levelTag}] {Render(template, args)}";
        lock (Gate)
        {
            _writer?.WriteLine(line);
        }
    }

    // —— 节流 ——

    static readonly Dictionary<string, long> LastThrottled = new();

    internal static bool TryPassThrottle(string key, int minIntervalMs)
    {
        var now = Environment.TickCount64;
        lock (LastThrottled)
        {
            if (LastThrottled.TryGetValue(key, out var last) && now - last < minIntervalMs)
                return false;
            LastThrottled[key] = now;
            return true;
        }
    }

    // —— 失效计数（rates 汇总；未启用 invalidate area 时零成本）——

    static readonly Dictionary<(string Type, int Phase), int> InvalidationCounts = new();

    internal static void NoteInvalidation(string typeName, int phase)
    {
        if (!Invalidation.Enabled)
            return;

        lock (InvalidationCounts)
        {
            var key = (typeName, phase);
            InvalidationCounts[key] = InvalidationCounts.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>取走并清空失效计数，返回按类型：阶段=次的摘要。</summary>
    internal static string DrainInvalidationSummary()
    {
        var parts = new List<string>();
        lock (InvalidationCounts)
        {
            foreach (var (key, count) in InvalidationCounts)
                parts.Add($"{key.Type}:{key.Phase}={count}");
            InvalidationCounts.Clear();
        }

        parts.Sort();
        return string.Join(" ", parts);
    }
}
