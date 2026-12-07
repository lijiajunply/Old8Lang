namespace Old8Lang.Interpreter;

/// <summary>
/// 作用域出栈监听器：在 <see cref="VariateManager.RemoveChildren"/> 清空作用域字典之前收到通知。
/// </summary>
/// <remarks>
/// 延迟求值捕获（如惰性推导式、闭包共享捕获环境）借此在绑定所在帧退出前接管/冻结绑定；
/// 监听器只能做同步的簿记，不得修改作用域栈。
/// </remarks>
internal interface IFramePoppingListener
{
    void OnFramePopping(VariateManager manager);

    /// <summary>
    /// 当前即将出栈的作用域字典是否被监听器接管。
    /// 返回 true 时管理器不得清空/回池该字典（绑定帧已被延迟求值捕获共享）。
    /// </summary>
    bool RetainsPoppedScope(VariateManager manager);
}
