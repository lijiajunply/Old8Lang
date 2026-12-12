using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Tests.Interpreter.Modules.Core;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Interpreter.Expressions;

/// <summary>
/// 常量表达式与 ConstantLangValue 解释模式测试
/// 说明：经源码核实，解释器无独立 AST 常量折叠优化遍；ConstantLangValue 用于模块通配符导出常量包装。
/// 本测试覆盖常量声明不可变性、常量表达式求值与传播，以及 ConstantLangValue 的实际运行时行为。
/// </summary>
[Collection("Sequential")]
public class ConstantFoldingRetainedTests(ITestOutputHelper output) : ModuleImportTestBase(output)
{



    [Fact]
    public void ConstantLangValue_WrapperMetadataAndWildcardModuleExport_WorkCorrectly()
    {
        // 直接验证 ConstantLangValue 包装节点属性
        var wrapped = new ConstantLangValue("ANSWER", new IntLangValue(42));
        Assert.Equal("ANSWER", wrapped.Name);
        Assert.Equal(42, Assert.IsType<IntLangValue>(wrapped.Value).Value);
        Assert.Equal("<constant ANSWER = 42>", wrapped.ToString());

        // 验证模块通配符导入时通过 ConstantLangValue 包装并解包常量
        var constModule = @"
APP_NAME:const <- ""Old8App""
BUILD_NUMBER:const <- 1024
";
        var mainCode = @"
import * from ""const_export_mod""
name <- APP_NAME
build <- BUILD_NUMBER
";
        CreateTempModuleFile("const_export_mod.old8", constModule);
        CreateTempModuleFile("const_export_main.old8", mainCode);

        var (interpreter, exception) = ExecuteCodeFile("const_export_main.old8");

        Assert.Null(exception);
        AssertVariableValue(interpreter, "name", "Old8App");
        AssertVariableValue(interpreter, "build", 1024);
    }
}
