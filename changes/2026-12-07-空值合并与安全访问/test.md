# 空值合并与安全成员访问：测试计划与记录

## 当前状态

2026-12-07：P0 为静态审计（未运行测试）；P1 `??` 与 P2 `?.` 均已完成语法 → 解释 → IL → VM 四级实测并通过。P2 记录见下，P3 回归记录在文末随实测补充。审核发现的 IL 异步降级缺陷（`??` / `?.` 右侧 await 提前执行）已修复并补充 11 组回归用例，记录见文末。复审发现的接收者快照缺陷（纯标识符在右侧 await 期间被改写后二次读取）已修复并补充 4 组回归与 xUnit 用例，记录见文末「接收者快照修复」小节。

## 测试计划

| 范围 | 用例 |
|---|---|
| 词法和解析 | `??`、`?.` 与三元、可空类型、成员访问相邻；优先级、结合性、括号、非法目标及源位置 |
| `??` | null 与非 null、false/零/空字符串、左右求值次数、短路副作用与异常、嵌套、混合类型及既有行为兼容 |
| `?.` | 接收者 null 与非 null、一次求值、属性与方法、参数短路、缺失成员和方法异常、逐段安全访问与普通访问、void 决策 |
| 组合与后端 | `?.` 与 `??` 组合；IL 可空及分支栈类型；VM 栈平衡、必要的序列化/调试路径；异步与闭包中的副作用 |

每项新语法按语法 → 解释 → IL → VM 逐级执行，前一级失败不进入下一级；测试文件分别放在 SyntaxTests、InterpreterTests、CompilerTests、VirtualMachine。`.old8` 使用 `//` 与 `PrintLine`，预期失败文件最后一行写 `error`。记录命令、实际结果、失败及结论，并运行与改动相称的 xUnit、构建及架构检查。

## P1 `??` 实施与实测（2026-12-07）

### 实施摘要

| 环节 | 改动 |
|---|---|
| 解析 | `ExpressionParser.ParseNullishCoalescing` 右侧改为 `ParseBoolOpera()`，`a ?? b && c` = `a ?? (b && c)`；保留左结合 |
| 解释器 | `VisitOperation` 在求值左侧后立即处理 `??`：左侧 `NullLangValue` 或 CLR `null` 才求值右侧；删除原先右侧求值后的重复分支 |
| 类型规则 | 新增 `Old8Lang.Runtime/TypeSystem/NullishCoalescingTypeRules.cs`：结果类型规则 + 按物理槽位推导有效操作数类型（`int?` 注解被擦为 object 槽位时不走“非可空值类型右侧不可达”捷径），类型推断与 IL 发射共用 |
| IL | `NullishCoalescingILHelper`：非可空值类型只发射左侧；`Nullable<T>` 先装箱再 `ldnull+ceq` 判空；右分支按结果类型装箱/转换；void 操作数报编译错误（不能 box void）；判空不触发相等重载 |
| VM | 新增 `OpCode.IsNull = 0xF5` 与执行分支（`VmValue.IsNull || AsObject is NullLangValue`，不经过 `Equal`/`_eq`）；`BytecodeVisitor.VisitOperation` 以 `Dup/IsNull/JumpIfTrue/Pop/右侧` 发射，左侧只求值一次、右侧短路 |

### 实测命令与结果

| 级别 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build Old8Lang.sln` | 通过，0 error（6 个既有 VSTHRD 警告） |
| 语法 | `dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/nullish_coalescing_syntax.old8` | exit 0 |
| 解释 | `dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/nullish_coalescing_semantics.old8` | exit 0，输出 `nullish coalescing interpreter tests passed` |
| IL | `dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/nullish_coalescing_il.old8` | exit 0，输出 `nullish coalescing IL tests passed` |
| VM | `dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/nullish_coalescing_vm.old8` | exit 0，输出 `nullish coalescing VM tests passed` |

覆盖点：null 才回退（`false`/`0`/`""`/`0.0` 不回退）；左侧只求值一次；右侧在 null 时只求值一次；左侧非 null 时右侧不求值（除零函数未执行）；链式 `a ?? b ?? c`；`??` 与 `&&` 优先级；与三元组合；混合类型（int/string/list）；`int?` 注解局部变量的 null 与有值两条路径。

### 实测中发现、与本任务无关的既有 IL 缺陷（已记入 `changes/Todo.md`）

1. IL 下 `int?` 形参/返回值被擦成非可空 `int`，传 null 运行期 NRE；不含 `??` 的 `func idv(v: int?) -> int? { return v }; idv(null)` 即可复现。P1 的 IL 用例改用可空局部变量覆盖两条路径。
2. IL 下函数局部变量与顶层 `int?` 变量同名时，顶层写 null 崩溃：`func explode() -> int { x <- 1 / 0; return x }; x:int? <- null` 即可复现（全局分析按名字把顶层 `x` 定为 int 字段）。P1 测试把函数内局部改名为 `tmp` 隔离该缺陷。

## P2 `?.` 实施与实测（2026-12-07）

### 实施摘要

| 环节 | 改动 |
|---|---|
| 词法 | 新增 `LangTokenType.QuestionDot`；`?` 后紧跟 `.` 产出 `?.` 单 token（先判 `??` 再判 `?.`），不影响 `x ? a : b` 三元 |
| 解析 | `ExpressionParser.ParseDotExpr` 循环接受 `Dot`/`QuestionDot`，`Operation.Opera` 记录实际 token；`_` 成员名照旧拒绝；`StatementParser.Main` 的独立调用语句识别 `Operation { Opera: Dot or QuestionDot, Right: CallExpression }` |
| 解释器 | `VisitOperation` 中 `Dot or QuestionDot` 共用普通点访问路径；`QuestionDot` 在求值左侧后若为 CLR `null` 或 `NullLangValue` 立即返回 `NullLangValue`，不触碰右侧实参；非空时行为与 `.` 完全一致 |
| 类型规则 | 新增 `Old8Lang.Runtime/TypeSystem/SafeMemberAccessTypeRules.cs`：void 保持 void；值类型成员结果装箱为 `object`；引用类型保持原类型。`TypeInferenceVisitor.VisitOperation` 复用 `NullishCoalescingTypeRules.ComputeEffectiveOperandType` 处理 `int?` 槽位，再按普通 Dot 推断成员类型后套用共享规则 |
| IL | 新增 `Old8Lang.Compiler/OperationHelpers/SafeMemberAccessILHelper.cs`：非可空值类型接收者走直接点访问；其余接收者存入临时局部（`__o8_safe_recv_N`），`ldloc + brfalse` 判空，空分支 `ldnull`，非空分支用合成 `LangId(tempName)` 复用 `DotOperatorILHelper.GenerateDotOperator`；成员结果按共享规则归一化（值类型 `box` 成 `object`，void 保持 void 并非空分支不压栈）。`CompilerVisitor.EmitOperationOutputType` 接入 `QuestionDot` 分支；`AsyncExpressionAwaitLowerer` 的 LHS 调用识别同步扩展到 `QuestionDot` |
| VM | `BytecodeVisitor.VisitOperation` 对 `QuestionDot` 发射 `左侧 / Dup / IsNull / JumpIfFalse 非空 / Pop / LoadNull / Jump 结束 / 非空: EmitDotAccessBody / 结束`；判空用 `OpCode.IsNull`（语言 null 身份，不触发 `_eq`）；`EmitDotAccessBody` 抽出原 Dot 发射逻辑（实例成员、方法调用、静态类访问、super 等） |
| 调试器 | `DebugExpressionEvaluator` 新增 `QuestionDot` 求值：接收者为 null 时直接返回 null 且不求值实参；`EvaluateFunctionCall` 对 `Operation { Opera: QuestionDot }` 的被调表达式做同样的空短路 |
| 编辑器 | LSP `SemanticAnalyzer`、`SemanticTokensHandler`、`TypeResolver` 的 Dot 分支同步接受 `QuestionDot`，不影响既有 `.` 的分类与签名解析 |

### 实测命令与结果

| 级别 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build Old8Lang.sln` | 通过，0 error |
| 语法（正例） | `dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/safe_member_access_syntax.old8` | exit 0 |
| 语法（负例） | `dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/safe_member_access_underscore_error.old8` | exit 1，末行 `error` 标记，按预期报 `SyntaxError`（`?.` 后不能是 `_`） |
| 解释 | `dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/safe_member_access_semantics.old8` | exit 0，输出 `safe member access interpreter tests passed` |
| IL | `dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/safe_member_access_il.old8` | exit 0，输出 `safe member access IL tests passed` |
| VM | `dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/safe_member_access_vm.old8` | exit 0，输出 `safe member access VM tests passed` |
| 异步（解释） | `dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/safe_member_access_async.old8` | exit 0，输出 `safe member access async tests passed` |
| 异步（IL 状态机） | `dotnet run --project Old8Lang.App -- -il TestFiles/InterpreterTests/safe_member_access_async.old8` | exit 0，输出 `safe member access async tests passed` |

覆盖点：

- 接收者为 null：属性读取得 null，方法不调用；非空：属性/方法/带参方法正常。
- 接收者只求值一次（`getTarget()` 侧计数）。
- 实参短路：null 接收者时 `bump()` 未被调用（`argCount` 为 0）。
- void 方法 `?.` 调用：语句形式可用，副作用按预期发生（`voidLog`）。
- 只保护一次访问：`holder?.inner.name` 在 `holder.inner` 为 null 时抛错（`thrown` 为 true）；逐级 `?.` 不抛错。
- 缺失成员：解释器与 VM 运行期报错（`missingThrown`）；IL 在编译期由既有 Dot 逻辑报「类型 User 没有属性 nope」，与普通 `.` 行为一致。
- `?.` 与 `??` 组合、三元组合、`int?` 注解变量 `w?.ToStr() ?? "none"` 的 null 与有值路径。
- 异步函数中 `candidate?.greet(await doublePre("pre"))`：null 接收者时 `await` 实参不执行，非空时正确返回。

### 测试中发现的既有缺陷（已记入 `changes/Todo.md`，与本任务无关）

- 解释模式异步函数形参绑定进定义作用域，形参与外层同名变量共享绑定：`async func plainDot(u) { Sleep(1); return u.greet("hi ") }; await plainDot(null)` 之后外层 `u` 变为 null（纯 `.` 即可复现，不含 `?.`）。异步用例已把形参改名为 `candidate` 隔离该缺陷，覆盖点未删减。

## P3 回归与文档同步（2026-12-07）

### 回归

| 范围 | 命令 | 结果 |
|---|---|---|
| 最终构建 | `dotnet build Old8Lang.sln` | 通过：0 warning / 0 error（增量） |
| 默认 xUnit | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` | 通过：7728 passed / 0 failed / 3 skipped（含新增的 2 条 `?.` 用例） |
| 架构边界 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 通过：73/73 |
| 新增 xUnit | `dotnet test ... --filter "FullyQualifiedName~DebugExpressionEvaluatorTests\|FullyQualifiedName~SemanticAnalyzerTests"` | 通过：40/40（含新增 `?.` 调试求值用例与语义分析无假阳性用例） |
| 语法脚本 | `cd TestFiles && ./run_syntax_tests.sh --no-build` | 通过：107/107（含 `nullish_coalescing_syntax`、`safe_member_access_syntax`、`safe_member_access_underscore_error` 预期失败） |
| 解释脚本 | `./run_interpreter_tests.sh --no-build` | 通过：234/234（含 `nullish_coalescing_semantics`、`safe_member_access_semantics`、`safe_member_access_async`） |
| IL 脚本 | `./run_compiler_tests.sh --no-build` | 通过：202/202（含 `nullish_coalescing_il`、`safe_member_access_il`） |
| VM 脚本 | `./run_vm_tests.sh --no-build` | 通过：125/125（含 `nullish_coalescing_vm`、`safe_member_access_vm`） |

### 文档同步

- `Docs/Old8Lang.ebnf`：`??` 链改为 `( ... )*`（左结合）；`memberAccessExpression` 接受 `?.`。
- `Docs/Old8Lang_Grammar.md`：优先级表加入 `a?.member`；成员访问一节补充 `?.` 语义与边界。
- `Docs/MODE_SUPPORT.md`：新增 `?.` 与 `??` 两行（三模式 ✅）及 2026-12-07 复核条目。
- `Docs/CHANGELOG.md`：新增 2026-12-07（空值合并与安全成员访问）语法条目。

## 审核缺陷修复：`??` / `?.` 右侧 await 的短路（2026-12-07）

### 缺陷与根因

审核用例 `TestFiles/{SyntaxTests,InterpreterTests,CompilerTests}/review_nullish_async.old8` 中
`async func run() { x <- 1 ?? await side(); return x }`，解释模式只输出 `1`，IL 模式先输出 `SIDE` 再输出 `1`。

根因在 `Old8Lang.Compiler/AsyncGeneration/AsyncExpressionAwaitLowerer.cs` 的 `LowerOperation`：
通用二元运算符分支把右侧表达式里的 `await` 无条件提升为前缀语句（`<>__async_tmp_N <- await ...`），
等价于把 `1 ?? await side()` 改写成 `tmp <- await side(); 1 ?? tmp`，左侧非 null 时右侧副作用仍执行。
`?.` 同步审计发现同类问题：接收者为 null 时，方法实参里的多个 `await` 也在 IL 中提前执行。

### 修复设计

- 新增仅由降级器生成、分词器永不产出的内部运算符 `LangTokenType.NullIdentityCheck`
  （一元 `Operation(null, NullIdentityCheck, operand)`，复用既有 `VisitOperation`，不新增 AST 节点与 Visitor 方法）。
- 判空走语言 null 身份，不触发用户 `_eq`：解释器把 CLR `null` 与 `NullLangValue` 视为 null；
  IL 由 `NullIdentityCheckILHelper` 处理（非可空值类型直接为 false，`Nullable<T>` 装箱后 `ldnull+ceq`）；
  VM 发射专用 `OpCode.IsNull`；类型推断返回 `bool`。
- `??`：当右侧含 `await` 时，左侧先降级并（必要时）存入临时变量；右侧的降级语句放进
  `if (NullIdentityCheck(left)) { ... }` 分支，最终返回 `left ?? right`。左侧只求值一次，右侧 await 仅在 null 时执行。
- `?.`：右侧（方法实参）含 `await` 时，接收者先降级并存入临时变量；右侧降级语句放进
  `if (NullIdentityCheck(recv)) {} else { ... }`，最终返回 `recv?.method(...)`。null 接收者时实参中的 await 与普通实参均不执行。

### 新增回归用例

`TestFiles/{SyntaxTests,InterpreterTests,CompilerTests,VirtualMachine}/async_await_short_circuit.old8`（四份同内容），共 11 组：

1. `1 ?? await boom()`：左侧非 null，右侧含除零的 await 完全不执行；
2. 左侧 null 时右侧 `await step` 执行一次；
3. 左侧函数调用只求值一次；
4. 右侧嵌套 await `(await step(1,"A")) + (await step(2,"B"))` 按序各执行一次；
5. `(await step(3,"L")) ?? await boom()`：左侧 await 非 null，右侧不执行；
6. `(await nullStep(4,"L2")) ?? await step(5,"R2")`：左侧 await 为 null，右侧执行；
7. `candidate?.greet(await step(6,"a"), await step(7,"b"))` null 接收者：两个 await 实参都不执行；
8. 非 null 接收者：实参按序各执行一次，结果 `"ab"`；
9. `makeUser()?.one(await step(8,"c"))`：接收者只求值一次；
10. 普通实参 `tick(9)` 与 await 实参混合：null 接收者两者都不执行，非 null 按序执行；
11. `candidate?.one(await echo(await step(11,"x")))`：实参内嵌套 await 同样受短路保护。

用例通过全局数组计数器断言执行次数与顺序。注意 `await` 的优先级低于二元运算符（操作数取整个表达式），
所以对「`await` 作为 `??` 左侧或 `+` 的操作数」的写法必须用括号把 `await` 限定在调用上。
另在 `Old8Lang.Tests/Compiler/Async/AwaitTests.cs` 增加 xUnit
`NullishCoalescingAndSafeAccess_WithAwait_ShortCircuitRightSide`，覆盖 `1 ?? await boom()` 与
null 接收者 `?.` 实参 await 不执行两条路径。

### 实测命令与结果

| 级别 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build Old8Lang.sln` | 通过：0 warning / 0 error |
| 语法 | `dotnet Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -s TestFiles/SyntaxTests/async_await_short_circuit.old8` | 通过，AST 正常解析 |
| 解释 | `... -f TestFiles/InterpreterTests/async_await_short_circuit.old8` | 通过，输出 `async await short-circuit tests passed` |
| IL | `... -il TestFiles/CompilerTests/async_await_short_circuit.old8` | 通过，输出同上 |
| VM | `... -vm TestFiles/VirtualMachine/async_await_short_circuit.old8` | 通过，输出同上 |
| 审核复现（解释） | `... -f TestFiles/InterpreterTests/review_nullish_async.old8` | 仅输出 `1` |
| 审核复现（IL） | `... -il TestFiles/CompilerTests/review_nullish_async.old8` | 仅输出 `1`，无 `SIDE` |
| 审核复现（VM） | `... -vm TestFiles/CompilerTests/review_nullish_async.old8` | 仅输出 `1` |

### 回归

| 范围 | 命令 | 结果 |
|---|---|---|
| 语法脚本 | `cd TestFiles && ./run_syntax_tests.sh --no-build` | 通过：109/109 |
| 解释脚本 | `./run_interpreter_tests.sh --no-build` | 通过：236/236 |
| IL 脚本 | `./run_compiler_tests.sh --no-build` | 通过：204/204 |
| VM 脚本 | `./run_vm_tests.sh --no-build` | 通过：126/126 |
| 默认 xUnit | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` | 通过：7729 passed / 0 failed / 3 skipped（新增 `AwaitTests.NullishCoalescingAndSafeAccess_WithAwait_ShortCircuitRightSide`） |

审计结论：修复前 `?.` 多 await 实参在 IL 中确实提前执行（探针空接收者仍打印两个实参副作用）；
修复后与解释器/VM 一致（空接收者仅输出结果，非空按序执行一次）。
测试中观察到的带可空类型注解的异步形参传 null 失败属既有 annotation 擦除问题，与本修复无关，已记入 `changes/Todo.md`。

## 接收者快照修复：`??` / `?.` 左侧标识符在右侧含 `await` 时不得二次读取（2026-12-07 复审）

### 审核发现

`AsyncExpressionAwaitLowerer.LowerOperation` 对 `??` 左侧与 `?.` 接收者使用 `IsPureIdentifier` 判断是否存入临时变量，
纯标识符被视为「可安全重复求值」而跳过快照。但右侧含 `await` 时，await 期间（或实参求值期间）同一绑定可能被改写，
最终 `??` / `?.` 会再次读取该绑定，违反「左侧/接收者只求值一次」及方法调用接收者先于实参定序的语义。

### 复现（修复前）

- `g <- null; async func setG() { g <- "changed"; return "fallback" }`；函数内 `return g ?? await setG()`：
  解释器/VM 返回 `"fallback"`，IL 返回 `"changed"`（最终 `??` 二次读取已被改写的 `g`）。
- `target <- User(); async func wipeTarget(tag) { target <- null; return tag }`；`target?.greet(await wipeTarget("!"))`：
  解释器/VM 返回 `"user!"`，IL 因接收者被清空而返回 null（并丢失调用）。

### 修复设计

两条分支在「右侧含 `await`」时对纯标识符也保存值快照：

- `??`：`LowerExpression(op.Left, prefix, hoistDirectAwait: true)` 后，只要 `op.Left is LangId`
  （或降级结果不是纯标识符）就 `HoistToTemp`；随后右侧降级语句放入 `if (NullIdentityCheck(snapshot))` 分支，
  最终 `??` 使用快照而非原标识符。
- `?.` / `.` 分支：右侧含 `await` 且 `op.Opera == QuestionDot`、`op.Left is LangId` 时同样 `HoistToTemp`；
  空接收者分支与右侧实参降级保持原短路结构，最终 `?.` 使用快照。
- 普通 `.` 的标识符接收者不做快照：`.` 的左侧可能是类名/模块名（不是可读取的变量），
  提升会改变静态访问语义；本次按审核范围只修 `??` 与 `?.`。

### 新增回归

`TestFiles/{SyntaxTests,InterpreterTests,CompilerTests,VirtualMachine}/async_await_snapshot.old8`（四份同内容），共 4 组：

1. 全局 `g` 初值 null，`g ?? await setG()` 中 `setG` 把 `g` 改为非 null：结果仍取右侧 `"fallback"`，且 `g` 为 `"changed"`；
2. 左侧 `keep` 非 null 时右侧含除零的 `await explode()` 完全不执行；
3. `target?.greet(await wipeTarget("!"))`：实参 await 清空 `target`，调用仍使用原接收者，结果 `"user!"`，随后 `target` 为 null；
4. `target2?.greet(await wipeTarget2("?")) ?? "none"`：`?.` 接收者快照与 `??` 左侧单次求值组合，结果 `"user?"`。

xUnit 侧在 `Old8Lang.Tests/Compiler/Async/AwaitTests.cs` 增加
`AwaitLowering_SnapshotsIdentifierBeforeRightSideMutatesIt`，覆盖 `??` 全局快照与 `?.` 接收者快照两条路径。

### 实测命令与结果

| 级别 | 命令 | 结果 |
|---|---|---|
| 语法 | `Old8Lang.App -s TestFiles/SyntaxTests/async_await_snapshot.old8` | 通过 |
| 解释 | `Old8Lang.App -f TestFiles/InterpreterTests/async_await_snapshot.old8` | 通过，输出 `async await snapshot tests passed` |
| IL | `Old8Lang.App -il TestFiles/CompilerTests/async_await_snapshot.old8` | 通过，输出同上 |
| VM | `Old8Lang.App -vm TestFiles/VirtualMachine/async_await_snapshot.old8` | 通过，输出同上 |
| 定向 xUnit | `dotnet test --filter "FullyQualifiedName~AwaitTests"` | 53/53 通过（含新增用例） |

### 回归

| 范围 | 命令 | 结果 |
|---|---|---|
| 语法脚本 | `cd TestFiles && ./run_syntax_tests.sh --no-build` | 通过：110/110 |
| 解释脚本 | `./run_interpreter_tests.sh --no-build` | 通过：237/237 |
| IL 脚本 | `./run_compiler_tests.sh --no-build` | 通过：205/205 |
| VM 脚本 | `./run_vm_tests.sh --no-build` | 通过：127/127 |
| 默认 xUnit | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` | 通过：7730 passed / 0 failed / 3 skipped（含新增 `AwaitLowering_SnapshotsIdentifierBeforeRightSideMutatesIt`） |

## 独立审核缺陷修复（2026-12-07，第三方审核）

审核结论：`?.` 的赋值目标校验、IL/VM 的 `this`/`super` 接收者路径、`del` 诊断与 LSP 覆盖存在实质缺陷。以下逐项复现、修复并按语法 → 解释 → IL → VM 验证。

### 1. `?.` 不能再作为赋值目标（含嵌套链）

- 复现：`b?.val <- 2` 修复前 `-s` 通过；解释与 IL 静默丢弃赋值；VM 抛 `NotSupportedException`。嵌套 `o.inner?.val <- 2` 同样。
- 修复：`StatementParser.Assignment` 在解析完赋值左侧后做链式检查 `FindQuestionDotInAssignmentTarget`（沿 `Operation.Dot`、`FunctionCallExpression`、`NestedIndexExpression`、`NestedSliceExpression`、`GenericInstanceExpression` 向下，不进入索引键与调用实参），命中即报 SyntaxError「安全成员访问 '?.' 不能作为赋值目标；它只用于读取，赋值请使用普通成员访问 '.'」，位置指向 `?.`。`ParserBase` 增加 protected `CreateSyntaxError(position, tokenValue, message)` 供解析器使用。
- LSP：`SemanticAnalyzer.AnalyzeLeftExpression` 对 `QuestionDot` 目标补同一诊断并跳过普通 Dot 成员检查。
- 验证：`safe_access_assignment_error.old8`、`safe_access_assignment_nested_error.old8` 在四模式目录均为负例（`-s`/`-f`/`-il`/`-vm` 全部 exit 1 并输出该消息）；索引键不受影响（`arr[b?.val] <- 9` 正例）。

### 2. IL `this?.greet()` 崩溃

- 复现：类方法内 `return this?.greet()`，IL 运行期在 `RuntimeTypeBuilder.GetMethods` 抛 `NotSupportedException`（TypeBuilder 未 `CreateType` 前走静态成员查找）。
- 修复：`SafeMemberAccessILHelper` 识别类环境内的 `this`/`super` 接收者，跳过临时快照直接复用 `DotOperatorILHelper.GenerateDotOperator`，保留其「类内 this 调用」与「super 父类非虚调用」专用路径。
- 验证：`safe_member_inheritance.old8` IL 输出 `BA`。

### 3. `super?.greet()` 在 IL/VM 命中子类 override

- 复现：`Dog.callParent()` 中 `return super?.speak()`，IL/VM 返回子类 `"B"`（应为父类 `"A"`）。
- 修复：VM `BytecodeVisitor` 的 `?.` 非空分支改为 `EmitDotAccessBody(dotRight, isSuperAccess)`，与普通 Dot 一样按 super 走父类非虚调用；IL 由第 2 项的直连 `.` 路径复用既有 super 分支。
- 验证：`safe_member_inheritance.old8` 四模式均输出 `BA`。

### 4. `del b?.x` 专用诊断

- 修复：`ParseDelStatement` 读取删除目标前遇到 `QuestionDot` 立即报「del 不支持安全成员访问 '?.' 作为删除目标」。
- 验证：`safe_access_del_error.old8` 四模式负例均 exit 1 且输出该消息。

### 5. `NullIdentityCheckILHelper` 防御 void

- 修复：降级操作数为 `void` 时不 `Pop`（调用不压栈），直接发射 `ldc.i4.0` 返回 `bool`。当前源码路径因 IL 异步函数返回 object 不触发，属防御性修正。

### 6. LSP 缺口

修复文件：

- `TypeResolver`：`??` 结果类型推断（左侧 null/空取右、右侧 null/空取左、同类型取该类型、否则 null）。
- `SemanticTokensHandler`：`??`（`?.` 已支持）计入 Operator。
- `SelectionRangeBuilder`：成员链延续接受 `QuestionDot`。
- `MemberChainAnalyzer`：以 `IsDotLike` 替代全部 `Dot` 判断（链分析、`FindDotAtPosition`、`ExtractChainTokens`、类型推断）。
- `SymbolFinder`、`WorkspaceIndex`：成员访问前驱接受 `QuestionDot`（定义跳转与引用）。
- `SymbolTableBuilder`：`?.` 方法调用登记调用点。
- `SignatureHelpHandler`、`InlayHintHandler`：`?.` 方法参与签名帮助、成员调用跳过内联提示。
- `InlineValuesHandler`：支持 `obj?.prop` 内联值。
- `SemanticAnalyzer`：见第 1 项。

新增 xUnit：

- `NullishSafeAccessLanguageSupportTests`：赋值目标诊断（直接/嵌套）、del 专用诊断、`u?.greet` 符号解析为 Method、`?.` 后成员补全、`??` 类型推断三态（null+int→int、int+int→int、string+int→null）。
- `SemanticTokensHandlerTests`：解码 `Data`，断言 `??`（行 1 列 14）与 `?.`（行 8 列 6）均为 Operator（索引 22）。

### 相关修复：IL 中 `arr[b?.val] <- 9` 索引写入

回归中发现：`?.` 值类型结果按 `object` 装箱，IL 数组/列表**写入**路径把装箱引用直接当原生索引（读取路径已有 `EmitIntIndex` 转换），运行期越界。`CompilerVisitor.Statements.cs` 的 `LangListItem` 非字典赋值改用 `EmitIntIndex`。`safe_access_index_key.old8` 解释/IL/VM 均通过（`-s` 解析同文件）。

### 新增回归文件（四模式同名同内容）

- `safe_member_inheritance.old8`：继承覆写 + `this?.`/`super?.`，断言 `"B"`/`"A"`，打印 `BA`。
- `safe_access_index_key.old8`：`arr[b?.val] <- 9` 读写。
- `safe_access_assignment_error.old8`、`safe_access_assignment_nested_error.old8`、`safe_access_del_error.old8`：负例，末行 `error`。

### 清理

`review_nullish_async.old8`（SyntaxTests/InterpreterTests/CompilerTests 三份）已删除：覆盖点由 `async_await_short_circuit.old8`（11 组）与 `async_await_snapshot.old8`（4 组）完整取代。

### VM 字节码序列化回归（xUnit）

`BytecodePersistenceTests.IsNullInstruction_RoundTripsThroughDiskAndExecutes`：编译 `null ?? 41`，断言 `OpCode.IsNull` 存在 → 存盘 → 读回后仍存在 → 执行得 `41`。

### 实测命令与结果

| 级别 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build Old8Lang.Tests/Old8Lang.Tests.csproj` | 通过，0 error |
| 定向 xUnit（LSP） | `dotnet test ... --filter "FullyQualifiedName~NullishSafeAccessLanguageSupportTests\|FullyQualifiedName~SemanticTokensHandlerTests"` | 13/13 |
| 定向 xUnit（持久化） | `dotnet test ... --filter "FullyQualifiedName~BytecodePersistenceTests"` | 2/2 |
| 默认 xUnit | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` | 7738 passed / 0 failed / 3 skipped |
| 语法脚本 | `cd TestFiles && ./run_syntax_tests.sh --no-build` | 114/114 |
| 解释脚本 | `./run_interpreter_tests.sh --no-build` | 241/241 |
| IL 脚本 | `./run_compiler_tests.sh --no-build` | 209/209 |
| VM 脚本 | `./run_vm_tests.sh --no-build` | 132/132 |

四模式逐级验证顺序遵守：每个新语法用例先 `-s`，再 `-f`，再 `-il`，最后 `-vm`；负例在对应目录全部按 `error` 判通过。

### 审核外发现（已记入 `changes/Todo.md`）

- `await` 调用 void 异步函数：解释器/VM 得到 `VoidLangValue`（不是语言 null），`(await logIt("L")) ?? await tick("R")` 只输出 `L`；IL 视为 null 输出 `L\nR`。与本修复无关，记 Todo。

### Codex 独立复审（2026-12-07）

- agy 复审原审核问题，未发现新的阻塞缺陷；`super?.x <- 2` 的拒绝文案仍为通用错误。
- `dotnet build Old8Lang.sln --no-restore --disable-build-servers -m:1 -v:q`：通过，0 警告、0 错误。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore --disable-build-servers -m:1 -v:q`：7738 通过、0 失败、3 跳过。
- Architecture 筛选：73/73 通过。
- 独立复现安全赋值已在语法阶段拒绝；继承用例按语法、解释、IL、VM 顺序通过，三端输出 BA。
