using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Modules;

/// <summary>
/// 虚拟机模块导入测试
/// </summary>
public class VMImportTests
{
    private string ExecuteVMCode(string code, string? baseDirectory = null)
    {
        try
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);

            var compiler = new BytecodeCompiler();
            var bytecodeFile = compiler.Compile(ast);

            var originalOut = TestOutput.Out;
            var originalErr = TestOutput.Error;
            using var stringWriter = new StringWriter();
            using var errorWriter = new StringWriter();
            TestOutput.SetOut(stringWriter);
            TestOutput.SetError(errorWriter);

            try
            {
                var vm = new VM(bytecodeFile, baseDirectory);
                vm.Execute();
                var errorOutput = errorWriter.ToString();
                var stdOutput = stringWriter.ToString().Trim();

                // 恢复控制台输出以便调试
                TestOutput.SetOut(originalOut);
                TestOutput.SetError(originalErr);

                if (!string.IsNullOrEmpty(errorOutput))
                {
                    throw new System.Exception($"VM执行错误: {errorOutput}");
                }
                return stdOutput;
            }
            finally
            {
                TestOutput.SetOut(originalOut);
                TestOutput.SetError(originalErr);
            }
        }
        catch (System.Exception ex)
        {
            throw new System.Exception($"执行失败: {ex.Message}", ex);
        }
    }

    [Fact]
    public void SelectiveImport_OfTopLevelVariable_ReturnsValue()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "var_fixture.old8"), """
                helpValue <- 21
                func helpDouble(x:int) -> int {
                    return x * 2
                }
                """);

            var code = """
                import { helpValue, helpDouble } from "var_fixture"
                PrintLine("sel=" + helpValue.ToStr() + "," + helpDouble(2).ToStr())
                """;

            Assert.Equal("sel=21,4", ExecuteVMCode(code, directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void RelativeImport_ResolvesAgainstSourceFile_WhenBaseDirectoryDiffers()
    {
        var sourceDirectory = Directory.CreateTempSubdirectory();
        var baseDirectory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(sourceDirectory.FullName, "helper.old8"), "helpValue <- 21");
            var mainPath = Path.Combine(sourceDirectory.FullName, "main.old8");
            File.WriteAllText(mainPath, """
                import { helpValue } from "./helper.old8"
                PrintLine("sel=" + helpValue.ToStr())
                """);

            var ast = new LangInterpreter().Build(File.ReadAllText(mainPath));
            var bytecodeFile = new BytecodeCompiler().Compile(ast, mainPath);

            var originalOut = TestOutput.Out;
            using var writer = new StringWriter();
            TestOutput.SetOut(writer);
            try
            {
                new VM(bytecodeFile, baseDirectory.FullName).Execute();
                Assert.Equal("sel=21", writer.ToString().Trim());
            }
            finally
            {
                TestOutput.SetOut(originalOut);
            }
        }
        finally
        {
            sourceDirectory.Delete(recursive: true);
            baseDirectory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("import cast_fixture", "Pair", "")]
    [InlineData("import { Pair as ImportedPair } from \"cast_fixture\"", "ImportedPair", "class Pair {}")]
    public void CastDictionaryToImportedClass_UsesModuleDefaultsAndMethods(string import, string target, string localClass)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "cast_fixture.old8"), """
                class BasePair {
                    second <- 3

                    func Describe() {
                        return "sum=" + (this.first + this.second)
                    }
                }

                class Pair extends BasePair {
                    first <- 1
                }
                """);

            var code = $$"""
                {{import}}
                {{localClass}}
                fields <- {"first": 2}
                pair <- fields as {{target}}
                PrintLine(pair.Describe())
                """;

            Assert.Equal("sum=5", ExecuteVMCode(code, directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void TestSimpleImport_ExecutesCorrectly()
    {
        // 创建临时目录和模块文件
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // 创建模块文件
            var moduleCode = @"
func add(a:int, b:int) -> int {
    return a + b
}
";
            File.WriteAllText(Path.Combine(tempDir, "test_module.old8"), moduleCode);

            // 创建主程序
            var mainCode = @"
import { add } from ""test_module""

func main() -> void {
    result <- add(10, 20)
    PrintLine(result.ToStr())
}

main()
";

            var output = ExecuteVMCode(mainCode, tempDir);
            Assert.Equal("30", output);
        }
        finally
        {
            // 清理临时目录
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void TestAliasImport_ExecutesCorrectly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // 创建模块文件
            var moduleCode = @"
func multiply(a:int, b:int) -> int {
    return a * b
}
";
            File.WriteAllText(Path.Combine(tempDir, "math_module.old8"), moduleCode);

            // 创建主程序 - 使用别名
            var mainCode = @"
import { multiply as mul } from ""math_module""

func main() -> void {
    result <- mul(5, 6)
    PrintLine(result.ToStr())
}

main()
";

            var output = ExecuteVMCode(mainCode, tempDir);
            Assert.Equal("30", output);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void TestMultipleImports_ExecutesCorrectly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // 创建模块文件
            var moduleCode = @"
func add(a:int, b:int) -> int {
    return a + b
}

func subtract(a:int, b:int) -> int {
    return a - b
}
";
            File.WriteAllText(Path.Combine(tempDir, "calc_module.old8"), moduleCode);

            // 创建主程序 - 导入多个函数
            var mainCode = @"
import { add, subtract } from ""calc_module""

func main() -> void {
    result1 <- add(100, 50)
    result2 <- subtract(100, 50)
    PrintLine(result1.ToStr())
    PrintLine(result2.ToStr())
}

main()
";

            var output = ExecuteVMCode(mainCode, tempDir);
            var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Equal("150", lines[0]);
            Assert.Equal("50", lines[1]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void TestModuleWithClass_ExecutesCorrectly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // 创建包含类的模块
            var moduleCode = @"
class Point {
    public x:int
    public y:int

    func init(x:int, y:int) {
        this.x <- x
        this.y <- y
    }

    func distance() -> int {
        return this.x * this.x + this.y * this.y
    }
}
";
            File.WriteAllText(Path.Combine(tempDir, "geometry_module.old8"), moduleCode);

            // 创建主程序 - 导入类
            var mainCode = @"
import { Point } from ""geometry_module""

func main() -> void {
    p <- Point(3, 4)
    dist <- p.distance()
    PrintLine(dist.ToStr())
}

main()
";

            var output = ExecuteVMCode(mainCode, tempDir);
            Assert.Equal("25", output);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void TestNestedModuleDependency_ExecutesCorrectly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            // 创建基础模块
            var baseModuleCode = @"
func twice(x:int) -> int {
    return x * 2
}
";
            File.WriteAllText(Path.Combine(tempDir, "base_module.old8"), baseModuleCode);

            // 创建依赖基础模块的模块
            var middleModuleCode = @"
import { twice } from ""base_module""

func quadruple(x:int) -> int {
    return twice(twice(x))
}
";
            File.WriteAllText(Path.Combine(tempDir, "middle_module.old8"), middleModuleCode);

            // 创建主程序
            var mainCode = @"
import { quadruple } from ""middle_module""

func main() -> void {
    result <- quadruple(5)
    PrintLine(result.ToStr())
}

main()
";

            var output = ExecuteVMCode(mainCode, tempDir);
            Assert.Equal("20", output);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
