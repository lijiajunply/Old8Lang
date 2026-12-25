using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Interop;

namespace Old8Lang.Tests.Backends.VirtualMachine.Extern;

/// <summary>
/// 虚拟机 Python extern 返回值回归：脚本与模块两条路径都须把内建 float 保留为 double，并与字符串区分。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "EnvironmentRequired")]
[Trait("Service", "python")]
public sealed class VMPythonExternReturnTests : IDisposable
{
    private const string PythonSource = """
        def echo(value):
            return value

        def parse_float(text):
            return float(text)

        class Labelled(float):
            def __str__(self):
                return "labelled"

        def labelled():
            return Labelled(1.5)
        """;

    private readonly TemporaryDirectory _directory = new("old8-vm-python-return");
    private readonly string _moduleName = $"o8_return_{Guid.NewGuid():N}";
    private readonly string _scriptPath;

    public VMPythonExternReturnTests()
    {
        _scriptPath = _directory.WriteFile($"{_moduleName}.py", PythonSource).Replace('\\', '/');
    }

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("3.0", 3.0)]
    [InlineData("2.5", 2.5)]
    [InlineData("0.1", 0.1)]
    [InlineData("0.0", 0.0)]
    [InlineData("-0.0", -0.0)]
    [InlineData("1e300", 1e300)]
    [InlineData("1e-300", 1e-300)]
    [InlineData("5e-324", double.Epsilon)]
    [InlineData("inf", double.PositiveInfinity)]
    public void PythonFloat_ReturnsBitExactDouble(string text, double expected)
    {
        // 首次脚本调用会把脚本目录加入 sys.path，随后同一文件可按全局模块导入
        AssertDouble(expected, InvokeScript("parse_float", text));
        AssertDouble(expected, InvokeModule(_moduleName, "parse_float", text));
        AssertDouble(expected, InvokeModule("builtins", "float", text));
    }

    [Theory]
    [InlineData("3.0")]
    [InlineData("-0.0")]
    [InlineData("1e300")]
    [InlineData("")]
    public void PythonString_StaysUnchangedString(string text)
    {
        AssertString(text, "echo", text);
    }

    [Fact]
    public void PythonFloatSubclass_KeepsStringRepresentation()
    {
        AssertString("labelled", "labelled");
    }

    [Fact]
    public void ScriptReturnValues_SupportTypeArithmeticAndFormatting()
    {
        var output = ExecuteVm($$"""
            extern "{{_scriptPath}}" {
                func parse_float(text:string):double,
                func echo(value:string):string
            }
            whole <- parse_float("3.0")
            fraction <- parse_float("2.5")
            text <- echo("3.0")
            PrintLine(TypeOf(whole).Name)
            PrintLine(whole)
            PrintLine(whole + 1)
            PrintLine(whole * fraction)
            PrintLine($"{whole}|{fraction}")
            PrintLine(TypeOf(text).Name)
            PrintLine(text)
            PrintLine(text + "1")
            """);

        Assert.Equal(["Double", "3", "4", "7.5", "3|2.5", "String", "3.0", "3.01"], output);
    }

    [Fact]
    public void ModuleReturnValues_SupportTypeArithmeticAndFormatting()
    {
        var output = ExecuteVm("""
            extern "pymodule:math" func sqrt(x:double):double
            extern "pymodule:builtins" func str(value:double):string as pyStr
            whole <- sqrt(9.0)
            fraction <- sqrt(6.25)
            text <- pyStr(3.0)
            PrintLine(TypeOf(whole).Name)
            PrintLine(whole)
            PrintLine(whole + 1)
            PrintLine(whole * fraction)
            PrintLine($"{whole}|{fraction}")
            PrintLine(TypeOf(text).Name)
            PrintLine(text)
            PrintLine(text + "1")
            """);

        Assert.Equal(["Double", "3", "4", "7.5", "3|2.5", "String", "3.0", "3.01"], output);
    }

    private void AssertString(string expected, string function, params object?[] args)
    {
        Assert.Equal(expected, Assert.IsType<string>(InvokeScript(function, args)));
        Assert.Equal(expected, Assert.IsType<string>(InvokeModule(_moduleName, function, args)));
    }

    private static void AssertDouble(double expected, object? actual)
    {
        // 按位比较以区分 0.0 与 -0.0
        var value = Assert.IsType<double>(actual);
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(value));
    }

    private object? InvokeScript(string function, params object?[] args) =>
        new ExternFunctionWrapper(_scriptPath, function, ExternType.PythonScript, CallingConventionType.Cdecl, "")
            .Invoke(args);

    private static object? InvokeModule(string module, string function, params object?[] args) =>
        new ExternFunctionWrapper($"pymodule:{module}", function, ExternType.PythonModule,
            CallingConventionType.Cdecl, "").Invoke(args);

    private static string[] ExecuteVm(string code)
    {
        var bytecode = CompileHelper.CompileToBytecode(code);
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            new Bytecode.VM.VirtualMachine(bytecode).Execute();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }

        return writer.ToString().TrimEnd().ReplaceLineEndings("\n").Split('\n');
    }
}
