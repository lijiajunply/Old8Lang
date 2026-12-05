# design

IL 发射必须与类型推断的栈类型一致，优先修正共享根因而非单独给 ToStr 打补丁。字符串测试分开验证结果、分配和对象可回收性，不以全进程 GC 净差正负判定正确性或泄漏。await 先检查控制流和并发恢复协议，并建立可控完成时机回归。代码按 Compiler / Runtime / Tests 归属。


## 实施结论

IL 复现锁定为 `sum:int <- 0; values:list <- {3}; sum <- values.Pop(); sum.ToStr()`。字段固定 int，分析槽位后续拓宽为 object；在 `PersistedAssemblyHelper.EmitLoadGlobal` 按请求类型转换读取值，与内存全局读取的栈约定一致。覆盖 int/double/bool/string 与动态方法参数；不改成员分派器。

await 原偶发失败没有复现。补充受控任务完成、同步/异步续体、两个分支与嵌套异步调用的 400 次回归；检查状态派发、局部变量提升与 awaiter 保存/恢复协议后未定位根因，不改 async 生产代码，不关闭 Todo。
