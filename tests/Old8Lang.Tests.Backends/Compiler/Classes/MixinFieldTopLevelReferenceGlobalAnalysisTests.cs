using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// 字段-only mixin、省略 func 关键字与 lambda 引用顶层变量时，Roslyn 后端都能直接访问模块字段。
/// </summary>
public class MixinFieldTopLevelReferenceGlobalAnalysisTests
{
    private static void CompileAndRun(string code, string path)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, path);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, path, interpreter);
        action();
        var result = Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("r")));
        Assert.Equal(3, result.Value);
    }

    [Fact]
    public void FieldOnlyMixin_ReferencingTopLevelVariable_CompilesAndRuns()
    {
        CompileAndRun("""
            x <- 3
            mixin M {
                public y:int <- x
            }
            class C with M {}
            c <- C()
            r <- c.y
            """, "mixin_field");
    }

    [Fact]
    public void OmittedFuncKeyword_ReferencingTopLevelVariable_CompilesAndRuns()
    {
        CompileAndRun("""
            x <- 1
            add(a: int) -> int { return a + x }
            r <- add(2)
            """, "omitted_func");
    }

    [Fact]
    public void Lambda_ReferencingTopLevelVariable_CompilesAndRuns()
    {
        CompileAndRun("""
            x <- 1
            f <- (b: int) -> int { return b + x }
            r <- f(2)
            """, "lambda");
    }
}
