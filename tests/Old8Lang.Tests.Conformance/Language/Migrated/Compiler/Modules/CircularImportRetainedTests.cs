using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Modules;

/// <summary>
/// 循环导入在 IL/VM 编译与执行期必须报 IMPORT_ERROR，而不是沿模块链递归到进程栈溢出。
/// </summary>
public class CircularImportRetainedTests : IDisposable
{
    private readonly string _directory;

    public CircularImportRetainedTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"o8circ_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private string WriteModule(string name, string code)
    {
        var path = Path.Combine(_directory, $"{name}.old8");
        File.WriteAllText(path, code);
        return path;
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    [Fact]
    public void CircularImport_IlReportsImportError_NoStackOverflow()
    {
        WriteModule("a", "import \"b\"\nfunc getA() -> int {\n    return 5\n}\n");
        WriteModule("b", "import \"a\"\nfunc getB() -> int {\n    return 15\n}\n");
        var mainPath = WriteModule("main", "import \"a\"\nPrintLine(getA())\n");

        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(File.ReadAllText(mainPath), mainPath);
        var error = Unwrap(Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ast, mainPath, interpreter)));
        Assert.Contains("循环依赖", error.Message);
    }

    [Fact]
    public void CircularImport_VmReportsImportError_NoStackOverflow()
    {
        WriteModule("a", "import \"b\"\nfunc getA() -> int {\n    return 5\n}\n");
        WriteModule("b", "import \"a\"\nfunc getB() -> int {\n    return 15\n}\n");
        var mainPath = WriteModule("main", "import \"a\"\nPrintLine(getA())\n");

        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(
            interpreter.Build(File.ReadAllText(mainPath), mainPath), mainPath);

        var error = Assert.ThrowsAny<Exception>(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode, _directory).Execute());
        Assert.Contains("循环依赖", error.Message);
    }

    [Fact]
    public void NonCircularChain_StillImportsAndRuns()
    {
        WriteModule("leaf", "func getLeaf() -> int {\n    return 3\n}\n");
        var mainPath = WriteModule("main_ok", "import \"leaf\"\nAssert.Equal(3, getLeaf())\n");

        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(
            interpreter.Build(File.ReadAllText(mainPath), mainPath), mainPath);
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecode, _directory).Execute();
    }
}
