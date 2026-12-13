using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Statements;

/// <summary>
/// P4 特征测试：解释器 try/catch 的匹配、过滤器与变量绑定。
/// 锁定即将抽取的 catch 匹配辅助所依赖的可观察行为：where 过滤器命中/拒绝、
/// 未命名 catch 绑定 exception、无匹配时向外层重抛、生成器上下文的 catch 路径
/// 与 finally 执行。
/// </summary>
[Collection("Sequential")]
public class TryCatchMatchingCharacterizationTests
{
    private static string Run(string code)
    {
        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public void FilterMatches_ExecutesCatch()
    {
        Assert.Equal("filtered:boom", Run("""
            try {
                throw "boom"
            } catch (e) where e == "boom" {
                PrintLine("filtered:" + e)
            } catch (e) {
                PrintLine("fallback")
            }
            """));
    }

    [Fact]
    public void FilterRejects_FallsThroughToNextCatch()
    {
        Assert.Equal("fallback:boom", Run("""
            try {
                throw "boom"
            } catch (e) where e == "nope" {
                PrintLine("filtered")
            } catch (e) {
                PrintLine("fallback:" + e)
            }
            """));
    }

    [Fact]
    public void BareCatch_BindsDefaultExceptionVariable()
    {
        Assert.Equal("boom", Run("""
            try {
                throw "boom"
            } catch {
                PrintLine(exception)
            }
            """));
    }

    [Fact]
    public void NoMatchingTypedCatch_RethrowsToOuterCatch()
    {
        Assert.Equal("outer:boom", Run("""
            try {
                try {
                    throw "boom"
                } catch (KeyError e) {
                    PrintLine("inner-wrong")
                }
            } catch (e) {
                PrintLine("outer:" + e)
            }
            """));
    }

    [Fact]
    public void TypedCatch_NonMatching_FallsThroughToGeneralCatch()
    {
        Assert.Equal("general:boom", Run("""
            try {
                throw "boom"
            } catch (KeyError e) {
                PrintLine("typed-wrong")
            } catch (e) {
                PrintLine("general:" + e)
            }
            """));
    }

    [Fact]
    public void GeneratorContext_FilteredCatch_YieldsFromCatchBlock()
    {
        Assert.Equal("gen:3", Run("""
            func gen() {
                try {
                    throw "boom"
                } catch (e) where e == "boom" {
                    yield 1
                    yield 2
                }
            }
            total <- 0
            for v in gen() {
                total <- total + v
            }
            PrintLine("gen:" + total.ToStr())
            """));
    }

    [Fact]
    public void Finally_RunsAfterMatchedCatch()
    {
        Assert.Equal("caught\nfinally", Run("""
            try {
                try {
                    throw "boom"
                } catch (e) where e == "boom" {
                    PrintLine("caught")
                }
            } finally {
                PrintLine("finally")
            }
            """));
    }
}