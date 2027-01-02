using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;

namespace Old8Lang.Bytecode.Core;

/// <summary>
/// 虚拟机在共享运行时中暴露的最小契约。
/// </summary>
/// <remarks>
/// 运行时值、实例方法与反射辅助需要在 VM 模式下访问当前虚拟机；具体
/// <c>VirtualMachine</c> 实现位于 <c>Old8Lang.VirtualMachine</c>，Runtime 只依赖本接口。
/// </remarks>
public interface IVirtualMachine
{
    /// <summary>读取全局变量。</summary>
    object? GetGlobalVariable(string name);

    /// <summary>枚举全部全局变量。</summary>
    IEnumerable<KeyValuePair<string, object?>> GetAllGlobalVariables();

    /// <summary>
    /// 枚举字节码里声明的接口元数据。
    /// </summary>
    /// <remarks>
    /// 接口不是运行期值，没有全局变量槽位，只能从字节码文件读取；
    /// 反射（IsInterface / GetAllTypes）需要它才能与解释器口径一致。
    /// </remarks>
    IEnumerable<InterfaceMetadata> GetInterfaces() => [];

    /// <summary>枚举字节码里声明的 mixin 元数据（同样不在全局变量表里）。</summary>
    IEnumerable<MixinMetadata> GetMixins() => [];

    /// <summary>读取常量池项。</summary>
    object? GetConstant(int index);

    /// <summary>调用函数值对象。</summary>
    object? CallFunctionObject(object? funcObj, object?[] arguments);

    /// <summary>
    /// 异步调用函数值对象：异步函数在工作虚拟机中运行并返回任务。
    /// 默认实现退回同步调用，供非虚拟机实现使用。
    /// </summary>
    Task<object?> InvokeFunctionObjectAsync(
        object? funcObj,
        object?[] arguments,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(CallFunctionObject(funcObj, arguments));

    /// <summary>在线程工作项中调用函数值对象。</summary>
    object? ExecuteFunctionObjectInWorker(object? funcObj, object?[] arguments);

    /// <summary>
    /// 在启动工作线程或并发任务前开启全局槽位并发保护（防止跨线程读写类型化值撕裂）。
    /// </summary>
    void EnableConcurrentGlobals() { }

    /// <summary>按函数元数据执行函数并返回结果。</summary>
    object? ExecuteFunctionAndGetResult(FunctionMetadata function, object?[] args);

    /// <summary>由运行库宿主辅助调用对象实例方法（如属性 getter 序列化）。</summary>
    object? InvokeInstanceMethod(object instance, string methodName, object?[] args) =>
        throw new NotSupportedException($"当前虚拟机不支持宿主调用实例方法 '{methodName}'");

    /// <summary>把模式中的 union 类型名解析到当前 VM 可见的声明身份。</summary>
    UnionPatternResolution? ResolveUnionPatternType(string typeName) => null;

    /// <summary>读取对象属性 getter 的值（用于共享结构模式匹配）；不存在时返回 false。</summary>
    bool TryGetPropertyValue(object instance, string propertyName, SourcePosition position, out object? value)
    {
        value = null;
        return false;
    }

    /// <summary>
    /// 枚举虚拟机后端的单次来源（生成器等）；返回 null 时交给通用来源规则。
    /// </summary>
    IEnumerable<object?>? EnumerateSequenceSource(object? source) => null;

    /// <summary>
    /// 供原生模块绑定回调的上下文。异步函数等工作线程没有显式压入上下文，由此取得；返回 null 表示不提供。
    /// </summary>
    Old8Lang.Runtime.NativeCallContext? NativeCalls => null;

    /// <summary>
    /// 稳定的执行会话标识。同一虚拟机实例及其派生 worker 共享同一标识，
    /// 用于按执行会话隔离日志配置等标准库状态；返回 null 表示不提供。
    /// </summary>
    object? SessionKey => null;
}
