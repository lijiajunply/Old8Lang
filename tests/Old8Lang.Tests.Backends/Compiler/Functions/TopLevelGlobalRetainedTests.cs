using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Functions;

/// <summary>
/// IL 模式下具名函数访问顶层变量的回归测试。
/// </summary>
/// <remarks>
/// 顶层变量默认是 <c>OldLangRun</c> 的局部变量；被函数体引用的变量必须提升为运行期全局槽位，
/// 否则编译函数体会报「变量未声明」，或者把顶层 LocalBuilder 错用到另一个动态方法里。
/// </remarks>
public class TopLevelGlobalRetainedTests
{
    private static LangInterpreter CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
        compiledAction();
        return interpreter;
    }

    private static int GetInt(LangInterpreter interpreter, string name)
    {
        var value = interpreter.Manager.GetValue(new LangId(name));
        Assert.IsType<IntLangValue>(value);
        return ((IntLangValue)value!).Value;
    }









    [Fact]
    public void ClassFieldInitializer_ReadsTopLevelVariable()
    {
        var interpreter = CompileAndRun("""
            shared <- 5
            class Counter {
                value <- shared + 1
                func get() -> int { return this.value }
            }
            counter <- Counter()
            result <- counter.get()
            """);

        Assert.Equal(6, GetInt(interpreter, "result"));
    }



    [Fact]
    public void GlobalValues_AreResetForEachExecution()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("""
            counter <- 0
            func inc() -> void { counter <- counter + 1 }
            inc()
            """);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        compiledAction();
        Assert.Equal(1, GetInt(interpreter, "counter"));

        compiledAction();
        Assert.Equal(1, GetInt(interpreter, "counter"));
    }

    [Fact]
    public void ReadingUnassignedGlobal_ThrowsNameError()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("""
            func read() -> int {
                return later
            }
            read()
            later <- 1
            """);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Assert.Throws<NameError>(() => compiledAction());
        Assert.Contains("later", exception.Message);
    }
}
