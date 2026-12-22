using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Backends.Compiler.Modules.AdvancedImport;

/// <summary>
/// 懒导入语法测试
/// </summary>
public class LazyImportSyntaxTestRetainedTests(ITestOutputHelper output)
{

    [Fact]
    public void LazyImportWithAlias_ShouldBeParsed()
    {
        // 测试带别名的懒导入语法
        var tempDir = Path.Combine(
            TemporaryDirectory.ProcessScopedRoot("old8lang-module-tests"),
            "Compiler_LazyImportSyntaxTest"
        );
        Directory.CreateDirectory(tempDir);

        // 创建测试模块
        var testModule = @"
value <- 42
";
        var modulePath = Path.Combine(tempDir, "test_alias_module.old8");
        File.WriteAllText(modulePath, testModule);

        // 测试带别名的懒导入语法
        var testContent = @"
lazy import ""test_alias_module"" as tm
result <- tm.value
";
        var testFilePath = Path.Combine(tempDir, "lazy_alias_test.old8");
        File.WriteAllText(testFilePath, testContent);

        try
        {
            var interpreter = new LangInterpreter();

            var code = File.ReadAllText(testFilePath);
            output.WriteLine($"Testing alias code: {code}");

            var ast = interpreter.Build(code, testFilePath);
            var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, testFilePath, interpreter);

        // Assert - 验证编译成功
        Assert.NotNull(compiledAction);

        // 执行编译后的代码 - 验证执行不抛出异常
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);

            var result = interpreter.Manager.GetValue(new LangId("result"));
            Assert.NotNull(result);
            Assert.IsType<IntLangValue>(result);
            Assert.Equal(42, ((IntLangValue)result).Value);

            output.WriteLine("Lazy import with alias executed successfully!");
        }
        catch (Exception ex)
        {
            output.WriteLine($"Execution exception: {ex.Message}");
            output.WriteLine($"Stack trace: {ex.StackTrace}");
            throw;
        }
        finally
        {
            try
            {
                File.Delete(modulePath);
                File.Delete(testFilePath);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略清理错误
            }
        }
    }
}