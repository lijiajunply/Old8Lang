using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 模块别名成员访问按「该模块自己的导出」解析同名函数（批次 47 m4，Todo 1585）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item><c>import "m" as a</c> 后 <c>a.f(...)</c> 必须落到 m 自己导出的 f，
/// 不能因为后导入模块也导出 f 就串到后者的实现。</item>
/// <item>两个模块的 f 参数类型不同（object / int）时，按该模块导出的重载选型，
/// 不能按实参类型去全局同名符号里找。</item>
/// <item>「裸名后导入覆盖」的既有契约不变：别名访问不受覆盖影响。</item>
/// </list>
/// </remarks>
public class ModuleAliasSameNameFunctionCrossModeTests
{
    private const string FunctionModuleA = """
        func f() -> string {
            return "A"
        }
        """;

    private const string FunctionModuleB = """
        func f() -> string {
            return "B"
        }
        """;

    private const string ObjectParamModule = """
        func f(x: object) -> string {
            return "A"
        }
        """;

    private const string IntParamModule = """
        func f(x: int) -> string {
            return "B"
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

    private static (string Interpreter, string Il, string Vm) RunAllModes(
        string mainCode,
        params (string Name, string Code)[] files)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-alias-samefn-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var (name, code) in files)
            {
                File.WriteAllText(Path.Combine(tempDir, name), code);
            }

            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);

            var interpreter = new LangInterpreter();
            var interpreted = Capture(() => interpreter.Build(mainCode, mainPath).Run(interpreter.Manager));

            var ilInterpreter = new LangInterpreter();
            var il = Normalize(Capture(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(mainCode, mainPath), mainPath, ilInterpreter)()));

            var vmInterpreter = new LangInterpreter();
            var vm = Capture(() =>
                new Old8Lang.Bytecode.VM.VirtualMachine(
                        new BytecodeCompiler().Compile(vmInterpreter.Build(mainCode, mainPath)), baseDirectory: tempDir)
                    .Execute());

            return (interpreted, il, vm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SameNameFunctionsSameSignature_ResolvePerAlias_AllModes()
    {
        const string main = """
            import "./same_a.old8" as a
            import "./same_b.old8" as b
            PrintLine(a.f())
            PrintLine(b.f())
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("same_a.old8", FunctionModuleA),
            ("same_b.old8", FunctionModuleB));

        const string expected = "A\nB\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void SameNameFunctionsDifferentParameterTypes_DoNotCrossTalk_AllModes()
    {
        // a 的 f 形参是 object、b 的 f 形参是 int：a.f(1) 的精确键 f$Int32 不在 a 的导出里，
        // IL 曾因此退回全局同名符号、拿到 b 的实现（输出 B）。
        const string main = """
            import "./mix_a.old8" as a
            import "./mix_b.old8" as b
            PrintLine(a.f(1))
            PrintLine(b.f(1))
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("mix_a.old8", ObjectParamModule),
            ("mix_b.old8", IntParamModule));

        const string expected = "A\nB\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void AliasMemberAndLocalFunctionWithSameName_KeepSeparateBindings_AllModes()
    {
        // T05：别名调用与本地同名函数互不覆盖；本地函数声明在导入前后都应保留本地调用。
        const string importFirst = """
            import "./same_a.old8" as a
            func f() -> string {
                return "LOCAL"
            }
            class Caller {
                func callAlias() -> string {
                    return a.f()
                }
            }
            PrintLine(Caller().callAlias())
            PrintLine(f())
            """;
        const string localFirst = """
            func f() -> string {
                return "LOCAL"
            }
            import "./same_a.old8" as a
            class Caller {
                func callAlias() -> string {
                    return a.f()
                }
            }
            PrintLine(Caller().callAlias())
            PrintLine(f())
            """;

        foreach (var main in new[] { importFirst, localFirst })
        {
            var (interpreted, il, vm) = RunAllModes(main, ("same_a.old8", FunctionModuleA));
            Assert.Equal("A\nLOCAL\n", interpreted);
            Assert.Equal("A\nLOCAL\n", il);
            Assert.Equal("A\nLOCAL\n", vm);
        }
    }

    [Fact]
    public void AliasMemberKeepsOwnModule_AfterBothModulesImportedPlainly_AllModes()
    {
        // 两个模块先普通导入（后导入覆盖裸名），再各自别名导入：别名成员仍按模块自身导出解析。
        const string main = """
            import "./plain_a.old8"
            import "./plain_b.old8"
            import "./plain_a.old8" as a
            import "./plain_b.old8" as b
            PrintLine(a.f())
            PrintLine(b.f())
            """;

        var (interpreted, il, vm) = RunAllModes(
            main,
            ("plain_a.old8", FunctionModuleA),
            ("plain_b.old8", FunctionModuleB));

        const string expected = "A\nB\n";
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }
}
