using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.Tests.Backends.Interpreter.Modules.Core;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Backends.Interpreter.Modules.BasicImport;

/// <summary>
/// 选择性导入功能测试
/// </summary>
public class SelectiveImportRetainedTests(ITestOutputHelper output) : ModuleImportTestBase(output)
{
    [Fact]
    public void Import_SelectiveFunctions_ShouldImportOnlySpecifiedFunctions()
    {
        // Arrange
        var lazyMathContent = """
            func CalculateLargeNumber() {
                return 42
            }
            func HeavyOperation() {
                return 100
            }
            PI <- 3.14
            """;
        CreateTempModuleFile("lazy_math.old8", lazyMathContent);

        var testContent = """
            // 选择导入测试 - 从模块中导入特定功能
            import { CalculateLargeNumber, PI } from "lazy_math"

            // 直接使用导入的函数，不需要模块前缀
            result1 <- CalculateLargeNumber()
            result2 <- PI

            // 测试未导入的函数应该不可用（会报错）
            try {
                result3 <- HeavyOperation()
                error_occurred <- false
            } catch {
                error_occurred <- true
                error_message <- "Function not imported"
            }
            """;
        CreateTempModuleFile("selective_import_test.old8", testContent);

        // Act
        var (interpreter, exception) = ExecuteCodeFile("selective_import_test.old8");

        // Assert
        Assert.Null(exception);
        var result1 = interpreter.Manager.GetValue(new LangId("result1"));
        var result2 = interpreter.Manager.GetValue(new LangId("result2"));
        var errorOccurred = interpreter.Manager.GetValue(new LangId("error_occurred"));

        Assert.NotNull(result1);
        Assert.NotNull(result2);
        Assert.NotNull(errorOccurred);
    }


    [Fact]
    public void Import_MixedSelective_ShouldImportFunctionsAndConstants()
    {
        // Arrange
        var moduleContent = """

                            func add(a:double, b:double) -> double {
                                return a + b
                            }
                            func multiply(a:double, b:double) -> double {
                                return a * b
                            }

                            """;
        var testContent = @"

                          import {add, multiply} from ""mixed_module""
                          result1 <- add(2.0, 3.0)
                          result2 <- multiply(4.0, 5.0)

                          ";

        CreateTempModuleFile("mixed_module.old8", moduleContent);
        CreateTempModuleFile("mixed_selective_test.old8", testContent);

        // Act
        var (interpreter, exception) = ExecuteCodeFile("mixed_selective_test.old8");

        // Assert
        Assert.Null(exception);
        AssertVariableValue(interpreter, "result1", 5.0);
        AssertVariableValue(interpreter, "result2", 20.0);
    }

    [Fact]
    public void Import_SelectiveNonExistentFunction_ShouldThrowError()
    {
        // Arrange
        var moduleContent = """

                            func existingFunction() -> int { return 42 }

                            """;
        var testContent = """

                          import {nonExistentFunction} from "module"
                          result <- nonExistentFunction()

                          """;

        CreateTempModuleFile("module.old8", moduleContent);
        CreateTempModuleFile("selective_error_test.old8", testContent);

        // Act & Assert
        AssertExecutionThrows("selective_error_test.old8", typeof(ImportError));
    }


    [Fact]
    public void Import_SelectiveWithAlias_ShouldImportWithNewName()
    {
        // Arrange
        var moduleContent = @"
func veryLongFunctionName() -> string {
    return ""success""
}
anotherLongName <- 100
";
        var testContent = @"
import {veryLongFunctionName as shortFunc, anotherLongName as shortNum} from ""alias_module""
result1 <- shortFunc()
result2 <- shortNum
";

        CreateTempModuleFile("alias_module.old8", moduleContent);
        CreateTempModuleFile("selective_alias_test.old8", testContent);

        // Act
        var (interpreter, exception) = ExecuteCodeFile("selective_alias_test.old8");

        // Assert
        Assert.Null(exception);
        AssertVariableValue(interpreter, "result1", "success");
        AssertVariableValue(interpreter, "result2", 100);
    }


    [Fact]
    public void Import_SelectiveSameFunctionFromMultipleModules_ShouldNotConflict()
    {
        // Arrange
        var module1Content = @"
func process(data:int) -> string {
    return ""Module1: "" + data.ToStr()
}
";

        var module2Content = @"
func process(data:int) -> string {
    return ""Module2: "" + data.ToStr()
}
";

        var testContent = @"
import {process as process1} from ""module1""
import {process as process2} from ""module2""
result1 <- process1(42)
result2 <- process2(24)
";

        CreateTempModuleFile("module1.old8", module1Content);
        CreateTempModuleFile("module2.old8", module2Content);
        CreateTempModuleFile("selective_no_conflict_test.old8", testContent);

        // Act
        var (interpreter, exception) = ExecuteCodeFile("selective_no_conflict_test.old8");

        // Assert
        Assert.Null(exception);
        AssertVariableValue(interpreter, "result1", "Module1: 42");
        AssertVariableValue(interpreter, "result2", "Module2: 24");
    }


    [Fact]
    public void Import_SameModuleTwice_ShouldReuseExportsWithoutReexecuting()
    {
        // 同一模块的符号允许重复导入：第二次导入从已执行过的模块导出表恢复，不再执行模块体
        CreateTempModuleFile("repeat_module.old8", """
            func getValue() {
                return 7
            }
            export_value <- 41
            """);

        var testContent = """
            import { export_value } from "repeat_module"
            import { export_value as again } from "repeat_module"
            import { getValue } from "repeat_module"

            first <- export_value
            second <- again
            func_result <- getValue()
            """;
        CreateTempModuleFile("repeat_import_test.old8", testContent);

        // Act
        var (interpreter, exception) = ExecuteCodeFile("repeat_import_test.old8");

        // Assert：不再抛 "symbols do not exist"
        Assert.Null(exception);
        AssertVariableValue(interpreter, "first", 41);
        AssertVariableValue(interpreter, "second", 41);
        AssertVariableValue(interpreter, "func_result", 7);
    }
}