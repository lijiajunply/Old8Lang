using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Language;

/// <summary>
/// T08 回归：对象解构赋值在解释器 / IL / 虚拟机三模式行为一致，
/// 覆盖字段读取、弃元、缺失键、非对象右侧、部分赋值、右侧单次求值与类字段目标。
/// </summary>
[Collection("Sequential")]
public class ObjectDestructuringTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式（保留 IL 验证，确保生成代码合法）
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "object_destructuring", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string MatrixCode = """
        class Person {
            name <- ""
            age <- 0
        }
        person <- Person()
        person.name <- "Alice"
        person.age <- 30

        // 基础解构 + 别名
        {name: n, age: a} <- person
        Assert.Equal("Alice", n)
        Assert.Equal(30, a)

        // 显式别名 `_` 仍读取属性但不绑定
        {name: display, age: _} <- person
        Assert.Equal("Alice", display)

        // 缺失键：已完成赋值保留，随后抛错
        marker <- -1
        caught <- 0
        try {
            {age: marker, missing: m} <- person
        } catch (e) {
            caught <- 1
        }
        Assert.Equal(1, caught)
        Assert.Equal(30, marker)

        // 非对象右侧
        caught2 <- 0
        try {
            {name: q} <- 42
        } catch (e) {
            caught2 <- 1
        }
        Assert.Equal(1, caught2)

        // 缺失键即使目标为弃元也抛错
        caught3 <- 0
        try {
            {nope: _} <- person
        } catch (e) {
            caught3 <- 1
        }
        Assert.Equal(1, caught3)

        // 右侧只求值一次
        events <- {}
        class Factory {
            func make(p: object) -> object {
                events.Add("call")
                return p
            }
        }
        f <- Factory()
        {name: m2} <- f.make(person)
        Assert.Equal("Alice", m2)
        Assert.Equal(1, events.Count())
        """;

    private const string FieldTargetCode = """
        class Payload {
            name <- ""
        }
        class Holder {
            stored <- ""
            func fill(o: object) -> object {
                {name: stored} <- o
                return stored
            }
        }
        p <- Payload()
        p.name <- "field"
        h <- Holder()
        Assert.Equal("field", h.fill(p))
        Assert.Equal("field", h.stored)
        """;

    [Fact]
    public void ObjectDestructuring_ReadsDiscardsAndErrors_AcrossThreeModes()
    {
        RunAllThreeModes(MatrixCode);
    }

    [Fact]
    public void ObjectDestructuring_AssignsClassFieldTarget_AcrossThreeModes()
    {
        RunAllThreeModes(FieldTargetCode);
    }
}
