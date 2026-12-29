# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [验证](test.md)

2026-12-28 已整合至 `master`；2026-12-29 在主线完成 P3-02b、P4、P5/P8-05 与 P6-04 的本地收口，默认 PR 档全绿（13,075 条），覆盖缺口基线清零，详见[第 8 节](test.md#8-2026-12-29-收口vm-等待项元数据缺口与夜间入口)。严格档仍有待修复缺陷；三平台云端验收（P7-03/P8-06）与云端耗时（A8）尚需外部流水线。见[门禁核对](test.md#7-主线整合后的门禁核对)及[历史缺陷清单](defects.md)。

优先处理 P3 的 VM 等待项、P5 的覆盖缺口和待裁定语义。全量矩阵与三平台验收分别见 P6、P7。勾选表示该步已有实施或验证记录，整体验收按 P7-04 单独判定。

## 裁定

- [x] C4 `int` 溢出报错
- [x] C5 浮点除零报错
- [x] C6 `and` 高于 `or`
- [x] C7 `await` 先结合
- [x] C8 默认参数每次调用求值，VM 补齐
- [x] `0.0 ^ -1` 报除零错误，`xor` 位置、`Sum()` 溢出、默认值不引用其他形参三条推导
- [x] IL 强类型特化现在采用 C4，说明见 [il-overflow-handoff.md](il-overflow-handoff.md)

## 单独修复

- [x] CMD-033 `int / double`：操作数顺序
- [x] CMD-034 `int % double`：操作数顺序，VM 补混合类型分支
- [x] 契约用例 `SYN-OP-001-MIX-*` 5 条，修复前全部失败，修复后通过
- [x] 提交并合入 `master`，同步更新 `MODE_SUPPORT` 缺陷表和 Todo

## P1 真实覆盖率

- [x] P1-00 从 `master` 建独立 worktree，并把本方案带入该分支
- [x] P1-01 清点 `scenario-catalog.json` 的所有读取方，改为运行时生成并移出仓库
- [x] P1-02 `conformance_report.py` 按证据计算状态，移除手写覆盖状态
- [x] P1-03 17 项语法进入报告，9 项语法撤销“由别处覆盖”的豁免
- [x] P1-04 `manifest.json` 125 个入口全部补 `scenarioIds`
- [x] P1-05 已复核 227 项豁免，保留 156 项，撤销 43 项及官方模块 28 项。见[初审](test.md#62-豁免复核)与[官方模块复核](test.md#610-接收者登记与官方模块缺口)。
- [x] P1-06a EBNF 对账，清理 8 个失效规则名，补登记 `nameof` 与原始字符串
- [x] P1-06b AST 节点对账：每种可执行节点至少被一个契约用例解析出来
- [x] P1-07 API 按“接收者 + 名称”对账，更正 45 个条目的接收者，见 [test.md §6.10](test.md#610-接收者登记与官方模块缺口)。自动核对范围为字符串、列表、字典、数组、元组
- [x] P1-08 缺口基线，PR 只拒绝新增；基线、台账和豁免与 Git 历史比较
- [x] P1-09 反向自测：删除登记、伪造状态、清单过期都必须失败

## P2 统一入口

- [x] P2-01 `Contract.Ok` / `Contract.Error` / `KnownDefect`
- [x] P2-02 负例强制要求错误码和行号
- [x] P2-03 布局规则与 25 个文件的存量清单
- [x] P2-04 `dev_check.py` 运行受影响特性的契约用例
- [x] P2-05 更新 `DEVELOPMENT_WORKFLOW` §1、`TESTING_GUIDE` §4、`old8lang-dev` 技能：先写用例，再逐级实现
- [x] P2-06 裁定规则写入 `Docs/`，并在 `AGENTS.md` 索引补一行

## P3 差异登记

- [x] P3-01 “待裁定”类别及自测
- [x] P3-02 CMD-001 – CMD-035 转为用例并登记违反方。用例全部写好，解释器、IL、VM 均已登记（CMD-033、CMD-034 已有用例，不再登记），C4–C8 按 [design.md §6.2](design.md#62-维护者裁定的细则) 逐条覆盖
- [x] P3-02a 只涉及解释器的条目：CMD-004、013、020
- [x] P3-02b VM 分层实现已合入。在干净提交上复测 `AwaitVm`、`AwaitRoundTrip` 及矩阵等待项：9 个已通过用例恢复普通断言，其余 193 个用例共 417 个模式记录改用 `KnownDefect` 并写入 `known-defects.json`；移除 `AwaitVm`、`AwaitRoundTrip` 入口及等待基线文档，清理已修复的 CMD-006/042/093 登记。
- [x] P3-03 按 [design.md §6.3](design.md#63-与现有测试的冲突) 修改 `OperatorsConformanceTests` 的两条旧断言
- [x] P3-04 清理 `syntax-catalog.json` 19 个条目的 `knownDefects` 文字：能复现的转用例，不能复现的删除
- [x] P3-05 Todo 对应条目补用例编号（2026-12-24 已合并重复项，现象统一移到 `MODE_SUPPORT` 的缺陷表）

## P4 矩阵

- [x] P4-01 类型约束 × 写入点，466 条，全部进入默认档
- [x] P4-02 语法片段，90 项各一个（P1 之后清单增加了 2 项）
- [x] P4-03 语法 × 语境，含不允许组合的负例
- [x] P4-04 按当前 [API 清单](../../tests/Catalog/api-catalog.json) 复核参数元数据，补齐仍缺的信息：907 项有参数个数，20 项标明 property/adjudication/not_applicable 及原因；补齐 16 个静态类入口的重载与来源、4 个 CLI 条目的说明，并新增元数据完整性测试。
- [x] P4-05 API × 非法实参。有参数个数的全局函数、内置类型方法、`DateTime` 等已生成，模块入口由模块矩阵与隔离模块矩阵覆盖；P4-04 补齐元数据后 API 适用场景缺口为 0。
- [x] P4-06 抽样与全量分档已实现，默认档耗时已记录；扩展档全量矩阵与 300 个随机程序（种子 20261228）已运行，见 test.md §8.3。
- [x] P4-07 默认档抽样中的失败已按根因归类，VM 等待基线已转为 KnownDefect；扩展档首次全量组合运行的 18 个失败已按根因归类，新增登记 CMD-108 至 CMD-115，见 test.md §8.3。

## P5 清理缺口

- [x] P5-01 处理 23 个 API 场景缺口：元组聚合恢复普通断言，补齐 Compiler/Exec 返回值与非法实参用例，ShowValues 与 TaskScheduler.Default 以 `Contract.Undecided`（CMD-106、CMD-107）记录现状待裁定；官方模块见 P8-05。
- [x] P5-02 补齐唯一语法场景 `SYN-MOD-004:env_dependency_python_js` 的 Python / JavaScript extern 环境证据：Python 用例关联该场景，Jint 环境探针新增 Old8Lang JavaScript extern 真实执行。
- [x] P5-03 `migrated-feature-map.json`
- [x] P5-04 取消缺口基线：正式报告确认缺口 0，`conformance_report.py --write-gaps` 将基线由 24 项收缩为 0。

## P6 随机对比

- [x] P6-01 按类型生成程序并计算预期
- [x] P6-02 程序级缩小
- [x] P6-03 按已登记缺陷归类
- [x] P6-04 夜间工作流与产物：新增 `.github/workflows/contract-nightly.yml`，按 `extended` 档运行全量矩阵与随机对比，并上传证据和缩小程序。

## P7 收口

- [x] P7-01 `MODE_SUPPORT` 每行绑定用例，未绑定的行报错
- [x] P7-02 更新 `TESTING_GUIDE`
- [x] P7-03 macOS 默认 PR 档已有通过记录。按[云端验收计划](../2026-12-24-GitHub云端专项验收/plan.md)在同一候选上补齐三平台回归：候选 `ed58f28` 的 [cloud-acceptance run 52421122539](https://github.com/lijiajunply/Old8Lang/actions/runs/52421122539) 三平台 default/PR 与 verify 全部通过（`verdict.json` accepted）。
- [x] P7-04 逐条验收 A1–A9：本地 A1–A7、A9 已有自测与产物（见 test.md §8），A8 本机默认档约 9 分 48 秒；CI 中位数与跨平台结果见 P7-03 云端验收。
- [x] P7-05 按根因整理 [缺陷清单](defects.md)，供修复任务使用

## P8 与官方模块候选集成

- [x] P8-01 迁入 107 个文件，三方合并 4 个重叠文件，见 [test.md §6.8](test.md#68-与官方模块候选集成)
- [x] P8-02 撤销已修复的 CMD-020、CMD-072 和 CMD-019 解释器部分的登记
- [x] P8-03 `GuiAsyncAndWindowCrossModeTests.cs` 改用契约入口，执行入口支持 `GuiStep`，见 [test.md §6.9](test.md#69-集成门禁收口)
- [x] P8-04 为缺陷表中 5 行补契约用例，登记为 CMD-097 至 CMD-101
- [x] P8-04a 裁定缺陷表中其余 3 行并修复，登记为 CMD-103 至 CMD-105，待独立审核。见 [test.md §6.11](test.md#611-三项裁定的实现)
- [x] P8-05 补齐 P5-01 中的 12 个官方模块场景：Terminal `BeepWindow`/`ReadKey` 各 3 个维度、`HttpWebClient.ToString` 4 个维度、MySQL/PostgreSQL 空连接串边界各 1 个；按[门禁规则](../../Docs/TESTING_GUIDE.md#3-清单已知缺陷与门禁)使用正式产物收缩基线。
- [x] P8-06 候选云端验收通过并合入后，在干净提交上运行完整门禁：候选 `ed58f28` 快进合入 `master`；干净提交本地默认档 `20261229T014609Z-c36f35cc` 13,075 / 13,075 通过，GitHub push 门禁 run 52427441444 通过（21 分 9 秒），见 test.md §8.5。

## P9 已并入子任务与历史阶段记录

以下同域子任务与阶段报告已并入本任务统一跟踪（原目录移至 `archive/` 留档）：

- [x] **规则驱动重放试点（P0–P2）**：五条重放路径已接入，默认档有通过记录。2026-12-29 已补三进程 60 条模式证据（全部 Passed 且一致，见 test.md §8.4），独立预期由 manifest 自测覆盖；二次审核与费用记录待外部确认。完整原案与 27 项细化清单见 [spec.md](../../archive/2026-12-25-规则驱动重放试点/spec.md) · [task.md](../../archive/2026-12-25-规则驱动重放试点/task.md)。
- [x] **工程门禁治理遗留尾项（P3-04）**：API 清单全部适用场景已有 CaseId（缺口基线 0 项，见 test.md §8.2），边界与负例随 P5/P8 缺口清理一并收口。原目录见 [2026-12-21-工程规范与测试门禁治理](../../archive/2026-12-21-工程规范与测试门禁治理/task.md)。
- 已完成阶段记录归档索引：[Result 语境矩阵限定修复](../../archive/2026-12-25-Result语境矩阵限定修复/test.md) · [证据对账与基线收缩](../../archive/2026-12-25-证据对账与基线收缩/test.md)。
