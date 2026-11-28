namespace Old8Lang.Debugging;

/// <summary>
/// 调试求值器访问某个执行后端当前状态的最小抽象。
/// </summary>
/// <remarks>
/// 解释模式与虚拟机模式的变量存储形态不同（<c>VariateManager</c> 存 <c>LangValueType</c>，
/// 虚拟机帧存 <c>VmValue</c> 槽位），求值器本身只依赖本接口，因此同一份表达式语义
/// 可以在两种后端上复用，不需要各写一套。
/// 实现方必须保证所有读取都是只读的：不得修改变量、不得触发用户代码。
/// </remarks>
public interface IDebugVariableProvider
{
    /// <summary>按名字读取一个可见变量（局部、参数或闭包捕获）。</summary>
    bool TryGetVariable(string name, out object? value);

    /// <summary>读取对象成员（字段 / 字典键 / 集合长度等）。</summary>
    bool TryGetMember(object? target, string memberName, out object? value);

    /// <summary>按下标读取元素，索引可为负（从末尾计数）。</summary>
    bool TryGetIndex(object? target, object? index, out object? value);

    /// <summary>读取切片，端点为空表示缺省边界。</summary>
    bool TryGetSlice(object? target, object? start, object? end, object? step, out object? value);

    /// <summary>把后端值转换成求值器使用的统一表示。</summary>
    object? Normalize(object? value);

    /// <summary>判断值是否属于给定语言类型名（用于 <c>is</c> 表达式）。</summary>
    bool IsInstanceOf(object? value, string typeName);
}
