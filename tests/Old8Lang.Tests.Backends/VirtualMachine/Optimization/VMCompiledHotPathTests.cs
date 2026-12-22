using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Profiler;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

public class VMCompiledHotPathTests
{
    private static BytecodeFile CompileCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiler = new BytecodeCompiler(interpreter.Manager.StandardLibraries)
        {
            Interpreter = interpreter,
            EnableOptimization = true
        };
        return compiler.Compile(ast);
    }

    private static object? ExecuteCode(string code, VM? vm = null)
    {
        var file = CompileCode(code);
        vm ??= new VM(file);
        vm.Execute();
        return vm.GetGlobalVariable("result");
    }

    [Fact]
    public void CompiledIntegerLoop_PreservesResultAndOverflowTypeError()
    {
        const string okCode = """
            func sumLoop(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + i
                    i <- i + 1
                }
                return sum
            }
            result <- sumLoop(1000)
            """;
        Assert.Equal(499_500, Convert.ToInt32(ExecuteCode(okCode)));

        const string overflowCode = """
            func overflow() -> int {
                x:int <- 2147483647
                x <- x + 1
                return x
            }
            result <- overflow()
            """;
        var file = CompileCode(overflowCode);
        var vm = new VM(file);
        Assert.Throws<TypeError>(() => vm.Execute());
    }

    [Fact]
    public void CompiledClosure_WriteBackToCapturedLocalAndGlobals()
    {
        const string code = """
            a:int <- 1
            b:int <- 2
            c:int <- 3
            d:int <- 4
            e:int <- 5
            f:int <- 6
            g:int <- 7
            h:int <- 8

            adder <- (x:int) -> {
                return x + a + b + c + d + e + f + g + h
            }

            sum:int <- 0
            i:int <- 0
            while i < 500 {
                sum <- sum + adder(i)
                i <- i + 1
            }
            result:int <- sum
            """;
        // Σ(i + 36), i ∈ [0, 500) = 500*499/2 + 500*36 = 142750
        Assert.Equal(142_750, Convert.ToInt32(ExecuteCode(code)));

        const string captureCode = """
            func makeCounter() -> int {
                c <- 0
                inc <- () -> {
                    c <- c + 1
                    return c
                }
                inc()
                inc()
                return c
            }
            result <- makeCounter()
            """;
        Assert.Equal(2, Convert.ToInt32(ExecuteCode(captureCode)));
    }

    [Fact]
    public void CompiledDirectCall_And_InlineMethods()
    {
        const string callCode = """
            func fold8(a:int, b:int, c:int, d:int, e:int, f:int, g:int, h:int) -> int {
                return a + b + c + d + e + f + g + h
            }
            func run(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + fold8(i, 1, 2, 3, 4, 5, 6, 7)
                    i <- i + 1
                }
                return sum
            }
            result <- run(1000)
            """;
        // Σ(i + 28), i ∈ [0, 1000) = 1000*999/2 + 28000 = 527500
        Assert.Equal(527_500, Convert.ToInt32(ExecuteCode(callCode)));

        const string objectCode = """
            class Counter {
                public value:int <- 0
                public func add(delta:int) -> int {
                    this.value <- this.value + delta
                    return this.value
                }
            }
            func run(n:int) -> int {
                c:Counter <- Counter()
                i:int <- 0
                while i < n {
                    c.add(1)
                    i <- i + 1
                }
                return c.value
            }
            result <- run(500)
            """;
        Assert.Equal(500, Convert.ToInt32(ExecuteCode(objectCode)));
    }

    [Fact]
    public void CompiledCall_TypeMismatchStillThrowsTypeError()
    {
        const string code = """
            func inc(x:int) -> int {
                return x + 1
            }
            result <- inc("bad")
            """;
        var vm = new VM(CompileCode(code));
        var ex = Assert.Throws<TypeError>(() => vm.Execute());
        Assert.Contains("类型不匹配", ex.Message);
    }

    [Fact]
    public void CompiledGlobalLoop_And_SubclassDispatchGuardFallback()
    {
        const string globalCode = """
            total <- 0
            func addLoop(n:int) -> int {
                i:int <- 0
                while i < n {
                    total <- total + i
                    i <- i + 1
                }
                return total
            }
            result <- addLoop(100) + total
            """;
        Assert.Equal(9900, Convert.ToInt32(ExecuteCode(globalCode)));

        const string dispatchCode = """
            class BaseCounter {
                public value:int <- 0
                public func add(d:int) -> int {
                    this.value <- this.value + d
                    return this.value
                }
            }
            class SubCounter extends BaseCounter {
                public func add(d:int) -> int {
                    this.value <- this.value + d * 2
                    return this.value
                }
            }
            func run(useSub:bool) -> int {
                c:BaseCounter <- BaseCounter()
                if useSub {
                    c <- SubCounter()
                }
                i:int <- 0
                while i < 3 {
                    c.add(1)
                    i <- i + 1
                }
                return c.value
            }
            resultBase <- run(false)
            resultSub <- run(true)
            """;
        var file = CompileCode(dispatchCode);
        var vm = new VM(file);
        vm.Execute();
        Assert.Equal(3, Convert.ToInt32(vm.GetGlobalVariable("resultBase")));
        Assert.Equal(6, Convert.ToInt32(vm.GetGlobalVariable("resultSub")));
    }

    [Fact]
    public void CompiledFunction_RespectsProfilerFallbackPath()
    {
        const string code = """
            func sumLoop(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + i
                    i <- i + 1
                }
                return sum
            }
            result <- sumLoop(1000)
            """;
        var file = CompileCode(code);
        var baseline = new VM(file);
        baseline.Execute();
        var expected = baseline.GetGlobalVariable("result");

        var profiled = new VM(file)
        {
            Profiler = new VMProfiler()
        };
        profiled.Execute();
        Assert.Equal(expected, profiled.GetGlobalVariable("result"));
    }

    [Fact]
    public void CompiledPath_SurvivesBytecodeSerializationRoundTrip()
    {
        const string code = """
            class Counter {
                public value:int <- 0
                public func add(d:int) -> int {
                    this.value <- this.value + d
                    return this.value
                }
            }
            func run(n:int) -> int {
                c:Counter <- Counter()
                sum:int <- 0
                i:int <- 0
                while i < n {
                    c.add(1)
                    f <- (x:int) -> { return x + 1 }
                    sum <- sum + f(i)
                    i <- i + 1
                }
                return sum + c.value
            }
            result <- run(200)
            """;
        var optimized = CompileCode(code);
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            optimized.WriteTo(writer);
        }

        ms.Position = 0;
        BytecodeFile reloaded;
        using (var reader = new BinaryReader(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            reloaded = BytecodeFile.ReadFrom(reader);
        }

        var expectedVm = new VM(optimized);
        expectedVm.Execute();
        var expected = expectedVm.GetGlobalVariable("result");

        var reloadedVm = new VM(reloaded);
        reloadedVm.Execute();
        Assert.Equal(expected, reloadedVm.GetGlobalVariable("result"));
    }

    [Fact]
    public void CompiledExceptionPath_RemainsOnOriginalVmSemantics()
    {
        const string code = """
            func runTryCatch(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    try {
                        if i % 4 == 0 {
                            throw "err"
                        }
                        sum <- sum + i
                    } catch {
                        sum <- sum + 3
                    }
                    i <- i + 1
                }
                return sum
            }
            result <- runTryCatch(100)
            """;
        Assert.Equal(3825, Convert.ToInt32(ExecuteCode(code)));
    }

    [Fact]
    public void CompiledIntegerWriteBack_HonorsDelAndReactivation()
    {
        const string clearedCode = """
            func run() -> string {
                x:int <- 1
                x <- x + 2
                del x
                x <- "ok"
                return x
            }
            result <- run()
            """;
        Assert.Equal("ok", ExecuteCode(clearedCode));

        const string reactivatedCode = """
            func run() -> int {
                y:int <- 1
                del y
                y:int <- 5
                y <- y + 2
                return y
            }
            result <- run()
            """;
        Assert.Equal(7, Convert.ToInt32(ExecuteCode(reactivatedCode)));

        const string rejectedCode = """
            func run() -> int {
                y:int <- 1
                del y
                y:int <- 5
                y <- "bad"
                return y
            }
            result <- run()
            """;
        var vm = new VM(CompileCode(rejectedCode));
        Assert.Throws<TypeError>(() => vm.Execute());
    }

    [Fact]
    public void CompiledMethodCache_HandlesOverridesOverloadsAndPrivateMethods()
    {
        const string code = """
            class Shape {
                public func score(x:int) -> int { return x }
            }
            class Circle extends Shape {
                public func score(x:int) -> int { return x + 1 }
            }
            class Square extends Shape {
                public func score(x:int) -> int { return x + 2 }
            }
            class Calculator {
                public func value(x:int) -> int { return x }
                public func value(x:int, y:int) -> int { return x + y * 10 }
                private func hidden(x:int) -> int { return x + 100 }
                public func compute(x:int) -> int {
                    return this.value(x) + this.value(y: 2, x: x) + this.hidden(x)
                }
            }
            func invoke(s:Shape, x:int) -> int { return s.score(x) }
            func runPoly(n:int) -> int {
                c:Shape <- Circle()
                sq:Shape <- Square()
                sum:int <- 0
                i:int <- 0
                while i < n {
                    if i % 2 == 0 {
                        sum <- sum + invoke(c, i)
                    } else {
                        sum <- sum + invoke(sq, i)
                    }
                    i <- i + 1
                }
                return sum
            }
            resultPoly <- runPoly(10)
            resultOverloaded <- Calculator().compute(3)
            resultNamed <- Calculator().value(1, y: 2)
            """;
        var vm = new VM(CompileCode(code));
        vm.Execute();
        Assert.Equal(60, Convert.ToInt32(vm.GetGlobalVariable("resultPoly")));
        Assert.Equal(129, Convert.ToInt32(vm.GetGlobalVariable("resultOverloaded")));
        Assert.Equal(21, Convert.ToInt32(vm.GetGlobalVariable("resultNamed")));
    }

    [Fact]
    public void CompiledPath_SharedBytecodeAcrossVmsKeepsGlobalsIsolated()
    {
        const string code = """
            base <- 10
            func readAndBump(delta:int) -> int {
                total <- 0
                i <- 0
                while i < 3 {
                    total <- total + base
                    base <- base + delta
                    i <- i + 1
                }
                return total
            }
            result <- readAndBump(1)
            """;
        var file = CompileCode(code);
        var vm1 = new VM(file);
        vm1.Execute();
        Assert.Equal(33, Convert.ToInt32(vm1.GetGlobalVariable("result")));
        Assert.Equal(13, Convert.ToInt32(vm1.GetGlobalVariable("base")));

        var vm2 = new VM(file);
        vm2.Execute();
        Assert.Equal(33, Convert.ToInt32(vm2.GetGlobalVariable("result")));
        Assert.Equal(13, Convert.ToInt32(vm2.GetGlobalVariable("base")));

        var readAndBump = file.Functions.First(f => f.Name == "readAndBump");
        var vm1Result = Convert.ToInt32(vm1.ExecuteFunction(readAndBump, [1]));
        Assert.Equal(42, vm1Result);
        Assert.Equal(16, Convert.ToInt32(vm1.GetGlobalVariable("base")));
        Assert.Equal(13, Convert.ToInt32(vm2.GetGlobalVariable("base")));
    }

    [Fact]
    public void CompiledDynamicCallInlineGuard_FallsBackWhenGlobalIsRebound()
    {
        const string code = """
            adder <- (x:int) -> { return x + 1 }
            other <- (x:int) -> { return x * 10 }
            func run(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + adder(i)
                    i <- i + 1
                }
                return sum
            }
            first <- run(3)
            adder <- other
            second <- run(3)
            """;
        var vm = new VM(CompileCode(code));
        vm.Execute();
        Assert.Equal(6, Convert.ToInt32(vm.GetGlobalVariable("first")));
        Assert.Equal(30, Convert.ToInt32(vm.GetGlobalVariable("second")));
    }

    [Fact]
    public void CompiledHotFunctions_ActuallyPopulateCompiledCacheWithoutFallback()
    {
        const string code = """
            func addOne(x:int) -> int {
                return x + 1
            }
            func sumLoop(n:int) -> int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + addOne(i)
                    i <- i + 1
                }
                return sum
            }
            result <- sumLoop(100)
            """;
        var file = CompileCode(code);
        var vm = new VM(file);
        vm.Execute();
        Assert.Equal(5050, Convert.ToInt32(vm.GetGlobalVariable("result")));

        var sumLoop = file.Functions.First(f => f.Name == "sumLoop");
        var cacheField = sumLoop.GetType().GetField(
            "VmCompiledCache",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        Assert.NotNull(cacheField);
        var cacheEntry = cacheField.GetValue(sumLoop);
        Assert.NotNull(cacheEntry);
        var compiledField = cacheEntry.GetType().GetField("Compiled");
        Assert.NotNull(compiledField);
        Assert.NotNull(compiledField.GetValue(cacheEntry));
    }
}
