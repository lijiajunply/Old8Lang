using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter;

/// <summary>
/// 扩展方法分派优先级（Grammar §5.6）与进程级扩展注册回收的回归用例。
/// </summary>
/// <remarks>
/// 扩展声明会写进进程级 <see cref="InstanceMethodRegistry"/>，同一测试进程里先后
/// 执行的多段脚本会互相影响；这里同时验证「原生优先、扩展兜底」以及按用例回收扩展。
/// </remarks>
public class ExtensionMethodPrecedenceTests
{
    private static void RunAllThreeModes(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bytecode.WriteTo(writer);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        new VM(BytecodeFile.ReadFrom(reader)).Execute();
    }

    [Fact]
    public void ExtensionOnBuiltinType_DoesNotOverrideNativeMethod_AcrossAllThreeModes()
    {
        RunAllThreeModes("""
            extension string {
                func ToStr() -> string {
                    return "ext"
                }
            }

            Assert.Equal("x", "x".ToStr())
            """);
    }

    [Fact]
    public void ExtensionWithoutNativeCounterpart_RemainsCallable_AcrossAllThreeModes()
    {
        RunAllThreeModes("""
            extension string {
                func shout() -> string {
                    return this + "!"
                }
            }

            Assert.Equal("hi!", "hi".shout())
            """);
    }

    [Fact]
    public void SequentialExtensions_AreIsolatedBySessionScopeWithoutCleanup()
    {
        var registry = InstanceMethodRegistry.Instance;

        // 用例 A：同时覆盖原生 ToStr 并新增 Triple（进程级注册表应保持不受污染）
        RunAllThreeModes("""
            extension string {
                func ToStr() -> string {
                    return "ext-a"
                }
            }

            extension int {
                func Triple() -> int {
                    return this * 3
                }
            }

            Assert.Equal("x", "x".ToStr())
            n <- 2
            Assert.Equal(6, n.Triple())
            """);

        Assert.Null(registry.ResolveMethod(typeof(IntLangValue), "Triple", [], null));
        var globalStringToStr = registry.TryGetMethod(typeof(StringLangValue), "ToStr");
        Assert.NotNull(globalStringToStr);
        Assert.False(globalStringToStr!.IsExtensionMethod);

        // 回收后：语言层 ToStr 回到原生实现，A 的 Triple 在新会话中不可见（无需手动清理）。
        var interpreter = new LangInterpreter();
        interpreter.Build("Assert.Equal(\"x\", \"x\".ToStr())").Run(interpreter.Manager);

        var missing = new LangInterpreter();
        var manager2 = missing.Manager;
        Assert.ThrowsAny<Old8Lang.Error.Old8Exception>(() =>
            missing.Build("n <- 2\nn.Triple()").Run(manager2));

        // 用例 B：注册另一批扩展，不应受上一个会话的注册影响。
        RunAllThreeModes("""
            extension int {
                func Quadruple() -> int {
                    return this * 4
                }
            }

            n <- 2
            Assert.Equal(8, n.Quadruple())
            Assert.Equal("2", n.ToStr())
            """);

        // 进程级注册表始终不包含脚本扩展。
        Assert.Null(registry.ResolveMethod(typeof(IntLangValue), "Triple", [], null));
        Assert.Null(registry.ResolveMethod(typeof(IntLangValue), "Quadruple", [], null));
    }
}
