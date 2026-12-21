using Old8Lang.Compiler;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// 字段-only mixin 的字段初始化编译进独立方法：它引用的顶层变量必须进入全局槽位，
/// 不能因为解析器语法特征提示漏报 mixin 而跳过函数引用收集。
/// </summary>
public class MixinFieldTopLevelReferenceGlobalAnalysisTests
{
    [Fact]
    public void FieldOnlyMixin_ReferencingTopLevelVariable_PromotesToGlobalSlot()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("""
            x <- 1
            mixin M {
                public y:int <- x
            }
            """);

        var scope = GlobalVariableAnalysis.Analyze(ast, "mixin_field", interpreter);

        Assert.Contains("x", scope.SlotNames);
    }

    [Fact]
    public void OmittedFuncKeyword_ReferencingTopLevelVariable_PromotesToGlobalSlot()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("""
            x <- 1
            add(a: int) -> int { return a + x }
            """);

        var scope = GlobalVariableAnalysis.Analyze(ast, "omitted_func", interpreter);

        Assert.Contains("x", scope.SlotNames);
    }

    [Fact]
    public void Lambda_ReferencingTopLevelVariable_PromotesToGlobalSlot()
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build("""
            x <- 1
            f <- (b: int) -> int { return b + x }
            """);

        var scope = GlobalVariableAnalysis.Analyze(ast, "lambda", interpreter);

        Assert.Contains("x", scope.SlotNames);
    }
}
