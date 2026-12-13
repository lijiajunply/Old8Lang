using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Generators;

/// <summary>
/// 同进程连续编译探针：历史上 IL 异步生成器在 xUnit 同进程连续编译两段程序时
/// 偶发提前结束（消费数少于源生成器条数）。本用例在单个测试进程内重复
/// 「先编译执行一段简单 IL 程序，再编译执行 async for + yield 转发管线」，
/// 断言第二段每次消费的总数都等于 10；不复现即作为后续回归入口保留。
/// </summary>
[Collection("Sequential")]
public class AsyncGeneratorSameProcessProbeTests
{
    private const string FirstProgram = """
        func add(a: int, b: int) -> int {
            return a + b
        }
        PrintLine(add(20, 22))
        """;

    private const string SecondProgram = """
        async func produce() -> stream {
            for i in [1~10] {
                yield i
            }
        }

        async func outer() -> stream {
            async for v in produce() {
                yield v
            }
        }

        async func consume() -> int {
            count <- 0
            async for x in outer() {
                count <- count + 1
            }
            return count
        }

        PrintLine(await consume())
        """;

    private static string CaptureOutput(Action execute)
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            execute();
            return writer.ToString().Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    private static string RunIl(string code, string moduleName)
    {
        // IL 编译阶段可能输出编译信息，先编译再捕获执行输出，只比较程序输出
        var interpreter = new LangInterpreter();
        var program = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), moduleName, interpreter);
        return CaptureOutput(program);
    }

    [Fact]
    public void ConsecutiveIlCompilations_AsyncGeneratorPipelineConsumesAllItems()
    {
        var failures = new List<string>();
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var first = RunIl(FirstProgram, "same_process_probe_first");
            if (first != "42")
            {
                failures.Add($"iteration {iteration} first program: '{first}'");
            }

            var second = RunIl(SecondProgram, "same_process_probe_second");
            if (second != "10")
            {
                failures.Add($"iteration {iteration} async generator pipeline: '{second}'");
            }
        }

        Assert.True(failures.Count == 0,
            $"同进程连续编译出现提前结束/错误输出：{string.Join("; ", failures)}");
    }
}
