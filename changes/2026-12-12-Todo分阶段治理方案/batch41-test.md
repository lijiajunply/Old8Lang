# 第四十一批测试可靠性修复组（递归深度 / 性能冒烟 / 严格档计数）

- 日期：2026-12-13
- 范围：`changes/Todo.md` 中三条测试可靠性问题的一次性修复组；不改 `Todo.md`/`test.md`/`MODE_SUPPORT.md`。
- 探针目录：`/tmp/b41-test/`（复现脚本与原始日志）。
- 环境：macOS arm64（Apple Silicon），.NET 10，`export PATH="/usr/local/share/dotnet:$PATH"`。

## 1. Debug 构建下解释器 `sumDown(100)` 触发 RECURSION_ERROR

### 复现

用例：`tests/Old8Lang.Tests.Backends/Interpreter/Expressions/CircularReferenceTests.cs` 的
`RecursionDepth_WithinLimit_ExecutesSuccessfully`（`sumDown(100)`）。

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Debug \
  --filter "FullyQualifiedName~CircularReferenceTests.RecursionDepth"
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release \
  --filter "FullyQualifiedName~RecursionDepth"
```

结果（修复前）：Debug `Failed: 1, Passed: 2`，失败信息为 `RecursionError: 递归深度超过限制: 最大递归深度为 200`，
栈顶落在 `VariateManager.set_RecursionDepth`；Release `Passed: 3`。原始日志：`/tmp/b41-test/recursion-debug-1.log`、
`/tmp/b41-test/recursion-release-1.log`。

### 根因

`Old8Lang.Runtime/Interpreter/VariateManager.cs` 的 `RecursionDepth` setter 有两条拒绝条件：

```csharp
if (value > MaxRecursionDepth /*200*/ ||
    (value > field && !RuntimeHelpers.TryEnsureSufficientExecutionStack()))
    throw new RecursionError(...);
```

第二条是「托管栈余量」保护：它探测 64 KB 级的安全余量，而不是精确剩余栈。解释器每层语言调用要经过
`Instance.Accept → VisitInstance → FuncLangValue.Run → RunCore → BlockStatement.Accept → VisitBlockStatement → …`
多组 Accept/Visit/函数体栈帧，单层托管栈占用在 Release 约 1 KB 量级，Debug 不内联、保留调试局部，单层占用放大数倍。
默认 1 MB 线程栈（xUnit 线程池线程）在 Debug 下只能容纳约 100 层，余量保护先于 200 的语言上限触发，于是
`sumDown(100)`（101 层）被判超限。Release 单层更省，200 层以内都能通过。

也就是说：**语言级上限 200 是可用的，但可达深度依赖宿主线程栈大小与构建配置**；Debug 下默认 1 MB 栈不够。

### 改动（最小、有依据）

1. 测试侧：在 `CircularReferenceTests` 增加 `RunWithLargeStack`，用显式 8 MB 栈的线程执行三个递归用例
   （`RecursionDepth_WithinLimit`、`RecursionDepth_DirectInfiniteRecursion`、`RecursionDepth_MutualRecursion`），
   线程内异常经 `ExceptionDispatchInfo` 回抛给 xUnit。8 MB 足以覆盖 Debug 单层 ~9 KB × 200 层（≈1.8 MB），
   同时 `value > 200` 的语言上限仍先触发，超限用例依旧必须抛 `RecursionError`。
2. 运行时代码只补注释（无行为变化）：在 `MaxRecursionDepth` 上说明「这是语言级上限，实际可达深度取决于宿主线程
   栈与构建配置；Debug 单层栈占用更高，默认 1 MB 栈会先被余量保护拦下，需要逼近上限的宿主应使用更大栈的线程」。

不选其它方向的理由：

- **放宽/去掉 `TryEnsureSufficientExecutionStack` 检查**：Debug 下 1 MB 栈确实撑不到 200 层，去掉检查只会把
  语言级 `RecursionError` 换成不可捕获的托管 `StackOverflowException`（进程直接终止），更差。
- **把 `MaxRecursionDepth` 调小到可以在 Debug 1 MB 栈内跑完**：会破坏「200 层以内可执行」的现有契约，
  且 Release 也被一并压低。
- **降低单次语言调用的托管栈占用**：需要重构解释器调用链（折叠 Accept/Visit 层），属大改，不属于测试可靠性修复组。

### 验证

| 命令 | 结果 |
|---|---|
| Debug：`--filter "FullyQualifiedName~CircularReferenceTests.RecursionDepth"` | 3/3 通过（`/tmp/b41-test/recursion-debug-after.log`） |
| Release：`--filter "FullyQualifiedName~CircularReferenceTests"` | 8/8 通过 |
| Debug：`--filter "~Round2PerformanceSmokeTests\|~CircularReferenceTests"`（两条修复同跑） | 14/14 通过（`/tmp/b41-test/debug-combined.log`） |

## 2. `Round2PerformanceSmokeTests` 的 250 ms 墙钟上限在高负载下误报

### 复现

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build \
  --filter "FullyQualifiedName~Round2PerformanceSmokeTests" --logger "console;verbosity=detailed"
```

修复前实测（含 10 次预热后单次执行；`/tmp/b41-test/smoke-release-1.log`）：

| 用例 | 分配量 / 预算 | 墙钟 |
|---|---|---|
| ListBuildAndIndex VM | 404,176 B / 2,050,000 B | 6.241 ms |
| ListBuildAndIndex IL | 984,056 B / 3,750,000 B | 0.780 ms |
| EscapingClosure VM | 1,600,000 B / 7,250,000 B | 18.441 ms |
| EscapingClosure IL | 1,361,600 B / 16,000,000 B | 0.268 ms |
| ObjectAggregate VM | 611,384 B / 4,350,000 B | 10.669 ms |
| ObjectAggregate IL | 4,252,960 B / 20,000,000 B | 5.656 ms |

分配量距预算仍有 3~12 倍余量，误报只可能来自 `ms < 250`：最慢一条 18 ms，只要机器被并行构建/CI 邻居拖慢 14 倍
就会越过 250 ms，而分配量断言毫发无损。

### 根因

墙钟阈值与环境负载强相关，而分配量阈值与负载基本无关。`250 ms` 只比正常值高一个数量级，落在“重负载抖动”区间内。

### 改动

`Round2PerformanceSmokeTests` 引入类常量 `TimeLimitMs = 2_000`（约最慢实测值的 100 倍、正常值的三个数量级余量），
时间断言改为 `ms < TimeLimitMs`，并在注释中写明定位：**时间断言只做停滞/算法级退化（O(n²)）的上限保护，
分配量断言才是硬约束**。仍在 `PerformanceSmoke` 档（随默认档跑），未改用例组合与分配预算。

说明与 `Docs/TESTING_GUIDE.md` §1「粗阈值放到实测值 5~10 倍」的偏差：本组用例的墙钟与负载强耦合（最慢一条实测
18 ms 已是旧 250 ms 阈值的 1/13，仍被并行构建拖过线），5~10 倍只有 92~184 ms，等于把同一误报留在原地；
而这批用例本来就用「分配量」作为硬约束（与负载无关、余量 3~12 倍），时间只承担“卡死 / 数量级退化”的兜底。
因此这里取约 100 倍实测的 2000 ms，并在注释里显式说明理由。

### 验证（三遍，含并发构建）

脚本 `/tmp/b41-test/run-smoke-3x.sh`，汇总 `/tmp/b41-test/smoke-3x.summary`：

| 轮次 | 条件 | 结果 |
|---|---|---|
| 1 | 静默 | 6/6 通过（4 s） |
| 2 | 同时跑 `dotnet build Old8Lang.sln -c Debug` | 6/6 通过（8 s，构建 exit=0） |
| 3 | 静默 | 6/6 通过（3 s） |

## 3. 严格档 Conformance 的已知缺陷用例计数抖动（3 ↔ 5）

### 调查过程与证据

1. 严格档的失败判定只有一处：`ConformanceAssert.Pass`（`tests/Old8Lang.Tests.Conformance/Infrastructure/ConformanceRunner.cs`）。
   它在 `O8_CONFORMANCE_STRICT=1` 时把 `KnownFailure` 与 `KnownDefectRecovered` 都判失败，普通 `Failed` 在两种
   档位都失败；`SkippedEnvironment`/`Blocked` 与后置检查失败也失败。**凡是挂了 `KnownDefectLink` 的用例，在严格档
   必然失败，与其实际执行结果无关**。
2. 代码里挂了 `KnownDefectLink` 的 Conformance 用例恰好 3 条：`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、
   `API-STC-THREAD001-N1`（`ApiTaskStaticClassConformanceTests.cs`）。这与严格档基线 3 条失败一一对应，
   因此 3 是**构造性下限**，不会因时序变少。
3. 多出的 2 条只能来自**没有 `KnownDefectLink`、却真实执行失败**的用例。Todo 记录指向
   `API-STC-TASK003-N1`、`API-INS-TV004-N1` 一带：这两条在 `tests/Catalog/known-defects.json` 的
   `conformanceEntries` 里留有指纹条目（`DEF-CONF-API-STC-TASK003-N1-VM`，`failureContains=["run=null"]`；
   `DEF-CONF-API-INS-TV004-N1-IL/VM`，`["IL001","COMPILER_ERROR"]` / `["预期语言错误，但实际执行成功"]`），
   但 C# 用例本身没有 `KnownDefectLink`（`git log -S "API-INS-TV004-N1"` 只在 d4d3b572 建用例时出现过一次）。
   也就是说：首次严格档那 2 条是**用例真实失败**（VM `Task.Run(...).Result` 取到 `null`、`TypeOf(42).IsAssignableFrom(42)`
   在 VM 未报错等），随后 `50d494c8`「任务续延 `.Result` 稳定取回调值」把这两类产品缺陷修掉，复跑就只剩 3 条。
4. 定向复跑（严格档，`ApiTaskStaticClassConformanceTests` + `ApiValueInstancesConformanceTests` 三轮）：
   每轮都是 `Failed: 3 / Passed: 40`，失败恒为 TASK002/TASK004/THREAD001；TASK003-N1、TV004-N1 三模式
   稳定通过（日志 `/tmp/b41-test/strict-classes-3x.log`）。当前代码下无法复现 5。
5. 全量严格档复跑（`O8_CONFORMANCE_STRICT=1`，`/tmp/b41-test/strict-full-3x.sh`、`strict-full-3x.log`）：
   首轮 996 例只有 3 条 `[FAIL]`，即 `API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1`，
   TASK003-N1 / TV004-N1 在全量并行负载下同样通过。注意复跑脚本的汇总行是本地化的「失败!/已通过!」，
   `grep Passed!` 抓不到，需按 `[FAIL]` 行计数。

### 根因结论

- 抖动本身不是“已知缺陷契约把 KnownFailure 与 KnownDefectRecovered 判失败”造成的：那 3 条是构造性失败。
- 3 → 5 的增量来自两条**未挂 `KnownDefectLink` 的普通用例在旧提交上真实失败**（台账指纹记录了当时的失败文本），
  属已被 `50d494c8` 修掉的历史产品缺陷，不是判定逻辑里的随机分支。当前树上不存在可随机翻转的判定。
- 台账侧仍留有一处确定性不一致：`known-defects.json` 的 `conformanceEntries` 还登记着
  `API-STC-TASK003-N1`(Vm) 与 `API-INS-TV004-N1`(Il/Vm) 三条旧指纹，而这三个 `(caseId, mode)` 现在都通过。
  `tests/Tools/conformance_report.py` 的 `reconcile_evidence` 对“基线指向的用例已通过”会固定报
  `RecoveredNeedsReview`，对“失败文本不再匹配 `failureContains`”会报 `ChangedFailure` —— 这是**确定性门禁错误**，
  不是 3 ↔ 5 抖动，但它才是台账里唯一还会随失败文本变化的地方。

### 处置

按任务约束（不改已知缺陷契约、不伪造计数），本批**不动** `known-defects.json`，只给出根因与建议：

1. 确认 `API-STC-TASK003-N1`(Vm) 与 `API-INS-TV004-N1`(Il/Vm) 后，删除这 3 条 `conformanceEntries`
   旧指纹（它们指向的产品缺陷已由 `50d494c8` 修复，用例当前三模式稳定通过）；这是台账清理，不改变
   KnownFailure / KnownDefectRecovered 的判定规则。
2. 若后续再出现严格档计数变化，先看失败用例名：带 `KnownDefectLink` 的用例计数是常数（3），变化只可能来自
   未挂链接的用例真实失败——按“新失败”处理，而不是当作已知缺陷抖动。
3. `conformanceEntries` 的 `failureContains` 是多片段“全部命中”匹配，失败文本漂移会产生 `ChangedFailure`；
   新增台账条目时应优先取不随消息前缀变化的稳定片段。

## 4. 遗留

- `known-defects.json` 的 3 条旧 conformance 指纹（见上）未清理，按本批约束只记录建议。
- 未跑全量 PR 门禁（任务要求只跑定向用例）；`Docs/CHANGELOG.md` 未改（本批无语法/API 变化）。
