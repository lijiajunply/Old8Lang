# 需求：清理 Todo 遗留问题

[方案](design.md) · [计划](plan.md) · [清单](task.md) · [验证](test.md)

## 1. 背景

[Todo](../../changes/Todo.md) 的「遗留问题」部分在 2026-12-29 共有 90 条未完成项：多模式 31、解释器 9、IL 18、VM 13、测试与门禁 7、语法与文档 7、扩展库 3、CLI 与预处理 2。

这些问题同时阻断两个专项：

- [语言契约测试体系](../../archive/2026-12-23-语言契约测试体系/task.md)（已归档）：严格档 `--gate strict` 受 [known-defects.json](../../tests/Catalog/known-defects.json) 中 869 条 KnownFailure 与 6 个 `Contract.Undecided` 用例（×4 种执行方式 = 24 条）阻断。
- [GitHub 云端专项验收](../../changes/2026-12-24-GitHub云端专项验收/task.md)：full 档因同一原因不能通过。

known-defects 中还有一部分 CMD 编号没有在 Todo 单列（如 CMD-037、038、058、068、087），它们与 Todo 条目共用修复路径，见 [design §5](design.md#5-附录todo-未单列的已登记缺陷)。

## 2. 范围

**做**

1. Todo「遗留问题索引」下 8 节的全部 90 条。
2. known-defects.json 中 Todo 未单列、但属于同一修复路径的 CMD 缺陷（design §5），目标已确认：实现严格档完全归零。
3. 6 个待裁定用例（CMD-056、057、085、106×2、107）和 Todo 中标明「须先确定/待裁定」的条目，均已于 2026-12-30 完成裁定（R1–R16，见 [design §2](design.md#2-裁定清单已确认)）。
4. 同步 [MODE_SUPPORT 缺陷表](../../Docs/MODE_SUPPORT.md#已登记缺陷)、语法文档、EBNF 和 [CHANGELOG](../../Docs/CHANGELOG.md)。

**不做**

- 「开发方案索引」表中其他 4 个专项各自清单里的工作（DSL 编辑器集成、性能诊断、云端验收本身、契约测试体系的基础设施）。本任务完成后只把「严格档已归零」交给它们复验。
- 新语法、新 API。裁定只确定现有语法和 API 的行为。
- 性能优化。只要求不回退：类型校验加在 IL 快路径上时，须证明特化字段与局部变量的性能不变。

## 3. 约束

- 每条修复先有断言正确行为的契约用例，按 语法 → 解释 → IL → VM 逐级推进（[DEVELOPMENT_WORKFLOW §1](../../Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)）。
- 三端不一致时按 [TESTING_GUIDE §4.3](../../Docs/TESTING_GUIDE.md#43-三种模式结果不一致时的裁定规则) 裁定；规则得不出结论的交维护者，不照抄某一端的输出。
- 三个后端互不引用，共享逻辑只放 Runtime；改模块装配或作用域派生后跑 Architecture 测试。
- 零新增警告；新增 `.cs` 不超过 600 行，存量大文件只减不增；测试不得 `Skip`。
- 新语法词须走统一关键字登记（AGENTS.md 硬规则 14）。本任务预计不新增关键字。
- 修复过程中发现的新问题记入 Todo，不顺手改。

## 4. 验收标准

| 编号 | 标准 |
|---|---|
| A1 | Todo 遗留问题 90 条全部处理：修复后移除；或经裁定改为既定差异/文档说明后移除；或转入其他专项并写明理由。不允许只改状态不留去向 |
| A2 | known-defects.json 的 `conformanceEntries` 为 0；Conformance 中没有 `Contract.Undecided` 用例 |
| A3 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` 本机返回 0 |
| A4 | `python3 tools/dev_check.py --tier full` 通过，`Docs/examples` 三模式全部通过 |
| A5 | 会改变用户代码结果的修复（C4 溢出、C5 除零、C6 逻辑优先级、C7 `await` 结合、裁定 R1–R16 中改变行为的项）写入 CHANGELOG |
| A6 | MODE_SUPPORT 缺陷表与 known-defects 编号由现有门禁核对一致 |
| A7 | IL 性能冒烟（`PerformanceSmoke`）与 `--profile performance` 中 IL 字段/局部变量用例不劣于开工前基线的 10% |
