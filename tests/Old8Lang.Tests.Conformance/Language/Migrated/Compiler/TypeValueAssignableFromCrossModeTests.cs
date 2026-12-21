using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// <c>TypeValue.IsAssignableFrom</c> 非类型实参的三模式契约：解释器一直抛
/// <c>INVALID_OPERATION_ERROR</c>，IL 原先在编译期生成无效 IL（[IL001]）、VM 静默返回 false。
/// 现在三种模式都抛同一个结构化错误，且可被语言 try/catch 捕获。
/// </summary>
public class TypeValueAssignableFromCrossModeTests
{
    private const string NonTypeArgumentMessage = "IsAssignableFrom 参数必须是 TypeLangValue";

    private const string UncaughtCode = "result <- TypeOf(42).IsAssignableFrom(42)";

    private const string CaughtCode = """
        caught <- 0
        try {
            result <- TypeOf(42).IsAssignableFrom(42)
        } catch (e) {
            caught <- 1
        }
        """;

    [Fact]
    public void NonTypeArgument_InterpreterRaisesInvalidOperation()
    {
        var interpreter = new LangInterpreter();

        var error = Assert.Throws<InvalidOperationError>(() =>
            interpreter.Build(UncaughtCode).Run(interpreter.Manager));

        Assert.Equal("INVALID_OPERATION_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(NonTypeArgumentMessage, error.OriginalMessage);
    }

    [Fact]
    public void NonTypeArgument_IlRaisesInvalidOperationAtRuntime()
    {
        // 原先这里在编译期就以 [IL001]（无效 IL）失败，拿不到任何语言级错误
        var interpreter = new LangInterpreter();

        var error = Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(UncaughtCode), "test", interpreter)());

        Assert.Equal("INVALID_OPERATION_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(NonTypeArgumentMessage, error.OriginalMessage);
    }

    [Fact]
    public void NonTypeArgument_VmRaisesInvalidOperation()
    {
        // 原先 VM 静默返回 false
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(UncaughtCode));

        var error = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());

        Assert.Equal("INVALID_OPERATION_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Equal(NonTypeArgumentMessage, error.OriginalMessage);
    }

    [Fact]
    public void NonTypeArgument_IsCatchableInAllThreeModes()
    {
        // 三种模式都能进入 catch 继续执行；任一模式让错误逃逸，这里就会抛异常
        RunAllThreeModes(CaughtCode);
    }

    [Fact]
    public void TypeArgument_StillReturnsBoolValueInAllThreeModes()
    {
        // 正向路径不能被类型校验误伤：实参也是类型值时正常返回 Bool。
        // （具体布尔值三模式仍不一致：解释器/IL 对 Int→Int 返回 false、VM 返回 true，
        //  属 TypeValue 元数据解析的既有差异，不在本次范围。）
        RunAllThreeModes("""
            a <- TypeOf(42).IsAssignableFrom(TypeOf(42))
            b <- TypeOf(42).IsAssignableFrom(TypeOf("x"))
            Assert.Equal("Bool", TypeOf(a).ToStr())
            Assert.Equal("Bool", TypeOf(b).ToStr())
            """);
    }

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
        new VM(BytecodeFile.ReadFrom(reader)).Execute();
    }
}
