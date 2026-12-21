using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.AdvancedSemantics;

/// <summary>
/// 六种复合赋值统一尾部带 - 的拼写迁移：最长匹配、紧接负数、三模式求值与单次求值回归。
/// </summary>
public class CompoundAssignmentMigrationCrossModeTests
{
    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }
        finally
        {
            TestOutput.SetOut(original);
        }
    }

    private static string NormalizeIl(string output)
    {
        var lines = output.Split('\n');
        return string.Join('\n', lines
            .Where(line => !line.StartsWith("[编译信息]") && !line.StartsWith("[DEBUG]"))
            .TakeWhile(line => !line.StartsWith("------------------")))
            .Trim();
    }

    private static string NormalizeVm(string output) =>
        string.Join('\n', output.Split('\n').TakeWhile(line => !line.StartsWith("------------------"))).Trim();

    [Fact]
    public void CompoundAssignmentNewSpelling_NegativeBoundaryAndSingleEvaluation_AllModes()
    {
        const string code = """
            class Box {
                v <- 0
                func init(v) { this.v <- v }
            }
            a <- 5
            a+<-1
            PrintLine("plus:" + a.ToString())
            a+<--1
            PrintLine("plusneg:" + a.ToString())
            a-<-2
            PrintLine("minus:" + a.ToString())
            a-<--1
            PrintLine("minusneg:" + a.ToString())
            a*<-3
            PrintLine("mul:" + a.ToString())
            a/<-2
            PrintLine("div:" + a.ToString())
            a%<-5
            PrintLine("mod:" + a.ToString())
            b <- null
            b ??<- -1
            PrintLine("nullish:" + b.ToString())
            c <- 7
            c ??<- 99
            PrintLine("keep:" + c.ToString())
            box <- Box(10)
            box.v +<- 2
            box.v +<--3
            PrintLine("member:" + box.v.ToString())
            idx <- 0
            func key() -> int {
                idx <- idx + 1
                return 0
            }
            xs <- {4}
            xs[key()] +<- 6
            PrintLine("index:" + xs[0].ToString() + "/" + idx.ToString())
            """;
        const string expected = """
            plus:6
            plusneg:5
            minus:3
            minusneg:4
            mul:12
            div:6
            mod:1
            nullish:-1
            keep:7
            member:9
            index:10/1
            """;

        var interpreter = Capture(() =>
        {
            var interp = new LangInterpreter();
            interp.Build(code).Run(interp.Manager);
        });
        Assert.Equal(expected, interpreter);

        var il = Capture(() =>
        {
            var interp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interp.Build(code), "stage4_compound", interp)();
        });
        Assert.Equal(expected, NormalizeIl(il));

        var vm = Capture(() =>
        {
            var interp = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interp.Build(code));
            new VM(bytecode).Execute();
        });
        Assert.Equal(expected, NormalizeVm(vm));
    }

    [Theory]
    [InlineData("a <- 1\na ??< 1")]
    [InlineData("a <- 1\na +< 1")]
    [InlineData("a <- 1\na -< 1")]
    [InlineData("a <- 1\na *< 1")]
    [InlineData("a <- 1\na /< 1")]
    [InlineData("a <- 1\na %< 1")]
    public void OldCompoundAssignmentSpelling_IsRejectedInAllModes(string code)
    {
        Assert.Throws<SyntaxError>(() => new LangInterpreter().Build(code));
        Assert.Throws<SyntaxError>(() =>
            Old8Lang.Compiler.Compiler.Compile(new LangInterpreter().Build(code), "old_compound",
                new LangInterpreter()));
        Assert.Throws<SyntaxError>(() =>
            new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
    }
}
