# 第四十五批：Task / Thread 静态类 API 的 IL 偏差修复（2026-12-13）

对应一致性用例 `API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1`。

## 1. 现象

| 探针 | 契约输出（`-f` / `-vm`） | 修复前 `-il` |
|---|---|---|
| `Task.Delay(5).Await().ToStr()` | `delay=` | `delay=null` |
| `Task.Factory.StartNew(() -> 5).Result.ToStr()` | `factory=5` | 运行期 `ATTRIBUTE_ERROR 类型 'Task' 没有属性 'Result'` |
| `Thread.Sleep(1)` + `TaskScheduler.Default` + `Thread.CurrentThread()` | `sleep-ok` / `sched=TaskScheduler` / `current-ok` | 编译期 `IL验证错误 [IL001] ... CLR在创建委托时检测到无效IL代码` |

## 2. 根因

1. **Await 空值**：IL 的 `Task.Delay` 得到原生非泛型 `Task`，`TaskAwaitMethod.AwaitAnyTaskHelper` 对这类任务返回 C# `null`；后续 `.ToStr()` 落到「null → `"null"`」，而解释器/虚拟机得到 `VoidLangValue`（显示为空串）。
2. **`Task.Factory.StartNew`**：IL 无 `TaskFactory` 值对象，成员调用回落 CLR 反射，命中 `StartNew(Action)` 重载得到无结果任务，`.Result` 在语言层成员表里不存在。
3. **`TaskScheduler.Default`**：`CompilerVisitor` 的静态类访问分支对 `TaskScheduler` 不发射任何指令，但属性访问路径认为接收者已在栈上，CLR 据此判为无效 IL。

## 3. 修复

| 文件 | 内容 |
|---|---|
| `Old8Lang.Runtime/InstanceMethods/Implementations/Task/TaskAwaitMethod.cs` | 非泛型 `Task`（含 `VoidTaskResult` 状态机结果）Await 后返回 `VoidLangValue.Instance`，与另两模式一致。 |
| `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs` | ① `TaskScheduler.Default` 发射 `CreateDefaultTaskScheduler()`，返回 `TaskSchedulerLangValue`；② `Task.Factory.StartNew(...)` 按 `Task.Run` 语义发射（`GenerateTaskStartNew`），第二实参求值后丢弃，参数个数按 1–2 校验（命名实参经 `StaticClassNamedArguments.ReorderInstance("Task.Factory", ...)` 重排）。 |
| `Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs` | 同步 `TaskScheduler.Default` → `TaskSchedulerLangValue`、`Task.Factory.StartNew` → `Task<object>`，保证 IL 发射静态类型与推断一致。 |
| `Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs` | `await` 非泛型 `Task`（`GetResult()` 返回 void）改为压 `VoidLangValue.Instance` 而非 `Ldnull`，修掉 `await Task.Delay(...).ToStr()` 在 IL 得到 `"null"` 的同类偏差。 |

程序集边界未变：Runtime 未引用后端，Compiler 未引用 VM/Interpreter。

## 4. 探针（修复后三模式逐行一致）

| 探针 | `-f` | `-il` | `-vm` |
|---|---|---|---|
| `/tmp/b45taskstatic/t1.old8` | `delay=` `all=[1, 2]` `any=a` | 同 | 同 |
| `/tmp/b45taskstatic/t3.old8` | `factory=5` | `factory=5` | `factory=5` |
| `/tmp/b45taskstatic/t4.old8` | `sleep-ok` `sched=TaskScheduler` `current-ok` | 同 | 同 |
| `/tmp/b45taskstatic/t7.old8`（扩展） | `d=` `e=` `f=6` `g=7` `sched2=TaskScheduler` | 同 | 同 |

t7 覆盖的两处附带修复：`Task.Factory.StartNew(() -> 7, TaskScheduler.Default)` 原先 IL 报 `RUNTIME_ERROR（Parameter count mismatch.）`；`e <- await Task.Delay(2); e.ToStr()` 原先 IL 为 `null`。

回归探针 `t2`（Run/StartNew）、`t5`（`StartNew(action: ...)` 命名实参）、`t6`（裸 `Task.Factory`）行为未变化。

## 5. KnownDefectLink 与分类字典

- 删除 `API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1` 三条用例上的 `KnownDefectLink = Anchor`。
- `TaskStaticKnownDefects_AreCategorized` 删除已修复条目 `API-STC-001`、`API-STC-011`、`API-STC-012`，只保留 `API-STC-003`（见 §7 遗留 1，探针 t8 实测仍存在），断言改为 `Assert.Single(declared)`。
- **未改** `tests/Catalog/api-catalog.json`：三条 API 的 catalog 状态均为 `Mapped`、无 `statusNote`，无需同步文本。

## 6. 测试

环境：`export PATH="/usr/local/share/dotnet:$PATH"`、Release。

- `dotnet build Old8Lang.sln -c Release`：成功，0 错误。
- `O8_CONFORMANCE_STRICT=1 dotnet test tests/Old8Lang.Tests.Conformance -c Release --no-build --filter "FullyQualifiedName~ApiTaskStaticClass"`：22/22 通过（strict）。
- 追加回归：`--filter "FullyQualifiedName~ApiTask"` 31/31 通过；`--filter "FullyQualifiedName~Await|FullyQualifiedName~Async"` 50/50 通过。
- 未跑全量门禁（按任务约定）。

## 7. 遗留

1. **`Task.WhenAny` 含无结果任务**：`Task.WhenAny([Task.Delay(1)]).Result.ToStr()` 仍为 `-f` 空串 / `-il` `null` / `-vm` 空串。`.Await()` 路径已修，`.Result` 路径走的是另一处原生任务取值（未在本批范围），故保留 `API-STC-003` 分类条目。
2. **裸 `Task.Factory` 值建模**：`f <- Task.Factory; f.ToStr()` 为 `-f` `ATTRIBUTE_ERROR 类型 'TaskFactory' 没有属性 'ToStr'`、`-il` `NativeObject(System.Threading.Tasks.TaskFactory)`、`-vm` `TaskFactory`。属静态属性值对象在三模式的建模差异，与本批三条缺陷无关。
3. **`StartNew` 第二实参类型校验**：解释器/VM 要求第二实参必须是 `TaskScheduler`（否则 `TypeError`），IL 现为「求值后忽略任意类型」；仅值语义为忽略调度器，类型错误路径未对齐。
4. **共享命名实参表文本**：`StaticClassNamedArguments` 里 `["Task.Factory.StartNew"] = ["action", "cancellationToken"]`，实际第二形参语义是 `TaskScheduler`；改表会波及其他静态类的命名实参校验，未在批内处理。
