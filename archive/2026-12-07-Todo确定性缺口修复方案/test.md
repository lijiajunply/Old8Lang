# Todo 确定性缺口修复：测试计划与记录

## 1. 本次方案检查

2026-12-07：仅只读核对仓库源码和文档并编写方案，未运行 build、xUnit、CLI 复现或性能测试。Todo 的历史输出与根因不作为本轮实测。

检查内容：20 项覆盖完整、排除项一致、文档链接有效、任务状态与“尚未实施”一致、diff 无空白错误。实测记录在本文件末尾追加。

## 2. 实施时的门禁

先按每项最小程序取得红测，再修复；.old8 按 SyntaxTests / InterpreterTests / CompilerTests / VirtualMachine 存放，注释使用 //，PrintLine 输出；期望失败用例最后一行写 error。运行脚本前阅读目标模式目录 README。错误用例同时由 xUnit 断言错误类别与位置，不只依赖脚本非零退出码。

语法或语义扩展的跨模式案例严格依次执行：

```bash
dotnet build Old8Lang.sln
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
```

前一级不过不进入下一级；IL 案例补齐类型注解，同时保留原始 Todo 形状验证，不因补注解掩盖缺陷。仅修单后端的问题先复现该后端，再使用其余模式作语义控制。

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

作用域派生/模块装配改动必须跑 Architecture。性能/并发、耗时/GC 断言放 Performance；只有阈值为实测 5–10 倍的关键 smoke 用 PerformanceSmoke。默认 runsettings 与 --filter 是 AND，筛性能项必须显式带 performance.runsettings。性能档在 T18 已隔离后再全量执行，不以测试宿主崩溃后的部分 passed 数判成功。

## 3. 每组必要矩阵

| 组 | 正常路径 | 边界与失败路径 | 扩展验证 |
|---|---|---|---|
| G1 | nullable null/有值、顶层与函数读写 | 局部/参数遮蔽、闭包引用、错误类型与非可空 null | 内存 IL、DLL 加载和独立 dotnet 进程 |
| G2 | 多参数静态调用、async 参数隔离、const 诊断 | 默认/命名/弃元、异常退出、同名只读外层 | 两个交错调用、宿主模块隔离 |
| G3 | 只读/可写捕获、局部快照跨 await | 嵌套逃逸、多实例、异常/取消、同步完成 | 受控未完成任务保证真实挂起，持久化 DLL |
| G4 | 完整遍历和多次 yield | break/return/throw/continue；MoveNext/Current/Dispose 失败 | 清理计数与顺序、嵌套、已修 VM 四出口 |
| G5 | 单/多层推导、普通/别名解构 | 空源、全过滤、缺属性、getter 副作用、别名弃元 | RHS 一次、非全事务赋值基线、VM 字节码往返 |
| G6 | deep(120) 返回 120 | 小栈失败受子进程隔离、超时和非零退出 | 原阈值保留；记录专用线程栈容量；完整性能档 |
| G7 | 确定性副作用轨迹、void await、用户同名、锁标记 | 真挂起/完成任务、?? 右侧计数、作用域遮蔽、锁定删除 | 不用 Sleep 推断顺序；lock 实际同步与读写 |
| G8 | finally 普通执行、返回与异常传播 | 原 return/throw × finally 无控制/return/throw；嵌套 | catch 连续语句及顶层后续语句；普通/async/生成器 |

T15 先核对具体路径；若 foreach 已保证释放，记录控制证据，不人为引入重复释放。T18 的“保护测试宿主”和“降低产品引擎栈开销”是不同结论。T09 的调度压力与故障注入使用受控挂起点或同步原语，不能靠固定等待制造表面一致。

## 4. 后续报告模板

每个 T 项记录：基线提交与工作区差异、运行时/架构、最小源码、命令、修前结果、修后结果、三端差异、边界测试、日志路径、未完成限制。日志放本目录 artifacts/（实际运行时创建），不向 Reports 或 archive 写入。

若出现排除的偶发问题，照实记录对总验收的影响，保持该问题未解决，不扩大修复范围；不得把失败改成通过。其他无关新错误仅记 changes/Todo.md。

## 5. 方案静态检查实测（2026-12-07）

- Python 覆盖核对通过：Todo 当前 21 个未完成项；排除 await 偶发空串后 20 个，与 spec 的 T01–T20 一一对应，无重复或遗漏编号。
- 本方案内 6 个相对文件链接均存在；AGENTS.md 与 Docs/README.md 新入口有效。
- `git diff --check` 通过。未运行编译与功能测试，产品问题仍待复现和实施。
- 工作期间观测到 Todo 的已完成历史段落由外部并发编辑移除；本次未写入 Todo，也未恢复这些改动。未完成项数量仍为 21，方案范围不受影响。

## 6. P0 基线实测（2026-12-07，提交 55f0304f + 干净工作区）

复现文件在 `artifacts/p0/`（t01…t20、t19b、t06_variants），批量脚本 `run-baseline.sh`，原始输出 `baseline-run.log`。每项用最小 `.old8` 依次跑 `-f`/`-il`/`-vm`，结论：

| 项 | 修前实测 |
|---|---|
| T01 | f/vm 输出 `T01 ok`；IL NRE，位于 `x:int? <- null` 声明 |
| T02 | f/vm `null`、`42`；IL NRE 于 `idv(null)` 调用点 |
| T03 | f/vm `42`；IL 输出 `1`（闭包写回被 async 状态机隔离） |
| T04 | **三模式均输出 `user!` 与 `global target: null`，未复现**（保留 Todo 项，不标记修复） |
| T05 | f 输出 `99/7/fallback/changed`；IL NRE 于读 `G` 的函数内 |
| T06 | 静态方法传值类型实参 IL 编译报 invalid IL（字符串实参可绕过）；f/VM 正常 |
| T07 | 解释器交错调用第二个 async 污染外层同名变量；IL/VM 正常 |
| T08 | IL `缺少GetPropertyValue方法`；VM `不支持的赋值左侧表达式类型: Operation`；f 正常 |
| T09 | f=0、vm=0、il=1（async 函数调用是否同步跑完首个同步段不一致） |
| T10 | 解释器拒绝 `del` 锁变量且报错；IL/VM 允许删除（缺少锁元数据） |
| T11 | IL 报 `变量 'v' 未声明`（async 内变量跨 await 可见性）；f/VM 正常 |
| T12 | **比 Todo 记录更严重**：VM 连 `x : const <- 1` 声明本身都报「期望 const」；IL 静默允许重赋值（输出 2）；解释器有诊断 |
| T13 | f/vm `await voidAsync()` 结果为空且 `??` 会触发右侧；IL 会求值右侧 |
| T14 | IL 所有推导式打印 `[]`；f/VM 正常 |
| T15 | 解释器 full-consume 与 break 都不 Dispose 生成器；IL/VM 会 Dispose |
| T16 | f=5（内置函数胜出）、il=5；vm=10（用户函数胜出，正确） |
| T17 | IL 取生成器首元素后 NRE；f/VM 正常 |
| T18 | `deep(120)` 性能用例在 xUnit 工作线程栈溢出，拖垮测试宿主 |
| T19 | IL 拒绝 finally 内 return；f/vm 传播原异常（与设计 G8 异常优先契约一致），解释器 catch 后序列被截断 |
| T19b | f/vm `finally { return 2 }` 覆盖原 return 1（应保留原 return） |
| T20 | 解释器 catch 内 return 后只执行到 `catch1` 即整体终止；VM 输出 catch1/catch2/after |

## 7. P1（G2：T06/T07/T12）实施记录

改动（工作区）：
- T06 `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`：用户类静态方法分支补 `EmitInstanceArgumentConversions`，未标注 `object` 形参收到值类型实参时装箱。
- T07 `Old8Lang.Runtime/AST/Expression/Value/Async/AsyncFuncLangValue.cs`：形参绑定由 `Set` 改为 `SetParameter`，只写本次调用新帧，不再回写外层同名变量。
- T12 `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs`：`const` 注解不再作为可校验值类型（声明路径通过）；重赋值只读名给出专用诊断；`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs` 同步给 IL 增加只读重赋值拦截；诊断文案统一走 `IlTypeErrors.ThrowReadonlyAssignment`。

验证命令与结果（修后，`dotnet build` 0 错误）：

```bash
dotnet run --no-build --project Old8Lang.App -- -f  artifacts/p0/t06_variants/typed_static.old8   # 3
dotnet run --no-build --project Old8Lang.App -- -il artifacts/p0/t06_variants/typed_static.old8   # 3
dotnet run --no-build --project Old8Lang.App -- -vm artifacts/p0/t06_variants/typed_static.old8   # 3
# T07：交错调用两个 async 后外层 u 保持原值（三模式一致）
# T12 声明：f/il/vm 均输出 1
# T12 重赋值：
#   f : TYPE_ERROR 类型不匹配: 期望 any，但得到 int。不能修改 const 变量 'x'
#   il: TYPE_ERROR 类型不匹配: 期望 any，但得到 int。不能修改 const 变量 'x'（只读变量不可重新赋值）
#   vm: VmException 不能修改 const 变量 'x'（只读变量不可重新赋值）
```

差异说明：T12 的 IL 只读拦截超出 Todo 原描述（原描述只提 VM 声明失败），属同一缺陷族的必要补齐；解释器旧诊断缺「（只读变量不可重新赋值）」后缀，本轮未改解释器文案，保持行为不变。

### G2 收口（2026-12-07，P9）

`.old8` 回归文件（`TestFiles/{InterpreterTests,CompilerTests,VirtualMachine}/` 各一份，三份内容一致）：

- `class_method_args.old8`：静态/实例方法的位置、命名、默认、弃元参数全覆盖。
- `async_param_isolation.old8`：null/异常后外层变量不被污染，两个交错 async 调用各自保值。
- `const_declaration.old8`：const 声明可读可参与运算。
- `const_readonly_reassign.old8`：末行 `// error`，重新赋值在三种模式均失败。

xUnit（`Old8Lang.Tests/Compiler/CrossModeDefectsRegressionTests.cs`）：

- `ClassMethodArguments_PositionalTypedDefaultDiscardNamed_WorkAcrossAllThreeModes`
- `ClassMethodParameterName_MatchingTopLevelVariable_KeepsGlobalTypeAcrossAllThreeModes`
- `AsyncParameters_StayIsolatedAndInterleavedCallsKeepTheirOwnValues_AcrossAllThreeModes`
- `ConstDeclaration_ReadsNormally_AndReassignmentRejectedAcrossAllThreeModes`

收口期发现并修复的连带缺陷（G1 范围）：`GlobalVariableAnalysis.CollectIdentifiers` 原先把类方法形参名当作全局引用收集，导致与形参同名（如 `c`）的顶层变量被提升为 `object` 全局槽，实例方法调用走 `GenerateDynamicObjectMethodCall` 反射派发，默认参数不生效并抛 `MissingMethodException`。已改为作用域感知遍历（绑定函数/lambda/类方法形参与方法名、字段声明名后再判断引用），`class_method_args.old8` 中 `c <- C()` 与 `scaled(a:int, b: 3)` 的组合即该回归的直接覆盖。

验证：上述 4 个 `.old8` 在三种模式逐一通过（负例按预期非零退出）；筛选运行 `CrossModeDefectsRegressionTests` + `HostModuleIsolationTests` 共 37 条全部通过。P9 另直接复跑三条 Todo 原文最小复现（`App.dll` 当前构建）：T06 `class C { static func stat(a, b) { return b + 1 } }; PrintLine(C.stat(1, 2))` 三模式均输出 `3` 且退出码 0；T01 `explode`/`x:int? <- null` 三模式输出 `T01-ok`；T02 `idv(null)`/`idv(7)` 三模式输出 `null`、`7`。

## 8. P2（G1：T01/T02/T05）实施记录

改动（工作区）：
- `Old8Lang.Compiler/GlobalVariableAnalysis.cs`：null 起步全局的写入类型改为保守合并（`MergeStorageType`/`decided`），保留 may-be-null，不再因发现 int 写入收窄字段；`SetStatementRuntimeExtensions.TryEmitGlobalStore` 同步禁止向 object 槽直接 `stloc` 窄类型。
- `Old8Lang.Runtime/AST/Expression/Value/Functions/FuncLangValue.Shared.cs`：`CollectReturnTypes` 不再用右值类型覆盖捕获槽/共享捕获/形参/全局的固定物理存储；局部写入按 `IlReturnTypeHelper.ResolveStorage` 记录可空注解的 object 存储。这是闭包 `??` 读到垃圾值的根因。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.SetValueToIl.cs`：形参槽因可空值注解降级为 object 时，实参经 `IlTypeCoercion.Emit` 装箱/转换后再 `starg`，修复 `int?` 形参写入后 `??` NRE。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs`：非可空值类型注解直接赋 null 时发出运行期 `TYPE_ERROR`（与解释器/VM 对齐），并为后续读取声明占位局部；注解不匹配诊断改用源码注解原文（`int?`），与解释器可观察文案一致。
- 既有（前序会话）：`IlReturnTypeHelper.ResolveStorage`、`ResolveParameterType` 及命名/async/async-generator 形参统一走同一降级规则。

可空值表示决策：`int?`/`bool?`/`double?`/`char?` 以 `object` 承载（null 引用或装箱值），不使用 `Nullable<T>`；注解仍限制非空值类型。

验证命令与结果（修后）：
```bash
dotnet build Old8Lang.sln                     # 0 error
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~NullableStorageRegressionTests"  # 7/7 通过
cd TestFiles && ./run_interpreter_tests.sh nullable_storage   # 3/3
./run_compiler_tests.sh nullable_storage                      # 3/3
./run_vm_tests.sh nullable_storage                            # 3/3
```
三模式输出对照（artifacts/p2）：
| 用例 | f | il | vm |
|---|---|---|---|
| `t_g1_nullable_matrix` | `1,5,7,-1,9,none,ok,0,9,100` | 同左 | 同左 |
| `t_g1_closure_min` / `min2` / `kinds` / `write_then_read` | 与 il/vm 全同 | 同左 | 同左 |
| `t01_probe_local` | `t01 probe ok` | 同左 | 同左 |
| `t05_probe_read` | `null,99,7,7` | 同左 | 同左 |
| `t_g1_nonnull_null`（`n:int <- null`） | `TYPE_ERROR 期望 int，但得到 null` | 同文案 | `VmException 期望 int` |
| `t_g1_bad_type`（`bad:int? <- "text"`） | `期望 int?，但得到 string` | 同文案 | `变量 'bad' 类型不匹配: 期望 int?` |
| `t_g1_persisted`（持久化 DLL） | — | `-1,8,-1,41` | — |

闭包回归根因记录：修复前 IL 闭包内 `(v ?? 0) + 1` 输出 `594213521`/`871402122` 等垃圾值。临时日志显示捕获槽为 `object`，但 `FuncLangValue.GetItemType` 的 `CollectReturnTypes` 预扫描把 `LocalVarTypes[v]` 覆盖成 `int`，`??` 走非空捷径直接按 int 解释对象引用位。修复后 `t_g1_closure_min2` 三模式一致输出 `42/42/82`。

新发现差异（已记入 `changes/Todo.md`，本轮不修）：
- 动态 null 写入非可空值类型槽：f/VM 拒绝，IL 接受并打印 `null`（`n:int <- getNull()`）。
- 非可空 int 全局在声明后的无注解写入 `g <- null` 三模式均接受（`g:int <- 5` 后输出 `5,-1`），与声明期拒绝 null 的规则不一致。
- VM 拒绝非可空引用注解 `s:string <- null`，f/IL 接受。

全量默认档：`7770 passed / 0 failed / 3 skipped`（该轮先于新增回归用例的最终编译；P9 集成时再跑全量收口）。

## 9. P3（G3：T03/T04/T11）实施记录

改动（工作区）：
- `Old8Lang.Compiler/AsyncGeneration/AsyncStateMachineGenerator.cs`：构造时用 Runtime 的 `ClosureCaptureAnalyzer` 预计算嵌套闭包需要的局部/形参，为其中可写的名字建立 `object[]` 捕获单元字段 `<>c__cell_<name>`；`DefineVariable`/`TryLoadVariable`/`TryLoadVariableSnapshotObject`/`StoreVariable` 在单元变量上读写 `cell[0]`，普通提升字段保留原类型用于非捕获路径；新增 `IsCaptureCellVariable`、`GetOrCreateCaptureCellField`、`EmitEnsureCaptureCellInitialized`（惰性分配并把当前字段值装箱进单元）、`GetHoistedVariables`。
- `Old8Lang.Runtime/Compiler/CodeGeneration/CapturedLocal.cs`：`SharedCapturedLocal` 增加可选 `FieldBuilder CellField`（状态机字段承载的共享单元）。
- `Old8Lang.Runtime/Compiler/CodeGeneration/LocalManager.cs`：共享单元读取统一走 `EmitLoadSharedCaptureCellRef`（有 `CellField` 时 `ldarg.0/ldfld`，否则 `ldloc`）。
- `Old8Lang.Compiler/Compilers/FuncLangValueIlCompilerExtensions.cs`：`PrepareSharedCaptureCells` 对 async 单元变量先 `EmitEnsureCaptureCellInitialized` 再登记 `SharedCapturedLocal(null, type, cellField)`；`EmitLoadCapturedSourceValueAsObject` 共享分支改用 `EmitLoadSharedCaptureCell`；`GetCapturedLocalValues` 把状态机全部提升变量（含形参）纳入闭包捕获清单——T11「变量 'v' 未声明」的编译失败根因。
- `Old8Lang.Compiler/Persistence/PersistedAssemblyHelper.cs`：持久化 DLL 的 Lambda 生成成员提高可见性——无捕获 lambda 为 `Public|Static`，有捕获显示类为 `NestedPublic`。状态机是独立类型，持久化程序集按真实可见性检查，原 `NestedPrivate/Private` 触发 MethodAccessException。

根因（T03）：闭包在 async 内创建时，`PrepareSharedCaptureCells` 因 `AsyncStateMachineGenerator != null` 拒绝把局部提升为共享单元，闭包捕获创建时刻快照；闭包写回只写自己的副本，MoveNext 读提升字段看不到。修后 MoveNext 与闭包共同读写状态机对象的同一个 `object[1]` 单元。

验证命令与结果（修后）：
```bash
dotnet build Old8Lang.sln                     # 0 error
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~AsyncCaptureStorageTests"  # 3/3
cd TestFiles && ./run_interpreter_tests.sh async_capture_storage   # 1/1
./run_compiler_tests.sh async_capture_storage                      # 1/1
./run_vm_tests.sh async_capture_storage                            # 1/1
```

三模式对照：
| 用例 | f | il | vm |
|---|---|---|---|
| `artifacts/p3/t03_async_capture_extended`（await 前/后建闭包、形参、逃逸） | `49,49,47,14,11,12` | 同左 | 同左 |
| `artifacts/p3/t03_async_capture_layered`（双层与双闭包共享单元） | `22,21` | 同左 | 同左 |
| `TestFiles/*/async_capture_storage`（`Task.Delay` 真实挂起） | `49,47,28,27,14,11,12` | 同左 | 同左 |
| 持久化 DLL `artifacts/p3/t03_async_capture_persisted` | — | `45,9` | — |

T04 复检：改动后重跑 `artifacts/p0/t04_async_local_snapshot.old8`，三模式仍输出 `user!` 与 `global target: null`，**未复现**原 Todo 的 NRE；结论保持「保留 Todo 项，不标已修」，后续入口为该 probe。

回归落位：`Old8Lang.Tests/Compiler/Async/AsyncCaptureStorageTests.cs`（3 条，`[Collection("Sequential")]`，三模式各跑）；`TestFiles/InterpreterTests|CompilerTests|VirtualMachine/async_capture_storage.old8` 三份。

## 10. P4（G4：T15/T17）实施记录

改动（工作区）：
- 解释器同步生成器：`GeneratorExecutionContext.AbortRequested` + `GeneratorAbortException` 哨兵；`GeneratorStateMachine.Abort()` 在挂起点抛哨兵，`BlockStatement.RunWithGeneratorContext` 的 yield 跳过点检测中止标志，`TryStatementRuntimeExtensions` 的生成器上下文 finally 在非挂起时执行（中止期间临时清空 ExecutionPath/AbortRequested），`GeneratorLangValue.Dispose()` 接入。`ForInStatementRuntimeExtensions` 的同步/异步生成器与异步流分支包 try/finally：挂起（HasYielded）时不释放也不清缓存，break/return/throw/正常耗尽才 Dispose；`RunStandardGenerator` 用 `resumingInsideIteration` 判定循环体内挂起恢复，恢复时不再推进内层生成器、也不清 ExecutionPath（修复内层缓存被误删导致的清理丢失与无限重复值）。
- 解释器异步生成器：`AsyncGeneratorStateMachine.Abort()`（同步执行挂起点恢复、复用哨兵与 TryStatement 清理），`AsyncGeneratorLangValue.Close()` 先 Abort 再 ClosePersistentStreams，清理异常按原异常优先返回。
- IL 同步生成器 for-in：`VisitForInStatement` 重写——状态机内枚举器提升为 `<>forin_enum_N` 字段（T17），循环+循环体包进受保护区域并由 `AsyncStateMachineGenerator` 注册为子区域（恢复经区域入口派发），finally 用 `EmitSuspendedFinallyGuard` 仅在非挂起时释放；普通函数路径把枚举器获取放在 try 之外，循环包 try/finally，含 return 时临时建立 ReturnLabel 走 `Leave` 触发释放。补充辅助 `EmitForInElementConversion`/`EmitForInVariableBinding`/`EmitDisposeEnumerator`。
- IL 生成器包装：`IlSyncGenerator.Dispose()` 取消后同步展开语言 finally，并把 finally 异常抛给调用方；`IlAsyncGeneratorStream` 的 `IlAsyncYieldEmitter.Failure` 在 `DisposeAsync` 中重抛（清理异常不被吞掉）。
- VM：`VirtualMachine.DisposeGenerator()` + `AbortSuspendedGenerator()` 在挂起点用 `ExecuteFinallyBlocksForReturn` 展开语言 finally（不进入用户 catch）；`BytecodeGeneratorLangValue` 实现 `IDisposable`，两个枚举器的 finally 调用 Dispose；`CloseAsyncGenerator()` 对挂起异步生成器同样展开 finally 再完成。

三模式探针输出（artifacts/p4 与 p0）：
| 用例 | f | il | vm |
|---|---|---|---|
| `p0/t17_generator_forin` | `1..5` | `1..5` | `1..5` |
| `p4/t15_exits`（break/return/throw/全量） | `cleanup,after break,cleanup,return: 7,cleanup,caught: boom,cleanup,total: 3` | 同左 | 同左 |
| `p0/t15_enumerator_dispose` | `1,cleanup,after break,cleanup,total: 6` | 同左 | 同左 |
| `p4/t15_nested`（嵌套逆序） | `inner cleanup,outer cleanup,after nested break,done,total: 3` | 同左 | 同左 |
| `p4/t15_nested_resume`（头/中/尾交错） | `head 1,got 1,tail 1,head 2,got 2,tail 2` | 同左 | 同左 |
| 临时探针：break 时生成器 finally 抛错 | `caught: cleanup-error` | 同左（修复后） | 同左 |
| 临时探针：async for break/全量清理 | `1,2` | 同左 | 同左 |

修复前基线：T17 IL 只输出 `1` 后 NRE；T15 IL 缺 break 清理（函数内 for-in）；VM 只在全量耗尽时清理，提前退出无 finally；解释器 async for break/full 不执行生成器体 finally（临时探针输出 0）。

回归落位：
- `Old8Lang.Tests/Compiler/Collections/GeneratorDisposalTests.cs`（3 条，`[Collection("Sequential")]`，三模式各跑；含四出口、推进异常、continue、嵌套逆序、Dispose 抛错、T17 恢复、async 清理）。
- `TestFiles/InterpreterTests|CompilerTests|VirtualMachine/generator_forin_cleanup.old8`（8 组断言）、`generator_forin_resume.old8`（T17）、`async_generator_forin_cleanup.old8`，九份文件均按模式跑通。
- 既有 `TestFiles/CompilerTests/Async/AsyncGeneratorTests.cs::AsyncGenerator_GeneratorWithLazyEvaluation_EvaluatesLazily` 按冻结契约改为「break 释放生成器、不可跨循环续读」，原断言 callCount 因函数局部变量在顶层不可见而移除。

验证命令：
```bash
dotnet build Old8Lang.sln
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~GeneratorDisposalTests"        # 3/3
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Generator|FullyQualifiedName~Async|FullyQualifiedName~ForIn"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~VirtualMachine|FullyQualifiedName~Generator"   # 1293/1293
```

G4 收口回归（最新 Close/Dispose 语义改动后）：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Generator|FullyQualifiedName~Async|FullyQualifiedName~ForIn"` → **517/517 通过，0 失败**（19s）。G4 标记完成。

## 11. P5（G5：T08 对象解构）实施记录

### 改动

- `Old8Lang.Runtime/Execution/ObjectDestructuringRuntime.cs`（新增）：对象解构字段读取统一入口。`AnyLangValue`/`BytecodeObjectInstance`/`LangObject` 三态实例按解释器基线直接读实例字段；缺失键抛 `NameError`，右侧非对象抛 `TypeError("对象解构赋值右侧必须是对象类型")`。
- `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs`：删除失效的 `AnyLangValue.GetPropertyValue` 反射绑定，改为调用 `ObjectDestructuringRuntime.GetField`；新增 `EmitDestructuredObjectFieldStore`，按共享捕获槽 / 捕获局部（显示类字段）/ 类字段 / 形参 / 已有局部 / 新变量六路写入，并用 `IlTypeCoercion` 保持既有 IL 赋值类型语义。
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Basic.cs`：新增 `object_destruct` 赋值左侧分支——RHS 单次求值进临时槽，逐属性 `CallNative "__object_destruct_field"`，显式别名 `_` 只 Pop；目标绑定级联新增 `IsClassField` 分支（`this.field <- value`，与普通赋值一致）。
- `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.FunctionCall.cs`：新增原生入口 `__object_destruct_field`，转调 `ObjectDestructuringRuntime.GetField`。

### 冻结契约（与解释器基线一致）

1. 字段读取直读实例字段数据，不调用方法、不检查可见性。
2. 缺失键抛 `NameError`；显式别名目标 `_` 仍执行读取，缺失同样抛错，读取成功则丢弃不绑定。
3. 右侧非对象抛 `TypeError`。
4. 按语法顺序逐项赋值，中途失败保留已完成赋值（部分赋值）。
5. 右侧表达式只求值一次（IL/VM 先存临时槽；用全局列表副作用验证求值次数为 1）。

### 验证

```bash
dotnet build Old8Lang.sln    # Build succeeded
# 三模式 .old8 同一程序，输出均为 Alice/30/Alice/missing-caught/30/rhs-type-caught/discard-missing-caught/Alice/1
dotnet run --project Old8Lang.App --no-build -- -f  TestFiles/InterpreterTests/object_destructuring.old8
dotnet run --project Old8Lang.App --no-build -- -il TestFiles/CompilerTests/object_destructuring.old8
dotnet run --project Old8Lang.App --no-build -- -vm TestFiles/VirtualMachine/object_destructuring.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~ObjectDestructuringTests"   # 2/2 通过（IL 验证保持开启）
```

- 新增 `Old8Lang.Tests/Language/ObjectDestructuringTests.cs`：`ObjectDestructuring_ReadsDiscardsAndErrors_AcrossThreeModes`、`ObjectDestructuring_AssignsClassFieldTarget_AcrossThreeModes`。
- 新增三模式 `.old8`：`TestFiles/InterpreterTests|CompilerTests|VirtualMachine/object_destructuring.old8`。
- 既有 `TestFiles/CompilerTests/discard_destructuring.old8` 此前受 T08 IL 缺陷影响，现已通过（输出 7/9/1/3/4/6/10）。
- 探针中确认的与 T08 无关的既有 IL 缺口（函数返回全局对象+成员访问无效 IL、方法内字段赋值不回写、同步闭包捕获外层参数失败）已记录到 `changes/Todo.md`「G5 实施中发现的三端差异」。

## 12. P5（G5：T14 IL 立即列表推导）实施记录

### 改动

- `Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs`：
  - `VisitListComprehension` 从「只 `newobj List<object>()`」的空壳改为真实实现：创建结果局部 → `EmitComprehensionLevel` 逐层枚举 → 返回前 `Ldloc` 结果。
  - `EmitComprehensionLevel`：内联原生 IL 枚举循环（`GetEnumerator`/`MoveNext`/`Current`），循环变量经 `EmitDestructuredStore` 绑定（与 for-in 同一存储六路语义），条件不满足 `Brfalse` 到 `continue`，嵌套 `for` 子句递归展开（来源可依赖外层变量），叶子投影装箱后 `List<object>.Add`。
  - `EmitComprehensionElementConversion`：int 数组/泛型集合拆箱回装箱；新增字符串来源分支——非泛型枚举 `Current` 的装箱 `char` 调 `ToString()` 转单字符 string，对齐解释器语义。
  - 不包 try/finally：CLR 要求受保护区域入口为空栈，而推导式可能作为调用实参在非空求值栈上展开；解释器与 VM 的推导式同样不在投影异常路径释放枚举器，三端语义保持一致（枚举器释放缺口仍记录于 `changes/Todo.md`）。

### 冻结契约（与解释器/VM 一致）

1. 立即求值：推导式构造完成时投影与筛选副作用已全部发生（全局计数验证 `events.Count() == 3`）。
2. 结果类型与列表字面量一致：`List<object>`，动态列表异构、统一装箱；`TypeInferenceVisitor.VisitListComprehension` 已返回 `List<object>`。
3. 嵌套 `for` 子句按外层在前的笛卡尔展开；内层来源可引用外层循环变量。
4. 循环变量 `_` 合法（不建立绑定）。
5. 投影异常向外传播，可被 `try/catch` 捕获。
6. 字符串来源的循环变量是单字符 string（`c.ToUpper()` 可用），与解释器一致。
7. 推导式可内联用于调用实参、条件表达式与赋值右侧。

### 验证

```bash
dotnet build Old8Lang.sln    # Build succeeded
# 三模式 .old8 同一程序，输出均为
# 3/2/6/5/10/4/13/24/15/3/3/1/3/if-ok/5/H/O
dotnet run --project Old8Lang.App --no-build -- -f  TestFiles/InterpreterTests/list_comprehension_eager.old8
dotnet run --project Old8Lang.App --no-build -- -il TestFiles/CompilerTests/list_comprehension_eager.old8
dotnet run --project Old8Lang.App --no-build -- -vm TestFiles/VirtualMachine/list_comprehension_eager.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~ListComprehension"   # 70/70 通过
```

- 新增 `Old8Lang.Tests/Language/ListComprehensionEagerTests.cs`：三模式同一程序，断言投影、筛选、嵌套 for、外层变量、副作用时序、异常传播、内联 `.Length` 与条件使用（xUnit 内联 `Assert` 实参形态因下述 VM 缺口改为先赋值再断言）。
- 新增三模式 `.old8`：`TestFiles/InterpreterTests|CompilerTests|VirtualMachine/list_comprehension_eager.old8`。
- 回归：既有 `TestFiles/CompilerTests/19_list_comprehensions.old8` 现在与解释器输出一致（含嵌套推导式投影、字符串来源、元组与二维列表）；既有 `Old8Lang.Tests/Compiler/Collections/ListComprehensionTests` 等 70 个推导式用例全部通过。`Run_ListComprehensionStringTransform` 此前因空壳只是假通过，本次经字符串元素转换后真实通过。
- 探针中确认的与 T14 无关的既有缺口已记录到 `changes/Todo.md`「G5 实施中发现的三端差异」：VM 嵌套推导式作为投影结果为空、VM 推导式内联作为 `Assert.Equal` 实参参数错位、IL `for-in` 遍历字符串得到装箱 `char`。

## 13. P6（G6：T18 VM 深递归与测试宿主保护）实施记录

### 栈容量实测（macOS arm64，net10.0，deep(120)）

用临时控制台宿主（引用已构建的 Runtime/Syntax/Interpreter/VirtualMachine DLL，`new Thread(..., maxStackSize)` 运行同一条字节码程序）测得：

| 线程栈 | 结果 |
|---|---|
| 256KB / 512KB / 1MB | `Stack overflow.`，进程退出码 134 |
| 2MB | 通过，`result=120`，27.9ms |
| 4MB / 8MB / 16MB | 通过，28–36ms |

结论：深度 120 需要超过 1MB、不超过 2MB 的线程栈（每语言调用约 10–16KB 托管栈）；xUnit 工作线程默认约 1MB，正是基线崩溃原因。VM 引擎本身的递归帧开销未改动。

### 改动（只修测试执行边界）

- 新增 `Old8Lang.Tests/VirtualMachine/Performance/VmDeepRecursionChildTests.cs`（`Category=Performance`）：在 **16MB 专用栈线程**（实测下限的 8 倍）上执行原 `deep(120)` 程序，断言结果 120 与 <3s 阈值，阈值与深度均未改小。
- 重写 `VMEdgePerformanceTests.Edge_DeepRecursion_CompletesAndReturnsExpected` 为**子进程隔离**：调用 `dotnet test --no-build -c <当前配置> -f <当前 TFM> --settings performance.runsettings --filter FullyQualifiedName~VmDeepRecursionChildTests`，180s 超时、捕获 stdout/stderr、`Kill(entireProcessTree)`，父测试断言子进程退出码为 0 且摘要含 `Failed: 0, Passed: 1,`（防止过滤器失灵时零用例也算通过）。子进程失败信息附带 `RuntimeInformation` 的 RID 与框架版本。
- 其余两个 VMEdge 用例不动。

### 验证

```bash
dotnet build Old8Lang.Tests/Old8Lang.Tests.csproj    # Build succeeded
# 子进程执行体单独运行（进程内 16MB 专用线程）
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~VmDeepRecursionChildTests"                       # 1/1 通过
# 父测试（内部再起 dotnet test 子进程，实测嵌套调用约 1s）
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~VMEdgePerformanceTests.Edge_DeepRecursion"       # 1/1 通过
# VMEdge 全类 + 子执行体
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings \
  --filter "FullyQualifiedName~VMEdgePerformanceTests|FullyQualifiedName~VmDeepRecursionChildTests"  # 4/4 通过
```

- **故障路径实测**：临时把子执行体栈降到 1MB 后运行父测试，子进程报 `Stack overflow.`（exit=1），父测试以 `深递归子进程失败 (exit=1, osx-arm64, .NET 10.0.0)：…` 正常失败，**外层测试宿主未崩溃**；随后恢复 16MB，测试重新通过。
- **完整性能档（验收门禁）**：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings` → **Passed 209 / Failed 0 / Skipped 0（27s）**。基线此前在 `Passed 171` 处 `Stack overflow.`、`Test Run Aborted.`，本次首次整体跑绿。
- 引擎残余限制：默认 1MB 工作线程仍不支持 depth 120；若产品要求默认线程支持该深度，需要单独的显式帧调度改造（design.md §7 第二层），本轮未做，已在 `changes/Todo.md` T18 条目中记录。

## 14. P7（G7：T09 async eager 启动）实施记录

改动（工作区）：
- `Old8Lang.Runtime/Execution/AsyncStartupSignal.cs`（新增）：`AsyncStartupSignal`（一次性放行闸门）+ `AsyncStartupContext`（`AsyncLocal` 承载当前异步体信号，闭包/克隆管理器可见，避免漏触发导致调用方永久等待）。
- `Old8Lang.Runtime/.../Async/AsyncFuncLangValue.cs`：`RunAsync` 由 `Task.Run` 改为专用后台线程立即执行执行体；发起线程 `WaitUntilStarted()` 后才返回 `TaskLangValue`。执行体完成/抛出时经 `TaskCompletionSource` 结束任务，`finally` 放行信号。
- `Old8Lang.Interpreter/Visitors/InterpreterVisitor.Expressions.cs`：`VisitAwaitExpression` 仅在 `Task` 未完成（真正会阻塞）时 `AsyncStartupContext.Signal()`；已完成的 await 继续同步执行。
- `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.CallDispatch.cs`：`StartAsyncFunctionTask` 同上改为专用线程 + 闸门。
- `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Async.cs`：`OpCode.Await` 对未完成的 `TaskLangValue` / 存活的 `VMThreadLangValue` / 未完成 `Task` 放行信号。

冻结契约（design.md §8）：eager——调用同步执行到首个实际挂起点（未完成目标的 await）；已完成任务不强制切换线程；挂起后的调度顺序不做保证。解释器/VM 的 await 仍是阻塞等待（非协程挂起），因此“实际挂起点”= 首次会阻塞的 await；异步生成器路径不在本项范围。

兼容性清单：
- `RunAsync` 全部调用点（解释器调用链、模块函数、`spawn`、异步序列回调、`IlRuntimeFunctions`）行为保持：返回 `TaskLangValue` 可 await；差异仅在调用返回前同步段已执行。
- 既有 async 相关 xUnit 426 条全部通过；三模式对齐用例（TaskCompletionSource/CancellationTokenSource）无回归。

验证：

```bash
dotnet build Old8Lang.sln                                                            # Build succeeded
dotnet run --project Old8Lang.App -- -f|-il|-vm .../artifacts/p0/t09_async_startup.old8
# 修前 f=0、vm=0、il=1；修后三模式均输出 1
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Async"  # 426/426 通过
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~AsyncEagerStartTests"  # 2/2 通过
```

- 新增三模式用例 `TestFiles/InterpreterTests|CompilerTests|VirtualMachine/async_eager_start.old8`，输出 `sync:1 / final:2:2 / completed:2 / outer:2`（三模式一致）。
- 新增 `Old8Lang.Tests/Language/AsyncEagerStartTests.cs`：`TaskCompletionSource` 受控挂起点（不依赖 Sleep）验证同步段先于返回、挂起后恢复；已完成 await 保持同步。
- 附加验证（未入库）：异步体内经 lambda await，f/vm 正常；IL 编译成功但整体无输出，属既有 IL lambda-await 缺口，已记入 `changes/Todo.md`，本次不改。

## 15. P7（G7：T13 void await 与语言 null 区分）实施记录

冻结契约（design.md §8）：void 与语言 null 不同；无返回值 async 的 await 产生 void，`??` 不触发右侧；IL 在 CLR 表示边界用统一 sentinel（`VoidLangValue.Instance`），显式 `return null` 仍是语言 null。

根因与修复：
- 解释器/VM 的裸 `return` 被解析为 `ScalarLiteralExpression(LiteralKind.Void)`；VM 的 `VisitVoidLangValue` 原先发出 `LoadNull`（注释「Void表示为null」），导致裸 `return` 产生语言 null，`??` 误触发右侧。修复 `VisitReturnStatement`（`BytecodeVisitor.Statements.ControlFlow.cs`）：裸 `return` 与 void 字面量改发 `ReturnVoid`，其余表达式仍 `Return`。
- IL 的异步状态机对 `returnType == void` 的路径原先 `Ldnull`；修复 `AsyncStateMachineGenerator`：`EmitReturn`/`EmitReturnInternal` 的 void 隐式完成路径改发 `VoidLangValue.Instance` 单例字段，显式返回值路径不变。

验证：

```bash
dotnet build Old8Lang.sln                                                            # 0 Error(s)
dotnet run --project Old8Lang.App -- -f|-il|-vm TestFiles/{InterpreterTests,CompilerTests,VirtualMachine}/async_void_await.old8
# 三模式一致输出：F / a: / b: / c: / d:rhsD / e:
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~AsyncVoidAwaitTests"   # 2/2 通过
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Async"                 # 430/430 通过
./TestFiles/run_vm_tests.sh --no-build                                                                # 168/168 通过
```

- 新增三模式用例 `async_void_await.old8`（fall-through / 裸 return / `-> void` return / 显式 `return null` / relay 五条路径，`??` 求值次数计数）。
- 新增 `Old8Lang.Tests/Language/AsyncVoidAwaitTests.cs`：五路径三模式断言 + void 作为参数传递保持 void。
- 验证中发现解释器拒绝把 `null` 返回给 `-> object` 注解函数（IL/VM 接受），属既有解释器类型检查缺口，按硬规则 6 记入 `changes/Todo.md`，本次不改；用例改用无注解 `return null`。

## 16. P7（G7：T10 lock 绑定语义三模式一致）实施记录

冻结契约（design.md §8）：锁定标记按**绑定**保存，与包装器 `LockedVariableLangValue` 的同步对象相互独立；被锁绑定不可 `del`（解释器运行期可捕获，IL/VM 在编译期拒绝）；参数遮蔽产生的新绑定不继承标记；同一绑定多次 `lock` 与非标识符实参均合法；块作用域退出释放标记（解释器）；包装器读写与原子操作按模式验证。

根因与修复：
- **根因**：源码 `lock(x)` 解析为 `CallExpression`，`Instance` 只在编译期由适配层产生；最初的 IL/VM 预扫描只匹配 `Instance`，导致函数体（先于顶层语句编译）里的 `del` 检查看不到锁定名。修复 `LockedBindingAnalysis.CollectTopLevelLockedNames`（Runtime），同时识别 `CallExpression` / `FunctionCallExpression` / `Instance` 三种形态。
- **IL**：`GlobalVariableScope` 增加 `LockedNames`，`Compiler.CompileCore` 在 `GlobalVariableAnalysis.Analyze` 后注入预扫描结果；`LockFunction.GenerateIlInternal` 登记锁定名；`VisitDelStatement` 对锁定名抛「不能删除被锁定的变量」。
- **VM**：`BytecodeCompiler` 增加 `_lockedGlobals` 与 `Scope._lockedNames`/`TryGetBindingScope`；`Compile` 在 `PreprocessGlobalVariables` 后注入全局锁定名；`VisitDelStatement` 在字节码生成期拒绝。
- **解释器**：`VariateManager.LockedScopes` 与 `Scopes` 平行，`DeleteVariable` 在找到绑定的作用域层级检查锁定标记；块作用域退出即销毁标记；参数产生函数局部绑定，遮蔽独立。
- **T16 回归修复**：T16 的用户绑定优先守卫把解释器预注册的静态类单例（`Assert` 等）误判为用户遮蔽，阻断同名内置函数。`Instance.TryExecuteGlobalFunction` 增加 `IsPreRegisteredBuiltinObject` 排除（Task/Thread/TaskScheduler/CancellationTokenSource/TaskCompletionSource/Assert/TestRunner/Mock），普通用户绑定仍优先（`double <- 3; double(5)` 依旧抛错）。

验证：

```bash
dotnet build Old8Lang.sln                                                                      # 0 Error(s)
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~LockBindingTests"  # 8/8 通过
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~BuiltinShadowingTests|FullyQualifiedName~LockBindingTests|FullyQualifiedName~DiscardAndDeleteTests"  # 69/69 通过
cd TestFiles && ./run_interpreter_tests.sh --no-build   # lock 过滤套件 5/5 通过（含 Async 锁定用例与 lock_binding_semantics.old8）
```

- 新增 `Old8Lang.Tests/Language/LockBindingTests.cs`（8 条）：三模式拒绝 del（同作用域 + 函数内删全局锁定名）；参数遮蔽；多次 lock 与表达式实参；解释器包装器读写/原子操作；IL 包装器 Value/Get/Set/Add；解释器块作用域释放标记；每次调用独立标记。
- 新增 `TestFiles/InterpreterTests/lock_binding_semantics.old8`（成功用例，输出 `locked-rejected/9/0/block-exit-ok/multi-lock-ok/5/5/6/9/8`），`TestFiles/CompilerTests/lock_del_error.old8`、`TestFiles/VirtualMachine/lock_del_error.old8`（期望失败，权威断言在 xUnit）。
- 探针矩阵 p1–p10 全部在三模式复验：同作用域 del 拒绝（p1/p3）、函数内删全局锁定名拒绝（p2）、函数局部锁定（p4）、参数遮蔽（p8d）、类型声明写回全局（p8b）、多次 lock 与表达式实参（p5/p9）、包装器三模式能力（p6/p9b）均符合契约。

模式差异（已记录，待 P9 同步 MODE_SUPPORT）：
- 解释器块作用域变量退出即销毁，同名新绑定不继承锁定标记；IL/VM 采用按名字的函数/程序级绑定模型（块内变量退出后仍可见，p10 三模式输出 `1` vs 解释器 `NameError`），同名即同一绑定，标记保留到编译单元结束。这是绑定模型差异而非锁定实现缺口。
- 包装器成员能力的既有缺口：IL 不支持 `.Increment()/.Decrement()`；VM 的 `LoadField`/成员方法派发未覆盖 `LockedVariableLangValue`（`.Set` 等报 `MethodNotFoundError`）。均记入 `changes/Todo.md`，本次不改。

## 17. P8（G8：T19/T20 finally 完成状态）实施记录

冻结语义（design.md §9）：finally 正常完成时，其中的 return/break/continue 生效；异常展开期间只结束 finally 体，异常优先继续传播。优先级固定为**异常 > return > break/continue**。

### 17.1 T20：解释器 finally 完成标志泄漏

- **根因 1**：`TryStatementRuntimeExtensions.RunStandard/RunGeneratorContext` 在异常穿越 finally 时不保留进入前的完成状态，finally 内的 return/break/continue 标志漏到外层 catch 后续语句，导致 catch 只执行首条语句后静默退出。
- **根因 2**：`FuncLangValue.Execution` 在 finally/catch 边界未按「异常优先」恢复 return 标志。
- **修复**：异常在途时保存并恢复 `manager.IsReturn/Result` 与 `ControlFlowManager.BreakFlag/ContinueFlag`，finally 内 return/break/continue 只结束 finally 体。

### 17.2 T19：IL 支持 finally 内 return/break/continue

- **CLR 约束**：不能在 finally 处理器内 `leave`，必须先以合法的 `endfinally` 退出，再在 try 语句结束后执行真实转移。
- **实现**（Compiler 后端）：
  - `LocalManager.FinallyCompletionContext`：`ReturnFlag`（int）、`LoopKind`（0 无 / 2 break / 3 continue）、`EndLabel`、`OuterBreakTarget`、`OuterContinueTarget`；配套 `FinallyCompletionStack` 与 `FinallyExitLabels` 栈。
  - `VisitReturnStatement`：语言层 finally 内的 return 不再抛 `CompilerException`，改写完成标志后分支到 finally 结束标签（嵌套构造内用 `Leave` 到构造结束标签）。
  - `VisitBreakStatement`/`VisitContinueStatement`：目标循环与当前 finally 上下文一致时写 `LoopKind` 并安全转移，不再直接 `Br/Leave` 外层标签。
  - `VisitTryStatement`（同步路径）：声明完成标志局部并压栈编译 finally；`EndExceptionBlock` 之后按完成标志分派真实转移；嵌套在 finally 中的 try 结束后先检查外层完成标志并跳过剩余语句；异常在途时 CLR 展开直接跳过分派，天然满足异常优先。
- **保留限制（by design，写入 MODE_SUPPORT）**：生成器与「含 await 的 async 状态机」路径的 finally 内 return 仍按 IL 编译错误处理（解释器/VM 允许），根因是状态机 finally 生成不经过上述上下文。

### 17.3 探针矩阵（三模式对照）

| 探针 | 语义 | 解释器 | IL | VM |
|---|---|---|---|---|
| pA_return_normal | finally 无完成转移，正常返回 | 一致 | 一致 | 一致 |
| pB_override | try return 1 + finally return 2 | f1:2 / g1:4 | 同左 | 同左 |
| pB2_return_break | 待返回 + finally break | 1（return 优先） | 1 | 1 |
| pB5_return_inner_finally | 内层 finally return | 5 | 5 | 5 |
| pB6_break_on_exception | 异常 + finally break | 异常优先 | 异常优先 | 异常优先 |
| pC_exception_priority | 异常 + finally return | `catch-1:orig` / `catch-2:after=0` | 同左 | 同左 |
| pD_nested | 嵌套 finally + 计数 | f5:5 / hits:1 | 同左 | 同左 |
| pE_break_finally / pF_continue_finally | 正常完成时 break/continue | 生效 | 生效 | 生效 |
| pG_catch_after | 外层 catch 全部语句 + try 后语句 | `c1:orig` / `c2` / `after:1` | 同左 | 同左 |
| pH_same_function | 同函数内 finally return 不截断外层 | `a:x` / `b` / `c` | 同左 | 同左 |
| gen_finally | 生成器 finally 正常执行 | total:3 | total:3 | total:3 |
| gen_finally_return | 生成器 finally 内 return | total:3 | 编译错误 | total:3 |
| async_sync_finally_return | async（finally 无 await）return | r:2 | 编译错误 | r:2 |

已记录的既有分歧（不改，见 `changes/Todo.md`）：
- pB3/pB4（待 break/continue + finally return）：解释器 return 优先（f:2），IL/VM break/continue 优先（f:999）。
- async_await_finally_return（finally 内含 await）：解释器 r:1 vs IL/VM r:2，HEAD 基线同此。
- IL 形参算术赋值 `i <- i + 1` 写新局部、循环条件读旧值导致死循环（既有缺口，测试已改用局部计数规避）。

### 17.4 永久用例与实测

```bash
dotnet build Old8Lang.sln                                                                    # 0 Error(s)
# 三模式 .old8（InterpreterTests / CompilerTests / VirtualMachine 各一份）
dotnet run --project Old8Lang.App --no-build -- -f|-il|-vm TestFiles/InterpreterTests/finally_completion_state.old8
# 三种模式均输出 finally completion state ok，rc=0
cd TestFiles
./run_interpreter_tests.sh --filter finally --no-build    # 4/4（finally_completion_state / finally_return_override / finally_return_r2 / finally_self_catch_r2）
./run_compiler_tests.sh  --filter finally --no-build      # 5/5（新增 finally_completion_state、finally_return_r2）
./run_vm_tests.sh        --filter finally --no-build      # 4/4
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~FinallyCompletionSemanticsTests"  # 6/6
```

- `finally_completion_state.old8`：正常完成 + finally return、break/continue、待返回 + break、异常 + finally return（多语句 catch 与 try 后语句，覆盖 T20）、异常 + finally break、defer 与 finally-return 共存；三种模式输出一致。
- `finally_return_override.old8`：决策表 f1/g1/f2/g2/f3/f4/f5/hits，三模式一致。
- `finally_return_r2.old8` 由「仅解释器/VM」补入 `TestFiles/CompilerTests/`，IL 已通过。
- 新增 `Old8Lang.Tests/Compiler/FinallyCompletionSemanticsTests.cs`（6 条）：覆盖决策表、重复调用状态隔离、多语句 catch、嵌套 finally、生成器/async 的 IL 拒绝（解释器/VM 允许）。
- 回归：编译器 `.old8` 全量 245/245；compiler 过滤 finally/try/defer 全部通过（P8 期间实测）。

## 18. P9 最终收口（2026-12-08）

### 18.1 全量 `.old8` 四级套件

| 套件 | 结果 | 备注 |
|------|------|------|
| Syntax（`-s`） | 121/121 | `run_syntax_tests.sh --no-build` |
| Interpreter（`-f`） | 285/285 | 对齐 T09 eager 契约后重跑（见 §18.3） |
| Compiler（`-il`） | 252/252 | 含 `finally_return_r2.old8` |
| VM（`-vm`） | 176/176 | |

另直接复跑 Todo 原文最小复现（当前 `App.dll`）：
- T06（静态方法带参调用）：三模式均输出 `3`，退出码 0。
- T01（形参同名污染顶层全局）：三模式均输出 `T01-ok`。
- T02（可空返回/可空传参）：三模式均输出 `null`、`7`。

### 18.2 全量 xUnit（默认档 / Architecture / 性能档）

| 套件 | 结果 | 命令 |
|------|------|------|
| 默认档 | 7808 通过 / 0 失败 / 3 跳过（总 7811），exit 0 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` |
| Architecture | 74/74 通过，exit 0 | `dotnet test ... --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` |
| 性能档 | 209/209 通过，exit 0 | `dotnet test ... --settings Old8Lang.Tests/performance.runsettings` |

默认档 3 条跳过均为既有 `[Skip]` 用例（深递归/栈溢出 xUnit 直跑场景，已由 G6 子进程隔离替代）。

### 18.3 P9 期间发现并修复的两处问题

1. **IL 动态索引写回漏形参槽**（`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs` `VisitSetStatement` 的 `typeof(object)` 分支）：
   `GlobalVariableAnalysis.CollectIdentifiers` 改为作用域感知后，`OperatorOverloadTests.IndexOperators_GetItemAndSetItem_AllThreeModes` 暴露出「空列表提升为字典时 `SetObjectItem` 返回新集合，但旧写回只处理局部变量与全局槽」。补 `ArgumentIndices → Starg` 分支后单测通过。该修复属于 G1/T01 作用域感知分析的连带回归处理，被 `CrossModeDefectsRegressionTests` 与全量默认档覆盖。
2. **`async_awaitasync_comprehensive_test.old8` 测试 2 与 T09 契约冲突**：旧用例用 `Sleep(500)` 后断言 200ms 内任务未完成，但在 eager 启动契约下 `Sleep` 会在调用返回前同步跑完。改为 `await Task.Delay(500)` 构造真实挂起，超时断言后再 `await task2` 验证挂起任务仍能正常返回 `TooLate`；单文件退出码 0，输出 `Task(Status: Pending)`。
