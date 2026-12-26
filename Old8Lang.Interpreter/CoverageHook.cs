using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Debugging;
using Old8Lang.Testing.Coverage;

namespace Old8Lang.Interpreter;

/// <summary>
/// 解释模式的行覆盖率探针：按语句节点计数，不依赖运行时的当前路径判断归属
/// </summary>
public sealed class CoverageHook(CoverageCollector collector) : IDebugExecutionHook
{
    public void OnSourceLoaded(string filePath, BlockStatement program) => collector.AddSource(filePath, program);

    public bool ShouldPauseBeforeStatement(OldStatement statement, VariateManager manager, string filePath, string? functionName)
    {
        collector.FindLine(statement)?.Hit();
        return true;
    }

    public bool OnFunctionEnter(string functionName, SourcePosition position, VariateManager manager) => true;

    public void OnFunctionExit(string functionName)
    {
    }

    public void RecordFunctionExecution(string functionName, long elapsedTicks, long allocatedBytes)
    {
    }
}
