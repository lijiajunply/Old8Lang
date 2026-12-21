using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Classes;

/// <summary>
/// Todo 1975：类成员用 `function` 关键字时，解析期直接拒绝。此前带修饰符的
/// `function` 被当成字段、真正的方法名退化为实例方法，三模式表现各不相同。
/// </summary>
public class FunctionKeywordMemberRejectedTests
{
    [Theory]
    [InlineData("public static function f() -> void { }")]
    [InlineData("public function poke() -> void { }")]
    [InlineData("static function f() -> void { }")]
    [InlineData("function f() -> void { }")]
    public void ClassMemberWithFunctionKeyword_RejectedInAllModes(string member)
    {
        var code = "class A {\n    " + member + "\n}\n";

        Assert.ThrowsAny<SyntaxError>(() => new LangInterpreter().Build(code));

        Assert.ThrowsAny<SyntaxError>(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "function_keyword", interpreter);
        });

        Assert.ThrowsAny<SyntaxError>(() =>
            new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
    }

    [Fact]
    public void ValidFuncDeclaration_StillParsesAndRunsInAllModes()
    {
        const string code = """
            class A {
                public static func f() -> int { return 7 }
                public func poke() -> int { return 7 + 1 }
            }
            a <- A()
            PrintLine(a.poke())
            PrintLine(A.f() + 1)
            Assert.Equal(8, a.poke())
            Assert.Equal(8, A.f() + 1)
            """;

        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "function_keyword_ok", ilInterpreter)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
    }
}
