using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// 接口运行时检查的补完用例：泛型类实例的 <c>is</c>/<c>as</c> 与模块导出接口。
/// </summary>
/// <remarks>
/// 1. 泛型类特化（<c>Box&lt;int&gt;</c>）会生成新的运行时类型 / 字节码类元数据，
///    IL 的 <c>IlInterfaceRegistry</c> 与 VM 的类布局原先都没有带上模板的 implements 列表，
///    导致 <c>Box&lt;int&gt;() is Tagged</c> 在 <c>-il</c>/<c>-vm</c> 为 false（解释器为 true）；
/// 2. 模块导出的接口名只登记在模块自己的字节码文件里，VM 的 <c>as</c> 失败路径
///    认不出该名字是「已知类型」，会把原值当作转换结果返回。
/// 这里锁定三模式逐行一致：命中为 true/实例，未命中为 false/null。
/// </remarks>
public class InterfaceGenericAndModuleImportCrossModeTests
{
    private const string CompileInfoLine = "[编译信息] 编译成功";
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

    private static readonly string[] Modes = [ModeInterpreter, ModeIl, ModeVm];

    private static string Normalize(string output)
    {
        return string.Join("\n", output
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && line != CompileInfoLine));
    }

    private static string Run(string code, string workspace, string mode)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            var entry = Path.Combine(workspace, "main.old8");
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code, entry);
            switch (mode)
            {
                case ModeInterpreter:
                    ast.Run(interpreter.Manager);
                    break;
                case ModeIl:
                    Old8Lang.Compiler.Compiler.Compile(ast, entry, interpreter)();
                    break;
                default:
                    new VM(new BytecodeCompiler().Compile(ast), workspace).Execute();
                    break;
            }

            return Normalize(writer.ToString());
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string CreateWorkspace()
    {
        var dir = Path.Combine(Path.GetTempPath(), "old8lang-batch41-iface",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void AssertConsistentAcrossModes(string code, string expected, string? moduleFile = null,
        string? moduleSource = null)
    {
        foreach (var mode in Modes)
        {
            var workspace = CreateWorkspace();
            if (moduleFile is not null && moduleSource is not null)
            {
                File.WriteAllText(Path.Combine(workspace, moduleFile), moduleSource);
            }

            Assert.Equal(expected, Run(code, workspace, mode));
        }
    }

    [Fact]
    public void GenericClassInstance_IsAndAsInterface_MatchAcrossModes()
    {
        const string code = """
            interface Tagged {
                func Tag() -> string
            }

            class Box<T> implements Tagged {
                private value:T

                func init(v:T) -> void {
                    this.value <- v
                }

                func Tag() -> string {
                    return "box"
                }
            }

            class Plain {
            }

            b <- Box<int>(5)
            p <- Plain()
            PrintLine("box is Tagged: " + (b is Tagged).ToStr())
            PrintLine("plain is Tagged: " + (p is Tagged).ToStr())
            c <- b as Tagged
            PrintLine("as Tagged null: " + (c == null).ToStr())
            if c != null {
                PrintLine(c.Tag())
            }
            d <- p as Tagged
            PrintLine("plain as Tagged null: " + (d == null).ToStr())
            """;

        AssertConsistentAcrossModes(code, "box is Tagged: true\n"
                                          + "plain is Tagged: false\n"
                                          + "as Tagged null: false\n"
                                          + "box\n"
                                          + "plain as Tagged null: true");
    }

    [Fact]
    public void NonImplementingGenericSpecialization_IsInterfaceFalse()
    {
        const string code = """
            interface Tagged {
                func Tag() -> string
            }

            class Crate<T> {
                private value:T

                func init(v:T) -> void {
                    this.value <- v
                }
            }

            c1 <- Crate<int>(1)
            c2 <- Crate<string>("s")
            PrintLine("crate int is Tagged: " + (c1 is Tagged).ToStr())
            PrintLine("crate string is Tagged: " + (c2 is Tagged).ToStr())
            d <- c1 as Tagged
            PrintLine("crate as Tagged null: " + (d == null).ToStr())
            """;

        AssertConsistentAcrossModes(code, "crate int is Tagged: false\n"
                                          + "crate string is Tagged: false\n"
                                          + "crate as Tagged null: true");
    }

    [Fact]
    public void ModuleExportedInterface_IsAndAsAcrossModes()
    {
        const string module = """
            interface Greeter {
                func Greet() -> string
            }
            """;

        const string code = """
            import { Greeter } from "./iface_lib.old8"

            class Hello implements Greeter {
                func Greet() -> string {
                    return "hi"
                }
            }

            class Plain {
            }

            h <- Hello()
            p <- Plain()
            PrintLine("is Greeter: " + (h is Greeter).ToStr())
            PrintLine("plain is Greeter: " + (p is Greeter).ToStr())
            c <- h as Greeter
            PrintLine("as Greeter null: " + (c == null).ToStr())
            if c != null {
                PrintLine(c.Greet())
            }
            d <- p as Greeter
            PrintLine("plain as Greeter null: " + (d == null).ToStr())
            """;

        AssertConsistentAcrossModes(code,
            "is Greeter: true\n"
            + "plain is Greeter: false\n"
            + "as Greeter null: false\n"
            + "hi\n"
            + "plain as Greeter null: true",
            "iface_lib.old8", module);
    }

    [Fact]
    public void InterfaceDefaultMethod_RemainsCallableAcrossModes()
    {
        const string code = """
            interface IResettable {
                func describe() -> string {
                    return "default"
                }
            }

            class Plain implements IResettable {
            }

            class Widget implements IResettable {
                func describe() -> string {
                    return "widget"
                }
            }

            PrintLine(Plain().describe())
            PrintLine(Widget().describe())
            """;

        AssertConsistentAcrossModes(code, "default\nwidget");
    }
}
