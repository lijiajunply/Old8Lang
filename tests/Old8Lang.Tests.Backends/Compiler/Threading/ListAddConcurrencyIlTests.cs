using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Threading;

/// <summary>
/// IL 模式并发 List.Add 的写入完整性回归（共享全局 List&lt;object?&gt; 路径）。
/// </summary>
/// <remarks>
/// IL 的 spawn 会把列表实参marshal成副本，函数内看不到共享写入；
/// 因此并发共享必须通过全局列表复现（与 VM 的传参共享语义不同）。
/// </remarks>
[Collection("Sequential")]
public class ListAddConcurrencyIlTests
{
    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentListAdds_TypedGlobalList_NoLostWrites()
    {
        const string code = """
            failed <- 0
            results:list <- {}

            func adder(id:int) -> void {
                for i in [1~200] {
                    results.Add(id)
                }
            }

            for round in [1~10] {
                results <- {}
                t1 <- spawn(adder, 1)
                t2 <- spawn(adder, 2)
                t3 <- spawn(adder, 3)
                t1.Start()
                t2.Start()
                t3.Start()
                t1.Join()
                t2.Join()
                t3.Join()
                if results.Count() != 600 {
                    failed <- failed + 1
                }
            }

            Assert.Equal(0, failed)
        """;

        CompileAndRun(code);
    }

    [Trait("Category", "PerformanceSmoke")]
    [Fact]
    public void ConcurrentListAdds_ObjectTypedGlobalList_NoLostWrites()
    {
        const string code = """
            failed <- 0
            results:object <- {}

            func adder(id:int) -> void {
                for i in [1~200] {
                    results.Add(id)
                }
            }

            for round in [1~10] {
                results <- {}
                t1 <- spawn(adder, 1)
                t2 <- spawn(adder, 2)
                t3 <- spawn(adder, 3)
                t1.Start()
                t2.Start()
                t3.Start()
                t1.Join()
                t2.Join()
                t3.Join()
                if results.Count() != 600 {
                    failed <- failed + 1
                }
            }

            Assert.Equal(0, failed)
        """;

        CompileAndRun(code);
    }

    private static void CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        try
        {
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)();
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        }
    }
}
