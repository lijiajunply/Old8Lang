using System.Runtime.Loader;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.AdvancedSemantics;

/// <summary>
/// 第四阶段 E1/E2 持久化 IL 产物：泛型 union、ResultPrelude 注入类与捕获边界经
/// PersistedAssemblyBuilder 写入标准 DLL 后，可被宿主加载并在独立进程执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "PerformanceSmoke")]
public class PersistedIlTests
{
    private const string Source = """
        union LoadState<T> {
            Idle
            Done(value: T)
        }
        func describe(state: LoadState<string>):string {
            return switch state {
                case LoadState.Idle -> "idle"
                case LoadState.Done(x) -> "done:" + x
            }
        }
        state <- LoadState<string>.Done("ok")
        other <- LoadState<int>.Idle
        ok <- Result.Capture(() -> 21 * 2)
        bad <- Result.Capture(() -> { throw ValueError("boom") })
        mapped <- ok.Map((x) -> x + 1)
        PrintLine("state:" + describe(state) + "/" + other.ToStr())
        PrintLine("capture:" + ok.IsSuccess().ToStr() + "/" + ok.GetOrNull().ToString() + "/" + bad.IsFailure().ToStr() + "/" + mapped.GetOrNull().ToString())
        stateJson <- JsonSerialize(state)
        PrintLine(stateJson)
        PrintLine("json-roundtrip:" + (JsonDeserializeRecord(stateJson, LoadState<string>.Idle) == state).ToStr())
        try {
            x <- LoadState<string>.Done(7)
            PrintLine("genarg:ok")
        } catch e { PrintLine("genarg:" + typeof(e).Name) }
        PrintLine("STAGE4_PERSISTED_OK")
        """;

    private const string Expected = """
        state:done:ok/LoadState.Idle
        capture:true/42/true/43
        {
          "$union": "LoadState",
          "$unionId": "union:project:old8-stage4-persist:main.old8:1:0:LoadState",
          "$typeArgs": [
            "string"
          ],
          "$tag": "Done",
          "$payload": {
            "value": "ok"
          }
        }
        json-roundtrip:true
        genarg:TypeError
        STAGE4_PERSISTED_OK
        """;

    [Fact]
    public async Task UnionAndResultPrelude_PersistedDllAndProcess()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"old8_stage4_persist_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "Stage4Persist.dll");
            File.WriteAllText(Path.Combine(directory, "o8package.json"),
                "{\"name\":\"old8-stage4-persist\",\"version\":\"1.0.0\"}");
            var sourcePath = Path.Combine(directory, "main.old8");
            File.WriteAllText(sourcePath, Source);
            var result = PersistedIlCompiler.CompileToDll(Source, new DllCompilationOptions
            {
                OutputPath = path,
                OutputKind = DllOutputKind.ConsoleApplication,
                GenerateRuntimeConfig = true,
                GenerateDepsJson = true,
                CopyRuntimeDependencies = true
            }, new LangInterpreter(), sourcePath);
            Assert.True(result.Success, result.ErrorMessage);
            var verification = EcmaIlVerificationService.VerifyAssemblyBytes(File.ReadAllBytes(path));
            Assert.True(verification.IsValid, $"持久化泛型/闭包 DLL ILVerify 失败: {verification.ErrorSummary}");

            var context = new AssemblyLoadContext($"Stage4Persist-{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                var original = TestOutput.Out;
                using var writer = new StringWriter();
                TestOutput.SetOut(writer);
                try
                {
                    var entry = context.LoadFromAssemblyPath(path).EntryPoint!;
                    entry.Invoke(null, entry.GetParameters().Length == 0 ? null : [Array.Empty<string>()]);
                }
                finally
                {
                    TestOutput.SetOut(original);
                }
                Assert.Equal(Expected, writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim());
            }
            finally
            {
                context.Unload();
            }

            var start = new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            start.ArgumentList.Add(path);
            using var process = System.Diagnostics.Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("阶段 4 持久化 DLL 子进程超时");
            }
            Assert.True(process.ExitCode == 0, await stderr);
            Assert.Equal(Expected, (await stdout).Replace("\r\n", "\n").Trim());
        }
        finally
        {
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(100);
                }
            }
        }
    }
}
