using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 被导入模块的函数体读取本模块顶层变量的跨模式契约（Todo：模块命名空间隔离与提升顺序 m3）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>模块函数体可以读取本模块的顶层变量，普通导入、选择性导入与模块别名导入结果一致。</item>
/// <item>模块顶层变量在导入方按裸名可见；两个模块的同名函数/变量经各自的别名访问时互不串味。</item>
/// <item>选择性导入缺失符号报 <c>IMPORT_ERROR</c>（IL 在编译期抛出，解释器/VM 在导入时抛出）。</item>
/// </list>
/// 说明：模块函数在独立 <c>DynamicMethod</c> 中执行，IL 只能经全局槽位访问模块顶层变量。
/// 批次 41 在内联模块前按模块补齐全局槽位，并让别名成员快照覆盖这些槽位；
/// 批次 44 把这些槽位按「模块 + 变量名」隔离，并让 VM 模块函数写回落在模块存储上。
/// </remarks>
public class ModuleTopLevelVariableCrossModeTests
{
    private const string CounterModule = """
        count <- 41

        func bump() -> int {
            return count + 1
        }
        """;

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string Normalize(string output) => string.Join('\n', output.Split('\n')
        .Where(line => !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

    private static T InWorkspace<T>(
        string mainCode,
        (string Name, string Code)[] files,
        Func<string, string, T> action)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-module-topvar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var (name, code) in files)
            {
                File.WriteAllText(Path.Combine(tempDir, name), code);
            }

            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);
            return action(mainPath, tempDir);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string RunInterpreter(string mainCode, string mainPath)
    {
        var interp = new LangInterpreter();
        return Capture(() => interp.Build(mainCode, mainPath).Run(interp.Manager));
    }

    private static string RunIl(string mainCode, string mainPath)
    {
        var ilInterp = new LangInterpreter();
        return Normalize(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(mainCode, mainPath), mainPath, ilInterp)()));
    }

    private static string RunVm(string mainCode, string mainPath, string tempDir)
    {
        var vmInterp = new LangInterpreter();
        return Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(
                    new BytecodeCompiler().Compile(vmInterp.Build(mainCode, mainPath)), baseDirectory: tempDir)
                .Execute());
    }

    private static (string Interpreter, string Il, string Vm) RunAllModes(
        string mainCode,
        params (string Name, string Code)[] files) =>
        InWorkspace(mainCode, files, (mainPath, tempDir) => (
            RunInterpreter(mainCode, mainPath),
            RunIl(mainCode, mainPath),
            RunVm(mainCode, mainPath, tempDir)));

    [Fact]
    public void ModuleFunctionReadsOwnTopLevelVariable_PlainAndAliasImport_AllModes()
    {
        const string main = """
            import "./counter.old8"
            PrintLine(bump())
            PrintLine(count)

            import "./counter.old8" as c
            PrintLine(c.bump())
            PrintLine(c.count)
            """;

        var (interpreted, il, vm) = RunAllModes(main, ("counter.old8", CounterModule));

        const string expected = "42\n41\n42\n41\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void ModuleFunctionReadsOwnTopLevelVariable_SelectiveImport_AllModes()
    {
        const string main = """
            import { bump } from "./counter.old8"
            PrintLine(bump())

            import { bump as bumpAgain } from "./counter.old8"
            PrintLine(bumpAgain())
            """;

        var (interpreted, il, vm) = RunAllModes(main, ("counter.old8", CounterModule));

        const string expected = "42\n42\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void TwoModulesSameNameMembersAndOwnVariables_ViaAlias_DoNotCrossTalk_AllModes()
    {
        const string moduleA = """
            payload <- "PA"
            onlyA <- "A-only"

            func f() -> string {
                return "A"
            }

            func readOwn() -> string {
                return onlyA
            }
            """;
        const string moduleB = """
            payload <- "PB"
            onlyB <- "B-only"

            func f() -> string {
                return "B"
            }

            func readOwn() -> string {
                return onlyB
            }
            """;
        const string main = """
            import "./twovar_a.old8" as a
            import "./twovar_b.old8" as b
            PrintLine(a.f())
            PrintLine(b.f())
            PrintLine(a.payload)
            PrintLine(b.payload)
            PrintLine(a.readOwn())
            PrintLine(b.readOwn())
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("twovar_a.old8", moduleA),
            ("twovar_b.old8", moduleB));

        const string expected = "A\nB\nPA\nPB\nA-only\nB-only\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void SameNameTopLevelVariables_AreIsolatedPerModule_AndWritesPersist_AllModes()
    {
        const string moduleA = """
            payload <- 1

            func readOwn() -> int {
                return payload
            }

            func bump() {
                payload <- payload + 1
            }
            """;
        const string moduleB = """
            payload <- 100
            """;
        const string main = """
            import "./isovar_a.old8" as a
            import "./isovar_b.old8" as b
            PrintLine(a.readOwn())
            PrintLine(b.payload)
            a.bump()
            a.bump()
            PrintLine(a.readOwn())
            PrintLine(b.payload)
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("isovar_a.old8", moduleA),
            ("isovar_b.old8", moduleB));

        // 同名顶层变量各占「模块 + 变量名」槽位：b 的 payload 不覆盖 a 的写入，
        // 模块函数写回持续生效（IL 槽位隔离 / VM 写回持久化）。
        const string expected = "1\n100\n3\n100\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void ModuleFunctionWritesTopLevelVariable_PersistAcrossCalls_AllModes()
    {
        const string counter = """
            count <- 1

            func get() -> int {
                return count
            }

            func inc() {
                count <- count + 1
            }
            """;
        const string main = """
            import "./counterw.old8" as c
            PrintLine(c.get())
            c.inc()
            PrintLine(c.get())
            c.inc()
            PrintLine(c.get())
            """;

        var (interpreted, il, vm) = RunAllModes(main, ("counterw.old8", counter));

        const string expected = "1\n2\n3\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void LaterImportWinsBareName_ButModuleOwnReadsStayIsolated_AllModes()
    {
        const string moduleA = """
            payload <- 1

            func readOwn() -> int {
                return payload
            }
            """;
        const string moduleB = """
            payload <- 100
            """;
        const string forward = """
            import "./prom_a.old8"
            PrintLine(payload)
            import "./prom_b.old8"
            PrintLine(payload)
            PrintLine(readOwn())
            """;
        const string reverse = """
            import "./prom_b.old8"
            import "./prom_a.old8"
            PrintLine(payload)
            """;
        var files = new[] { ("prom_a.old8", moduleA), ("prom_b.old8", moduleB) };

        var (fwInterpreter, fwIl, fwVm) = RunAllModes(forward, files);
        const string forwardExpected = "100\n100\n1\n";
        Assert.Equal(forwardExpected, fwInterpreter);
        Assert.Equal(forwardExpected, fwIl);
        Assert.Equal(forwardExpected, fwVm);

        var (rvInterpreter, rvIl, rvVm) = RunAllModes(reverse, files);
        const string reverseExpected = "1\n";
        Assert.Equal(reverseExpected, rvInterpreter);
        Assert.Equal(reverseExpected, rvIl);
        Assert.Equal(reverseExpected, rvVm);
    }

    [Fact]
    public void SelectiveImportMissingSymbol_ReportsImportError_AllModes()
    {
        const string main = """
            try {
                import { missingName } from "./counter.old8"
                PrintLine(missingName)
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            """;

        var files = new[] { ("counter.old8", CounterModule) };
        const string expected = "caught:IMPORT_ERROR\n";
        var interpreted = InWorkspace(main, files, (mainPath, _) => RunInterpreter(main, mainPath));
        Assert.Equal(expected, interpreted);

        var vm = InWorkspace(main, files, (mainPath, tempDir) => RunVm(main, mainPath, tempDir));
        Assert.Equal(expected, vm);

        // IL 的导入在编译期展开，缺失符号以 IMPORT_ERROR 诊断形式抛出。
        var compileError = Assert.Throws<ImportError>(() =>
            InWorkspace(main, files, (mainPath, _) => RunIl(main, mainPath)));
        Assert.Contains("missingName", compileError.Message);
    }
}
