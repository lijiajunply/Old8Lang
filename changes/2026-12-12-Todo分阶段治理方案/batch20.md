# 批次 20：用户类扩展、分支作用域、整数边界与解构原子性

状态：进行中（四代理并行：extension-userclass / scope-branch / int-literals / destructure-atomic）。基线 HEAD 为批次 19 提交，探针目录 `/tmp/b20*`。

## 0. 范围与契约

| 项 | 基线下现象 | 裁决 / 目标 |
|---|---|---|
| 用户类扩展方法 | `b.label()` 在 `-f`/`-il` 报「无法找到类型 'Box'」，`-vm` 正常 | 三模式都注册并解析用户类扩展；内置类型扩展行为不变 |
| 分支作用域隔离 | `if true { v <- "in" }` 后读 `v`：解释器 NAME_ERROR，IL/VM 泄漏为可见 | 以解释器为准：分支体内首次声明的变量块外不可见，IL/VM 对齐 |
| int64 字面量显示 | `9223372036854775807` 在 `-f`/`-il` 为科学计数且丢精度，`-vm` 为 `9223372036854775808` | 三模式同一显示口径。裁决改为「Double + InvariantCulture 最短往返」，不引入 Int64 运行时值 |
| int 下溢 | `-2147483648 - 1`：解释器提升为 double，IL 回绕（文档契约），VM 回绕且与文档不符 | 三模式一致，至少修正 VM |
| 解构失败原子性 | `(a,b,c) <- (1,2)` 失败前已部分写入（f/VM） | 先校验后写入，失败不改任何目标 |
| 解构错误的 IL 可捕获性 | IL 中 `try/catch` 捕不到解构错误、进程退出 | IL 抛可捕获的语言错误 |
| 同步生成器 `async for` 的 `BreakFlag` | break 后未复位，可能泄漏到外层循环（批次 19 遗留） | break 后先复位；三模式外层循环迭代次数一致 |

## 1. 代理结果

### 1.1 同步生成器位于异步生成器上下文（主基线直接修复）

- 结论：`RunWithGeneratorContext` 原先把 `GeneratorLangValue` 当作普通 `ILangList` 处理（`GetItems()` 为空），导致 `-f` 完全不消费。批次 19 遗留的「清理与计数」差异根因在此。
- 改动：`AsyncForInStatementRuntimeExtensions.RunWithGeneratorContext` 缓存 `GeneratorLangValue` 实例；新增 `RunGeneratorContextSyncGenerator`，与异步流/异步生成器分支一样用 `LoopStates`/`ExecutionPath` 支持跨外层 `yield` 恢复（首次/恢复进入清空路径，循环体 yield 时把路径指回语句本身），完成、break、异常时释放实例并执行语言 `finally`。
- 探针：`/tmp/b19x/genctx.old8`（整段消费）、`genctx2.old8`（循环体 yield 跨恢复）、`genctx5.old8`（try/finally + 列表收集）三模式均 `cleanup / total=60`，`genctx2` 恢复迭代为 `x=10/20/30`。
- 回归：`GeneratorEarlyExitCleanupTests.AsyncFor_SyncGeneratorInsideAsyncGenerator_ConsumesAllValues`，该类 7/7 连续三轮通过。
- 遗留（记 Todo）：`async for` 循环体 `yield` 的恢复形态在 xUnit 同进程连续编译时，`-il` 约 1/3 概率只取首值；单独运行与 CLI 20 次均正常，作为独立 IL 状态串扰问题记录。

### 1.2 同步生成器 `async for` 的 `BreakFlag`

- 改动：`RunStandard` 同步生成器分支与 `ILangList` 分支 break 后先复位 `BreakFlag`。
- 探针：`/tmp/b19x/breakflag.old8` 三模式 `total=3 / r=3`。
- 回归：`AsyncFor_BreakOverSyncGenerator_DoesNotLeakBreakFlagToOuterLoop`。

### 1.3 用户类扩展方法三模式可用

- 根因：扩展注册只按「可解析为 .NET Type 的目标名」登记。用户类名（如 `Box`）在解释器/IL/VM 都不是 .NET 类型，注册被跳过或落空。
- 解释器/IL：`ExtensionDeclarationRuntimeFactory.IsUserClassTarget` 识别 `TypeTemplate` 后，注册到 `InstanceMethodRegistry` 的类名表（`RegisterForClass`/`ResolveClassMethod`）；`AnyLangValue.CallMethod` 与 IL `DotOperatorILHelper` 在类方法未命中时按类名回退调用。
- VM：`VirtualMachine.Core.RegisterExtensionMethods` 在 `ResolveTargetType` 为空但 `_classByName` 有同名类时，把扩展登记进 VM 私有的 `_vmClassExtensionMethods[(类名, 方法名)]`（不进全局注册表，避免同进程跨模式串扰）；`CallMethod` 在类方法未命中时按实例 `ClassName` 沿基类链查找并执行，`InvokeTypeMethod` 也补同样回退。
- 探针：`/tmp/b20ext1.old8` 三模式均输出 `plain / class / class! / hi!`（类方法优先、`string.shout` 内置扩展行为不变）。
- 回归：`UserClassExtensionCrossModeTests` 2/2 通过。

### 1.4 分支作用域隔离

- 裁决：以解释器为准——`if/elif/else`、`while`、`for`、`for-in` 体内首次声明的变量在语句之后不可见；对进入前已有绑定的赋值仍然写穿。
- 解释器：`else` 块改用子作用域；`while` 标准循环体加 `AddChildren`/`RemoveChildren`（`if` 原本已隔离）。
- IL：`LocalManager` 新增 `PushBlockScope`/`PopBlockScope(BlockScopeSnapshot)`；`CompilerVisitor` 的 if/elif/else/while/for/for-in 体与字典 for-in 体用块快照移除体内新绑定（含跨分支预计算槽位），外层已有绑定不动。
- VM：`BytecodeVisitor.Statements.ControlFlow` 的 if/elif/else/while 体走 `CompileIsolatedBody`（`_compiler.EnterScope`/`LeaveScope`）。
- 探针：`/tmp/b20scope1.old8`（if 体变量外泄）三模式分别 `err=... / 编译期未声明 / NAME_ERROR`；`/tmp/b20scope2.old8`（for 内 if/else 声明后外读）三模式均在 `total + x` 处报未定义/未声明。
- 回归：`CrossModeBlockScopeIsolationTests` 10/10 通过。
- 连带修正：`ConditionalImportTests.Import_ConditionalWithFalseCondition_ShouldSkipModule` 与 `InterpreterExceptionBindingTests.ErrorPropagation_AssignmentError_PropagatesFromAssignment` 原依赖 else 体变量外泄，改为「语句前预声明 + 分支内赋值（越界赋值制造可捕获错误）」，语义不变，2/2 通过。

### 1.5 整数边界：字面量显示与 VM 下溢

- 裁决：整数字面量超出 Int32 时三模式都按 Double 承载（运行时不存在 Int64 值类型），显示统一为 `InvariantCulture` 最短往返格式；原 VM 的 `F0` 启发式制造 `…808` 尾数错位并把 `1E-09` 压成 `0`，予以删除。`TypeOf` 在 VM 对提升结果为 `Int64` 属已知返回类型差异，登记为文档化契约。
- 改动：`VMValueFormatter.ToDisplayString`/集合元素格式化、VM `ToString` 转换统一最短往返；VM `Sub` 在 32 位上溢/下溢时提升为 Long，与 `Add`/`Mul` 同口径。
- 探针：`/tmp/b20int1.old8` 三模式均 `9.223372036854776E+18 / 1E-09`；下溢 `-2147483648 - 1` 三模式为 `-2147483649`（IL 保持文档化 32 位回绕 `2147483647`）。
- 回归：`VMBatch20NumericBoundaryTests` 8/8 通过（含三模式一致形态与 IL 回绕对照）。

### 1.6 IL 类方法体内嵌套具名函数捕获 `this`

- 根因：`TryEmitNamedFunctionClosure` 只在捕获外层局部/形参时走闭包；仅引用 `this` 的嵌套具名函数落到独立 `DynamicMethod`，类方法（`MethodBuilder`）跨模块 `Call` 触发 `Unable to import a global method or field from a different module`，且 `this.field`/`this.method()` 无 `InClassEnv` 可解析。
- 改动：`CompilerVisitor.Statements2.cs` 准入条件改为「类方法体内一律闭包，lambda/顶层动态方法内引用 `this` 时闭包」；`GlobalVariableAnalysis` 新增 `ReferencesThis` AST 扫描（跳过嵌套 `ClassInit`）。
- 探针：`/tmp/b20nested1.old8`（`this.name`、`this.value()` + 捕获 `step`）三模式 `ok:hi / 5`。
- 回归：`NestedNamedFunctionThisCaptureTests` 7/7。相邻未修形态（方法局部捕获、自递归、泛型嵌套）已按硬规则 6 记入 `changes/Todo.md`。

### 1.7 解构失败原子性与 IL 可捕获性

- 根因：IL/VM 的嵌套元组解构按分支边写边解，后一分支长度不足时前面的目标已写入；IL 定长数组路径走 `Stage(object,int,int)` 且错误不可被 `try/catch` 捕获。
- 改动：IL `EmitStagedTuplePattern` 取齐后先调 `EmitValidateNestedTupleBranches` 对整棵嵌套模式逐层 `StageTupleFixed` 预校验，再写回；定长数组路径改用 `StageArrayFixed(object,int)`，错误统一为运行期 `INVALID_OPERATION_ERROR`。VM `BytecodeVisitor` 同位置预校验（`GetIndex` + `__tuple_destructure_fixed` 递归）。
- 探针：`/tmp/b20destr1.old8`（`(a,b,c) <- (1,2)` 失败后三个变量保持原值并可在 try/catch 中捕获）三模式 `1|1|2|3`。
- 回归：`CrossModeDestructuringAtomicityTests`（10 例）与 `FixedDestructuringAtomicityTests` 合计 17/17。
- 相邻未修形态（定型目标缺类型校验、顶层嵌套 LHS 解析）已按硬规则 6 记入 `changes/Todo.md`。

### 1.8 解释器泛型函数返回参数化 lambda 的类型误判

- 根因：泛型函数把类型形参「冻结」进返回的 lambda 时只替换了闭包自身的注解，lambda 形参/返回值上未实例化的泛型注解仍按自由变量解析，调用时报 `TYPE_ERROR`。
- 改动：`InterpreterVisitor.Values.cs` 新增 `FreezeGenericTypeArguments`，在生成器/普通闭包构造处把外层 `TypeArgumentMapping` 代入形参与返回注解，并把映射随闭包携带。
- 探针：`/tmp/b20compose.old8`（泛型 `compose` 经 `function` 形参返回参数化 lambda）三模式 `compose=30`。
- 回归：`GenericLambdaComposeTests` 2/2。

## 2. 合并与验证

四个代理 patch 逐文件移植到批次 19 提交 `45d08190` 之上，随后各自在本树复跑探针与回归：

- extension-userclass：`UserClassExtensionCrossModeTests` 2/2，`/tmp/b20ext1.old8` 三模式 `plain / class / class! / hi!`。
- scope-branch：`CrossModeBlockScopeIsolationTests` 10/10，两条依赖旧泄漏的历史用例改为预声明写法后 2/2。
- int-literals：`VMBatch20NumericBoundaryTests` 8/8，三模式大整数/1e-9 显示一致。
- destructure-atomic：`CrossModeDestructuringAtomicityTests` 10/10（含既有 7 例共 17），`/tmp/b20destr1.old8` 三模式 `1|1|2|3`。
- 主基线直接修复：`NestedNamedFunctionThisCaptureTests` 7/7、`GenericLambdaComposeTests` 2/2，生成器上下文与 `BreakFlag` 探针三模式一致；Runtime 并发用例补捕语言错误，消除门禁宿主中止。

门禁（Release，2026-12-13）：

```text
dotnet build Old8Lang.sln -c Release                      -> 0 错误
Parser        -> 955 passed / 0 failed
Backends      -> 1968 passed / 2 skipped / 0 failed
Conformance   -> 995 passed / 0 failed
Strict Conformance -> 991 passed / 4 failed（仅 VECTOR-STATIC-N1 / TASK002-N1 / TASK004-N1 / THREAD001-N1）
scenario catalog -> uncoveredScenarios=0（entries 848 / covered 2683 / applicable 3067）
run_tests.py --gate pr -> exitCode 0（Parser 955 / Conformance 995 / Runtime 209 / Backends 1968+2 skipped / Libraries 109 / LanguageServer 556 / Integration 148）
```
