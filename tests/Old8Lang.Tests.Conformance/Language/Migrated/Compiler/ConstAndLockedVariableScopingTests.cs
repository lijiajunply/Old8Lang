using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// `const` 绑定作用域与 LockedVariable 成员分派的跨模式契约：
/// 函数体内的 `const` 不能把同名局部变量泄漏成全局只读名，
/// 锁定变量的未知成员统一报 ATTRIBUTE_ERROR，已知成员与解释器一致。
/// </summary>
[Collection("Console output isolation")]
public class ConstAndLockedVariableScopingTests
{
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

    private static readonly string[] Modes = [ModeInterpreter, ModeIl, ModeVm];

    private static void AssertStdout(string code, string expected)
    {
        foreach (var mode in Modes)
        {
            var actual = RunCaptured(code, mode);
            Assert.True(expected == actual,
                $"{mode} 模式 stdout 不一致。期望:\n{expected}\n实际:\n{actual}");
        }
    }

    private static void AssertErrorCode(string code, string expectedCode)
    {
        foreach (var mode in Modes)
        {
            Exception? captured = null;
            var previous = TestOutput.Out;
            using var output = new StringWriter();
            try
            {
                TestOutput.SetOut(output);
                Execute(code, mode);
            }
            catch (Exception exception)
            {
                captured = exception;
            }
            finally
            {
                TestOutput.SetOut(previous);
            }

            Assert.NotNull(captured);
            var actual = DescribeErrorCode(captured!);
            Assert.True(expectedCode == actual,
                $"{mode} 模式错误码不一致。期望 {expectedCode}，实际 {actual}" +
                $"（{captured!.GetType().Name}: {captured.Message}）");
        }
    }

    private static string RunCaptured(string code, string mode)
    {
        var previous = TestOutput.Out;
        using var output = new StringWriter();
        try
        {
            TestOutput.SetOut(output);
            Execute(code, mode);
        }
        finally
        {
            TestOutput.SetOut(previous);
        }

        return string.Join('\n', output.ToString()
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal))
            .ToList()).TrimEnd('\n');
    }

    private static void Execute(string code, string mode)
    {
        switch (mode)
        {
            case ModeInterpreter:
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
                return;
            }
            case ModeIl:
            {
                var interpreter = new LangInterpreter();
                var action = Old8Lang.Compiler.Compiler.Compile(
                    interpreter.Build(code), "const_locked_scoping", interpreter);
                action();
                return;
            }
            default:
            {
                var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                new VM(bytecode).Execute();
                return;
            }
        }
    }

    private static string DescribeErrorCode(Exception exception)
    {
        var current = exception;
        while (current is System.Reflection.TargetInvocationException { InnerException: { } inner })
        {
            current = inner;
        }

        return current is Old8Exception old8Exception ? old8Exception.ErrorCode : current.GetType().Name;
    }

    [Fact]
    public void ConstNameDoesNotLeakAcrossFunctions()
    {
        const string code = """
            func first() { a <- 1; PrintLine("first=" + a.ToStr()) }
            func other() { a : const <- 1 }
            first()
            other()
            """;

        AssertStdout(code, "first=1");
    }

    [Fact]
    public void TopLevelConstReassignmentStillRejected()
    {
        const string code = """
            c : const <- 1
            try { c <- 2; PrintLine("no-error") } catch (e) { PrintLine("caught") }
            PrintLine("c=" + c.ToStr())
            """;

        AssertStdout(code, "caught\nc=1");
    }

    [Fact]
    public void FunctionLocalConstReassignmentStillRejected()
    {
        const string code = """
            func f() {
              x : const <- 1
              try { x <- 2; PrintLine("no-error") } catch (e) { PrintLine("caught") }
              PrintLine("x=" + x.ToStr())
            }
            f()
            """;

        AssertStdout(code, "caught\nx=1");
    }

    [Fact]
    public void TopLevelConstWriteFromFunctionStillRejected()
    {
        const string code = """
            c : const <- 1
            func f() {
              try { c <- 2; PrintLine("no-error") } catch (e) { PrintLine("caught") }
            }
            f()
            PrintLine("c=" + c.ToStr())
            """;

        AssertStdout(code, "caught\nc=1");
    }

    [Fact]
    public void LockedVariableKnownMembersStayConsistent()
    {
        const string code = """
            l <- Lock("abc")
            PrintLine("tostr=" + l.ToStr())
            PrintLine("value=" + l.Value.ToStr())
            PrintLine("len=" + l.Length.ToStr())
            l.Set("xyz")
            PrintLine("after=" + l.Value.ToStr())
            PrintLine("get=" + l.Get().ToStr())
            l.Add("!")
            PrintLine("add=" + l.Value.ToStr())
            """;

        AssertStdout(code, "tostr=abc\nvalue=abc\nlen=3\nafter=xyz\nget=xyz\nadd=xyz!");
    }

    [Fact]
    public void LockedVariableUnknownMemberReportsAttributeError()
    {
        const string code = """
            l <- Lock("abc")
            z <- l.NoSuchMember
            PrintLine("unreachable")
            """;

        AssertErrorCode(code, "ATTRIBUTE_ERROR");
    }
}
