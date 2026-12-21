using Old8Lang.Bytecode;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 用户类扩展方法的跨模式回归：类自身没有同名方法时回退到扩展方法，
/// 类自身有同名方法时仍以类定义为准；内置类型扩展行为保持不变。
/// </summary>
public class UserClassExtensionCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        try
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);

            var ilInterp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
            using var ms = new MemoryStream();
            using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
                bytecode.WriteTo(writer);
            ms.Position = 0;
            using var reader = new BinaryReader(ms);
            var reloaded = BytecodeFile.ReadFrom(reader);
            new VM(reloaded).Execute();
        }
        finally
        {
            InstanceMethodRegistry.Instance.UnregisterClass("Box");
        }
    }

    [Fact]
    public void UserClassExtension_ResolvesForUserDefinedClass_AcrossAllThreeModes()
    {
        const string code = """
            class Box {
                func plain() -> string { return "plain" }
            }

            extension Box {
                func label() -> string { return "class" }
                func tagged(suffix:string) -> string { return "class" + suffix }
            }

            extension string {
                func shout() -> string { return this + "!" }
            }

            b <- Box()
            Assert.Equal("plain", b.plain())
            Assert.Equal("class", b.label())
            Assert.Equal("class!", b.tagged("!"))
            Assert.Equal("hi!", "hi".shout())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void UserClassExtension_DoesNotOverrideClassDefinedMethod_AcrossAllThreeModes()
    {
        const string code = """
            class Box {
                func label() -> string { return "method" }
            }

            extension Box {
                func label() -> string { return "extension" }
            }

            b <- Box()
            Assert.Equal("method", b.label())
            """;

        RunAllThreeModes(code);
    }
}
