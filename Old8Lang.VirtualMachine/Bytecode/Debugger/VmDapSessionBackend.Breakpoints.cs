using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Old8Lang.Bytecode.VM;
using Old8Lang.Debugging;

namespace Old8Lang.Bytecode.Debugger;

public sealed partial class VmDapSessionBackend
{
    /// <inheritdoc />
    protected override JsonArray ApplyLineBreakpointsForResponse(string normalizedPath,
        List<DapBreakpointSpec> requested)
    {
        var result = new JsonArray();
        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (StateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm == null || debugger == null || NoDebug)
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

        // 断点集合已经写入基类表，整体重挂可以保证跨文件/模块的集合一致。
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

    /// <inheritdoc />
    protected override JsonArray ApplyFunctionBreakpointsForResponse(List<DapFunctionBreakpointSpec> requested)
    {
        var responseBps = new JsonArray();
        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (StateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm != null && debugger != null && !NoDebug)
        {
            debugger.ClearFunctionBreakpoints();
            var id = 1;
            foreach (var bp in requested)
            {
                var verified = vm.AddFunctionEntryBreakpoint(bp.Name, bp.Condition);
                responseBps.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = verified
                });
            }
        }
        else
        {
            var id = 1;
            foreach (var _ in requested)
            {
                responseBps.Add(new JsonObject
                {
                    ["id"] = id++,
                    ["verified"] = true
                });
            }
        }

        return responseBps;
    }

    /// <inheritdoc />
    protected override void OnExceptionBreakpointsChanged()
    {
        VMDebugger? debugger;
        lock (StateLock)
        {
            debugger = _debugger;
        }

        if (debugger is not null)
        {
            debugger.StopOnCaughtExceptions = StopOnCaughtExceptions;
            debugger.StopOnUncaughtExceptions = StopOnUncaughtExceptions;
        }
    }

    private void ReapplyAllBreakpoints()
    {
        VirtualMachine? vm;
        VMDebugger? debugger;
        List<(string Path, DapBreakpointSpec Breakpoint)> lineBps;
        List<DapFunctionBreakpointSpec> funcBps;

        lock (StateLock)
        {
            vm = _vm;
            debugger = _debugger;
            lineBps = [.. LineBreakpoints.SelectMany(pair => pair.Value.Select(bp => (pair.Key, bp)))];
            funcBps = [.. FunctionBreakpoints];
        }

        if (vm == null || debugger == null || NoDebug)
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
        _ = moduleName;
        if (NoDebug)
        {
            return;
        }

        ReapplyAllBreakpoints();
        SendBreakpointChangedEvents();
    }

    private void SendBreakpointChangedEvents()
    {
        VirtualMachine? vm;
        List<(string Path, DapBreakpointSpec Breakpoint)> lineBps;
        lock (StateLock)
        {
            vm = _vm;
            lineBps = [.. LineBreakpoints.SelectMany(pair => pair.Value.Select(bp => (pair.Key, bp)))];
        }

        if (vm is null)
        {
            return;
        }

        foreach (var (path, bp) in lineBps)
        {
            var clientPath = Mapper.MapServerToClient(path);
            Protocol.SendEvent("breakpoint", new JsonObject
            {
                ["reason"] = "changed",
                ["breakpoint"] = new JsonObject
                {
                    ["verified"] = vm.HasBreakpointsAtLine(bp.Line, path),
                    ["line"] = bp.Line,
                    ["source"] = new JsonObject
                    {
                        ["name"] = Path.GetFileName(clientPath),
                        ["path"] = clientPath
                    }
                }
            });
        }
    }

    /// <summary>把 logMessage 里的 {表达式} 替换成当前帧的值，求值失败的占位符原样保留。</summary>
    protected override string FormatLogMessage(string template)
    {
        var vm = _vm;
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

    private bool EvaluateConditionOnCurrentFrame(string condition)
    {
        VirtualMachine? vm;
        lock (StateLock)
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

    /// <inheritdoc />
    protected override void PopulateRuntimeSpecificVariables(DapPausedSnapshot snapshot,
        Action<string, object?> add)
    {
        _ = snapshot;
        VirtualMachine? vm;
        lock (StateLock)
        {
            vm = _vm;
        }

        var profiler = vm?.Profiler;
        if (profiler == null)
        {
            return;
        }

        foreach (var profile in profiler.GetFunctionProfiles()
                     .Where(p => p.AllocatedBytes > 0)
                     .OrderByDescending(p => p.AllocatedBytes)
                     .Take(5))
        {
            add($"alloc:{profile.Name}", profile.AllocatedBytes);
        }
    }
}
