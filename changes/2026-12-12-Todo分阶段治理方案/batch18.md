# 批次 18：defer/using 生命周期、泛型约束与泛型类静态成员

状态：进行中（三代理并行：lifecycle / constraints / generic-static）。基线 HEAD `36d92793`（批次 17 提交后），探针在 `/tmp/b18/`。

## 0. 基线与契约（当前版本实测）

| 项 | 基线下现象 | 裁决 / 目标 |
|---|---|---|
| `using` 调用用户 `dispose()` | `-f`/`-vm` 调用，`-il` 从不调用（`open=true`） | 三模式在块结束时调用一次 |
| `using`+`defer` 的 dispose 次数 | `-vm` 块尾一次、函数尾又一次（双重调用） | 只调用一次 |
| 循环内 `defer` 注册次数 | `-f`/`-vm` 3，`-il` 1（最后一次覆盖） | 三模式每次迭代各注册一次 |
| `defer` 引用循环变量 | `-f` `Defer 3/2/1`；`-vm` `Defer 3` ×3；`-il` 编译期「变量 'i' 未声明」 | 每轮独立变量单元，三模式 `Defer 3/2/1` |
| `defer` 内 `throw` | `-f` stderr 打印 `Defer执行异常: …`、其余 defer 继续、外层 catch 不触发；`-il` 静默吞掉；`-vm` 逃逸到外层 catch、跳过剩余 defer | 按语法文档：打印、继续剩余 defer、不传播 |
| `try/catch` 内 `break`/`continue` | 三模式 `count: 5, sum: 18` | 已修复，仅复测留痕 |
| `where T: comparable` 隐式特化 | 三模式 `1 / -1 / -1`（IL 额外打印 `[DEBUG] Reusing existing specialization`） | 语义已通；本批移除 stdout 调试输出 |
| 泛型类 `where T: class` 失败 | 三模式语言级 `TYPE_ERROR`（解释器运行期可捕获，IL/VM 编译期） | 已收口，仅复测留痕 |
| `class Has implements IHas` 满足 `<T: IHas>` | `-f`/`-il` 误报 `TYPE_ERROR`；`-vm` 正常 | 三模式接受合法实现 |
| `class Child extends Base` 满足 `<T: Base>` | 三模式均误报 `TYPE_ERROR` | 三模式接受合法继承 |
| 泛型类静态成员 `Holder.count` / `Holder.bump()` | `-f` `count=2`；`-il` 编译期「变量 'Holder' 未声明」；`-vm` `NAME_ERROR` | 三模式 `count=2`，静态成员在特化间共享 |

## 1. 代理结果

三个代理均基于旧基线 `7a31a185` 产出，已逐文件移植到主基线 `36d92793`。

### 1.1 lifecycle 代理（`agent-general-purpose-b870feee`）

- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Special.cs`：`VisitDeferStatement` 改为把 defer 体编译成零参闭包（`<defer_GUID>`），经 `EmitClosureOrFunction` 注册。
- `OpCode.DeferClosure = 0xC8`（`Old8Lang.Runtime/Bytecode/OpCode.cs` 所在目录），VM 在 `VirtualMachine.Instructions.Defer.cs` 弹出动作并压入 `CallFrame.PushDeferredAction`。
- `VirtualMachine.Exceptions.cs`：`ExecuteDefers` 先排空闭包动作（独立调用帧、单动作异常隔离、栈深裁剪），再走旧的 inline 路径（包 try/catch/finally 恢复 IP）；异常统一按 `LifecycleRuntime.DeferExceptionPrefix` 打到 stderr。
- 新增 `Old8Lang.Runtime/Execution/DeferStatementScanner.cs`（排除嵌套函数/类的 defer 扫描）与 `Old8Lang.Runtime/Execution/LifecycleRuntime.cs`（前缀常量、`ReportDeferFailure`、`dispose`/`Dispose` 路由到 `IDisposable`）。
- IL 侧：`CompilerVisitor.Statements.cs`、`FuncLangValueIlCompilerExtensions.cs`、`LocalManager.cs`、`UsingStatementRuntimeExtensions.cs`、`ClassInitRuntimeExtensions.cs` 补齐 using 调 dispose、循环 defer 每轮注册、循环变量捕获。
- VM 根因修复：`ClosureCaptureAnalyzer` 曾漏掉 `FuncRunStatement`（其 `Count == 0`），导致裸调用表达式里的循环变量不被捕获；补 `FuncRunStatement` 分支后循环变量捕获为 UpValueCell。
- 结果：`defer_loop2` 三模式 count=3；`defer_loop_var` 三模式 `Loop 1/2/3` + `Defer 3/2/1`；`defer_cstyle` `D2/D1/D0`；`defer_throw` 打印 `Defer执行异常: Defer error`、继续 `Defer 1`/`After`、外层 catch 不触发；`using_defer` dispose 一次且块后 `open=false`；`dispose_using` `open=false`。

### 1.2 constraints 代理

- `GenericConstraintValidator.cs` 新增 `IsLanguageTypeAssignable`/`InterfaceReaches` 与带 manager 的 `ValidateWithDotNetType` 重载，接口实现与基类继承都按语言类型关系判定。
- 联动 `InterpreterVisitor.Expressions.cs`、`InterpreterVisitor.Values.cs`、`ExtensionMethodWrapper.cs`、VM `BytecodeVisitor.Generics.cs`。
- 移植时与主基线的 comparable 分支冲突：保留主基线 `NormalizeTypeName` + `SatisfiesBuiltInConstraint` + TypeError 路径，合并两套辅助方法。
- 结果：`iface_constraint`/`base_constraint` 三模式接受；`constraint_class` 三模式语言级 `TYPE_ERROR`；`comparable2` 三模式 `1/-1/-1`。

### 1.3 generic-static 代理

- IL：`TryDefineGenericStaticShell` 为非泛型静态壳建字段并登记进 `LocalManager.ClassVar`；`DotOperatorILHelper.TryResolveGenericStaticShell` 让 `Holder.count`/`Holder.bump()` 在特化间共享同一组静态字段。
- `TypeInferenceVisitor.ExpressionsAndValues.cs`、`GenericClassSpecializer.cs`、`GenericMethodSpecializer.cs` 配合静态壳；`GenericMethodSpecializer` 的 `[DEBUG] Reusing existing specialization` stdout 输出已删除。
- VM：`BytecodeVisitor.Expressions.Generic.cs`、`BytecodeVisitor.Statements.Definitions.cs`、`BytecodeVisitor.Values.cs` 增加泛型类静态成员解析。
- 结果：`generic_static` 三模式 `count=2`。

## 2. 合并与验证

- 移植中发现 `git apply` 因 `BytecodeVisitor.Generics.cs` 残留未解决冲突标记而整体回滚，补完冲突解决后分文件重放；`NormalizeTypeName` 从 `git show HEAD` 原样恢复。
- 严格档回归（移植后首次跑）：SYN-OOP-005-N1 IL 报「类 'Box' 中未找到方法 'get'」——静态壳对无静态成员的泛型类也生成，抢占类名解析；修复：`TryDefineGenericStaticShell` 在 `template.StaticVariates.Count == 0` 时直接返回。SYN-OOP-005-N2 报「预期语言错误但执行成功」——用例残留旧 ModeOverrides，删除后按 `1,s,2` 成功契约通过。
- 复测：`oop005n1` 三模式 `99,ok|null,true,x,false,7,false`；`oop005n2` 三模式 `1,s,2`；`generic_static` 三模式 `count=2`。
- 严格档全量（`O8_CONFORMANCE_STRICT=1`）：`Failed: 4, Passed: 991, Total: 995`，失败仅剩 4 条已知缺陷 `API-MOD-VECTOR-STATIC-N1`、`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1`。
- 场景目录：`update_scenario_catalog.py` → `uncoveredScenarios: 0`（entries 848 / executableCases 617 / coveredScenarios 2683 / mappingRate 0.8748）。
