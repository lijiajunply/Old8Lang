using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.AdvancedSemantics;

/// <summary>
/// 第四阶段 E2：显式 Result 组合、成功 null、业务失败、异常与取消/异步捕获边界。
/// </summary>
public class ResultCrossModeTests
{
    private static (string Stdout, string Stderr) Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        var originalError = TestOutput.Error;
        using var outWriter = new StringWriter();
        using var errorWriter = new StringWriter();
        TestOutput.SetOut(outWriter);
        TestOutput.SetError(errorWriter);
        try
        {
            action();
            return (
                outWriter.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim(),
                errorWriter.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
            TestOutput.SetError(originalError);
        }
    }

    private static string NormalizeIl(string stdout)
    {
        var lines = stdout.Split('\n');
        return string.Join('\n', lines
            .Where(line => !line.StartsWith("[编译信息]") && !line.StartsWith("[DEBUG]"))
            .TakeWhile(line => !line.StartsWith("------------------")))
            .Trim();
    }

    private static string NormalizeVm(string stdout) =>
        string.Join('\n', stdout.Split('\n').TakeWhile(line => !line.StartsWith("------------------"))).Trim();

    private static void AssertAllModes(string expected, string code)
    {
        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });
        Assert.Equal(expected, interpreter.Stdout);
        Assert.Empty(interpreter.Stderr);

        var il = Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(code), "stage4_result", interp)();
        });
        Assert.Equal(expected, NormalizeIl(il.Stdout));
        Assert.Empty(il.Stderr);

        var vm = Capture(() =>
        {
            var vmInterp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
            new VM(bytecode).Execute();
        });
        Assert.Equal(expected, NormalizeVm(vm.Stdout));
        Assert.Empty(vm.Stderr);
    }

    private static void AssertAllModesInWorkspace(
        string expected, string mainCode, params (string Name, string Code)[] files)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-stage4-result-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(Path.Combine(tempDir, ".git"));
        try
        {
            foreach (var (name, code) in files)
                File.WriteAllText(Path.Combine(tempDir, name), code);
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);

            var interpreter = Capture(() =>
            {
                var interp = new LangInterpreter();
                interp.Build(mainCode, mainPath).Run(interp.Manager);
            });
            Assert.Equal(expected, interpreter.Stdout);
            Assert.Empty(interpreter.Stderr);

            var il = Capture(() =>
            {
                var interp = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interp.Build(mainCode, mainPath), mainPath, interp)();
            });
            Assert.Equal(expected, NormalizeIl(il.Stdout));
            Assert.Empty(il.Stderr);

            var vm = Capture(() =>
            {
                var interp = new LangInterpreter();
                var bytecode = new BytecodeCompiler().Compile(interp.Build(mainCode, mainPath));
                new VM(bytecode, baseDirectory: tempDir).Execute();
            });
            Assert.Equal(expected, NormalizeVm(vm.Stdout));
            Assert.Empty(vm.Stderr);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private const string CombinatorCode = """
        ok <- Result<int, string>.Ok(1)
        err <- Result<int, string>.Err("bad")
        nullOk <- Result<any, string>.Ok(null)
        PrintLine("tags:" + ok.IsSuccess().ToStr() + "/" + ok.IsFailure().ToStr() + "/" + err.IsSuccess().ToStr() + "/" + err.IsFailure().ToStr())
        PrintLine("nullOk:" + nullOk.IsSuccess().ToStr() + "/" + (nullOk.GetOrNull() == null).ToStr() + "/" + nullOk.GetOrDefault(9).ToStr())
        PrintLine("get:" + ok.GetOrNull().ToStr() + "/" + (err.GetOrNull() == null).ToStr() + "/" + ok.GetOrDefault(7).ToStr() + "/" + err.GetOrDefault(7).ToStr())
        calls <- 0
        factory <- () -> {
            calls <- calls + 1
            return 9
        }
        PrintLine("else:" + err.GetOrElse(factory).ToStr() + "/" + calls.ToStr() + "/" + ok.GetOrElse(factory).ToStr() + "/" + calls.ToStr())
        mapCalls <- 0
        mappedOk <- ok.Map((x) -> {
            mapCalls <- mapCalls + 1
            return { x + 1 }
        })
        mappedErr <- err.Map((x) -> {
            mapCalls <- mapCalls + 100
            return 0
        })
        PrintLine("map:" + mappedOk.GetOrNull()[0].ToStr() + "/" + mappedErr.IsFailure().ToStr() + "/" + mapCalls.ToStr())
        try {
            ok.Map((x) -> { throw ValueError("map-fail") })
        } catch (e) { PrintLine("map-throw:" + e.Type + ":" + e.Message) }
        flatCalls <- 0
        flatOk <- ok.FlatMap((x) -> {
            flatCalls <- flatCalls + 1
            return Result<int, string>.Ok(x * 2)
        })
        flatErr <- err.FlatMap((x) -> {
            flatCalls <- flatCalls + 100
            return Result<int, string>.Ok(x)
        })
        PrintLine("flat:" + flatOk.GetOrNull().ToStr() + "/" + flatErr.IsFailure().ToStr() + "/" + flatCalls.ToStr())
        try {
            ok.FlatMap((x) -> 5)
        } catch (e) { PrintLine("flat-invalid:" + e.Type) }
        try {
            ok.FlatMap((x) -> { throw ValueError("flat-fail") })
        } catch (e) { PrintLine("flat-throw:" + e.Type + ":" + e.Message) }
        hookCount <- 0
        r1 <- ok.OnSuccess((v) -> {
            hookCount <- hookCount + v
        })
        _ <- err.OnSuccess((v) -> {
            hookCount <- hookCount + 100
        })
        r2 <- err.OnFailure((e) -> {
            hookCount <- hookCount + 5
        })
        _ <- ok.OnFailure((e) -> {
            hookCount <- hookCount + 50
        })
        PrintLine("hooks:" + hookCount.ToStr() + "/" + (r1 == ok).ToStr() + "/" + (r2 == err).ToStr())
        try {
            err.OnFailure((e) -> { throw ValueError("hook-fail") })
        } catch (e) { PrintLine("hook-throw:" + e.Type + ":" + e.Message) }
        PrintLine("throw-ok:" + ok.GetOrThrow().ToStr())
        try { err.GetOrThrow() } catch (e) { PrintLine("throw:" + e.Type + ":" + e.Message) }
        errObj <- Result<int, any>.Err(ValueError("orig"))
        try { errObj.GetOrThrow() } catch (e) { PrintLine("throw-lang:" + e.Type + ":" + e.Message) }
        """;

    [Fact]
    public void ExplicitResultCombinators_NullAndSingleCallback_AllModes()
    {
        const string expected = """
            tags:true/false/false/true
            nullOk:true/true/null
            get:1/true/1/7
            else:9/1/1/1
            map:2/true/1
            map-throw:ValueError:map-fail
            flat:2/true/1
            flat-invalid:TypeError
            flat-throw:ValueError:flat-fail
            hooks:6/true/true
            hook-throw:ValueError:hook-fail
            throw-ok:1
            throw:RuntimeError:bad
            throw-lang:ValueError:orig
            """;
        AssertAllModes(expected, CombinatorCode);
    }

    [Fact]
    public void CaptureAndCaptureAsync_ExceptionCancelAndSuccess_AllModes()
    {
        const string code = """
            capOk <- Result.Capture(() -> 42)
            capErr <- Result.Capture(() -> { throw ValueError("boom") })
            capPayload <- switch capErr {
                case Result.Ok(x) -> null
                case Result.Err(e) -> e
            }
            PrintLine("capture:" + capOk.IsSuccess().ToStr() + "/" + capOk.GetOrNull().ToStr() + "/" + capErr.IsFailure().ToStr() + "/" + capPayload.Type + ":" + capPayload.Message)
            try {
                Result.Capture(() -> { throw OperationCancelledError("cancel") })
            } catch (e) { PrintLine("capture-cancel:" + e.Type + ":" + e.Message) }
            async func okAction() -> int {
                await Task.Delay(5)
                return 21
            }
            async func errAction() -> int {
                await Task.Delay(5)
                throw ValueError("async-boom")
            }
            async func cancelAction() -> int {
                await Task.Delay(5)
                throw OperationCancelledError("async-cancel")
            }
            caOk <- await CaptureAsync(okAction)
            caErr <- await CaptureAsync(errAction)
            caPayload <- switch caErr {
                case Result.Ok(x) -> null
                case Result.Err(e) -> e
            }
            PrintLine("async-capture:" + caOk.IsSuccess().ToStr() + "/" + caOk.GetOrNull().ToStr() + "/" + caErr.IsFailure().ToStr() + "/" + caPayload.Type + ":" + caPayload.Message)
            try {
                await CaptureAsync(cancelAction)
            } catch (e) { PrintLine("async-cancel:" + e.Type + ":" + e.Message) }
            """;
        const string expected = """
            capture:true/42/true/ValueError:boom
            capture-cancel:OperationCancelledError:cancel
            async-capture:true/21/true/ValueError:async-boom
            async-cancel:OperationCancelledError:async-cancel
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void CaptureAndCaptureAsync_InternalFaultsAndRealCancellation_AllModes()
    {
        const string code = """
            class InternalError : RuntimeError { }
            try {
                Result.Capture(() -> { throw InternalError("internal-boom") })
                PrintLine("capture-internal:swallowed")
            } catch (e) {
                PrintLine("capture-internal:" + e.Type + ":" + e.Message)
            }
            async func internalAction() -> int {
                await Task.Delay(2)
                throw InternalError("async-internal")
            }
            try {
                await CaptureAsync(internalAction)
                PrintLine("async-internal:swallowed")
            } catch (e) {
                PrintLine("async-internal:" + e.Type + ":" + e.Message)
            }
            async func cancelByToken() -> int {
                cts <- CancellationTokenSource()
                cts.CancelAfter(10)
                factory <- () -> Task.Delay(500, cts.Token)
                return await Task.Retry(factory, attempts: 3, delay: 1, shouldRetry: (err) -> true, token: cts.Token)
            }
            try {
                cancelled <- await CaptureAsync(cancelByToken)
                PrintLine("capture-real-cancel:swallowed:" + cancelled.IsFailure().ToStr())
            } catch (e) {
                PrintLine("capture-real-cancel:" + e.Type)
            }
            """;
        const string expected = """
            capture-internal:InternalError:internal-boom
            async-internal:InternalError:async-internal
            capture-real-cancel:OperationCancelledError
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void FlatMapCompatibleErrorTypeAndResultIdentity_AllModes()
    {
        const string code = """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            try {
                ok.FlatMap((x) -> Result<int, int>.Err(7))
                PrintLine("badE:accepted")
            } catch (e) {
                PrintLine("badE:" + typeof(e).Name + ":" + e.Message)
            }
            anyOut <- ok.FlatMap((x) -> Result<string, any>.Ok("any-out"))
            PrintLine("anyOut:" + anyOut.GetOrNull() + ":" + (anyOut == Result<string, any>.Ok("any-out")).ToStr())
            anySrc <- Result<int, any>.Ok(3)
            anyFlat <- anySrc.FlatMap((x) -> Result<int, int>.Ok(x + 1))
            PrintLine("anySrc:" + anyFlat.GetOrNull().ToStr() + ":" + (anyFlat == Result<int, int>.Ok(4)).ToStr())
            mapped <- ok.Map((x) -> x + 1)
            PrintLine("map:" + mapped.GetOrNull().ToStr() + ":" + (mapped == Result<any, string>.Ok(2)).ToStr() + ":" + (mapped == Result<int, string>.Ok(2)).ToStr())
            mappedErr <- err.Map((x) -> x + 10)
            PrintLine("mapErrSame:" + (mappedErr == err).ToStr() + ":" + (mappedErr == Result<int, string>.Err("bad")).ToStr())
            flatOk <- ok.FlatMap((x) -> Result<string, string>.Ok("v" + x.ToStr()))
            PrintLine("flatType:" + flatOk.GetOrNull() + ":" + (flatOk == Result<string, string>.Ok("v1")).ToStr())
            flatErr <- err.FlatMap((x) -> Result<int, string>.Ok(x))
            PrintLine("flatErrSame:" + (flatErr == err).ToStr() + ":" + (flatErr == Result<int, string>.Err("bad")).ToStr())
            """;
        const string expected = """
            badE:TypeError:FlatMap callback must return Result with compatible E
            anyOut:any-out:true
            anySrc:4:true
            map:2:true:false
            mapErrSame:true:true
            flatType:v1:true
            flatErrSame:true:true
            """;
        AssertAllModes(expected, code);
    }

    [Fact]
    public void CaptureAsyncFunctionReferenceHigherOrderAndUserPreference_AllModes()
    {
        const string referenceCode = """
            async func work() -> int { return 7 }
            async func apply(fn) -> any { return await fn(work) }
            capture <- CaptureAsync
            direct <- await CaptureAsync(work)
            viaRef <- await capture(work)
            viaHigher <- await apply(CaptureAsync)
            PrintLine("ref:" + viaRef.GetOrThrow().ToStr() + ":" + viaHigher.GetOrThrow().ToStr() + ":" + direct.GetOrThrow().ToStr())
            """;
        AssertAllModes("ref:7:7:7", referenceCode);

        const string userPriorityCode = """
            async func CaptureAsync(action) -> int { return 99 }
            async func work() -> int { return 7 }
            capture <- CaptureAsync
            r <- await capture(work)
            PrintLine("user:" + r.ToStr())
            """;
        AssertAllModes("user:99", userPriorityCode);
    }

    [Fact]
    public void CaptureAsyncModuleIsolationAndSameNameBinding_AllModes()
    {
        const string builtinModule = """
            async func work() -> int { return 5 }
            async func runBuiltin() -> int {
                c <- CaptureAsync
                r <- await c(work)
                return r.GetOrThrow()
            }
            """;
        const string userModule = """
            async func CaptureAsync(action) -> int { return 88 }
            async func runUser() -> int {
                c <- CaptureAsync
                return await c(() -> 0)
            }
            """;
        const string main = """
            import "./builtin.old8" as B
            import "./user.old8" as U
            async func CaptureAsync(action) -> int { return 77 }
            async func work() -> int { return 3 }
            capture <- CaptureAsync
            r <- await capture(work)
            rb <- await B.runBuiltin()
            ru <- await U.runUser()
            PrintLine("mods:" + (r + rb + ru).ToStr())
            """;
        AssertAllModesInWorkspace("mods:170", main,
            ("builtin.old8", builtinModule), ("user.old8", userModule));
    }
}