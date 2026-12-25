using Old8Lang.Bytecode;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Functions;

/// <summary>
/// 虚拟机非常量默认参数：每次调用仅在缺省时按形参顺序求值，并在字节码往返后保持。
/// </summary>
public class VMDefaultParameterTests
{
    private static VM CompileAndRun(string code, bool roundTrip = false)
    {
        var bytecode = CompileHelper.CompileToBytecode(code);
        if (roundTrip)
        {
            var path = Path.Combine(Path.GetTempPath(), $"o8defaults_{Guid.NewGuid():N}.o8c");
            try
            {
                bytecode.SaveToFile(path);
                bytecode = BytecodeFile.LoadFromFile(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        var vm = new VM(bytecode);
        vm.Execute();
        return vm;
    }

    [Fact]
    public void Defaults_EvaluateOnlyWhenOmitted_InParameterOrder_EachCall()
    {
        const string code = """
            calls <- 0
            order <- ""
            func next(tag) {
                calls <- calls + 1
                order <- order + tag
                return calls
            }
            func f(a <- next("a"), b <- next("b")) { return a * 100 + b }
            r1 <- f()
            r2 <- f(7)
            r3 <- f(b: 9)
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(102, vm.GetGlobalVariable("r1"));
            Assert.Equal(703, vm.GetGlobalVariable("r2"));
            Assert.Equal(409, vm.GetGlobalVariable("r3"));
            Assert.Equal(4, vm.GetGlobalVariable("calls"));
            Assert.Equal("abba", vm.GetGlobalVariable("order"));
        }
    }

    [Fact]
    public void DefaultScope_ReadsCurrentGlobal_AndMutableDefaultsAreFresh()
    {
        const string code = """
            g <- 10
            func f(x <- g) { return x }
            before <- f()
            g <- 20
            after <- f()
            func mutable(x <- {}) {
                x.Add(1)
                return x.Count()
            }
            first <- mutable()
            second <- mutable()
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(10, vm.GetGlobalVariable("before"));
            Assert.Equal(20, vm.GetGlobalVariable("after"));
            Assert.Equal(1, vm.GetGlobalVariable("first"));
            Assert.Equal(1, vm.GetGlobalVariable("second"));
        }
    }

    [Fact]
    public void Defaults_WorkForMethodsClosuresAndCapturedBindings()
    {
        const string code = """
            seed <- 40
            func mk() { return 2 }
            class C {
                func m(x <- seed + mk()) { return x }
            }
            methodResult <- C().m()
            func makeCounter() {
                count <- 0
                bump <- () -> {
                    count <- count + 1
                    return count
                }
                f <- (value <- bump()) -> value
                return f
            }
            counter <- makeCounter()
            closureFirst <- counter()
            closureSecond <- counter()
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(42, vm.GetGlobalVariable("methodResult"));
            Assert.Equal(1, vm.GetGlobalVariable("closureFirst"));
            Assert.Equal(2, vm.GetGlobalVariable("closureSecond"));
        }
    }

    [Fact]
    public void MethodDefaults_SeeReceiverFieldsStaticsAndPrivateHelpers()
    {
        const string code = """
            class C {
                v <- 10
                static s <- 5
                private func helper():int { return 3 }
                func m(x <- this.v, y <- v + 1, z <- s, w <- helper()) { return x + y + z + w }
                static func sm(a <- s + 1) { return a }
            }
            instanceResult <- C().m()
            staticResult <- C.sm()
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(29, vm.GetGlobalVariable("instanceResult"));
            Assert.Equal(6, vm.GetGlobalVariable("staticResult"));
        }
    }

    [Fact]
    public void DefaultThrow_PropagatesAndExplicitArgumentDoesNotEvaluateDefault()
    {
        const string code = """
            calls <- 0
            func fail() {
                calls <- calls + 1
                throw "bad-default"
            }
            func f(x <- fail()) { return x }
            explicitResult <- f(42)
            caught <- false
            try {
                f()
            } catch e {
                caught <- true
            }
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(42, vm.GetGlobalVariable("explicitResult"));
            Assert.Equal(true, vm.GetGlobalVariable("caught"));
            Assert.Equal(1, vm.GetGlobalVariable("calls"));
        }
    }

    [Fact]
    public void DefaultReferencingOtherParameter_IsRejectedLikeInterpreter()
    {
        const string code = """
            func f(x:int, y:int <- x + 1) { return y }
            explicitResult <- f(4, 5)
            try {
                f(4)
                rejected <- false
            } catch e {
                rejected <- e.ErrorCode == "NAME_ERROR"
            }
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(5, vm.GetGlobalVariable("explicitResult"));
            Assert.Equal(true, vm.GetGlobalVariable("rejected"));
        }
    }

    [Fact]
    public void Defaults_InNestedDefinitions_ResolveEnclosingBindingWithSameNameAsHostParameter()
    {
        const string code = """
            x <- 999
            func outer(x) {
                f <- (x <- x) -> x
                func inner(x:int, y:int <- x + 1) {
                    return x * 100 + y
                }
                return f() * 1000 + inner(2)
            }
            result <- outer(10)
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(10211, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void Defaults_InNestedLambda_ResolveEnclosingBindingWithSameNameAsParameter()
    {
        const string code = """
            func outer(x) {
                invoke <- (g) -> g()
                h <- (x <- invoke(() -> x)) -> x
                return h()
            }
            result <- outer(10)
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(10, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void FunctionTypeAnnotation_DoesNotAddCaptureFromOuterBinding()
    {
        const string code = """
            class Token { v <- 1 }
            func outer() {
                Token <- 5
                func f(cb:(int) -> Token) {
                    return 1
                }
            }
            result <- 1
            """;

        var bytecode = CompileHelper.CompileToBytecode(code);
        var function = Assert.Single(bytecode.Functions,
            item => item.Parameters.Count == 1 && item.Parameters[0] == "cb");
        Assert.Empty(function.CapturedVariables);
        var vm = new VM(bytecode);
        vm.Execute();
        Assert.Equal(1, vm.GetGlobalVariable("result"));
    }

    [Fact]
    public void Defaults_InNestedDefinition_OuterBindingSurvivesHostBodyForShadow()
    {
        const string code = """
            func outer(v) {
                func inner(a <- v) {
                    total <- 0
                    for v in [1, 2] {
                        total <- total + v
                    }
                    return a * 100 + total
                }
                return inner()
            }
            result <- outer(10)
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(1003, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void ExplicitArguments_DoNotEvaluateNestedNonConstantDefaults()
    {
        const string code = """
            calls <- 0
            func tick() {
                calls <- calls + 1
                return calls
            }
            func f(x <- tick()) { return x }
            func outer(x) {
                g <- (x:int <- tick()) -> x
                return f(x) * 10000 + g(x) * 100 + calls
            }
            result <- outer(7)
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(70700, vm.GetGlobalVariable("result"));
            Assert.Equal(0, vm.GetGlobalVariable("calls"));
        }
    }

    [Fact]
    public void DefaultInitializerMetadata_SurvivesBytecodeRoundTrip()
    {
        const string code = """
            func f(x <- 1 + 2) { return x }
            r <- f()
            """;
        var bytecode = CompileHelper.CompileToBytecode(code);
        var function = Assert.Single(bytecode.Functions, item => item.Name == "f");
        var initializerIndex = function.GetDefaultInitializerIndex(0);
        Assert.True(initializerIndex >= 0);

        var path = Path.Combine(Path.GetTempPath(), $"o8defaultmeta_{Guid.NewGuid():N}.o8c");
        try
        {
            bytecode.SaveToFile(path);
            var loaded = BytecodeFile.LoadFromFile(path);
            var loadedFunction = Assert.Single(loaded.Functions, item => item.Name == "f");
            Assert.Equal(initializerIndex, loadedFunction.GetDefaultInitializerIndex(0));
            Assert.True(loadedFunction.HasDefaultValueAt(0));
            var vm = new VM(loaded);
            vm.Execute();
            Assert.Equal(3, vm.GetGlobalVariable("r"));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void RejectsDefaultTypeMismatch_ForInstanceSuperAndNamedCalls()
    {
        const string instancePositional = """
            class C {
                func bad() { return "s" }
                func m(x:int <- bad()) { return x }
            }
            c <- C()
            r <- c.m()
            """;
        const string instanceNamed = """
            class C {
                func bad() { return "s" }
                func m(a:int, x:int <- bad()) { return x }
            }
            c <- C()
            r <- c.m(a: 1)
            """;
        const string superPositional = """
            class Base {
                func bad() { return "s" }
                func m(x:int <- bad()) { return x }
            }
            class C : Base {
                func call() { return super.m() }
            }
            r <- C().call()
            """;
        const string superNamed = """
            class Base {
                func bad() { return "s" }
                func m(a:int, x:int <- bad()) { return x }
            }
            class C : Base {
                func call() { return super.m(a: 1) }
            }
            r <- C().call()
            """;
        const string ordinaryNamed = """
            func bad() { return "s" }
            func f(a:int, x:int <- bad()) { return x }
            r <- f(a: 1)
            """;

        foreach (var code in new[] { instancePositional, instanceNamed, superPositional, superNamed, ordinaryNamed })
        {
            foreach (var roundTrip in new[] { false, true })
            {
                var error = Assert.ThrowsAny<Old8Exception>(() => CompileAndRun(code, roundTrip));
                Assert.Equal("TYPE_ERROR", error.ErrorCode);
            }
        }
    }

    [Fact]
    public void ParamsWithNamedArgs_AndOmittedNonConstantDefault_IsPackedOnce()
    {
        const string code = """
            func f(a <- 1 + 2, b <- 10, params rest:array<int>) {
                return a * 100 + b * 10 + rest.Count()
            }
            result <- f(b: 20)
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(500, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void NestedClosureWritingOuterVariable_InDefault_IsCaptured()
    {
        const string code = """
            func outer() {
                x <- 0
                func inner(a <- (() -> { x <- 5; return 1 })(), b <- x) { return a * 100 + b }
                return inner()
            }
            result <- outer()
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(105, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void MultipleDefaults_DoNotShadowOuterCaptureWithLocalLambdaParameter()
    {
        const string code = """
            func outer() {
                x <- 10
                func inner(a <- ((x) -> x + 1)(1), b <- x + 1) { return a * 100 + b }
                return inner()
            }
            result <- outer()
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(211, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void NestedAsyncFunction_DefaultCapturesOuterLocal()
    {
        const string code = """
            func outer() {
                x <- 10
                async func inner(a <- x) { return a }
                return await inner()
            }
            result <- outer()
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(10, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void ConstantDefault_RemainsOnConstantFastPath()
    {
        const string code = """
            func f(x:int <- 5) { return x }
            result <- f()
            """;
        var bytecode = CompileHelper.CompileToBytecode(code);
        var function = Assert.Single(bytecode.Functions, item => item.Name == "f");
        Assert.Equal(5, function.DefaultValues[0]);
        Assert.Equal(-1, function.GetDefaultInitializerIndex(0));

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(5, vm.GetGlobalVariable("result"));
        }
    }

    [Fact]
    public void NestedAsyncFunctionDefault_ReentrantOuterCallsKeepOwnCapturedEnvironment()
    {
        const string code = """
            async func outer(n:int):int {
                x <- n
                async func inner(a:int <- x):int { return a }
                await Task.Delay(100)
                return await inner()
            }
            t1 <- outer(1)
            t2 <- outer(2)
            r1 <- await t1
            r2 <- await t2
            """;

        foreach (var roundTrip in new[] { false, true })
        {
            var vm = CompileAndRun(code, roundTrip);
            Assert.Equal(1, vm.GetGlobalVariable("r1"));
            Assert.Equal(2, vm.GetGlobalVariable("r2"));
        }
    }
}
