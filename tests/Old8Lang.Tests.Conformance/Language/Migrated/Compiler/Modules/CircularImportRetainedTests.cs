using Old8Lang.Error;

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

        var code = File.ReadAllText(mainPath);
        var error = MigratedConformanceBridge.AssertThrowsUnwrapped<ImportError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, mainPath));
        Assert.Contains("循环依赖", error.Message);
    }

    [Fact]
    public void CircularImport_VmReportsImportError_NoStackOverflow()
    {
        WriteModule("a", "import \"b\"\nfunc getA() -> int {\n    return 5\n}\n");
        WriteModule("b", "import \"a\"\nfunc getB() -> int {\n    return 15\n}\n");
        var mainPath = WriteModule("main", "import \"a\"\nPrintLine(getA())\n");

        var code = File.ReadAllText(mainPath);
        var error = Assert.Throws<ImportError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code, mainPath, _directory));
        Assert.Contains("循环依赖", error.Message);
    }

    [Fact]
    public void NonCircularChain_StillImportsAndRuns()
    {
        WriteModule("leaf", "func getLeaf() -> int {\n    return 3\n}\n");
        var mainPath = WriteModule("main_ok", "import \"leaf\"\nAssert.Equal(3, getLeaf())\n");

        var code = File.ReadAllText(mainPath);
        var output = MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code, mainPath, _directory);
        Assert.Empty(output.Trim());
    }
}
