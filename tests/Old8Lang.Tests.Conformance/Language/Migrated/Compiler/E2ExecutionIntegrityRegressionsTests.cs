using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// E2 执行完整性回归：多级继承 super 分派、联合类型 GetType、void 比较、tuple 与非法索引。
/// </summary>
public class E2ExecutionIntegrityRegressionsTests
{
    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    private static void RunAllModes(string code, string name)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code, name).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(
            ilInterpreter.Build(code, name), name, ilInterpreter);
        ilAction();

        var vmInterpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(vmInterpreter.Build(code, name), name);
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
    }

    private static void RunIl(string code, string name)
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code, name), name, interpreter);
        action();
    }

    [Fact]
    public void T049_MultiLevelInheritance_Dispatch_AllModes()
    {
        const string code = """
            class Animal {
                name:string <- ""
                func init(n:string) {
                    this.name <- n
                }
                func describe() -> string {
                    return "Animal:" + this.name
                }
            }
            class Dog extends Animal {
                func init(n:string) {
                    super.init(n)
                }
                func describe() -> string {
                    return "Dog:" + this.name
                }
                func kind() -> string {
                    return "dog"
                }
            }
            class Puppy extends Dog {
                func kind() -> string {
                    return "puppy"
                }
            }
            p <- Puppy("Bud")
            Assert.Equal("Dog:Bud", p.describe())
            Assert.Equal("puppy", p.kind())
            """;

        RunAllModes(code, "t049_multi_level.old8");
    }

    [Fact]
    public void T146_MultiLevelSuperChain_AllModes()
    {
        const string code = """
            class A {
                func viaSuper() -> string {
                    return "A-super"
                }
            }
            class B extends A {
                func viaSuper() -> string {
                    return super.viaSuper() + "+B"
                }
            }
            class C extends B {
                func viaSuper() -> string {
                    return super.viaSuper() + "+C"
                }
            }
            c <- C()
            Assert.Equal("A-super+B+C", c.viaSuper())
            """;

        RunAllModes(code, "t146_super_chain.old8");
    }

    [Fact]
    public void T186_UnionParameterGetType_IlExecutes()
    {
        // GetType().Name 的跨模式返回值仍是 Todo 缺口，这里只锁定 IL 不再生成非法 IL。
        const string code = """
            func typeName(value:int | string | bool) -> string {
                return value.GetType().Name
            }
            t1 <- typeName(42)
            t2 <- typeName("test")
            t3 <- typeName(true)
            Assert.Equal(true, t1 != "")
            Assert.Equal(true, t2 != "")
            Assert.Equal(true, t3 != "")
            """;

        RunIl(code, "t186_union_gettype.old8");
    }

    [Fact]
    public void T194_VoidComparedWithNull_AllModes()
    {
        const string code = """
            func nothing() -> void {
            }
            x <- nothing() != null
            Assert.Equal(true, x)
            """;

        RunAllModes(code, "t194_void_null.old8");
    }

    [Fact]
    public void T244_TupleIndexAssignment_IlRejectsAtCompileTime()
    {
        const string code = """
            t <- (1, 2, 3)
            t[0] <- 9
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(
                interpreter.Build(code, "t244_tuple_il.old8"), "t244_tuple_il", interpreter));
        var unwrapped = Unwrap(error);
        Assert.IsType<TypeError>(unwrapped);
        Assert.Contains("无法对类型 Tuple 执行索引赋值", unwrapped.Message);
    }

    [Fact]
    public void T244_TupleIndexAssignment_InterpreterThrowsTypeError()
    {
        const string code = """
            t <- (1, 2, 3)
            t[0] <- 9
            """;

        var interpreter = new LangInterpreter();
        var error = Assert.ThrowsAny<Exception>(() =>
            interpreter.Build(code, "t244_tuple_interp.old8").Run(interpreter.Manager));
        var unwrapped = Unwrap(error);
        Assert.IsType<TypeError>(unwrapped);
        Assert.Contains("无法对类型 Tuple 执行索引赋值", unwrapped.Message);
    }

    [Fact]
    public void T244_TupleIndexAssignment_VmThrowsTypeError()
    {
        const string code = """
            t <- (1, 2, 3)
            t[0] <- 9
            """;

        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(
            interpreter.Build(code, "t244_tuple_vm.old8"), "t244_tuple_vm");
        var error = Assert.ThrowsAny<Exception>(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute());
        Assert.IsType<TypeError>(error);
    }

    [Fact]
    public void T261_NonIntIndex_IlThrowsTypeError()
    {
        const string code = """
            arr <- [1, 2, 3]
            x <- arr[1.5]
            """;

        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code, "t261_index_il.old8"), "t261_index_il", interpreter);
        var error = Unwrap(Assert.ThrowsAny<Exception>(action));
        Assert.Contains("索引类型不匹配", error.Message);
    }

    [Fact]
    public void T261_StringIndex_VmThrowsTypeError()
    {
        const string code = """
            arr <- [1, 2, 3]
            x <- arr["x"]
            """;

        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(
            interpreter.Build(code, "t261_index_vm.old8"), "t261_index_vm");
        var error = Assert.ThrowsAny<Exception>(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute());
        Assert.IsType<TypeError>(error);
    }
}
