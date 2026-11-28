# 渐进式类型推断演进 — 需求规格（Spec）

> 关联文档：[Docs/ADVANCED_TOPICS.md](../../Docs/ADVANCED_TOPICS.md#限制和已知问题)

## 1. 背景与要解决的问题

核实现有代码发现，`TypeInferenceEngine` 与 `TypeInferenceVisitor` 存在多处断链与表达能力瓶颈，导致 [ADVANCED_TOPICS.md](../../Docs/ADVANCED_TOPICS.md#限制和已知问题) 中列出的四项核心能力尚未真正落地：

1. **调用处推断断链**：
   - IL 编译管线仅在编译单个 `FuncInit` 时调用 `InferFunctionTypes`，未对整棵程序 AST 调用 `InferTypes`。
   - `TypeInferenceEngine.AnalyzeNode` 只识别 `FunctionCallExpression`，漏掉了常规调用节点 `CallExpression` / `FuncRunStatement`。
   - `TypeConstraintCollector` 在函数声明侧（`{func}$param${i}${name}`）与调用侧（`{func}$param${i}`）生成的类型变量键名不一致，导致调用约束被丢弃。
   - `ApplyParameterType` / `ApplyReturnType` 写入的 `LocalVarTypes[$"{func}_{param}"]` 与 `$"{func}_return_type"` 未被 `CompilerVisitor` 或 `TypeInferenceVisitor` 消费。
   - VM 侧 `BytecodeCompiler.PerformTypeInference` 使用临时 `LocalManager` 跑完即丢弃。
2. **多分支控制流推断粗糙 / 有缺陷**：
   - `FuncLangValue.GetItemType` 深度优先遇到第一个非 `void` 的 `return` 就直接返回，忽略其余分支。
   - `TernaryExpression` 与 `MatchExpression` 在分支类型不完全相同时直接退回 `object`，缺少数值提升（`int` + `double` → `double`）与公共基类合并。
   - `if`/`elif`/`else`/`match` 分支内对同一变量的赋值直接覆盖 `LocalVarTypes`，无汇合点 Join。
3. **泛型推断分散且能力有限**：
   - 解释模式（`GenericTypeInference`）与 IL 模式（`GenericMethodSpecializer`）各自实现，均不支持同类型参数多实参合并（如 `f<T>(a: T, b: T)` 传 `int` 与 `double`）。
   - 解释模式 `GenericTypeInference.InferArgumentType` 对复杂调用实参会直接试执行，存在副作用重复触发风险。
   - IL 模式集合被擦除为 `List<object>`/`object[]`/`Dictionary<object, object>`，无法从集合实参反推嵌套泛型参数。
4. **联合类型推断与类型缩窄空白**：
   - 推断层以 CLR `System.Type` 为唯一载体，无法表达 `int | string`、`T?` 等联合/可空静态类型。
   - `if (x is T)`、`if (x != null)`、`match` 类型分支在 IL/静态推断层完全没有流敏感类型缩窄（Type Narrowing）。

## 2. 目标与范围

按三个里程碑分阶段演进，保证每个里程碑都可独立验收与回滚：

- **M1（P0 — 接通与止损）**：
  - 接通全程序调用处参数类型推断与返回类型推断（IL 模式生效；VM 模式清理无效空跑或明确诊断用途）。
  - 统一多分支返回、三元表达式、`match` 表达式的公共类型合并规则（含路径不完整时的 `object` 回退）。
  - 修正 `Docs/ADVANCED_TOPICS.md` 中已过时的“默认禁用”等描述。
- **M2（P1 — 控制流 Join 与泛型加固）**：
  - 实现 `if`/`elif`/`else`/`match` 分支内局部变量的汇合点类型 Join。
  - 统一并加固泛型实参推断：支持同类型参数多实参公共类型合并、消除解释器侧试执行副作用、补齐 IL 模式泛型类构造函数推断。
- **M3（P2 — 静态类型 IR、联合类型与类型缩窄）**：
  - 引入与 CLR 擦除解耦的静态类型表示（补齐 `UnionTypeInfo`、`NullableTypeInfo`、保留逻辑泛型集合元素类型），IL 发射层按需擦除/拆装箱。
  - 实现流敏感类型缩窄：支持 `x is T`、`x is not T`、`x != null`、`x == null`、`match` 类型分支，以及联合类型在 `else`/早退路径上的补集缩窄。

## 3. 明确不做的部分（Non-Goals）

- **不做全程序 Hindley-Milner 全局多态推断**：无注解函数被完全不兼容类型多次调用（如同时传 `int` 和 `string`）时，在 M1/M2 阶段按公共类型/回退 `object` 处理，不做隐式自动单态化（显式多态继续使用泛型语法 `func f<T>(...)`）。
- **不改变 IL 运行期集合容器存储模型**：IL 运行期集合仍保持 `List<object>` / `object[]` / `Dictionary<object, object>`，M3 仅在静态类型推断层保留元素逻辑类型，不重写集合运行期内存布局。
- **不破坏现有显式注解行为与向后兼容性**：显式类型注解始终优先于推断类型；`EnableTypeInference = false` 时维持原有严格校验报错行为。
- **不引入新的语法关键字**：联合类型（`A | B`）、可空类型（`T?`）、类型守卫（`is` / `is not`）、`match` 均复用现有语法。

## 4. 验收标准

1. **M1 验收**：
   - 无参数注解与无返回注解的函数（如 `func add(a, b) { return a + b }`）在 IL 模式下通过调用处 `add(10, 20)` 正确推断出 `a: int, b: int -> int` 并通过 IL 验证与执行。
   - 混合多分支 `return`（如 `int` 与 `double`、`int` 与 `string`、缺 `else` 分支）及 `Ternary`/`Match` 推断结果一致且不触发 `InvalidProgramException` / 错误 `unbox.any`。
   - 现有 `Old8Lang.Tests` 全量回归通过（含 `Old8Lang.Tests.Architecture`）。
2. **M2 验收**：
   - 分支内分别给同一变量赋 `int` 和 `double`（或 `int` 和 `string`），汇合点后变量类型为 `double`（或 `object`），IL 验证通过。
   - `f<T>(a: T, b: T)` 传入 `(1, 2.5)` 可推断 `T = double`；解释模式泛型推断对带副作用实参（如 `counter()`）不再重复求值。
3. **M3 验收**：
   - 多分支返回 `int` 与 `string` 在静态类型层可保留为 `int | string`；`if value is int { ... } else { ... }` 在 IL 模式下 `if` 分支窄化为 `int`、`else` 分支补集窄化为 `string`，分支内方法调用与运算无需手写强转且 IL 验证通过。
   - 分支内重新赋值或被闭包捕获修改时，窄化自动失效并安全退回原类型。
