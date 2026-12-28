using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Compiler.Verification;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Runtime.Options;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Backends.Compiler.Persistence;

/// <summary>
/// IL 持久化 CLI DLL 编译端到端测试：
/// 覆盖 AssemblyLoadContext 独立加载执行、独立 dotnet 子进程运行、标准库调用与 C# 跨语言互操作。
/// </summary>
[Collection("Sequential")]
public class CliDllCompilationTests : IDisposable
{
    private readonly string _tempDir;

    public CliDllCompilationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_dll_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理占用
        }
    }

    private static void AssertPersistedAssemblyVerifies(string dllPath)
    {
        Assert.True(File.Exists(dllPath), $"持久化 DLL 不存在: {dllPath}");
        var verification = EcmaIlVerificationService.VerifyAssemblyBytes(File.ReadAllBytes(dllPath));
        Assert.True(verification.IsValid, $"持久化 DLL ILVerify 失败: {verification.ErrorSummary}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AwaitInConditional_ControlledCompletionPreservesBothBranches(bool asynchronousContinuations)
    {
        const string code = """
            async func fastTask(signal:object):string { await signal; return "fast" }
            async func slowTask(signal:object):string { await signal; return "slow" }
            async func choose(useFast:bool, fast:object, slow:object):string {
                // 分支内首次赋值属于块作用域（与解释器/VM 一致），先声明函数级变量再在分支里写穿。
                result <- ""
                if useFast { result <- await fastTask(fast) }
                else { result <- await slowTask(slow) }
                return result
            }
            """;
        string path = Path.Combine(_tempDir, "ConditionalAwait.dll");
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = path, OutputKind = DllOutputKind.ClassLibrary
        }, new LangInterpreter());
        Assert.True(result.Success, result.ErrorMessage);
        var context = new AssemblyLoadContext($"ConditionalAwait-{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var method = context.LoadFromAssemblyPath(path).GetType("Old8Program")!.GetMethod("choose")!;
            var options = asynchronousContinuations
                ? TaskCreationOptions.RunContinuationsAsynchronously : TaskCreationOptions.None;
            for (int i = 0; i < 100; i++)
            {
                foreach (bool useFast in new[] { true, false })
                {
                    string expected = useFast ? "fast" : "slow";
                    var fast = new TaskCompletionSource<object>(options);
                    var slow = new TaskCompletionSource<object>(options);
                    var selected = useFast ? fast : slow;
                    // 分别覆盖同步完成、明确挂起恢复，以及启动时与线程池完成竞争。
                    int completionMode = i % 3;
                    if (completionMode == 1) { selected.SetResult(expected); }
                    if (completionMode == 2)
                    {
                        ThreadPool.QueueUserWorkItem(_ => selected.SetResult(expected));
                    }
                    var task = Assert.IsAssignableFrom<Task<object>>(
                        method.Invoke(null, [useFast, fast.Task, slow.Task]));
                    if (completionMode == 0)
                    {
                        Assert.False(task.IsCompleted);
                        selected.SetResult(expected);
                    }
                    Assert.Equal(expected, await task.WaitAsync(TimeSpan.FromSeconds(10)));
                }
            }
        }
        finally { context.Unload(); }
    }

    [Fact]
    public void CompileToDll_AssemblyLoadContext_ExecutesFunctionsClassesAndClosures()
    {
        const string code = """
            counter <- 10

            func add(a: int, b: int):int {
                return a + b
            }

            func bump(delta: int):int {
                counter <- counter + delta
                return counter
            }

            func makeAdder(baseVal: int):int {
                fn <- (x: int) -> baseVal + x
                return fn(5)
            }

            func classify(n: int):string {
                return switch n {
                    case 0 -> "zero"
                    case [1~9] -> "digit"
                    default -> "other"
                }
            }

            class Point {
                public x: int <- 0
                public y: int <- 0

                public func init(px: int, py: int) {
                    this.x <- px
                    this.y <- py
                }

                public func sum():int {
                    return this.x + this.y
                }
            }
            """;

        var dllPath = Path.Combine(_tempDir, "AlcSample.dll");
        var interpreter = new LangInterpreter();
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = dllPath,
            OutputKind = DllOutputKind.ClassLibrary,
            Namespace = "SampleNs",
            EntryClassName = "SampleApi",
            CopyRuntimeDependencies = true
        }, interpreter);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(File.Exists(dllPath));
        AssertPersistedAssemblyVerifies(dllPath);
        Assert.Contains("add", result.ExportedFunctions);
        Assert.Contains("Point", result.ExportedClasses);

        var alc = new AssemblyLoadContext("Old8TestAlc", isCollectible: true);
        try
        {
            var assembly = alc.LoadFromAssemblyPath(dllPath);
            var apiType = assembly.GetType("SampleNs.SampleApi");
            Assert.NotNull(apiType);

            // 执行顶层初始化（设置 counter <- 10）
            apiType.GetMethod("Execute")!.Invoke(null, null);

            // 调用导出的静态函数
            var addResult = apiType.GetMethod("add")!.Invoke(null, [19, 23]);
            Assert.Equal(42, addResult);

            // 顶层跨函数全局变量通过静态字段读写（无 RuntimeGlobals）
            Assert.Equal(15, apiType.GetMethod("bump")!.Invoke(null, [5]));
            Assert.Equal(22, apiType.GetMethod("bump")!.Invoke(null, [7]));

            // 持久化闭包（无 CompiledDelegateRegistry）
            Assert.Equal(105, apiType.GetMethod("makeAdder")!.Invoke(null, [100]));

            // 原生 Match 表达式（无 IlMatchRegistry）
            Assert.Equal("zero", apiType.GetMethod("classify")!.Invoke(null, [0]));
            Assert.Equal("digit", apiType.GetMethod("classify")!.Invoke(null, [7]));
            Assert.Equal("other", apiType.GetMethod("classify")!.Invoke(null, [99]));

            // 实例化导出的用户类
            var pointType = assembly.GetType("Point");
            Assert.NotNull(pointType);
            var pointObj = Activator.CreateInstance(pointType);
            Assert.NotNull(pointObj);
            pointType.GetMethod("init")!.Invoke(pointObj, [3, 4]);
            var sumResult = pointType.GetMethod("sum")!.Invoke(pointObj, null);
            Assert.Equal(7, sumResult);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void CompileToDll_ExportGlobals_WritesTargetManagerAndPersistedManager()
    {
        const string code = """
            counter <- 40
            counter <- counter + 2
            """;
        var dllPath = Path.Combine(_tempDir, "ExportGlobals.dll");
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = dllPath,
            OutputKind = DllOutputKind.ClassLibrary,
            CopyRuntimeDependencies = false
        }, new LangInterpreter());
        Assert.True(result.Success, result.ErrorMessage);
        AssertPersistedAssemblyVerifies(dllPath);

        var previousManager = RuntimeGlobalWriter.CurrentManager;
        RuntimeGlobalWriter.InstallContext(null);
        var alc = new AssemblyLoadContext($"ExportGlobals-{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var assembly = alc.LoadFromAssemblyPath(dllPath);
            var programType = assembly.GetType("Old8Program")!;
            programType.GetMethod("Execute")!.Invoke(null, null);
            var persistedInterpreter = (LangInterpreter)programType
                .GetField("__persistedInterpreter", BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null)!;
            Assert.Equal(42, Assert.IsType<IntLangValue>(
                persistedInterpreter.Manager.GetValue(new LangId("counter"))).Value);

            var module = Assert.IsAssignableFrom<IOld8CompiledModule>(Activator.CreateInstance(programType));
            var target = new VariateManager();
            module.Execute(new IlExecutionContext(new LangInterpreter(), "program.old8"));
            module.ExportGlobals(target);
            Assert.Equal(42, Assert.IsType<IntLangValue>(target.GetValue(new LangId("counter"))).Value);
        }
        finally
        {
            RuntimeGlobalWriter.InstallContext(previousManager);
            alc.Unload();
        }
    }

    [Fact]
    public async Task CompileToDll_PersistedEnsureInstance_ConcurrentExportsInitializeOnce()
    {
        const string code = """
            PrintLine("init")
            func ping():int {
                return 7
            }
            """;
        var dllPath = Path.Combine(_tempDir, "PersistedConcurrentInit.dll");
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = dllPath,
            OutputKind = DllOutputKind.ClassLibrary,
            CopyRuntimeDependencies = false
        }, new LangInterpreter());
        Assert.True(result.Success, result.ErrorMessage);

        var alc = new AssemblyLoadContext($"PersistedConcurrentInit-{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var assembly = alc.LoadFromAssemblyPath(dllPath);
            var ping = assembly.GetType("Old8Program")!.GetMethod("ping")!;
            var writer = new StringWriter();
            using var outputScope = Old8Lang.ExecutionOutput.PushOut(TextWriter.Synchronized(writer));
            var tasks = Enumerable.Range(0, 16)
                .Select(_ => Task.Run(() => ping.Invoke(null, null)))
                .ToArray();
            var results = await Task.WhenAll(tasks);

            Assert.All(results, value => Assert.Equal(7, value));
            Assert.Equal("init" + Environment.NewLine, writer.ToString());
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void CompileToDll_StandaloneDotnetProcess_ExecutesAndPrintsExpectedOutput()
    {
        const string code = """
            func fib(n: int):int {
                if n <= 1 {
                    return n
                }
                return fib(n - 1) + fib(n - 2)
            }

            baseNum <- 100
            adder <- (x: int) -> baseNum + x
            PrintLine("fib(10)=" + fib(10).ToStr())
            PrintLine("closure=" + adder(23).ToStr())
            """;

        var outDir = Path.Combine(_tempDir, "standalone_app");
        var dllPath = Path.Combine(outDir, "StandaloneApp.dll");
        var interpreter = new LangInterpreter();
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = dllPath,
            OutputKind = DllOutputKind.ConsoleApplication,
            GenerateRuntimeConfig = true,
            GenerateDepsJson = true,
            CopyRuntimeDependencies = true
        }, interpreter);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(File.Exists(result.DllPath));
        Assert.True(File.Exists(result.RuntimeConfigPath!));
        Assert.True(File.Exists(result.DepsJsonPath!));

        var (exitCode, stdout, stderr) = RunDotnet($"\"{dllPath}\"", outDir);
        Assert.True(exitCode == 0, $"独立运行失败 (rc={exitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Assert.Contains("fib(10)=55", stdout);
        Assert.Contains("closure=123", stdout);
    }

    [Fact]
    public void CompileToDll_StandardLibraryCalls_WorkInStandaloneDotnetProcess()
    {
        const string code = """
            import Math

            r <- Math.Sqrt(81.0)
            PrintLine("sqrt=" + r.ToStr())
            """;

        var outDir = Path.Combine(_tempDir, "stdlib_app");
        var dllPath = Path.Combine(outDir, "StdLibApp.dll");
        var interpreter = new LangInterpreter();
        var result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
        {
            OutputPath = dllPath,
            OutputKind = DllOutputKind.ConsoleApplication,
            GenerateRuntimeConfig = true,
            GenerateDepsJson = true,
            CopyRuntimeDependencies = true
        }, interpreter);

        Assert.True(result.Success, result.ErrorMessage);

        var (exitCode, stdout, stderr) = RunDotnet($"\"{dllPath}\"", outDir);
        Assert.True(exitCode == 0, $"标准库独立运行失败 (rc={exitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Assert.Contains("sqrt=9", stdout);
    }

    [Fact]
    public async Task CompileToDll_ClassLibrary_CSharpProjectCanReferenceAndInvoke()
    {
        const string old8Code = """
            func multiply(a: int, b: int):int {
                return a * b
            }

            func makeItems():list { return {1, 2} }
            func countItems(items:list):int { return items.Count() }

            class Greeter {
                public prefix: string <- "Hello"

                public func init(p: string) {
                    this.prefix <- p
                }

                public func greet(name: string):string {
                    return this.prefix + ", " + name + "!"
                }
            }
            """;

        var libDir = Path.Combine(_tempDir, "old8_lib");
        var libDllPath = Path.Combine(libDir, "Old8InteropLib.dll");
        var interpreter = new LangInterpreter();
        var compileResult = PersistedIlCompiler.CompileToDll(old8Code, new DllCompilationOptions
        {
            OutputPath = libDllPath,
            OutputKind = DllOutputKind.ClassLibrary,
            Namespace = "Old8Interop",
            EntryClassName = "Exports",
            GenerateRuntimeConfig = false,
            GenerateDepsJson = true,
            CopyRuntimeDependencies = true
        }, interpreter);

        Assert.True(compileResult.Success, compileResult.ErrorMessage);

        // 创建一个真实 C# 控制台项目引用生成的 Old8Lang DLL 并运行
        var csDir = Path.Combine(_tempDir, "cs_consumer");
        Directory.CreateDirectory(csDir);

        var csprojPath = Path.Combine(csDir, "CsConsumer.csproj");
        var runtimeDllPath = Path.Combine(libDir, "Old8Lang.Runtime.dll");
        File.WriteAllText(csprojPath, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Old8InteropLib">
                  <HintPath>{libDllPath}</HintPath>
                </Reference>
                <Reference Include="Old8Lang.Runtime">
                  <HintPath>{runtimeDllPath}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(csDir, "Program.cs"), """
            var prod = Old8Interop.Exports.multiply(6, 7);
            System.Collections.Generic.List<object> items = Old8Interop.Exports.makeItems();
            Console.WriteLine($"items={Old8Interop.Exports.countItems(items)}");
            var g = new Greeter();
            g.init("Hi");
            Console.WriteLine($"prod={prod}");
            Console.WriteLine($"msg={g.greet("CSharp")}");
            """);

        // 协调者显式提供 SDK 与离线源时改走留证路径；默认行为与断言不变。
        var evidence = NestedConsumerEvidence.FromEnvironment();
        var (exitCode, stdout, stderr) = evidence is null
            ? RunDotnet($"run --project \"{csprojPath}\" --nologo", csDir)
            : await evidence.RunAsync(csprojPath, csDir, [libDllPath, runtimeDllPath]);
        Assert.True(exitCode == 0, $"C# 引用 Old8Lang DLL 运行失败 (rc={exitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Assert.Contains("prod=42", stdout);
        Assert.Contains("items=2", stdout);
        Assert.Contains("msg=Hi, CSharp!", stdout);
        evidence?.MarkAssertionsPassed();
    }

    [Fact]
    public void BuildDllCommand_CliEndToEnd_GeneratesRunnableDll()
    {
        var srcPath = Path.Combine(_tempDir, "hello_cli.old8");
        var outDir = Path.Combine(_tempDir, "cli_out");
        var dllPath = Path.Combine(outDir, "HelloCli.dll");

        File.WriteAllText(srcPath, """
            func doubleVal(x: int):int {
                return x * 2
            }
            PrintLine("cli_dll=" + doubleVal(21).ToStr())
            """);

        var appDll = BuildArtifactLocator.AppAssemblyPath;
        var (buildRc, buildOut, buildErr) = RunDotnet(
            $"\"{appDll}\" build-dll \"{srcPath}\" -o \"{dllPath}\"",
            _tempDir);

        Assert.True(buildRc == 0, $"build-dll 失败 (rc={buildRc}):\nSTDOUT:\n{buildOut}\nSTDERR:\n{buildErr}");
        Assert.True(File.Exists(dllPath));

        var (runRc, runOut, runErr) = RunDotnet($"\"{dllPath}\"", outDir);
        Assert.True(runRc == 0, $"运行生成的 DLL 失败 (rc={runRc}):\nSTDOUT:\n{runOut}\nSTDERR:\n{runErr}");
        Assert.Contains("cli_dll=42", runOut);
    }

    /// <summary>
    /// build-dll 的 --name 或输出文件名可以与 Old8Lang.Runtime 的友元程序集相同，此时产物能看到运行时的内部成员；
    /// 生成的代码仍须通过编译，并保持 init 约束与宿主守卫。只使用公开接口，以便对照旧源码运行。
    /// </summary>
    [Theory]
    [InlineData("Old8Lang.VirtualMachine", true)]
    [InlineData("Old8Lang.VirtualMachine", false)]
    [InlineData("OrdinaryName", true)]
    [InlineData("OrdinaryName", false)]
    public void CompileToDll_RuntimeFriendName_KeepsInitGuard(string assemblyName, bool typedLowering)
    {
        const string code = """
            class Plain { public x:int <- 0 }
            class Entity {
                public id:int { get; init; }
                func init(v:int) { this.id <- v }
            }
            class Child : Entity { public x:int <- 1 }
            plain <- Plain() { x <- 4 }
            child <- Child(5) { id <- 6 }
            func overwrite():string {
                try { child.id <- 9 } catch e { return "rejected:" + child.id.ToStr() }
                return "written"
            }
            """;
        var path = Path.Combine(_tempDir, assemblyName + ".dll");
        var previous = IlCompilerOptions.TypedLoweringEnabled;
        DllCompilationResult result;
        try
        {
            IlCompilerOptions.TypedLoweringEnabled = typedLowering;
            result = PersistedIlCompiler.CompileToDll(code, new DllCompilationOptions
            {
                OutputPath = path,
                AssemblyName = assemblyName,
                OutputKind = DllOutputKind.ClassLibrary,
                CopyRuntimeDependencies = false,
                UseDiskCache = false
            }, new LangInterpreter());
        }
        finally
        {
            IlCompilerOptions.TypedLoweringEnabled = previous;
        }

        Assert.True(result.Success, result.ErrorMessage);
        var context = new AssemblyLoadContext($"FriendName-{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var assembly = context.LoadFromAssemblyPath(path);
            Assert.Equal(assemblyName, assembly.GetName().Name);
            var entry = assembly.GetType("Old8Program")!;
            Assert.Equal("rejected:6", entry.GetMethod("overwrite")!.Invoke(null, null));

            var interpreter = Assert.IsAssignableFrom<ILangInterpreter>(
                entry.GetField("__persistedInterpreter", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null));
            foreach (var name in (string[])["plain", "child"])
            {
                var instance = Assert.IsAssignableFrom<IlClassInstance>(
                    Assert.IsType<NativeAnyLangValue>(interpreter.Manager.GetValue(new LangId(name))).GetNativeObject());
                Assert.Same(assembly, instance.GetType().Assembly);
                PropertyInitGuard.Begin(instance);
                PropertyInitGuard.Begin(instance);
                PropertyInitGuard.End(instance);
                PropertyInitGuard.EnsureInitializing(instance, "id");
                PropertyInitGuard.End(instance);
                Assert.Throws<InvalidOperationError>(() => PropertyInitGuard.EnsureInitializing(instance, "id"));
            }
        }
        finally
        {
            context.Unload();
        }
    }

    private static (int ExitCode, string Stdout, string Stderr) RunDotnet(string arguments, string workingDirectory)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(30_000);
        return (process.ExitCode, stdout, stderr);
    }
}
