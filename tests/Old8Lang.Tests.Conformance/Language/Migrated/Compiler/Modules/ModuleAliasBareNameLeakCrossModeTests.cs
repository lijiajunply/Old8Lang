using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 别名导入与选择性导入不提升未绑定裸名的跨模式契约（批次 51/52 探针顺带发现的缺陷）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：<c>import "./mod.old8" as m</c> 只绑定别名对象；
/// <c>import { base }</c> 只提升列表内的名字，列表外与改名后的原名都不成为裸名。
/// 读取未绑定的裸名在解释器/VM 报运行期 <c>NAME_ERROR</c>，IL 按既有阶段差异在编译期报「变量未声明」。
/// 普通导入整体提升裸名，<c>m.base</c> 与 <c>{ base as b }</c> 的 <c>b</c> 仍必须可读。
/// 缺陷背景：IL 内联模块后无条件把隔离槽位复制成导入方裸名局部变量并传播槽位映射，
/// 别名导入与选择性导入因此泄漏裸名。
/// </remarks>
public class ModuleAliasBareNameLeakCrossModeTests
{
    private const string Module = """
        base <- 41
        other <- 7

        func bumpB() -> int {
            return base + 1
        }

        func hello() -> string {
            return "ok"
        }

        func greet(x: string) -> string {
            return "hi " + x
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

    private static T InWorkspace<T>(string mainCode, Func<string, string, T> action)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-alias-bare-name-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod.old8"), Module);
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
        var interpreter = new LangInterpreter();
        return Capture(() => interpreter.Build(mainCode, mainPath).Run(interpreter.Manager));
    }

    private static string RunIl(string mainCode, string mainPath)
    {
        var interpreter = new LangInterpreter();
        return Normalize(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(mainCode, mainPath), mainPath, interpreter)()));
    }

    private static string RunVm(string mainCode, string mainPath, string tempDir)
    {
        var interpreter = new LangInterpreter();
        return Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(
                    new BytecodeCompiler().Compile(interpreter.Build(mainCode, mainPath)), baseDirectory: tempDir)
                .Execute());
    }

    private static void AssertAllModes(string expected, string mainCode)
    {
        InWorkspace(mainCode, (mainPath, tempDir) =>
        {
            Assert.Equal(expected, RunInterpreter(mainCode, mainPath));
            Assert.Equal(expected, RunIl(mainCode, mainPath));
            Assert.Equal(expected, RunVm(mainCode, mainPath, tempDir));
            return true;
        });
    }

    private static void AssertBareNameRejected(string mainCode, string expectedName = "base")
    {
        InWorkspace<object?>(mainCode, (mainPath, tempDir) =>
        {
            var interpreterError = Assert.ThrowsAny<Old8Exception>(() => RunInterpreter(mainCode, mainPath));
            var vmError = Assert.ThrowsAny<Old8Exception>(() => RunVm(mainCode, mainPath, tempDir));
            Assert.Equal(NameError.ErrorCode, interpreterError.ErrorCode);
            Assert.Equal(NameError.ErrorCode, vmError.ErrorCode);
            Assert.Contains(expectedName, vmError.OriginalMessage);

            // IL 对未声明的名字是编译期诊断（已登记的阶段差异），不改成运行期 NAME_ERROR。
            var ilError = Assert.ThrowsAny<Exception>(() => RunIl(mainCode, mainPath));
            Assert.Contains("未声明", ilError.Message);
            Assert.Contains(expectedName, ilError.Message);
            return null;
        });
    }

    [Fact]
    public void AliasImport_DoesNotBindBareModuleVariable()
    {
        const string main = """
            import "./mod.old8" as m
            PrintLine(base)
            """;

        AssertBareNameRejected(main);
    }

    [Fact]
    public void CachedAliasImport_StillDoesNotBindBareModuleVariable()
    {
        // 第二次导入命中模块缓存，走缓存命中的传播分支；别名导入同样不能提升裸名。
        const string main = """
            import "./mod.old8" as m
            import "./mod.old8" as n
            PrintLine(base)
            """;

        AssertBareNameRejected(main);
    }

    [Fact]
    public void AliasMember_StillReadsModuleVariable_AllModes()
    {
        const string main = """
            import "./mod.old8" as m
            PrintLine(m.base)
            """;

        AssertAllModes("41\n", main);
    }

    [Fact]
    public void PlainImportThenAliasImport_KeepsPromotedBareVariable_AllModes()
    {
        // 普通导入已经提升裸名，后续别名导入命中缓存也不能把它撤掉。
        const string main = """
            import "./mod.old8"
            import "./mod.old8" as m
            PrintLine(base)
            PrintLine(m.base)
            """;

        AssertAllModes("41\n41\n", main);
    }

    [Fact]
    public void SelectiveImport_StillPromotesListedVariable_AllModes()
    {
        const string main = """
            import { base } from "./mod.old8"
            PrintLine(base)
            """;

        AssertAllModes("41\n", main);
    }

    [Fact]
    public void SelectiveImport_DoesNotPromoteUnlistedVariable()
    {
        // 列表外的 other 不提升裸名：IL 曾无条件整体提升，与解释器/VM 的 NAME_ERROR 不一致。
        const string main = """
            import { base } from "./mod.old8"
            PrintLine(other)
            """;

        AssertBareNameRejected(main, "other");
    }

    [Fact]
    public void SelectiveRenamedImport_DoesNotBindOriginalName()
    {
        // import { base as b } 只绑定 b；原名 base 仍是模块内部名字，不能泄漏成导入方裸名。
        const string main = """
            import { base as b } from "./mod.old8"
            PrintLine(base)
            """;

        AssertBareNameRejected(main);
    }

    [Fact]
    public void SelectiveRenamedImport_BindsAliasName_AllModes()
    {
        const string main = """
            import { base as b } from "./mod.old8"
            PrintLine(b)
            """;

        AssertAllModes("41\n", main);
    }
}
