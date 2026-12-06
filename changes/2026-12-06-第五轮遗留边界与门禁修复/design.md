# 设计方案：第五轮遗留边界与门禁修复

## 1. 内存 IL 与持久化 DLL 统一共享捕获环境

### 1.1 根因
- 现有 `FuncLangValueIlCompilerExtensions.TryAdoptSharedCaptureEnvironment` 仅在首次遇到顶层闭包且 `local.SharedCaptureEnvironmentLocal is null` 时，将当时已捕获的局部变量重定向到该闭包的 `object[]` 环境。
- 当函数体内存在第二个闭包（且之间新增了局部变量如 `matchedCount`，或捕获集合扩展）时：
  1. `TryEmitSharedEnvironmentLoad` 因槽位数量不匹配返回 `false`，新建第二个 `object[]`；
  2. `TryAdoptSharedCaptureEnvironment` 因 `SharedCaptureEnvironmentLocal is not null` 直接返回，新局部变量未重定向，外层读取仍读旧的 `LocalBuilder`；
  3. 两个闭包持有不同的 `object[]`，共享变量的互相写回也会割裂。
- 持久化 DLL（`PersistedAssemblyHelper.EmitPersistedLambdaClosure`）直接调用 `EmitCaptureArray`，完全未接入共享环境机制，导致即使单闭包写回标量局部也不会反映回外层。

### 1.2 选定方案：函数入口轻量预分析 + 统一共享环境数组
1. 在 `Old8Lang.Runtime` 的 `LocalManager` 中新增：
   - `PlannedSharedCaptureSlots`（`Dictionary<string, int>`）：预规划的共享捕获槽位映射（变量名 -> 槽位下标）。
   - 辅助方法用于查询/登记已初始化的共享槽位。
2. 在 `Old8Lang.Compiler` 新增 `SharedCapturePlanner`（AST 轻量静态分析器）：
   - 分析函数体 `BlockStatement`（或顶层块）中**顶层直线代码（`BlockDepth <= 1`）**是否存在需要共享捕获的闭包：
     - 若无顶层闭包，或仅有一个直接 `return <lambda>` 的顶层闭包 -> **返回空计划**，100% 保留 `ClosureDisplayClassFactory.useDirectFields` 零数组优化。
     - 否则，收集这些顶层闭包中引用的自由变量名（跳过 lambda 自身形参名），与当前函数内声明的局部变量名、形参名（以及类方法内的 `this`）求交集，分配连续槽位 `0..N-1`。
     - 若当前函数本身是嵌套 lambda，被顶层子闭包引用的外层 `CapturedLocals` 暂保持快照行为，仅将当前函数自身的局部变量/形参与 `this` 纳入共享槽位（保留既有嵌套逃逸实例隔离语义）。
3. 在函数体编译开始时（普通函数、类方法、顶层脚本）：
   - 调用 `SharedCapturePlanner.PrepareSharedEnvironment(body, il, local)`：
     - 若规划出 `N > 0` 个槽位，发射 `newarr object[N]` 并存入 `local.SharedCaptureEnvironmentLocal`。
     - 将已存在于 `ArgumentIndices`（形参）或 `this`（类方法）且在计划中的变量，立刻装箱/存入对应槽位并登记到 `local.SharedCapturedLocals` 和 `local.SharedCaptureSlots`。
4. 变量首次赋值时（`CompilerVisitor.SetValueToIl.cs` / `CompilerVisitor.Statements.cs`）：
   - 若变量名尚未在 `SharedCapturedLocals` 中，但在 `PlannedSharedCaptureSlots` 中：
     - 按推断类型将值写入 `sharedEnv[slot]`，并登记 `local.SharedCapturedLocals[name] = new CapturedLocal(slot, valueType)`、`local.SharedCaptureSlots[name] = slot`、`local.LocalVarTypes[name] = valueType`（同时保留原有 `LocalDelegateTypes` 登记逻辑）。
   - 后续读写自动命中 `TryGetSharedCapturedLocal`，与既有 `WidenSharedCapturedSlot` 完全兼容。
5. 顶层闭包创建时（内存 IL `ClosureDisplayClassFactory` / `FuncLangValueIlCompilerExtensions` 与持久化 DLL `PersistedAssemblyHelper` 统一走同一路径）：
   - 若 `local.SharedCaptureEnvironmentLocal is not null && local.BlockDepth <= 1` 且本次闭包的捕获集合可由共享环境承载：
     - 直接复用 `local.SharedCaptureEnvironmentLocal`（零额外数组分配！）；
     - 闭包内 `funcLocal.CapturedLocals` 的槽位下标直接映射为 `SharedCaptureSlots[name]`（而不是从 0 重排）。
   - 若 `BlockDepth > 1`（例如 `if`/`while` 内部创建的闭包），仍保持原有快照语义与 `useDirectFields` 优化，不破坏循环变量快照行为。

## 2. 持久化 DLL 用户类字段捕获与读写修复

### 2.1 根因
在 .NET 10 `PersistedAssemblyBuilder` 下，用户定义类调用 `CreateType()` 后返回的类型实例仍然是 `TypeBuilder` 的子类（`MetadataTypeBuilder`）。代码中有两处对 `TypeBuilder` 的防御性跳过逻辑误伤了持久化模式：
1. `LocalManager.EmitLoadCapturedLocal`（以及 `CompilerVisitor.Expressions.cs` / `FuncLangValueIlCompilerExtensions.cs` 中读取共享捕获的 `castclass`）：条件 `type is not TypeBuilder` 跳过了 `castclass OrderStats`，使栈顶保持 `object`，后续 `ldfld`/`stfld` 触发 `System.InvalidProgramException`。
2. `CompilerVisitor.Statements.cs` 的非 `this` 字段赋值分支（`obj.field <- value`）：在压栈 `obj` 和 `value` 后，条件 `if (leftType is not TypeBuilder && leftType != typeof(object))` 跳过了 `stfld` 且未清理求值栈，触发 `System.InvalidProgramException`。
3. 附带发现：`PersistedAssemblyHelper.EmitPersistedLambdaClosure` 未初始化 `funcLocal.ReturnValueLocal`，同步补齐。

### 2.2 修复方案
1. 捕获读取的 `castclass` 条件改为：`type != typeof(object) && (local.IsPersistedAssemblyMode || type is not TypeBuilder)`（`LocalManager.EmitLoadCapturedLocal` 直接检查 `IsPersistedAssemblyMode || captured.Type is not TypeBuilder`）。
2. `CompilerVisitor.Statements.cs` 非 `this` 字段赋值分支：
   - 当 `leftType is TypeBuilder && leftType == local.InClassEnv` 时，从 `local.FieldVar` 获取 `FieldBuilder` 并执行 `EmitFieldValueConversion` + `stfld`；
   - 当 `leftType != typeof(object)`（含持久化模式已创建的 `TypeBuilder`）时，正常查询 `leftType.GetField` / `GetProperty` 并执行 `stfld` / `callvirt`；
   - 当 `leftType == typeof(object)` 或反射找不到静态字段时，确保不会遗留未消费的求值栈元素（回退到运行期动态属性设置辅助或显式报错）。
3. `PersistedAssemblyHelper.EmitPersistedLambdaClosure` 在无捕获静态方法和有捕获显示类方法中补齐 `funcLocal.ReturnValueLocal`。

## 3. `CompileChurnRunner` 测量门禁补齐

### 3.1 设计
1. 在 `CompileChurnRunner` 中新增 `AcceptanceResult` 记录类型与公开纯函数 `EvaluateAcceptance(ChurnReport report)`：
   - 通用校验：
     - `StoppedEarly == false`
     - `RequestedCheckpoints.Length > 0` 且 `CompletedIterations == RequestedCheckpoints[^1]`
     - `Checkpoints.Count == RequestedCheckpoints.Length` 且每个请求检查点均有对应记录
     - `FinalRetainedClosuresValid == true` 且全部检查点 `RetainedClosuresValid == true`
     - 全部检查点 `StaticDelegatesCount == 0 && StaticFunctionValuesCount == 0 && StaticClosureTemplatesCount == 0`
   - 分组校验（显式区分预期保留、并发常量根与异常增长）：
     - `same-lambda` / `reuse-host-lambda` / `diff-lambda`：`WeakAssembliesTracked == final.Iteration`，`WeakAssembliesAliveAfterGc == 0`，`LiveCollectibleDynamicAssemblies == 0`。
     - `retain-closures`：`WeakAssembliesTracked == final.Iteration`，`WeakAssembliesAliveAfterGc == 0`，`LiveCollectibleDynamicAssemblies == 5`（显式常量 `ExpectedRetainedClosuresCount = 5`）。
     - `concurrent-2` / `concurrent-4`：所有检查点 `LiveCollectibleDynamicAssemblies >= 0 && LiveCollectibleDynamicAssemblies <= workers`（允许每 worker 最多 1 个并发常量根，超出即判异常增长）。
     - `control-exec`：`LiveCollectibleDynamicAssemblies <= 1`；`control-parse-same` / `control-parse-diff` / `no-lambda`：`LiveCollectibleDynamicAssemblies == 0`。
2. `ChurnReport` 增加 `AcceptanceResult Acceptance` 字段（或由 `ExecuteGroup` 计算写入），Markdown 报告输出验收状态与失败原因列表。
3. `CompileChurnRunner.Run` 返回 `report.Acceptance.Passed ? 0 : 1`。
4. 在 `Old8Lang.Benchmarks/Tests/CompileChurnAcceptanceTests.cs` 新增完整故障注入测试（覆盖预算中止、采样不完整、弱引用残留、静态注册表增长、`retain-closures` 5 vs 4/6、`concurrent-4` 4 vs 5，以及端到端 `CompileChurnRunner.Run` 返回码测试与历史第五轮 JSON 校验）。
