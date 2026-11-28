# 渐进式类型推断演进 — 实施计划（Plan）

## 阶段总览与依赖关系

```text
M1 (P0: 断链接通 + 公共类型合并 + 文档同步)
  ↓
M2 (P1: 分支变量 Join + 泛型推断统一加固)
  ↓
M3 (P2: 静态类型 IR + 联合类型 + 流敏感类型缩窄)
```

每个里程碑完成后都必须跑通对应测试与全量回归，形成独立可回滚的检查点。

---

## M1：接通调用处推断与统一公共类型合并（P0）

**目标**：让文档宣称的“调用处参数推断 + 多分支返回推断”在 IL 模式下真实生效且稳定。

1. **步骤 1.1 — 统一公共类型合并器**
   - 在 `Old8Lang.Runtime/TypeSystem/` 新增 `TypeUnifier.cs`。
   - 替换 `TypeConstraintCollector.FindCommonType`、`TypeConstraintSolver.FindCommonType`、`TypeInferenceVisitor.VisitTernaryExpression`、`TypeInferenceVisitor.VisitMatchExpression` 的合并逻辑。
   - 替换 `FuncLangValue.GetItemType` 为全路径 `return` 收集 + 可达性检查 + `TypeUnifier.FindCommonType`。
2. **步骤 1.2 — 修复调用处推断 4 处断链**
   - 统一 `TypeConstraintCollector` 声明侧与调用侧的类型变量键名。
   - 扩展 `TypeInferenceEngine.AnalyzeNode` 覆盖 `CallExpression`、`FuncRunStatement` 及嵌套子表达式。
   - 改进 `TypeConstraintSolver` 对同一参数多个 `Call` 约束的公共类型合并。
   - 在 `LocalManager` 增加 `InferredFunctionParamTypes` / `InferredFunctionReturnTypes`，在 `Compiler.Compile` 与 `CompileWithTopLevelAwait` 接入程序级 `InferTypes(statement)`，在 `CompilerVisitor.Statements2.VisitFuncInit` 消费推断结果。
   - 整理 `BytecodeCompiler.PerformTypeInference`（避免无用空跑或明确仅用于诊断）。
3. **步骤 1.3 — 验收与文档同步**
   - 扩展 `Old8Lang.Tests/Compiler/Integration/TypeInferenceTests.cs`，覆盖无注解调用处推断、多调用点数值提升/冲突回退、多分支 `return`/`Ternary`/`Match`。
   - 更新 `Docs/ADVANCED_TOPICS.md` 的默认配置说明与完成项勾选。
   - **回滚点**：所有推断均受 `TypeInferenceConfig.Instance.EnableTypeInference` 控制，且不改变显式注解路径；若出现回归可按提交独立回退。

---

## M2：多分支变量 Join 与泛型推断加固（P1）

**目标**：消除多分支赋值槽位冲突，统一并加固泛型实参推断。

1. **步骤 2.1 — 分支控制流变量类型 Join**
   - 在 `Old8Lang.Runtime/TypeSystem/` 新增 `ControlFlowTypeAnalyzer.cs`，对 `if/elif/else`、`match`、`try/catch` 做结构化环境克隆与汇合点 Join。
   - 将预计算的槽位类型写入 `LocalManager`，在 `CompilerVisitor.SetValueToIl` 分配局部变量槽位时优先采用，避免先建窄类型槽位导致另一分支类型不兼容。
2. **步骤 2.2 — 泛型推断统一与加固**
   - 抽取共享的泛型模式匹配与多实参候选合并逻辑，同时服务 `GenericTypeInference`（解释）与 `GenericMethodSpecializer`（IL）。
   - 移除 `GenericTypeInference.InferArgumentType` 的试执行调用，改为纯静态表达式类型推断，消除副作用重复执行。
   - 在 IL 模式补齐泛型类构造（无显式 `<T>`）的 `init` 实参推断。
3. **步骤 2.3 — 验收**
   - 新增分支变量 Join 测试与泛型多实参合并/无副作用/IL 泛型类构造推断测试。
   - 运行 `Old8Lang.Tests` 全量与 `Old8Lang.Tests.Architecture` 边界测试。

---

## M3：静态类型 IR、联合类型与流敏感类型缩窄（P2）

**目标**：突破 `System.Type` 表达极限，在静态推断层原生支持联合类型、未擦除集合泛型与流敏感缩窄。

1. **步骤 3.1 — 补齐静态类型 IR 与降级层**
   - 在 `Old8Lang.Runtime/TypeSystem/TypeInfo.cs` 新增 `UnionTypeInfo`、`NullableTypeInfo`、`NullTypeInfo`、`VoidTypeInfo`、`AnyTypeInfo`。
   - 新增 `ClrTypeLowering.cs`（`ITypeInfo -> System.Type`），在 `LocalManager` 引入并行 `LogicalVarTypes`。
   - 接入 `list<T>`/`array<T>`/`dict<K,V>` 的逻辑元素类型保留，使 IL 模式泛型推断支持从集合实参反推 `T`。
2. **步骤 3.2 — 流敏感类型缩窄**
   - 在 `LocalManager` 增加 `NarrowingScope` 栈。
   - 在 `CompilerVisitor.VisitIfStatement` 与 `VisitMatchExpression` 识别 `is`、`is not`、`!= null`、`== null`、`&&`/`||` 及早退路径，推入正向与补集窄化。
   - 接入失效保护（分支内 `SetStatement` 重赋值、闭包捕获写入）。
   - 在变量加载 IL 发射路径中，对“物理槽位为 `object`、当前窄化为具体类型 `T`”的读取自动插入 `unbox.any`/`castclass`。
3. **步骤 3.3 — 验收与文档更新**
   - 新增联合类型推断、集合泛型反推、`is`/`!= null`/补集/早退/失效保护测试（覆盖解释、IL、VM）。
   - 更新 `Docs/ADVANCED_TOPICS.md` 与 `Docs/MODE_SUPPORT.md`（若模式支持矩阵有变化）。
