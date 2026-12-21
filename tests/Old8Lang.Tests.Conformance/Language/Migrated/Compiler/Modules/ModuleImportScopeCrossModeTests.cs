using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 文件模块导入的符号作用域跨模式契约（Todo：模块导入后全局变量作用域不一致）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>普通 <c>import "./mod.old8"</c> 把模块导出（函数、类、常量、顶层变量）提升到导入方作用域；
/// 多次导入同名顶层变量按导入顺序后者覆盖。</item>
/// <item>选择性导入 <c>import { name as alias }</c> 按导入时的值复制到 <c>alias</c>，
/// 后续同名覆盖不影响已导入的别名。</item>
/// <item>模块别名 <c>import "./mod.old8" as m</c> 的成员（<c>m.f()</c>、<c>m.value</c>）
/// 始终按该模块自己的快照解析，不同模块的同名导出互不串扰。</item>
/// </list>
/// 已知模式差异：模块函数体内读取本模块顶层变量在 IL 曾因 <c>GlobalVariableAnalysis</c>
/// 不进入被内联的模块而编译失败；批次 41 已按模块补齐全局槽位，
/// 覆盖见 <see cref="ModuleTopLevelVariableCrossModeTests"/>。本文件里的模块函数仍只使用形参。
/// </remarks>
public class ModuleImportScopeCrossModeTests
{
    private const string ScopeHelperModule = """
        helpValue <- 21

        func helpDouble(x) -> int {
            return x * 2
        }

        class Helper {
            func label() -> string {
                return "helper"
            }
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
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-import-scope-" + Guid.NewGuid().ToString("N"));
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

    private static string RunVm(string mainCode, string mainPath, string tempDir)
    {
        var vmInterp = new LangInterpreter();
        return Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(
                    new BytecodeCompiler().Compile(vmInterp.Build(mainCode, mainPath)), baseDirectory: tempDir)
                .Execute());
    }

    private static string RunIl(string mainCode, string mainPath)
    {
        var ilInterp = new LangInterpreter();
        return Normalize(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(mainCode, mainPath), mainPath, ilInterp)()));
    }

    private static (string Interpreter, string Il, string Vm) RunAllModes(
        string mainCode,
        params (string Name, string Code)[] files) =>
        InWorkspace(mainCode, files, (mainPath, tempDir) => (
            RunInterpreter(mainCode, mainPath),
            RunIl(mainCode, mainPath),
            RunVm(mainCode, mainPath, tempDir)));

    [Fact]
    public void PlainImport_HoistsModuleTopLevelVariables_AllModes()
    {
        const string main = """
            import "./scope_helper.old8"
            PrintLine(helpValue.ToStr())
            PrintLine(helpDouble(21).ToStr())
            h <- Helper()
            PrintLine(h.label())
            """;

        var (interpreted, il, vm) = RunAllModes(main, ("scope_helper.old8", ScopeHelperModule));

        const string expected = "21\n42\nhelper\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void SelectiveImport_BindsValueCopyAndAlias_AllModes()
    {
        const string main = """
            import { helpValue } from "./scope_helper.old8"
            PrintLine(helpValue.ToStr())
            import { helpDouble as hd } from "./scope_helper.old8"
            PrintLine(hd(4).ToStr())
            """;

        var (interpreted, il, vm) = RunAllModes(main, ("scope_helper.old8", ScopeHelperModule));

        const string expected = "21\n8\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void PlainImports_LaterSameNameVariableWins_AllModes()
    {
        const string moduleA = """
            tag <- "A"
            """;
        const string moduleB = """
            tag <- "B"
            """;
        const string main = """
            import "./tag_a.old8"
            import "./tag_b.old8"
            PrintLine(tag)
            import "./tag_a.old8" as xa
            import "./tag_b.old8" as xb
            PrintLine(xa.tag)
            PrintLine(xb.tag)
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("tag_a.old8", moduleA),
            ("tag_b.old8", moduleB));

        const string expected = "B\nA\nB\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void ModuleAlias_SameNameMembersStayInOwnModule_AllModes()
    {
        const string moduleA = """
            payload <- 10

            func f() -> int {
                return 10
            }
            """;
        const string moduleB = """
            payload <- 20

            func f() -> int {
                return 20
            }
            """;
        const string main = """
            import "./alias_a.old8" as a
            import "./alias_b.old8" as b
            PrintLine(a.f().ToStr())
            PrintLine(b.f().ToStr())
            PrintLine(a.payload.ToStr())
            PrintLine(b.payload.ToStr())
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("alias_a.old8", moduleA),
            ("alias_b.old8", moduleB));

        // IL 曾把 a/b 的成员都展开到导入方同名符号，导致 a.f()/b.f()、a.payload/b.payload 全取后者。
        const string expected = "10\n20\n10\n20\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void SelectiveImport_MissingName_IsCatchableImportError_InterpreterAndVm()
    {
        const string main = """
            try {
                import { missingName } from "./scope_helper.old8"
                PrintLine(missingName.ToStr())
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            """;

        const string expected = "caught:IMPORT_ERROR\n";
        var files = new[] { ("scope_helper.old8", ScopeHelperModule) };
        var interpreted = InWorkspace(main, files, (mainPath, _) => RunInterpreter(main, mainPath));
        var vm = InWorkspace(main, files, (mainPath, tempDir) => RunVm(main, mainPath, tempDir));

        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, vm);

        // IL 对未声明的导入符号是编译期诊断（错误码与解释器/VM 同为 IMPORT_ERROR）。
        var compileError = Assert.Throws<ImportError>(() =>
            InWorkspace(main, files, (mainPath, _) => RunIl(main, mainPath)));
        Assert.Contains("missingName", compileError.Message);
    }

    [Fact]
    public void StandardLibraryImport_StillResolvesThroughNamespace_AllModes()
    {
        const string main = """
            import "Math"
            PrintLine(Math.Sqrt(16).ToStr())
            import "Math" as m
            PrintLine(m.Sqrt(25).ToStr())
            """;

        var (interpreted, il, vm) = RunAllModes(main);

        const string expected = "4\n5\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }
}
