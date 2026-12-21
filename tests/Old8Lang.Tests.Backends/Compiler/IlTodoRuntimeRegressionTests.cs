using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// 批 11 的 IL 缺陷回归：group join 的分组值在 IL 中的静态类型是 <c>LangValueType</c>，
/// 运行期却是 <c>ListLangValue</c>，因此 <c>g.Length</c> / <c>g.Count()</c> 曾分别报
/// 「类型 LangValueType 没有属性 Length」与「方法 'Count' 未找到」。
/// </summary>
/// <remarks>
/// 修复方式是在 IL 点号访问 / 方法调用处对「静态类型为 LangValueType 的接收者」做运行期回退：
/// 实际值是语言层集合时取 GetLength()，否则抛与解释器一致的 AttributeError。
/// 每条用例都用解释器与 IL 跑同一份代码，用语言层 Assert 对照两个后端的契约。
/// </remarks>
public class IlTodoRuntimeRegressionTests
{
    private static void RunInterpreterAndIl(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();
    }

    [Fact]
    public void GroupJoinGroup_ExposesLength()
    {
        // a 中 1、3 无匹配（空组），2 匹配 1 个，4 匹配 2 个。
        const string code = """
            a <- {1, 2, 3, 4}
            b <- {2, 4, 4, 5}

            res <- from x in a join y in b on x == y into g select g.Length
            Assert.Equal("[0, 1, 0, 2]", res.ToStr())
            Assert.Equal(4, res.Length)
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void GroupJoinGroup_ExposesCountThroughMethodCall()
    {
        const string code = """
            a <- {1, 2, 3, 4}
            b <- {2, 4, 4, 5}

            res <- from x in a join y in b on x == y into g select g.Count()
            Assert.Equal("[0, 1, 0, 2]", res.ToStr())
            Assert.Equal(4, res.Length)
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void GroupJoinGroup_AllEmptyGroups_ReportZero()
    {
        const string code = """
            a <- {1, 3}
            b <- {2, 4}

            res <- from x in a join y in b on x == y into g select g.Length
            Assert.Equal("[0, 0]", res.ToStr())
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void QueryContinuation_SelectInto_GroupValueSupportsLength()
    {
        const string code = """
            a <- {1, 2, 3, 4}
            b <- {2, 4, 4, 5}

            res <- from x in a join y in b on x == y into g select g into h select h.Length
            Assert.Equal("[0, 1, 0, 2]", res.ToStr())

            counts <- from x in a join y in b on x == y into g select g into h select h.Count()
            Assert.Equal("[0, 1, 0, 2]", counts.ToStr())
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void GroupJoinLength_ParticipatesInArithmetic()
    {
        // 推断曾把 LangValueType 参与的 a * 10 当作 int，外层 + 对引用做原生整数加法，
        // 结果变成垃圾值；推断与发射都按 LangValueType 后三模式一致。
        const string code = """
            r <- from a in {1, 2, 3}
                 join b in {1, 2, 3, 4} on a == b % 2 into g
                 select a * 10 + g.Length
            Assert.Equal("[12, 20, 30]", r.ToStr())
            Assert.Equal(12, r[0])
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void GroupByInto_GroupValueSupportsLength()
    {
        const string code = """
            nums <- {1, 2, 3, 4}

            res <- from x in nums group x by x % 2 into g select g.Length
            Assert.Equal("[2, 2]", res.ToStr())
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void NonGroupingQueryAndPlainList_KeepLengthAndCount()
    {
        // 非分组查询结果与列表字面量本来就是集合静态类型，不能被回退改坏。
        const string code = """
            a <- {1, 2, 3, 4}
            b <- {2, 4, 4, 5}

            joined <- from x in a join y in b on x == y select x
            Assert.Equal("[2, 4, 4]", joined.ToStr())
            Assert.Equal(3, joined.Length)
            Assert.Equal(3, joined.Count())

            lst <- {1, 2, 3}
            Assert.Equal(3, lst.Length)
            Assert.Equal(3, lst.Count())
            """;

        RunInterpreterAndIl(code);
    }

    [Fact]
    public void RangeVariableOfNonCollectionKind_StillRejectsLength()
    {
        // join 的 inner 范围变量同样声明为 LangValueType；运行期是整数，
        // 回退不能把它当集合，继续抛与解释器一致的属性错误。
        const string code = """
            a <- {1, 2}
            b <- {2}

            res <- from x in a join y in b on x == y select y.Length
            """;

        var interpreter = new LangInterpreter();
        Assert.Contains("没有属性 'Length'",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() =>
                interpreter.Build(code).Run(interpreter.Manager)).Message);

        var ilInterpreter = new LangInterpreter();
        Assert.Contains("没有属性 'Length'",
            Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)()).Message);
    }
}
