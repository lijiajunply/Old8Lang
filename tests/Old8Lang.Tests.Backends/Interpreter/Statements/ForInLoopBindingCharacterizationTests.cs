using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Statements;

/// <summary>
/// P4 特征测试：解释器 for-in / async for-in 的循环变量绑定与每轮作用域。
/// 锁定即将抽取的绑定辅助所依赖的可观察行为：单标识符、字典键值对元组、
/// 元组解构、非元组多标识符回落首个标识符、标准路径的按轮作用域（SetLocal）
/// 与 async for-in 的外层同名变量更新（Set）。
/// </summary>
[Collection("Sequential")]
public class ForInLoopBindingCharacterizationTests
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
    public void ListSource_SingleIdentifier_IteratesInOrder()
    {
        Assert.Equal("15", Run("""
            total <- 0
            for item in [3, 5, 7] {
                total <- total + item
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void DictionarySource_TwoIdentifiers_UnpacksKeyAndValue()
    {
        Assert.Equal("3", Run("""
            dict <- {"a": 1, "b": 2}
            total <- 0
            for key, value in dict {
                total <- total + value
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void DictionarySource_SingleIdentifier_BindsEvaluatedPairTuple()
    {
        // 标准路径在绑定前先求值元组，否则 ItemValues 为空、pair[0] 读不到键。
        Assert.Equal("a=1", Run("""
            dict <- {"a": 1}
            seen <- ""
            for pair in dict {
                seen <- pair[0] + "=" + pair[1].ToStr()
            }
            PrintLine(seen)
            """));
    }

    [Fact]
    public void TupleListSource_TwoIdentifiers_DestructuresEachPair()
    {
        Assert.Equal("10", Run("""
            pairs <- [(1, 2), (3, 4)]
            total <- 0
            for a, b in pairs {
                total <- total + a + b
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void NonTupleSource_TwoIdentifiers_BindsFirstIdentifierOnly()
    {
        // 解释器对非元组的多标识符来源只绑定首个标识符（不抛错，区别于 VM）。
        Assert.Equal("11", Run("""
            total <- 0
            for a, b in [5, 6] {
                total <- total + a
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void StandardLoop_SameNameOuterVariableIsNotUpdated()
    {
        // 标准路径用 SetLocal 把循环变量绑定在本轮子作用域，外层同名变量保持不变。
        Assert.Equal("99", Run("""
            i <- 99
            for i in [1, 2] {
            }
            PrintLine(i.ToStr())
            """));
    }

    [Fact]
    public void DiscardIdentifier_RunsBodyWithoutBinding()
    {
        Assert.Equal("3", Run("""
            count <- 0
            for _ in [1, 2, 3] {
                count <- count + 1
            }
            PrintLine(count.ToStr())
            """));
    }

    [Fact]
    public void GeneratorFunction_ForInOverList_YieldsAcrossRounds()
    {
        Assert.Equal("60", Run("""
            func gen() {
                for x in [1, 2, 3] {
                    yield x * 10
                }
            }
            total <- 0
            for v in gen() {
                total <- total + v
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void GeneratorFunction_ForInOverDictionary_UnpacksPairs()
    {
        Assert.Equal("3", Run("""
            func gen() {
                for k, v in {"a": 1, "b": 2} {
                    yield v
                }
            }
            total <- 0
            for v in gen() {
                total <- total + v
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void AsyncForIn_SameNameOuterVariableIsUpdated()
    {
        // async for-in 标准路径用 Set 绑定，会更新外层同名变量。
        Assert.Equal("2", Run("""
            i <- 99
            async for i in [1, 2] {
            }
            PrintLine(i.ToStr())
            """));
    }

    [Fact]
    public void AsyncForIn_AsyncStreamWithTupleElements_UnpacksPairs()
    {
        Assert.Equal("10", Run("""
            stream <- async {
                yield (1, 2)
                yield (3, 4)
            }
            total <- 0
            async for a, b in stream {
                total <- total + a + b
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void ForInOverAsyncGenerator_SingleIdentifier_SumsAllValues()
    {
        Assert.Equal("6", Run("""
            async func gen() -> stream {
                yield 1
                yield 2
                yield 3
            }
            total <- 0
            for x in gen() {
                total <- total + x
            }
            PrintLine(total.ToStr())
            """));
    }

    [Fact]
    public void AsyncForInOverAsyncGenerator_SingleIdentifier_SumsAllValues()
    {
        Assert.Equal("3", Run("""
            async func gen() -> stream {
                yield 1
                yield 2
            }
            total <- 0
            async for x in gen() {
                total <- total + x
            }
            PrintLine(total.ToStr())
            """));
    }
}