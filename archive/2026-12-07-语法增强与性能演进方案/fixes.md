# 审核修复记录（fixes）

对应 `review.md` 首轮 8 项问题、第二轮唯一新增 R2-High-1、第三轮 R3-High-1/2 与第四轮 R4-High-1。每项：复现 → 修复 → 回归证据 → 状态。日志与探针放在 `artifacts/fixes/`。

| 编号 | 问题 | 状态 |
|------|------|------|
| R4-High-1 | IL 分支绑定遮蔽未保存/移除/恢复 `NarrowedVarTypes`，`is` 窄化把同名动态 payload 按旧类型强转 | 已修（三模式 + 四级 + 定向/默认档/Architecture 回归通过） |
| R3-High-2 | TypeInferenceVisitor 在结构模式分支未遮蔽同名绑定类型，match 结果类型统一错误 | 已修（三模式 + 四级 + 默认档/Architecture 回归通过） |
| R3-High-1 | IL 结构模式绑定未屏蔽同名闭包捕获单元，分支内读取命中捕获槽位 | 已修（三模式 + 四级 + 默认档/Architecture 回归通过） |
| R2-High-1 | IL 结构模式绑定遮蔽带注解形参后槽位/类型元数据恢复耦合 | 已修（三模式 + 四级 + 默认档/Architecture 回归通过） |
| High-1 | 强类型数组 `...items` 展开 | 已修（三模式 + xUnit 回归通过） |
| High-2 | 空对象模式 `{}` 类型校验与 null | 已修（三模式 + xUnit 回归通过） |
| High-3 | 解释器/VM 结构模式绑定隔离 | 已修（三模式 + xUnit 回归通过） |
| High-4 | IL 结构模式/守卫本端生成 | 已修（三模式 + xUnit 回归通过） |
| High-5 | IL async/await 与 Spread/剩余解构 | 已修（四层回归通过） |
| High-6 | LSP/调试器/VS Code 工具支持 | 已修（LSP 诊断/符号、调试器读取、语法高亮同步，xUnit 回归通过） |
| Medium-1 | P2/P3 性能证据重做 | 已修（热路径基准/B-op/GC/三后端五规模/HEAD 对照/融合原型 A/B；P3 不启用、P2 保留；噪声与污染样本如实披露，见 test.md §9–§10） |
| Low-1 | 解析器回退吞错与缺逗号 | 已修（新解析期回归 + 既有 match 套件 108 项通过） |

## High-6 LSP/调试器/VS Code 工具支持

- 复现：`[head, ..tail] <- values` 后引用 `head`/`tail` 报「未定义的符号」；结构模式守卫/结果引用绑定同样误报；仅出现在 `...items` 里的变量被当作未读取；`[1, ...missingItems]` 不报未定义。
- 修复：
  1. `SymbolTableBuilder.VisitVariable` 支持 `SetStatement.DestructuringPattern`，把非弃元定长目标与尾部目标注册进当前作用域（已有同名绑定则不重复声明）；
  2. `SymbolTableBuilder.VisitExpressionForNestedScopes` 与 `SemanticAnalyzer.AnalyzeExpression` / `MayInvokeUserCode` / `ScanDeletedReads` 递归进入 `SpreadElementExpression.Expression`；
  3. `SemanticAnalyzer.AnalyzeMatchExpression` 新增 `DeclareStructuralPatternBindings`，递归声明 `ObjectPattern`/`ListPattern` 的绑定（含嵌套字段、列表元素与非弃元 Rest）到 case 作用域，守卫与结果表达式按遮蔽名解析；
  4. VS Code 语法 `vscode-old8lang/syntaxes/old8lang.tmLanguage.json` 增加 `...`/`..` 的 spread 运算符高亮规则。
- 回归：
  - `Old8Lang.Tests/LanguageServer/Services/SpreadRestStructuralLanguageSupportTests.cs`：6 项通过（目标进符号表、`head`/`tail` 引用零假阳性、列表/对象结构模式零假阳性、spread-only 使用不再提示未使用、`...missingItems` 检出未定义、删除后 `...x` 检出已删除）。
  - `Old8Lang.Tests/VirtualMachine/Debugger/BindingsDebugVariableReadTests.cs`：VM 断点暂停帧可按源码名读取 `head`/`tail`（剩余解构）与 `x`/`rest`（结构模式绑定），1 项通过。
  - 复现说明：调试器回归最初写成函数体内相邻 `]`、`[` 两行，命中既有换行/索引歧义（`changes/Todo.md` 已记录），按现有规避写法补 `;` 后通过，非本次语义缺陷。

## High-5 IL 异步状态机的展开与剩余解构

- 复现（探针 `artifacts/fixes/high5_probe1..3.old8`，`-f`/`-vm` 均正常，`-il` 各自失败）：
  1. `arr <- [1, ...await fetchItems(), 4]` → `CompilerException: await 位于异步状态机无法恢复的表达式位置（分析阶段未登记该节点）`；
  2. `snap <- [...src, await bump(src)]` → `ArgumentException: Local passed in does not belong to this ILGenerator`；
  3. `[h, ..t] <- [10, await fetchVal(), 30]` → `CompilerException: 变量 'h' 未声明`。
- 根因与修复：
  1. `AsyncExpressionAwaitLowerer.ContainsAwait` 与 `AsyncStateMachineGenerator.AnalyzeExpression` 未遍历 `SpreadElementExpression.Expression`，展开来源的 await 既不降级也不登记状态点 → 两处补齐遍历；
  2. `LowerSequence` 把 `...src` 整体提升成临时变量既非法也丢失快照 → 展开元素单独处理：来源中的 await 先提升到栈空位置；位于后续 await 之前时，用 `[...来源]` 在当前槽位立即复制成独立数组，后续改写不影响已展开内容；
  3. `LowerStatementInto` 构造 `SetStatement` 时丢弃 `DestructuringPattern`（此时 `Id == null`）→ 显式保留 `DestructuringPattern`；
  4. 修复过程中发现并一并修复 probe2 的最后一处阻断：异步状态机里 `arr[0] <- 99`（列表/字典元素赋值后的回写）使用启动方法的 `LocalBuilder` 发射 `Stloc`，跨 ILGenerator 非法 → 命中异步提升字段时改走 `local.StoreVariable`（写入状态机字段）。
- 回归：
  - 探针三模式一致：probe1=`4`、probe2=`1`（`src[0]` 被改为 99，快照仍为 1）、probe3=`60`；组合探针 `high5_async_spread.old8` 三模式 `high5 async spread/rest ok`。
  - `SpreadAndRestDestructuringTests` 新增 `AsyncSpreadAndRest_ThreeModes_BehaveConsistently`（解释/IL/VM 三模式同码顺序执行，含快照时点与断言），8/8 通过。
  - `TestFiles/{SyntaxTests,InterpreterTests,CompilerTests,VirtualMachine}/async_await_spread_rest.old8` 四层新增：语法 `-s` 通过，解释/IL/VM 输出 `async_await_spread_rest: all assertions passed`。

## High-4 IL 结构模式/守卫本端生成

- 复现（探针 `artifacts/fixes/high4_guard_context.old8`）：`case [x, .._] if x > limit` 在 `-il` 报 `NAME_ERROR: 'limit' 未定义`；`-f`/`-vm` 正常。
- 修复：`CanCompileMatchCaseNatively` 对 Object/List 返回 true；`EmitNativeMatchCaseCheckAndBind` 新增结构分支，注册 `StructuralPatternDescriptor` 到 `IlMatchRegistry.RegisterStructuralPattern`，调用 `TryMatchStructural` 取绑定并写入遮蔽局部变量，守卫继续由 `ConditionIlHelper.EmitBoolOperand` 原生编译。`needsBoxedLocal` 覆盖结构分支。
- 回归：探针覆盖形参、`this` 字段、闭包捕获、IL 函数调用四类守卫，三模式输出一致 `20/-1/30/-1/100/-1/50/-1`；`SpreadAndRestDestructuringTests` 新增 `StructuralPattern_GuardContexts_ParamsThisAndFunctions_ThreeModes`，7/7 通过；三份 `structural_match.old8` 增加守卫上下文块且全部通过（含私有字段 AttributeError、嵌套模式、绑定隔离）。

## High-3 结构模式绑定隔离

- 复现（探针 `artifacts/fixes/high3_leak.old8`）：守卫失败外层 `x` 被改写在 `-f`/`-vm` 输出 `1`；无守卫匹配在 `-vm` 输出 `1`；对象模式守卫失败在 `-f`/`-vm` 返回 `inner`。
- 修复：解释器 `MatchStructural` 守卫绑定改用 `VariateManager.SetLocal`（只写当前 `AddChildren` 子作用域）；VM 在守卫与分支结果生成前 `EnterScope`，`PublishStructuralBindings` 声明遮蔽槽位，结束 `LeaveScope`（外层槽位不再被复用/改写）。
- 回归：探针三模式 `100/100/outer`；`SpreadAndRestDestructuringTests` 新增 `StructuralPattern_Bindings_DoNotLeakOuterScope_ThreeModes`，6/6 通过；三份 `structural_match.old8` 增加绑定隔离块，三模式 `all assertions passed`。
- 关联：既有类型模式（`case n:int if ...`）守卫绑定仍会写穿外层（`-f`/`-vm`），非本方案引入，记 `changes/Todo.md`。

## High-2 空对象模式类型校验与 null

- 复现：`case {}` 对 42/"hi"/[1,2]/{1,2}/null 在 `-f`/`-il` 全部命中；`-vm` 仅 null 为 `other`（探针 `artifacts/fixes/high2_empty_object.old8`）。
- 修复：`StructuralPatternRuntime.TryMatchObject` 增加 `IsObjectLike` 类型门（DictionaryLangValue/AnyLangValue/BytecodeObjectInstance/NativeAnyLangValue/LangObject/IDictionary），标量、数组、列表、`NullLangValue`、C# null 一律不匹配。
- 回归：探针三模式输出 `other×5 / matched_obj`（字典、类实例）；`SpreadAndRestDestructuringTests` 新增 `StructuralPattern_EmptyObjectPattern_OnlyMatchesObjects_ThreeModes`，5/5 通过；三份 `structural_match.old8` 增加空模式块，三模式 `all assertions passed`。

## High-1 强类型数组展开

- 复现：`[0, ...[1~3], 4]` 在 `-f` 输出 5/1/3/4；`-il`/`-vm` 抛 `TypeError: 展开语法 '...' 只支持数组或列表，但得到 Int32[]`（探针 `artifacts/fixes/high1_spread_typed.old8`）。
- 修复：`SpreadRuntime.AppendObjectList` 增加 `case System.Collections.IList` 分支，`EnsureCapacity` 后按索引追加（`int[]`/`char[]`/`double[]`/`List<T>` 均覆盖）。
- 回归：`SpreadAndRestDestructuringTests` 4/4 通过；`TestFiles/{InterpreterTests,CompilerTests,VirtualMachine}/spread.old8` 增加范围 `[1~3]`、`['a'~'c']`、多范围展开断言，三模式输出 `all assertions passed`；探针三模式输出 `5/1/3/4/z`。

## Low-1 解析器回退吞错与缺逗号拒绝

- 复现：
  1. `match` 的 `{` 分支原先 `try { ParseObjectPattern } catch (SyntaxError) { 回退成字典值表达式 }`，嵌套模式内部的真实语法错误（如 `case {a: [..x, y]}` 的「列表模式的剩余捕获必须位于末尾」）被整体吞掉，用户最终只看到与根因无关的表达式错误；
  2. 数组解构 `[a ..tail] <- values` 缺逗号时被静默接受为 `[a, ..tail]`。
- 修复：
  1. `PrimaryParser.PatternMatching.cs` 用 `LooksLikeObjectPattern()` 前向判形替代 try/catch 回退：`{}`、`{name}`、`{name: <标识符|{...}|[...] >}` 判为对象模式并正常解析（内部错误原样抛出）；字面量键/值表达式（`{"a": 1}`）仍走表达式回退作为值匹配；
  2. `StatementParser.Assignment.ParseArrayDestructuring` 在定长目标后强制 `,` 或 `]`，否则抛「数组解构元素之间期望 ',' 或 ']'，但得到 …」。
- 回归：
  - `SpreadRestAndStructuralPatternSyntaxTests` 新增 3 项：嵌套 `{a: [..x, y]}` 报「列表模式的剩余捕获…必须位于末尾」；`[a ..tail]` 报「期望 ',' 或 ']'」；`case {"a": 1}` 仍解析为值模式。连同既有用例共 26 项通过。
  - 既有 match 系列套件（`MatchExpressionTests`/`MatchTests`/`MatchExpressionEnhancedTests`/`VMMatchExpressionTests`/`BracketMatchingTests`）108 项全部通过；LSP/调试器相关 11 项通过。
  - 说明：`[head ..tail]` 一类缺逗号写法现在明确报错，不再静默接受；对象模式判形仅看 token 前缀，不读取表达式内容。

## Medium-1 P2/P3 性能证据重做

- 复现（审核指出的 4 个方法学缺口）：
  1. 旧 `bench_runner.py` 计时包含进程启动与范围数组物化，热路径被淹没；
  2. P2/P3 无分配与 GC 数据，无法验证「耗时或分配改善 15%」；
  3. P3 仅解释模式、单规模，P2 未做非目标回退对照；
  4. 以「当前 Where/Select/Take 不携带可融合元数据」解释不启用融合，属循环论证。
- 修复与证据：
  1. 基准设施改为进程内 `HotExecute` 热循环（3 预热 + 9 轮），`CompilePhases`（ParseAST/CompileBytecode/CompileIL）分开计时，每轮校验结果；场景 9 形状 × 规模 0/1/32/1000/1000000 × 三后端 + C# 原生对照。`--p2p3-report` 输出 `MedianMs`、`MedianAllocatedBytes`、B/op、Gen0/1/2（`artifacts/perf/results/final2/`）。
  2. P2 采用同构建临时开关 A/B（`O8L_P2_RANGE_DIRECT=0/1`，test.md §4 允许的实验方式，交付前已移除并核对无残留）：1e6 解释器直接范围耗时 238.9→165.3ms（+30.8%）、分配 380.0→296.0MB（+22.1%），1000 规模分配 +20.9%；IL/VM 不经该路径，其波动证明设施噪声（同代码路径 IL 1e6 显示 −17.8%）。HEAD 固定基线独立 worktree 同参数采集，1e6 解释器直接范围 234.3→168.0ms（+28.3%）、分配 +22.1%。
  3. P2 非目标对照：同构建 A/B 中 P2RangeBound 与全部 P3 形状的开关两态执行完全相同代码、分配逐字节一致，但逐场景中位可在顺序运行间波动 −54%…+134%，说明该设施无法严格验证 5% 耗时门槛；test.md §9.3 如实记录全部不利数值，未筛选样本。一次与采样窗口重叠的探针污染使 `head-baseline2` 整体作废（保留在 `results/head-baseline2-contaminated/`），随后无其他负载顺序重采 `head-baseline2-clean/`。
  4. P3 按 design.md §4 真正实现计划式窄范围融合原型（Runtime 不可变线性计划、Where/Select/Take 追加与 ToList 直执行、Take 边界不越拉、逐事件回调），同构建 `O8L_SEQ_PLAN=0/1` A/B + 目标形状每状态 5 个独立进程共 20 样本，边界探针 6/6 等价：分配零改善、耗时最大 +11.8%（未达 15%），IL/VM 1e6 出现 −2.1%/−4.1%，小规模回退超 5% → 按 spec §5 不启用；原型与开关已删除（源码无 `O8L_SEQ_PLAN`/`LazySequencePlan` 残留）。
- 结论：P2 快路径保留（目标收益 ≥15%，非目标结构性不变，5% 门槛的测量局限已披露）；P3 融合不启用（实测不足以支撑收益，非循环论证）。原始与污染/失败样本全部保留在本 change 下，报告见 test.md §9–§10。

## R2-High-1 IL 结构模式绑定遮蔽带注解形参的类型元数据残留

- 复现（`artifacts/fixes/r2high1_repro.old8`，来自 review.md 第二轮报告）：
  `func f(v:object, px:int) -> string { r3 <- match v { case [px, .._] if px > 10 -> px; case _ -> px }; return r3.ToStr() + "," + px.ToStr() }`。
  `-f`/`-vm` 输出 `50,50`；`-il` 抛 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`
- 根因：形参只登记在 `LocalManager.ArgumentIndices`，没有 `LocalVar` 槽位；`SaveShadowedLocal` 依赖 `GetLocalVar` 取外层状态，因此 `case [px, .._]` 绑定后只把 `LocalVarTypes["px"]` 改成 `object`，恢复时又因 `LocalVar` 为 null 不清类型。后续 `ldarg` 仍按 `int` 取形参，而类型推断按残留的 `object` 处理，CLR 拒绝该方法。
- 修复（`Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs`）：
  1. 遮蔽表改为 `Dictionary<string, (LocalBuilder? Local, bool HasType, Type? Type)>`，槽位映射与 `LocalVarTypes` 分开保存；
  2. `SaveShadowedLocal` 只要 `LocalVarTypes` 存在条目就记录（含形参、const 同名），无 `LocalVar` 也保存类型；
  3. 分支结束恢复时分别处理：有槽位则 `AddLocalVar`，否则 `RemoveLocalVar`；有类型则回写 `LocalVarTypes`，否则移除该键，保证回到绑定前的真实状态。
- 关联元数据检查：
  - `ReadonlyNames`：只随 `DeletionScope` 生命周期变化，`AddLocalVar`/`RemoveLocalVar` 不触碰，遮蔽/恢复不会增删 const 只读标记；`constSameName` 回归确认 `cx` 恢复为 300。
  - `ArgumentIndices`：本次修复只读写 `LocalVar`/`LocalVarTypes`，不修改参数索引表；形参遮蔽后的读取仍走 `ldarg`，恢复后类型一致。
  - 闭包捕获形参：`CapturedLocals`/`SharedCapturedLocals` 未被遮蔽/恢复路径触碰；同名的结构/变量绑定在 IL 会命中 `VisitLangId` 的「捕获优先于局部」缺陷（HEAD 即存在，`case px -> px` 同样复现），当时记录 `changes/Todo.md` 且回归改用重命名绑定 `q`。该缺陷已由第三轮 **R3-High-1** 修复（见下文），回归恢复同名 `px`。
  - VM 的变量/类型绑定遮蔽形参后不恢复原值（`70,70` vs `70,5`）与类型守卫不匹配时的空栈错误均为 HEAD 既有缺陷，已记录 Todo，不在本项扩大修改。
- 回归证据：
  - `Old8Lang.Tests/Language/SpreadAndRestDestructuringTests.cs` 新增 2 项：
    `StructuralPattern_ShadowedTypedParams_RestoresSlotAndTypeMetadata_ThreeModes`（int/double/string 形参、守卫命中/失败、后续 case 与 match 后读取、对象/列表嵌套、const 同名、闭包捕获，三模式同码）；
    `MatchBinding_ShadowedTypedParams_VariableAndTypeArms_RestoreInInterpreterAndIl`（纯变量/类型分支在解释器与 IL 的槽位/类型恢复）。
    定向运行 10/10 通过；默认档 7893 通过、0 失败；Architecture 74/74 通过。
  - `TestFiles/{SyntaxTests,InterpreterTests,CompilerTests,VirtualMachine}/param_shadow.old8` 四层新增：`-s` 通过，`-f`/`-il`/`-vm` 均输出同样 12 行（见 test.md §15）。
  - 探针与矩阵保存在 `artifacts/fixes/r2high1_*.old8`；`r2high1_matrix_same_name_closure.old8` 保留同名闭包失败形态，仅作既有缺陷证据，不作三模式回归。

## R3-High-1 IL 结构模式绑定未屏蔽同名闭包捕获单元

- 复现（`artifacts/fixes/r3high1_closure_capture.old8`，review.md 第三轮原样探针）：
  1. `func closureShadow(v:object, px:int) -> string { get <- () -> px; r <- match v { case [px, .._] if px > 10 -> px; case _ -> -1 }; return r.ToStr() + "," + px.ToStr() + "," + get().ToStr() }`；`-f`/`-vm` 输出 `99,60,60` / `-1,60,60`，`-il` 抛 `[RUNTIME_ERROR] Common Language Runtime detected an invalid program.`；
  2. `func closureLocalShadow(v:object) -> string { x <- 60; get <- () -> x; r <- match v { case {x: x} if x > 10 -> x; case _ -> -1 }; ... }` 同样在 `-il` 触发 `InvalidProgramException`，`-f`/`-vm` 正常。
- 根因：`CompilerVisitor.VisitLangId` 在 `LocalVar`/`ArgumentIndices` 之前解析 `SharedCapturedLocals`/`CapturedLocals`。结构模式绑定虽注册了 `LocalVar` 并把 `LocalVarTypes[name]` 置为 `object`，同名捕获映射仍优先命中，守卫与结果加载按捕获单元类型 `int` 取值，而类型推断已按 `object` 处理 → CLR 拒绝该方法。
- 修复：
  1. `Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs` 新增 `DetachCapturedLocal(name)` / `RestoreCapturedLocal(name, shared, captured)`，一次性取走并可按原样放回两类捕获映射；
  2. `CompilerVisitor.VisitMatchExpression` 对 `PatternType.Object`/`PatternType.List` 分支，按 `StructuralPatternRuntime.CollectBindingNames` 的绑定名去重后调用 `DetachCapturedLocalsForCase`，在分支编译（原生/回退绑定、守卫、结果发射、stloc）外层 `try/finally` 中恢复，任何退出路径都不影响原捕获单元；
  3. 非结构模式（变量/类型等）分支保持原行为，捕获映射不动。
- 回归证据：
  - 探针三模式一致：`99,60,60` / `-1,60,60` / `99,60,60` / `-1,60,60`；扩展矩阵 `r3_shadow_matrix.old8` 13 行三模式一致。
  - `StructuralPattern_ShadowedCapturedSymbols_RestoreCaptureMetadata_ThreeModes` 覆盖形参/局部捕获、对象/列表绑定同名、守卫命中/失败、match 后读取原值、闭包继续读写、嵌套 match、string 外层被 int payload 遮蔽、无注解返回；`StructuralPattern_ShadowedTypedParams_RestoresSlotAndTypeMetadata_ThreeModes` 的闭包形参改为同名 `px`（移除 `q` 规避）。
  - `TestFiles/{SyntaxTests,InterpreterTests,CompilerTests,VirtualMachine}/param_shadow.old8` 四层：`-s` 通过，`-f`/`-il`/`-vm` 输出同样 18 行（新增 `closureLocalShadow`/`closureLocalRW`/`listStr`）。
  - 定向 `SpreadAndRestDestructuringTests` 11/11、默认档与 Architecture 结果见 test.md §16。

## R3-High-2 match 结果类型统一未考虑结构模式绑定遮蔽

- 复现（`artifacts/fixes/r3high2_result_type.old8`，review.md 第三轮原样探针）：
  `func listStr(v:object, ps:string) -> string { r <- match v { case [ps, .._] -> ps; case _ -> ps }; return r.ToStr() + "," + ps }`；`listStr([1, 2], "orig")` 在 `-f`/`-vm` 输出 `1,orig`，`-il` 抛 `Unable to cast object of type 'System.Int32' to type 'System.String'`。
- 根因：`CompilerVisitor.VisitMatchExpression` 在注册分支绑定前先求出整条 match 的结果类型；`TypeInferenceVisitor.VisitMatchExpression` 推断各 case 结果时也未遮蔽同名外层变量，`ps` 解析到 `string` 形参，`matchResultType` 统一为 `string`，IL 对动态 int payload 插入 `castclass string`。对象模式 `{x: ps}` 同理。
- 修复（`Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.ExpressionsAndValues.cs`）：
  1. `VisitMatchExpression` 改为逐 case 推断，推断前后调用 `ShadowStructuralPatternBindings` / `RestoreStructuralPatternBindings`；
  2. 仅 `PatternType.Object`/`PatternType.List` 分支生效：按 `CollectBindingNames` 去重，保存并移除同名 `LocalVar`、`NarrowedVarTypes`（避免推断命中窄化类型），`LocalVarTypes[name] = object`，推断 result 后逐项恢复原值或移除；
  3. 嵌套 match 由递归自然组合；守卫不参与结果类型；绑定在 result 内按 object 推断，动态 payload 不再被强制 cast。
- 回归证据：
  - 探针三模式输出 `1,orig`；扩展矩阵中 `listStr`/`objStr`（int payload、空列表/空对象回退读外层）、`dynNoAnno`（无返回注解、string/int 混合）三模式一致。
  - 同上 xUnit/param_shadow 覆盖；另含 `doubleParam`/`strParam` 守卫与后续 case 读取、`nested` 嵌套对象列表。

## R4-High-1 IL 分支绑定遮蔽遗漏 `NarrowedVarTypes`，`is` 窄化强转同名动态 payload

- 复现（review.md 第四轮原样探针，`artifacts/fixes/r4high1_repro.old8`、扩展矩阵 `r4high1_narrowed_shadow.old8`）：
  `func narrowedShadow(x:object, v:object) -> string { if (x is int) { r <- match v { case [x, .._] -> x; case _ -> x }; return r.ToStr() + "," + x.ToStr() }; return "no" }`；
  `PrintLine(narrowedShadow(42, ["hello"]))` 在 `-f`/`-vm` 输出 `hello,42`，`-il` 抛 `Unable to cast object of type 'System.String' to type 'System.Int32'`。
- 根因：`SaveShadowedLocal` 只保存 `LocalVar`/`LocalVarTypes`，分支绑定发布时也未移除 `NarrowedVarTypes`。`if (x is int)` 写入的窄化类型在 `case [x, .._]` 绑定后仍生效，`VisitLangId` 按 `ArgumentIndices + NarrowedVarTypes` 对 string payload 发 `unbox.any int32`。
- 修复（`Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs`）：
  1. 分支遮蔽表改为 `(LocalBuilder? Local, bool HasType, Type? Type, bool HasNarrowed, Type? Narrowed)`，槽位、声明类型、窄化类型三项各自独立记录「原有/不存在」状态；
  2. `SaveShadowedLocal` 与分支结束恢复逐项还原：原有则回写，不存在则移除；回退绑定与原生 VariableBinding/TypeMatch（同类型/object）/结构 Object/List 发布点统一 `NarrowedVarTypes.Remove(name)`；
  3. `DetachCapturedLocalsForCase` 从仅结构模式推广到全部绑定模式：变量/类型/元组绑定同名闭包捕获时同样在分支窗口摘下 `SharedCapturedLocals`/`CapturedLocals`，`try/finally` 原样放回；
  4. 异步状态机新增按名计数的遮蔽窗口：`BeginShadowVariables`/`EndShadowVariables`/`IsVariableShadowed`（`IAsyncStateMachineGenerator` 契约），`VisitMatchExpression` 在守卫/结果编译窗口内启用；`AsyncStateMachineGenerator.TryLoadVariable`/`TryLoadVariableSnapshotObject` 被遮蔽时返回 false，`VisitLangId` 跳过被遮蔽名的 `EmitCheckDeletionValid`，避免同名提升字段/删除状态覆盖分支槽位；
  5. `TypeInferenceVisitor.VisitMatchExpression` 的逐分支遮蔽从 Object/List 推广到 VariableBinding/TypeMatch/Tuple：保存/移除 `LocalVar`、`NarrowedVarTypes`，`LocalVarTypes[name]=object`，推断后完整恢复，覆盖变量绑定动态 payload 的结果类型统一。
- `VisitLangId` 名称解析元数据审计结论（本端分支绑定只发布/恢复前三项，后四项不被绑定修改）：
  | 元数据 | 是否受绑定影响 | 处理 |
  |---|---|---|
  | `LocalVar` / `LocalVarTypes` / `NarrowedVarTypes` | 是 | 独立保存/移除/恢复（本次补齐窄化项） |
  | `SharedCapturedLocals` / `CapturedLocals` | 是 | 分支窗口摘下/放回（推广到全部模式） |
  | 异步提升字段（`TryLoadVariable`）与删除有效性 | 是 | 按名遮蔽窗口 + 跳过删除检查 |
  | 异步分支的 `Globals` 槽位 | 是（分支内优先于 `LocalVar`） | 遮蔽窗口内跳过，让名字解析落到分支槽位 |
  | `ArgumentIndices` | 否 | 形参索引只读，恢复后类型元数据回写即一致 |
  | `FieldVar` / `ReadonlyNames` | 否 | 绑定不写入字段表与只读集合 |
  | `PrecomputedSlotTypes` / 委托映射 | 否 | 绑定不触碰 |
- 关联路径验证：
  - `vb_capture`（变量/类型分支遮蔽同名捕获形参）修复前 `-il` NPE，修复后 `-il` `70,5,5`，与 `-f` 一致；VM 仍为 `70,70,70`（既有绑定作用域缺陷，见 `changes/Todo.md`，未在本轮扩大修改）。
  - `aliasDyn`（变量绑定动态 payload 与 int 形参同名）修复后 `-il` `hello,5`，与 `-f` 一致；VM 同名恢复缺陷同上。
  - `async_capture`（异步函数提升形参被结构模式同名遮蔽）修复前 `-il` NPE，修复后三模式一致 `99,60,60` / `5,60,60`。
  - `async_global`（异步函数结构模式绑定与顶层全局同名）修复前 `-il` NPE，修复后三模式一致 `5,100` / `100,100`；遮蔽窗口内跳过 `Globals` 槽位，事后读取仍回到全局值。
- 回归证据：
  - `Old8Lang.Tests/Language/SpreadAndRestDestructuringTests.cs`：新增 `StructuralPattern_NarrowedOuterSymbols_ShadowAndRestore_ThreeModes`（原样 `narrowedShadow(42, ["hello"])`/空列表回退、`is` 窄化后列表/对象同名 string/int payload、守卫命中/失败、match 后原窄化读取、嵌套 match、闭包捕获）与 `StructuralPattern_AsyncPromotedParams_ShadowedAndRestored_ThreeModes`（异步提升形参 + 同名捕获）；`MatchBinding_ShadowedTypedParams_VariableAndTypeArms_RestoreInInterpreterAndIl` 增加同名闭包捕获与 `aliasDyn` 动态 payload。定向 13/13 通过。
  - `TestFiles/{SyntaxTests,InterpreterTests,CompilerTests,VirtualMachine}/param_shadow.old8` 新增 `narrowedShadow`/`narrowedList`/`narrowedObj`/`narrowedNested` 共 11 行；`-s` 通过，`-f`/`-il`/`-vm` 输出逐行一致（29 行，含原有 18 行）。
  - 默认档 7896 通过、0 失败、3 跳过；Architecture 74/74 通过。详见 `test.md` §17。
