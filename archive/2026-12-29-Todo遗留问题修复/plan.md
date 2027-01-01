# 实施计划

[需求](spec.md) · [方案](design.md) · [清单](task.md) · [验证](test.md)

```mermaid
flowchart LR
    P0["P0 裁定与基线"] --> P2["P2 解析与数值 B+C"]
    P1["P1 单点与门禁 A+T"] --> P2
    P0 --> P3["P3 类型校验 D"]
    P2 --> P3
    P3 --> P4["P4 作用域与类 E+F"]
    P4 --> P5["P5 异常与宿主 G+H"]
    P5 --> P6["P6 错误定位 I"]
    P6 --> P7["P7 收口"]
```

| 阶段 | 工作与依赖 | 退出条件 | 回滚点 |
|---|---|---|---|
| P0 | 裁定 R1–R16 已于 2026-12-30 确认。余下：将 6 个 Undecided 用例转为断言、记录严格档开工基线（869 KnownFailure、24 Undecided）与 IL 性能基线、为 Todo 中没有用例编号的条目补契约用例并登记为 CMD-116 起 | 6 个 Undecided 清零；基线写入 test.md；每条 Todo 都能对应到至少一个用例编号 | 只增用例与登记，无产品改动 |
| P1 | 与 P0 并行。WP-A、WP-T | 各条目对应用例通过；偶发用例连续 25 次通过；runner 新回归测试通过 | 每条独立提交 |
| P2 | 依赖 P0、P1 的门禁修复。WP-B、WP-C（C4–C7、R9、R14 均已裁定） | 相关契约四种执行方式通过；全仓无旧优先级写法残留；CHANGELOG 草稿 | B、C 各为一个提交，可整体 revert |
| P3 | 依赖 P0（R5、R6、R7 已裁定）。WP-D：先建统一校验入口，再逐写入点接入，最后 IL 字段与 VM 回调 | D 包全部用例通过；IL 性能对照不劣于基线 10% | 统一入口与各写入点分开提交 |
| P4 | WP-E、WP-F（R10、R16 已裁定）。F 的字节码格式升级（CMD-030/044/039/084）最先合入 | E、F 用例通过；旧版本字节码加载给出明确错误 | 格式升级单独提交 |
| P5 | WP-G、WP-H（R1–R4、R12、R13、R15 已裁定） | G、H 用例通过；API-MOD-240 有结论 | 按条目提交 |
| P6 | WP-I。前面各包已稳定错误路径后统一修行号与错误码 | I 包用例通过；CMD-037/038/058/087 登记清零 | 按批次提交 |
| P7 | 收口：严格档、文档、Todo、移交 | spec 的 A1–A7 全部满足 | — |

## 每阶段的检查

| 改动类型 | 命令 |
|---|---|
| 单条修复迭代 | `python3 tools/dev_check.py --tier small --features <ID> --no-examples` |
| 单条修复完成 | `python3 tools/dev_check.py --tier small --features <ID>` 或 `--tier small --project <项目> --filter <名>` |
| 跨三端、改作用域派生/模块装配 | `python3 tools/dev_check.py` |
| 改 Runtime 公共层（C、D 包）与每阶段结束 | `python3 tools/dev_check.py --tier full` |
| P3 前后、P5 的 CMD-023 | `python3 tests/Tools/run_tests.py --profile performance --gate strict`（只取 IL 相关用例对照） |
| P7 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate strict` |

每阶段结束时，集成者更新 `known-defects.json`（删除已修复登记）、Todo（移除已修复条目）、MODE_SUPPORT 缺陷表，并把命令与结果写入 [test.md](test.md)。

## 移交

P7 完成后通知：

- [GitHub 云端专项验收](../../changes/2026-12-24-GitHub云端专项验收/task.md)：严格档已归零，可重跑 full 并累计连续通过（原[语言契约测试体系](../../archive/2026-12-23-语言契约测试体系/task.md)已归档）。

本 change 完成并移交后整体移动到 `archive/`。
