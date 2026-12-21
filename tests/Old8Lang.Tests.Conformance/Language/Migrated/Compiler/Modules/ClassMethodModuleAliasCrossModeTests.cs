using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// IL 类方法内调用模块别名成员的跨模式契约（Todo：类方法体内调用 <c>别名.成员()</c>）。
/// </summary>
/// <remarks>
/// 契约（解释器 / IL / VM 三模式一致）：
/// <list type="bullet">
/// <item>类声明在别名导入前或后，类方法都能调用模块导出函数。</item>
/// <item>两个模块导出同名函数时，各自类方法按所属别名解析，不串用。</item>
/// <item>同进程连续两次 IL 编译执行使用本次编译会话的委托，不互相污染。</item>
/// <item>形参或局部变量与别名同名时，局部绑定优先，不落回模块或全局同名函数。</item>
/// <item>模块存在同名函数但没有匹配签名时报错，不退回调用全局同名函数。</item>
/// <item>静态方法调用模块别名函数、实例方法读取模块别名变量、泛型类声明在 import 前都能按别名解析。</item>
/// </list>
/// </remarks>
public class ClassMethodModuleAliasCrossModeTests
{
    private const string BumpModule = """
        base <- 41

        func bumpB() -> int {
            return base + 1
        }
        """;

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
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-class-alias-" + Guid.NewGuid().ToString("N"));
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

    private static void AssertAllModes(string expected, string mainCode, params (string Name, string Code)[] files)
    {
        InWorkspace<object?>(mainCode, files, (mainPath, tempDir) =>
        {
            Assert.Equal(expected, RunInterpreter(mainCode, mainPath));
            Assert.Equal(expected, RunIl(mainCode, mainPath));
            Assert.Equal(expected, RunVm(mainCode, mainPath, tempDir));
            return null;
        });
    }

    [Fact]
    public void ClassDeclaredBeforeAndAfterImport_CallsModuleFunction_AllModes()
    {
        const string beforeImport = """
            class Caller {
                func call() -> int {
                    return m.bumpB()
                }
            }
            import "./mod.old8" as m
            c <- Caller()
            PrintLine(c.call())
            """;
        const string afterImport = """
            import "./mod.old8" as m
            class Caller {
                func call() -> int {
                    return m.bumpB()
                }
            }
            c <- Caller()
            PrintLine(c.call())
            """;

        AssertAllModes("42\n", beforeImport, ("mod.old8", BumpModule));
        AssertAllModes("42\n", afterImport, ("mod.old8", BumpModule));
    }

    [Fact]
    public void GenericClassMethod_CallsModuleFunction_AllModes()
    {
        const string main = """
            import "./mod.old8" as m
            class Box<T> {
                func call() -> int {
                    return m.bumpB()
                }
            }
            b <- Box<int>()
            PrintLine(b.call())
            """;

        AssertAllModes("42\n", main, ("mod.old8", BumpModule));
    }

    [Fact]
    public void StaticClassMethod_CallsModuleAliasFunction_AllModes()
    {
        const string main = """
            import "./mod.old8" as m
            class Caller {
                static func call() -> int {
                    return m.bumpB()
                }
            }
            PrintLine(Caller.call())
            """;

        AssertAllModes("42\n", main, ("mod.old8", BumpModule));
    }

    [Fact]
    public void ClassMethod_ReadsModuleAliasVariable_AllModes()
    {
        const string main = """
            import "./mod.old8" as m
            class Reader {
                func read() -> int {
                    return m.base
                }
            }
            r <- Reader()
            PrintLine(r.read())
            """;

        AssertAllModes("41\n", main, ("mod.old8", BumpModule));
    }

    [Fact]
    public void GenericClassDeclaredBeforeImport_CallsModuleAliasFunction_AllModes()
    {
        const string main = """
            class Box<T> {
                func call() -> int {
                    return m.bumpB()
                }
            }
            import "./mod.old8" as m
            b <- Box<int>()
            PrintLine(b.call())
            """;

        AssertAllModes("42\n", main, ("mod.old8", BumpModule));
    }

    [Fact]
    public void SameNameFunctionsInTwoModules_ClassMethodsSelectOwnAlias_AllModes()
    {
        const string main = """
            import "./a.old8" as a
            import "./b.old8" as b
            class CallerA {
                func call() -> string {
                    return a.f()
                }
            }
            class CallerB {
                func call() -> string {
                    return b.f()
                }
            }
            ca <- CallerA()
            cb <- CallerB()
            PrintLine(ca.call())
            PrintLine(cb.call())
            """;

        AssertAllModes("A\nB\n", main,
            ("a.old8", FunctionModuleA),
            ("b.old8", FunctionModuleB));
    }

    [Fact]
    public void ConsecutiveIlCompiles_WithModuleAliasClassCalls_DoNotPollute()
    {
        InWorkspace<object?>(string.Empty, [], (_, tempDir) =>
        {
            File.WriteAllText(Path.Combine(tempDir, "a.old8"), FunctionModuleA);
            File.WriteAllText(Path.Combine(tempDir, "b.old8"), FunctionModuleB);

            const string template = """
                import "./{0}.old8" as m
                class Caller {{
                    func call() -> string {{
                        return m.f()
                    }}
                }}
                c <- Caller()
                PrintLine(c.call())
                """;
            var mainA = string.Format(template, "a");
            var mainB = string.Format(template, "b");
            var pathA = Path.Combine(tempDir, "main_a.old8");
            var pathB = Path.Combine(tempDir, "main_b.old8");
            File.WriteAllText(pathA, mainA);
            File.WriteAllText(pathB, mainB);

            Assert.Equal("A\n", RunIl(mainA, pathA));
            Assert.Equal("B\n", RunIl(mainB, pathB));
            Assert.Equal("A\n", RunIl(mainA, pathA));
            Assert.Equal("B\n", RunIl(mainB, pathB));
            return null;
        });
    }

    [Fact]
    public void ParameterAndLocalVariableNamedAlias_ShadowModuleAlias_AllModes()
    {
        const string module = """
            func tag() -> string {
                return "module"
            }
            """;
        const string main = """
            import "./mod.old8" as m
            class Box {
                func tag() -> string {
                    return "box"
                }
            }
            class Caller {
                func call(m: Box) -> string {
                    return m.tag()
                }
            }
            class LocalCaller {
                func call() -> string {
                    m <- Box()
                    return m.tag()
                }
            }
            c <- Caller()
            l <- LocalCaller()
            PrintLine(c.call(Box()))
            PrintLine(l.call())
            """;

        AssertAllModes("box\nbox\n", main, ("mod.old8", module));
    }

    [Fact]
    public void IncompatibleModuleFunctionSignature_DoesNotFallBackToGlobalFunction()
    {
        const string module = """
            func f() -> string {
                return "M"
            }
            """;
        const string main = """
            import "./mod.old8" as m
            func f(x: int, y: int) -> string {
                return "GLOBAL"
            }
            class Caller {
                func call() -> string {
                    return m.f(1, 2)
                }
            }
            c <- Caller()
            PrintLine(c.call())
            """;

        InWorkspace<object?>(main, [("mod.old8", module)], (mainPath, tempDir) =>
        {
            var interpreterError = Assert.ThrowsAny<Old8Exception>(() => RunInterpreter(main, mainPath));
            Assert.Equal(ArgumentError.ErrorCode, interpreterError.ErrorCode);

            var ilError = Assert.ThrowsAny<TypeError>(() => RunIl(main, mainPath));
            Assert.Contains("没有接受实参", ilError.Message);
            Assert.DoesNotContain("GLOBAL", ilError.Message);

            var vmError = Assert.ThrowsAny<Old8Exception>(() => RunVm(main, mainPath, tempDir));
            Assert.Equal(ArgumentError.ErrorCode, vmError.ErrorCode);
            return null;
        });
    }
}
