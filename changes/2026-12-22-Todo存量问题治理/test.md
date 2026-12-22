# Old8Lang `changes/Todo.md` 存量问题系统治理 — 测试计划、安全审查与自测记录（Test）

2026-12-22 · 基线 `5464df4b`

> **当前状态**：第 1 节为 2026-12-22 方案编制阶段的基线实测记录；第 2–4 节为回归测试矩阵、安全审查核对表与全量自测放行标准；第 5 节为 2026-12-23 实施完成后并按代码/安全审核复审修复的实测记录。

---

## 1. 基线调研实测记录（2026-12-22）

| 检查项 | 执行命令 | 基线结果 |
|---|---|---|
| 文档与布局门禁 | `python3 tests/Tools/check_layout.py` | 退出码 `2`，报 3 处 `[R-DOCS]` 失效链接：`Docs/DEVELOPER_TOOLS.md:342`（真实 L438）、`Docs/README.md:60`、`Docs/README.md:61` |
| 架构源码扫描复核 | 镜像 `SyntaxNodeSources_DoNotReferenceExecutionBackends` 扫描 | `Old8Lang.Runtime/AST` 目标目录 0 处 `VariateManager`/`ILGenerator` 违规；但 `Core`/`Generics`/`Async` 缺失且未扫描 `Old8Lang.Syntax/AST` |
| 持久化 ILVerify 缺口核验 | 核查 `tests/Catalog/known-defects.json` & `CatalogParityTests.cs` | 历史 131 条缺口已在 `e9c77324` 清零并由 `KnownDefects_HasNoPersistedIlVerificationGapsExemptions` 锁死；发现 1 处死属性 `SkipIlVerification` |
| 笼统异常断言普查 | `rg` 扫描 `tests/**/*.cs` | `Assert.Throws<Exception>` = `0`；`Assert.ThrowsAny<Exception>` = **`84` 处 / `34` 文件**；`Assert.NotNull(Record.Exception(...))` = `19` 处 |
| 工作区环境状态 | `git status --short` + `dotnet test Old8Lang.Tests.Integration` | 主工作树含 IDE 改版 WIP，触发 `AVLIC0001: Avalonia.Controls.TreeDataGrid` 阻断全方案构建（执行 Agent 需在干净基线/隔离分支作业） |

---

## 2. 执行 Agent 回归测试矩阵（必写项）

执行 Agent 必须遵守 [Docs/TESTING_GUIDE.md](../../Docs/TESTING_GUIDE.md) 规则（严禁 `Skip`、严禁 `Console.SetOut`/`Console.SetError`、严禁弱断言、新增 `.cs` ≤ 600 行）：

| 编号 | 关联问题 | 必须新增/更新的回归测试用例 | 落点 | 通过标准 |
|---|---|---|---|---|
| RT-01 | T-01 | 包含多行 fenced code block 之后的断链行号定位单测（验证代码块后断链行号不偏移） | `tests/Tools/check_layout.py` 自测 / `Old8Lang.Tests.Integration` 工具测试 | 报告行号与文件实际行号完全一致 |
| RT-02 | T-02 | 强化 `SyntaxNodeSources_DoNotReferenceExecutionBackends`：显式覆盖 `Old8Lang.Syntax/AST/{Statements,Expressions}` 并断言文件列表非空 + 扩展后端禁用词表 | [SyntaxBackendBoundaryTests.cs](../../tests/Old8Lang.Tests.Integration/Architecture/SyntaxBackendBoundaryTests.cs) | `Architecture` 全绿，且构造负例验证可拦截 `Old8Lang.Syntax` 引入后端类型 |
| RT-03 | T-03 | 三模式 + `VmRoundTrip` 嵌套闭包契约测试：<br>1) T23 双返回闭包 `make(0)` → `122232`；<br>2) 三层嵌套共享写回；<br>3) 全局变量与类字段在函数+嵌套闭包中写回；<br>4) 中间层形参遮蔽外层同名变量；<br>5) 负例（`ExpectError`）：嵌套闭包写回外层 `const` 变量被拒绝 | `tests/Old8Lang.Tests.Conformance/Language/`（同步 `scenario-catalog.json`） | 语法→解释→IL→VM→`VmRoundTrip` 全一致，零偏差 |
| RT-04 | T-04 | 对 `PersistedIlCompiler.CompileToDll` 输出的磁盘 DLL（普通脚本、类方法、含闭包/泛型）执行 `EcmaIlVerificationService.VerifyAssemblyBytes(File.ReadAllBytes(dllPath))` | [CliDllCompilationTests.cs](../../tests/Old8Lang.Tests.Backends/Compiler/Persistence/CliDllCompilationTests.cs) 或 [PersistedIlTests.cs](../../tests/Old8Lang.Tests.Backends/Compiler/AdvancedSemantics/PersistedIlTests.cs) | `ILVerify`（`SanityChecks = true`）零错误通过 |
| RT-05 | T-05 | 1) 84 处改造后的精准异常类型/阶段/错误码/行号回归验证；<br>2) `check_layout.py` 新增 `ThrowsAny<Exception>` / `Throws<Exception>` / 无类型 `Record.Exception` 拦截规则的正/反例自测 | 对应 34 个测试文件 + `tests/Tools/check_layout.py` 自测 | 全仓 `ThrowsAny<Exception>` = `0`；门禁可拦截新引入的笼统异常断言 |
| RT-06 | T-06 | 1) `Old8Exception.CurrentSourceContextProvider` 多线程并行编译隔离回归测试（多线程并发编译不同源码并触发异常，验证源码上下文窗口不串扰）；<br>2) 6 个原抖动用例连续 20 轮重复运行稳定性测试 | `Old8Lang.Tests.Backends` / `Old8Lang.Tests.Runtime` | 并发隔离 100% 无串扰；6 用例 20 轮连续运行 0 失败、0 丢消息、0 超时 |

---

## 3. 安全审查清单（执行 Agent 必查项）

执行 Agent 在提交前须逐条核查并在第 5 节给出审查结论：

| 类别 | 审查项 | 核查方式 / 关注点 |
|---|---|---|
| **依赖与供应链安全** | 传递依赖零已知漏洞 | 运行 `dotnet list Old8Lang.slnx package --vulnerable --include-transitive`，确认无 `NU1901`–`NU1904` 漏洞包（含确认 `YamlDotNet 18.1.2`） |
| **作用域与内存/值安全（T-03）** | 闭包捕获链无越界、无未初始化槽位泄漏、无只读绕过 | 核查 `PredeclareLocalsCapturedByNestedClosures` 与 `UpValueCell` 链不会越界访问 `Locals[]`；验证跨层嵌套闭包写回 `const` 捕获变量仍被拒绝；验证带类型注解捕获槽写回错误类型仍触发 `TypeError` |
| **并发与资源生命周期安全（T-06）** | 无 Use-After-Dispose、无跨线程上下文泄漏、无死锁/CPU 饿死 | 确认 `SemaphoreDispose`/`MutexDispose`/`ChannelDispose` 全部在工作线程 `Join()` 之后执行；确认 `CurrentSourceContextProvider` 改为 `AsyncLocal` 后跨并发任务不泄漏他人源码片段；确认 MPMC 排空与 `TryReceiveChannel` 退避在通道关闭或异常时可终止、不死锁、不长时间 100% 空旋 |
| **错误边界与防掩盖安全（T-05）** | 不吞异常、不放过宿主级崩溃 | 确认 `VMTypeErrorTests.cs` 等文件已清除 `catch (Exception)` 兜底；确认 `AssertThrowsUnwrapped<T>` 仅拆包 `TargetInvocationException`/`VmException`，绝不放过 `NullReferenceException`/`InvalidProgramException`/`AccessViolationException`；确认 `ExpectError` 不会将 `Timeout`/`Crashed`/`HostException` 视作预期错误 |
| **IL 可验证性与静态安全（T-04 / 全局）** | 产物符合 ECMA-335 且满足 CodeQL 基线 | 确认内存与磁盘 DLL 产物均通过 `ILVerify`（`SanityChecks = true`），无可见性/栈类型安全违规；全方案 `-warnaserror` + Nullable 零告警；变更代码无命令注入、路径遍历或未校验反序列化风险，符合 `.github/workflows/codeql.yml` 规则 |

---

## 4. 必跑自测命令与放行标准

执行 Agent 完成全部开发后，须依次运行以下全部命令并留存结果：

```bash
# 1. 秒级开发自检（布局/R-DOCS/R-LAYOUT-08 弱断言 + 全方案 warnaserror 编译 + Architecture 边界测试）
python3 tools/dev_check.py

# 2. 依赖漏洞安全审计
dotnet list Old8Lang.slnx package --vulnerable --include-transitive

# 3. 确认全仓笼统异常断言清零
rg -n "Assert\.Throws(Any)?(Async)?<Exception>" tests/

# 4. 场景清单同步与 Conformance 契约校验
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release --filter "FullyQualifiedName~ScenarioInventoryTests"
python3 tests/Tools/update_scenario_catalog.py
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --configuration Release

# 5. 并发与性能冒烟用例稳定性复跑（示例：循环 20 轮）
for i in $(seq 1 20); do
  dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --configuration Release --no-build \
    --filter "FullyQualifiedName~VMConcurrencySemaphoreTests|FullyQualifiedName~VMConcurrencyMutexTests|FullyQualifiedName~VMPerformanceSmokeTests|FullyQualifiedName~AsyncGeneratorSameProcessProbeTests" \
    --nologo -v q || exit 1
done

# 6. 全量七项目默认档门禁 + 严格契约报告
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
python3 tests/Tools/conformance_report.py --strict
```

### 放行红线
- 上述命令 1、2、4、5、6 全部退出码 `0`；命令 3 命中数为 `0`；
- 全量默认档门禁 **0 失败、0 Skipped、0 持久化 ILVerify 豁免**；
- 安全审查清单全部通过且无未闭环风险项。

---

## 5. 执行 Agent 实测记录回填（2026-12-23，含审核复审修复）

> 执行基线 `c7fbc46a`；本轮改动围绕 `changes/2026-12-22-Todo存量问题治理` 目标实施，并按代码/安全审核意见完成确认项修复。

### 5.1 实施摘要

- **P0 基线核对与审核回滚**：初始 `git status --short` 为空；当前 HEAD 含前置 IDE 提交。审核确认不得通过放宽门禁基线洗白既有问题，已回滚 `tests/Catalog/file-layout.json` 与 `tests/Catalog/legacy-large-files.json` 扩容，并将前置 IDE 提交遗漏的 3 处布局违规（`CrossFileRefactorEngineTests.cs` 根目录放置、`DebugSessionLifecycleService.cs` 625 行、`MainWindow.axaml.cs` 719 行）登记至 `changes/Todo.md` 交由 IDE 专项整改；未修改 IDE 业务源码。
- **T-01**：修正 `Docs/DEVELOPER_TOOLS.md` 归档链接、清理 `Docs/README.md` 已删除归档条目；`check_layout.py` 剥离围栏代码块时保留等量换行，行号 1:1 对齐，并新增自测用例。
- **T-02**：`SyntaxBackendBoundaryTests` 改为扫描 `Old8Lang.Syntax/AST` 全量源码（断言文件集非空）并扩展后端禁用标识；Runtime 仅扫描现存目录并断言目录存在；清理 `LinqExpressionStreamingAnalysis.cs` 过时注释与 `AsyncGeneratorLangValue.cs` 命名空间说明。
- **T-03**：`BytecodeCompiler` 在 `CompileFunctionBody` 先登记 `CapturedVariables` 再预声明，`PredeclareLocalsCapturedByNestedClosures` 过滤已存在局部/捕获/全局/字段/导入符号；`AnalyzeClosureCaptures` 将形参并入 ownLocals。复核 `x <- 7` 同名全局赋值语义后，将原 `VMGlobalSlotTests.ClosureCapture_ShadowsGlobalWithSameName` 更新为与解释器/IL 一致的写穿全局契约（`7,7`）。新增 `ClosureWriteBackConformanceTests` **6 条**静态契约（含单层与双层嵌套闭包写回 `const` 拒绝），双返回/三层嵌套/全局+类字段/形参遮蔽/const 拒绝在解释器、IL、VM、VM 字节码往返全一致；带类型注解同名赋值的既有跨模式差异已登记 `changes/Todo.md`。
- **T-04**：删除 `ConformanceModels.SkipIlVerification` 死属性，清理 `BackendAdapters` / `MigratedConformanceBridge` 过时注释；`CliDllCompilationTests` 与 `PersistedIlTests` 为磁盘持久化 DLL 增加 `EcmaIlVerificationService.VerifyAssemblyBytes` 断言（普通脚本、类/方法包装、闭包/泛型）。
- **T-05**：移除 `VMTypeErrorTests` 外层吞异常 `catch` 并逐案精确断言；对泛型约束与 `GetClassInfo` 暴露出的 VM 原生 CLR 异常补消息关键词断言并将其统一包装需求登记 `changes/Todo.md`。全仓 84 处 `ThrowsAny<Exception>` 清零（改为精确异常类型或 `MigratedConformanceBridge.AssertThrowsUnwrapped<T>`）；修复被吞异常掩盖的无效断言（可空 `null.ToStr()` 成功输出 `null`、字符串重复乘法合法、受控随机越界负例补全 `PrintLine` 语句）；17 处 `DiscardAndDeleteTests` 弱断言与 1 处自测弱断言收敛为精确断言；`CrossModeDefectsRetainedTests` 移除恒真的 `NullReferenceException` 名称检查，改为校验非空错误码与消息。`check_layout.py` R-LAYOUT-08 新增笼统异常断言静态拦截，并覆盖 `System.Exception` / `global::System.Exception` 与 `Record.ExceptionAsync`（含 `await`）绕过形态，自测注入用例增至 28 个。B1/B2 跨模式负例共 25 条升级为静态 `ConformanceCase` + `ExpectError`（`MigratedNegativeExpectationConformanceTests` 5 条 + `MigratedCrossModeNegativeConformanceTests` 10 条 + `MigratedPhaseDifferenceConformanceTests` 10 条，含 `ModeOverrides` + `differenceDocAnchor`），连同 T-03 的 6 条闭包契约共 31 条新增静态契约用例统一经 `ConformanceHarness` 执行并刷新 `TestResults/conformance-inventory.json` 与 `tests/Catalog/scenario-catalog.json`。
- **T-06**：`Old8Exception.CurrentSourceContextProvider` 改为 `AsyncLocal<ISourceContextProvider?>` 后备；核查 `IlDebugMap._current` 已为 `[ThreadStatic]`，无需改动。修复 Semaphore 测试 `Join` 后销毁、Mutex 闩锁阻塞并精确断言输出；`VMPerformanceSmokeTests` 修复 MPMC 消费者最终排空、`ExecuteMeasured` 改为预热后 3 次采样取最佳并补 `[Collection("Sequential")]`，`AsyncGeneratorSameProcessProbeTests` 补 `[Collection("Sequential")]`；`ResourceManager.TryReceiveChannel` 正超时路径先做 6 步无分配自旋再创建可取消等待，`ReceiveChannel`、无限等待与正超时 `WaitToReadAsync` 均包裹 `VMThreadPoolCompatibility.EnterBlockingRegion()` 避免线程池饥饿；新增 `CompilerSourceContextIsolationTests` 覆盖并行编译源码上下文隔离与异步流隔离。`AsyncUnsupportedAwaitTests`、`TaskStaticMethodIlTests`、`GenericNullableIlRetainedTests` 改为实例级 `CompilationOptions(VerifyIl: false)`，不再修改进程级静态开关。
- **审核回滚与透明记录**：回滚 `tests/Catalog/api-catalog.json` 的 121 条目 / 339 维度批量排除改动；重新执行 `ScenarioInventoryTests` + `update_scenario_catalog.py` 后 `scenario-catalog.json` 仅反映本轮 31 条真实新增契约用例（`executableCases=690`），基线 `declaredScenarios=339`、`excludedDimensions=814`、`mappingRate=0.8903` 保持透明。默认档契约报告通过；`conformance_report.py --strict` 按既定策略因 339 条既有声明场景失败，未再篡改目录凑绿；`run_tests.py` 因前置 IDE 3 处布局违规在第 0 步阻断，已在 `changes/Todo.md` 登记并如实记录。

### 5.2 必跑命令实测

| 命令 | 结果 |
|---|---|
| `python3 tests/Tools/check_layout.py --self-test` | 退出码 `0`：28 个注入用例 + 债务只减不增 + 文档断链自测通过 |
| `python3 tests/Tools/check_layout.py` | 退出码 `2`：仅剩前置 IDE 提交 3 处既有违规（`R-LAYOUT-01` `CrossFileRefactorEngineTests.cs` 根目录、`R-LAYOUT-09` `DebugSessionLifecycleService.cs` 625 行 / `MainWindow.axaml.cs` 719 行）；本轮改动无新增违规 |
| `dotnet build Old8Lang.slnx --configuration Release -warnaserror` | 退出码 `0`：0 警告 0 错误（Debug/Release 均通过） |
| `python3 tools/dev_check.py` | 退出码 `2`：仅被上述 3 处前置 IDE 布局违规阻断；编译、`Architecture` 边界测试结论见下 |
| `dotnet test tests/Old8Lang.Tests.Integration/... --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` | 77/77 通过（Debug/Release） |
| `dotnet list Old8Lang.slnx package --vulnerable --include-transitive` | 退出码 `0`；36 个项目均无易受攻击包 |
| `rg -n "Assert\.Throws(Any)?(Async)?<Exception>" tests/` | 命中数 `0`；`Assert.NotNull(Record.Exception` / `Record.ExceptionAsync` 弱断言命中数 `0` |
| `dotnet test ... --filter "FullyQualifiedName~ScenarioInventoryTests"` | 1/1 通过 |
| `python3 tests/Tools/update_scenario_catalog.py` | `entries 978 / executableCases 690 / applicableScenarios 3091 / coveredScenarios 2752 / declaredScenarios 339 / excludedDimensions 814 / uncoveredScenarios 0 / extraScenarios 275` |
| 七项目按 `default.runsettings` 直接实跑（Release） | Parser 1417/1417、Conformance 2790/2790、Runtime 405/405、Backends 1749/1749、Libraries 170/170、LanguageServer 929/929、Integration 572/572，合计 **8032/8032 通过，0 Skipped**（Backends 首轮有一次既有分配冒烟阈值抖动 66824 B > 64 KB，单测与整项目复跑均全绿，已登记 Todo） |
| 6 个并发/异步/性能用例连续 20 轮 | 20/20 轮通过（每轮 29 用例，共 580 用例执行，0 失败、0 卡死） |
| 默认档 `conformance_report.py`（最新 `manual-final-20261223` 产物） | 退出码 `0`：`conformance gate passed: 2790 tests, 206 declared unrun entries, scenarios mapped 2752/3091, executed 3028` |
| `conformance_report.py --strict`（同最新产物） | 退出码 `1`：如实报告基线既有 `严格档存在仅有声明的场景: 339（声明不计行为覆盖）`，无持久化 ILVerify 缺口告警；按审核要求不篡改 catalog 基线 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 前置 `check_layout.py` 被前置 IDE 3 处既有违规阻断，未进入测试阶段；七项目已按同一 `default.runsettings` 直接实跑全绿，待 IDE 专项整改后即可全链路放行 |

### 5.3 安全审查清单结论

| 类别 | 审查结论 |
|---|---|
| 依赖与供应链安全 | 通过：`dotnet list ... --vulnerable --include-transitive` 全部项目无漏洞包，`YamlDotNet 18.1.2` 已保持升级状态 |
| 作用域与内存/值安全（T-03） | 通过：`PredeclareLocalsCapturedByNestedClosures` 仅对本层新局部名分配槽位，捕获/全局/字段/导入不再被未初始化局部槽遮蔽；三模式 + `VmRoundTrip` 契约覆盖单层/双层嵌套 `const` 写回拒绝、参数遮蔽与全局/字段写回；`UpValueCell` 链由新增契约测试锁定无越界 |
| 并发与资源生命周期安全（T-06） | 通过：Semaphore/Mutex/Channel 测试均在工作线程 `Join()` 后销毁；`CurrentSourceContextProvider` 改 `AsyncLocal` 后通过并行编译与异步流转隔离测试；MPMC 消费者排空并 `Join` 后销毁；`TryReceiveChannel` 正超时以 6 步短自旋吸收微秒级竞争后再进入带 `EnterBlockingRegion()` 的可取消等待，`ReceiveChannel` 与无限等待同步路径同样登记阻塞区，无忙等/线程池饥饿/死锁，20 轮压测 0 失败 |
| 错误边界与防掩盖安全（T-05） | 通过：移除 `VMTypeErrorTests` 吞异常兜底并补消息断言；`AssertThrowsUnwrapped<T>` 仅拆包 `TargetInvocationException`/`VmException` 后精确校验目标异常类型；`ExpectError` 严格按阶段/错误码/类型/消息校验，不把 Timeout/Crashed/HostException 视为预期错误；测试不再切换进程级 `IlVerificationEnabled` |
| IL 可验证性与静态安全（T-04/全局） | 通过：内存与磁盘持久化 DLL 均经 `VerifyAssemblyBytes(SanityChecks = true)` 零错误校验；`known-defects.json` 持久化缺口豁免为 0；全方案 `-warnaserror` 0 警告；`check_layout.py` 防回流覆盖 `System.Exception` / `global::System.Exception` / `Record.ExceptionAsync`；未新增命令注入/路径遍历/不安全反序列化路径 |
