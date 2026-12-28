> 2026-12-27 当前 WT 副本。原文历史实测仅属于旧基线；当前源码未实测。18:59:17 用户批准完整 S0–S3，包含 S1 漏值兼容取舍。本轮禁止 .NET restore/build/test 和 dev_check，交 Dot 后续验收。

# 实施顺序

[设计](design.md) · [验证](test.md)

| 阶段 | 内容 | 前置与停止条件 |
|---|---|---|
| S0 | 固化已支持的目标函数类型正例，补错误实参、返回值、重载与 LSP 场景 | 先与契约分支对照已有用例。缺陷另行登记，不用错误行为定新语义 |
| S1 | 同名命名实参。先验证简写能否表达两个名称的引用，再实现解析与后端等价性 | 原有合法表达式解析改变，或重命名会误改另一绑定时停止发布 |
| S2 | 异步传播。先写等价的手工 return 对照，再验证提前退出与取消 | 复核 CMD-029、异步函数返回契约和清理顺序。任何重复求值、取消被吞、清理丢失都阻断 |
| S3 | 各自更新 EBNF、语法参考、模式矩阵、CHANGELOG 和测试清单 | 只记录已合入的用户可见变更，未通过的候选不进入正式文档 |

S1 与 S2 无相互依赖，建议按顺序落在不同提交，因为都会改 FunctionParser。分别执行 Parser → 解释 → IL → VM，每一级通过才推进下一级。语法失败立即停在解析层。独立回滚对应的解析、执行、编辑器及文档变更，保留 S0 现状回归。

T3 契约分支合入后以最新测试入口和自动生成清单为准。IL 特化和 VM JIT 合入后重新核对调用、清理路径，避免锁定临时代码形态。

## 2026-12-27 执行覆盖与停止点

当前用户授权覆盖原文“待评审”和分别提交建议：同一作者按 S0→S1→S2→S3 整体准备，当前无 commit。本轮仅静态推进，未跨过任何实际 Parser/解释/IL/VM 测试门禁。

1. S0：补局部显式/省略、无目标 unknown、数量与赋值/声明冲突、非唯一候选及真实 Stage3 LSP 消费方证据测试。错误动态契约复用 CMD-001/002/037 原登记；不新增类型限制。
2. S1：解析、双绑定语义、版本化展开/改名、跨文件调用点及格式/补全源码候选已备（并修复 `RenameHandler` 缺失 `required Diagnostics` 的编译问题），待编译实测。
3. S2：候选解析、局部帧、共享 lowering、IL 最小函数作用域边界修正（`_currentFunctionScopeBaseDepth` + `FindLocalInCurrentFunction` + 嵌套 `AsyncFuncInit` 预登记）与成功/错误/清理/受控并发测试已备，待编译实测。
4. S3：EBNF/Grammar/MODE_SUPPORT/CHANGELOG/catalog 仅标未验收候选；原矩阵支持符号、24 缺口和六份保护账本不因源码设计改变。

回滚边界：S0 四组 TargetLambdaBoundary 测试及文档说明；S1 NamedArgument/FunctionParser.Arguments 与相关 LSP/语法/契约；S2 async 帧、Assignment 括号诊断、AsyncFuncLangValue、ResultPropagationLowering、IL 最小函数作用域边界修正与相关测试。Runtime SemanticModelRecords 的双身份歧义返回属于 S1。FunctionParser 抽文件为 S1，async 帧为 S2，两处需按 diff hunk 回滚；不回滚整个共享文件去覆盖另一阶段。当前状态 `READY_S0_S3_SOURCE_FOR_REVIEW`，待 Dot 统一执行真实构建与分级测试，不提交。
