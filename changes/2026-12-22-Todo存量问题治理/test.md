# Old8Lang `changes/Todo.md` 存量问题系统治理 — 测试计划、安全审查与自测记录（Test）

2026-12-22 · 基线 `5464df4b`

> **当前状态**：第 1 节为 2026-12-22 方案编制阶段的基线实测记录；第 2–4 节为执行 Agent **必须完成**的回归测试矩阵、安全审查核对表与全量自测放行标准；第 5 节由执行 Agent 在实施完成后如实回填。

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

## 5. 执行 Agent 实测记录回填区（待执行）

> 执行 Agent 完成后在此回填：执行日期、提交 SHA、各命令实测通过数与耗时、20 轮并发压测结果、安全审查逐项结论，以及最终勾销 [Todo.md](../Todo.md) 的确认记录。
