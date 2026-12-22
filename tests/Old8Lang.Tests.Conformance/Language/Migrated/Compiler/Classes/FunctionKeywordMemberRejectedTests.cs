using Old8Lang.Error;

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

        Assert.ThrowsAny<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));

        Assert.ThrowsAny<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "function_keyword"));

        Assert.ThrowsAny<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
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

        MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code);

        MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "function_keyword_ok");

        MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code);
    }
}
