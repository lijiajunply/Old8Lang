using System.Diagnostics;
using System.Text;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Debugger;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Benchmarks.Tools;

/// <summary>
/// 阶段 2 专用诊断：按不同迭代规模拆解 VM 对象创建、字段读、字段写、单态方法调用、多态方法调用的精确分配斜率（B/op）与字节码。
/// </summary>
public static class VmObjectAllocationDiagnostics
{
    public static void Run()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var host = builder.Build();
        host.InstallAsDefault();

        var cases = new (string Name, Func<int, string> CodeFactory, int SmallN, int LargeN)[]
        {
            ("GetField_Only", BuildGetFieldCode, 1_000, 20_000),
            ("SetField_Only", BuildSetFieldCode, 1_000, 20_000),
            ("EmptyMethodCall_Monomorphic", BuildEmptyMethodCallCode, 1_000, 20_000),
            ("CounterAdd_FieldAndMethod", BuildCounterAddCode, 1_000, 20_000),
            ("PolymorphicDispatch_2Types", BuildPolymorphicDispatchCode, 1_000, 10_000),
            ("PolymorphicDirect_NoWrapper", BuildPolymorphicDirectCode, 1_000, 10_000),
            ("ObjectCreate_NoInit", BuildObjectCreateNoInitCode, 1_000, 10_000),
            ("ObjectCreate_WithInit", BuildObjectCreateWithInitCode, 1_000, 10_000),
        };

        Console.WriteLine("| Scenario | Small N | Small Alloc (B) | Large N | Large Alloc (B) | Slope (B/op) | Large Time (ms) |");
        Console.WriteLine("|---|---:|---:|---:|---:|---:|---:|");

        foreach (var (name, factory, smallN, largeN) in cases)
        {
            var (smallAlloc, _) = MeasureVm(host, factory(smallN));
            var (largeAlloc, largeMs) = MeasureVm(host, factory(largeN));
            double slope = (double)(largeAlloc - smallAlloc) / (largeN - smallN);
            Console.WriteLine($"| {name} | {smallN} | {smallAlloc:N0} | {largeN} | {largeAlloc:N0} | {slope:F2} | {largeMs:F3} |");
        }

        Console.WriteLine();
        Console.WriteLine("=== CounterAdd 字节码反汇编 ===");
        var interp = host.CreateInterpreter();
        var ast = interp.Build(BuildCounterAddCode(20_000));
        var bc = host.CreateBytecodeCompiler().Compile(ast);
        foreach (var fn in bc.Functions)
        {
            Console.WriteLine($"--- Function: {fn.Name} (Params=[{string.Join(",", fn.Parameters)}], ParamTypes=[{string.Join(",", fn.ParameterTypes)}], Ret={fn.ReturnType}, Locals={fn.LocalCount}) ---");
            for (int i = 0; i < fn.Instructions.Count; i++)
            {
                var ins = fn.Instructions[i];
                Console.WriteLine($"  {i:D3}: {ins.OpCode} {FormatOperand(ins.Operand)}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== 单独检查 Worker.ping 方法与 Counter.add 方法 ===");
        foreach (var (label, code) in new[] { ("Worker.ping", BuildEmptyMethodCallCode(10)), ("PolyDirect", BuildPolymorphicDirectCode(10)) })
        {
            var i2 = host.CreateInterpreter();
            var a2 = i2.Build(code);
            var b2 = host.CreateBytecodeCompiler().Compile(a2);
            var vm2 = host.CreateVirtualMachine(b2);
            vm2.Execute();
            Console.WriteLine($"[{label}] Classes: {string.Join(", ", b2.Classes.Select(c => $"{c.Name}(Methods={string.Join("/", c.Methods.Select(m => $"{m.Name}:{m.AccessModifier}:P={m.Function.Parameters.Count}:PT=[{string.Join(";", m.Function.ParameterTypes)}]:Fast={m.Function.TryGetPositionalFastCallTypeKinds(m.Function.Parameters.Count, out _)}"))})"))}");
            foreach (var f in b2.Functions)
            {
                foreach (var ins in f.Instructions)
                {
                    if (ins.OpCode == Old8Lang.Bytecode.Core.OpCode.CallMethod)
                    {
                        var icField = typeof(Old8Lang.Bytecode.Core.Instruction).GetField("InlineCache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                        var icVal = icField?.GetValue(ins);
                        var primaryField = icVal?.GetType().GetField("_primary", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        var primaryVal = primaryField?.GetValue(icVal);
                        var canFast = primaryVal?.GetType().GetField("CanFastPositional")?.GetValue(primaryVal);
                        var expArgs = primaryVal?.GetType().GetField("ExpectedArgCount")?.GetValue(primaryVal);
                        Console.WriteLine($"  [{label}] {f.Name}: CallMethod {FormatOperand(ins.Operand)} -> InlineCache={icVal?.GetType().Name ?? "null"}, CanFast={canFast}, ExpectedArgs={expArgs}");
                    }
                }
            }
        }
    }

    private static string FormatOperand(object? operand)
    {
        if (operand is object[] arr)
        {
            return "[" + string.Join(", ", arr.Select(static x => x?.ToString() ?? "null")) + "]";
        }
        return operand?.ToString() ?? "";
    }

    private static (long AllocBytes, double ElapsedMs) MeasureVm(Old8Host host, string code)
    {
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var bc = host.CreateBytecodeCompiler().Compile(ast);

        // 预热
        host.CreateVirtualMachine(bc).Execute();

        // 测量（纯热执行）
        var vm = host.CreateVirtualMachine(bc);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        vm.Execute();
        sw.Stop();
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        return (allocAfter - allocBefore, sw.Elapsed.TotalMilliseconds);
    }

    private static string BuildGetFieldCode(int n) => $$"""
        class Box {
            public value:int <- 42
        }
        func run(n:int) -> int {
            b:Box <- Box()
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- sum + b.value
                i <- i + 1
            }
            return sum
        }
        result:int <- run({{n}})
        """;

    private static string BuildSetFieldCode(int n) => $$"""
        class Box {
            public value:int <- 0
        }
        func run(n:int) -> int {
            b:Box <- Box()
            i:int <- 0
            while i < n {
                b.value <- i
                i <- i + 1
            }
            return b.value
        }
        result:int <- run({{n}})
        """;

    private static string BuildEmptyMethodCallCode(int n) => $$"""
        class Worker {
            public func ping(x:int) -> int {
                return x + 1
            }
        }
        func run(n:int) -> int {
            w:Worker <- Worker()
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- sum + w.ping(1)
                i <- i + 1
            }
            return sum
        }
        result:int <- run({{n}})
        """;

    private static string BuildCounterAddCode(int n) => $$"""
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
        result:int <- run({{n}})
        """;

    private static string BuildPolymorphicDispatchCode(int n) => $$"""
        class Shape {
            public func score(x:int) -> int { return x }
        }
        class Circle extends Shape {
            public func score(x:int) -> int { return x + 1 }
        }
        class Square extends Shape {
            public func score(x:int) -> int { return x + 2 }
        }
        func invokeScore(s:Shape, x:int) -> int {
            return s.score(x)
        }
        func run(n:int) -> int {
            c:Shape <- Circle()
            sq:Shape <- Square()
            sum:int <- 0
            i:int <- 0
            while i < n {
                if i % 2 == 0 {
                    sum <- sum + invokeScore(c, i)
                } else {
                    sum <- sum + invokeScore(sq, i)
                }
                i <- i + 1
            }
            return sum
        }
        result:int <- run({{n}})
        """;

    private static string BuildPolymorphicDirectCode(int n) => $$"""
        class Shape {
            public func score(x:int) -> int { return x }
        }
        class Circle extends Shape {
            public func score(x:int) -> int { return x + 1 }
        }
        class Square extends Shape {
            public func score(x:int) -> int { return x + 2 }
        }
        func run(n:int) -> int {
            c:Shape <- Circle()
            sq:Shape <- Square()
            sum:int <- 0
            i:int <- 0
            while i < n {
                s:Shape <- c
                if i % 2 == 1 {
                    s <- sq
                }
                sum <- sum + s.score(i)
                i <- i + 1
            }
            return sum
        }
        result:int <- run({{n}})
        """;

    private static string BuildObjectCreateNoInitCode(int n) => $$"""
        class Point {
            public x:int <- 0
            public y:int <- 0
        }
        func run(n:int) -> int {
            total:int <- 0
            i:int <- 0
            while i < n {
                p:Point <- Point()
                total <- total + p.x
                i <- i + 1
            }
            return total
        }
        result:int <- run({{n}})
        """;

    private static string BuildObjectCreateWithInitCode(int n) => $$"""
        class Point {
            public x:int <- 0
            public y:int <- 0
            func init(px:int, py:int) -> void {
                this.x <- px
                this.y <- py
            }
            public func sum() -> int {
                return this.x + this.y
            }
        }
        func run(n:int) -> int {
            total:int <- 0
            i:int <- 0
            while i < n {
                p:Point <- Point(i, 1)
                total <- total + p.sum()
                i <- i + 1
            }
            return total
        }
        result:int <- run({{n}})
        """;
}
