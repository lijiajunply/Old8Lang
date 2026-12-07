# 弃元与变量删除：测试计划与记录

## 1. 当前状态

2026-12-07：P0–P4、R1（`_` 只能作为弃元）与 R2（`_` 也不能作为成员/属性名）已实现并按下述记录验证；四级测试顺序（语法 → 解释 → IL → VM）逐级通过。`??`、`?.` 未开始，见第 6 节。全量默认档与 Architecture 的最新数字见 §5.3 与 §5.8。

## 2. 用例矩阵

| 组 | 必测内容 |
|---|---|
| 语法 | 独立／解构弃元、重复与嵌套弃元、Lambda 弃元参数；del 单变量；拒绝成员／索引／批量删除及缺失目标 |
| 名称兼容 | `_` 在赋值／解构／形参／循环变量／catch／using／select 绑定位置一律为弃元且不可读取；带类型注解的 `_` 声明解析期拒绝；`_name`／`__`；成员/属性名 `_`（字段、方法、类型名、枚举成员、`obj._`、对象解构键）解析期拒绝；普通字典键 `d["_"]` 保留 |
| 弃元执行 | 右侧仅求值一次、副作用／异常保留、void 与非 void、await 显式等待、解构校验保留、别名弃元 `{name: _}` 不被误判 |
| 删除基础 | 局部／参数／全局、null 与已删除区别、未知变量／重复删除错误、重新赋值、类型约束、函数值变量 |
| 名称屏障 | 最近可见绑定、删除后不暴露外层／模块／内置同名符号、只读与锁定保护、不允许删除声明与内置符号 |
| 控制流 | 条件删除及合流、循环回边、异常／catch／finally／defer、删除失败后状态不变 |
| 闭包 | 内外双向删除与恢复、逃逸闭包、多个闭包共享、独立调用／循环每轮绑定隔离 |
| 状态机 | await 前后、yield 前后、生成器克隆、结束／提前退出及清理 |
| 后端路径 | IL 类型化槽、全局、捕获及状态机字段；VM 快速／备用／调试执行、字节码序列化往返及版本处理 |
| 工具 | 弃元不进普通符号及捕获列表、`_` 在任何作用域都没有符号、del 高亮和源位置、可证明的删除后使用诊断 |
| 引用与开销 | 缓存不返回旧值；别名存活与无根可回收分别验证；无 del 变量访问对照；弃元不分配命名槽位 |

错误验证检查错误类别及源位置；不要仅比较三端异常包装文本。静态分析无法确定的删除后使用由运行时检查，LSP 诊断不替代后端语义。

## 3. 测试顺序与命令

每阶段严格遵循：语法 → 解释 → IL → VM，前一级失败不得进入下一级。

```bash
dotnet build Old8Lang.sln

# 语法（-s）→ 解释（-f）→ IL（-il）→ VM（-vm），本组实际用例：
dotnet run --project Old8Lang.App -- -s  TestFiles/SyntaxTests/discard_and_del_syntax.old8
dotnet run --project Old8Lang.App -- -f  TestFiles/InterpreterTests/discard_assignment.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/discard_assignment.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/discard_assignment.old8
# del 组同构，模板为 {del_restore,discard_destructuring,discard_lambda_params,...}.old8

cd TestFiles
./run_syntax_tests.sh && ./run_interpreter_tests.sh && ./run_compiler_tests.sh && ./run_vm_tests.sh
cd ..

dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~DiscardAndDelete"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
```

用例注释使用 `//`，输出使用 `PrintLine`；期望失败的 `.old8` 文件最后一行写 `error`。IL 用例补齐所需类型注解。本特性未新增 AST 节点（复用赋值/解构/Lambda 参数与独立 Del 语句），`IVisitor` 已含对应方法。

## 4. 内存和性能方法

- 先断言完整结果及副作用，再衡量分配和可回收性，三者分开报告。
- 优先检查生成 IL、字节码及命名槽位，证明弃元没有普通绑定；必要临时槽位不视为失败。
- 使用隔离方法与弱引用测试旧值失去根后的可回收性，避免测试局部变量或 JIT 生命周期干扰；保留别名的用例必须证明对象仍可用。
- 保留闭包／生成器本体但删除共享绑定时，验证缓存及状态机没有冗余持有旧值；独立合法快照另行判断。
- 同步分配测量预热后使用当前线程分配计数；异步／跨线程场景不能套用同一指标。
- 不以全进程 GC 内存净增量为正或立即下降作为正确性标准。
- 墙钟、GC、分配及并发测试标记 Category=Performance，显式使用 performance.runsettings；确需默认档的粗阈值用例才使用 PerformanceSmoke。
- 比较有／无 del 的同负载版本，记录运行配置、预热、重复次数、分配与耗时；不预设收益比例。

## 5. 实测记录

### 5.1 环境与构建

- 环境：macOS（arm64，Apple Silicon），.NET 10，Debug 构建，2026-12-07。
- `dotnet build Old8Lang.sln`：Build succeeded，0 Error(s)；6 条 VSTHRD 分析器警告均为测试项目既有代码，与本次改动无关。

### 5.2 模式脚本（TestFiles 四级顺序）

先按语法 → 解释 → IL → VM 顺序逐级推进本组用例，四级全部通过后才更新下一模式的用例；随后整套脚本回归：

| 脚本 | 结果 | 说明 |
|---|---|---|
| `run_syntax_tests.sh` | 104 / 104 通过 | `discard_*` 12 个（含 10 个期望失败：带类型注解声明、R2 的 9 个成员/属性名负例）；含 `discard_and_del_syntax.old8`（弃元赋值、元组/嵌套/对象解构目标、具名函数与 Lambda 下划线形参、`for _ in`、`del` 基本语句） |
| `run_interpreter_tests.sh` | 231 / 231 通过 | `discard_*` 19 个（含 14 个期望失败：读取 `_`、Lambda/具名函数形参读取 `_`、带类型注解声明、元组解构缺元素、R2 的 9 个成员/属性名负例）、`del_*` 18 个（含 13 个期望失败） |
| `run_compiler_tests.sh` | 200 / 200 通过 | `discard_*` 19 个（含 14 个期望失败）、`del_*` 19 个（含 12 个期望失败），覆盖只读拒绝、函数声明拒绝、async/生成器、defer/finally、闭包 |
| `run_vm_tests.sh` | 123 / 123 通过 | `discard_*` 19 个（含 14 个期望失败）、`del_*` 16 个（含 11 个期望失败） |

以上为 R2 完成后的整套回归（2026-12-07）：四级 104 / 231 / 200 / 123 全部通过。

### 5.3 xUnit

- 定向筛选 `FullyQualifiedName~DiscardAndDelete`：**68 / 68 通过**（含语言语义与 LSP 用例，其中 11 条为 R2 新增事实）；全量为下条。
- 全量默认档 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`：**7,726 通过 / 0 失败 / 3 跳过**（共 7,729；跳过项为既有用例）。
- Architecture `--filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：**73 / 73 通过**。

`Old8Lang.Tests/Language/DiscardAndDeleteTests.cs` 覆盖：

- 弃元：`_ <- expr` 只求值一次且无可读绑定、右侧异常照常传播、void 调用仍执行副作用、读取 `_` 报错、Lambda 与具名函数形参（含单个 `_`）全为弃元且不可读取、元数校验、`_name`／`__` 保持普通标识符、`for _ in` 与 `async for _ in` 循环变量为弃元且不可读取、带类型注解的 `_` 声明解析期报错、`catch (_)` 不建立绑定。
- 异步弃元：`_ <- await bump()` 三模式均执行副作用且不创建绑定；未写 `await` 的 `_ <- bump()` 在 VM 字节码中不含 `OpCode.Await`（不隐式等待）。IL 与解释器/VM 的非 await 异步调用启动时机差异为既有行为，已记入 `changes/Todo.md`。
- 解构校验与对象键：`(a, _, c) <- (1, 2)` 在三种模式均抛 `INVALID_OPERATION_ERROR`（元组解构索引越界，`discard_tuple_missing_error.old8` 已补 IL/VM 模板）；解释器中 `{name: _}` 的别名 `_` 为弃元。属性键 `_` 已被 R2 改为解析期错误（见 §5.8）；IL/VM 对象解构本身为既有缺口，见 §5.9。
- del：删除后读取 / 重复删除 / 删除未声明名字报错；重新赋值恢复同一绑定；别名与对象内容不受影响；闭包观察删除与恢复；async 状态机与同步生成器跨挂起点恢复。
- 控制流：`if` 分支内删除后重新赋值恢复；重复删除失败被 catch 捕获后绑定仍可恢复（`ConditionalDelete_ThenRestore_WorksInAllThreeModes`、`FailedRepeatDelete_KeepsBindingRestorable`，对应 `del_conditional.old8`、`del_failure_state.old8` 三模式模板）。
- 函数值变量：`f <- () -> 42; del f; f <- () -> 7` 三模式恢复同一绑定；IL 下删除后创建闭包不再因作用域内存在已删除绑定而报错，删除后创建的闭包在恢复后读到新值（`Delete_FunctionValueVariableThenRestore` 与 `TestFiles/CompilerTests/del_function_value_restore.old8`）。
- 声明与导入保护：`del` 导入的模块绑定在解释器抛 `InvalidOperationError`（IL 编译期、VM 运行期拒绝）；类声明与内置符号三模式均拒绝（`DeletingImportedModuleBinding_FailsInAllThreeModes`、`DeletingClassDeclaration_FailsInAllThreeModes`、`DeletingBuiltinSymbol_FailsInAllThreeModes`，以及 `del_{import,class,builtin}_error.old8` 三模式模板）。
- 删除状态与 null 区分：`x <- null` 可正常读取与重新赋值；删除后读取或 `x == null` 抛 `VariableDeletedError`（`DeletedState_IsDistinctFromNullValue`、`ComparingDeletedVariableToNull_ThrowsVariableDeletedError`）。
- 结构：无 del 程序在 IL 反汇编与 VM 字节码中均**不含**删除指令／调用；含 del 程序分别包含 `DeletedBindingRuntime` 调用与 `DeleteLocal`/`DeleteGlobal` + `EnsureNotDeleted`；多下划线 Lambda 的 `_` 参数不出现在 VM 函数的 `CapturedVariables` 中（`DiscardLambdaParameters_AreNotCapturedInBytecodeClosures`）。
- 序列化：`.o8bc` 保存/加载后正常语义与「已删除」错误状态均保留。
- 工具：`VMDebugger` 单步 + `VMProfiler` 执行同一删除程序；`PersistedIlCompiler` 生成的 DLL 支持函数局部删除恢复，跨函数共享全局删除状态（`TargetInvocationException.InnerException` 为 `VariableDeletedError`）。
- 内存：解释器 `del` 后旧值失去根（`WeakReference` 在 GC 后死亡）；删除操作不影响别名持有的对象。
- 解析拒绝：`del obj.field`、`del a, b`、`del items[0]` 均在解析期报 `SyntaxError`。

LSP（`Old8Lang.Tests/LanguageServer/Services/DiscardAndDeleteLanguageSupportTests.cs`）：

- `del x` 的目标标识符出现在引用与重命名位置（`FindReferences` 3 处，含 `del` 行；重命名组 3 处）。
- 含弃元、嵌套解构与 `del` 的代码可正常解析，无诊断。
- 删除后读取诊断：语义分析器新增保守的同块直线检查，只在求值顺序可证明时报错（读取位于 `del` 之后，且此前不存在可能调用用户代码的表达式；赋值恢复、先行调用、嵌套块均不推断）。用例：`ProvableUseAfterDelete_IsReported`、`UseAfterDelete_AfterRestoringAssignment_IsNotReported`、`UseAfterDelete_WhenEarlierArgumentMayRestore_IsNotReported`、`UseAfterDelete_InNestedBlock_IsNotReportedFromOuterBlock`；其余情形仍以运行时检查为权威。
- 符号表：赋值、函数/async/方法形参、`for`/`for-in`/`async for-in` 循环变量与 Lambda 形参中的 `_` 在所有作用域都不进入符号表（`DiscardBindings_DoNotEnterOrdinarySymbolTable`、`UnderscoreBindings_NeverEnterSymbolTable`）。
- VS Code 语法高亮 `vscode-old8lang/syntaxes/old8lang.tmLanguage.json` 已把 `del` 加入 `keyword.control`。

### 5.4 CLI 语义探针（三模式逐条实测）

| 场景 | 解释 | IL | VM |
|---|---|---|---|
| `del` 只读变量 `x : const <- 1; del x` | 运行期报错 | 编译期 `CompilerException`（不能删除只读变量 'x'） | 字节码生成期 `InvalidOperationError` |
| 对象解构 `{name: n} <- obj`（不含弃元） | 正常（Alice / 30） | 编译期 `AnyLangValue类型缺少GetPropertyValue方法` | 字节码生成期「不支持的赋值左侧表达式类型: Operation」 |
| 元组/数组/嵌套解构弃元 | 输出 7 9 1 3 4 6 | 同左 | 同左 |
| 带注解全局变量删除后赋异类型 `x:int <- 1; del x; x <- "bad"` | `bad` | `bad` | `bad`（三模式一致：顶层不强制注解；属既有行为） |
| `del` 函数声明 | `NAME_ERROR` | 编译期 `CompilerException` | `INVALID_OPERATION_ERROR`（不能删除函数声明） |
| `del` 导入模块名（`import Time; del Time`） | 运行期 `INVALID_OPERATION_ERROR`（不能删除导入的符号） | 编译期 `CompilerException` | 运行期 `INVALID_OPERATION_ERROR`（不能删除导入的符号） |
| `del` 类声明（`class Person {…}; del Person`） | `NAME_ERROR` | 编译期 `CompilerException` | 运行期 `INVALID_OPERATION_ERROR`（不能删除类声明） |
| `del PrintLine`（内置符号） | `NAME_ERROR` | 编译期 `CompilerException` | `NAME_ERROR` |
| Lambda `(_:int, _:int)` 传 1 个实参 | `ArgumentError` | 编译期 `ArgumentError` | `ARGUMENT_ERROR` |
| `DEL x`（大写） | 解析为普通标识符 → 语法错误 | 同左 | 同左 |

对象解构与 async 闭包捕获属既有缺口，已记录到 `changes/Todo.md`，未在本次修改。

### 5.5 生命周期与工具路径

- 闭包：`del_closure.old8` 三模式通过；xUnit 覆盖删除与恢复对外层绑定双向可见。
- 删除后创建闭包（IL）：捕获快照覆盖整个词法作用域，已删除绑定以删除标记进入快照而不是在创建时报错；删除状态下创建不引用该绑定的闭包正常执行，恢复后新建闭包读到新值，未恢复时读取仍抛 `VariableDeletedError`。函数局部直线代码与 `if` 块内两种同构探针均通过（均为 `f() + x` 输出 7）。
- async / 生成器：`del_async_generator.old8`（IL）、`del_async_generator_defer.old8`（解释/VM）通过；错误路径 `del_async_read_error`、`del_async_twice_error`、`del_generator_resume_error` 三模式均按预期失败。
- defer / finally：`del_defer_finally.old8`（IL）通过，覆盖 defer 中读取、defer 内删除并恢复、finally 读取。
- VM 调试/分析：`VmDebuggerAndProfiler_ExecuteDeleteProgramIdentically` 通过（单步暂停计数 > 0）。
- 序列化：`DeleteSemantics_SurviveBytecodeRoundTrip` 与 `DeletedState_SurvivesBytecodeRoundTrip` 通过。
- IL 持久化：`PersistedDll_FunctionLocalDeleteAndRestore` 返回 20；`PersistedDll_GlobalDeleteStateSharedAcrossFunctions` 删除后读取抛 `VariableDeletedError`，恢复后返回 7。
- IL 结构：无 del 程序反汇编不含 `DeletedBindingRuntime`；含 del 程序包含之。
- VM 结构：无 del 程序所有函数指令不含 `EnsureNotDeleted`/`DeleteLocal`/`DeleteGlobal`；含 del 程序包含 `DeleteGlobal`（顶层全局）与 `EnsureNotDeleted`。

### 5.6 结构、内存与开销结论

- **弃元不分配命名存储**：`_ <- expr` 只求值一次且不创建可读绑定（三模式 xUnit 与 `.old8` 证据）；捕获分析不会把弃元登记为捕获名。
- **删除不保留旧值**：解释器删除后 `WeakReference` 可回收；IL/VM 删除把槽位置为哨兵/失效标记，不保留旧引用；别名持有的对象继续存活（`Delete_KeepsAliasesAndObjectContentsIntact`）。
- **无 del 时无普遍开销（独立结论）**：代码生成只为可删除名字发射检查——无 del 程序在 IL 反汇编与 VM 字节码中完全没有删除指令/调用；解释器仅在 `LocalManager.MayBeDeleted(name)` 为真时插入守卫，普通名字读取不增加有效状态检查。未预设或宣称任何百分比收益。
- 全量默认档的 PerformanceSmoke 用例随 §5.3 的全量运行一并执行。
- 本 change 未新增 `Category=Performance` 用例，因此不运行额外性能档；无 del 对照以 §5.6 的结构证据为准。

### 5.7 弃元规则收紧（R1，2026-12-07）

R1 把 `_` 从「上下文相关的普通绑定」收紧为「任何绑定位置都只是弃元」：赋值、元组/数组/对象解构目标、Lambda 与具名函数形参（含单个 `_`）、`for _ in` / `async for _ in`（含字典多标识符）、catch、using 资源变量、select case 变量一律不建立绑定、不可读取；`_ : 类型 <- 表达式` 在解析期报 `SyntaxError`；`_name` 与 `__` 仍是普通标识符。R1 当时把类字段 `_` 与对象解构属性键 `_` 留作例外，该例外已由 R2 取消，见 §5.8。

重写/新增的 `.old8` 用例（解释/IL/VM 默认三目录同构）：

- 重写 `discard_assignment.old8`：删去带类型注解的 `_` 段，保留 `_ <- sideEffect()` 求值次数与不可读断言。
- 重写 `discard_destructuring.old8`：注释改为「解构目标 `_` 一律是弃元」，保留 `(p, _) <- (10, 11)`；类字段 `_ <- 5` 与 `{_: holderValue} <- holder` 在 R2 中改为负例并从正例移除。
- 重写 `discard_lambda_params.old8`：`f <- (_, _) -> 42`、`g <- (_) -> 41`、`sumIgnoringFirst <- (_, b) -> b + 1`、具名 `func ignoreFirst(_, b)` 与元数校验。
- 新增 `discard_for_in.old8`：集合循环 3 次、嵌套 6 次、字典 `for _, v` 求和 3、`for k, _` 配对 2。
- 新增期望失败用例：`discard_typed_declaration_error.old8`（`_ : int <- 0`，三模式目录 + 语法目录）、`discard_lambda_param_read_error.old8`（`(_) -> _ + 1`）、`discard_named_param_read_error.old8`（具名函数体内读 `_`）。
- `TestFiles/SyntaxTests/discard_and_del_syntax.old8` 增加 `func ignoreFirst(_, b)` 与 `for _ in {1, 2}` 段。

四级结果（R1 当时）：`dotnet build Old8Lang.sln` 0 错误；整套脚本 94 / 221 / 190 / 113 全过；重建后按 `discard` 过滤复跑 2 / 2、9 / 9、9 / 9、9 / 9 全过。xUnit 定向 `FullyQualifiedName~DiscardAndDelete` 57 / 57 通过。R2 完成后的整套与 xUnit 数据为 104 / 231 / 200 / 123 与 68 / 68，见 §5.2、§5.3、§5.8。

边界探针（三模式逐条实测，临时 `.old8` 文件）：

| 场景 | 结果 |
|---|---|
| `async for _ in` 列表 | 循环体执行 2 次，`_` 不可读 |
| `catch (_)` | 异常被捕获，体内不建立 `_` 绑定（读取报错） |
| `using _ <- resource` | 正常，输出 ok（资源释放路径不受影响） |
| select `case _ from ch` | 选择正常（解释/VM 输出 got） |
| 字典多标识符弃元（含 async） | `for _, v`、`for k, _` 正常，输出 3 / 2 |
| 类实例方法 `func inst(_, b)` | 三模式正常 |
| 类字段 `_ <- 5` 与属性键 `{_: holderValue}` | R1 当时记录为正常（字段 `_` 是普通成员）；该例外已被 R2 取消，现为解析期错误，见 §5.8 |
| `_ : int <- 0` | 三模式均解析期 `SyntaxError` |
| 读取 `_`（含 catch 体内、Lambda/具名函数形参） | 三模式均报错 |

xUnit 变更：

- `DiscardAndDeleteTests.cs`：新增 `DiscardLambdaParameters_EveryUnderscoreIsDiscard`、`DiscardLambdaParameter_CannotBeRead`、`NamedFunctionUnderscoreParameter_IsDiscard`、`NamedFunctionUnderscoreParameter_CannotBeRead`、`TypedUnderscoreDeclaration_IsRejectedAtParseTime`、`ForInUnderscore_IsDiscardLoopBinding`、`ForInUnderscore_CannotBeRead`、`AsyncForInUnderscore_IsDiscardLoopBinding`、`CatchUnderscore_DoesNotCreateBinding`；移除旧的 `ForInUnderscore_RemainsOrdinaryLoopBinding` 与 `DiscardLambdaParameters_TwoUnderscoresAreAllDiscards`。
- LSP：`UnderscoreBindings_NeverEnterSymbolTable` 递归断言所有作用域符号表都不含 `_`；`ReadingUnderscore_IsReportedAsError` 断言读取诊断含「弃元」。

与弃元无关的既有缺口（未顺手修改，详见 §5.9 与 `changes/Todo.md`）：

- 对象解构 `{x: v} <- obj`（普通键、无 `_`）在 IL 报 `AnyLangValue类型缺少GetPropertyValue方法`、VM 报「不支持的赋值左侧表达式类型: Operation」；解释器正常。
- 静态类方法带参数在 IL 报 `IL验证错误 [IL001]: 无效的IL代码`；不带 `_` 的普通参数同样失败，实例方法正常。

### 5.8 成员/属性名收紧（R2，2026-12-07）

需求更正：`_` 是保留弃元，属性/成员名也不能使用；R1 中“类字段 `_` 与对象解构属性键 `_` 保持原语义”的例外取消。

解析器改动（全部在 `Old8Lang.Syntax`，因此四种模式共享同一拒绝行为）：

- `ExpressionParser.ParseDotExpr`：点号后直接拒绝名为 `_` 的标识符，覆盖 `obj._` 的读取、调用（`obj._()`）与赋值（`obj._ <- v`），也覆盖 `this._`、静态成员访问与字典点访问。
- `ClassParser`：类/接口/mixin 类型名、类体中以 `_` 开头的成员声明、字段列表中的 `_`、抽象方法名 `_` 一律报错。
- `FunctionParser`：同步/异步函数声明名 `_` 报错（同时覆盖类方法、接口方法与扩展方法）。
- `StatementParser.Assignment.ParseObjectDestructuring`：属性键 `_` 报错；别名位置 `_` 继续作为弃元。
- `StatementParser.SpecialStatements.ParseEnumDeclaration`：枚举类型名与成员名 `_` 报错。

新增 `.old8` 用例（语法目录一份，解释/IL/VM 三目录同构）：

- 期望失败 9 个：`discard_member_field_error`、`discard_member_method_error`、`discard_property_read_error`、`discard_property_write_error`、`discard_property_call_error`、`discard_destructuring_key_error`、`discard_function_name_error`、`discard_class_name_error`、`discard_enum_member_error`。
- 正例 1 个：`discard_member_names_positive`（`_name`/`__` 字段与方法、普通字典键 `d["_"]`/`d["__"]`，输出 42 与 15）。
- 解释器正例 `discard_destructuring.old8` 删除旧的字段/键 `_` 段落，保留 `{name: _, age: personAge}` 别名弃元。

四级结果（按语法 → 解释 → IL → VM 顺序）：按 `discard` 过滤，语法 12 / 12、解释 19 / 19、IL 19 / 19、VM 19 / 19 全部通过；随后整套脚本回归 104 / 231 / 200 / 123 全过。xUnit 定向 `FullyQualifiedName~DiscardAndDelete` 68 / 68；全量默认档 7,726 / 0 / 3；Architecture 73 / 73（见 §5.3）。

xUnit 新增事实：`ClassFieldNamedUnderscore_IsRejected`、`ClassMethodNamedUnderscore_IsRejected`、`MemberAccessUnderscore_IsRejected`、`MemberAssignmentUnderscore_IsRejected`、`MemberCallUnderscore_IsRejected`、`ObjectDestructuringKeyUnderscore_IsRejected`、`FunctionNamedUnderscore_IsRejected`、`ClassNamedUnderscore_IsRejected`、`EnumMemberNamedUnderscore_IsRejected`、`MemberNamesWithUnderscorePrefix_RemainOrdinary`、`ObjectDestructuringAliasUnderscore_RemainsDiscardInInterpreter`。

绕过路径核查（临时 `.old8` 文件逐条实测）：

| 场景 | 结果 |
|---|---|
| 类字段带引号声明 `"_" <- 1` | 语法错误（属性名必须是标识符），无法绕过 |
| 对象解构键带引号 `{"_": v} <- c` | 语法错误（属性名必须是简单标识符），无法绕过 |
| 动态/引号点访问 `c.("x")`、`c."x"` | 语法本身不可用（运行期「不支持的成员访问表达式」），无法绕过 |
| 类字段 `_` + `c._` | 解析期拒绝（字段声明与访问各自报 `SyntaxError`） |
| 反射 `SetField(c, "_", 5)` / `GetField(c, "_")` | 未声明字段报 `ATTRIBUTE_ERROR`；`_` 字段无法声明，故无可用对象 |
| 字典字符串键 `d["_"]`、`{"_": 1}` | 正常（普通字典键/字符串值，不属于语言属性名） |
| 字典键表达式 `{_: 1}` | 读 `_` 报 `NAME_ERROR`（既有弃元读取规则，非属性名规则） |
| 类/接口/mixin 类型名与枚举成员名 `_` | 解析期拒绝 |
| 扩展到函数/扩展方法/接口方法名 `_` | 解析期拒绝（同一保留名规则） |

既有缺口说明（不作为本规则验收失败）：

- 对象解构 `{name: n} <- obj`（不含 `_`）仍只在解释器可用；IL/VM 报不支持。因此 `{name: _}` 正例只在解释器验证，IL/VM 不因该缺口计为失败。
- IL 带参数的静态类方法调用仍报无效 IL（与 `_` 无关，见 §5.9 与 `changes/Todo.md`）。

### 5.9 记录的无关问题

对象解构 IL/VM 缺口、IL 异步函数内闭包捕获局部变量、VM `const` 重赋值诊断差异，以及 IL/VM 的 `lock()` 不建立真实锁定语义（锁定变量的删除保护仅解释器生效）均记入 `changes/Todo.md`，本次未顺手修改。

## 6. 后续扩展测试计划（未执行）

`??` 与 `?.` 尚未实现；循环弃元已随 R1 实现，实测见 §5.7。

| 特性 | 必测内容 |
|---|---|
| `??` | null／非 null、false／零／空字符串、左右求值次数、右侧副作用与异常短路、右结合与三元／逻辑优先级、静态类型兼容及诊断 |
| `?.` | null／非 null 接收者、接收者一次求值、属性和方法、参数短路、缺失成员及方法异常、`a?.b.c` 与 `a?.b?.c` 边界、和 `??` 的组合、IL 可空结果及 void 决策 |

每个扩展独立按第 3 节四级顺序验证，再执行相关 xUnit 与必要的架构测试；记录实际命令、结果和模式差异。测试计划不表示特性已实现。
