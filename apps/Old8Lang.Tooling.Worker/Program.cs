using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Compiler;
using Old8Lang.Compiler.Verification;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Extern.Scripting;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Modules.Official;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tooling.Worker;

/// <summary>
/// Old8Lang 纯构建与产物分析 Worker 进程（NDJSON over stdio）。
/// 组合根装配所有后端与官方模块，严格只执行解析/编译/结构化反汇编，绝不执行用户程序入口。
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = ToolingProtocolConstants.JsonOptions;

    public static async Task<int> Main()
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = Encoding.UTF8;

        // 保留原始 stdout 专用于 NDJSON 协议帧，重定向 Console.Out 到 stderr 防止编译期日志破坏协议
        var protocolOut = Console.Out;
        Console.SetOut(Console.Error);

        // 通过组合根注册后端与官方模块
        var hostBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(hostBuilder);
        hostBuilder.UseExternProviders(ScriptingExterns.Register);
        hostBuilder.Build().InstallAsDefault();
        GlobalFunctionInitializer.EnsureInitialized();

        while (true)
        {
            var line = await Console.In.ReadLineAsync();
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            WorkerRequestEnvelope? request;
            try
            {
                request = JsonSerializer.Deserialize<WorkerRequestEnvelope>(line, JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
                await WriteResponseAsync(protocolOut, new WorkerResponseEnvelope(
                    ToolingProtocolConstants.ProtocolVersion,
                    "",
                    false,
                    $"无法解析请求信封：{ex.Message}"));
                continue;
            }

            if (request is null) continue;

            if (request.Method == ToolingProtocolConstants.WorkerShutdownMethod)
            {
                await WriteResponseAsync(protocolOut, new WorkerResponseEnvelope(
                    ToolingProtocolConstants.ProtocolVersion,
                    request.RequestId,
                    true));
                break;
            }

            var response = HandleRequest(request);
            await WriteResponseAsync(protocolOut, response);
        }

        return 0;
    }

    private static WorkerResponseEnvelope HandleRequest(WorkerRequestEnvelope request)
    {
        try
        {
            switch (request.Method)
            {
                case ToolingProtocolConstants.WorkerPingMethod:
                {
                    var ping = new WorkerPingResponseDto(
                        ToolingProtocolConstants.ProtocolVersion,
                        Environment.ProcessId,
                        ["interpreter-check", "vm-build", "vm-export-o8c", "il-build", "il-disasm"]);
                    return new WorkerResponseEnvelope(
                        ToolingProtocolConstants.ProtocolVersion,
                        request.RequestId,
                        true,
                        PayloadJson: JsonSerializer.Serialize(ping, JsonOptions));
                }

                case ToolingProtocolConstants.WorkerCancelMethod:
                    return new WorkerResponseEnvelope(
                        ToolingProtocolConstants.ProtocolVersion,
                        request.RequestId,
                        true);

                case ToolingProtocolConstants.WorkerBuildMethod:
                {
                    if (string.IsNullOrWhiteSpace(request.PayloadJson))
                    {
                        return new WorkerResponseEnvelope(
                            ToolingProtocolConstants.ProtocolVersion,
                            request.RequestId,
                            false,
                            "缺少 BuildRequestDto 负载。");
                    }

                    var buildReq = JsonSerializer.Deserialize<BuildRequestDto>(request.PayloadJson, JsonOptions)
                        ?? throw new InvalidOperationException("BuildRequestDto 反序列化失败。");
                    var result = ExecutePureBuild(buildReq);
                    return new WorkerResponseEnvelope(
                        ToolingProtocolConstants.ProtocolVersion,
                        request.RequestId,
                        true,
                        PayloadJson: JsonSerializer.Serialize(result, JsonOptions));
                }

                default:
                    return new WorkerResponseEnvelope(
                        ToolingProtocolConstants.ProtocolVersion,
                        request.RequestId,
                        false,
                        $"未知 Worker 方法：{request.Method}");
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return new WorkerResponseEnvelope(
                ToolingProtocolConstants.ProtocolVersion,
                request.RequestId,
                false,
                ex.Message);
        }
    }

    /// <summary>
    /// 纯构建入口：解析并按模式编译（VM / IL / Interpreter 静态检查），绝不调用入口程序。
    /// </summary>
    public static BuildResultDto ExecutePureBuild(BuildRequestDto request)
    {
        var buildId = Guid.NewGuid().ToString("N")[..10];
        var entryPath = Path.GetFullPath(request.EntryFilePath);
        var sourceSnapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        var diagnostics = new List<ToolingDiagnosticDto>();

        if (!File.Exists(entryPath))
        {
            return new BuildResultDto(
                ToolingProtocolConstants.ProtocolVersion,
                buildId,
                request.RequestId,
                request.InputFingerprint ?? "",
                request.Mode,
                false,
                "error",
                $"入口文件不存在：{entryPath}",
                0,
                0,
                [new ToolingDiagnosticDto("error", $"入口文件不存在：{entryPath}", entryPath)],
                sourceSnapshots);
        }

        var sourceCode = File.ReadAllText(entryPath, Encoding.UTF8);
        sourceSnapshots[entryPath] = sourceCode;

        var sw = Stopwatch.StartNew();
        double parseMs = 0;
        double compileMs = 0;

        try
        {
            var symbols = new PreprocessorSymbols(request.PreprocessorSymbols ?? []);
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(sourceCode, entryPath, symbols);
            sw.Stop();
            parseMs = sw.Elapsed.TotalMilliseconds;

            switch (request.Mode)
            {
                case ExecutionMode.Interpreter:
                    return new BuildResultDto(
                        ToolingProtocolConstants.ProtocolVersion,
                        buildId,
                        request.RequestId,
                        request.InputFingerprint ?? "",
                        ExecutionMode.Interpreter,
                        true,
                        "ok",
                        "解释模式语法解析通过（不生成 VM/IL 产物，未执行入口）。",
                        parseMs,
                        0,
                        diagnostics,
                        sourceSnapshots,
                        Capabilities: ["ast"]);

                case ExecutionMode.Vm:
                {
                    sw.Restart();
                    var compiler = new BytecodeCompiler
                    {
                        Interpreter = interpreter,
                        EnableTypeChecking = request.EnableTypeChecking,
                        EnableTypeInference = request.EnableTypeInference
                    };
                    var bytecodeFile = compiler.Compile(ast);
                    sw.Stop();
                    compileMs = sw.Elapsed.TotalMilliseconds;

                    string? exportedPath = null;
                    if (!string.IsNullOrWhiteSpace(request.ExportO8cPath))
                    {
                        var outDir = Path.GetDirectoryName(Path.GetFullPath(request.ExportO8cPath));
                        if (!string.IsNullOrWhiteSpace(outDir)) Directory.CreateDirectory(outDir);
                        bytecodeFile.SaveToFile(request.ExportO8cPath);
                        exportedPath = Path.GetFullPath(request.ExportO8cPath);
                    }

                    var vmArtifact = ProjectVmArtifact(bytecodeFile, entryPath, exportedPath);
                    return new BuildResultDto(
                        ToolingProtocolConstants.ProtocolVersion,
                        buildId,
                        request.RequestId,
                        request.InputFingerprint ?? "",
                        ExecutionMode.Vm,
                        true,
                        "ok",
                        "VM 字节码纯构建完成（未执行入口）。",
                        parseMs,
                        compileMs,
                        diagnostics,
                        sourceSnapshots,
                        VmArtifact: vmArtifact,
                        Capabilities: ["vm-bytecode", "o8c-export"]);
                }

                case ExecutionMode.Il:
                {
                    sw.Restart();
                    var debugMap = new IlDebugMap();
                    // 纯编译：绝不调用返回的 compiledAction()！
                    _ = Compiler.Compiler.Compile(ast, entryPath, interpreter, debugMap);
                    sw.Stop();
                    compileMs = sw.Elapsed.TotalMilliseconds;

                    var ilArtifact = ProjectIlArtifact(debugMap, entryPath);
                    return new BuildResultDto(
                        ToolingProtocolConstants.ProtocolVersion,
                        buildId,
                        request.RequestId,
                        request.InputFingerprint ?? "",
                        ExecutionMode.Il,
                        true,
                        "ok",
                        "IL 纯构建完成（未执行入口）。",
                        parseMs,
                        compileMs,
                        diagnostics,
                        sourceSnapshots,
                        IlArtifact: ilArtifact,
                        Capabilities: ["il-disasm", "il-export"]);
                }

                default:
                    return new BuildResultDto(
                        ToolingProtocolConstants.ProtocolVersion,
                        buildId,
                        request.RequestId,
                        request.InputFingerprint ?? "",
                        request.Mode,
                        false,
                        "unsupported",
                        $"不支持的构建模式：{request.Mode}",
                        parseMs,
                        0,
                        diagnostics,
                        sourceSnapshots);
            }
        }
        catch (Old8Exception ex)
        {
            diagnostics.Add(new ToolingDiagnosticDto(
                "error",
                ex.Message,
                ex.Position.FileName ?? entryPath,
                ex.Position.Line,
                ex.Position.Column,
                Source: "Old8Lang.Build"));

            return new BuildResultDto(
                ToolingProtocolConstants.ProtocolVersion,
                buildId,
                request.RequestId,
                request.InputFingerprint ?? "",
                request.Mode,
                false,
                "compile_error",
                ex.Message,
                parseMs,
                compileMs,
                diagnostics,
                sourceSnapshots);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            diagnostics.Add(new ToolingDiagnosticDto(
                "error",
                ex.Message,
                entryPath,
                Source: "Old8Lang.Build"));

            return new BuildResultDto(
                ToolingProtocolConstants.ProtocolVersion,
                buildId,
                request.RequestId,
                request.InputFingerprint ?? "",
                request.Mode,
                false,
                "compile_error",
                ex.Message,
                parseMs,
                compileMs,
                diagnostics,
                sourceSnapshots);
        }
    }

    private static VmArtifactSnapshotDto ProjectVmArtifact(
        BytecodeFile bytecodeFile,
        string entryPath,
        string? exportedPath)
    {
        var functions = new List<VmFunctionDto>(bytecodeFile.Functions.Count);
        int totalInstructions = 0;

        foreach (var func in bytecodeFile.Functions)
        {
            var disassembler = new Disassembler(bytecodeFile.ConstantPool, bytecodeFile.DebugInfo, showOffsets: true, showDebugInfo: true);
            var structured = disassembler.DisassembleFunctionStructured(func);
            totalInstructions += structured.Count;

            functions.Add(new VmFunctionDto(
                func.Name,
                [.. func.Parameters],
                func.LocalCount,
                func.MaxStackSize,
                func.IsAsync,
                func.IsGenerator,
                [.. structured.Select(i => new VmInstructionDto(
                    i.Index,
                    i.OpCode,
                    i.OperandDisplay,
                    i.BranchTargetIndex,
                    i.SourceFile ?? entryPath,
                    i.SourceLine,
                    i.SourceColumn,
                    i.HasSourceMapping))]));
        }

        var constants = new List<VmConstantDto>(bytecodeFile.ConstantPool.Count);
        for (int i = 0; i < bytecodeFile.ConstantPool.Count; i++)
        {
            var val = bytecodeFile.ConstantPool.GetConstant(i);
            constants.Add(new VmConstantDto(
                i,
                val?.GetType().Name ?? "null",
                val switch
                {
                    null => "null",
                    string s => $"\"{s}\"",
                    _ => val.ToString() ?? ""
                }));
        }

        var classes = bytecodeFile.Classes.Select(c => c.Name).ToArray();
        return new VmArtifactSnapshotDto(
            entryPath,
            exportedPath,
            functions,
            constants,
            [.. bytecodeFile.GlobalVariables],
            classes,
            totalInstructions);
    }

    private static IlArtifactSnapshotDto ProjectIlArtifact(IlDebugMap debugMap, string entryPath)
    {
        var allMethods = new List<MethodBase>();
        if (debugMap.Method is not null)
        {
            allMethods.Add(debugMap.Method);
        }

        foreach (var m in debugMap.CompiledMethods)
        {
            if (!allMethods.Contains(m))
            {
                allMethods.Add(m);
            }
        }

        var methodDtos = new List<IlMethodDto>(allMethods.Count);
        bool hasUnreadable = false;
        foreach (var m in allMethods)
        {
            var isEntry = ReferenceEquals(m, debugMap.Method);
            var structured = IlDisassembler.DisassembleStructured(m, debugMap, isEntry);
            if (structured.IlReadStatus != "ok")
            {
                hasUnreadable = true;
            }

            methodDtos.Add(new IlMethodDto(
                structured.Name,
                structured.DeclaringType,
                structured.Signature,
                structured.IsEntryMethod,
                structured.IsDynamicMethod,
                structured.IlReadStatus,
                structured.DiagnosticMessage,
                structured.IlByteLength,
                [.. structured.Instructions.Select(i => new IlInstructionDto(
                    i.Offset,
                    i.OffsetHex,
                    i.OpCode,
                    i.OperandDisplay,
                    i.BranchTargets,
                    i.SourceFile ?? entryPath,
                    i.SourceLine,
                    i.SourceColumn,
                    i.HasSourceMapping))]));
        }

        var notes = new List<string>
        {
            "包含本次编译会话生成的入口与已编译方法；仅在运行期按需延迟生成的方法不会触发执行。"
        };

        return new IlArtifactSnapshotDto(
            entryPath,
            debugMap.Method?.Name,
            methodDtos,
            hasUnreadable,
            notes);
    }

    private static async Task WriteResponseAsync(TextWriter writer, WorkerResponseEnvelope response)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(response, JsonOptions));
        await writer.FlushAsync();
    }
}
