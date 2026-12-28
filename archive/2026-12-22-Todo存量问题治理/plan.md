# Old8Lang `changes/Todo.md` 存量问题系统治理方案 — 分阶段实施计划（Plan）

2026-12-22 · 基线 `5464df4b`

## 1. 阶段总览与依赖关系

按“先解门禁阻塞 → 再修运行时核心 Bug → 再治并发稳定性 → 最后分批清偿 84 处异常断言债 → 最终安全审查与全量验收”推进。每个阶段独立可验证、独立可回滚。

| 阶段 | 涵盖条目 | 前置依赖 | 核心交付 | 回滚点 |
|---|---|---|---|---|
| **P0：工作区与基线核对** | 前置检查 | 无 | 确认在干净基线/隔离分支作业，排除无关 IDE `AVLIC0001` 干扰，记录基线扫描数据 | 无需改代码 |
| **P1：门禁解阻塞与收口** | T-01、T-02、T-04 | P0 | 修复 3 处断链与 `check_layout.py` 行号偏移；补全 `SyntaxBackendBoundaryTests` 对 `Old8Lang.Syntax/AST` 扫描；清理 `SkipIlVerification` 死属性并补持久化 DLL `ILVerify` 断言 | 单阶段独立提交，可直接 revert |
| **P2：VM 嵌套闭包写回修复** | T-03 | P1 | 修复 `CompileFunctionBody` 预声明顺序与外层绑定过滤、`AnalyzeClosureCaptures` 形参遗漏；补齐四级与三模式+往返回归测试 | 独立提交，仅触及 VM 编译器与闭包测试 |
| **P3：并发稳定性与静态竞态治理** | T-06 | P1 | `CurrentSourceContextProvider` 改 `AsyncLocal`；修复 6 个并发/性能冒烟用例竞态与 `[Collection("Sequential")]` 隔离；20 轮压力复跑 | 独立提交，可分“生产静态修复”与“测试稳定性修复”拆提交 |
| **P4：84 处笼统异常断言清零** | T-05 | P1 | 批 1（A/C/D/E 42 处）→ 批 2（B1/B2 42 处升级 `ExpectError` + `scenario-catalog.json` 同步）→ 批 3（17 处 `Record.Exception` + `check_layout.py` 防回流规则） | 每批单独提交，确保任何一批不破坏门禁 |
| **P5：安全审查、全量自测与闭环** | 全部 | P1–P4 | 依赖漏洞扫描、全项安全审查、全量七项目默认档门禁、`conformance_report --strict`、填写 [test.md](test.md) 并勾销 [Todo.md](../Todo.md) | 仅文档与状态收口 |

---

## 2. 各阶段执行要点与停止条件

### P0：工作区与基线核对
- 执行 `git status --short` 确认工作区无无关脏改动；若当前主工作树仍有 IDE WIP，必须在独立干净分支/worktree 上推进，**不得修改 IDE 未提交代码**。
- 复现并留存当前 3 项基线数据：
  1. `python3 tests/Tools/check_layout.py` 当前 3 处 `[R-DOCS]` 报错；
  2. T-03 `make(0)` 探针在 `-f` / `-il` / `-vm` 的基线表现；
  3. `rg -c "Assert\.ThrowsAny<Exception>" tests/` 当前精确计数（84 处 / 34 文件）。

### P1：文档断链、架构边界与持久化 ILVerify 收口（T-01 + T-02 + T-04）
- 完成后立即可解锁 `python3 tools/dev_check.py` 全绿，使后续 P2–P4 每一步都能享受秒级门禁保护。
- **停止/检查条件**：`python3 tools/dev_check.py` 必须退出码 `0` 方可进入 P2。

### P2：VM 嵌套闭包写回修复（T-03）
- 严格遵循四级顺序：**语法 → 解释 → IL → VM（+ `VmRoundTrip`）**。
- 在动手改 `PredeclareLocalsCapturedByNestedClosures` 前，先用解释器与 IL 核对“内层带类型注解同名声明是否遮蔽外层捕获变量”的既有语义，避免引入新模式差异。
- **停止/检查条件**：所有新增闭包契约用例在三模式 + 往返全绿，且现有 `Old8Lang.Tests.Backends` VM 闭包测试无回归。

### P3：并发稳定性与静态竞态治理（T-06）
- 先修生产代码 `Old8Exception.CurrentSourceContextProvider`（与 `IlDebugMap._current` 核查），并写多线程并发编译回归测试验证无上下文串扰。
- 再逐一修复 6 个抖动用例（优先根治 `t.Join()` 缺失与 MPMC 消费者漏排空竞态，再补 `[Collection("Sequential")]` 与稳健采样）。
- 若调整 `ResourceManager.TryReceiveChannel` 退避策略，须对照实测 MPMC 耗时，确保不引入性能回退或死锁。
- **停止/检查条件**：6 个用例连续 20 轮重复运行零失败、无卡死。

### P4：84 处笼统异常断言清零（T-05）
- 严禁“一刀切全局替换”。必须按 [design.md §T-05](design.md#t-05遗留回归测试中的笼统异常断言审计实测-84-处--34-文件) 分批逐文件核对真实抛出异常类型与阶段：
  - **批 1（42 处）**：A + C + D + E 类，先修复 `VMTypeErrorTests.cs:L24` 吞异常漏洞与 `VMBytecodeSerializationTests.cs:L1546` 零断言，再补 `MigratedConformanceBridge.AssertThrowsUnwrapped<T>`。
  - **批 2（42 处）**：B1 + B2 类，优先补强 11 处零消息盲测；将跨模式负例升级为静态 `ConformanceCase` + `ExpectError`（含 `ModeOverrides[Il]` + `differenceDocAnchor`），并运行 `ScenarioInventoryTests` + `update_scenario_catalog.py` 同步 `scenario-catalog.json`。
  - **批 3（附带清理 + 防回流）**：清理 `DiscardAndDeleteTests.cs` 17 处 `Record.Exception` 弱校验，在 `check_layout.py` `R-LAYOUT-08` 中启用静态拦截并补工具自测。
- **停止/检查条件**：每批完成后均跑 `dev_check.py` 与对应测试项目，确认全绿后再进下一批。

### P5：安全审查、全量自测与闭环
- 逐条完成 [test.md §3](test.md#3-安全审查清单) 安全审查；
- 运行 [test.md §4](test.md#4-必跑自测命令与放行标准) 全部自测与全量门禁命令；
- 将实测命令、核心输出、通过数与安全审查结论回填至 [test.md](test.md)，更新 [task.md](task.md) 与 [Todo.md](../Todo.md)。

---

## 3. 风险与回滚策略

| 风险 | 影响 | 缓解与回滚措施 |
|---|---|---|
| T-03 预声明过滤误伤真正需要预声明的局部遮蔽变量 | VM 闭包出现新回归 | 先盘点 `Old8Lang.Tests.Conformance` 与 `Backends` 全部闭包测试，修改后先跑全量闭包用例再提交；若发现语义歧义，立即回滚本阶段提交并补充对照用例 |
| T-06 改动 `TryReceiveChannel` 退避导致 MPMC 吞吐下降或阻塞 | 性能冒烟超时 | 将 `TryReceiveChannel` 优化与测试修复拆开验证；若吞吐下降则仅保留测试排空修复与短暂自旋参数微调 |
| T-05 改造 `ThrowsAny<Exception>` 时暴露出被掩盖的真实产品 Bug | 某测试转为精确异常后失败 | 切勿回退为笼统异常！按 `AGENTS.md` 硬规则判断：若为本次直接相关缺陷则一并修复，若为无关历史语言缺陷则精确登记到 `changes/Todo.md` / `known-defects.json` |
| 工作区 IDE 未提交改动导致 `dotnet build Old8Lang.slnx` 报错 `AVLIC0001` | 阻塞全局自检 | 严禁修改 IDE 未提交代码；在独立干净分支/worktree 执行与验收 |
