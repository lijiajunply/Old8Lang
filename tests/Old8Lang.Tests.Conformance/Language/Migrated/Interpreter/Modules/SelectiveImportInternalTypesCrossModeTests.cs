using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Modules;

/// <summary>
/// 选择性导入后模块内部依赖（内部类、原生返回值）仍可用的跨模式契约。
/// </summary>
/// <remarks>
/// 契约：选择性导入等价于「整模块已加载，然后只把指定名字绑定到导入方」。
/// 模块内部定义的类不随导出符号绑定，但导出函数体内必须仍能构造并使用它们；
/// 原生函数返回的 .NET 实例已是一个完整对象，解释器不得再按实参重新构造一次
/// （否则会以返回值的运行时类型去找构造函数并报 ARGUMENT_ERROR）。
/// </remarks>
public class SelectiveImportInternalTypesCrossModeTests
{
    private const string HelperModule = """
        class Helper {
            value <- 0

            func init(v) {
                this.value <- v
            }

            func Get() -> int {
                return this.value
            }
        }

        func UseHelper() -> int {
            h <- Helper(7)
            return h.Get()
        }

        func MakeHelper(v) -> Helper {
            return Helper(v)
        }
        """;

    private const string HelperMain = """
        import { MakeHelper, UseHelper } from "./helper.old8"
        PrintLine(UseHelper())
        PrintLine(MakeHelper(5).Get())
        """;

    private const string NativeReturnMain = """
        import { CreateInMemoryConnection, OpenConnection, GetMemoryDatabaseStatistics } from Database
        conn <- CreateInMemoryConnection("probe")
        OpenConnection(conn)
        stats <- GetMemoryDatabaseStatistics(conn)
        PrintLine("db-ok")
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

    private static T InWorkspace<T>(string mainCode, (string Name, string Code)[] files,
        Func<string, string, T> action)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-selective-types-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void SelectiveImport_ExportedFunctionUsesModuleInternalClass_AllModes()
    {
        var (interpreted, il, vm) = InWorkspace(HelperMain, [("helper.old8", HelperModule)],
            (mainPath, tempDir) => (
                RunInterpreter(HelperMain, mainPath),
                RunIl(HelperMain, mainPath),
                RunVm(HelperMain, mainPath, tempDir)));

        Assert.Equal("7\n5\n", interpreted);
        Assert.Equal(interpreted, il);
        Assert.Equal(interpreted, vm);
    }

    /// <remarks>
    /// 用仓库内自带的内存数据库模块复现「原生方法返回 .NET 实例」这条路径：
    /// 修好前解释器会把返回的 DatabaseStatistics 当成待构造类型，按 1 个实参找构造函数而报错。
    /// </remarks>
    [Fact]
    public void SelectiveImport_NativeReturnedInstanceIsNotReconstructed_AllModes()
    {
        var (interpreted, il, vm) = InWorkspace(NativeReturnMain, [],
            (mainPath, tempDir) => (
                RunInterpreter(NativeReturnMain, mainPath),
                RunIl(NativeReturnMain, mainPath),
                RunVm(NativeReturnMain, mainPath, tempDir)));

        Assert.Equal("db-ok\n", interpreted);
        Assert.Equal(interpreted, il);
        Assert.Equal(interpreted, vm);
    }
}
