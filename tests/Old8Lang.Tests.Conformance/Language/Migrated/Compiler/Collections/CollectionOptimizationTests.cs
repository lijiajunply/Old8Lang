using System.Runtime.Loader;
using Old8Lang.Compiler.Persistence;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Collections;

[Collection("Sequential")]
[Trait("Category", "PerformanceSmoke")]
public class CollectionOptimizationTests
{
    [Theory]
    [InlineData(int.MaxValue, 1)]
    [InlineData(int.MinValue, -1)]
    public void IntegerAccumulatorOverflow_MatchesDynamicCoercion(int left, int right)
    {
        Assert.Throws<OverflowException>(() => IlValueBridge.CoerceDynamic(IlDynamicArithmetic.Add(left, right), typeof(int)));
        Assert.Throws<OverflowException>(() => IlDynamicArithmetic.AddIntObjectToInt(left, right));
        Assert.Throws<OverflowException>(() => IlDynamicArithmetic.AddObjectIntToInt(left, right));
    }

    private sealed class WrappedSum : Runtime.LangObject
    {
        public override object _add(object? other) => new AST.Expression.Value.IntLangValue(7);
    }

    [Fact]
    public void DynamicAccumulatorFallback_PreservesWrappedOperatorResult()
    {
        var value = new WrappedSum();
        Assert.Equal(7, IlValueBridge.CoerceDynamic(IlDynamicArithmetic.Add(value, 1), typeof(int)));
        Assert.Equal(7, IlDynamicArithmetic.AddObjectIntToInt(value, 1));
    }

    [Theory]
    [InlineData(2.5)]
    [InlineData("2")]
    public void DynamicAccumulatorFallback_MatchesGeneralPath(object value)
    {
        Assert.Equal(IlValueBridge.CoerceDynamic(IlDynamicArithmetic.Add(1, value), typeof(int)),
            IlDynamicArithmetic.AddIntObjectToInt(1, value));
        Assert.Equal(IlValueBridge.CoerceDynamic(IlDynamicArithmetic.Add(value, 1), typeof(int)),
            IlDynamicArithmetic.AddObjectIntToInt(value, 1));
    }

    public static IEnumerable<object[]> SemanticCases()
    {
        yield return ["""
            func next(calls:list) -> int {
                calls[0] <- calls[0] + 1
                return calls[0]
            }
            func run() -> int {
                values:list <- {}
                alias:list <- values
                calls:list <- {0}
                added <- values.Add(next(calls))
                Assert.Equal(1, added)
                Assert.Equal(1, calls[0])
                alias.Add("text")
                alias.Add(1.5)
                alias.Add(null)
                Assert.Equal(4, values.Count())
                Assert.Equal(4, values.Length)
                Assert.Equal("text", values[1])
                Assert.Equal(1.5, values[2])
                Assert.True(!values.IsEmpty())
                return calls[0]
            }
            Assert.Equal(1, run())
            """];
        yield return ["""
            func run() -> void {
                values:list <- {1.0, 1.00000001, "x"}
                alias:list <- values
                Assert.Equal(1.00000001, values.Remove(1.00000001))
                Assert.Equal(2, alias.Count())
                Assert.Equal(1.0, alias[0])
                Assert.Equal("x", values.Pop())
                alias.Clear()
                Assert.True(values.IsEmpty())
            }
            run()
            """];
        yield return ["""
            class Pair {
                public a:int <- 0
                public b:int <- 0
                func init() -> void { this.b <- 999 }
            }
            fields <- {"a": 7, "b": 8}
            pair <- fields as Pair
            Assert.Equal(7, pair.a)
            Assert.Equal(8, pair.b)
            json <- JsonSerialize(fields)
            restored <- JsonDeserialize(json)
            Assert.True(JsonCompare(json, JsonSerialize(restored)))
            """];
        yield return ["""
            class Bag {
                public func Add(v:int) -> int { return v * 2 }
                public func Count() -> int { return 42 }
            }
            func make() -> object { return Bag() }
            bag <- make()
            Assert.Equal(6, bag.Add(3))
            Assert.Equal(42, bag.Count())
            """];
        yield return ["""
            func sumValues() -> int {
                items:list <- {1, 2, 3}
                left:int <- 0
                right:int <- 0
                for item in items {
                    left <- left + item
                    right <- item + right
                }
                return left * 10 + right
            }
            Assert.Equal(66, sumValues())
            """];
    }

    [Theory]
    [MemberData(nameof(SemanticCases))]
    public void DynamicCollections_InterpreterIlVm(string code)
    {
        var markedCode = code + "\nPrintLine(\"COLLECTION_OK\")\n";
        var interpreterOutput = MigratedConformanceBridge.Interpreter(markedCode);
        var ilOutput = MigratedConformanceBridge.Il(markedCode, "stage4.old8");
        var vmOutput = MigratedConformanceBridge.Vm(markedCode);

        Assert.Equal("COLLECTION_OK\n", interpreterOutput);
        Assert.Equal(interpreterOutput, ilOutput);
        Assert.Equal(interpreterOutput, vmOutput);
    }

    private static string Capture(Action action)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IntegerAccumulator_EmittedOverflowThrows(bool reversed)
    {
        string expression = reversed ? "items[0] + total" : "total + items[0]";
        string code = $$"""
            func run() -> int {
                items:list <- {1}
                total:int <- 2147483647
                total <- {{expression}}
                return total
            }
            result:int <- run()
            """;
        var error = Assert.Throws<Error.Old8Exception>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "overflow.old8"));
        Assert.IsType<OverflowException>(error.InnerException);
    }

    // 集合语义案例与非集合回退均覆盖 DLL 加载和独立进程两类执行边界。
    public static IEnumerable<object[]> PersistedBoundaryCases()
    {
        // 首次定义字段后，从动态集合取值拓宽分析槽位，再作为接收者与实参读取。
        foreach (var (type, initial, value) in new[]
                 { ("int", "0", "3"), ("double", "0.0", "3.5"), ("bool", "false", "true"),
                   ("string", "\"\"", "\"text\"") })
        {
            yield return [$$"""
                sum:{{type}} <- {{initial}}
                values:list <- { {{value}} }
                sum <- values.Pop()
                expected:{{type}} <- {{value}}
                Assert.Equal(expected.ToStr(), sum.ToStr())
                target:object <- {}
                target.Add(sum)
                Assert.Equal(expected, target[0])
                """];
        }
        foreach (var semanticCase in SemanticCases())
        {
            yield return semanticCase;
        }
        yield return ["""
            func value() -> object { return 3 }
            func sum() -> int {
                total:int <- 0
                i:int <- 0
                while i < 100 {
                    total <- total + value()
                    total <- value() + total
                    i <- i + 1
                }
                return total
            }
            Assert.Equal(600, sum())
            """];
    }

    [Theory]
    [MemberData(nameof(PersistedBoundaryCases))]
    public async Task DynamicCollections_PersistedDllAndProcess(string code)
    {
        string directory = Path.Combine(Path.GetTempPath(), $"old8_stage4_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "Stage4.dll");
            var result = MigratedHostInspection.CompilePersistedDll(code + "\nPrintLine(\"PASS\")", new DllCompilationOptions
            {
                OutputPath = path, OutputKind = DllOutputKind.ConsoleApplication,
                GenerateRuntimeConfig = true, GenerateDepsJson = true, CopyRuntimeDependencies = true
            });
            Assert.True(result.Success);
            var context = new AssemblyLoadContext($"Stage4-{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                var entry = context.LoadFromAssemblyPath(path).EntryPoint!;
                entry.Invoke(null, entry.GetParameters().Length == 0 ? null : [Array.Empty<string>()]);
            }
            finally { context.Unload(); }

            var start = new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                WorkingDirectory = directory, RedirectStandardOutput = true,
                RedirectStandardError = true, UseShellExecute = false
            };
            start.ArgumentList.Add(path);
            using var process = System.Diagnostics.Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("阶段 4 DLL 子进程超时");
            }
            Assert.Equal(0, process.ExitCode);
            Assert.Equal("PASS", (await stdout).Trim());
        }
        finally
        {
            // Windows 上 AssemblyLoadContext.Unload 后文件可能短暂占用，清理失败不应掩盖真正的断言错误。
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(100);
                }
            }
        }
    }

}
