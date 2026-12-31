using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.AnyValues;

public partial class AnyLangValue
{
    /// <summary>
    /// 在调用方作用域中执行 <c>dispose</c>（优先）或 <c>Dispose</c> 释放方法。
    /// 与旧入口不同，释放异常原样向外传播（用于 <c>using</c> 的 R4 语义）。
    /// </summary>
    /// <returns>找到并执行了释放方法时为 true；未定义释放方法时为 false。</returns>
    public bool TryDispose(VariateManager manager)
    {
        if (_isDisposed)
            return true;

        _isDisposed = true;

        var disposeMethods = Metadata.MethodTable.LookupMethod("dispose");
        if (disposeMethods is null || disposeMethods.Count == 0)
            disposeMethods = Metadata.MethodTable.LookupMethod("Dispose");
        if (disposeMethods is null || disposeMethods.Count == 0)
            return false;

        var disposeMethod = disposeMethods[0];
        if (disposeMethod.ParameterIds is { Count: > 0 })
        {
            throw new InvalidOperationError(
                this,
                $"类 {ClassId.IdName} 的 dispose 方法不能有参数。");
        }

        var disposeResult = ExecuteMethod(disposeMethod, [], null, manager, Position);
        if (disposeResult is TaskLangValue disposeTask)
            disposeTask.Await();
        return true;
    }
}
