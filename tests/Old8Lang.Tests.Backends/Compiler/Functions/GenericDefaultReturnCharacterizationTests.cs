using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Functions;

/// <summary>
/// 泛型函数特化的默认返回值特征测试：函数体最后一条不是 return 时，
/// IL 特化按返回类型发射默认值（int→0、string→null、其他值类型→Initobj）。
/// </summary>
[Collection("Sequential")]
public class GenericDefaultReturnCharacterizationTests
{
    private static LangValueType RunIl(string code, string globalName)
    {
        var host = new Old8HostBuilder().Build();
        var interpreter = host.CreateInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code), "generic_default_return.old8", interpreter);
        action();
        return Assert.IsAssignableFrom<LangValueType>(interpreter.Manager.GetValue(new LangId(globalName)));
    }

    [Fact]
    public void GenericFunction_NoReturn_IntDefaultIsZero()
    {
        var value = RunIl(
            """
            func skip<T>(x: T) -> T {
                PrintLine("s")
            }
            result <- skip<int>(1)
            """,
            "result");

        Assert.Equal(0, Assert.IsType<IntLangValue>(value).Value);
    }

    [Fact]
    public void GenericFunction_NoReturn_StringDefaultIsNull()
    {
        var value = RunIl(
            """
            func skip<T>(x: T) -> T {
                PrintLine("s")
            }
            result <- skip<string>("a")
            """,
            "result");

        // IL 发射 Ldnull，回写全局槽位后按 null 值处理。
        Assert.IsType<NullLangValue>(value);
    }

    [Fact]
    public void GenericFunction_NoReturn_OtherValueTypeDefaultIsInitobj()
    {
        var value = RunIl(
            """
            func skip<T>(x: T) -> T {
                PrintLine("s")
            }
            result <- skip<char>('a')
            """,
            "result");

        Assert.Equal('\0', Assert.IsType<CharLangValue>(value).Value);
    }
}