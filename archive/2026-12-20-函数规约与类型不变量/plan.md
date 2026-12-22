# 分阶段实施

[需求](spec.md) · [详细语义](design.md) · [验收矩阵](test.md)

| 阶段 | 依赖与实施位置 | 退出条件 |
|---|---|---|
| P0 兼容性 | 核对 Core 词法身份、同名语料、FunctionParser 箭头消歧、三个后端返回及 finally 路径 | 确认语法范围、错误优先级、负例与旧代码基线 |
| P1 函数 | P0 后先做 requires，再做 ensures，每项独立走四级验证 | 三后端对入口、正常出口、异常出口和调用者捕获行为一致 |
| P2 工具 | P1 的绑定模型稳定后，在 App 的 check 和 LanguageServer 消费规约 | 版本化 JSON、示例消费者及无执行测试通过。建议在这里首次发布 |
| P3 静态检查 | 仅依赖 P1，可与 P2 分开开发。Runtime/Semantic 负责三值判定 | 三档策略、目标模式、CLI 和 LSP 诊断符合设计 |
| P4 类型 | 依赖 P1，复用 P2 格式。逐步覆盖实例方法、构造、重入 | 不受支持的写入路径有诊断，类型规约能导出，三模式一致 |

## 具体改动

- Core 按统一词法表登记。Syntax 的 [FunctionParser](../../Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs) 在签名与块体之间读取子句。[FunctionSyntax](../../Old8Lang.Syntax/AST/Statements/FunctionSyntax.cs) 和 [ClassSyntax](../../Old8Lang.Syntax/AST/Statements/ClassSyntax.cs) 持有有序列表，元素包含种类、现有表达式和源码范围。核对所有复制、转换路径，避免丢失规约。优先采用附属数据。如新增可访问 AST 节点，补手写 IVisitor，并通过 Old8Lang.CodeGen 重生成运行时接口。
- Runtime 负责绑定、只读谓词表示、标量比较、错误和静态判定。将参数槽、结果槽、字段槽与普通变量隔离。运行时、静态检查及 JSON 共用绑定模型。无规约函数不创建快照。后端互不引用。
- Interpreter 在函数调用边界包裹参数绑定和最终结果。IL 将带规约函数的正常返回汇合至处理区外的出口，保存返回临时量。VM 在函数入口和正常退出生成检查序列，先验证已有指令能否保留错误位置。优先复用现有字节码，若新增指令或元数据，先定版本和旧加载器拒绝策略。三个后端都要审查 VisitReturnStatement，防止在 finally 之前过早检查。
- 交付时同步语法、EBNF、实测支持矩阵、CLI、LSP、语法清单和精简 CHANGELOG。提案阶段不修改已发布能力说明。

## 暂停与回退

每阶段独立提交。发布前任一后端不满足验收则暂缓对应语法，不能接受后忽略。P2 可撤回导出入口，P3 可撤回静态推断，两者均保留 P1 检查。已发布的规约代码回退到旧工具链前须先迁移源码并重新生成字节码。后续按实际需求评估表达式体、动态形参、引用旧值、继承和异步完成时机。
