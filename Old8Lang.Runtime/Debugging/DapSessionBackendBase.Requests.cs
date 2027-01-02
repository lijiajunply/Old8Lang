using System.Text.Json.Nodes;

namespace Old8Lang.Debugging;

public abstract partial class DapSessionBackendBase
{
    /// <summary>重放 launch 之前收到的断点请求而不重复发送响应。</summary>
    public void ApplyBufferedRequest(string command, JsonObject? args)
    {
        switch (command)
        {
            case "setBreakpoints":
                ApplySetBreakpoints(args);
                break;
            case "setFunctionBreakpoints":
                ApplySetFunctionBreakpoints(args);
                break;
            case "setExceptionBreakpoints":
                ApplySetExceptionBreakpoints(args);
                break;
        }
    }

    private JsonObject ApplySetExceptionBreakpoints(JsonObject? args)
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

        var caughtSupported = SupportsCaughtExceptions;
        lock (StateLock)
        {
            StopOnCaughtExceptions = caught && caughtSupported;
            StopOnUncaughtExceptions = uncaught;
        }

        OnExceptionBreakpointsChanged();
        return new JsonObject
        {
            ["breakpoints"] = new JsonArray
            {
                new JsonObject { ["verified"] = caught && caughtSupported, ["id"] = "caught" },
                new JsonObject { ["verified"] = uncaught, ["id"] = "uncaught" }
            }
        };
    }

    private void HandleSetExceptionBreakpoints(int requestSeq, JsonObject? args)
    {
        Protocol.SendSuccessResponse(requestSeq, "setExceptionBreakpoints", ApplySetExceptionBreakpoints(args));
    }

    private void HandleExceptionInfo(int requestSeq)
    {
        var description = PausedExceptionDescription ?? "未知异常";
        var typeName = PausedExceptionType ?? "object";
        Protocol.SendSuccessResponse(requestSeq, "exceptionInfo", new JsonObject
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

    private JsonObject ApplySetBreakpoints(JsonObject? args)
    {
        var sourcePath = args?["source"]?["path"]?.GetValue<string>() ?? ProgramPath ?? string.Empty;
        var normalizedPath = NormalizePath(Mapper.MapClientToServer(sourcePath));
        var requested = new List<DapBreakpointSpec>();

        if (args?["breakpoints"] is JsonArray bpArray)
        {
            foreach (var item in bpArray)
            {
                if (item is JsonObject obj && obj["line"] != null)
                {
                    var line = obj["line"]!.GetValue<int>();
                    var condition = obj["condition"]?.GetValue<string>();
                    var hitCondition = obj["hitCondition"]?.GetValue<string>();
                    var logMessage = obj["logMessage"]?.GetValue<string>();
                    requested.Add(new DapBreakpointSpec(line, condition, hitCondition, logMessage));
                }
            }
        }
        else if (args?["lines"] is JsonArray linesArray)
        {
            foreach (var item in linesArray)
            {
                if (item != null)
                {
                    requested.Add(new DapBreakpointSpec(item.GetValue<int>()));
                }
            }
        }

        lock (StateLock)
        {
            LineBreakpoints[normalizedPath] = requested;
        }

        var verifiedResults = ApplyLineBreakpointsForResponse(normalizedPath, requested);
        return new JsonObject
        {
            ["breakpoints"] = verifiedResults
        };
    }

    private void HandleSetBreakpoints(int requestSeq, JsonObject? args)
    {
        Protocol.SendSuccessResponse(requestSeq, "setBreakpoints", ApplySetBreakpoints(args));
    }

    private JsonObject ApplySetFunctionBreakpoints(JsonObject? args)
    {
        var requested = new List<DapFunctionBreakpointSpec>();
        if (args?["breakpoints"] is JsonArray bpArray)
        {
            foreach (var item in bpArray)
            {
                if (item is JsonObject obj)
                {
                    var name = obj["name"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        requested.Add(new DapFunctionBreakpointSpec(name.Trim(), obj["condition"]?.GetValue<string>()));
                    }
                }
            }
        }

        lock (StateLock)
        {
            FunctionBreakpoints.Clear();
            FunctionBreakpoints.AddRange(requested);
        }

        var responseBps = ApplyFunctionBreakpointsForResponse(requested);
        return new JsonObject
        {
            ["breakpoints"] = responseBps
        };
    }

    private void HandleSetFunctionBreakpoints(int requestSeq, JsonObject? args)
    {
        Protocol.SendSuccessResponse(requestSeq, "setFunctionBreakpoints", ApplySetFunctionBreakpoints(args));
    }

    private void HandleThreads(int requestSeq)
    {
        Protocol.SendSuccessResponse(requestSeq, "threads", new JsonObject
        {
            ["threads"] = new JsonArray
            {
                new JsonObject { ["id"] = MainThreadId, ["name"] = "Main Thread" }
            }
        });
    }

    private void HandleStackTrace(int requestSeq, JsonObject? args)
    {
        DapPausedSnapshot? snapshot;
        lock (StateLock)
        {
            snapshot = PausedSnapshot;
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
                var clientPath = Mapper.MapServerToClient(frame.SourcePath);
                var source = new JsonObject
                {
                    ["name"] = Path.GetFileName(clientPath),
                    ["path"] = clientPath
                };

                // 客户端可能拿不到远端文件，提供 sourceReference 供 source 请求拉取
                if (!string.IsNullOrWhiteSpace(clientPath) &&
                    !string.Equals(clientPath, Mapper.MapServerToClient(ProgramPath ?? string.Empty),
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

        Protocol.SendSuccessResponse(requestSeq, "stackTrace", new JsonObject
        {
            ["stackFrames"] = framesArray,
            ["totalFrames"] = totalFrames
        });
    }

    private void HandleScopes(int requestSeq, JsonObject? args)
    {
        var frameId = args?["frameId"]?.GetValue<int>() ?? 1;
        Protocol.SendSuccessResponse(requestSeq, "scopes", new JsonObject
        {
            ["scopes"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "Locals",
                    ["presentationHint"] = "locals",
                    ["variablesReference"] = frameId * 2 + 1,
                    ["expensive"] = false
                },
                new JsonObject
                {
                    ["name"] = "Globals",
                    ["variablesReference"] = frameId * 2 + 2,
                    ["expensive"] = false
                },
                new JsonObject
                {
                    ["name"] = "Memory & Runtime",
                    ["variablesReference"] = RuntimeScopeBase + frameId,
                    ["expensive"] = true
                }
            }
        });
    }

    private void HandleContinue(int requestSeq)
    {
        Protocol.SendSuccessResponse(requestSeq, "continue", new JsonObject
        {
            ["allThreadsContinued"] = true
        });

        lock (StateLock)
        {
            PausedSnapshot = null;
            OnContinue();
            ResumeGate.Set();
        }
    }

    private void HandleNext(int requestSeq)
    {
        Protocol.SendSuccessResponse(requestSeq, "next", new JsonObject());
        lock (StateLock)
        {
            var originLine = PausedTopLine > 0 ? PausedTopLine : (int?)null;
            PausedSnapshot = null;
            OnNext(originLine);
            ResumeGate.Set();
        }
    }

    private void HandleStepIn(int requestSeq)
    {
        Protocol.SendSuccessResponse(requestSeq, "stepIn", new JsonObject());
        lock (StateLock)
        {
            var originLine = PausedTopLine > 0 ? PausedTopLine : (int?)null;
            PausedSnapshot = null;
            OnStepIn(originLine);
            ResumeGate.Set();
        }
    }

    private void HandleStepOut(int requestSeq)
    {
        Protocol.SendSuccessResponse(requestSeq, "stepOut", new JsonObject());
        lock (StateLock)
        {
            PausedSnapshot = null;
            OnStepOut();
            ResumeGate.Set();
        }
    }

    private void HandlePause(int requestSeq)
    {
        Protocol.SendSuccessResponse(requestSeq, "pause", new JsonObject());
        lock (StateLock)
        {
            OnPause();
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (StateLock)
        {
            AbortRequested = true;
            ResumeGate.Set();
        }

        StopCore();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        DisposeCore();
        ResumeGate.Dispose();
        GC.SuppressFinalize(this);
    }
}
