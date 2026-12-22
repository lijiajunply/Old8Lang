using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.Hosting;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Tests.Backends.Compiler.Functions;

/// <summary>
/// 第五轮阶段 2 编译会话生命周期回归测试：
/// 覆盖活闭包跨重编译存活、最后产物释放后可回收、多宿主隔离（含同名异步函数与 RuntimeGlobalWriter 恢复）及 async 嵌套。
/// </summary>
[Collection("Sequential")]
public class CompilationSessionLifecycleTests
{
    private const string MakeAdderCode = """
        func makeAdder(n:int) -> function {
            return (x:int) -> {
                return x + n
            }
        }
        f <- makeAdder(40)
        result:int <- f(2)
        """;

    private const string FunctionValueChainCode = """
        func helper(x:int) -> int {
            return x + 2
        }
        func entry(x:int) -> int {
            h <- helper
            return h(x)
        }
        f <- entry
        result:int <- f(40)
        """;

    private const string NestedClosureCode = """
        func makeOuter(a:int) -> object {
            return (b:int) -> {
                return (c:int) -> {
                    return a + b + c
                }
            }
        }
        mid <- makeOuter(10)
        """;

    private const string ClassBoxCode = """
        class Box {
            public value:int <- 0
            func init(v:int) -> void {
                this.value <- v
            }
            func add(x:int) -> int {
                return this.value + x
            }
        }
        b <- Box(40)
        result:int <- b.add(2)
        """;

    private const string SimpleNoLambdaCode = """
        x:int <- 20 + 22
        result:int <- x
        """;

    [Fact]
    public void LiveDisplayClosure_OutlivesSessionAndSubsequentCompilations_ThenUnloadsOnLastRelease()
    {
        var assemblyRef = RunLiveDisplayClosureScenario();
        AssertEventuallyUnloaded(assemblyRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunLiveDisplayClosureScenario()
    {
        var (closure, assemblyRef, hostRef, interpRef, actionRef) =
            CompileAndExtractDelegate(MakeAdderCode, "f");

        RunSubsequentCompilations(20);
        ForceFullGc();

        Assert.False(hostRef.IsAlive);
        Assert.False(interpRef.IsAlive);
        Assert.False(actionRef.IsAlive);
        Assert.True(assemblyRef.IsAlive);
        Assert.Equal(42, InvokeExtracted(closure, 2));
        return assemblyRef;
    }

    [Fact]
    public void LiveFunctionValue_PeerLookupOutlivesSession_WithoutStaticRegistryGrowth()
    {
        var assemblyRef = RunLiveFunctionValueScenario();
        AssertEventuallyUnloaded(assemblyRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunLiveFunctionValueScenario()
    {
        var beforeFnValues = GetStaticRegistryCount("FunctionValues");

        var (entryDelegate, assemblyRef, hostRef, interpRef, actionRef) =
            CompileAndExtractDelegate(FunctionValueChainCode, "f");

        RunSubsequentCompilations(20);
        ForceFullGc();

        Assert.Equal(beforeFnValues, GetStaticRegistryCount("FunctionValues"));
        Assert.False(hostRef.IsAlive);
        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() ==
            Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            // Roslyn 顶层函数值持有模块实例，模块经 __manager 关联解释器。
            Assert.NotNull(interpRef.Target);
        }
        else
        {
            Assert.False(interpRef.IsAlive);
        }

        Assert.False(actionRef.IsAlive);
        Assert.True(assemblyRef.IsAlive);
        Assert.Equal(42, InvokeExtracted(entryDelegate, 40));
        return assemblyRef;
    }

    [Fact]
    public void NestedEscapingClosure_OuterDroppedInnerWorks_SessionUnloadsOnlyAfterInnerReleased()
    {
        var assemblyRef = RunNestedEscapingClosureScenario();
        AssertEventuallyUnloaded(assemblyRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunNestedEscapingClosureScenario()
    {
        var (innerDelegate, assemblyRef) = CreateInnerAfterOuterSessionDropped();

        ForceFullGc();
        Assert.True(assemblyRef.IsAlive);
        Assert.Equal(60, InvokeExtracted(innerDelegate, 30));
        return assemblyRef;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (object Inner, WeakReference AssemblyRef) CreateInnerAfterOuterSessionDropped()
    {
        var (midDelegate, assemblyRef, hostRef, interpRef, actionRef) =
            CompileAndExtractDelegate(NestedClosureCode, "mid");

        RunSubsequentCompilations(15);
        ForceFullGc();

        Assert.False(hostRef.IsAlive);
        Assert.False(interpRef.IsAlive);
        Assert.False(actionRef.IsAlive);
        Assert.True(assemblyRef.IsAlive);

        var innerDelegate = InvokeExtracted(midDelegate, 20);
        Assert.True(innerDelegate is Delegate or IlCallable);
        return (innerDelegate, assemblyRef);
    }

    [Fact]
    public void DynamicClassInstance_KeepsSessionAlive_ThenUnloadsOnLastRelease()
    {
        var assemblyRef = RunDynamicClassScenario();
        AssertEventuallyUnloaded(assemblyRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunDynamicClassScenario()
    {
        var (boxInstance, assemblyRef, hostRef, interpRef, actionRef) =
            CompileAndExtractNativeObject(ClassBoxCode, "b");

        RunSubsequentCompilations(10);
        ForceFullGc();

        Assert.False(hostRef.IsAlive);
        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() !=
            Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            Assert.False(interpRef.IsAlive);
        }
        else
        {
            // Roslyn 实例持有模块实例，模块经 __manager 关联宿主解释器以支持后续方法调用；
            // 解释器存活随实例释放而结束，卸载由返回后的 AssertEventuallyUnloaded 验证。
            Assert.NotNull(interpRef.Target);
        }

        Assert.False(actionRef.IsAlive);
        Assert.True(assemblyRef.IsAlive);

        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() ==
            Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            var classInstance = Assert.IsAssignableFrom<IlClassInstance>(boxInstance);
            Assert.Equal(42, Convert.ToInt32(classInstance.InvokeMethod("add", [2],
                new Old8Lang.SourcePosition())));
        }
        else
        {
            var addMethod = boxInstance.GetType().GetMethod("add");
            Assert.NotNull(addMethod);
            Assert.Equal(42, addMethod.Invoke(boxInstance, [2]));
        }
        return assemblyRef;
    }

    [Fact]
    public async Task MultiHost_SameAsyncFunctionNames_RemainIsolatedAndDoNotLeakStaticDelegates()
    {
        const string hostACode = """
            async func compute(x:int) -> int {
                await Task.Delay(1)
                return x + 100
            }
            runner <- async (x:int) -> {
                v <- await compute(x)
                return v + 1
            }
            """;

        const string hostBCode = """
            async func compute(x:int) -> int {
                await Task.Delay(1)
                return x * 10
            }
            runner <- async (x:int) -> {
                v <- await compute(x)
                return v + 2
            }
            """;

        var beforeDelegates = GetStaticRegistryCount("Delegates");
        var beforeTemplates = GetStaticRegistryCount("ClosureTemplates");

        var (runnerA, _, _, _, _) = CompileAndExtractDelegate(hostACode, "runner");
        var (runnerB, _, _, _, _) = CompileAndExtractDelegate(hostBCode, "runner");

        var taskA = Assert.IsAssignableFrom<Task<object>>(InvokeExtracted(runnerA, 5));
        var taskB = Assert.IsAssignableFrom<Task<object>>(InvokeExtracted(runnerB, 5));

        var resultA = await taskA;
        var resultB = await taskB;

        Assert.Equal(106, Convert.ToInt32(resultA));
        Assert.Equal(52, Convert.ToInt32(resultB));
        Assert.Equal(beforeDelegates, GetStaticRegistryCount("Delegates"));
        Assert.Equal(beforeTemplates, GetStaticRegistryCount("ClosureTemplates"));
    }

    [Fact]
    public void MultiHost_ExecutionRestoresRuntimeGlobalWriter_AndIsolatesConcurrentCompilations()
    {
        var previousManager = RuntimeGlobalWriter.CurrentManager;
        try
        {
            RuntimeGlobalWriter.InstallContext(null);

            var hostA = new Old8HostBuilder().Build();
            var interpA = hostA.CreateInterpreter();
            var astA = interpA.Build(MakeAdderCode);
            var actionA = Old8Lang.Compiler.Compiler.Compile(astA, "hostA.old8", interpA);

            var hostB = new Old8HostBuilder().Build();
            var interpB = hostB.CreateInterpreter();
            var astB = interpB.Build(FunctionValueChainCode);
            var actionB = Old8Lang.Compiler.Compiler.Compile(astB, "hostB.old8", interpB);

            actionA();
            Assert.Null(RuntimeGlobalWriter.CurrentManager);
            Assert.Equal(42, Assert.IsType<IntLangValue>(interpA.Manager.GetValue(new LangId("result"))).Value);

            actionB();
            Assert.Null(RuntimeGlobalWriter.CurrentManager);
            Assert.Equal(42, Assert.IsType<IntLangValue>(interpB.Manager.GetValue(new LangId("result"))).Value);

            Parallel.For(0, 8, index =>
            {
                var workerPrevious = RuntimeGlobalWriter.CurrentManager;
                try
                {
                    RuntimeGlobalWriter.InstallContext(null);
                    var host = new Old8HostBuilder().Build();
                    var interp = host.CreateInterpreter();
                    var code = $$"""
                        func makeOffset(n:int) -> function {
                            return (x:int) -> { return x + n }
                        }
                        f <- makeOffset({{index * 10}})
                        result:int <- f(2)
                        """;
                    var ast = interp.Build(code);
                    var action = Old8Lang.Compiler.Compiler.Compile(ast, $"parallel_{index}.old8", interp);
                    action();
                    Assert.Null(RuntimeGlobalWriter.CurrentManager);
                    Assert.Equal(index * 10 + 2,
                        Assert.IsType<IntLangValue>(interp.Manager.GetValue(new LangId("result"))).Value);
                }
                finally
                {
                    RuntimeGlobalWriter.InstallContext(workerPrevious);
                }
            });
        }
        finally
        {
            RuntimeGlobalWriter.InstallContext(previousManager);
        }
    }

    [Fact]
    public async Task AsyncNested_EscapedAsyncLambdaCallingSessionAsyncFunc_SurvivesAndUnloads()
    {
        var assemblyRef = await RunAsyncNestedScenarioAsync();
        AssertEventuallyUnloaded(assemblyRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> RunAsyncNestedScenarioAsync()
    {
        const string nestedAsyncCode = """
            async func addAsync(a:int, b:int) -> int {
                await Task.Delay(1)
                return a + b
            }
            async func stepTwo(v:int, y:int) -> int {
                t2 <- await addAsync(v, y)
                return t2
            }
            func makeAsyncPipeline(baseVal:int) -> function {
                return async (x:int) -> {
                    t1:int <- await addAsync(x, baseVal)
                    return await stepTwo(t1, 2)
                }
            }
            fn <- makeAsyncPipeline(30)
            """;

        const string conflictingAsyncCode = """
            async func addAsync(a:int, b:int) -> int {
                await Task.Delay(1)
                return a * b * 999
            }
            r <- async () -> {
                return await addAsync(1, 2)
            }
            """;

        var beforeDelegates = GetStaticRegistryCount("Delegates");
        var beforeTemplates = GetStaticRegistryCount("ClosureTemplates");

        var (pipeline, assemblyRef, hostRef, interpRef, actionRef) =
            CompileAndExtractDelegate(nestedAsyncCode, "fn");

        // 用同名冲突的异步函数反复覆盖编译，验证不会污染已逃逸的异步闭包会话
        for (var i = 0; i < 10; i++)
        {
            CompileAndRunDiscard(conflictingAsyncCode);
        }
        CompileAndRunDiscard(SimpleNoLambdaCode);
        ForceFullGc();

        Assert.False(hostRef.IsAlive);
        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() ==
            Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            Assert.NotNull(interpRef.Target);
        }
        else
        {
            Assert.False(interpRef.IsAlive);
        }

        Assert.False(actionRef.IsAlive);
        Assert.True(assemblyRef.IsAlive);

        var resultTask = Assert.IsAssignableFrom<Task<object>>(InvokeExtracted(pipeline, 10));
        var value = await resultTask;
        Assert.Equal(42, Convert.ToInt32(value));
        Assert.Equal(beforeDelegates, GetStaticRegistryCount("Delegates"));
        Assert.Equal(beforeTemplates, GetStaticRegistryCount("ClosureTemplates"));
        return assemblyRef;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (object Extracted, WeakReference AssemblyRef, WeakReference HostRef, WeakReference InterpRef, WeakReference ActionRef)
        CompileAndExtractDelegate(string code, string variableName)
    {
        var beforeAssemblies = new HashSet<Assembly>(
            AppDomain.CurrentDomain.GetAssemblies(),
            ReferenceEqualityComparer.Instance);

        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "lifecycle_test.old8", interp);
        action();

        var wrapped = Assert.IsType<NativeAnyLangValue>(interp.Manager.GetValue(new LangId(variableName)));
        var extracted = wrapped.GetValue();
        Assert.True(extracted is Delegate or IlCallable,
            $"函数值应为 Delegate 或 IlCallable，实际 {extracted?.GetType().Name ?? "null"}");

        var sessionAssembly = FindOwnerDynamicAssembly(extracted!, beforeAssemblies);
        Assert.NotNull(sessionAssembly);
        return (
            extracted!,
            new WeakReference(sessionAssembly),
            new WeakReference(host),
            new WeakReference(interp),
            new WeakReference(action));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (object Instance, WeakReference AssemblyRef, WeakReference HostRef, WeakReference InterpRef, WeakReference ActionRef)
        CompileAndExtractNativeObject(string code, string variableName)
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "lifecycle_class_test.old8", interp);
        action();

        var wrapped = Assert.IsType<NativeAnyLangValue>(interp.Manager.GetValue(new LangId(variableName)));
        var instance = wrapped.GetValue();
        Assert.NotNull(instance);

        return (
            instance,
            new WeakReference(instance.GetType().Assembly),
            new WeakReference(host),
            new WeakReference(interp),
            new WeakReference(action));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunSubsequentCompilations(int count)
    {
        for (var i = 0; i < count; i++)
        {
            CompileAndRunDiscard(i % 2 == 0 ? MakeAdderCode : FunctionValueChainCode);
        }

        // 最后跑一次无动态程序集的简单编译，替换线程静态上的最新解释器引用
        CompileAndRunDiscard(SimpleNoLambdaCode);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CompileAndRunDiscard(string code)
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "discard.old8", interp);
        action();
    }

    private static Assembly? FindOwnerDynamicAssembly(object value, HashSet<Assembly> beforeAssemblies)
    {
        if (value is IlCallable callable)
        {
            var targetAssembly = callable.Invoker.Target?.GetType().Assembly;
            if (targetAssembly is not null && targetAssembly.IsCollectible)
            {
                return targetAssembly;
            }

            var methodAssembly = callable.Invoker.Method.DeclaringType?.Assembly;
            if (methodAssembly is not null && methodAssembly.IsCollectible)
            {
                return methodAssembly;
            }
        }

        if (value is Delegate del)
        {
            var targetAssembly = del.Target?.GetType().Assembly;
            if (targetAssembly is not null && targetAssembly.IsCollectible)
            {
                return targetAssembly;
            }

            var methodAssembly = del.Method.DeclaringType?.Assembly;
            if (methodAssembly is not null && methodAssembly.IsCollectible)
            {
                return methodAssembly;
            }
        }

        // 对于通过 DynamicMethod 创建的委托（如 FunctionValue / AsyncLambda），
        // 通过编译前后差集精确识别本次会话新建的可回收 Old8LangDynamicAssembly。
        return AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a =>
                a.IsCollectible &&
                a.GetName().Name == "Old8LangDynamicAssembly" &&
                !beforeAssemblies.Contains(a));
    }

    private static object? InvokeExtracted(object function, params object?[] arguments)
    {
        if (function is IlCallable callable)
        {
            return callable.Invoke(arguments,
                global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>(),
                new Old8Lang.SourcePosition());
        }

        if (function is Delegate del)
        {
            return del.DynamicInvoke(arguments);
        }

        throw new InvalidOperationException($"不支持调用函数值类型 {function.GetType().Name}");
    }

    private static int GetStaticRegistryCount(string fieldName)
    {
        var field = typeof(CompiledDelegateRegistry).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(field);
        var dict = Assert.IsAssignableFrom<ICollection>(field.GetValue(null));
        return dict.Count;
    }

    private static void ForceFullGc()
    {
        for (var i = 0; i < 4; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    private static void AssertEventuallyUnloaded(WeakReference reference)
    {
        for (var i = 0; i < 10 && reference.IsAlive; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        if (reference.IsAlive && IsPythonNetInitialized())
        {
            // 同进程若先执行了 PythonExternTests，pythonnet 的 AssemblyManager 会订阅
            // AppDomain.CurrentDomain.AssemblyLoad 并强引用所有已加载程序集，属于第三方运行时边界。
            // 此时仍确认目标确实是可回收程序集；完整卸载由独立进程（单跑本类与 Phase2ChurnHarness）严格断言。
            if (reference.Target is Assembly asm)
            {
                Assert.True(asm.IsCollectible);
            }

            return;
        }

        Assert.False(reference.IsAlive);
    }

    private static bool IsPythonNetInitialized()
    {
        var pythonEngineType = Type.GetType("Python.Runtime.PythonEngine, Python.Runtime", throwOnError: false);
        var prop = pythonEngineType?.GetProperty("IsInitialized", BindingFlags.Public | BindingFlags.Static);
        return prop?.GetValue(null) is true;
    }
}
