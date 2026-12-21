using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// <c>is</c>/<c>as</c> 右操作数带泛型实参（<c>Container&lt;int&gt;</c>）的三模式契约。
/// </summary>
/// <remarks>
/// 运行时不保留实现处的泛型实参信息（类只声明 <c>implements Container</c>），
/// 因此裁决为「只按接口名参与判定，实参不参与运行时检查」，与 <c>implements Container</c> 兼容。
/// 修复前：解释器/IL 按特化名精确比对恒为 false，VM 在编译期对
/// <c>GenericInstanceExpression</c> 右操作数直接抛未处理异常。
/// 非接口的泛型实参目标（<c>Box&lt;int&gt;</c>）不参与判定：<c>is</c> 为 false、<c>as</c> 为 null。
/// </remarks>
public class InterfaceGenericArgumentTargetCrossModeTests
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

    private static void AssertConsistentAcrossModes(string code, string expected)
    {
        foreach (var mode in Modes)
        {
            var workspace = Path.Combine(Path.GetTempPath(), "old8lang-batch44-iface",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workspace);
            Assert.Equal(expected, Run(code, workspace, mode));
        }
    }

    [Fact]
    public void GenericInterfaceArgumentTarget_IsAndAsAcrossModes()
    {
        const string code = """
            interface Container<T> {
                func get() -> T
            }

            class Box implements Container {
                func get() -> int { return 1 }
            }

            class Other {
                func get() -> int { return 2 }
            }

            b <- Box()
            o <- Other()
            PrintLine("box is Container<int>: " + (b is Container<int>).ToStr())
            PrintLine("other is Container<int>: " + (o is Container<int>).ToStr())
            c <- b as Container<int>
            PrintLine("box as Container<int> null: " + (c == null).ToStr())
            if c != null {
                PrintLine("get: " + c.get().ToStr())
            }
            d <- o as Container<int>
            PrintLine("other as Container<int> null: " + (d == null).ToStr())
            PrintLine("box is not Container<int>: " + (b is not Container<int>).ToStr())
            PrintLine("other is not Container<int>: " + (o is not Container<int>).ToStr())
            """;

        AssertConsistentAcrossModes(code, "box is Container<int>: true\n"
                                          + "other is Container<int>: false\n"
                                          + "box as Container<int> null: false\n"
                                          + "get: 1\n"
                                          + "other as Container<int> null: true\n"
                                          + "box is not Container<int>: false\n"
                                          + "other is not Container<int>: true");
    }

    [Fact]
    public void GenericClassSpecialization_ImplementsGenericInterface_MatchedByName()
    {
        const string code = """
            interface Container<T> {
                func get() -> T
            }

            class Box<T> implements Container {
                private value:T

                func init(v:T) -> void {
                    this.value <- v
                }

                func get() -> T {
                    return this.value
                }
            }

            class PlainBox implements Container {
                func get() -> int { return 9 }
            }

            b <- Box<int>(5)
            p <- PlainBox()
            PrintLine("generic is Container<int>: " + (b is Container<int>).ToStr())
            PrintLine("plain is Container<int>: " + (p is Container<int>).ToStr())
            c <- b as Container<int>
            PrintLine("generic as Container<int> null: " + (c == null).ToStr())
            if c != null {
                PrintLine("get: " + c.get().ToStr())
            }
            """;

        AssertConsistentAcrossModes(code, "generic is Container<int>: true\n"
                                          + "plain is Container<int>: true\n"
                                          + "generic as Container<int> null: false\n"
                                          + "get: 5");
    }

    [Fact]
    public void NonInterfaceGenericTarget_IsFalseAsNull()
    {
        const string code = """
            class Box<T> {
                private value:T

                func init(v:T) -> void {
                    this.value <- v
                }
            }

            b <- Box<int>(5)
            PrintLine("is Box<int>: " + (b is Box<int>).ToStr())
            c <- b as Box<int>
            PrintLine("as Box<int> null: " + (c == null).ToStr())
            """;

        AssertConsistentAcrossModes(code, "is Box<int>: false\nas Box<int> null: true");
    }
}
