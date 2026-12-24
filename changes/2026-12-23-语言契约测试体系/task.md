# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [验证](test.md)

当前进度：方案和裁定已完成，P1 进行中，在分支 `feat/contract-coverage`。CMD-033、CMD-034 已单独修复并合入 `master`。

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
- [ ] P1-04 `manifest.json` 125 个入口补 `scenarioIds`（已关联 51 个）
- [x] P1-05 逐条复核 API 豁免，非“语义上不存在”的转为缺口
- [x] P1-06a EBNF 对账，清理 8 个失效规则名，补登记 `nameof` 与原始字符串
- [ ] P1-06b AST 节点对账：每种可执行节点至少被一个契约用例解析出来
- [ ] P1-07 API 按“接收者 + 名称”对账（等官方模块分支合入后再改 `api-catalog.json`，避免大面积冲突）
- [x] P1-08 缺口基线，PR 只拒绝新增
- [x] P1-09 反向自测：删除登记、伪造状态、清单过期都必须失败

## P2 统一入口

- [ ] P2-01 `Contract.Ok` / `Contract.Error` / `KnownDefect`
- [ ] P2-02 负例强制要求错误码和行号
- [ ] P2-03 布局规则与 25 个文件的存量清单
- [ ] P2-04 `dev_check.py` 运行受影响特性的契约用例
- [ ] P2-05 更新 `DEVELOPMENT_WORKFLOW` §1、`TESTING_GUIDE` §4、`old8lang-dev` 技能：先写用例，再逐级实现
- [ ] P2-06 裁定规则写入 `Docs/`，并在 `AGENTS.md` 索引补一行

## P3 差异登记

- [ ] P3-01 “待裁定”类别及自测
- [ ] P3-02 CMD-001 – CMD-035 转为用例并登记违反方（CMD-033、CMD-034 已有用例，不再登记），C4–C8 按 [design.md §6.2](design.md#62-维护者裁定的细则) 逐条覆盖
- [ ] P3-02a 只涉及解释器的条目：CMD-004、013、020
- [ ] P3-02b VM、IL 任务合入后，在干净提交上重测并登记其余条目
- [ ] P3-03 按 [design.md §6.3](design.md#63-与现有测试的冲突) 修改 `OperatorsConformanceTests` 的两条旧断言
- [ ] P3-04 清理 `syntax-catalog.json` 19 个条目的 `knownDefects` 文字：能复现的转用例，不能复现的删除
- [ ] P3-05 Todo 对应条目补用例编号（2026-12-24 已合并重复项，现象统一移到 `MODE_SUPPORT` 的缺陷表）

## P4 矩阵

- [ ] P4-01 类型约束 × 写入点
- [ ] P4-02 88 项语法的片段
- [ ] P4-03 语法 × 语境，含不允许组合的负例
- [ ] P4-04 320 项 API 补参数信息
- [ ] P4-05 API × 非法实参
- [ ] P4-06 PR 抽样与夜间全量，记录耗时
- [ ] P4-07 按根因归类并登记新缺陷

## P5 清理缺口

- [ ] P5-01 339 个只有声明的 API 场景
- [ ] P5-02 P1 新暴露的语法缺口
- [ ] P5-03 `migrated-feature-map.json`
- [ ] P5-04 取消缺口基线

## P6 随机对比

- [ ] P6-01 按类型生成程序并计算预期
- [ ] P6-02 程序级缩小
- [ ] P6-03 按已登记缺陷归类
- [ ] P6-04 夜间工作流与产物

## P7 收口

- [ ] P7-01 `MODE_SUPPORT` 每行绑定用例，未绑定的行报错
- [ ] P7-02 更新 `TESTING_GUIDE`
- [ ] P7-03 默认门禁、布局、三平台回归
- [ ] P7-04 逐条验收 A1–A9
- [ ] P7-05 按根因整理缺陷清单，供修复任务使用
