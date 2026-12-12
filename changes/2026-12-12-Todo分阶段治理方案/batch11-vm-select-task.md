# 批次 11：VM select 接收写回与 Task 续延 `.Result`

本轮修复 `changes/Todo.md` 中两条 VM 遗留缺陷，探针文件放在 `/tmp/batch11st/`（不入库）。

- 缺陷 1：VM 函数体内 `select` 接收写回外层/全局变量不生效。
- 缺陷 2：VM `Task.Then/Catch/ContinueWith` 的 `.Result` 传播不稳定。

## 1. 缺陷 1：select 接收写回位置

### 探针与修复前后

探针 `select_writeback.old8`（全局 `v`，函数体内 `case v from ch`，先发送 200 再调用）：

```text
-f : in=200 / ret=200 / outer=200      （参照）
-vm 修复前: in=200 / ret=200 / outer=0
-vm 修复后: in=200 / ret=200 / outer=200
```

另两个同源探针（修复前 `-vm` 均为 `outer=0`，修复后 `outer=200`）：

| 探针 | 场景 | 修复后 `-f` / `-vm` |
|------|------|---------------------|
| `select_writeback_il2.old8` | 通道作参数传入，写回全局 | 均 `in=200 / ret=200 / outer=200` |
| `select_writeback_nested2.old8` | 内层函数捕获外层局部 `v` 后写回 | 均 `in=200 / ret=200 / outer=200` |
| `select_writeback_late_global.old8` | 全局在函数定义**之后**声明 | 均 `in=7 / ret=7 / outer=7` |

说明：本缺陷的 IL 形态（函数体写全局）修复前同样得到 `outer=0`，属于另一条已登记的 IL 缺陷；
解释器是唯一可作参照的实现。

### 根因与修复

`Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Special.cs` 的 `VisitSelectStatement`
接收分支只认局部槽：命中局部变量才 `StoreLocal`，其余情况一律 `DeclareLocalVariable` 新开局部槽。
于是写回落在函数自己的局部，返回后外层/全局仍是旧值；顶层执行时目标本来就是全局槽的镜像，所以看起来正常。

修复：把「按目标变量实际存储位置写回」抽成 `EmitBindingWriteBack(name)`
（`BytecodeVisitor.Statements.Basic.cs`，解析顺序：局部槽 → 闭包捕获的共享单元 → 全局表 →
主函数顶层新全局 → 其余作用域新局部，与普通赋值、数组剩余解构一致），select 接收分支改调它；
原 `EmitRestDestructuredTargetStore` / `EmitRestDestructuredTypeCheck` 相应改名为
`EmitBindingWriteBack` / `EmitBindingTypeCheck`，两条写入路径共用同一份只读与注解守卫。

## 2. 缺陷 2：`Task.Then/Catch/ContinueWith` 的 `.Result`

### 探针与修复前后

探针 `task_result.old8`（`Task.Run(...).Then/Catch/ContinueWith(...).Result`，读取前无 `Sleep`）：

```text
-f : then=42 / continuewith=6 / catch=caught: …
-il: then=42 / continuewith=6 / catch=caught: boom
-vm 修复前: then=null / continuewith=null / catch=null
-vm 修复后: then=42 / continuewith=6 / catch=caught: boom
```

`task_result_sleep.old8`（读取前 `Sleep(300)`）修复前三模式一致，说明续延本身会执行、结果也确实写进了底层任务，
只有「读得太早」时拿不到；修复后不等待也能稳定取到，连续 5 次 `-vm` 运行输出完全一致。

### 根因与修复

VM 的 `t.Result` 编译成 `GetField "Result"`，运行期走反射读属性，命中
`Old8Lang.Runtime/AST/Expression/Value/Async/TaskLangValue.cs` 的 `Result` getter。
该 getter 原先只在任务**已成功完成**时取底层结果，否则直接返回 `null`——于是 `.Result` 的取值
取决于任务完成时序，表现为「重跑偶尔才对」。

修复：`Result` getter 在任务未完成时改为阻塞等待（`Await()`），与解释器的
`Dot` 分支 `"Result" => Await()` 一致；失败/取消也在此抛出（解释器同样如此）。
修复落在 Runtime 的共享值上而不是 VM 的反射分支，避免同一语义在三个后端各写一遍。

## 3. 回归测试

新增 `tests/Old8Lang.Tests.Backends/VirtualMachine/VMSelectWriteBackAndTaskResultTests.cs`
（`[Collection("Sequential")]`，8 条，断言精确值）：

- `SelectReceive_InFunction_WritesBackToGlobalVariable`（全局写回，`in/ret/outer` 全 200）
- `SelectReceive_InFunction_WritesBackToGlobalVariableVisibleToCaller`（用 `GetGlobalVariable("v")` 断言 7）
- `SelectReceive_InNestedFunction_WritesBackToCapturedOuterLocal`（捕获外层局部写回）
- `SelectReceive_AtMainTopLevel_StillWritesBackToGlobal`（顶层护栏，修复前后都通过）
- `TaskThen_Result_ReturnsCallbackValue` / `TaskCatch_Result_ReturnsCallbackValue` /
  `TaskContinueWith_Result_ReturnsCallbackValue`
- `TaskContinuationResults_AreStableAcrossRepeatedExecution`（同一段代码连跑 5 次，结果恒为 `42|6|caught: boom`）

修复前把这些用例跑在旧代码上：8 条里 7 条失败（只有顶层护栏通过），确认覆盖到真实缺陷。

Conformance 侧同步收口被这两处修复影响的登记：

- `ApiTaskStaticClassConformanceTests`：`API-STC-TASK003-N1`（`Task.Run(...).Result` / `Task.StartNew(...).Result`）
  三模式已一致，移除 `KnownDefectLink`；已知缺陷清单删掉 `API-STC-009`、`API-STC-010`、`API-STC-002`
  （`Task.WhenAll(...).Result` 三模式已一致），`API-STC-003` 改写为「IL 返回内层 Task、VM 返回内层 Task 包装」。
- `ApiTaskInstanceConformanceTests`：删除只声明 VM 缺陷的 `TaskContinuationResults_AreDeclaredVmKnownDefects`
  （缺陷已修，用例本身只剩一份字典断言）。

## 4. 验证

```bash
export PATH="/usr/local/share/dotnet:$PATH"
dotnet build Old8Lang.sln -c Release                                   # 0 错误

# 定向回归
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release \
  --filter "FullyQualifiedName~VMSelectWriteBackAndTaskResultTests"    # 8/8 通过

# 后端全量（含解释器/IL/VM 三目录）
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release
# Passed: 1656, Failed: 0, Skipped: 2

# Runtime（TaskLangValue 所在程序集）
dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj -c Release   # 209/209

# Conformance：Task/Async/Channel/Select 子集
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release \
  --filter "FullyQualifiedName~Task|FullyQualifiedName~Async|FullyQualifiedName~Channel|FullyQualifiedName~Select"
# Passed: 118, Failed: 0

# 既有 .old8 用例
./apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App -vm tests/TestFiles/Backends/VirtualMachine/task_methods_vm_test.old8
# All Task VM Tests Passed
```

## 5. 遗留（未在本批处理）

- 解释器 `.Catch` 传给回调的异常消息带 ANSI 颜色与时间/位置等整段格式化文本
  （`caught: [31m[RUNTIME_ERROR] boom…`），与 IL/VM 的 `caught: boom` 不一致；属解释器的错误消息口径问题。
- IL 仍有同源缺陷：函数体内 select 写回全局不生效、`Task.Delay(...).Await()` 返回 null、
  `Task.WhenAny(...).Result` 返回内层 Task、`Task.Factory.StartNew(...).Result` 抛 `RUNTIME_ERROR`。
- VM 的 `Task.WhenAny(...).Result` 仍返回内层任务包装（`Task(Completed: "a")`），与解释器的内层结果值不同。
- `changes/Todo.md` 中两条对应条目（`VM：函数体内 select 接收写回外层/全局变量不生效`、
  `VM：Task.Then/Catch/ContinueWith 的 .Result 传播不稳定`）可由维护者按本批结论关闭；本批未改 Todo 文件。
