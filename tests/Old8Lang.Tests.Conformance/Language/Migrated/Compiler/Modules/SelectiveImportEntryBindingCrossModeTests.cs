using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// IL 选择性导入入口绑定与重赋值的跨模式契约（Todo：改名入口绑定、导入重赋值 NAME_ERROR）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>改名选择性导入的入口本地名在入口函数声明前后都可供函数读取。</item>
/// <item>入口顶层对选择性导入名的重赋值只改入口存储，后续入口函数读到新值，模块函数仍读模块存储。</item>
/// <item>函数参数遮蔽同名入口绑定；同名后导入覆盖入口存储；缺失导出在 IL 仍为编译期 IMPORT_ERROR。</item>
/// <item>选择性导入的入口槽位在顶层或函数内被跨类型重赋值（int/string/null）时保持 object 承载，不因推断收窄抛 InvalidCastException，且模块存储隔离。</item>
/// </list>
/// </remarks>
public class SelectiveImportEntryBindingCrossModeTests
{
    private const string Module = """
        base <- 41

        func moduleBase() -> int {
            return base + 1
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
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-selective-entry-" + Guid.NewGuid().ToString("N"));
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

    private static void AssertAllModes(string expected, string mainCode, params (string Name, string Code)[] files)
    {
        var (interpreted, il, vm) = RunAllModes(mainCode, files);
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void RenamedSelectiveImport_FunctionDeclaredBeforeAndAfterImport_ReadsValue_AllModes()
    {
        const string beforeImport = """
            func readB() -> int {
                return b
            }
            import { base as b } from "./mod.old8"
            PrintLine(readB())
            """;
        const string afterImport = """
            import { base as b } from "./mod.old8"
            func readB() -> int {
                return b
            }
            PrintLine(readB())
            """;

        AssertAllModes("41\n", beforeImport, ("mod.old8", Module));
        AssertAllModes("41\n", afterImport, ("mod.old8", Module));
    }

    [Fact]
    public void SelectiveImportEntryReassignment_UpdatesEntryReadButNotModuleRead_AllModes()
    {
        const string unrenamed = """
            import { base, moduleBase } from "./mod.old8"
            func readEntry() -> int {
                return base
            }
            PrintLine(readEntry())
            base <- 7
            PrintLine(readEntry())
            PrintLine(moduleBase())
            """;
        const string renamed = """
            import { base as b, moduleBase } from "./mod.old8"
            func readEntry() -> int {
                return b
            }
            PrintLine(readEntry())
            b <- 7
            PrintLine(readEntry())
            PrintLine(moduleBase())
            """;

        AssertAllModes("41\n7\n42\n", unrenamed, ("mod.old8", Module));
        AssertAllModes("41\n7\n42\n", renamed, ("mod.old8", Module));
    }

    [Fact]
    public void RenamedSelectiveImport_FunctionParameterShadowsEntryBinding_AllModes()
    {
        const string main = """
            func readEntry() -> int {
                return b
            }
            func readParam(b:int) -> int {
                return b
            }
            import { base as b } from "./mod.old8"
            PrintLine(readEntry())
            PrintLine(readParam(5))
            """;

        AssertAllModes("41\n5\n", main, ("mod.old8", Module));
    }

    [Fact]
    public void SameNameSelectiveImport_LaterImportWinsEntryBinding_ModulesKeepOwnStore_AllModes()
    {
        const string moduleA = """
            base <- 1
            func ownA() -> int {
                return base + 10
            }
            """;
        const string moduleB = """
            base <- 2
            func ownB() -> int {
                return base + 20
            }
            """;
        const string main = """
            import { base as b, ownA } from "./mod_a.old8"
            func readEntry() -> int {
                return b
            }
            PrintLine(readEntry())
            import { base as b, ownB } from "./mod_b.old8"
            PrintLine(readEntry())
            PrintLine(ownA())
            PrintLine(ownB())
            """;

        AssertAllModes("2\n2\n11\n22\n", main,
            ("mod_a.old8", moduleA),
            ("mod_b.old8", moduleB));
    }

    [Fact]
    public void SelectiveImportEntry_TopLevelIntToDifferentTypes_AllModes()
    {
        const string intToString = """
            import { base, moduleBase } from "./mod.old8"
            func readEntry() -> object {
                return base
            }
            PrintLine(readEntry())
            base <- "changed"
            PrintLine(readEntry())
            PrintLine(moduleBase())
            """;
        const string intToNull = """
            import { base, moduleBase } from "./mod.old8"
            func readEntry() -> object {
                return base
            }
            PrintLine(readEntry())
            base <- null
            PrintLine(readEntry() ?? 99)
            PrintLine(moduleBase())
            """;

        AssertAllModes("41\nchanged\n42\n", intToString, ("mod.old8", Module));
        AssertAllModes("41\n99\n42\n", intToNull, ("mod.old8", Module));
    }

    [Fact]
    public void SelectiveImportEntry_TopLevelStringToInt_AllModes()
    {
        const string module = """
            base <- "text"
            func moduleBase() -> string {
                return base + "!"
            }
            """;
        const string main = """
            import { base, moduleBase } from "./mod.old8"
            func readEntry() -> object {
                return base
            }
            PrintLine(readEntry())
            base <- 17
            PrintLine(readEntry())
            PrintLine(moduleBase())
            """;

        AssertAllModes("text\n17\ntext!\n", main, ("mod.old8", module));
    }

    [Fact]
    public void SelectiveImportEntry_FunctionBodyCrossTypeAssignment_AllModes()
    {
        const string main = """
            import { base, moduleBase } from "./mod.old8"
            func readEntry() -> object {
                return base
            }
            func changeEntry() -> void {
                base <- "changed"
            }
            PrintLine(readEntry())
            changeEntry()
            PrintLine(readEntry())
            PrintLine(moduleBase())
            """;

        AssertAllModes("41\nchanged\n42\n", main, ("mod.old8", Module));
    }

    [Fact]
    public void SelectiveImportEntry_RenamedCrossTypeWrites_KeepModulesIsolated_AllModes()
    {
        const string moduleA = """
            base <- 1
            func ownA() -> int {
                return base + 10
            }
            """;
        const string moduleB = """
            base <- "B"
            func ownB() -> string {
                return base + "!"
            }
            """;
        const string main = """
            import { base as aBase, ownA } from "./mod_a.old8"
            import { base as bBase, ownB } from "./mod_b.old8"
            func readA() -> object {
                return aBase
            }
            func readB() -> object {
                return bBase
            }
            PrintLine(readA())
            PrintLine(readB())
            aBase <- "A2"
            bBase <- 99
            PrintLine(readA())
            PrintLine(readB())
            PrintLine(ownA())
            PrintLine(ownB())
            """;

        AssertAllModes("1\nB\nA2\n99\n11\nB!\n", main,
            ("mod_a.old8", moduleA),
            ("mod_b.old8", moduleB));
    }

    [Fact]
    public void RenamedSelectiveImportMissingExport_StillThrowsImportErrorAtIlCompile()
    {
        const string main = """
            import { missing as b } from "./mod.old8"
            func readB() -> int {
                return b
            }
            PrintLine(readB())
            """;

        var compileError = Assert.Throws<ImportError>(() =>
            InWorkspace(main, [("mod.old8", Module)], (mainPath, _) => RunIl(main, mainPath)));
        Assert.Contains("missing", compileError.Message);
        Assert.Equal(ImportError.ErrorCode, ((Old8Exception)compileError).ErrorCode);
    }
}
