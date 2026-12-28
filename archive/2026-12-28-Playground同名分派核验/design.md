# 编译器与 VM 分派

主线已合入接收者分析。核对字节码的 CallMethod、CallSpread 及 VM 的类、混入和扩展方法分派，使用现有 Playground 预检与真实浏览器作为观察点。若发现接收者信息不足，另评估补充编译期绑定信息，不引入新的语言语法。

独立审核发现并已修复两点：

- VM 全局函数注册表按 `OrdinalIgnoreCase` 解析，预检原先按大小写精确匹配，`buffer`、`toListAsync`、`SPAWN` 等大小写变体可绕过执行前拦截。受限全局表现在按不区分大小写匹配，并覆盖普通调用、展开实参、命名实参和作为值读取。
- 线程相关入口只拦截了 `Spawn` 和 `ThreadCreate` 系列指令，`Thread.Sleep`、`Thread.CurrentThread`、`Sleep`、`GetCurrentThreadId` 会在 wasm 上进入运行期才报错。现在统一在执行前按“浏览器中不支持线程”拒绝。用户声明的同名函数仍可在绑定明确时正常使用。

接收者推断同时补齐了 `extension object` 同步路径：用户类实例在没有类/混入/类扩展成员时回退检查 `extension object`，内置接收者也按同一回退规则处理。危险方向仍保持保守：未知或混合接收者继续拒绝受限异步方法；`list`/`array`/`range` 的内置 `AsAsync` 不能被扩展遮蔽。

复审还发现 VM 的回调/可调用字段/运算符重载入口没有校验 `ParameterTypes`，而普通调用会校验；若预检信任参数类型注解，`[[1, 2]].Map(cb)` 可把 list 传给标注 `flow: Flow` 的形参并进入内置 `AsAsync`。因此本轮不把参数类型注解作为接收者证据（注解形参仍按未知接收者保守判断，可能误拒合法同步代码），并在 [Todo](../../changes/Todo.md) 登记 VM 回调入口参数校验缺口。独立复审待完成，签收结果记入 [test.md](test.md)。
