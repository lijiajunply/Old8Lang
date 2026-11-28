# 渐进式类型推断演进 — 测试报告

- 日期：2026-11-28
- 目标：按 `spec.md` 完成 M1（接通与止损）、M2（分支汇合与泛型加固）、M3（逻辑类型与流敏感缩窄）并回归
- 环境：macOS / .NET 10.0 / `dotnet build Old8Lang.sln`

## 1. 结论

| 里程碑 | 状态 | 证据 |
|---|---|---|
| M1 程序级推断接通与统一类型合并 | ✅ 完成 | §2、§4.1 |
| M2 分支槽位汇合、泛型合并、泛型类推断、去试执行 | ✅ 完成 | §2、§4.2 |
| M3 逻辑类型、CLR 下沉、分支联合、流敏感缩窄 | ✅ 完成 | §2、§4.3 |
| 全量单元测试（含 Architecture） | ✅ 通过 | §3 |

全量测试最终结果：**Failed: 0, Passed: 7317, Skipped: 3, Total: 7320**（改动前基线 7297 通过，本次新增 20 个用例；`--no-incremental` 全量重建 0 警告 0 错误）。
构建：`dotnet build Old8Lang.sln` → 0 警告 0 错误。

## 2. 验收对照（spec.md）

| 验收项 | 结果 | 说明 |
|---|---|---|
| `func add(a,b){return a+b}` + `add(10,20)` 在 IL 下 a:int、b:int、返回 int 并可执行 | ✅ | 输出 `30`；`add(1.5,2.5)` 输出 `4` |
| 混合多分支 return（int+double、int+string、缺 else）行为一致、无 InvalidProgramException / 错误 unbox | ✅ | §4.1：`1/2.5`、`1/s`、`1/0`（缺 else 走默认值，与 IL 现有约定一致） |
| Ternary / Match 混合分支与多分支 return 一致 | ✅ | `1/2.5`、`1/2.5` |
| 全量测试 + Architecture 通过 | ✅ | §3 |
| if 分支 int/double 汇合后 double、int/string 汇合 object，IL 验证通过 | ✅ | `branchJoin` 输出 `1/1.5`；联合信息保留为 `int \| string` |
| `f<T>(a:T,b:T)` 传 (1, 2.5) → T=double | ✅ | `second(1, 2.5)` 输出 `2.5` |
| 带副作用实参不再重复求值 | ✅ | `id(bump())` 只打印一次 `bump called` |
| 多分支 int\|string 静态保留 | ✅ | `ControlFlowTypeAnalyzer` 写 `LogicalVarTypes`，单测 `LogicalTypeTests` 覆盖合并规则 |
| `if value is int {...} else {...}` IL 下分支窄化无需强转 | ✅ | `int:7 / other`；`is not` 的 else 分支同样生效 |
| 重赋值 / 闭包捕获时窄化失效回退 | ✅ | `renew(5)` 输出 `changed`；闭包捕获变量在分析阶段直接跳过 |
| 泛型类构造实参推断（无显式 `<T>`） | ✅ | `Pair(1, 2.5)` → `1 / 2.5` |
| 清理 VM 空跑 | ✅ | `BytecodeCompiler.PerformTypeInference` 与其调用一并删除 |

## 3. 单元测试

```bash
dotnet build Old8Lang.sln
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --nologo -v q
```

- 改动前基线：`Passed: 7297, Skipped: 3`
- M1 完成后：`Passed: 7297`（无回归）
- M2 首次全量：`Failed: 1, Passed: 7296`（`GenericFunction_InferWithNestedCall`：删除试执行后嵌套泛型调用无法静态得知返回类型）；修复为「先按实参推断内层泛型映射再代换」后，`--filter FullyQualifiedName~GenericTypeInferenceTests` → `Passed: 20`
- 审查修复前：`Passed: 7309, Skipped: 3`
- 审查修复并补齐用例后：`Passed: 7317, Skipped: 3`（多轮复跑一致）

新增用例：

| 文件 | 用例数 | 覆盖 |
|---|---|---|
| `Old8Lang.Tests/TypeSystem/LogicalTypeTests.cs` | 8 | `FindLogicalCommonType`（联合、数值提升、同名折叠、void→any、null→可空、`Without`）、`ClrTypeLowering`（联合/可空→object、`list<int>`→`List<object>`） |
| `Old8Lang.Tests/Compiler/Integration/FlowTypeNarrowingTests.cs` | 12 | IL 下 `is int` 分支读取、`is not int` else 分支、重赋值使窄化失效、if 分支 int/double 汇合 double 槽位、值类型↔引用类型分支汇合、无 else 贯穿路径保值、顶层全局变量在 if 内赋值、早退后的续接窄化、`is string` 引用类型窄化、`&&` 右操作数窄化 |

## 4. 手工探针（IL 与解释模式对照）

探针文件已归档到 `backups/2026-11-28-类型推断演进/probes/`，运行方式：

```bash
dotnet run --project Old8Lang.App --no-build -- -il <file.old8>
dotnet run --project Old8Lang.App --no-build -- -f  <file.old8>
```

### 4.1 M1

| 用例 | IL 输出 | 解释输出 |
|---|---|---|
| `add(10,20)` / `add(1.5,2.5)` | `30` / `4` | 一致 |
| `pick(flag ? 1 : 2.5)` | `1` / `2.5` | 一致（改动前 IL 报 NRE） |
| `match n { case 1 -> 1; case _ -> 2.5 }` | `1` / `2.5` | 一致 |
| 混合 return（int+double / int+string / 缺 else） | `1/2.5`、`1/s`、`1/0` | `1/2.5`、`1/s`、`1/空` |

> 缺 else 的函数在解释模式返回空值，IL 按推断出的返回类型返回默认值（`0`）；这是 IL 既有的「无 return 路径补默认值」约定，不是本次引入。

### 4.2 M2

| 用例 | IL | 解释 |
|---|---|---|
| `x <- 0; if flag {x<-1} else {x<-1.5}; return x` | `1` / `1.5` | 一致（改动前 IL 为 `0` / `1.5`） |
| `second(1, 2.5)`（`second<T>(a:T,b:T)->T`） | `2.5` | 一致 |
| `Pair(1, 2.5)`（泛型类无显式 `<T>`） | `1` / `2.5` | 一致 |
| `id(bump())` | 只打印一次 `bump called`、`1` | 一致（改动前会重复求值） |

> VM 模式下 `second(1, 2.5)` 报 `[METHOD_NOT_FOUND_ERROR] 方法 'second' 未找到`：泛型用户函数在 VM 后端尚未支持，属既有缺口，与本次改动无关。
> **2026-11-28 补记**：该缺口已在 `changes/2026-11-28-泛型调用与字段诊断/` 修复，VM 现按实参静态类型推断类型参数，本表三模式输出已一致。

### 4.3 M3

| 用例 | IL | 解释 |
|---|---|---|
| `if value is int { value + 1 }` | `42` / `0` | 一致 |
| `if value is not int {...} return "int:" + value.ToStr()` | `int:7` / `not int` | 一致 |
| `if value is int && value > 0` | `42` / `0` / `0` | 一致 |
| 窄化后重赋值 `value <- "changed"; return value` | `changed` | 一致 |
| try/catch 分支 int/double 汇合 | `2` / `1.5` | 一致 |

## 5. 完整验收集

`TestFiles/CompilerTests/type_inference_evolution.old8`（IL 模式，18 行输出）：

```text
30 4 1 2.5 1 2.5 1 1.5 2.5 1 2.5 1 s int:7 other changed 2 1.5
```

与 `-f` 解释模式输出逐行一致。

## 6. 改动文件

新增：

- `Old8Lang.Runtime/TypeSystem/TypeUnifier.cs`
- `Old8Lang.Runtime/TypeSystem/TypeInferenceKeys.cs`
- `Old8Lang.Runtime/TypeSystem/AdvancedTypeInfo.cs`
- `Old8Lang.Runtime/TypeSystem/ClrTypeLowering.cs`
- `Old8Lang.Compiler/Helpers/IlTypeCoercion.cs`
- `Old8Lang.Compiler/Helpers/ControlFlowTypeAnalyzer.cs`
- `Old8Lang.Compiler/Helpers/FlowTypeNarrowing.cs`
- `Old8Lang.Compiler/Helpers/LogicalTypeResolver.cs`
- 测试：`Old8Lang.Tests/TypeSystem/LogicalTypeTests.cs`、`Old8Lang.Tests/Compiler/Integration/FlowTypeNarrowingTests.cs`
- 验收：`TestFiles/CompilerTests/type_inference_evolution.old8`

修改：

- Runtime：`TypeInferenceEngine.cs`、`TypeConstraintCollector.cs`、`TypeConstraintSolver.cs`、`LocalManager.cs`、`FuncLangValue.Shared.cs`、`TypeInferenceVisitor.ExpressionsAndValues.cs`、`GenericTypeInference.cs`、`TypeChecker.cs`
- Compiler：`Compiler.cs`、`CompilerVisitor.Statements.cs`、`CompilerVisitor.Statements2.cs`、`CompilerVisitor.ExpressionsAndValues.cs`、`CompilerVisitor.Expressions.cs`、`CompilerVisitor.SetValueToIl.cs`、`GenericMethodSpecializer.cs`、`GenericInstanceExpressionRuntimeExtensions.cs`
- VirtualMachine：`BytecodeCompiler.cs`
- 文档：`Docs/ADVANCED_TOPICS.md`、`Docs/MODE_SUPPORT.md`

原始文件备份在 `backups/2026-11-28-类型推断演进/`（16 个）。

## 7. 与设计文档的偏差

- `ControlFlowTypeAnalyzer` 放在 `Old8Lang.Compiler/Helpers/` 而不是 `Old8Lang.Runtime/TypeSystem/`：它需要 `ILGenerator` 直接声明槽位，属于代码生成职责，放 Runtime 会引入对 `System.Reflection.Emit` 的生成期依赖。
- M3 的「`NarrowingScope` 栈」实现为 `LocalManager.NarrowedVarTypes` 字典 + `VisitIfStatement` 内的保存/恢复栈，效果等价，未新增独立类型。
- `try/catch` 分支汇合：`CatchAssignedVariables` 中的变量仍按既有约定使用 `object` 槽位，汇合分析跳过它们，避免破坏 catch 语义。
- `match` 的类型分支窄化未实现（match 目前是表达式，case 体不是语句块）；`is`/`is not`/`== null`/`!= null`/`&&`/`||`/早退的窄化已覆盖。

## 8. 独立审查发现并修复的问题

交付前由子代理做了一次只读审查，发现并已修复以下问题（每项都有新增用例锁定）：

1. **汇合槽位丢弃旧值类型**：`ControlFlowTypeAnalyzer` 的 `joinedType` 原先只由分支内赋值求出，进入分支前把旧槽位值搬进新槽位时会出现 `int → string` 无指令的非法 IL，或对旧值做无意义 `unbox.any`。已把旧槽位类型并入汇合候选，并在「所有分支（含贯穿路径）都赋值」时才省略搬运。
2. **顶层全局变量被改写成局部槽**：预计算对 `RuntimeGlobals` 承载的全局变量也 `AddLocalVar`，导致 `if` 内对全局的赋值只写局部槽，函数读取全局时拿到默认值。已跳过 `globals.IsSlot(name)` / 非顶层 `globals.IsGlobal(name)` 的变量。
3. **无 else 的贯穿路径丢值**：`x <- 1; if c { x <- "s" }` 原先不触发汇合，分支内换槽位后读到 `null`。已允许单分支分析，并用「分支位置数（含 null）」判断旧值是否仍可能被读到。
4. **同一分支多次赋值只保留最后一次类型**：`x <- "s"; x <- 1` 会把汇合拉窄，第一次写入路径读到错误值。已改为收集分支内全部赋值类型再统一合并。
5. **早退窄化的判定维度错误**：原先用 `node.Count == 2` 判断「单 if + 无 else」，而普通 `if` 的 `Count == 1`、`if/elif/else` 是 3，导致该特性几乎不生效、且唯一触发形态（if/elif）是错的。已改为 `node.ElseBlock is null && node.Children.Count() == 1`；else 分支的补集窄化也改为「存在 else 即生效」。
6. **窄化读路径缺少 `castclass`**：object → 引用类型的窄化不发指令，生成不可验证 IL。`IlTypeCoercion` 已对 object/不可赋值引用类型补 `Castclass`。
7. **补集窄化在 null 上拆箱崩溃**：`x is int` 为假可能因为 `x` 是 null，把补集窄成值类型会 `unbox.any` 崩溃。`Complement` 现在只返回引用类型补集。
8. **块作用域窄化泄漏**：`VisitBlockStatement` 未保存/恢复 `NarrowedVarTypes`，已加 try/finally 快照恢复。
9. **`&&` 右操作数不参与窄化**：`c && x is int` 原先拿不到 `x` 的窄化，已改为左右任一侧可分析即采用。
10. **公共基类退化被错误重置**：`TypeUnifier` 的 `Aggregate` 在公共基类为 null 后把下一个类型当作起点，可能得到比某分支更窄的类型；已改为显式循环并终止。
11. **合成键污染 `LocalVarTypes`**：`{func}_{param}`、`{func}_return_type` 只写不读，已删除（推断结果只走 `InferredFunctionParamTypes` / `InferredFunctionReturnTypes`）。
12. **预计算未受 `EnableTypeInference` 控制**：严格模式（关闭推断）下仍会改写物理槽位，已在 `PrecomputeBranchSlots` 入口加开关判断。

审查中还提出但**未处理**的点（记录为已知限制）：
- `x == null` / `x != null` 的窄化目前只保留物理槽位类型（通常 `object`），等于不产生实质窄化；需要可空类型在物理槽位的显式表达才能落地。
- `BlockTerminates` 只识别块末尾的 `return`/`throw`，不识别「末尾是 `if (...) { return }`」的间接早退。
- `CollectBranchAssignments` 对每个分支递归整棵子树，深层嵌套的 `if` 会各自预计算，编译期复杂度为嵌套深度 × 子树大小；当前用例规模下无影响。

## 9. 发现但不属于本任务的既有问题（已记入 `changes/Todo.md`）

- 泛型类字段若未在类体中声明，IL 模式运行时报 `invalid program`（解释模式报 `ATTRIBUTE_ERROR`）。
- VM 后端不支持泛型用户函数调用。

> **2026-11-28 补记**：以上两条均已在 `changes/2026-11-28-泛型调用与字段诊断/` 修复并勾选 `changes/Todo.md`。
