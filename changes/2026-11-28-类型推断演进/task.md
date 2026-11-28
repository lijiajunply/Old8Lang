# 渐进式类型推断演进 — 执行清单（Task）

## M1：接通调用处推断与统一公共类型合并（P0）

- [x] 新增 `Old8Lang.Runtime/TypeSystem/TypeUnifier.cs`，统一数值提升、公共基类与 `void`/非 `void` 混合合并规则
- [x] 替换 `TypeConstraintCollector`、`TypeConstraintSolver`、`VisitTernaryExpression`、`VisitMatchExpression` 的合并实现
- [x] 重构 `FuncLangValue.GetItemType` 为全路径 `return` 收集 + 可达性检查 + `TypeUnifier`
- [x] 统一 `TypeConstraintCollector` 函数声明与调用处的参数约束键名
- [x] 扩展 `TypeInferenceEngine.AnalyzeNode`，支持 `CallExpression`、`FuncRunStatement` 及表达式子树中的函数调用
- [x] 改进 `TypeConstraintSolver` 多调用点约束合并（数值提升/公共基类/回退 `object`）
- [x] 在 `LocalManager` 新增 `InferredFunctionParamTypes` / `InferredFunctionReturnTypes`，在 `Compiler.Compile` 与 `CompileWithTopLevelAwait` 接入程序级 `InferTypes(statement)`
- [x] 在 `CompilerVisitor.Statements2.VisitFuncInit` 消费程序级推断结果
- [x] 清理 `BytecodeCompiler.PerformTypeInference` 的无效临时 `LocalManager` 空跑
- [x] 补充 M1 集成测试并通过 `Old8Lang.Tests` 全量与 `Architecture` 测试
- [x] 更新 `Docs/ADVANCED_TOPICS.md` 中过时的默认配置说明与 M1 状态

## M2：多分支变量 Join 与泛型推断加固（P1）

- [x] 新增 `ControlFlowTypeAnalyzer`（实际放在 `Old8Lang.Compiler/Helpers/`，需直接声明 IL 槽位），实现 `if/elif/else` 与 `try/catch` 分支变量类型 Join（`match` 是表达式、case 体不是语句块，无变量汇合需求）
- [x] 在 `CompilerVisitor.SetValueToIl` 接入预计算槽位类型
- [x] 提取共享泛型模式匹配与多实参候选合并逻辑，统一 `GenericTypeInference` 与 `GenericMethodSpecializer`
- [x] 移除 `GenericTypeInference.InferArgumentType` 中的试执行副作用
- [x] 在 IL 模式补齐泛型类构造函数（无显式 `<T>`）的实参推断
- [x] 补充 M2 测试并通过全量回归

## M3：静态类型 IR、联合类型与流敏感类型缩窄（P2）

- [x] 在 `TypeInfo.cs` 新增 `UnionTypeInfo`、`NullableTypeInfo`、`NullTypeInfo`、`VoidTypeInfo`、`AnyTypeInfo`
- [x] 新增 `ClrTypeLowering.cs`，在 `LocalManager` 引入并行 `LogicalVarTypes`
- [x] 保留集合逻辑元素类型，支持 IL 模式从 `list<T>`/`array<T>`/`dict<K,V>` 实参反推泛型参数 `T`
- [x] 在 `LocalManager` 实现 `NarrowedVarTypes` 与重赋值/闭包写入失效规则（`VisitIfStatement` 内保存/恢复栈）
- [x] 在 `CompilerVisitor.VisitIfStatement` 接入 `is` / `is not` / `!= null` / `== null` / 补集 / 早退 / `&&` / `||` 窄化（match 的 case 体为表达式，类型分支窄化未实现，见 test.md §7）
- [x] 在 IL 变量读取路径按窄化类型补发 `unbox.any` / `castclass`
- [x] 补充 M3 三模式测试并通过全量回归
- [x] 同步更新 `Docs/ADVANCED_TOPICS.md` 与 `Docs/MODE_SUPPORT.md`（按实测结果）
