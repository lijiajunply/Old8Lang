# Old8Lang `changes/Todo.md` 存量问题系统治理方案 — 需求与验收规约（Spec）

2026-12-22 · 状态：方案定稿待执行 · 调研基线 `5464df4b`

| 文档 | 内容 |
|---|---|
| [架构与修复设计](design.md) | 6 项问题的精确代码定位、根因分析、修复建议、84 处笼统异常断言清单与防回流设计 |
| [分阶段实施计划](plan.md) | 阶段划分、依赖关系、风险控制、工作区隔离与回滚点 |
| [执行任务清单](task.md) | 面向执行 Agent 的可勾选任务、回归测试项与安全审查核对项 |
| [测试与自测验收方案](test.md) | 回归测试矩阵、安全审查清单、必跑自测命令与实测记录模板 |

---

## 1. 背景与待解决的问题

截至 2026-12-22（基线提交 `5464df4b`），[Todo.md](../Todo.md) 共包含 **6 项未勾选（`- [ ]`）存量待办**。经逐项对照源码与门禁工具实测，现状分为两类：

- **4 项真实缺陷/技术债**：R-DOCS 门禁失效链接（当前直接阻塞 `dev_check.py`）、VM 嵌套闭包写回外层共享变量崩溃、遗留测试中 84 处笼统 `Assert.ThrowsAny<Exception>` 断言、并行全量门禁下 Backends 6 个并发/异步/性能冒烟用例瞬态失败（并暴露出进程级静态属性 `CurrentSourceContextProvider` 并发写竞态）。
- **2 项源码已实质修完但未勾销，且存在残余治理/门禁盲区**：`SyntaxNodeSources_DoNotReferenceExecutionBackends` 原 3 处违规已清零但测试漏扫 `Old8Lang.Syntax/AST`；`PersistedIlCompiler` 131 条 ILVerify 缺口已在 Roslyn R5-02 清零但残留死属性、过时注释与持久化包装层校验空白。

### 存量问题核验总览

| 编号 | Todo 条目 | 实际状态 | 优先级 | 关键实测结论 |
|---|---|---|---|---|
| T-01 | 文档链接检查（R-DOCS 3 处断链） | **真实失败** | P0 | 1 处应改指 `archive/`；2 处目标目录已于 `cbfe5258` 删除；另发现 `check_layout.py` 断链行号偏移 Bug |
| T-02 | `SyntaxNodeSources_DoNotReferenceExecutionBackends` 3 处引用 | **原违规已清零，测试存在盲区** | P1 | 原违规已随 `b59d352f` 清零；测试仍扫描已迁空的 `Old8Lang.Runtime/AST`，未覆盖 `Old8Lang.Syntax/AST` |
| T-03 | VM 嵌套闭包写回外层共享变量按 `null` 处理 | **真实 Bug（含同类作用域隐患）** | P0 | `CompileFunctionBody` 局部槽位预声明顺序与外层绑定过滤缺失，引发捕获/全局/字段被未初始化局部槽遮蔽 |
| T-04 | `PersistedIlCompiler` 131 条持久化 ILVerify 缺口 | **已清零（漏勾销 + 残余收口）** | P2 | `e9c77324` 已清零并由 `CatalogParityTests` 锁死；仅剩清理死属性/注释、补持久化 DLL 包装层 `ILVerify` 校验 |
| T-05 | 遗留回归测试笼统异常断言审计 | **真实债务（实测 84 处 / 34 文件）** | P1 | 含 11 处零类型零消息盲测、1 处 `catch (Exception)` 吞异常漏洞、17 处 `Record.Exception` 弱校验 |
| T-06 | 并行门禁下 Backends 6 个并发/异步/性能冒烟用例抖动 | **真实缺陷（测试 + 共享状态并存）** | P0 | 实锤 4 类根因：缺 `t.Join()`、MPMC 消费者漏排空竞态、缺 `[Collection("Sequential")]`、静态属性并发竞态 |

---

## 2. 范围界定

### 2.1 本次范围内
1. 修复 T-01 ～ T-06 全部代码、测试、文档与门禁脚本问题，使 [Todo.md](../Todo.md) 上述 6 项全部可勾选闭环。
2. 为每项修复补充符合 [TESTING_GUIDE.md](../../Docs/TESTING_GUIDE.md) 规范的回归测试与防回流静态门禁。
3. 执行完整的安全审查清单与全量门禁自测，并在 [test.md](test.md) 中留下可复核的命令、输出摘要与结论。

### 2.2 明确不做的部分
1. **禁止触碰工作区中无关的 IDE 未提交改动**：当前工作树存在 IDE 改版 WIP（`apps/Old8Lang.Ide/` 与 `Old8Lang.Ide.Core/`，其中 `Old8Lang.Ide.csproj` 触发 `AVLIC0001: Avalonia.Controls.TreeDataGrid` 许可报错）。执行 Agent 必须在干净基线或隔离分支/worktree 中作业，不得顺手修改或回滚无关业务改动（遵循 `AGENTS.md` 硬规则 6）。
2. 不大规模重构 `AsyncGeneratorStateMachine` 公开命名空间（若迁出 `Old8Lang.Interpreter` 会牵连过多公共 API，仅做评估与记录，不借本次治理扩大破坏面）。
3. 不改动语法规范或对外语言 API 签名；因此不涉及 `Docs/CHANGELOG.md` 的语法/API 变更条目（除非实测发现需补充 `Docs/MODE_SUPPORT.md` 的阶段差异锚点）。

---

## 3. 执行 Agent 强制约束

1. **四级测试顺序**（针对 T-03 VM 嵌套闭包修复）：严格按 **语法测试 → 解释模式 → IL 模式 → 虚拟机模式（含 `VmRoundTrip`）** 逐级验证。
2. **代码与测试红线**：
   - 全仓遵循 `.NET 10 / C# 14` 与根 `.editorconfig`，零新增编译警告（`-warnaserror` + Nullable 零告警）。
   - 新增 `.cs` 文件不得超过 **600 行**；存量 ≥ 800 行大文件只减不增。
   - 测试禁止 `Skip`（`xUnit1004 = error`）、禁止 `Console.SetOut`/`Console.SetError`、禁止弱断言与无断言。
   - 保持程序集边界：Runtime 不引用后端，三后端互不引用，修改后必跑 `Architecture` 测试。
3. **测试报告归档**：实测记录统一写入本目录 [test.md](test.md)，禁止向仓库根 `Reports/` 写入新报告。
4. **安全审查必过**：必须逐条完成 [test.md §3](test.md#3-安全审查清单) 与 [task.md](task.md) 中的安全审查项，无未解决的高/中危风险方可收口。

---

## 4. 验收标准（Definition of Done）

以下全部条件同时满足方可视为完成：

1. `python3 tools/dev_check.py` 退出码 `0`：
   - `[R-DOCS]` 零断链，且 `check_layout.py` 断链行号与真实文件行号一致；
   - `R-LAYOUT-01 ~ 09` 零违规（含新增的 `ThrowsAny<Exception>` 防回流规则）；
   - `dotnet build Old8Lang.slnx -warnaserror` 零错误、零警告；
   - `Architecture` 边界测试全绿（含覆盖 `Old8Lang.Syntax/AST` 的 `SyntaxNodeSources_DoNotReferenceExecutionBackends`）。
2. T-03 双返回/三层嵌套闭包、全局/字段嵌套写回、参数遮蔽与 `const` 只读保护负例在解释、IL、VM、VM 字节码往返四种模式下结果完全一致（`make(0)` 输出 `122232`）。
3. T-04 持久化 DLL 编译产物通过 `EcmaIlVerificationService.VerifyAssemblyBytes` 校验，`known-defects.json` 持续零豁免。
4. T-05 全仓测试代码 `Assert.ThrowsAny<Exception>` 与 `Assert.Throws<Exception>` 均为 **0**；涉及的 `ConformanceCase` 已正确接入 `ExpectError` 并在 [scenario-catalog.json](../../tests/Catalog/scenario-catalog.json) 中完成同步。
5. T-06 全部 6 个原抖动用例及 `CurrentSourceContextProvider` 并发隔离回归测试连续多轮压力复跑 **100% 通过**。
6. 全量七项目默认档门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 与 `python3 tests/Tools/conformance_report.py --strict` 全部通过（0 失败、0 Skipped、0 持久化 ILVerify 豁免）。
7. 依赖漏洞审计 `dotnet list Old8Lang.slnx package --vulnerable --include-transitive` 零高/中危告警，安全审查清单全部闭环。
8. [Todo.md](../Todo.md) 对应 6 项已更新勾选并简明注明解决依据，本目录 [task.md](task.md) 与 [test.md](test.md) 已如实更新。
