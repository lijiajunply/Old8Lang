using Old8Lang.Error;
using Old8Lang.Tests.Interpreter.Modules.Core;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Interpreter.Modules.Extern;

/// <summary>
/// 供 ManagedDllExternTests 通过 dotnetdll: 导入的托管测试目标类
/// </summary>
public static class ManagedDllExternTestHelper
{
    public static int Add(int a, int b) => a + b;
    public static double WeightedSum(double left, double right) => left * 2.0 + right;
    public static string FormatTag(string prefix, int code) => $"{prefix}-{code}";
}

/// <summary>
/// .NET 托管 DLL Extern 功能测试（解释模式）
/// 覆盖 C#: / cs: / csharp: / dotnetdll: 前缀、方法块、单方法、别名、命名参数与错误处理
/// </summary>
[Collection("Sequential")]
public class ManagedDllExternRetainedTests(ITestOutputHelper output) : ModuleImportTestBase(output)
{



    [Fact]
    public void ManagedExtern_NamedArguments_BindsParametersByName()
    {
        var code = @"
extern ""C#:System"" Math func Pow(x:double, y:double) -> double

result <- Pow(y: 3.0, x: 2.0)
";
        CreateTempModuleFile("managed_named_args.old8", code);

        var (interpreter, exception) = ExecuteCodeFile("managed_named_args.old8");

        Assert.Null(exception);
        AssertVariableValue(interpreter, "result", 8.0);
    }


    [Fact]
    public void ManagedExtern_CustomDotNetDll_LoadsAndInvokesStaticMethods()
    {
        var assemblyPath = typeof(ManagedDllExternTestHelper).Assembly.Location.Replace("\\", "/");
        var code = $@"
extern ""dotnetdll:{assemblyPath}"" ManagedDllExternTestHelper {{
    func Add(a:int, b:int) -> int,
    func WeightedSum(left:double, right:double) -> double as WSum,
    func FormatTag(prefix:string, code:int) -> string
}}

sum <- Add(19, 23)
weighted <- WSum(right: 5.0, left: 3.5)
tag <- FormatTag(""OK"", 200)
";
        CreateTempModuleFile("managed_custom_dll.old8", code);

        var (interpreter, exception) = ExecuteCodeFile("managed_custom_dll.old8");

        Assert.Null(exception);
        AssertVariableValue(interpreter, "sum", 42);
        AssertVariableValue(interpreter, "weighted", 12.0);
        AssertVariableValue(interpreter, "tag", "OK-200");
    }

    [Fact]
    public void ManagedExtern_NonExistentAssembly_ThrowsImportError()
    {
        var code = @"
extern ""C#:NonExistentAssembly_Old8_XYZ_12345"" SomeClass func DoWork() -> void
";
        CreateTempModuleFile("managed_missing_assembly.old8", code);

        AssertExecutionThrows("managed_missing_assembly.old8", typeof(ImportError));
    }

    [Fact]
    public void ManagedExtern_NonExistentType_ThrowsInvalidOperationError()
    {
        var code = @"
extern ""C#:System"" NonExistentType_Old8_XYZ func Foo() -> void
";
        CreateTempModuleFile("managed_missing_type.old8", code);

        AssertExecutionThrows("managed_missing_type.old8", typeof(InvalidOperationError));
    }

    [Fact]
    public void ManagedExtern_NonExistentMethod_ThrowsInvalidOperationError()
    {
        var code = @"
extern ""C#:System"" Math func NonExistentMethod_Old8(x:double) -> double
";
        CreateTempModuleFile("managed_missing_method.old8", code);

        AssertExecutionThrows("managed_missing_method.old8", typeof(InvalidOperationError));
    }
}
