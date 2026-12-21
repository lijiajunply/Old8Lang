using Old8Lang.AST.Expression;
using Old8Lang.Bytecode;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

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

            try
            {
                LangInterpreter? executedInterpreter = null;
                var interpreter = Capture(() =>
                {
                    var interp = new LangInterpreter();
                    executedInterpreter = interp;
                    interp.Build(mainCode, mainPath).Run(interp.Manager);
                });
                Assert.Equal(expected, interpreter);
                Assert.NotNull(executedInterpreter);
                Assert.Null(executedInterpreter.Manager.GetAny(new LangId("Let")));
                Assert.Null(executedInterpreter.Manager.GetAny(new LangId("Also")));
            }
            finally
            {
                // 会话级作用域不写进程级注册表，无需清理也不得泄漏到全局表。
            }

            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", [], null));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", [], null));

            try
            {
                LangInterpreter? ilInterpreter = null;
                var il = Capture(() =>
                {
                    var interp = new LangInterpreter();
                    ilInterpreter = interp;
                    Old8Lang.Compiler.Compiler.Compile(interp.Build(mainCode, mainPath), mainPath, interp)();
                });
                Assert.Equal(expected, NormalizeIl(il));
                Assert.NotNull(ilInterpreter);
                Assert.Null(ilInterpreter.Manager.GetAny(new LangId("Let")));
                Assert.Null(ilInterpreter.Manager.GetAny(new LangId("Also")));
            }
            finally
            {
            }

            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", [], null));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", [], null));

            var vm = Capture(() =>
            {
                var interp = new LangInterpreter();
                var bytecode = new BytecodeCompiler().Compile(interp.Build(mainCode, mainPath));
                new VM(bytecode, baseDirectory: tempDir).Execute();
            });
            Assert.Equal(expected, NormalizeVm(vm));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", [], null));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", [], null));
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
            func inc(x:int) -> int {
                return x + 1
            }
            class Own {
                func Let(f) -> string {
                    return "own"
                }
            }
            class Box {
                v <- 0
                func init(v) { this.v <- v }
            }
            count <- 0
            func mark(x) -> void {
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
            async func slow(x) -> int {
                PrintLine("slow-start:" + x.ToStr())
                await Task.Delay(10)
                PrintLine("slow-end:" + x.ToStr())
                return x + 100
            }
            t <- 4.Let(slow)
            PrintLine("after-call")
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
            func inc(x:int) -> int {
                return x + 1
            }
            PrintLine(4.Let(inc).ToStr())
            PrintLine(4.Also(inc).ToStr())
            """;

        var interpreterOutput = string.Empty;
        Assert.ThrowsAny<Exception>(() => interpreterOutput = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        }));
        Assert.DoesNotContain("5", interpreterOutput);

        var ilOutput = string.Empty;
        Assert.ThrowsAny<Exception>(() => ilOutput = Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(code), "no_import", interp)();
        }));
        Assert.DoesNotContain("5", NormalizeIl(ilOutput));

        var vmOutput = string.Empty;
        Assert.ThrowsAny<Exception>(() => vmOutput = Capture(() =>
        {
            var interp = new LangInterpreter();
            new VM(new BytecodeCompiler().Compile(interp.Build(code))).Execute();
        }));
        Assert.DoesNotContain("5", NormalizeVm(vmOutput));
    }

    [Fact]
    public void ImportedExtension_DoesNotLeakToAnotherSessionOrUnimportedScript_AllModes()
    {
        const string imported = """
            import "./ext.old8"
            PrintLine(4.Let((x) -> x + 1).ToStr())
            """;
        const string unimported = """
            func inc(x:int) -> int {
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
            var interpreterFirst = Capture(() =>
            {
                var interp = new LangInterpreter();
                interp.Build(imported, importedPath).Run(interp.Manager);
            });
            Assert.Equal(expected, interpreterFirst);

            var ilFirst = Capture(() =>
            {
                var interp = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interp.Build(imported, importedPath), importedPath, interp)();
            });
            Assert.Equal(expected, NormalizeIl(ilFirst));

            var vmFirst = Capture(() =>
            {
                var interp = new LangInterpreter();
                var bytecode = new BytecodeCompiler().Compile(interp.Build(imported, importedPath));
                new VM(bytecode, baseDirectory: tempDir).Execute();
            });
            Assert.Equal(expected, NormalizeVm(vmFirst));

            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Let", [], null));
            Assert.Null(InstanceMethodRegistry.Instance.ResolveMethod(typeof(object), "Also", [], null));

            // 新会话未导入扩展模块：三端都必须不可见（不依赖手动清理注册表）。
            var interpreterSecondOutput = string.Empty;
            Assert.ThrowsAny<Exception>(() => interpreterSecondOutput = Capture(() =>
            {
                var interp = new LangInterpreter();
                interp.Build(unimported, unimportedPath).Run(interp.Manager);
            }));
            Assert.DoesNotContain(expected, interpreterSecondOutput);

            var ilSecondOutput = string.Empty;
            Assert.ThrowsAny<Exception>(() => ilSecondOutput = Capture(() =>
            {
                var interp = new LangInterpreter();
                Old8Lang.Compiler.Compiler.Compile(interp.Build(unimported, unimportedPath), unimportedPath, interp)();
            }));
            Assert.DoesNotContain(expected, NormalizeIl(ilSecondOutput));

            var vmSecondOutput = string.Empty;
            Assert.ThrowsAny<Exception>(() => vmSecondOutput = Capture(() =>
            {
                var interp = new LangInterpreter();
                var bytecode = new BytecodeCompiler().Compile(interp.Build(unimported, unimportedPath));
                new VM(bytecode, baseDirectory: tempDir).Execute();
            }));
            Assert.DoesNotContain(expected, NormalizeVm(vmSecondOutput));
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
            func mark(x) -> void {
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
        Assert.ThrowsAny<Exception>(() => Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(unimported).Run(interp.Manager);
        }));
        Assert.ThrowsAny<Exception>(() => Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(unimported), "scope_no_import", interp)();
        }));
        Assert.ThrowsAny<Exception>(() => Capture(() =>
        {
            var interp = new LangInterpreter();
            new VM(new BytecodeCompiler().Compile(interp.Build(unimported))).Execute();
        }));
    }

    private static void AssertAllModesWithoutImport(string expected, string code)
    {
        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });
        Assert.Equal(expected, interpreter);

        var il = Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(code), "scope_official", interp)();
        });
        Assert.Equal(expected, NormalizeIl(il));

        var vm = Capture(() =>
        {
            var interp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interp.Build(code));
            new VM(bytecode).Execute();
        });
        Assert.Equal(expected, NormalizeVm(vm));
    }
}
