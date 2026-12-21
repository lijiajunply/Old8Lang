using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 批次 20 分支作用域隔离的跨模式回归：
/// 以解释器契约为准——块内首次声明的变量只在该块内可见，块外不可见；
/// 块外已声明的变量在块内赋值仍然写穿到外层绑定。
/// </summary>
public class CrossModeBlockScopeIsolationTests
{
    private static void RunAllThreeModes(string code)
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

    /// <summary>
    /// 块内新声明的变量在块外引用必须失败：解释器/VM 报 NAME_ERROR，
    /// IL 在编译期即拒绝（错误表面不同，但都不得把变量泄漏出去）。
    /// </summary>
    private static void AssertNameInvisibleAfterBlock(string code, string leakedName)
    {
        var interp = new LangInterpreter();
        var interpError = Assert.ThrowsAny<Old8Exception>(() => interp.Build(code).Run(interp.Manager));
        Assert.Contains(leakedName, interpError.Message);

        var ilInterp = new LangInterpreter();
        Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)());

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var vmError = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
        Assert.Contains(leakedName, vmError.Message);
    }

    [Theory]
    [InlineData("if true { innerVar <- \"in\" }\nPrintLine(innerVar)", "innerVar")]
    [InlineData("n <- 1\nif n == 1 { a <- 1 } elif n == 2 { b <- 2 } else { c <- 3 }\nPrintLine(a)", "a")]
    [InlineData("n <- 9\nif n == 1 { a <- 1 } else { elseVar <- 3 }\nPrintLine(elseVar)", "elseVar")]
    [InlineData("i <- 0\nwhile i < 2 { whileVar <- i\n i <- i + 1 }\nPrintLine(whileVar)", "whileVar")]
    [InlineData("for i <- 0, i < 2, i <- i + 1 { forVar <- i }\nPrintLine(forVar)", "forVar")]
    [InlineData("for x in [1, 2] { eachVar <- x }\nPrintLine(eachVar)", "eachVar")]
    [InlineData("if true { if true { deepVar <- 1 }\n PrintLine(\"ok\") }\nPrintLine(deepVar)", "deepVar")]
    public void BodyDeclaredVariable_IsNotVisibleAfterBlock_AcrossAllThreeModes(string code, string leakedName)
    {
        AssertNameInvisibleAfterBlock(code, leakedName);
    }

    [Fact]
    public void PreDeclaredVariable_AssignedInsideBlocks_RemainsVisible()
    {
        // 块内赋值是对外层已有绑定的写穿，不是新声明：三模式都必须看到块内写入的值。
        RunAllThreeModes("""
            outer <- "pre"
            if true { outer <- "if" }
            Assert.Equal("if", outer)

            branch <- "pre"
            n <- 2
            if n == 1 { branch <- "then" } else { branch <- "else" }
            Assert.Equal("else", branch)

            loopVar <- 0
            i <- 0
            while i < 3 {
                loopVar <- loopVar + i
                i <- i + 1
            }
            Assert.Equal(3, loopVar)

            cfor <- 0
            for j <- 0, j < 4, j <- j + 1 { cfor <- cfor + j }
            Assert.Equal(6, cfor)

            sum <- 0
            for x in [1, 2, 3] { sum <- sum + x }
            Assert.Equal(6, sum)
            """);
    }

    [Fact]
    public void BodyLocalVariable_UsableInsideBodyAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            if true {
                a <- 1
                b <- a + 1
                Assert.Equal(2, b)
            }

            i <- 0
            while i < 2 {
                t <- i * 2
                Assert.Equal(i * 2, t)
                i <- i + 1
            }

            for k <- 0, k < 2, k <- k + 1 {
                u <- k + 10
                Assert.Equal(k + 10, u)
            }
            """);
    }

    [Fact]
    public void ForInBodyDeclaredVariable_NotVisibleAfterLoopAcrossAllThreeModes()
    {
        var code = """
            total <- 0
            for x in [1, 2] {
                item <- x
                total <- total + item
            }
            Assert.Equal(3, total)
            PrintLine(item)
            """;
        AssertNameInvisibleAfterBlock(code, "item");
    }
}
