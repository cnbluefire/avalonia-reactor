using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReactorMcp;

/// <summary>
/// Reactor 调试 MCP 服务（stdio，零依赖手写 JSON-RPC）：
/// AI 经 MCP 调用工具分配命名管道并转发快照请求；被调试应用进程主动连上管道，
/// 大快照由应用写文件、管道只回小应答，文件路径经工具结果返回给 AI。
/// </summary>
public static class Program
{
    public static async Task<int> Main()
    {
        var session = new DebugSession();
        string? line;
        while ((line = await Console.In.ReadLineAsync()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            JsonObject? response;
            try
            {
                response = await HandleAsync(session, line);
            }
            catch (Exception ex)
            {
                response = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = null,
                    ["error"] = new JsonObject { ["code"] = -32603, ["message"] = ex.Message },
                };
            }

            if (response is not null)
            {
                Console.Out.WriteLine(response.ToJsonString());
                Console.Out.Flush();
            }
        }

        return 0;
    }

    private static async Task<JsonObject?> HandleAsync(DebugSession session, string line)
    {
        var request = JsonNode.Parse(line) as JsonObject
            ?? throw new InvalidOperationException("request is not a JSON object");
        var method = request["method"]?.GetValue<string>() ?? "";
        var id = request["id"]?.DeepClone();

        JsonObject Result(JsonNode? result) => new()
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result,
        };

        switch (method)
        {
            case "initialize":
                return Result(new JsonObject
                {
                    ["protocolVersion"] = "2024-11-05",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "reactor-debug", ["version"] = "1.0" },
                });
            case "ping":
                return Result(new JsonObject());
            case "tools/list":
                return Result(new JsonObject { ["tools"] = ToolDefinitions() });
            case "tools/call":
                return Result(await session.CallToolAsync(request["params"] as JsonObject));
            default:
                if (method.StartsWith("notifications/", StringComparison.Ordinal))
                    return null;
                return new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id,
                    ["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"method not found: {method}" },
                };
        }
    }

    private static JsonArray ToolDefinitions() => new()
    {
        ToolDef("start_session", "分配新的调试命名管道并开始监听，返回应用启动参数与环境变量提示。之后以该参数启动被调试应用并开启自动连接（或应用编程式 Connect），再调用 app_status 确认连接。", new JsonObject()),
        ToolDef("app_status", "查看被调试应用是否已连上调试管道及其 hello 信息。", new JsonObject()),
        ToolDef("dump_element_tree", "请求应用把当前 Element 树快照写入文件并回路径（大快照走文件交接）。", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["resultPath"] = new JsonObject { ["type"] = "string", ["description"] = "目标 JSON 文件路径（省略时 MCP 分配临时路径）" },
            },
        }),
        ToolDef("dump_node_tree", "请求应用把当前 Node 树（含测量/布局/Clip/阴影槽信息）快照写入文件并回路径。", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["resultPath"] = new JsonObject { ["type"] = "string", ["description"] = "目标 JSON 文件路径（省略时 MCP 分配临时路径）" },
            },
        }),
        ToolDef("dump_visual_tree", "请求应用把当前 CompositionVisual 树快照写入文件并回路径。", new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["resultPath"] = new JsonObject { ["type"] = "string", ["description"] = "目标 JSON 文件路径（省略时 MCP 分配临时路径）" },
            },
        }),
        ToolDef("stop_session", "关闭调试管道与当前会话。", new JsonObject()),
    };

    private static JsonObject ToolDef(string name, string description, JsonObject schema) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = schema,
    };
}

/// <summary>一次调试会话：管道服务端 + 单客户端连接 + 请求转发。</summary>
internal sealed class DebugSession
{
    private NamedPipeServerStream? _pipe;
    private JsonObject? _hello;
    private string? _pipeName;
    private string? _sessionDir;
    private int _counter;

    public async Task<JsonObject> CallToolAsync(JsonObject? parameters)
    {
        var name = parameters?["name"]?.GetValue<string>() ?? "";
        var arguments = parameters?["arguments"] as JsonObject;
        try
        {
            var payload = name switch
            {
                "start_session" => StartSession(),
                "app_status" => AppStatus(),
                "dump_element_tree" => await DumpAsync("dumpElementTree", arguments),
                "dump_node_tree" => await DumpAsync("dumpNodeTree", arguments),
                "dump_visual_tree" => await DumpAsync("dumpVisualTree", arguments),
                "stop_session" => StopSession(),
                _ => throw new InvalidOperationException($"unknown tool: {name}"),
            };
            return TextResult(payload.ToJsonString());
        }
        catch (Exception ex)
        {
            return TextResult(ex.Message, isError: true);
        }
    }

    private JsonObject StartSession()
    {
        StopInternal();
        _pipeName = "reactor-debug-" + Guid.NewGuid().ToString("N")[..8];
        _sessionDir = Path.Combine(Path.GetTempPath(), "reactor-debug", _pipeName);
        Directory.CreateDirectory(_sessionDir);
        _pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        new Thread(AcceptLoop) { IsBackground = true, Name = "ReactorMcpPipe" }.Start();
        return new JsonObject
        {
            ["pipeName"] = _pipeName,
            ["launchArg"] = $"--reactor-debug-pipe={_pipeName}",
            ["envHint"] = "REACTOR_DEBUG_AUTOCONNECT=1",
            ["sessionDir"] = _sessionDir,
            ["note"] = "用该参数启动被调试应用（并设环境变量或应用内编程式 Connect），随后调用 app_status 确认连接。",
        };
    }

    // 同步 IO 线程：WaitForConnectionAsync 的异步配对在本环境不可靠（实测连接后即断），
    // 同步阻塞读与异步客户端配对经独立实证可用。工具层只负责发请求并异步等应答。
    private readonly object _ioLock = new();
    private TaskCompletionSource<string>? _pending;
    private string? _pendingId;
    private volatile bool _connected;

    private void AcceptLoop()
    {
        try
        {
            _pipe!.WaitForConnection();

            // 裸字节行帧：不用 StreamReader/Writer 包装管道（异步配对下易互锁，见 dotnet#73097）。
            var buffer = new List<byte>();
            var chunk = new byte[4096];
            var firstLine = true;
            int read;
            while ((read = _pipe.Read(chunk, 0, chunk.Length)) > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    if (chunk[i] != (byte)'\n')
                    {
                        buffer.Add(chunk[i]);
                        continue;
                    }

                    var line = Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\r');
                    buffer.Clear();
                    if (firstLine)
                    {
                        firstLine = false;
                        _hello = JsonNode.Parse(line) as JsonObject;
                        _connected = _hello is not null;
                        Console.Error.WriteLine($"[ReactorMcp] app connected hello={line}");
                        continue;
                    }

                    try
                    {
                        var obj = JsonNode.Parse(line) as JsonObject;
                        var rid = obj?["id"]?.GetValue<string>();
                        lock (_ioLock)
                        {
                            if (_pending is not null && rid == _pendingId)
                            {
                                _pending.TrySetResult(line);
                                _pending = null;
                                _pendingId = null;
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // 单行解析失败忽略，继续读下一行。
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ReactorMcp] accept loop ended: {ex.Message}");
        }
        finally
        {
            _connected = false;
            _hello = null;
        }
    }

    private JsonObject AppStatus() => new()
    {
        ["connected"] = _connected,
        ["pipeName"] = _pipeName,
        ["hello"] = _hello?.DeepClone(),
    };

    private async Task<JsonObject> DumpAsync(string method, JsonObject? arguments)
    {
        if (_pipe is null || !_connected)
            throw new InvalidOperationException(
                $"应用未连接（pipe={_pipeName ?? "<none>"}）。先调用 start_session，再以返回的启动参数启动被调试应用。");

        var resultPath = arguments?["resultPath"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(resultPath))
        {
            Directory.CreateDirectory(_sessionDir!);
            resultPath = Path.Combine(_sessionDir!, $"{method}-{++_counter}.json");
        }
        else
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(resultPath));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
        }

        var id = "mcp-" + (++_counter);
        var request = new JsonObject
        {
            ["id"] = id,
            ["method"] = method,
            ["params"] = new JsonObject { ["resultPath"] = resultPath },
        };

        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_ioLock)
        {
            _pending = pending;
            _pendingId = id;
        }

        try
        {
            var requestBytes = Encoding.UTF8.GetBytes(request.ToJsonString() + "\n");
            lock (_ioLock)
            {
                _pipe.Write(requestBytes, 0, requestBytes.Length);
                _pipe.Flush();
            }
        }
        catch (Exception)
        {
            lock (_ioLock)
            {
                if (_pendingId == id)
                {
                    _pending = null;
                    _pendingId = null;
                }
            }

            throw new InvalidOperationException("调试管道已断开（发送请求失败）");
        }

        string responseLine;
        try
        {
            responseLine = await pending.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"等待应用响应超时（{method}）");
        }
        finally
        {
            lock (_ioLock)
            {
                if (_pendingId == id)
                {
                    _pending = null;
                    _pendingId = null;
                }
            }
        }

        var response = JsonNode.Parse(responseLine) as JsonObject
            ?? throw new InvalidOperationException($"响应不是 JSON 对象: {responseLine}");
        if (response["ok"]?.GetValue<bool>() != true)
            throw new InvalidOperationException($"应用返回错误: {response["error"]?.GetValue<string>()}");

        return new JsonObject
        {
            ["path"] = response["path"]!.GetValue<string>(),
            ["bytes"] = response["bytes"]!.GetValue<int>(),
            ["roots"] = response["roots"]!.GetValue<int>(),
        };
    }

    private JsonObject StopSession()
    {
        StopInternal();
        return new JsonObject { ["stopped"] = true };
    }

    private void StopInternal()
    {
        _connected = false;
        _hello = null;
        _pipe?.Dispose();
        _pipe = null;
    }

    private static JsonObject TextResult(string text, bool isError = false)
    {
        var result = new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        };
        if (isError)
            result["isError"] = true;
        return result;
    }
}
