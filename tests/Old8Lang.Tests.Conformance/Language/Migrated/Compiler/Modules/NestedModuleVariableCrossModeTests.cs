using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 嵌套导入链上模块函数读取下层模块变量的跨模式契约（批次 49 m1，Todo 批次 48 探针遗留）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>模块 A 导入模块 B 后，A 导出的函数体里可以直接读 B 的模块级变量，
/// 与 B 自己的函数读写同一份存储。</item>
/// <item>普通 <c>import "./a"</c>、别名 <c>import "./a" as a</c>、选择性
/// <c>import { f } from "./a"</c> 三种入口同形；A 内部对 B 的普通 / 选择性 / 别名导入也同形。</item>
/// <item>同模块内「函数读写本模块模块变量」的既有行为不变（防回归）。</item>
/// </list>
/// IL 把模块体内联进导入方方法：B 的变量落在 B 自己的隔离全局槽位上，A 的函数体编译进
/// 独立 <c>DynamicMethod</c>，看不到内联时建立的裸名局部槽，此前报「变量 'base' 未声明」。
/// </remarks>
public class NestedModuleVariableCrossModeTests
{
    /// <summary>最底层模块：模块级变量 + 读它的函数。</summary>
    private const string LeafModule = """
        base <- 41
        func bumpB() -> int {
            return base + 1
        }
        """;

    /// <summary>中间模块（普通导入）：导出函数分别调用下层函数与读取下层变量。</summary>
    private const string MiddleModulePlainImport = """
        import "./mod_b.old8"
        func bumpA() -> int {
            return bumpB()
        }
        func readBase() -> int {
            return base
        }
        """;

    /// <summary>中间模块（选择性导入）：直接读选择性导入进来的下层变量。</summary>
    private const string MiddleModuleSelectiveImport = """
        import { base } from "./mod_b.old8"
        func readBase() -> int {
            return base
        }
        """;

    /// <summary>中间模块（别名导入）：经别名成员访问读下层变量。</summary>
    private const string MiddleModuleAliasImport = """
        import "./mod_b.old8" as b
        func readBase() -> int {
            return b.base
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
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-nested-modvar-" + Guid.NewGuid().ToString("N"));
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

    private static void AssertAllModes(string expected, string mainCode, params (string Name, string Code)[] files)
    {
        var (interpreted, il, vm) = RunAllModes(mainCode, files);
        Assert.Equal(expected, interpreted);
        Assert.Equal(expected, il);
        Assert.Equal(expected, vm);
    }

    [Fact]
    public void PlainImport_NestedChain_AllModes()
    {
        const string main = """
            import "./mod_a.old8"
            PrintLine(bumpA())
            PrintLine(readBase())
            """;

        AssertAllModes("42\n41\n", main,
            ("mod_a.old8", MiddleModulePlainImport),
            ("mod_b.old8", LeafModule));
    }

    [Fact]
    public void AliasImport_NestedChain_AllModes()
    {
        const string main = """
            import "./mod_a.old8" as a
            PrintLine(a.bumpA())
            PrintLine(a.readBase())
            """;

        AssertAllModes("42\n41\n", main,
            ("mod_a.old8", MiddleModulePlainImport),
            ("mod_b.old8", LeafModule));
    }

    [Fact]
    public void SelectiveImport_NestedChain_AllModes()
    {
        const string main = """
            import { bumpA, readBase } from "./mod_a.old8"
            PrintLine(bumpA())
            PrintLine(readBase())
            """;

        AssertAllModes("42\n41\n", main,
            ("mod_a.old8", MiddleModulePlainImport),
            ("mod_b.old8", LeafModule));
    }

    [Fact]
    public void InnerSelectiveImport_NestedChain_AllModes()
    {
        const string main = """
            import "./mod_a.old8" as a
            PrintLine(a.readBase())
            """;

        AssertAllModes("41\n", main,
            ("mod_a.old8", MiddleModuleSelectiveImport),
            ("mod_b.old8", LeafModule));
    }

    [Fact]
    public void InnerAliasImport_NestedChain_AllModes()
    {
        const string main = """
            import "./mod_a.old8" as a
            PrintLine(a.readBase())
            """;

        AssertAllModes("41\n", main,
            ("mod_a.old8", MiddleModuleAliasImport),
            ("mod_b.old8", LeafModule));
    }

    [Fact]
    public void ThreeLevelNestedChain_AllModes()
    {
        // main -> mod_a -> mod_b -> mod_c：最底层的模块变量要穿透两层内联绑定到同一存储。
        const string middle = """
            import "./mod_c.old8"
            func readDeep() -> int {
                return deep
            }
            func bumpMid() -> int {
                return bumpC()
            }
            """;

        const string top = """
            import "./mod_b.old8"
            func readBase() -> int {
                return readDeep()
            }
            func bumpA() -> int {
                return bumpMid()
            }
            """;

        const string leaf = """
            deep <- 41
            func bumpC() -> int {
                return deep + 1
            }
            """;

        const string main = """
            import "./mod_a.old8" as a
            PrintLine(a.bumpA())
            PrintLine(a.readBase())
            """;

        AssertAllModes("42\n41\n", main,
            ("mod_a.old8", top),
            ("mod_b.old8", middle),
            ("mod_c.old8", leaf));
    }

    [Fact]
    public void SameModuleFunctionReadWrite_AllModes()
    {
        // 单模块内函数读写模块变量（批次 44 已收口），作为本次改动的防回归基线。
        const string module = """
            count <- 1
            func get() -> int {
                return count
            }
            func inc() -> void {
                count <- count + 1
            }
            """;

        const string main = """
            import "./mod_mut.old8" as m
            PrintLine(m.get())
            m.inc()
            PrintLine(m.get())
            m.inc()
            PrintLine(m.get())
            """;

        AssertAllModes("1\n2\n3\n", main, ("mod_mut.old8", module));
    }
}
