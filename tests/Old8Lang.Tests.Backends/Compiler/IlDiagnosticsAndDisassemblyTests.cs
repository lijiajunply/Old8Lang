using Old8Lang.Compiler;
using Old8Lang.Compiler.Verification;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Options;

namespace Old8Lang.Tests.Backends.Compiler;

/// <summary>
/// M3：IL 模式源码位置还原与反汇编（--disasm）的回归测试。
/// </summary>
public class IlDiagnosticsAndDisassemblyTests
{
    [Fact]
    public void Disassembly_ContainsSourceLinesAndResolvedTokens()
    {
        const string code = "a <- 1\nb <- a + 1\nPrintLine(b)\n";
        // 源码穿插需要能从磁盘读到源文件，因此写入临时文件再用其路径编译。
        var fileName = Path.Combine(Path.GetTempPath(), $"old8_disasm_{Guid.NewGuid():N}.old8");
        File.WriteAllText(fileName, code);
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName);
        var debugMap = new IlDebugMap();

        Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter, debugMap);

        Assert.NotNull(debugMap.Method);
        var text = IlDisassembler.Disassemble(debugMap.Method!, debugMap);

        // 源码穿插：三条语句的位置都出现
        Assert.Contains($"// {fileName}:1:1", text);
        Assert.Contains("//   a <- 1", text);
        Assert.Contains($"// {fileName}:2:1", text);
        Assert.Contains("//   b <- a + 1", text);
        Assert.Contains($"// {fileName}:3:1", text);

        // 位置标记与元数据 Token 解析
        Assert.Contains("IlExecutionLocationTracker.Mark", text);
        if (Old8Lang.Compiler.Compiler.ResolveIlEngine() == Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            Assert.Contains("IlFastBuiltIns.PrintLine", text);
        }
        else
        {
            Assert.Contains("IlPrintHelper.Write", text);
        }

        Assert.Contains($"\"{fileName}\"", text);
    }

    [Fact]
    public void Disassembly_PutsFunctionStatementsInTheirOwnerMethodOnly()
    {
        const string code = """
            func f() {
                a <- 1
                return a
            }
            PrintLine(f())
            """;
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "owner_test.old8");
        var debugMap = new IlDebugMap();

        Old8Lang.Compiler.Compiler.Compile(ast, "owner_test.old8", interpreter, debugMap);

        var text = IlDisassembler.Disassemble(debugMap.Method!, debugMap);

        // 入口方法只应包含顶层语句（第 5 行），函数体的第 2/3 行不应混入
        Assert.Contains("// owner_test.old8:5:1", text);
        Assert.DoesNotContain("// owner_test.old8:2:1", text);
        Assert.DoesNotContain("// owner_test.old8:3:1", text);
    }

    [Fact]
    public void FunctionProfiling_RecordsCallCountAndAllocations()
    {
        const string code = "func work(n:int) -> int {\n    return n + 1\n}\nPrintLine(work(41))\n";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "il_profile.old8");

        var oldProfiling = IlCompilerOptions.FunctionProfilingEnabled;
        try
        {
            IlCompilerOptions.FunctionProfilingEnabled = true;
            IlFunctionProfiler.Reset();
            IlFunctionProfiler.Enabled = true;

            var action = Old8Lang.Compiler.Compiler.Compile(ast, "il_profile.old8", interpreter);
            action();

            var metric = Assert.Single(IlFunctionProfiler.GetMetrics());
            Assert.Equal("work", metric.FunctionName);
            Assert.Equal(1, metric.CallCount);
            Assert.True(metric.TotalTicks > 0);
            Assert.True(metric.AllocatedBytes >= 0);
            Assert.True(metric.MinTicks <= metric.MaxTicks);
        }
        finally
        {
            IlFunctionProfiler.Enabled = false;
            IlFunctionProfiler.Reset();
            IlCompilerOptions.FunctionProfilingEnabled = oldProfiling;
        }
    }

    [Fact]
    public void RuntimeError_ReportsStatementSourcePosition()
    {
        const string code = "a <- 10\nb <- a - 10\nPrintLine(a / b)\n";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "runtime_pos.old8");
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "runtime_pos.old8", interpreter);

        var error = Assert.ThrowsAny<Error.Old8Exception>(action);
        Assert.Equal("runtime_pos.old8", error.Position.FileName);
        Assert.Equal(3, error.Position.Line);
    }

    [Fact]
    public void DebugLocationsCanBeDisabled()
    {
        const string code = "a <- 1\nPrintLine(a)\n";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, "no_marker.old8");
        var debugMap = new IlDebugMap();

        var previous = IlCompilerOptions.DebugLocationsEnabled;
        try
        {
            IlCompilerOptions.DebugLocationsEnabled = false;
            Old8Lang.Compiler.Compiler.Compile(ast, "no_marker.old8", interpreter, debugMap);
        }
        finally
        {
            IlCompilerOptions.DebugLocationsEnabled = previous;
        }

        Assert.Empty(debugMap.Locations);
    }
}
