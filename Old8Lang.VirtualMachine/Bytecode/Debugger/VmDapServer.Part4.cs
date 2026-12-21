using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.Profiler;
using Old8Lang.Bytecode.VM;
using Old8Lang.Debugging;
using Old8Lang.LangParser;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Testing;

namespace Old8Lang.Bytecode.Debugger;

/// <summary>Partial implementation split from VmDapServer.</summary>
public sealed partial class VmDapServer
{

    /// <summary>
    /// 填充 Memory &amp; Runtime 作用域：暴露调试会话期间的托管堆、累计分配与 GC 统计。
    /// </summary>
    private void PopulateRuntimeVariables(PausedSnapshot snapshot, JsonArray target)
    {
        var gcInfo = GC.GetGCMemoryInfo();
        var process = Process.GetCurrentProcess();

        void Add(string name, object? value) => target.Add(CreateVariableJson(name, value, snapshot));

        Add("Managed heap (bytes)", GC.GetTotalMemory(forceFullCollection: false));
        Add("Total allocated (bytes)", GC.GetTotalAllocatedBytes(precise: false));
        Add("GC heap size (bytes)", gcInfo.HeapSizeBytes);
        Add("Working set (bytes)", process.WorkingSet64);
        Add("Gen 0 collections", GC.CollectionCount(0));
        Add("Gen 1 collections", GC.CollectionCount(1));
        Add("Gen 2 collections", GC.CollectionCount(2));
        Add("GC pause time (%)", Math.Round(gcInfo.PauseTimePercentage, 2));
        Add("Execution mode", _executionMode == "interpreter" ? "interpreter" : "bytecode (VM)");

        if (_interpreterHook is not null)
        {
            foreach (var (name, metrics) in EnabledInterpreterFunctionMetrics().Take(5))
            {
                Add($"alloc:{name}", metrics.AllocatedBytes);
            }
        }

        VirtualMachine? vm;
        lock (_stateLock)
        {
            vm = _vm;
        }

        var profiler = vm?.Profiler;
        if (profiler != null)
        {
            foreach (var profile in profiler.GetFunctionProfiles()
                         .Where(p => p.AllocatedBytes > 0)
                         .OrderByDescending(p => p.AllocatedBytes)
                         .Take(5))
            {
                Add($"alloc:{profile.Name}", profile.AllocatedBytes);
            }
        }
    }

    private static void PopulateCompositeVariables(object? composite, PausedSnapshot snapshot, JsonArray target)
    {
        switch (composite)
        {
            case BytecodeObjectInstance obj:
                foreach (var (field, val) in obj.Fields.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    target.Add(CreateVariableJson(field, val, snapshot));
                }
                break;

            case IDictionary dict:
                foreach (DictionaryEntry entry in dict)
                {
                    var keyName = entry.Key?.ToString() ?? "null";
                    target.Add(CreateVariableJson($"[{keyName}]", entry.Value, snapshot));
                }
                break;

            case IList list:
                for (var i = 0; i < list.Count; i++)
                {
                    target.Add(CreateVariableJson($"[{i}]", list[i], snapshot));
                }
                break;
        }
    }

    /// <summary>
    /// 兼容入口：在帧变量快照上使用统一的只读求值器。
    /// </summary>
    internal static bool TryEvaluateExpression(
        string expression,
        IReadOnlyDictionary<string, object?>? locals,
        IReadOnlyDictionary<string, object?>? globals,
        out object? result,
        [NotNullWhen(false)] out string? error)
    {
        var provider = new DictionaryDebugVariableProvider(locals ?? EmptyVariables, globals);
        return DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out result, out error);
    }

    internal static string FormatValue(object? value) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        string s => $"\"{s}\"",
        char c => $"'{c}'",
        long l => l.ToString(CultureInfo.InvariantCulture),
        float f => f.ToString(CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        BytecodeObjectInstance obj => $"{obj.ClassName} {{ {string.Join(", ", obj.Fields.Select(kv => $"{kv.Key}: {FormatValue(kv.Value)}"))} }}",
        IDictionary dict => $"{{ {string.Join(", ", dict.Keys.Cast<object?>().Select(k => $"{FormatValue(k)}: {FormatValue(dict[k!])}"))} }}",
        IList list => $"[{string.Join(", ", list.Cast<object?>().Select(FormatValue))}]",
        _ => value.ToString() ?? "null"
    };

    private static string GetValueTypeName(object? value) => value switch
    {
        null => "null",
        int => "int",
        long => "int",
        double or float or decimal => "double",
        bool => "bool",
        string => "string",
        char => "char",
        BytecodeObjectInstance obj => obj.ClassName,
        IDictionary => "dict",
        Array => "array",
        IList => "list",
        _ => value.GetType().Name
    };

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }


    private void SendSuccessResponse(int requestSeq, string command, JsonObject body)
    {
        var response = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSeq),
            ["type"] = "response",
            ["request_seq"] = requestSeq,
            ["success"] = true,
            ["command"] = command,
            ["body"] = body
        };
        WriteMessage(response);
    }

    private void SendErrorResponse(int requestSeq, string command, string message)
    {
        var response = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSeq),
            ["type"] = "response",
            ["request_seq"] = requestSeq,
            ["success"] = false,
            ["command"] = command,
            ["message"] = message
        };
        WriteMessage(response);
    }

    private void SendEvent(string eventName, JsonObject body)
    {
        var evt = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _nextSeq),
            ["type"] = "event",
            ["event"] = eventName,
            ["body"] = body
        };
        WriteMessage(evt);
    }

    private void WriteMessage(JsonObject payload)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var headerBytes = Encoding.ASCII.GetBytes($"Content-Length: {jsonBytes.Length}\r\n\r\n");

        lock (_writeLock)
        {
            if (_disposed) return;
            _output.Write(headerBytes, 0, headerBytes.Length);
            _output.Write(jsonBytes, 0, jsonBytes.Length);
            _output.Flush();
        }
    }

    private async Task<string?> ReadMessageAsync(CancellationToken cancellationToken)
    {
        var contentLength = -1;
        var headerLine = new List<byte>(64);
        var singleByte = new byte[1];

        while (true)
        {
            var read = await _input.ReadAsync(singleByte.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            var b = singleByte[0];
            if (b == (byte)'\n')
            {
                if (headerLine.Count > 0 && headerLine[^1] == (byte)'\r')
                {
                    headerLine.RemoveAt(headerLine.Count - 1);
                }

                if (headerLine.Count == 0)
                {
                    if (contentLength >= 0)
                    {
                        break;
                    }
                    continue;
                }

                var lineText = Encoding.ASCII.GetString([.. headerLine]);
                headerLine.Clear();

                if (lineText.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    var lenStr = lineText["Content-Length:".Length..].Trim();
                    int.TryParse(lenStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength);
                }
            }
            else
            {
                headerLine.Add(b);
            }
        }

        var bodyBytes = new byte[contentLength];
        var offset = 0;
        while (offset < contentLength)
        {
            var n = await _input.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset), cancellationToken)
                .ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }
            offset += n;
        }

        return Encoding.UTF8.GetString(bodyBytes);
    }


    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sessionEnded = true;
        StopVmIfRunning();
        _resumeGate.Dispose();
    }
}
