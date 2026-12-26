using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Interpreter;

namespace Old8Lang.Debugging;

/// <summary>
/// 解释执行期间的调试探针。宿主（例如 DAP 服务端）实现该接口后挂到
/// <see cref="VariateManager.DebugHook"/> 上，解释器会在执行语句与调用函数时回调。
/// 回调返回 true 表示已经处理完暂停（阻塞到客户端继续），可以接着执行。
/// </summary>
public interface IDebugExecutionHook
{
    /// <summary>
    /// 一个源文件（入口脚本或导入的模块）解析完成、执行之前调用。随后执行的就是这棵语法树中的节点。
    /// </summary>
    void OnSourceLoaded(string filePath, BlockStatement program)
    {
    }

    /// <summary>
    /// 在执行一条语句之前调用。返回 true 表示可以继续执行（暂停流程已结束）。
    /// </summary>
    bool ShouldPauseBeforeStatement(OldStatement statement, VariateManager manager, string filePath, string? functionName);

    /// <summary>
    /// 在进入用户函数（或 lambda）之前调用。
    /// </summary>
    bool OnFunctionEnter(string functionName, SourcePosition position, VariateManager manager);

    /// <summary>
    /// 在用户函数返回（正常或异常）之后调用。
    /// </summary>
    void OnFunctionExit(string functionName);

    /// <summary>
    /// 记录一次函数调用的耗时与线程分配量，用于性能面板。
    /// </summary>
    void RecordFunctionExecution(string functionName, long elapsedTicks, long allocatedBytes);
}
