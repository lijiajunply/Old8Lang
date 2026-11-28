# 渐进式类型推断演进 — 技术设计（Design）

## 1. 程序集归属与边界约束

严格遵循 [Docs/DEVELOPMENT_WORKFLOW.md §4.1](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)：

| 程序集 | 变更职责 | 边界红线 |
|---|---|---|
| `Old8Lang.Runtime` | 统一公共类型合并器 `TypeUnifier`；修复 `TypeInferenceEngine` / `TypeConstraintCollector` / `TypeConstraintSolver`；`LocalManager` 存储推断函数签名与窄化表；`TypeInferenceVisitor` 接入；`GenericTypeInference` 与 `GenericMethodSpecializer` 统一核心匹配逻辑；M3 补齐 `UnionTypeInfo` / `NullableTypeInfo` 与静态类型 IR | **不得引用** `Compiler`/`Interpreter`/`VirtualMachine` |
| `Old8Lang.Compiler` | `Compiler.Compile` 与 `CompileWithTopLevelAwait` 在 IL 生成前调用程序级 `TypeInferenceEngine.InferTypes`；`CompilerVisitor.Statements2` 消费推断出的参数/返回类型；`VisitIfStatement`/`VisitMatchExpression` 驱动流敏感 Join 与窄化拆装箱发射 | 不得引用其他后端 |
| `Old8Lang.VirtualMachine` | 明确 `BytecodeCompiler.PerformTypeInference` 定位：不丢弃结果（写入诊断或受控开关），避免无意义的临时 `LocalManager` 空跑 | 不得引用其他后端 |
| `Old8Lang.Tests` | 新增分阶段单元测试与集成测试（IL / 解释 / VM 三模式按需覆盖）及架构边界测试回归 | 性能用例标 Trait |

---

## 2. M1 设计：接通调用处推断与统一公共类型合并

### 2.1 修复调用处推断的 4 处断链

1. **统一约束键名与函数签名存储（`Old8Lang.Runtime`）**：
   - 在 `TypeInferenceContext` 中引入显式的函数签名结构，而不是靠字符串 `$param$` 拼接再 `Split`：
     - 约束键统一为规范函数签名键：`TypeInferenceKeys.Param(funcName, index)`（格式 `{funcName}#param#{index}`）与 `TypeInferenceKeys.Return(funcName)`（格式 `{funcName}#return`），消除声明侧带 `paramName`、调用侧不带 `paramName` 的分裂。
   - 在 `LocalManager` 新增明确的推断结果表（替代散落混入 `LocalVarTypes` 的魔法键）：
     - `Dictionary<string, Type[]> InferredFunctionParamTypes`（按函数名与参数下标）
     - `Dictionary<string, Type> InferredFunctionReturnTypes`
2. **补全 AST 调用节点采集（`TypeInferenceEngine.AnalyzeNode`）**：
   - 同时处理 `CallExpression`、`FunctionCallExpression`、`FuncRunStatement`（展开其内部表达式）以及赋值右值、表达式子节点（递归遍历二元运算、条件表达式、参数列表等），避免嵌套在表达式中的调用（如 `x <- add(1, 2) + 3`）被漏掉。
3. **接入 IL 编译管线（`Old8Lang.Compiler`）**：
   - 在 `Compiler.Compile`（`ExecuteDeclarations` 之后、`ExecutionModeDispatcher.GenerateIl` 之前）及 `Compiler.CompileWithTopLevelAwait` 中，当 `TypeInferenceConfig.Instance.EnableTypeInference == true` 时执行一次程序级 `new TypeInferenceEngine(local).InferTypes(statement)`。
   - 在 `CompilerVisitor.Statements2.VisitFuncInit` 中：
     - 若参数既无 `AssumptionType` 也无 `DefaultValue`，优先从 `local.InferredFunctionParamTypes` 读取对应下标的推断类型，未命中再回退 `typeof(object)`。
     - 返回类型同理优先读取显式注解，其次读 `local.InferredFunctionReturnTypes`，最后才走函数体返回类型推断（且在推断函数体时，参数类型已就绪）。
   - 保留 `InferFunctionTypes(node)` 仅作为局部/动态函数兜底，避免重复清空上下文覆盖程序级推断结果。
4. **多调用点冲突策略**：
   - `TypeConstraintSolver` 对同一参数收到多个 `Call` 约束时（如 `add(1, 2)` 和 `add(1.5, 2.5)`），不再由首个绑定锁定并直接报冲突，而是收集全部 `Call` 约束交由 `TypeUnifier.FindCommonType` 合并（`int` + `double` → `double`；`int` + `string` → `object`）。
   - 当 `FallbackToDynamic == false` 且存在未解决约束时，返回失败并由 `ValidateTypeAnnotations` 报告清晰错误。

### 2.2 统一多分支公共类型合并（`TypeUnifier`）

在 `Old8Lang.Runtime/TypeSystem/` 新增 `TypeUnifier`（静态工具类），替换目前分散在 4 处的重复/不一致逻辑（`TypeConstraintCollector.FindCommonType`、`TypeConstraintSolver.FindCommonType`、`VisitTernaryExpression`、`VisitMatchExpression`、`FuncLangValue.GetItemType`）：

- **合并规则**：
  1. 空集合 → `typeof(void)`；过滤掉不可达分支（如 `throw`）。
  2. 全相同 → 返回该类型。
  3. 含 `typeof(void)` 且同时含非 `void`（例如 `if` 有 `return int` 但缺 `else` 隐式落出）→ 若可空值类型无 CLR 载体，统一提升为 `typeof(object)`（与现有 `IlReturnTypeHelper` 约定一致）。
  4. 数值类型提升：`int` / `char` / `double` 混合 → 含 `double` 取 `typeof(double)`，否则 `typeof(int)`。
  5. 引用类型 → 沿 `BaseType` 向上找最近公共基类（`IsAssignableFrom`），否则 `typeof(object)`。
  6. 值类型与引用类型混合 → `typeof(object)`。
- **替换 `FuncLangValue.GetItemType`**：
  - 改为收集函数体内**全部** `ReturnStatement` 类型，并检测函数体是否所有控制流路径必达 `return`（简单结构化可达性分析：`if/else` 全返回、`switch/match` 全覆盖、`try/catch` 全返回），最后用 `TypeUnifier.FindCommonType` 计算返回类型。
  - 同时让 `VisitTernaryExpression` 与 `VisitMatchExpression` 直接调用 `TypeUnifier.FindCommonType`；并在 IL 发射 `Ternary`/`Match` 时，若合并类型为 `double` 而某分支为 `int`，补发 `conv.r8`，避免栈类型不匹配。

---

## 3. M2 设计：控制流变量 Join 与泛型推断加固

### 3.1 分支控制流变量类型 Join

- **问题**：当前 `CompilerVisitor.VisitIfStatement` 与返回推断遍历分支时直接修改同一份 `local.LocalVarTypes`，导致：
  ```old8lang
  if cond { x <- 1 } else { x <- 1.5 }
  // 汇合点后 x 被后遍历的 else 覆盖，且 if 分支若已声明 int 槽位，else 写入 double 会类型冲突
  ```
- **方案（前置分支槽位分析 + 汇合点 Join）**：
  - 在 `Old8Lang.Runtime/TypeSystem/` 新增轻量的 `ControlFlowTypeAnalyzer`（只读 AST 遍历，不发射 IL）：
    - 进入 `if/elif/else` 或 `match` 前克隆当前 `Dictionary<string, Type>` 环境；
    - 分别遍历各分支得到各分支出口环境；
    - 在汇合点对在分支内被赋值的变量执行 `TypeUnifier.FindCommonType`：
      - 若变量在分支前已存在，则与外层类型及各分支类型合并；
      - 若变量仅在部分分支声明，合并时视为可能未初始化（`object`）或按现有作用域规则提升槽位类型。
    - 提前将合并后的变量槽位类型写入 `LocalManager.PrecomputedSlotTypes`，供 `CompilerVisitor.SetValueToIl` 分配局部变量槽位时直接采用合并类型，避免 `if` 分支先建 `int` 槽位、`else` 分支被迫失败。

### 3.2 泛型实参推断统一与加固

1. **提取共享模式匹配核（`Old8Lang.Runtime/TypeSystem/`）**：
   - 将 `GenericTypeInference` 与 `GenericMethodSpecializer` 中重复的泛型参数拆分（`SplitGenericArguments`）与递归模式匹配提取为通用逻辑，支持**同一类型参数多实参合并**：
     - 收集每个泛型参数 `T` 的候选类型列表，而非遇到第二个不同类型直接 `return false`；
     - 所有实参遍历完毕后，对每个 `T` 的候选列表调用统一合并规则（如 `[int, double]` → `double`），再校验 `where` 约束。
2. **消除解释器侧试执行副作用**：
   - 移除 `GenericTypeInference.InferArgumentType` 中对 `Instance`/函数调用直接调用 `RuntimeVisitors.CreateInterpreter(manager)` 求值的分支（[GenericTypeInference.cs](file:///Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs#L269-L274)）；
   - 改为仅通过静态签名（函数返回注解、类 `TypeTemplate`、局部变量当前值类型、二元运算推断规则）推断实参类型，推不出则返回 `null` 要求显式指定泛型参数或走动态回退，绝不触发二次副作用。
3. **IL 侧补齐泛型类构造函数推断**：
   - 在 `CompilerVisitor` 处理泛型类实例化（不带显式 `<T>` 实参）时，复用 `GenericMethodSpecializer.InferTypeArguments` 对 `init` 构造函数形参做推断，对齐解释模式能力。

---

## 4. M3 设计：静态类型 IR、联合类型与流敏感类型缩窄

### 4.1 静态类型 IR（解耦逻辑类型与 CLR 物理类型）

- **现状瓶颈**：`TypeInferenceVisitor` 返回 `System.Type`，无法表示 `int | string`、`int?` 或未擦除的 `list<int>`。
- **方案（渐进引入，不一次性重写全部 Visitor）**：
  - 在 `Old8Lang.Runtime/TypeSystem/TypeInfo.cs` 补齐：
    - `UnionTypeInfo(IReadOnlyList<ITypeInfo> Members)`（自动扁平化嵌套联合、去重、单成员折叠）
    - `NullableTypeInfo(ITypeInfo UnderlyingType)`（或等价表示为 `UnionTypeInfo(T, NullTypeInfo)`）
    - `NullTypeInfo`、`VoidTypeInfo`、`AnyTypeInfo`
  - 新增 `ClrTypeLowering`：定义 `ITypeInfo -> System.Type` 的单一降级映射：
    - `UnionTypeInfo` / `NullableTypeInfo(ValueType)` → `typeof(object)`
    - `GenericTypeInfo("list", [T])` → `typeof(List<object>)`（保持 IL 容器兼容，但静态推断层仍知道元素是 `T`！）
  - `LocalManager` 维护并行的逻辑类型表 `Dictionary<string, ITypeInfo> LogicalVarTypes`：
    - 现有 `TypeInferenceVisitor`（返回 `System.Type`）继续为 IL 发射提供物理类型；
    - 联合类型、泛型集合元素推断、类型缩窄全部在 `LogicalVarTypes`（`ITypeInfo`）上运算，仅在发射 IL 指令时通过 `ClrTypeLowering` 下沉。

### 4.2 流敏感类型缩窄（Type Narrowing）

- **支持的守卫模式（首期）**：
  1. `x is T` → `then` 分支将 `x` 缩窄为 `T`；`else` 分支从 `x` 的 `UnionTypeInfo` 中减去 `T`（补集缩窄）。
  2. `x is not T` → 与上对称。
  3. `x != null` / `x == null` → 去掉/保留 `NullTypeInfo`（针对 `T?` 或含 `null` 的联合类型）。
  4. 逻辑组合：`cond1 && cond2` 在 `then` 中叠加窄化；`cond1 || cond2` 在 `else` 中叠加窄化。
  5. 早退缩窄：若 `if (x is not int) { return ... }` 的 `then` 分支必达 `return`/`throw`，则 `if` 之后的同块后续语句自动应用补集窄化（`x` 为 `int`）。
  6. `match` 类型模式分支：进入对应 case 时将目标变量窄化为匹配类型。
- **安全与失效规则**：
  - 窄化栈（`NarrowingScope`）挂在 `LocalManager` 上，支持嵌套进出。
  - 若分支内存在对 `x` 的 `SetStatement` 重新赋值，立即从当前窄化栈移除 `x`（或更新为新赋值类型）。
  - 若 `x` 被闭包捕获且在闭包内有写入（可复用现有 `ClosureCaptureAnalyzer`），禁止对该变量启用窄化。
- **IL 发射配合**：
  - 当 `x` 的物理槽位类型为 `object`（联合/可空承载）而当前窄化类型为具体类型 `T` 时：
    - 在 `LoadIlValue` 读取 `x` 时，自动补发 `unbox.any T`（值类型）或 `castclass T`（引用类型），使分支内的运算与方法调用直接以强类型 `T` 走静态分派。

---

## 5. 备选方案与取舍

| 议题 | 备选方案 | 选定方案与理由 |
|---|---|---|
| 调用处多态冲突 | A. 自动隐式单态化生成多个特化方法<br>B. 合并公共类型，冲突回退 `object` | 选 **B**。自动单态化会导致编译产物膨胀与递归收敛复杂化；需要零装箱多态时语言已有显式泛型 `func f<T>`。 |
| 静态类型 IR 改造方式 | A. 一次性把 `TypeInferenceVisitor` 返回值从 `System.Type` 全量改为 `ITypeInfo`<br>B. M1/M2 保持 `System.Type` 快速止损，M3 并行引入 `LogicalVarTypes` + `ClrTypeLowering` | 选 **B**。`TypeInferenceVisitor` 在 40+ 处 IL 代码生成中被直接调用，一次性替换风险极高；渐进并行可在 M1/M2 先交付 80% 实用价值，再平滑过渡到 M3。 |
| 控制流分析粒度 | A. 构建完整 SSA / 基本块 CFG<br>B. 结构化 AST 路径分析（环境克隆 + Join） | 选 **B**。Old8Lang 无 `goto`，控制流完全结构化（`if`/`while`/`for`/`match`/`try`），结构化分析实现成本低、易于维护且足够覆盖缩窄与 Join。 |
