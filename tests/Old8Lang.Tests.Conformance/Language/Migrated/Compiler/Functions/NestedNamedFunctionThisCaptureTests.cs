using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Functions;

/// <summary>
/// 类方法体内声明的嵌套具名函数（词法捕获 <c>this</c>）。
///
/// 回归缺陷：IL 模式下嵌套具名函数被编译成独立 <c>DynamicMethod</c>，其模块与
/// 类方法所在的动态程序集模块不同。类方法调用它时 <c>ILGenerator.Emit(Call, ...)</c>
/// 会抛 <c>InvalidOperationException: Unable to import a global method or field from a
/// different module</c>（栈内 <c>RuntimeModuleBuilder.GetMethodTokenInternal</c>）。
/// 修复后与方法内 lambda 一致：按闭包编译、捕获 <c>this</c> 并经局部委托调用。
/// 用例同时覆盖解释器 / 内存 IL / 虚拟机三模式一致，以及持久化 DLL 路径。
/// </summary>
public class NestedNamedFunctionThisCaptureTests
{
    private static int RunInterpreterInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
        return Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("result"))).Value;
    }

    private static int RunIlInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code), "nested_named_this_test.old8", interpreter);
        action();
        return Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("result"))).Value;
    }

    private static int RunVmInt(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));
        var vm = new Bytecode.VM.VirtualMachine(bytecode);
        vm.Execute();
        return Convert.ToInt32(vm.GetGlobalVariable("result"));
    }

    public static IEnumerable<object[]> NestedNamedFunctionCases()
    {
        // 1. 嵌套具名函数读取 this 字段
        yield return
        [
            """
            class Counter {
                value <- 5
                func run() -> int {
                    func inner(x: int) -> int {
                        return x + this.value
                    }
                    return inner(2)
                }
            }
            result <- Counter().run()
            """,
            7
        ];

        // 2. 嵌套具名函数调用 this 的实例方法
        yield return
        [
            """
            class Counter {
                value <- 5
                func bump(n: int) -> int {
                    return this.value + n
                }
                func run() -> int {
                    func inner(x: int) -> int {
                        return this.bump(x)
                    }
                    return inner(2) * 10
                }
            }
            result <- Counter().run()
            """,
            70
        ];

        // 3. 嵌套两层具名函数，每层都读取同一实例的 this 字段
        yield return
        [
            """
            class Counter {
                value <- 10
                func run() -> int {
                    func outer(a: int) -> int {
                        func inner(b: int) -> int {
                            return this.value + a + b
                        }
                        return inner(2) + this.value
                    }
                    return outer(1)
                }
            }
            result <- Counter().run()
            """,
            23
        ];

        // 4. 嵌套具名函数写回 this 字段，两次调用共享同一实例
        yield return
        [
            """
            class Counter {
                value <- 5
                func run() -> int {
                    func add(n: int) -> int {
                        this.value <- this.value + n
                        return this.value
                    }
                    first <- add(2)
                    second <- add(3)
                    return first * 100 + second * 10 + this.value
                }
            }
            result <- Counter().run()
            """,
            810
        ];

        // 5. 不引用 this 的嵌套具名函数：跨模块调用点同样不能直调 DynamicMethod
        yield return
        [
            """
            class Counter {
                func run() -> int {
                    func twice(n: int) -> int {
                        return n * 2
                    }
                    return twice(21)
                }
            }
            result <- Counter().run()
            """,
            42
        ];

        // 6. lambda 体内声明的嵌套具名函数同样词法捕获 this
        yield return
        [
            """
            class Counter {
                value <- 4
                func run() -> int {
                    f <- () -> {
                        func inner(x: int) -> int {
                            return this.value + x
                        }
                        return inner(1)
                    }
                    return f()
                }
            }
            result <- Counter().run()
            """,
            5
        ];
    }

    [Theory]
    [MemberData(nameof(NestedNamedFunctionCases))]
    public void NestedNamedFunctionInClassMethod_MatchesAcrossInterpreterIlAndVm(string code, int expected)
    {
        Assert.Equal(expected, RunInterpreterInt(code));
        Assert.Equal(expected, RunIlInt(code));
        Assert.Equal(expected, RunVmInt(code));
    }

    [Fact]
    public void NestedNamedFunctionThisCapture_PersistedDllRuns()
    {
        const string code = """
            class Counter {
                value <- 5
                func run() -> int {
                    func inner(x: int) -> int {
                        return x + this.value
                    }
                    return inner(2)
                }
            }
            PrintLine(Counter().run())
            """;

        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_nested_this_dll_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dllPath = Path.Combine(tempDir, "NestedThis.dll");
            var host = new Old8HostBuilder().Build();
            var interpreter = host.CreateInterpreter();
            var result = PersistedIlCompiler.CompileToDll(
                code,
                new DllCompilationOptions
                {
                    OutputPath = dllPath,
                    OutputKind = DllOutputKind.ConsoleApplication,
                    GenerateRuntimeConfig = false,
                    GenerateDepsJson = false,
                    CopyRuntimeDependencies = true
                },
                interpreter);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.True(File.Exists(dllPath));

            var alc = new System.Runtime.Loader.AssemblyLoadContext(
                $"NestedThis-{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                var assembly = alc.LoadFromAssemblyPath(dllPath);
                var output = new StringWriter();
                var originalOutput = TestOutput.Out;
                try
                {
                    TestOutput.SetOut(output);
                    assembly.EntryPoint!.Invoke(
                        null,
                        assembly.EntryPoint.GetParameters().Length == 0 ? null : [Array.Empty<string>()]);
                }
                finally
                {
                    TestOutput.SetOut(originalOutput);
                }

                Assert.Equal("7", output.ToString().Trim());
            }
            finally
            {
                alc.Unload();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            }
        }
    }
}
