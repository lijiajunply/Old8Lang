using Old8Lang.Error;
using Old8Lang.AST.Expression;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.AdvancedSemantics;

/// <summary>
/// 第四阶段 E4：按需导入的 Let/Also 扩展方法组，显式回调、单次执行、安全访问与成员优先级。
/// </summary>
public class ScopeExtensionsCrossModeTests
{
    private const string ExtensionModule = """
        extension object {
            func Let(f) {
                return f(this)
            }

            func Also(f) {
                f(this)
                return this
            }
        }
        """;

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }

    private static string NormalizeIl(string output)
    {
        var lines = output.Split('\n');
        return string.Join('\n', lines
            .Where(line => !line.StartsWith("[编译信息]") && !line.StartsWith("[DEBUG]"))
            .TakeWhile(line => !line.StartsWith("------------------")))
            .Trim();
    }

    private static string NormalizeVm(string output) =>
        string.Join('\n', output.Split('\n').TakeWhile(line => !line.StartsWith("------------------"))).Trim();

    private static void AssertAllModesWithImport(string expected, string mainCode)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-stage4-ext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "ext.old8"), ExtensionModule);
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);

            {
                var interpreter = MigratedConformanceBridge.Interpreter(mainCode, mainPath).Trim();
                Assert.Equal(expected, interpreter);
                // 宿主内省：确认导入的扩展方法没有泄漏为管理器全局绑定。
                var executedManager = MigratedHostInspection.RunInterpreterWithManager(mainCode, mainPath);
                Assert.Null(executedManager.GetAny(new LangId("Let")));
                Assert.Null(executedManager.GetAny(new LangId("Also")));
            }

            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", []));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", []));

            {
                var il = MigratedConformanceBridge.Il(mainCode, mainPath);
                Assert.Equal(expected, NormalizeIl(il));
                // 宿主内省：确认 IL 编译执行没有把导入扩展注册为管理器全局绑定。
                var ilManager = MigratedHostInspection.CompileAndRunIlWithManager(mainCode, mainPath, mainPath);
                Assert.Null(ilManager.GetAny(new LangId("Let")));
                Assert.Null(ilManager.GetAny(new LangId("Also")));
            }

            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", []));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", []));

            var vm = MigratedConformanceBridge.Vm(mainCode, mainPath, tempDir);
            Assert.Equal(expected, NormalizeVm(vm));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", []));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", []));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ImportedLetAlso_ExplicitCallbacksShortCircuitAndPrecedence_AllModes()
    {
        const string main = """
            import "./ext.old8"
            func inc(x:int):int {
                return x + 1
            }
            class Own {
                func Let(f):string {
                    return "own"
                }
            }
            class Box {
                v <- 0
                func init(v) { this.v <- v }
            }
            count <- 0
            func mark(x):void {
                count <- count + 1
                PrintLine("mark:" + x.v.ToStr())
            }
            a <- 4.Let((x) -> {
                PrintLine("let-callback:" + x.ToStr())
                return x * 2
            })
            PrintLine("let:" + a.ToStr())
            b <- ["x", "y"].Let((v) -> v.Join("-"))
            PrintLine("joined:" + b)
            c <- Box(1)
            d <- c.Also(mark)
            PrintLine("also:" + (c == d).ToStr() + "/" + count.ToStr() + "/" + d.v.ToStr())
            nullCount <- 0
            n <- null
            safe <- n?.Let((x) -> {
                nullCount <- nullCount + 1
                return x
            })
            PrintLine("safe:" + (safe == null).ToStr() + "/" + nullCount.ToStr())
            ownCalls <- 0
            own <- Own().Let((x) -> {
                ownCalls <- ownCalls + 1
                return "cb"
            })
            PrintLine("own:" + own + "/" + ownCalls.ToStr())
            q <- from x in {1, 2, 3} let square <- x * x where square > 4 select square
            PrintLine("linq:" + q.ToStr())
            gate <- TaskCompletionSource()
            async func slow(x):int {
                PrintLine("slow-start:" + x.ToStr())
                await gate.Task
                PrintLine("slow-end:" + x.ToStr())
                return x + 100
            }
            t <- 4.Let(slow)
            PrintLine("after-call")
            gate.SetResult(1)
            r <- await t
            PrintLine("awaited:" + r.ToStr())
            """;
        const string expected = """
            let-callback:4
            let:8
            joined:x-y
            mark:1
            also:true/1/1
            safe:true/0
            own:own/0
            linq:[9]
            slow-start:4
            after-call
            slow-end:4
            awaited:104
            """;
        AssertAllModesWithImport(expected, main);
    }

    [Fact]
    public void WithoutImport_LetAndAlsoAreUnavailable_AllModes()
    {
        const string code = """
            func inc(x:int):int {
                return x + 1
            }
            PrintLine(4.Let(inc).ToStr())
            PrintLine(4.Also(inc).ToStr())
            """;

        var interpreter = MigratedConformanceBridge.RunOutcome(ExecutionMode.Interpreter, code);
        Assert.NotNull(interpreter.Error);
        Assert.DoesNotContain("5", interpreter.Output.Trim());

        var il = MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, code, "no_import");
        Assert.NotNull(il.Error);
        Assert.DoesNotContain("5", NormalizeIl(il.Output));

        var vm = MigratedConformanceBridge.RunOutcome(ExecutionMode.Vm, code);
        Assert.NotNull(vm.Error);
        Assert.DoesNotContain("5", NormalizeVm(vm.Output));
    }

    [Fact]
    public void ImportedExtension_DoesNotLeakToAnotherSessionOrUnimportedScript_AllModes()
    {
        const string imported = """
            import "./ext.old8"
            PrintLine(4.Let((x) -> x + 1).ToStr())
            """;
        const string unimported = """
            func inc(x:int):int {
                return x + 1
            }
            PrintLine(4.Let(inc).ToStr())
            """;
        const string expected = "5";

        var tempDir = Path.Combine(Path.GetTempPath(), "o8-stage4-ext-iso-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "ext.old8"), ExtensionModule);
            var importedPath = Path.Combine(tempDir, "imported.old8");
            File.WriteAllText(importedPath, imported);
            var unimportedPath = Path.Combine(tempDir, "unimported.old8");
            File.WriteAllText(unimportedPath, unimported);

            // 同一进程内先执行导入扩展的脚本（解释/IL/VM 各一次）。
            var interpreterFirst = MigratedConformanceBridge.Interpreter(imported, importedPath).Trim();
            Assert.Equal(expected, interpreterFirst);

            var ilFirst = MigratedConformanceBridge.Il(imported, importedPath);
            Assert.Equal(expected, NormalizeIl(ilFirst));

            var vmFirst = MigratedConformanceBridge.Vm(imported, importedPath, tempDir);
            Assert.Equal(expected, NormalizeVm(vmFirst));

            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", []));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", []));

            // 新会话未导入扩展模块：三端都必须不可见（不依赖手动清理注册表）。
            var interpreterSecond = MigratedConformanceBridge.RunOutcome(
                ExecutionMode.Interpreter, unimported, unimportedPath);
            Assert.NotNull(interpreterSecond.Error);
            Assert.DoesNotContain(expected, interpreterSecond.Output.Trim());

            var ilSecond = MigratedConformanceBridge.RunOutcome(
                ExecutionMode.Il, unimported, unimportedPath);
            Assert.NotNull(ilSecond.Error);
            Assert.DoesNotContain(expected, NormalizeIl(ilSecond.Output));

            var vmSecond = MigratedConformanceBridge.RunOutcome(
                ExecutionMode.Vm, unimported, unimportedPath, tempDir);
            Assert.NotNull(vmSecond.Error);
            Assert.DoesNotContain(expected, NormalizeVm(vmSecond.Output));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void OfficialScopeModule_OnDemandImport_AllModes()
    {
        const string code = """
            import "Scope"
            class Box {
                v <- 0
                func init(v) { this.v <- v }
            }
            calls <- 0
            func mark(x):void {
                calls <- calls + 1
            }
            PrintLine("let:" + 4.Let((x) -> x * 2).ToStr())
            b <- Box(3)
            c <- b.Also(mark)
            PrintLine("also:" + (b == c).ToStr() + "/" + calls.ToStr())
            n <- null
            PrintLine("safe:" + (n?.Let((x) -> x) == null).ToStr())
            """;
        const string expected = """
            let:8
            also:true/1
            safe:true
            """;
        AssertAllModesWithoutImport(expected, code);

        var unimported = """
            PrintLine(4.Let((x) -> x + 1).ToStr())
            """;
        var interpreterError = Assert.Throws<AttributeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, unimported));
        Assert.Contains("Let", interpreterError.Message);
        var ilError = MigratedConformanceBridge.AssertThrowsUnwrapped<AttributeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, unimported, "scope_no_import"));
        Assert.Contains("Let", ilError.Message);
        var vmError = Assert.Throws<AttributeError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, unimported));
        Assert.Contains("Let", vmError.Message);
    }

    private static void AssertAllModesWithoutImport(string expected, string code) =>
        Assert.Equal(expected, MigratedConformanceBridge.VerifyAllModesAgree(code).Trim());
}
