using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Reflection;

/// <summary>
/// 反射元数据的三模式一致性契约：
/// 缺失类型统一报 <c>INVALID_OPERATION_ERROR</c>、接口标记与全类型列表包含接口、
/// 独立类的 <c>baseClass</c> 为 null 且显式 <c>extends LangObject</c> 不被误伤。
/// </summary>
/// <remarks>
/// 用例会替换 <see cref="TestOutput.Out"/> 捕获 <c>PrintLine</c> 输出，故并入串行集合。
/// </remarks>
public class ReflectionMetadataCrossModeTests
{
    private static string RunInterpreter(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        return Capture(() => ast.Run(interpreter.Manager));
    }

    private static string RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "reflection-metadata", interpreter);
        return Capture(action);
    }

    private static string RunVm(string code)
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        return Capture(() => new VM(bytecode).Execute());
    }

    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static Old8Exception CaptureError(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            return Assert.ThrowsAny<Old8Exception>(action);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string[] RunAllModes(string code)
    {
        return [RunInterpreter(code), RunIl(code), RunVm(code)];
    }

    private static Old8Exception[] RunAllModesExpectingError(string code)
    {
        var interpreter = new LangInterpreter();
        var ilInterpreter = new LangInterpreter();
        return
        [
            CaptureError(() => interpreter.Build(code).Run(interpreter.Manager)),
            CaptureError(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "reflection-metadata", ilInterpreter)()),
            CaptureError(() =>
                new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code))).Execute())
        ];
    }

    [Fact]
    public void GetType_MissingType_ReportsInvalidOperationErrorInAllModes()
    {
        const string code = """"
            t <- GetType("NoSuchType")
            PrintLine(t.ToStr())
            """";

        var errors = RunAllModesExpectingError(code);

        foreach (var error in errors)
        {
            Assert.Equal(InvalidOperationError.ErrorCode, error.ErrorCode);
            Assert.Contains("NoSuchType", error.Message);
        }
    }

    [Fact]
    public void GetType_Interface_IsInterfaceAndListedByGetAllTypesInAllModes()
    {
        const string code = """"
            interface IDrawable {
                public func draw()
            }
            class A {
                public func f() { }
            }
            class B { }
            PrintLine(GetType("IDrawable").IsInterface().ToStr())
            PrintLine(GetType("IDrawable").IsClass().ToStr())
            PrintLine((Len(GetAllTypes()) >= 3).ToStr())
            """";

        foreach (var output in RunAllModes(code))
        {
            Assert.Equal("true\nfalse\ntrue", output);
        }
    }

    [Fact]
    public void GetClassInfo_StandaloneClass_BaseClassIsNullInAllModes()
    {
        const string code = """"
            class Standalone {
                public x:int <- 1
            }
            info <- GetClassInfo(Standalone())
            PrintLine((info["baseClass"] == null).ToStr())
            """";

        foreach (var output in RunAllModes(code))
        {
            Assert.Equal("true", output);
        }
    }

    [Fact]
    public void GetClassInfo_Subclass_BaseClassIsParentInAllModes()
    {
        const string code = """"
            class Animal {
                public name <- "x"
            }
            class Dog extends Animal {
                public breed <- "y"
            }
            PrintLine(GetClassInfo(Dog())["baseClass"].ToStr())
            """";

        foreach (var output in RunAllModes(code))
        {
            Assert.Equal("Animal", output);
        }
    }

    [Fact]
    public void GetClassInfo_ExplicitLangObjectBase_IsNotCollapsedToNullInAllModes()
    {
        // 显式 extends LangObject 在三种模式都能运行，反射必须原样返回而不是当成「无父类」。
        const string code = """"
            class ExplicitBase extends LangObject {
                public x:int <- 1
            }
            info <- GetClassInfo(ExplicitBase())
            PrintLine(info["baseClass"].ToStr())
            """";

        foreach (var output in RunAllModes(code))
        {
            Assert.Equal("LangObject", output);
        }
    }
}
