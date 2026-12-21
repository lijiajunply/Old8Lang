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

    private void HandleSetFunctionBreakpoints(int requestSeq, JsonObject? args)
    {
        var requested = new List<PendingFunctionBreakpoint>();
        if (args?["breakpoints"] is JsonArray bpArray)
        {
            foreach (var item in bpArray)
            {
                if (item is JsonObject obj)
                {
                    var name = obj["name"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        var condition = obj["condition"]?.GetValue<string>();
                        requested.Add(new PendingFunctionBreakpoint(name.Trim(), condition));
                    }
                }
            }
        }

        lock (_stateLock)
        {
            _functionBreakpoints.Clear();
            _functionBreakpoints.AddRange(requested);
        }

        var responseBps = new JsonArray();
        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (vm != null && debugger != null && !_noDebug)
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

        SendSuccessResponse(requestSeq, "setFunctionBreakpoints", new JsonObject
        {
            ["breakpoints"] = responseBps
        });
    }

    private void HandleConfigurationDone(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "configurationDone", new JsonObject());

        VirtualMachine? vm;
        VMDebugger? debugger;
        lock (_stateLock)
        {
            vm = _vm;
            debugger = _debugger;
        }

        if (_executionMode == "interpreter")
        {
            _vmThread = new Thread(RunInterpreterLoop)
            {
                IsBackground = true,
                Name = "Old8Lang-DAP-Interpreter"
            };
            _vmThread.Start();
            return;
        }

        if (vm == null)
        {
            return;
        }

        if (_stopOnEntry && !_noDebug && debugger != null)
        {
            debugger.PauseOnEntry();
        }

        _vmThread = new Thread(() => RunVmLoop(vm))
        {
            IsBackground = true,
            Name = "Old8Lang-DAP-VM"
        };
        _vmThread.Start();
    }

    private void RunVmLoop(VirtualMachine vm)
    {
        try
        {
            vm.Execute();
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
            SendEvent("terminated", new JsonObject());
        }
        catch (DapAbortException)
        {
            _testRunRecorder?.Abort();
            _testRunRecorder = null;
            SendEvent("exited", new JsonObject { ["exitCode"] = 0 });
            SendEvent("terminated", new JsonObject());
        }
        catch (Exception ex)
        {
            _testRunRecorder?.MarkFailure(ex.Message);
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            SendOutputEvent("stderr", $"运行时错误: {ex.Message}\n");
            SendEvent("exited", new JsonObject { ["exitCode"] = 1 });
            SendEvent("terminated", new JsonObject());
        }
        finally
        {
            _testRunRecorder?.Dispose();
            _testRunRecorder = null;
            lock (_stateLock)
            {
                _pausedSnapshot = null;
            }
        }
    }

    private void OnVmPaused(VirtualMachine vm, CallFrame currentFrame, Instruction instruction)
    {
        if (_abortRequested)
        {
            throw new DapAbortException();
        }

        var snapshot = CaptureSnapshot(vm, currentFrame, instruction);
        var reason = _debugger?.LastStopReason ?? "step";
        if (reason == "exception")
        {
            _pausedExceptionDescription = _debugger?.LastExceptionDescription;
            _pausedExceptionType = _debugger?.LastExceptionValue?.GetType().Name;
        }

        lock (_stateLock)
        {
            _pausedSnapshot = snapshot;
            _pausedTopLine = instruction.LineNumber ?? 0;
            _resumeGate.Reset();
        }

        SendEvent("stopped", new JsonObject
        {
            ["reason"] = reason,
            ["threadId"] = MainThreadId,
            ["allThreadsStopped"] = true
        });

        // 阻塞 VM 线程，等待客户端下发 continue / next / stepIn / stepOut / disconnect
        _resumeGate.Wait();

        if (_abortRequested)
        {
            throw new DapAbortException();
        }
    }

    private PausedSnapshot CaptureSnapshot(VirtualMachine vm, CallFrame topFrame, Instruction topInstruction)
    {
        var liveFrames = vm.GetLiveCallStackFrames();
        var frames = new List<PausedFrameSnapshot>();

        if (liveFrames.Count == 0)
        {
            frames.Add(CreateFrameSnapshot(0, topFrame, topInstruction.LineNumber, topInstruction.ColumnNumber, topInstruction.SourceFile));
        }
        else
        {
            for (var i = 0; i < liveFrames.Count; i++)
            {
                var frame = liveFrames[i];
                int? line;
                int? col;
                string? file;

                if (i == 0)
                {
                    line = topInstruction.LineNumber;
                    col = topInstruction.ColumnNumber;
                    file = topInstruction.SourceFile;
                }
                else
                {
                    var instIndex = Math.Clamp(frame.IP - 1, 0, Math.Max(0, frame.Function.Instructions.Count - 1));
                    var inst = frame.Function.Instructions.Count > 0 ? frame.Function.Instructions[instIndex] : null;
                    line = inst?.LineNumber;
                    col = inst?.ColumnNumber;
                    file = inst?.SourceFile;
                }

                frames.Add(CreateFrameSnapshot(i + 1, frame, line, col, file));
            }
        }

        var globals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in vm.GetGlobalVariables())
        {
            globals[k] = v;
        }

        return new PausedSnapshot
        {
            Frames = frames,
            Globals = globals
        };
    }

    private PausedFrameSnapshot CreateFrameSnapshot(
        int frameId,
        CallFrame frame,
        int? line,
        int? column,
        string? sourceFile)
    {
        var locals = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (k, v) in VirtualMachine.GetFrameVariables(frame))
        {
            locals[k] = v;
        }

        var resolvedPath = !string.IsNullOrWhiteSpace(sourceFile) && File.Exists(sourceFile)
            ? Path.GetFullPath(sourceFile)
            : _programPath ?? sourceFile ?? string.Empty;

        var instructionOffset = Math.Max(0, frame.IP - 1);

        return new PausedFrameSnapshot
        {
            FrameId = frameId,
            FunctionName = frame.Function.Name,
            SourcePath = resolvedPath,
            InstructionPointerReference = $"{frame.Function.Name}@{instructionOffset}",
            Line = Math.Max(1, line ?? 1),
            Column = Math.Max(1, (column ?? 0) + 1),
            Locals = locals
        };
    }

    private void HandleThreads(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "threads", new JsonObject
        {
            ["threads"] = new JsonArray
            {
                new JsonObject
                {
                    ["id"] = MainThreadId,
                    ["name"] = "Main Thread"
                }
            }
        });
    }

    private void HandleStackTrace(int requestSeq, JsonObject? args)
    {
        PausedSnapshot? snapshot;
        lock (_stateLock)
        {
            snapshot = _pausedSnapshot;
        }

        var startFrame = args?["startFrame"]?.GetValue<int>() ?? 0;
        var levels = args?["levels"]?.GetValue<int>() ?? 0;

        var framesArray = new JsonArray();
        var totalFrames = snapshot?.Frames.Count ?? 0;

        if (snapshot != null)
        {
            var slice = snapshot.Frames.Skip(Math.Max(0, startFrame));
            if (levels > 0)
            {
                slice = slice.Take(levels);
            }

            foreach (var frame in slice)
            {
                var clientPath = _pathMapper.MapServerToClient(frame.SourcePath);
                var source = new JsonObject
                {
                    ["name"] = Path.GetFileName(clientPath),
                    ["path"] = clientPath
                };

                // 客户端可能拿不到远端文件，提供 sourceReference 供 source 请求拉取
                if (!string.IsNullOrWhiteSpace(clientPath) &&
                    !string.Equals(clientPath, _pathMapper.MapServerToClient(_programPath ?? string.Empty),
                        StringComparison.OrdinalIgnoreCase) &&
                    !File.Exists(clientPath))
                {
                    source["sourceReference"] = GetSourceReference(frame.SourcePath);
                }

                framesArray.Add(new JsonObject
                {
                    ["id"] = frame.FrameId,
                    ["name"] = frame.FunctionName,
                    ["line"] = frame.Line,
                    ["column"] = frame.Column,
                    ["instructionPointerReference"] = frame.InstructionPointerReference,
                    ["source"] = source
                });
            }
        }

        SendSuccessResponse(requestSeq, "stackTrace", new JsonObject
        {
            ["stackFrames"] = framesArray,
            ["totalFrames"] = totalFrames
        });
    }

    private void HandleScopes(int requestSeq, JsonObject? args)
    {
        var frameId = args?["frameId"]?.GetValue<int>() ?? 1;
        var localsRef = frameId * 2 + 1;
        var globalsRef = frameId * 2 + 2;
        var runtimeRef = RuntimeScopeBase + frameId;

        SendSuccessResponse(requestSeq, "scopes", new JsonObject
        {
            ["scopes"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "Locals",
                    ["presentationHint"] = "locals",
                    ["variablesReference"] = localsRef,
                    ["expensive"] = false
                },
                new JsonObject
                {
                    ["name"] = "Globals",
                    ["variablesReference"] = globalsRef,
                    ["expensive"] = false
                },
                new JsonObject
                {
                    ["name"] = "Memory & Runtime",
                    ["variablesReference"] = runtimeRef,
                    ["expensive"] = true
                }
            }
        });
    }

    private void HandleVariables(int requestSeq, JsonObject? args)
    {
        var variablesReference = args?["variablesReference"]?.GetValue<int>() ?? 0;
        var variablesArray = new JsonArray();

        PausedSnapshot? snapshot;
        lock (_stateLock)
        {
            snapshot = _pausedSnapshot;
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

        SendSuccessResponse(requestSeq, "variables", new JsonObject
        {
            ["variables"] = variablesArray
        });
    }

    private void HandleEvaluate(int requestSeq, JsonObject? args)
    {
        var expression = (args?["expression"]?.GetValue<string>() ?? string.Empty).Trim();
        var frameId = args?["frameId"]?.GetValue<int>();

        PausedSnapshot? snapshot;
        lock (_stateLock)
        {
            snapshot = _pausedSnapshot;
        }

        if (snapshot == null)
        {
            SendErrorResponse(requestSeq, "evaluate", "调试器当前未处于暂停状态。");
            return;
        }

        var frame = frameId.HasValue
            ? snapshot.Frames.FirstOrDefault(f => f.FrameId == frameId.Value) ?? snapshot.Frames.FirstOrDefault()
            : snapshot.Frames.FirstOrDefault();

        IDebugVariableProvider provider = GetInterpreterManagerForFrame(frameId) is { } interpreterManager
            ? new LangValueDebugVariableProvider(interpreterManager)
            : new DictionaryDebugVariableProvider(frame?.Locals ?? EmptyVariables, snapshot.Globals);
        if (!DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out var value, out var error))
        {
            SendErrorResponse(requestSeq, "evaluate", error ?? $"无法求值表达式: {expression}");
            return;
        }

        var childRef = AllocateReferenceIfComposite(value, snapshot);
        SendSuccessResponse(requestSeq, "evaluate", new JsonObject
        {
            ["result"] = FormatValue(value),
            ["type"] = GetValueTypeName(value),
            ["variablesReference"] = childRef
        });
    }

    private void HandleContinue(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "continue", new JsonObject
        {
            ["allThreadsContinued"] = true
        });

        lock (_stateLock)
        {
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.None);
            }
            else
            {
                _debugger?.Continue();
            }

            _resumeGate.Set();
        }
    }

    private void HandleNext(int requestSeq)
    {
        SendSuccessResponse(requestSeq, "next", new JsonObject());

        lock (_stateLock)
        {
            var originLine = _pausedTopLine > 0 ? _pausedTopLine : (int?)null;
            _pausedSnapshot = null;
            if (_executionMode == "interpreter")
            {
                _interpreterHook?.RequestStep(InterpreterStepKind.Over);
            }
            else
            {
                _debugger?.StepOver(originLine);
            }

            _resumeGate.Set();
        }
    }
}
