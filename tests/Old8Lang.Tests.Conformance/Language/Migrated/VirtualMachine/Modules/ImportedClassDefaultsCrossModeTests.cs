using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Modules;

/// <summary>
/// 导入类字典转实例的继承默认字段回归（Todo 1548）：
/// 父类定义在另一个模块时，VM 的字典→类实例转换必须像解释器/IL 一样，
/// 保留父类字段初值，并允许字典覆盖继承字段。
/// </summary>
public class ImportedClassDefaultsCrossModeTests
{
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

    private static readonly string[] Modes = [ModeInterpreter, ModeIl, ModeVm];

    private const string BaseModule = """
        class BaseBox {
            size <- 5
            tags <- {"x"}
        }
        """;

    private const string DerivedModule = """
        import { BaseBox } from "base_mod"

        class Box extends BaseBox {
            label <- "box"
        }
        """;

    private static string CreateWorkspace()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-imported-class-defaults",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "base_mod.old8"), BaseModule);
        File.WriteAllText(Path.Combine(dir, "derived_mod.old8"), DerivedModule);
        return dir;
    }

    private static void Execute(string code, string workspace, string mode)
    {
        var entry = Path.Combine(workspace, "main.old8");
        File.WriteAllText(entry, code);
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, entry);
        switch (mode)
        {
            case ModeInterpreter:
                ast.Run(interpreter.Manager);
                return;
            case ModeIl:
                Old8Lang.Compiler.Compiler.Compile(ast, entry, interpreter)();
                return;
            default:
                new VM(new BytecodeCompiler().Compile(ast), workspace).Execute();
                return;
        }
    }

    private static string CaptureOutput(string code, string workspace, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            Execute(code, workspace, mode);
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Trim();
    }

    [Fact]
    public void DictionaryToImportedClass_PreservesInheritedDefaultFieldsAcrossModes()
    {
        const string code = """
            import { Box } from "derived_mod"
            d <- {"label": "Bob"}
            b <- d as Box
            PrintLine(b.label + "/" + b.size.ToStr() + "/" + b.tags.Count().ToStr())
            """;

        foreach (var mode in Modes)
        {
            var workspace = CreateWorkspace();
            var output = CaptureOutput(code, workspace, mode);
            Assert.EndsWith("Bob/5/1", output);
        }
    }

    [Fact]
    public void DictionaryToImportedClass_OverridesInheritedDefaultFieldAcrossModes()
    {
        const string code = """
            import { Box } from "derived_mod"
            d <- {"label": "Bob", "size": 9}
            b <- d as Box
            PrintLine(b.label + "/" + b.size.ToStr() + "/" + b.tags.Count().ToStr())
            """;

        foreach (var mode in Modes)
        {
            var workspace = CreateWorkspace();
            var output = CaptureOutput(code, workspace, mode);
            Assert.EndsWith("Bob/9/1", output);
        }
    }
}
