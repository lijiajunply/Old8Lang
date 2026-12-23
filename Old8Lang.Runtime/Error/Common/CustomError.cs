using Old8Lang.AST;

namespace Old8Lang.Error;

public class CustomError(IOldLangTree node, string message) : RuntimeError(node, "RUNTIME_ERROR", message)
{
    // 同步 await 为宿主异常创建语言错误时，保留故障来源供 async scope 去重。
    internal Exception? AwaitedFailure { get; init; }
}
