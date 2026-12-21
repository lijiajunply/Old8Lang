using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 被内联模块的函数体里通过别名调用下层模块函数的跨模式契约（批次 51）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>模块 D 以 <c>import "./mod_c" as c</c> 导入模块 C 后，D 导出的函数体里
/// <c>c.inner()</c> 可以正常调用 C 的导出函数，入口再通过 <c>d.callInner()</c> 间接触发。</item>
/// <item>同一函数体里既读 C 的模块变量（<c>c.base</c>）又调用 C 的函数（<c>c.inner()</c>）时，
/// 两部分绑定到同一份提供方模块存储。</item>
/// </list>
/// IL 把模块体内联进导入方方法，D 的函数体编译进独立 <c>DynamicMethod</c>：别名链
/// <c>c.inner()</c> 发射原生返回值却按 <c>object</c> 推断，<c>return</c> 转换处对未装箱的
/// <c>int</c> 生成 <c>object</c> 形参调用，运行期报 invalid program。
/// </remarks>
public class NestedModuleAliasFunctionCallCrossModeTests
{
    private const string InnerModule = """
        base <- 41
        func inner() -> int {
            return 7
        }
        func useBase() -> int {
            return base
        }
        """;

    private const string AliasModule = """
        import "./mod_c.old8" as c
        func callInner() -> int {
            return c.inner()
        }
        """;

    private static string Normalize(string output) => string.Join('\n', output.Split('\n')
        .Where(line => !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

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

    private static (string Interpreter, string Il, string Vm) RunAllModes(
        string mainCode,
        string aliasModule = AliasModule)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-nested-alias-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "mod_c.old8"), InnerModule);
            File.WriteAllText(Path.Combine(tempDir, "mod_d.old8"), aliasModule);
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

    private static void AssertAllModes(string expected, string mainCode, string aliasModule = AliasModule)
    {
        var (interpreted, il, vm) = RunAllModes(mainCode, aliasModule);
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void InlinedModuleFunction_CallsAliasMemberFunction_AllModes()
    {
        const string main = """
            import "./mod_d.old8" as d
            PrintLine(d.callInner())
            """;

        AssertAllModes("7\n", main);
    }

    [Fact]
    public void InlinedModuleFunction_AliasCallInsideLargerExpression_AllModes()
    {
        const string aliasModule = """
            import "./mod_c.old8" as c
            func doubled() -> int {
                return c.inner() * 2 + 1
            }
            """;
        const string main = """
            import "./mod_d.old8" as d
            PrintLine(d.doubled())
            """;

        AssertAllModes("15\n", main, aliasModule);
    }

    [Fact]
    public void InlinedModuleFunction_MixesAliasCallAndModuleVariable_AllModes()
    {
        const string aliasModule = """
            import "./mod_c.old8" as c
            func mixed() -> int {
                return c.base + c.inner()
            }
            """;
        const string main = """
            import "./mod_d.old8" as d
            PrintLine(d.mixed())
            PrintLine(d.mixed() + d.mixed())
            """;

        AssertAllModes("48\n96\n", main, aliasModule);
    }
}
