using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Functions;

/// <summary>
/// VM 非常量默认参数回归：类型校验、params+命名二次打包、默认表达式捕获分析与异步默认捕获。
/// 每条用例同时覆盖真实 VM 与 VmRoundTrip。
/// </summary>
public class DefaultParameterVmRegressionTests
{
    private static string RunVmAndRoundTrip(string code, string? fileName = null, string? baseDirectory = null)
    {
        var direct = MigratedConformanceBridge.Vm(code, fileName, baseDirectory).Trim();
        var roundTrip = MigratedConformanceBridge.VmRoundTrip(code, fileName, baseDirectory).Trim();
        Assert.Equal(direct, roundTrip);
        return direct;
    }

    private static void AssertVmAndRoundTripError(
        string code, string expectedErrorCode, string? fileName = null, string? baseDirectory = null)
    {
        foreach (var mode in new[] { ExecutionMode.Vm, ExecutionMode.VmRoundTrip })
        {
            var error = Assert.ThrowsAny<Old8Exception>(() =>
                MigratedConformanceBridge.ThrowingRun(mode, code, fileName, baseDirectory));
            Assert.Equal(expectedErrorCode, error.ErrorCode);
        }
    }

    [Fact]
    public void DefaultTypeMismatch_IsRejectedForPositionalAndNamedCalls_VmAndRoundTrip()
    {
        const string ordinaryPositional = """
            func bad() { return "s" }
            func f(x:int <- bad()) { return x }
            r <- f()
            """;
        const string ordinaryNamed = """
            func bad() { return "s" }
            func f(a:int, x:int <- bad()) { return x }
            r <- f(a: 1)
            """;
        const string instancePositional = """
            class C {
                func bad() { return "s" }
                func m(x:int <- bad()) { return x }
            }
            c <- C()
            r <- c.m()
            """;
        const string instanceNamed = """
            class C {
                func bad() { return "s" }
                func m(a:int, x:int <- bad()) { return x }
            }
            c <- C()
            r <- c.m(a: 1)
            """;
        const string superPositional = """
            class Base {
                func bad() { return "s" }
                func m(x:int <- bad()) { return x }
            }
            class C : Base {
                func call() { return super.m() }
            }
            r <- C().call()
            """;
        const string superNamed = """
            class Base {
                func bad() { return "s" }
                func m(a:int, x:int <- bad()) { return x }
            }
            class C : Base {
                func call() { return super.m(a: 1) }
            }
            r <- C().call()
            """;

        foreach (var code in new[]
                 {
                     ordinaryPositional, ordinaryNamed, instancePositional, instanceNamed, superPositional, superNamed
                 })
        {
            AssertVmAndRoundTripError(code, "TYPE_ERROR");
        }
    }

    [Fact]
    public void ParamsWithNamedArgsAndOmittedNonConstantDefault_PacksParamsOnce_VmAndRoundTrip()
    {
        const string code = """
            func f(a <- 1 + 2, b <- 10, params rest:array<int>) {
                return a * 100 + b * 10 + rest.Count()
            }
            PrintLine(f(b: 20))
            """;

        Assert.Equal("500", RunVmAndRoundTrip(code));
    }

    [Fact]
    public void NestedClosureWritingOuterVariableInDefault_IsCaptured_VmAndRoundTrip()
    {
        const string code = """
            func outer() {
                x <- 0
                func inner(a <- (() -> { x <- 5; return 1 })(), b <- x) { return a * 100 + b }
                return inner()
            }
            PrintLine(outer())
            """;

        Assert.Equal("105", RunVmAndRoundTrip(code));
    }

    [Fact]
    public void MultipleDefaults_DoNotShadowOuterCapture_VmAndRoundTrip()
    {
        const string code = """
            func outer() {
                x <- 10
                func inner(a <- ((x) -> x + 1)(1), b <- x + 1) { return a * 100 + b }
                return inner()
            }
            PrintLine(outer())
            """;

        Assert.Equal("211", RunVmAndRoundTrip(code));
    }

    [Fact]
    public void NestedAsyncFunctionDefaultCapture_ResolvesOuterLocal_VmAndRoundTrip()
    {
        const string code = """
            func outer() {
                x <- 10
                async func inner(a <- x) { return a }
                return await inner()
            }
            PrintLine(outer())
            """;

        Assert.Equal("10", RunVmAndRoundTrip(code));
    }

    [Fact]
    public void ImportedModuleDefaults_ResolveInstanceStaticAndSuper_InVmAndRoundTrip()
    {
        const string module = """
            seed <- 40
            func bump() { return 2 }
            class Tool {
                func inst(a:int, x <- seed + bump()) { return x }
                static func stat(a:int, x <- seed + bump()) { return x }
            }
            class BaseM {
                func calc(a:int, x <- seed + bump()) { return x }
            }
            class MidM : BaseM {
                func runNamed() { return super.calc(a: 1) }
                func runPositional() { return super.calc(1) }
            }
            """;
        const string main = """
            import { Tool, MidM } from "./mod.old8"
            t <- Tool()
            PrintLine(t.inst(a: 1))
            PrintLine(t.inst(1))
            PrintLine(Tool.stat(a: 1))
            PrintLine(Tool.stat(1))
            m <- MidM()
            PrintLine(m.runNamed())
            PrintLine(m.runPositional())
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), "o8-default-params-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod.old8"), module);
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, main);

            Assert.Equal("42\n42\n42\n42\n42\n42",
                RunVmAndRoundTrip(main, mainPath, tempDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
