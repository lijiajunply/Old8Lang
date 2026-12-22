using Old8Lang.Interpreter;

namespace Old8Lang.Runtime.Contracts;

/// <summary>Roslyn 编译产物模块的统一入口契约。</summary>
public interface IOld8CompiledModule
{
    /// <summary>执行模块顶层代码。</summary>
    void Execute(IlExecutionContext context);

    /// <summary>把模块顶层变量回写至宿主变量管理器。</summary>
    void ExportGlobals(VariateManager target);
}
