using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Debugging;

public abstract partial class DapSessionBackendBase
{
    private void HandleSource(int requestSeq, JsonObject? args)
    {
        var sourceReference = args?["source"]?["sourceReference"]?.GetValue<int>() ?? 0;
        string? path = null;
        if (sourceReference > 0 && _sourceReferencePaths.TryGetValue(sourceReference, out var known))
        {
            path = known;
        }
        else
        {
            var requested = args?["source"]?["path"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(requested))
            {
                path = Mapper.MapClientToServer(requested);
            }
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Protocol.SendErrorResponse(requestSeq, "source", $"找不到源文件: {path ?? "(未提供)"}");
            return;
        }

        try
        {
            Protocol.SendSuccessResponse(requestSeq, "source", new JsonObject
            {
                ["content"] = File.ReadAllText(path),
                ["mimeType"] = "text/plain"
            });
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or NotSupportedException
                                       or ArgumentException or InvalidOperationException)
        {
            Protocol.SendErrorResponse(requestSeq, "source", $"读取源文件失败: {ex.Message}");
        }
    }

    private void HandleVariables(int requestSeq, JsonObject? args)
    {
        var variablesReference = args?["variablesReference"]?.GetValue<int>() ?? 0;
        var variablesArray = new JsonArray();

        DapPausedSnapshot? snapshot;
        lock (StateLock)
        {
            snapshot = PausedSnapshot;
        }

        if (snapshot != null && variablesReference > 0)
        {
            if (variablesReference >= RuntimeScopeBase)
            {
                PopulateRuntimeVariables(snapshot, variablesArray);
            }
            else if (variablesReference >= 1000 && snapshot.ReferenceValues.TryGetValue(variablesReference, out var composite))
            {
                PopulateCompositeVariables(composite, snapshot, variablesArray);
            }
            else
            {
                var isGlobals = (variablesReference % 2) == 0;
                var frameId = (variablesReference - (isGlobals ? 2 : 1)) / 2;

                if (isGlobals)
                {
                    foreach (var (name, value) in snapshot.Globals.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    {
                        variablesArray.Add(CreateVariableJson(name, value, snapshot));
                    }
                }
                else
                {
                    var frame = snapshot.Frames.FirstOrDefault(f => f.FrameId == frameId)
                        ?? snapshot.Frames.FirstOrDefault();
                    if (frame != null)
                    {
                        foreach (var (name, value) in frame.Locals.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                        {
                            variablesArray.Add(CreateVariableJson(name, value, snapshot));
                        }
                    }
                }
            }
        }

        Protocol.SendSuccessResponse(requestSeq, "variables", new JsonObject
        {
            ["variables"] = variablesArray
        });
    }

    private void HandleEvaluate(int requestSeq, JsonObject? args)
    {
        var expression = (args?["expression"]?.GetValue<string>() ?? string.Empty).Trim();
        var frameId = args?["frameId"]?.GetValue<int>();

        DapPausedSnapshot? snapshot;
        lock (StateLock)
        {
            snapshot = PausedSnapshot;
        }

        if (snapshot == null)
        {
            Protocol.SendErrorResponse(requestSeq, "evaluate", "调试器当前未处于暂停状态。");
            return;
        }

        var frame = frameId.HasValue
            ? snapshot.Frames.FirstOrDefault(f => f.FrameId == frameId.Value) ?? snapshot.Frames.FirstOrDefault()
            : snapshot.Frames.FirstOrDefault();

        var provider = CreateEvaluationProvider(frame, frameId);
        if (!DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out var value, out var error))
        {
            Protocol.SendErrorResponse(requestSeq, "evaluate", error ?? $"无法求值表达式: {expression}");
            return;
        }

        var childRef = AllocateReferenceIfComposite(value, snapshot);
        Protocol.SendSuccessResponse(requestSeq, "evaluate", new JsonObject
        {
            ["result"] = FormatValue(value),
            ["type"] = GetValueTypeName(value),
            ["variablesReference"] = childRef
        });
    }

    private void PopulateRuntimeVariables(DapPausedSnapshot snapshot, JsonArray target)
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
        Add("Execution mode", Mode == "interpreter" ? "interpreter" : "bytecode (VM)");

        PopulateRuntimeSpecificVariables(snapshot, Add);
    }

    /// <summary>子类追加运行时私有指标（性能分析/分配统计等）。</summary>
    protected virtual void PopulateRuntimeSpecificVariables(DapPausedSnapshot snapshot,
        Action<string, object?> add)
    {
        _ = snapshot;
        _ = add;
    }

    protected static void PopulateCompositeVariables(object? composite, DapPausedSnapshot snapshot, JsonArray target)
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

    protected static JsonObject CreateVariableJson(string name, object? value, DapPausedSnapshot snapshot)
    {
        var childRef = AllocateReferenceIfComposite(value, snapshot);
        return new JsonObject
        {
            ["name"] = name,
            ["value"] = FormatValue(value),
            ["type"] = GetValueTypeName(value),
            ["variablesReference"] = childRef
        };
    }

    protected static int AllocateReferenceIfComposite(object? value, DapPausedSnapshot snapshot)
    {
        if (value is BytecodeObjectInstance { Fields.Count: > 0 } or IDictionary { Count: > 0 } or IList { Count: > 0 })
        {
            var id = snapshot.NextReferenceId++;
            snapshot.ReferenceValues[id] = value;
            return id;
        }

        return 0;
    }

    protected static string FormatValue(object? value) => value switch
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

    protected static string GetValueTypeName(object? value) => value switch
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
}
