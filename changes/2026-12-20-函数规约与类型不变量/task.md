# 进度

- [x] 核对 Rattle 的证明语义和 Old8Lang 的解析、静态分析及后端入口。
- [x] 形成五项能力的范围、发布建议和验证计划。
- [x] P0 确认 [三项设计选择](spec.md#建议评审时确认)，冻结兼容性样例。
- [x] P1a 登记词法身份、实现绑定与 requires，逐模式验收。
- [x] P1b 实现 result 和 ensures，验证返回、异常、重入及字节码往返。
- [x] P2 定稿 JSON Schema、导出命令、消费示例和 LSP 展示。
- [x] P3 接入静态判定及分级诊断。
- [x] P4 实现实例方法与类型不变量，验证构造和写入限制。
- [x] 每阶段更新对应文档、测试清单与 [实测记录](test.md)。

## 实现备注

- P0 三项设计选择均已按建议落地：首版覆盖显式声明、带标量注解的同步函数与后续实例方法；三模式强制执行已声明规约、类型检查级别仅影响静态提示；类型不变量只承诺构造与实例方法边界，失败不回滚已有写入。
- 新增上下文关键字 `requires` / `ensures` / `invariant` / `result` 统一登记在 `ContextualKeywordRegistry`（`ContextualKeywordType` 12–15），Parser 按词法身份分派，无字符串关键字判断。
- 运行时、静态分析与导出共用 `Old8Lang.Runtime/Contracts/` 下的绑定模型；契约错误与错误码在 `Old8Lang.Runtime/Error/Runtime/ContractErrors.cs` 注册。
- 静态诊断接入 CLI `check` / `--type-check dynamic|checked|strict` 与 LanguageServer 共享的 `Stage3SemanticService`；`check --emit-contracts` 原子写入版本化 JSON，示例消费者见 `tests/Tools/contract_consumer.py`。
- 代码审查复核提出的高/中优先级与补充项已修复：解释器契约字段遮蔽、语言层契约错误成员、VM `defer` 出口顺序、负整数默认值、类实例方法与构造器静态检查、解释器闭包契约复制、构造期同名排除、导出兜底诊断编号、VM 受约束形参校验与 defer 闭包类上下文；IL 契约发射器/类型登记的分层债记入 `changes/Todo.md`。
- 文档与清单已同步：`Docs/Old8Lang.ebnf`、`Docs/Old8Lang_Grammar.md`、`Docs/MODE_SUPPORT.md`、`Docs/CLI_GUIDE.md`、`Docs/LANGUAGE_FEATURES.md`、`Docs/API_REFERENCE.md`、`Docs/DEVELOPER_TOOLS.md`、`Docs/README.md`、`Docs/CHANGELOG.md`、`tests/Catalog/syntax-catalog.json`、`tests/Catalog/scenario-catalog.json`、`tests/TestFiles/Conformance/manifest.json`、`tests/TestFiles/resource-index.json`。
