using System.Text;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Generators;

/// <summary>
/// 同进程连续编译探针：历史上 IL 异步生成器在 xUnit 同进程连续编译两段程序时
/// 偶发提前结束（消费数少于源生成器条数）。本用例在单个测试进程内重复
/// 「先编译执行一段简单 IL 程序，再编译执行 async for + yield 转发管线」及其逆序，
/// 记录每次 yield/恢复与结束，并断言完整序列、数量与总和。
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
                PrintLine("yield:" + v.ToStr())
                yield v
            }
            PrintLine("outer:end")
        }

        async func consume() -> string {
            count <- 0
            total <- 0
            first <- 0
            async for x in outer() {
                if count == 0 {
                    first <- x
                }
                count <- count + 1
                total <- total + x
            }
            return first.ToStr() + ":" + count.ToStr() + ":" + total.ToStr()
        }

        PrintLine("summary:" + await consume())
        """;

    private static readonly string ExpectedPipelineOutput = BuildExpectedPipelineOutput();

    private static string BuildExpectedPipelineOutput()
    {
        var builder = new StringBuilder();
        for (var i = 1; i <= 10; i++)
        {
            builder.Append("yield:").Append(i).Append('\n');
        }

        builder.Append("outer:end\n");
        builder.Append("summary:1:10:55");
        return builder.ToString();
    }

    private static string CaptureOutput(Action execute)
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            execute();
            var output = writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
            return string.Join("\n", output.Split('\n')
                .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                               && !line.StartsWith("[DEBUG]", StringComparison.Ordinal))).Trim();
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
        for (var iteration = 0; iteration < 10; iteration++)
        {
            foreach (var simpleFirst in new[] { true, false })
            {
                var order = simpleFirst ? "simple-first" : "pipeline-first";
                if (simpleFirst)
                {
                    var first = RunIl(FirstProgram, "same_process_probe_first");
                    if (first != "42")
                    {
                        failures.Add($"iteration {iteration} {order} first program: '{first}'");
                    }

                    var second = RunIl(SecondProgram, "same_process_probe_second");
                    if (second != ExpectedPipelineOutput)
                    {
                        failures.Add($"iteration {iteration} {order} async generator pipeline: '{second}'");
                    }
                }
                else
                {
                    var pipeline = RunIl(SecondProgram, "same_process_probe_second");
                    if (pipeline != ExpectedPipelineOutput)
                    {
                        failures.Add($"iteration {iteration} {order} async generator pipeline: '{pipeline}'");
                    }

                    var simple = RunIl(FirstProgram, "same_process_probe_first");
                    if (simple != "42")
                    {
                        failures.Add($"iteration {iteration} {order} simple program: '{simple}'");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0,
            $"同进程连续编译出现提前结束/错误输出：{string.Join("; ", failures)}");
    }
}
