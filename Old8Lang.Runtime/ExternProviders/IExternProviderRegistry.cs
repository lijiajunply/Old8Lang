using Old8Lang.AST.Statement;

namespace Old8Lang.ExternProviders;

/// <summary>
/// 外部语言提供者与脚本调用器的可注入注册表。
/// 内置 Native/C# 提供者始终可用；Python/JavaScript 等脚本能力由宿主组合根显式注册。
/// </summary>
public interface IExternProviderRegistry
{
    /// <summary>已注册提供者的外部函数类型。</summary>
    IReadOnlyCollection<ExternType> SupportedProviderTypes { get; }

    /// <summary>
    /// 注册外部语言提供者工厂。
    /// </summary>
    /// <param name="externType">外部函数类型。</param>
    /// <param name="factory">提供者工厂。</param>
    void RegisterProvider(ExternType externType, Func<IExternProvider> factory);

    /// <summary>
    /// 尝试为指定类型创建外部语言提供者。
    /// </summary>
    /// <param name="externType">外部函数类型。</param>
    /// <param name="provider">创建成功时的提供者实例。</param>
    /// <returns>存在对应提供者时返回 <c>true</c>。</returns>
    bool TryCreateProvider(ExternType externType, out IExternProvider? provider);

    /// <summary>
    /// 注册脚本外部调用器。
    /// </summary>
    /// <param name="externType">外部函数类型。</param>
    /// <param name="invoker">脚本调用器。</param>
    void RegisterScriptInvoker(ExternType externType, IScriptExternInvoker invoker);

    /// <summary>
    /// 是否存在指定类型的脚本外部调用器。
    /// </summary>
    /// <param name="externType">外部函数类型。</param>
    /// <returns>已注册时返回 <c>true</c>。</returns>
    bool SupportsScriptInvocation(ExternType externType);

    /// <summary>
    /// 尝试调用脚本外部函数。
    /// </summary>
    /// <param name="externType">外部函数类型。</param>
    /// <param name="source">外部资源路径或模块名。</param>
    /// <param name="funcName">外部函数名。</param>
    /// <param name="args">实参列表。</param>
    /// <param name="scriptBaseDirectory">相对脚本路径的基准目录（可选）。</param>
    /// <param name="result">调用成功时的返回值。</param>
    /// <returns>存在对应脚本调用器时返回 <c>true</c>。</returns>
    bool TryInvokeScript(
        ExternType externType,
        string source,
        string funcName,
        object?[] args,
        string? scriptBaseDirectory,
        out object? result);

    /// <summary>
    /// 注册退出时执行的资源清理钩子（重复注册同一委托只保留一次）。
    /// </summary>
    /// <param name="hook">清理委托。</param>
    void RegisterShutdownHook(Action hook);

    /// <summary>
    /// 执行全部清理钩子并清空列表。
    /// </summary>
    void ShutdownAll();
}
