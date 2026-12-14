using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 调试服务（单例，默认关闭）：应用进程主动连接 MCP 服务分配的命名管道，
/// 对端以单行 JSON 请求三棵树快照（Element / Node / CompositionVisual），
/// 大快照由应用写入请求给出的路径文件、管道只回小应答。
/// 启用方式二选一：编程式 <see cref="Connect"/>（应用显式调用，不受门控），
/// 或环境变量 <c>REACTOR_DEBUG_AUTOCONNECT=1</c> 时启动参数 `--reactor-debug-pipe=&lt;名&gt;`
/// 被自动消费（首个 CompositionRoot 注册时尝试，默认禁用）。
/// </summary>
public static class ReactorDebug
{
    private sealed class DebugRootEntry
    {
        public required Guid Id { get; init; }
        public required CompositionRoot Root { get; init; }
        public ComponentEngine? Engine;
    }

    private static readonly ConcurrentDictionary<CompositionRoot, DebugRootEntry> Roots = new();
    private static int _started;
    private static CancellationTokenSource? _cts;

    /// <summary>调试管道当前是否已连接。</summary>
    public static bool IsConnected { get; private set; }

    /// <summary>编程式连接调试管道（应用主动调用；对端须先由 MCP 服务创建并等待）。重复调用无操作。</summary>
    public static void Connect(string pipeName)
    {
        if (string.IsNullOrWhiteSpace(pipeName))
            return;
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunClientAsync(pipeName, _cts.Token));
    }

    internal static void TryAutoConnect()
    {
        if (Volatile.Read(ref _started) != 0)
            return;
        if (!string.Equals(Environment.GetEnvironmentVariable("REACTOR_DEBUG_AUTOCONNECT"), "1", StringComparison.OrdinalIgnoreCase))
            return;

        string? pipe = null;
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--reactor-debug-pipe=", StringComparison.Ordinal))
            {
                pipe = args[i]["--reactor-debug-pipe=".Length..];
                break;
            }

            if (args[i] == "--reactor-debug-pipe" && i + 1 < args.Length)
            {
                pipe = args[i + 1];
                break;
            }
        }

        if (!string.IsNullOrEmpty(pipe))
            Connect(pipe);
    }

    internal static void RegisterRoot(CompositionRoot root)
    {
        Roots.GetOrAdd(root, static r => new DebugRootEntry { Id = Guid.NewGuid(), Root = r });
        TryAutoConnect();
    }

    internal static void AssociateEngine(CompositionRoot root, ComponentEngine engine)
    {
        var entry = Roots.GetOrAdd(root, static r => new DebugRootEntry { Id = Guid.NewGuid(), Root = r });
        entry.Engine = engine;
    }

    internal static void UnregisterRoot(CompositionRoot root) =>
        Roots.TryRemove(root, out _);

    /// <summary>测试/取证用：对当前已注册根构造指定种类的快照 JSON（四层信封：进程→窗口→Avalonia 路径→树）。</summary>
    internal static string BuildSnapshotJson(string treeKind)
    {
        var entries = Roots.Values
            .Where(e => e.Root.Root is not null)
            .OrderBy(e => e.Id.ToString(), StringComparer.Ordinal)
            .ToList();

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("generatedAt", DateTimeOffset.Now.ToString("o"));
            writer.WritePropertyName("process");
            writer.WriteStartObject();
            writer.WriteString("name", Path.GetFileNameWithoutExtension(Environment.ProcessPath));
            writer.WriteNumber("pid", Environment.ProcessId);
            writer.WriteEndObject();

            writer.WritePropertyName("roots");
            writer.WriteStartArray();
            foreach (var entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("id", entry.Id.ToString("N")[..8]);
                writer.WriteString("kind", entry.Root.IsPopupContentRoot ? "popup" : "window");
                var topLevel = TopLevel.GetTopLevel(entry.Root);
                writer.WriteString("windowTitle", (topLevel as Window)?.Title ?? "");
                writer.WriteString("avaloniaPath", BuildAvaloniaPath(entry.Root));

                // 托管控件与顶层尺寸：渲染溢出被裁时先看这两层（popup 顶层同样在册）。
                writer.WritePropertyName("hostControl");
                writer.WriteStartObject();
                writer.WriteString("type", entry.Root.GetType().Name);
                writer.WritePropertyName("bounds");
                writer.WriteStartArray();
                writer.WriteNumberValue(entry.Root.Bounds.X);
                writer.WriteNumberValue(entry.Root.Bounds.Y);
                writer.WriteNumberValue(entry.Root.Bounds.Width);
                writer.WriteNumberValue(entry.Root.Bounds.Height);
                writer.WriteEndArray();
                writer.WriteEndObject();

                writer.WritePropertyName("topLevel");
                writer.WriteStartObject();
                writer.WriteString("type", topLevel?.GetType().Name ?? "");
                if (topLevel is not null)
                {
                    writer.WritePropertyName("clientSize");
                    writer.WriteStartArray();
                    writer.WriteNumberValue(topLevel.ClientSize.Width);
                    writer.WriteNumberValue(topLevel.ClientSize.Height);
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();

                var budget = MaxNodesPerTree;
                switch (treeKind)
                {
                    case "element":
                        writer.WritePropertyName("elementTree");
                        WriteElementTree(writer, entry.Engine, ref budget);
                        break;
                    case "node":
                        writer.WritePropertyName("nodeTree");
                        WriteNodeTree(writer, entry, ref budget);
                        break;
                    case "visual":
                        writer.WritePropertyName("visualTree");
                        WriteVisualTree(writer, entry, ref budget);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(treeKind), treeKind, "unknown tree kind");
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string BuildAvaloniaPath(CompositionRoot root)
    {
        var segments = new List<string>();
        for (Visual? current = root; current is not null; current = current.GetVisualParent())
        {
            var segment = current.GetType().Name;
            if (current is Control { Name: { Length: > 0 } name })
                segment += "#" + name;
            segments.Add(segment);
        }

        segments.Reverse();
        return string.Join("/", segments);
    }

    private static async Task RunClientAsync(string pipeName, CancellationToken ct)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(ct).ConfigureAwait(false);
            IsConnected = true;

            var hello = new JsonObject
            {
                ["type"] = "hello",
                ["protocol"] = 1,
                ["pid"] = Environment.ProcessId,
                ["process"] = Path.GetFileNameWithoutExtension(Environment.ProcessPath),
                ["roots"] = Roots.Count,
            };
            await WriteLineAsync(client, hello.ToJsonString(), ct).ConfigureAwait(false);

            // 裸字节行帧：不用 StreamReader/Writer 包装管道（其异步缓冲/BOM 探测与管道易互锁，见 dotnet#73097）。
            var pending = new MemoryStream();
            var chunk = new byte[4096];
            while (true)
            {
                var read = await client.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0)
                    break;

                pending.Write(chunk, 0, read);
                var bytes = pending.ToArray();
                var start = 0;
                for (var i = 0; i < bytes.Length; i++)
                {
                    if (bytes[i] != (byte)'\n')
                        continue;

                    var line = Encoding.UTF8.GetString(bytes, start, i - start).TrimEnd('\r');
                    start = i + 1;
                    var response = await HandleRequestAsync(line).ConfigureAwait(false);
                    await WriteLineAsync(client, response, ct).ConfigureAwait(false);
                }

                if (start > 0)
                {
                    pending.SetLength(0);
                    pending.Write(bytes, start, bytes.Length - start);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // 调试通道失败不影响应用运行。
        }
        finally
        {
            IsConnected = false;
            Interlocked.Exchange(ref _started, 0);
        }
    }

    private static async Task WriteLineAsync(PipeStream stream, string line, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<string> HandleRequestAsync(string line)
    {
        JsonObject request;
        try
        {
            request = JsonNode.Parse(line) as JsonObject
                ?? throw new InvalidOperationException("request is not a JSON object");
        }
        catch (Exception ex)
        {
            return ErrorJson(null, ex.Message);
        }

        var id = request["id"]?.DeepClone();
        var method = request["method"]?.GetValue<string>();
        try
        {
            switch (method)
            {
                case "ping":
                    return new JsonObject
                    {
                        ["id"] = id,
                        ["ok"] = true,
                        ["pong"] = true,
                        ["roots"] = Roots.Count,
                    }.ToJsonString();

                case "dumpElementTree":
                case "dumpNodeTree":
                case "dumpVisualTree":
                {
                    var resultPath = request["params"]?["resultPath"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(resultPath))
                        return ErrorJson(id, "resultPath required");

                    var treeKind = method switch
                    {
                        "dumpElementTree" => "element",
                        "dumpNodeTree" => "node",
                        _ => "visual",
                    };
                    var json = await Dispatcher.UIThread
                        .InvokeAsync(() => BuildSnapshotJson(treeKind));
                    WriteAtomic(resultPath, json);
                    return new JsonObject
                    {
                        ["id"] = id,
                        ["ok"] = true,
                        ["path"] = resultPath,
                        ["bytes"] = Encoding.UTF8.GetByteCount(json),
                        ["roots"] = Roots.Values.Count(e => e.Root.Root is not null),
                    }.ToJsonString();
                }

                case "bringIntoView":
                {
                    var p = request["params"] as JsonObject;
                    var nodeId = p?["id"]?.GetValue<string>();
                    var automationId = p?["automationId"]?.GetValue<string>();
                    var text = p?["text"]?.GetValue<string>();
                    var typeName = p?["type"]?.GetValue<string>();
                    var rootId = p?["rootId"]?.GetValue<string>();
                    var alignment = ParseAlignment(p?["alignment"]?.GetValue<string>());
                    var horizontalAlignment = ParseAlignment(p?["horizontalAlignment"]?.GetValue<string>(), alignment);
                    if (string.IsNullOrWhiteSpace(nodeId) && string.IsNullOrWhiteSpace(automationId) &&
                        string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(typeName))
                        return ErrorJson(id, "bringIntoView requires one of: id, automationId, text, type");

                    var ack = await Dispatcher.UIThread.InvokeAsync(
                        () => BringIntoView(nodeId, automationId, text, typeName, rootId, alignment, horizontalAlignment));
                    ack["id"] = id;
                    return ack.ToJsonString();
                }

                default:
                    return ErrorJson(id, $"unknown method: {method}");
            }
        }
        catch (Exception ex)
        {
            return ErrorJson(id, ex.Message);
        }
    }

    private static ScrollAlignment ParseAlignment(string? value, ScrollAlignment fallback = ScrollAlignment.Minimal) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "start" => ScrollAlignment.Start,
            "center" => ScrollAlignment.Center,
            "end" => ScrollAlignment.End,
            "minimal" => ScrollAlignment.Minimal,
            _ => fallback,
        };

    /// <summary>
    /// bringIntoView：在全部已注册根中定位节点（dump id（n.路径）/ UIA AutomationId（稳定值，
    /// TestTag 或语义 id，见 SemanticsFormatting.AutomationId）/ 文本精确→包含 / 类型名，前者优先），
    /// 沿祖先 ScrollNode 链最小滚动带入视口（复用核心 ScrollBehavior.BringIntoViewNode）。
    /// 应答带解析到的 dump id、automationId 与滚动前根空间边界，方便对端截图核对。
    /// </summary>
    private static JsonObject BringIntoView(
        string? nodeId, string? automationId, string? text, string? typeName, string? rootId,
        ScrollAlignment vertical, ScrollAlignment horizontal)
    {
        var entries = Roots.Values
            .Where(e => e.Root.Root is not null)
            .OrderBy(e => e.Id.ToString(), StringComparer.Ordinal)
            .ToList();
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            entries = entries
                .Where(e => e.Id.ToString("N").StartsWith(rootId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        Node? target = null;
        string targetPath = "";
        DebugRootEntry? targetEntry = null;

        foreach (var entry in entries)
        {
            var root = entry.Root.Root!;
            if (!string.IsNullOrWhiteSpace(nodeId))
            {
                target = ResolveByDumpId(root, nodeId);
                if (target is not null)
                {
                    targetPath = nodeId.Trim() == "n" ? "" : nodeId.Trim()[2..];
                    targetEntry = entry;
                    break;
                }
            }
            else if (!string.IsNullOrWhiteSpace(automationId))
            {
                var map = BuildAutomationIdMap(entry);
                Node? host = null;
                foreach (var (candidate, value) in map)
                {
                    if (string.Equals(value, automationId, StringComparison.Ordinal))
                    {
                        host = candidate;
                        break;
                    }
                }

                if (host is not null)
                {
                    var found = FindFirst(root, n => ReferenceEquals(n, host));
                    if (found is { } hit)
                    {
                        (target, targetPath) = hit;
                        targetEntry = entry;
                        break;
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(text))
            {
                var found = FindFirst(root, n => n is TextNode t && t.Text == text)
                    ?? FindFirst(root, n => n is TextNode t && t.Text.Contains(text, StringComparison.Ordinal));
                if (found is { } hit)
                {
                    (target, targetPath) = hit;
                    targetEntry = entry;
                    break;
                }
            }
            else if (!string.IsNullOrWhiteSpace(typeName))
            {
                var found = FindFirst(root, n => n.GetType().Name == typeName);
                if (found is { } hit)
                {
                    (target, targetPath) = hit;
                    targetEntry = entry;
                    break;
                }
            }
        }

        if (target is null || targetEntry is null)
        {
            return new JsonObject
            {
                ["ok"] = false,
                ["error"] = $"node not found (id={nodeId ?? "-"}, automationId={automationId ?? "-"}, text={text ?? "-"}, type={typeName ?? "-"})",
            };
        }

        // Node.Position 即根空间坐标（与 dump bounds 同源），不可逐级累加。
        var bx = target.Position.X;
        var by = target.Position.Y;

        var scrolled = ScrollBehavior.BringIntoViewNode(target, null, vertical, horizontal);

        var ack = new JsonObject
        {
            ["ok"] = true,
            ["nodeId"] = targetPath.Length == 0 ? "n" : "n." + targetPath,
            ["type"] = target.GetType().Name,
            ["rootId"] = targetEntry.Id.ToString("N")[..8],
            ["rootKind"] = targetEntry.Root.IsPopupContentRoot ? "popup" : "window",
            ["placed"] = target.IsPlaced,
            ["boundsBefore"] = new JsonArray(bx, by, target.Size.Width, target.Size.Height),
            ["scrolled"] = scrolled,
            ["alignment"] = vertical.ToString(),
        };
        if (target is TextNode textNode)
            ack["text"] = textNode.Text;
        if (BuildAutomationIdMap(targetEntry).TryGetValue(target, out var targetAutomationId))
            ack["automationId"] = targetAutomationId;
        return ack;
    }

    /// <summary>按 dump id（n 或 n.i.j…，子索引路径）解析节点。</summary>
    private static Node? ResolveByDumpId(Node root, string dumpId)
    {
        var id = dumpId.Trim();
        if (id.Length == 0 || id == "n")
            return root;
        if (!id.StartsWith("n.", StringComparison.Ordinal))
            return null;

        Node current = root;
        foreach (var segment in id[2..].Split('.'))
        {
            if (!int.TryParse(segment, out var index) || index < 0 || index >= current.Children.Count)
                return null;
            current = current.Children[index];
        }

        return current;
    }

    /// <summary>文档序深度优先找首个命中节点，同时回传其 dump 路径（子索引点分）。</summary>
    private static (Node Node, string Path)? FindFirst(Node root, Func<Node, bool> predicate)
    {
        var stack = new Stack<(Node Node, string Path)>();
        stack.Push((root, ""));
        while (stack.Count > 0)
        {
            var (node, path) = stack.Pop();
            if (predicate(node))
                return (node, path);

            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                var childPath = path.Length == 0 ? i.ToString() : path + "." + i;
                stack.Push((node.Children[i], childPath));
            }
        }

        return null;
    }

    /// <summary>
    /// 宿主 Node → UIA AutomationId 的反查表（语义树深度优先遍历）：与 peer 暴露的 AutomationId
    /// 同源同值（TestTag ?? 语义数字 id），供 dump 的 automationId 字段与 bringIntoView 按 id 定位——
    /// AutomationId 按规范须跨实例稳定，绝不用路径 id 冒充（见 SemanticsFormatting.AutomationId）。
    /// </summary>
    private static Dictionary<Node, string> BuildAutomationIdMap(DebugRootEntry entry)
    {
        var map = new Dictionary<Node, string>(ReferenceEqualityComparer.Instance);
        var root = entry.Root.SemanticsBridge.Root;
        if (root is null)
            return map;

        foreach (var semanticsNode in root.DepthFirst())
        {
            if (semanticsNode.LayoutNode is { } host &&
                SemanticsFormatting.AutomationId(semanticsNode) is { } automationId)
            {
                map.TryAdd(host, automationId);
            }
        }

        return map;
    }

    private static string ErrorJson(JsonNode? id, string message) =>
        new JsonObject
        {
            ["id"] = id,
            ["ok"] = false,
            ["error"] = message,
        }.ToJsonString();

    private static void WriteAtomic(string path, string content)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
    // —— 三棵树构建器 ——

    private const int MaxNodesPerTree = 20000;

    /// <summary>
    /// Element 树：保留的根元素实例图（mount 时实例；组合子树靠帧 LastElement，不在此列，source 字段注明）。
    /// 尽可能序列化：公开属性递归展开；委托/二进制（图片流等）只报标记；深度/条数/字符串封顶防爆。
    /// </summary>
    private static void WriteElementTree(Utf8JsonWriter writer, ComponentEngine? engine, ref int budget)
    {
        writer.WriteStartObject();
        writer.WriteString("source", "retained-root-instance");
        if (engine is null)
        {
            writer.WriteBoolean("available", false);
        }
        else
        {
            writer.WriteBoolean("available", true);
            writer.WritePropertyName("root");
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            WriteElementObject(writer, engine.DebugRootElement, depth: 0, ref budget, seen);
        }

        writer.WriteEndObject();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "调试转储反射读元素属性：AOT/Trim 下读不到即降级略过，不影响运行时功能。")]
    private static void WriteElementObject(
        Utf8JsonWriter writer, Element element, int depth, ref int budget, HashSet<object> seen)
    {
        if (budget-- <= 0 || depth > 48)
        {
            writer.WriteStringValue("<truncated>");
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("type", element.GetType().Name);
        // 引用环护栏（元素图可能有共享子图）：同一实例第二次出现只报引用标记。
        if (!seen.Add(element))
        {
            writer.WriteString("$ref", element.GetType().Name);
            writer.WriteEndObject();
            return;
        }

        foreach (var property in element.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.Name == "EqualityContract")
                continue;

            object? value;
            try
            {
                value = property.GetValue(element);
            }
            catch (Exception ex)
            {
                writer.WriteString(property.Name, $"<error:{ex.GetType().Name}>");
                continue;
            }

            writer.WritePropertyName(property.Name);
            WriteElementValue(writer, value, depth + 1, ref budget, seen);
        }

        writer.WriteEndObject();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "调试转储反射读属性：AOT/Trim 下读不到即降级略过，不影响运行时功能。")]
    private static void WriteElementValue(
        Utf8JsonWriter writer, object? value, int depth, ref int budget, HashSet<object> seen)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                return;
            case string text:
                writer.WriteStringValue(text.Length > 256 ? text[..256] + "…" : text);
                return;
            case bool flag:
                writer.WriteBooleanValue(flag);
                return;
            case Delegate:
                writer.WriteStringValue("<delegate>");
                return;
            case byte[] bytes:
                writer.WriteStartObject();
                writer.WriteString("$binary", "byte[]");
                writer.WriteNumber("length", bytes.Length);
                writer.WriteEndObject();
                return;
            case Stream stream:
                writer.WriteStartObject();
                writer.WriteString("$binary", stream.GetType().Name);
                writer.WriteEndObject();
                return;
        }

        var type = value.GetType();
        if (type.Name.Contains("Bitmap") || type.Name.Contains("Image") && value is not Element)
        {
            writer.WriteStartObject();
            writer.WriteString("$binary", type.FullName);
            writer.WriteEndObject();
            return;
        }

        if (value is Element element)
        {
            WriteElementObject(writer, element, depth, ref budget, seen);
            return;
        }

        if (type.IsEnum)
        {
            writer.WriteStringValue(value.ToString());
            return;
        }

        if (IsNumeric(type))
        {
            WriteNumber(writer, value);
            return;
        }

        if (value is System.Collections.IEnumerable enumerable)
        {
            writer.WriteStartArray();
            var shown = 0;
            foreach (var item in enumerable)
            {
                if (shown++ >= 500)
                {
                    writer.WriteStringValue("<truncated-list>");
                    break;
                }

                WriteElementValue(writer, item, depth + 1, ref budget, seen);
            }

            writer.WriteEndArray();
            return;
        }

        if (depth > 6)
        {
            writer.WriteStringValue($"<{type.Name}>");
            return;
        }

        // 值类型（Thickness/Size/TextStyle 等）与普通对象：展开公开属性。
        if (!type.IsValueType && !seen.Add(value))
        {
            writer.WriteStartObject();
            writer.WriteString("$ref", type.Name);
            writer.WriteEndObject();
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("$type", type.Name);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.Name == "EqualityContract")
                continue;

            object? propValue;
            try
            {
                propValue = property.GetValue(value);
            }
            catch (Exception ex)
            {
                writer.WriteString(property.Name, $"<error:{ex.GetType().Name}>");
                continue;
            }

            writer.WritePropertyName(property.Name);
            WriteElementValue(writer, propValue, depth + 1, ref budget, seen);
        }

        writer.WriteEndObject();
    }

    private static bool IsNumeric(Type type) =>
        Type.GetTypeCode(type) is TypeCode.Byte or TypeCode.SByte or TypeCode.UInt16 or TypeCode.UInt32
            or TypeCode.UInt64 or TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64
            or TypeCode.Single or TypeCode.Double or TypeCode.Decimal;

    private static void WriteNumber(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case byte v: writer.WriteNumberValue(v); break;
            case sbyte v: writer.WriteNumberValue(v); break;
            case short v: writer.WriteNumberValue(v); break;
            case ushort v: writer.WriteNumberValue(v); break;
            case int v: writer.WriteNumberValue(v); break;
            case uint v: writer.WriteNumberValue(v); break;
            case long v: writer.WriteNumberValue(v); break;
            case ulong v: writer.WriteNumberValue(v); break;
            case float v: writer.WriteNumberValue(v); break;
            case double v: writer.WriteNumberValue(v >= double.MinValue && v <= double.MaxValue ? v : 0); break;
            case decimal v: writer.WriteNumberValue(v); break;
            default: writer.WriteStringValue(value.ToString()); break;
        }
    }

    /// <summary>Node 树：含测量/布局信息（边界、测量尺寸、已排列、可见性）、modifier 链、Clip 与阴影槽；
    /// 宿主语义节点的 automationId 一并给出（与 UIA 元素 AutomationId 同值，join 键）。</summary>
    private static void WriteNodeTree(Utf8JsonWriter writer, DebugRootEntry entry, ref int budget)
    {
        if (entry.Root.Root is { } root)
        {
            var tree = entry.Root.Tree;
            var automationIds = BuildAutomationIdMap(entry);
            WriteNode(writer, root, path: "", tree, automationIds, ref budget);
        }
        else
        {
            writer.WriteStartObject();
            writer.WriteBoolean("available", false);
            writer.WriteEndObject();
        }
    }

    private static void WriteNode(
        Utf8JsonWriter writer, Node node, string path, CompositionNodeTree? tree,
        Dictionary<Node, string> automationIds, ref int budget)
    {
        writer.WriteStartObject();
        writer.WriteString("id", path.Length == 0 ? "n" : "n." + path);
        writer.WriteString("type", node.GetType().Name);
        if (automationIds.TryGetValue(node, out var automationId))
            writer.WriteString("automationId", automationId);
        writer.WriteBoolean("placed", node.IsPlaced);
        writer.WriteBoolean("visible", node.IsVisible);
        if (node.IsPlaced)
        {
            writer.WritePropertyName("bounds");
            writer.WriteStartArray();
            writer.WriteNumberValue(node.Position.X);
            writer.WriteNumberValue(node.Position.Y);
            writer.WriteNumberValue(node.Size.Width);
            writer.WriteNumberValue(node.Size.Height);
            writer.WriteEndArray();
        }

        writer.WritePropertyName("measured");
        writer.WriteStartArray();
        writer.WriteNumberValue(node.MeasuredSize.Width);
        writer.WriteNumberValue(node.MeasuredSize.Height);
        writer.WriteEndArray();

        writer.WritePropertyName("modifiers");
        writer.WriteStartArray();
        foreach (var modifier in node.Modifiers)
            writer.WriteStringValue(modifier.GetType().Name);
        writer.WriteEndArray();

        // Clip 几何（根坐标）：空间界由链上位置决定，GetSpaceBounds 已含内缩语义。
        var clips = node.Modifiers.FindAll<Clip>().ToList();
        if (clips.Count > 0)
        {
            writer.WritePropertyName("clips");
            writer.WriteStartArray();
            foreach (var clip in clips)
            {
                var space = clip.GetSpaceBounds(node);
                writer.WriteStartObject();
                writer.WritePropertyName("rect");
                writer.WriteStartArray();
                writer.WriteNumberValue(node.Position.X + space.X);
                writer.WriteNumberValue(node.Position.Y + space.Y);
                writer.WriteNumberValue(space.Width);
                writer.WriteNumberValue(space.Height);
                writer.WriteEndArray();
                writer.WritePropertyName("radius");
                writer.WriteStartArray();
                writer.WriteNumberValue(clip.Radius.TopLeft);
                writer.WriteNumberValue(clip.Radius.TopRight);
                writer.WriteNumberValue(clip.Radius.BottomRight);
                writer.WriteNumberValue(clip.Radius.BottomLeft);
                writer.WriteEndArray();
                writer.WritePropertyName("insets");
                writer.WriteStartArray();
                writer.WriteNumberValue(clip.Insets.Left);
                writer.WriteNumberValue(clip.Insets.Top);
                writer.WriteNumberValue(clip.Insets.Right);
                writer.WriteNumberValue(clip.Insets.Bottom);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        if (tree?.GetNodeVisual(node) is { } nodeVisual)
        {
            var slots = nodeVisual.ShadowDebugSlots();
            if (slots.Count > 0)
            {
                writer.WritePropertyName("shadows");
                writer.WriteStartArray();
                foreach (var (depth, extent, hasRect, hasMask) in slots)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("depth", depth);
                    writer.WritePropertyName("extent");
                    writer.WriteStartArray();
                    writer.WriteNumberValue(extent.Left);
                    writer.WriteNumberValue(extent.Top);
                    writer.WriteNumberValue(extent.Right);
                    writer.WriteNumberValue(extent.Bottom);
                    writer.WriteEndArray();
                    writer.WriteBoolean("rect", hasRect);
                    writer.WriteBoolean("mask", hasMask);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }
        }

        if (node is TextNode textNode)
            writer.WriteString("text", textNode.Text.Length > 256 ? textNode.Text[..256] + "…" : textNode.Text);

        writer.WritePropertyName("children");
        writer.WriteStartArray();
        var index = 0;
        foreach (var child in node.Children)
        {
            if (budget-- <= 0)
            {
                writer.WriteStringValue("<truncated>");
                break;
            }

            WriteNode(writer, child, path.Length == 0 ? index.ToString() : path + "." + index, tree, automationIds, ref budget);
            index++;
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    /// CompositionVisual 树：对齐 Avalonia 调试器可见面（类型/Size/Offset/Opacity/变换/ClipToBounds/Clip 界/Effect 摘要/子序），
    /// 并标注每个视觉归属的 Node 路径与角色。内部不可见项反射兜底（失败写 null）。
    /// </summary>
    private static void WriteVisualTree(Utf8JsonWriter writer, DebugRootEntry entry, ref int budget)
    {
        writer.WriteStartObject();
        var tree = entry.Root.Tree;
        var rootVisual = ElementComposition.GetElementChildVisual(entry.Root);
        if (tree is null || rootVisual is null)
        {
            writer.WriteBoolean("available", false);
            writer.WriteEndObject();
            return;
        }

        var roles = new Dictionary<CompositionVisual, (string NodePath, string Role)>(ReferenceEqualityComparer.Instance);
        var nodePaths = new Dictionary<Node, string>();
        if (entry.Root.Root is { } rootNode)
            AssignNodePaths(rootNode, "", nodePaths);
        foreach (var (node, nodeVisual) in tree.VisualsForDebug)
        {
            if (!nodePaths.TryGetValue(node, out var nodePath))
                continue;
            foreach (var (visual, role) in nodeVisual.DebugVisualRoles())
                roles[visual] = (nodePath, role);
        }

        writer.WritePropertyName("root");
        WriteVisualNode(writer, rootVisual, roles, ref budget);
        writer.WriteEndObject();
    }

    private static void AssignNodePaths(Node node, string path, Dictionary<Node, string> map)
    {
        map[node] = path.Length == 0 ? "n" : "n." + path;
        var index = 0;
        foreach (var child in node.Children)
        {
            AssignNodePaths(child, path.Length == 0 ? index.ToString() : path + "." + index, map);
            index++;
        }
    }

    private static void WriteVisualNode(
        Utf8JsonWriter writer, CompositionVisual visual,
        Dictionary<CompositionVisual, (string NodePath, string Role)> roles, ref int budget)
    {
        writer.WriteStartObject();
        writer.WriteString("type", visual.GetType().Name);
        if (roles.TryGetValue(visual, out var owner))
        {
            writer.WriteString("node", owner.NodePath);
            writer.WriteString("role", owner.Role);
        }

        WriteVector(writer, "size", visual.Size.X, visual.Size.Y);
        writer.WritePropertyName("offset");
        writer.WriteStartArray();
        writer.WriteNumberValue(visual.Offset.X);
        writer.WriteNumberValue(visual.Offset.Y);
        writer.WriteNumberValue(visual.Offset.Z);
        writer.WriteEndArray();
        writer.WriteNumber("opacity", visual.Opacity);
        writer.WritePropertyName("scale");
        writer.WriteStartArray();
        writer.WriteNumberValue(visual.Scale.X);
        writer.WriteNumberValue(visual.Scale.Y);
        writer.WriteEndArray();
        writer.WriteNumber("rotation", visual.RotationAngle);
        writer.WriteBoolean("clipToBounds", visual.ClipToBounds);

        if (CompositionClipMapper.GetClipIdentity(visual) is { } clipGeometry)
        {
            var bounds = TryGetGeometryBounds(clipGeometry);
            if (bounds is not null)
            {
                writer.WritePropertyName("clipBounds");
                writer.WriteStartArray();
                writer.WriteNumberValue(bounds.Value.X);
                writer.WriteNumberValue(bounds.Value.Y);
                writer.WriteNumberValue(bounds.Value.Width);
                writer.WriteNumberValue(bounds.Value.Height);
                writer.WriteEndArray();
            }
        }

        WriteEffectSummary(writer, visual);

        writer.WritePropertyName("children");
        writer.WriteStartArray();
        if (visual is CompositionContainerVisual container)
        {
            foreach (var child in container.Children)
            {
                if (budget-- <= 0)
                {
                    writer.WriteStringValue("<truncated>");
                    break;
                }

                WriteVisualNode(writer, child, roles, ref budget);
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteVector(Utf8JsonWriter writer, string name, double x, double y)
    {
        writer.WritePropertyName(name);
        writer.WriteStartArray();
        writer.WriteNumberValue(x);
        writer.WriteNumberValue(y);
        writer.WriteEndArray();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "调试转储反射兜底读 Bounds：AOT/Trim 下读不到即略过该字段。")]
    private static (double X, double Y, double Width, double Height)? TryGetGeometryBounds(object geometry)
    {
        try
        {
            if (geometry is Geometry avaloniaGeometry)
            {
                var b = avaloniaGeometry.Bounds;
                return (b.X, b.Y, b.Width, b.Height);
            }

            var boundsProperty = geometry.GetType().GetProperty("Bounds");
            if (boundsProperty?.GetValue(geometry) is { } bounds)
            {
                var t = bounds.GetType();
                double Get(string prop) => Convert.ToDouble(t.GetProperty(prop)?.GetValue(bounds));
                return (Get("X"), Get("Y"), Get("Width"), Get("Height"));
            }
        }
        catch (Exception)
        {
            // 反射兜底失败即略过该字段。
        }

        return null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "调试转储反射读 Effect：AOT/Trim 下读不到即略过该字段。")]
    private static void WriteEffectSummary(Utf8JsonWriter writer, CompositionVisual visual)
    {
        // CompositionVisual.Effect 在本版本非公开（服务端经内部通道读取）：反射兜底，读不到即略过。
        object? effect;
        try
        {
            effect = visual.GetType().GetProperty("Effect")?.GetValue(visual);
        }
        catch (Exception)
        {
            return;
        }

        if (effect is null)
            return;

        writer.WritePropertyName("effect");
        writer.WriteStartObject();
        if (effect is IDropShadowEffect drop)
        {
            writer.WriteString("kind", "dropShadow");
            writer.WriteNumber("blurRadius", drop.BlurRadius);
            writer.WriteNumber("offsetX", drop.OffsetX);
            writer.WriteNumber("offsetY", drop.OffsetY);
            writer.WriteNumber("opacity", drop.Opacity);
            writer.WritePropertyName("color");
            writer.WriteStartArray();
            writer.WriteNumberValue(drop.Color.A);
            writer.WriteNumberValue(drop.Color.R);
            writer.WriteNumberValue(drop.Color.G);
            writer.WriteNumberValue(drop.Color.B);
            writer.WriteEndArray();
        }
        else if (effect is IBlurEffect blur)
        {
            writer.WriteString("kind", "blur");
            writer.WriteNumber("radius", blur.Radius);
        }
        else
        {
            writer.WriteString("kind", effect.GetType().Name);
        }

        writer.WriteEndObject();
    }
}
