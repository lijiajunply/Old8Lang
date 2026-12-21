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

    private void HandleStepIn(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "stepIn", new JsonObject());

        lock (_stateLock)
        {
            var originLine = _pausedTopLine > 0 ? _pausedTopLine : (int?)null;
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.Into);
            }
            else
            {
                _debugger?.StepInto(originLine);
            }

            _resumeGate.Set();
        }
    }

    private void HandleStepOut(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "stepOut", new JsonObject());

        lock (_stateLock)
        {
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.Out);
            }
            else
            {
                _debugger?.StepOut();
            }

            _resumeGate.Set();
        }
    }

    private void HandlePause(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "pause", new JsonObject());

        lock (_stateLock)
        {
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestPause();
            }
            else
            {
                _debugger?.Pause();
            }
        }
    }

    private void HandleTerminate(int requestSeq)
    {
        StopVmIfRunning();
        SendSuccessResponse(requestSeq, "terminate", new JsonObject());
    }

    private void HandleDisconnect(int requestSeq)
    {
        _sessionEnded = true;
        StopVmIfRunning();
        SendSuccessResponse(requestSeq, "disconnect", new JsonObject());
    }

    private void StopVmIfRunning()
    {
        _abortRequested = true;
        _resumeGate.Set();
        if (_vmThread is { IsAlive: true })
        {
            _vmThread.Join(TimeSpan.FromSeconds(2));
        }
    }

    private bool EvaluateConditionOnCurrentFrame(string condition)
    {
        VirtualMachine? vm;
        lock (_stateLock)
        {
            vm = _vm;
        }

        if (vm == null)
        {
            return true;
        }

        var frames = vm.GetLiveCallStackFrames();
        var locals = frames.Count > 0
            ? VirtualMachine.GetFrameVariables(frames[0])
            : new Dictionary<string, object?>();
        var globals = vm.GetGlobalVariables();

        if (!TryEvaluateExpression(condition, locals, globals, out var result, out _))
        {
            return false;
        }

        return DebugExpressionEvaluator.IsTruthy(result);
    }

    private int GetSourceReference(string path)
    {
        if (_sourceReferences.TryGetValue(path, out var existing))
        {
            return existing;
        }

        var id = _sourceReferences.Count + 1;
        _sourceReferences[path] = id;
        _sourceReferencePaths[id] = path;
        return id;
    }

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
                path = _pathMapper.MapClientToServer(requested);
            }
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SendErrorResponse(requestSeq, "source", $"找不到源文件: {path ?? "(未提供)"}");
            return;
        }

        try
        {
            SendSuccessResponse(requestSeq, "source", new JsonObject
            {
                ["content"] = File.ReadAllText(path),
                ["mimeType"] = "text/plain"
            });
        }
        catch (Exception ex)
        {
            SendErrorResponse(requestSeq, "source", $"读取源文件失败: {ex.Message}");
        }
    }

    private void HandleDisassemble(int requestSeq, JsonObject? args)
    {
        var bytecodeFile = _bytecodeFile;
        if (bytecodeFile is null)
        {
            SendErrorResponse(requestSeq, "disassemble", "当前没有已加载的字节码。");
            return;
        }

        FunctionMetadata? function = null;
        var baseOffset = 0;
        var memoryReference = args?["memoryReference"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(memoryReference))
        {
            var separator = memoryReference.LastIndexOf('@');
            var functionName = separator > 0 ? memoryReference[..separator] : memoryReference;
            if (separator > 0 && int.TryParse(memoryReference[(separator + 1)..], out var parsedOffset))
            {
                baseOffset = parsedOffset;
            }

            function = bytecodeFile.Functions.FirstOrDefault(f => f.Name == functionName);
        }
        else
        {
            var frames = _vm?.GetLiveCallStackFrames();
            if (frames is { Count: > 0 })
            {
                function = frames[0].Function;
                baseOffset = Math.Max(0, frames[0].IP - 1);
            }
        }

        if (function is null)
        {
            SendErrorResponse(requestSeq, "disassemble", $"找不到函数: {memoryReference}");
            return;
        }

        var offset = args?["offset"]?.GetValue<int>() ?? 0;
        var requestedCount = args?["count"]?.GetValue<int>() ?? 0;
        var start = Math.Clamp(baseOffset + offset, 0, function.Instructions.Count);
        var take = requestedCount > 0
            ? Math.Min(requestedCount, function.Instructions.Count - start)
            : function.Instructions.Count - start;
        take = Math.Min(take, 2000);

        var instructions = new JsonArray();
        for (var i = start; i < start + take; i++)
        {
            var instruction = function.Instructions[i];
            var entry = new JsonObject
            {
                ["address"] = i,
                ["instruction"] = FormatDisassembledInstruction(instruction)
            };

            if (instruction.LineNumber is { } line)
            {
                entry["line"] = line;
                entry["column"] = (instruction.ColumnNumber ?? 0) + 1;
                if (!string.IsNullOrWhiteSpace(instruction.SourceFile))
                {
                    entry["location"] = new JsonObject
                    {
                        ["name"] = Path.GetFileName(instruction.SourceFile),
                        ["path"] = _pathMapper.MapServerToClient(instruction.SourceFile)
                    };
                }
            }

            instructions.Add(entry);
        }

        SendSuccessResponse(requestSeq, "disassemble", new JsonObject
        {
            ["instructions"] = instructions
        });
    }

    private static string FormatDisassembledInstruction(Instruction instruction)
    {
        var operand = instruction.Operand switch
        {
            null => string.Empty,
            string text => $"\"{text}\"",
            int[] offsets => "[" + string.Join(", ", offsets) + "]",
            IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => instruction.Operand.ToString() ?? string.Empty
        };

        return string.IsNullOrEmpty(operand)
            ? instruction.OpCode.ToString()
            : $"{instruction.OpCode} {operand}";
    }

    private void HandleSetExceptionBreakpoints(int requestSeq, JsonObject? args)
    {
        var caught = false;
        var uncaught = false;
        if (args?["filters"] is JsonArray filters)
        {
            foreach (var filter in filters)
            {
                var id = filter?.GetValue<string>();
                if (string.Equals(id, "caught", StringComparison.OrdinalIgnoreCase))
                {
                    caught = true;
                }
                else if (string.Equals(id, "uncaught", StringComparison.OrdinalIgnoreCase))
                {
                    uncaught = true;
                }
            }
        }

        // 解释模式没有字节码级的 throw 钩子，只能可靠捕获“未捕获异常”：
        // 已捕获异常在解释器内部被 try 吞掉，这里明确标记为不支持，
        // 避免客户端显示已验证却不生效。
        var caughtSupported = _executionMode != "interpreter";
        _stopOnCaughtExceptions = caught && caughtSupported;
        _stopOnUncaughtExceptions = uncaught;

        VMDebugger? debugger;
        lock (_stateLock)
        {
            debugger = _debugger;
        }

        if (debugger is not null)
        {
            debugger.StopOnCaughtExceptions = caught && caughtSupported;
            debugger.StopOnUncaughtExceptions = uncaught;
        }

        SendSuccessResponse(requestSeq, "setExceptionBreakpoints", new JsonObject
        {
            ["breakpoints"] = new JsonArray
            {
                new JsonObject { ["verified"] = caught && caughtSupported, ["id"] = "caught" },
                new JsonObject { ["verified"] = uncaught, ["id"] = "uncaught" }
            }
        });
    }

    private void HandleExceptionInfo(int requestSeq)
    {
        var description = _pausedExceptionDescription ?? "未知异常";
        var typeName = _pausedExceptionType ?? "object";
        SendSuccessResponse(requestSeq, "exceptionInfo", new JsonObject
        {
            ["exceptionId"] = typeName,
            ["description"] = description,
            ["breakMode"] = "always",
            ["details"] = new JsonObject
            {
                ["message"] = description,
                ["typeName"] = typeName
            }
        });
    }

    private JsonArray ApplyLineBreakpointsForResponse(string normalizedPath, List<PendingLineBreakpoint> requested)
    {
        var result = new JsonArray();

        if (_executionMode == "interpreter")
        {
            var id = 1;
            foreach (var bp in requested)
            {
                result.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = _noDebug || LineExists(normalizedPath, bp.Line),
                    ["line"] = bp.Line
                });
            }

            return result;
        }

        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm == null || debugger == null || _noDebug)
        {
            var id = 1;
            foreach (var bp in requested)
            {
                result.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = true,
                    ["line"] = bp.Line
                });
            }
            return result;
        }

        // 断点集合已经写入 _lineBreakpoints，整体重挂可以保证跨文件/模块的集合一致。
        ReapplyAllBreakpoints();

        var bpId = 1;
        foreach (var bp in requested)
        {
            var verified = vm.HasBreakpointsAtLine(bp.Line, normalizedPath);
            result.Add(new JsonObject
            {
                ["id"] = bpId++,
                ["verified"] = verified,
                ["line"] = bp.Line
            });
        }

        return result;
    }

    private void ReapplyAllBreakpoints()
    {
        VirtualMachine? vm;
        VMDebugger? debugger;
        List<(string Path, PendingLineBreakpoint Breakpoint)> lineBps;
        List<PendingFunctionBreakpoint> funcBps;

        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
            lineBps = [.. _lineBreakpoints.SelectMany(pair => pair.Value.Select(bp => (pair.Key, bp)))];
            funcBps = [.. _functionBreakpoints];
        }

        if (vm == null || debugger == null || _noDebug)
        {
            return;
        }

        // 每次全量重挂：模块加载后新增的函数需要补挂，按文件分别限定路径可避免同号行误命中。
        debugger.ClearBreakpoints();

        foreach (var (path, bp) in lineBps)
        {
            vm.AddBreakpointsAtLine(bp.Line, bp.Condition, bp.HitCondition, bp.LogMessage, path);
        }

        foreach (var fbp in funcBps)
        {
            vm.AddFunctionEntryBreakpoint(fbp.Name, fbp.Condition);
        }
    }

    private void OnModuleLoaded(string moduleName)
    {
        if (_noDebug)
        {
            return;
        }

        ReapplyAllBreakpoints();
        SendBreakpointChangedEvents();
    }

    private void SendBreakpointChangedEvents()
    {
        VirtualMachine? vm;
        List<(string Path, PendingLineBreakpoint Breakpoint)> lineBps;
        lock (_stateLock)
        {
            vm = _vm;
            lineBps = [.. _lineBreakpoints.SelectMany(pair => pair.Value.Select(bp => (pair.Key, bp)))];
        }

        if (vm is null)
        {
            return;
        }

        foreach (var (path, bp) in lineBps)
        {
            SendEvent("breakpoint", new JsonObject
            {
                ["reason"] = "changed",
                ["breakpoint"] = new JsonObject
                {
                    ["verified"] = vm.HasBreakpointsAtLine(bp.Line, path),
                    ["line"] = bp.Line,
                    ["source"] = new JsonObject
                    {
                        ["name"] = Path.GetFileName(path),
                        ["path"] = path
                    }
                }
            });
        }
    }

    /// <summary>把 logMessage 里的 {表达式} 替换成当前帧的值，求值失败的占位符原样保留。</summary>
    private string FormatLogMessage(string template)
    {
        VirtualMachine? vm = _vm;
        if (vm is null)
        {
            return template;
        }

        var frames = vm.GetLiveCallStackFrames();
        IReadOnlyDictionary<string, object?> locals = frames.Count > 0
            ? VirtualMachine.GetFrameVariables(frames[0])
            : EmptyVariables;
        var globals = vm.GetGlobalVariables();

        return Regex.Replace(template, "\\{([^{}]+)\\}", match =>
        {
            var expression = match.Groups[1].Value;
            return TryEvaluateExpression(expression, locals, globals, out var value, out _)
                ? FormatValue(value)
                : match.Value;
        });
    }

    private static JsonObject CreateVariableJson(string name, object? value, PausedSnapshot snapshot)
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

    private static int AllocateReferenceIfComposite(object? value, PausedSnapshot snapshot)
    {
        if (value is BytecodeObjectInstance { Fields.Count: > 0 } or IDictionary { Count: > 0 } or IList { Count: > 0 })
        {
            var id = snapshot.NextReferenceId++;
            snapshot.ReferenceValues[id] = value;
            return id;
        }

        return 0;
    }
}
