using Old8Lang.AST.Statement;

namespace Old8Lang.ExternProviders;

/// <summary>
/// 脚本类 extern（Python 脚本/模块、JavaScript）的宿主调用契约。
/// 实现由带脚本运行时的扩展程序集提供，Runtime 与各执行后端只持有本抽象。
/// </summary>
public interface IScriptExternInvoker
{
    /// <summary>
    /// 调用脚本外部函数。
    /// </summary>
    /// <param name="externType">外部函数类型。</param>
    /// <param name="source">外部资源路径或模块名。</param>
    /// <param name="funcName">外部函数名。</param>
    /// <param name="args">实参列表。</param>
    /// <param name="scriptBaseDirectory">相对脚本路径的基准目录（可选）。</param>
    /// <returns>脚本函数返回值。</returns>
    object? Invoke(ExternType externType, string source, string funcName, object?[] args, string? scriptBaseDirectory);
}
