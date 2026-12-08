# 测试计划与核查记录

## 1. 本次方案核查（2026-12-08）

已读取 Todo 与索引指定的开发/测试文档，静态核对类型兼容、赋值分派、推导式追加、字符串迭代与锁包装器入口。结论是形成可实施方案，未修改产品代码，未运行 build/xUnit/三模式复现，不能据此判断问题当前已复现或已修复。

文档检查实测：`git diff --check` 通过；Python 校验 5 份文档齐备、spec 中 R01–R13 唯一且完整、新文档相对链接目标存在、无行尾空白，全部通过。历史参考路径有归档迁移，本次未补写归档文件。

工作区并行变化：读取后发现 Todo 的历史已完成 async 参数污染段落被其他修改移除；已核对不影响本轮开放项范围，保留该修改，本次未编辑 Todo。

## 2. 验收矩阵

| 条目 | 正常与边界覆盖 | 关键否定断言 |
|---|---|---|
| R01 | 同步/受控挂起、异常、lambda 作为参数、重复调用、捕获写回 | 调用前后日志完整且各一次，不接受退出码 0 但无输出 |
| R02 | 7 个成员、返回值、错误实参数量/类型、Update 成功与抛错 | 抛错后 Get/Set 仍可执行；实参和回调不重复求值 |
| R03/R07 | object/any/string/用户类/T?；声明/参数/同步及 async 返回 | null 保留为 null；无 return 的 void 不被错误当作 null |
| R05/R06 | int/double/bool/char、直接/函数返回 null、局部/参数/全局/捕获写回 | 带注解槽拒绝后旧值不变；无注解仍动态；错误类型不能混入 T? |
| R04 | 参数计数、分支、默认参数、闭包捕获后写回、同名局部 | 保留真实槽位，拒绝错误类型，不产生多余局部遮蔽参数 |
| R08 | 全局/局部/参数返回对象、成员链、全局重绑定、null 接收者 | 无 InvalidProgramException/IL001；null 使用语言级诊断 |
| R09 | 裸字段/this.field、多实例、字段与参数/局部同名、字段类型检查 | 不写错实例，不把参数或局部回写到字段 |
| R10 | 只读/可写、同步具名函数/lambda、逃逸、多层、多闭包、遮蔽 | 外层写回可见、不同调用隔离、捕获宿主目录不丢失 |
| R11 | 嵌套投影与多个 for、空/过滤、同名迭代变量、修改一个内层列表 | 完整嵌套内容和独立性，不能仅断言 Length |
| R12 | 推导式位于第一/中间/最后实参、静态/普通/实例调用、重复调用 | 前序参数不丢、不残留 null、作用域结束不泄漏循环变量 |
| R13 | 空/静态/动态/函数返回字符串、嵌套循环、break/continue、弃元 | ToUpper 可用；非字符串来源 char 语义保持；资源正确释放 |

IL 相关项验证内存编译与持久化 DLL 独立进程执行；VM 相关项验证直接执行与字节码序列化往返。不要新增只复述实现细节的测试，以输出、状态、错误和真实编译产物行为断言。

## 3. 命令与顺序

实施时先阅读各 TestFiles 模式目录 README。用例分别放 SyntaxTests / InterpreterTests / CompilerTests / VirtualMachine，不把新测试源放入 change 的 artifacts。`.old8` 注释用 `//`，输出用 PrintLine；期望失败文件最后一行写 `error`，错误类型仍需 xUnit 精确断言。

```bash
dotnet build Old8Lang.sln
dotnet run --project Old8Lang.App -- -s TestFiles/SyntaxTests/<case>.old8
dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/<case>.old8
dotnet run --project Old8Lang.App -- -il TestFiles/CompilerTests/<case>.old8
dotnet run --project Old8Lang.App -- -vm TestFiles/VirtualMachine/<case>.old8
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~<RegressionClass>"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings
```

上面 `<case>`/`<RegressionClass>` 是实施占位，尚无对应新测试，不能原样执行。新增/修改语法严格逐级通过；修前预期失败单独记录，不冒充已通过的四级验收。修后任何一级出现新失败就停止该项推进。

默认档仅加入稳定功能回归；锁并发、依赖 Sleep 同步或墙钟/分配断言的测试标 Performance，带 performance.runsettings 执行。默认 filter 与性能 filter 是 AND，匹配 0 项不算通过。不为被排除的偶发 await 启动专项压力调查。

## 4. 后续实测记录格式

每条记录：R 编号 / 提交号 / 命令 / 后端 / 修前输出与退出码 / 修后结果 / 用例数 / 日志路径 / 未解决限制。超时与主机崩溃必须独立记录；完整默认档中的无关失败写全局 Todo 并报告，不能改用筛选结果宣称全套通过。

## 5. 实施实测记录（工作区未提交，提交号记为 working-tree）

### P1/G1 — R03 / R05 / R06 / R07

- R03 解释器 async 中 `-> object` 返回 null 被误拒。
  - 命令：`dotnet run --project Old8Lang.App -- -f|-il|-vm changes/.../artifacts/p0/r03_object_return_null.old8`
  - 修前：`-f` 报类型不匹配（期望 object，得到 null）；修后三模式均输出 `sync:fallback` / `async:fallback`，退出码 0。
  - 根因与修复：`TypeChecker.IsPolymorphicCompatible` 多态兜底实参顺序颠倒，已改正。
- R05 动态 null 写入 `int` 注解槽。
  - 修前：`-f` 抛 `TYPE_ERROR`、`-vm` 抛 `VmException` 均已拒绝，仅 `-il` 接受并打印 null（与历史基线一致，见 `artifacts/p0/baseline/summary.txt:13-15` 与 `r05_dynamic_null_to_int.{f,vm}.txt`）；修后三模式统一拒绝：f/il 报 `TYPE_ERROR 类型不匹配: 期望 int，但得到 null。变量 'n' 赋值类型不匹配`，vm 报 `VmException 变量 'n' 类型不匹配: 期望 int`，退出码 1，原值未被破坏。
  - 修复：新增 `TypeChecker.IsNonNullableValueTypeAnnotation` 统一空值注解契约；IL 侧记录 `LocalVarAnnotations` 并在 4 个局部写入点 + 参数分支发射 `IlTypeErrors.GuardNonNullableValueTypeWrite`；VM 侧 `CheckTypeMatch`/`FastTypeMatches` 对 Null/空引用按同一契约判定。
- R06 函数写回带注解全局。
  - 修前：IL/VM 接受 null 写回（打印 5 / null / null）；修后三模式输出 `5 / write-rejected / 5`。
  - 修复：解释器 `VariateManager._declaredGlobalTypes` 跨作用域持续校验；IL `GlobalVariableScope.Annotations` + `TryEmitGlobalStore` 非空守卫；VM `PreprocessGlobalVariables` 记录声明注解并在 `VisitSetStatement` 复查。
- R07 引用类型（string）接受 null。
  - 修后三模式 `fallback` 正常输出；回归 xUnit 共 44 项（Interpreter/VM 注解赋值矩阵）通过。
- 范围决策与限制：顶层带注解绑定改为“后续写入持续遵守”（旧豁免测试 3 项已按新契约更新）；IL 对“非 null 的错误类型”顶层重赋值仍偏宽（`x:int <- 1; x <- "hello"` 不报错），本组验收只覆盖 null 契约，该差异记录为已知限制等下个 change 处理。

### P2/G2 — R04 / R09

- R04 参数算术赋值（`EmitOperationSetValueToIl` 无参数分支，回落新建局部遮蔽形参导致 IL 无限循环）。
  - 修前 `-il` 挂死（超时）；修后三模式均输出 `3`。
  - 修复：`EmitOperationSetValueToIl` 增加参数分支（`IlTypeCoercion.Emit` + `Starg`）。
- R09 实例字段算术赋值（字段分支缺失，写入落到错误目标）。
  - 修前 `-il` 输出 `1/0/1/0/0`；修后 `-il` 与 `-f/-vm` 一致输出 `1/1/1/1/1`。
  - 修复：同一方法增加字段分支（`Ldarg_0` + 转换 + `Stfld`）；定向 xUnit 48 项通过。

### P3/G5 — R11 / R12

- 命令同 R13 探针目录；修前 VM 因 `CallNative` 无条件压栈，推导式每轮残留一个返回值，后续调用实参错位。
- R11 嵌套投影：修后三模式 `2/2/1/2/1/2` 一致。
- R12 推导式位于实参位置：修后三模式 `before/after` 正常。
- 修复：`EmitComprehensionLevel` 最内层追加后补 `Pop`（语句位置净增为 0）；VM 理解语义定向 xUnit 29 项通过。

### P4/G7 — R13

- R13 字符串 for-in：
  - 修前：`-f/-vm` 输出 `H/E/L/L/O`；`-il` 报 `Method 'System.Char.ToUpper' not found`（循环变量是 char）。
  - 修后：三模式均 `H/E/L/L/O`（日志 `after/r13_string_forin.*.txt`）。
  - 动态 `object` 持有字符串（r13b）：三模式均 `H/I`；确认运行期按 `CharEnumerator` 识别来源。
  - 非字符串来源对照（r13c）：三模式 `A/B` 不回归。
  - 修复：`EmitForInElementConversion` 增加 string/object 分支，调用 Runtime 新助手 `ForInElementConverter.ConvertDynamicElement`（只转换字符串迭代产生的装箱 char，语言独立 char 值保持原样），异步与同步回退两条路径同步接入。

### P5/G3 — R08 / R10

- 探针目录：`changes/2026-12-08-Todo非偶发问题修复方案/artifacts/p0/`（下称 `p0/`）。
- R08 函数返回全局对象后成员访问／写入：
  - 探针 `p0/r08_global_object_return.old8`（`readPerson()` 返回全局 `person`，调用方 `PrintLine(readPerson().name)`）。
  - 修前：`-il` 报 IL 生成/验证错误（IL001，运行期 `invalid program`）；`-f/-vm` 输出 `Alice`。
  - 修后：`-f/-il/-vm` 均输出 `Alice`；持久化产物 `build-dll` 后独立进程 `dotnet /tmp/r08dll/r08.dll` 输出 `Alice`。
  - 根因与修复：`VisitSetStatement` 成员写分支对「object 接收者（如提升为全局槽位的变量）/静态类型上找不到可写成员」没有兜底分支，接收者与右值留在求值栈上生成无效 IL。已补运行期兜底：发射 `Ldstr 成员名 + 右值` 后调用 `DotOperatorILHelper.SetDynamicObjectProperty`（值类型右值先装箱），与成员读取的动态派发一致。
- R10 同步嵌套具名函数闭包捕获：
  - 修前：`-il` 对捕获外层形参/局部的嵌套具名函数报 `变量 '<name>' 未声明`（独立 DynamicMethod 看不到外层绑定）。
  - 修后矩阵（期望值三模式一致；逃逸写回见限制）：
    | 探针 | 场景 | -f | -il | -vm |
    |---|---|---|---|---|
    | `p0/r10_sync_closure_param_capture.old8` | 捕获外层 object 形参 | `hi` | `hi` | `hi` |
    | `p0/r10d_named_closure_shadowing.old8` | 局部只读捕获 + 形参遮蔽 | `inner?` | `inner?` | `inner?` |
    | `p0/r10e_named_closure_multi.old8` | 两个内层函数共享可写捕获 | `5` | `5` | `5` |
    | `p0/r10f_named_closure_multilayer.old8` | 两层嵌套捕获形参 | `21` | `21` | `21` |
    | `p0/r10g_named_closure_parent_readback.old8` | 闭包写回后父层直接读取 | `2` | `2` | `2` |
    | `p0/r10h_named_forward_ref.old8` | 无捕获内层函数前向引用（提升不回归） | `7` | `7` | `7` |
    | `p0/r10i_named_mixed_capture.old8` | 形参 + 稍后赋值局部混合捕获 | `111` | `111` | `111` |
    | `p0/r10c_named_closure_escape.old8` | 逃逸闭包连续写回 | `NAME_ERROR 'count'` | `11`/`12` | `11`/`12` |
    | `/tmp/r10k`（临时） | 两个独立计数器实例隔离 | 不支持（同上） | `11`/`101`/`12` | `11`/`101`/`12` |
  - 持久化产物：`r10_sync`、`r10d`、`r10e`、`r10f`、`r10g`、`r10i` 六个探针 `build-dll` 后独立进程输出与上表一致。
  - 回归：既有 `TestFiles/CompilerTests/` 的 `closure_test`/`closure_display_factory_test`/`closure_global_test`/`del_closure`/`lazy_closure_writeback_r2`/`MultiClosureSharedCaptureTest` 在 `-il/-vm` 全部通过；xUnit `FullyQualifiedName~Closure|~Compiler` 2401 通过 / 0 失败 / 3 Skip。
  - 根因与修复：块内声明先于同块赋值语句经 `GenerateImportIl` 提升编译，嵌套具名函数编译时外层局部尚未进入 `LocalVar`（仅类型推断预登记 `LocalVarTypes`）。修复三处：① `VisitFuncInit` 对非顶层同步函数走闭包转换（复用 lambda 的 `EmitLambdaClosure`，委托绑定局部槽位，调用点走局部委托直调）；② 新增 `TryEmitNamedFunctionClosure`/`PreparePendingCaptureCells`：自由名命中「本函数体稍后赋值集合」（`GlobalVariableAnalysis.CollectAssignedLocalNames`，依托新增 `LocalManager.OwnBody`）时预建 `object[1]` 共享单元，后续赋值与闭包读写同一存储；③ `GetCapturedLocalValues` 纳入 `SharedCapturedLocals`，确保无 `LocalBuilder` 的预建单元也进入闭包环境。
  - 未解决限制：解释器对「内层具名函数随外层返回后仍写回外层局部」报 `NAME_ERROR`（`r10c`/`r10k` 直线调用不逃逸时正常，如 `/tmp/r10j` 输出 `11`）；属解释器既有缺口，已记入 `changes/Todo.md`，不影响 IL/VM。

### P6/G4 — R01

- R01 IL 同步 lambda 内 await 被静默跳过：**未复现，保留条目，不改产品代码**。
  - 探针 `p0/r01_sync_lambda_await.old8`（异步体内构造含 `await` 的同步 lambda，受控 `TaskCompletionSource` 挂起恢复）。
  - 三模式均为 `sync:1` / `final:2:2` / `done`；`-il`/`-vm` 各重复 3 次结果稳定，`-il` 无「退出码 0 但无输出」现象。
  - 结论：与 Todo 历史描述不符，按「排除偶发问题、保留未复现条目」规则保持 Todo 未勾选；后续复检入口为该探针。

### P7/G6 — R02

- 修前基线：`-f` 七个成员全通（`start:0/get:10/inc:11/dec:10/add:15/update:16/value:16`）；`-il` 编译报 `锁定变量不支持方法 'Increment'`；`-vm` 报 `类型 'LockedVariable' 没有属性 'Value'`。
- 修后探针（均在 `p0/`）：
  - `r02_lock_members.old8`：三模式输出与解释器基线逐行一致，退出码 0。
  - `r02c_lock_update_semantics.old8`：`first:11/calls:1/value:11/second:16/value2:16/text:abc/text2:xyz/text-inc-error/text3:xyz!`，三模式一致；Update 回调只执行一次、返回新值写回，字符串锁 Add 拼接正常。
  - `r02d_lock_runtime_errors.old8`：Update 传非函数、回调抛错、非 int 上 Increment/Decrement 均可被 try/catch 捕获，之后 `after:5`、`text:abc!` 显示锁仍可用，三模式一致，退出码 0。
  - `r02b_lock_error_recovery.old8`：`-f/-vm` 对错误实参数量的运行期错误可捕获并继续（exit 0）；`-il` 对错误实参数量按既有成员签名契约在**编译期**拒绝（exit 1，`INVALID_OPERATION_ERROR 锁定变量不支持方法 'Increment'`），脚本不执行。
- 持久化与序列化：`build-dll` 产物独立进程输出 7 行与源码执行一致；`-compile` 生成 `.o8c` 后 `-execute` 完整输出一致（含 `start:0`）。
- 修复内容：
  - Runtime `LockedVariableLangValue`：新增后端无关核心 `UpdateCore/IncrementCore/DecrementCore/AddCore`（解释器 Dot 与新增的 `UpdateIlValue/IncrementIlValue/DecrementIlValue` 共用），`AddIlValue` 改走 `AddCore`。
  - IL `DotOperatorILHelper.GenerateLockedVariableMethodCall`：补 `Update`(1 实参)/`Increment`(0)/`Decrement`(0) 映射；错误数量/未知成员仍编译期 `InvalidOperationError`。
  - VM `GetField` 补 `LockedVariableLangValue.Value` 读取（其他属性 `AttributeError`）；`CallMethod` 新增 `InvokeLockedVariableMember` 薄适配（Get/Set/Update/Increment/Decrement/Add）。Update 只接受 `ClosureValue`/`FunctionMetadata`（`int` 是 CallFunctionObject 的内部函数索引约定，不作为用户回调），回调经 `CallFunctionObject` 执行，原子操作复用 Runtime 核心，Runtime 不引用后端。
- 错误语义矩阵（xUnit 精确断言）：Update 非函数 = `TypeError`（三模式）；非 int 上 Increment/Decrement = `TypeError`（三模式）；错误实参数量 = 解释器 `AttributeError` / VM `MethodNotFoundError` / IL 编译期 `InvalidOperationError`。
- 回归：`FullyQualifiedName~LockBindingTests` 12 通过（全成员三模式、类型错误、数量契约、异常后可用）；并发原子性用例 1 通过（performance.runsettings，8 线程×2000 次递增）；`ThreadSynchronizationTests|AsyncConcurrencyTests|Threading.ThreadTests` 59 通过；Architecture 74 通过。
- 未解决限制：IL 对错误实参数量/未知成员仍是编译期拒绝，脚本不能用 try/catch 恢复，与解释器/VM 的运行期错误时机不同；按 IL 既有签名契约保留，在 MODE_SUPPORT 记录。

### P8 — 收尾验证与文档同步

- 正式回归：`locked_variable_members_r2.old8`、`global_object_member_r8.old8`、`sync_named_closure_r10.old8` 三份文件在 `TestFiles/InterpreterTests/`、`TestFiles/CompilerTests/`、`TestFiles/VirtualMachine/` 各一份，`-f/-il/-vm` 共 9 组全部退出码 0，输出与文件头期望注释逐行一致。
- 文档同步（只写使用者可见内容）：
  - `Docs/MODE_SUPPORT.md` §9 并发表新增 `Lock(value)` 锁定包装器行：七个成员三模式一致；未知成员解释器转发内部值、IL 编译期拒绝、VM 运行期 `MethodNotFoundError`。
  - `Docs/API_REFERENCE.md` §2.5 新增 LockedVariable 成员表（签名、返回值、错误与未知成员说明）。
  - `Docs/CHANGELOG.md` 2026-12-08 章节 API 组补一条：IL/VM 补齐 `Update`/`Increment`/`Decrement`，七成员三模式一致。
- 全量默认 xUnit（自动排除 Performance 档）：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` → **Failed: 0, Passed: 7812, Skipped: 3, Total: 7815**（55s，exit 0）。
- Todo 收尾（`changes/Todo.md`）：
  - 据证关闭：R02（T10 条目）、R03/R05/R06/R07（G1 段）、R04/R09（Round 2 段）、R11/R12/R13（G5 段）、R08/R10（P5 时已关闭）。
  - 保持未勾选：R01（未复现，探针保留）、V01（历史未复现，复检记录保留）、X01（偶发，排除）。
  - 新记录遗留：解释器逃逸闭包写回 `NAME_ERROR`、VM 同名嵌套函数按名冲突（均为本 change 范围外发现）；IL 对非 null 错误类型的顶层重赋值仍偏宽（P1 已知限制）。
- 结论：13 项候选中 12 项据证关闭，1 项（R01）未复现保留；偶发项 X01 排除；历史项 V01 维持原判。

### P9 — 复审（agy review）缺陷修复与证据补齐（2026-12-08）

- 复审结论来源：本目录 `review.md`（10 项问题 + R01 核对 + R02–R13 证据表）。处理方式：逐项先复现（`/tmp/o8review/p*.old8` 探针，无 `error` 标记，直接观察运行期消息），修复后用同一探针三模式复检，再落正式回归。

- 问题 1（高，R02/VM 锁解包）：`-vm` 对 `ls.Value.ToUpper()` / `ls.Update((s: string) -> s.ToUpper())` 抛 `ArgumentException`。
  - 修复：`VirtualMachine.Helpers.CallDispatch.cs` 的 `GetLockedValue/UpdateCore/IncrementCore/DecrementCore/AddCore` 与 `VirtualMachine.Instructions.Exception.cs` 的 `.Value` 读取统一经 `IlValueBridge.Unwrap` 后入栈，回调实参解包、返回包装。
  - 复检：p01 `-f/-il/-vm` 均 `ABC / ABC`。
- 问题 2（高，R05/IL Operation 注解绕过）：`EmitOperationSetValueToIl` 忽略注解参数。
  - 修复：写入 `LocalVarAnnotations` 并发射 `GuardNonNullableValueTypeWrite`；`x <- getNull() ?? getNull()`（t1 重赋）与 `x:int <- getNull() ?? getNull()`（t2 声明）均不再静默变 0/null。
  - 复检：t1 探针（`g1_reject_dynamic_null_local`）/t2 探针三模式均 `TYPE_ERROR`（vm 为 `VmException`）。
- 问题 3（高，R05/R06 闭包写回）：三端闭包写回带注解外层局部未在赋值点拒绝。
  - 修复：IL 侧六个闭包体构造点统一 `LocalManager.InheritLocalVarAnnotations`（`BuildLambdaDynamicMethod`、`ClosureDisplayClassFactory`、`AsyncFunc` 取值/初始化、`EmitFuncSetValueToIl`、异步生成器；持久化子管理器 `CreateChildLocalManager` 同步继承）；VM 侧 `BytecodeCompiler` 新增捕获注解快照栈（`SnapshotCapturedVarAnnotations`，沿嵌套闭包传递），`VisitSetStatement` 对捕获变量按快照注解校验。
  - 复检：p03（单层）/p03d（两层）三端均在写回点报类型不匹配（-il 不再 NRE）；p03b 合法写回三端 `7`；p03c `string <- null` 三端接受。
- 问题 4（中，G1/R05/R07 联合与未知类型）：`int|double <- null` 跨模式分裂、`NonExistentType <- null` 三端放行。
  - 修复：`TypeChecker.IsNonNullableValueTypeAnnotation` 支持联合/交叉所有分支判定；新增 `AcceptsNullAnnotation`（可空注解、已识别引用类型、含可空分支的联合/交叉接受；未知类型名不接受，保留原类型解析错误），解释器/VM 判定统一走该契约。
  - 复检：p04 `x:int|double <- null` 三端拒绝、p04c `NonExistentType <- null` 三端拒绝；p04b（非 null 值写未知类型）仅 IL 放行，属既有 IL 宽放缺口，记 `changes/Todo.md`。
- 问题 5（中，R02/IL 动态锁成员）：`object` 接收者调用 `.Increment()` 反射找不到 CLR 方法。
  - 修复：`DotOperatorILHelper` 动态成员映射补 `Increment/Decrement/Update → IncrementIlValue/DecrementIlValue/UpdateIlValue`。
  - 复检：p05 三模式 `2`。
- 问题 6（中，R10/IL ReferencesName 误伤）：`b.get` 中的成员标识符命中同名函数判断。
  - 修复：`GlobalVariableAnalysis.ReferencesName` 只统计非成员访问的标识符。
  - 复检：p06 三模式 `ok`；既有 `sync_named_closure_r10.old8` 九组仍通过。
- 问题 7（中，字段 null / `del` 注解 / 并发共享）：
  - 字段 null：`AnyLangValue.SetField`/`SyncFieldsFromExecutionScope` 走 `ValidateFieldValue`（按 `FieldDefinition.TypeAnnotation` 与泛型 `TypeArgumentMapping` 解析）；IL 成员写分支 `EmitMemberNullGuard` + 动态兜底 `GuardNonNullableFieldWrite`。p07/p07_via_instance 三端拒绝（-il 消息为「变量 'x' 赋值类型不匹配」，解释器/VM 为「字段 'C.x' 类型不匹配」）。
  - `del` 注解：VM 在局部/捕获/全局三个 del 分支分别 `RemoveLocalVariableType`/`RemoveCapturedVariableType`/`RemoveGlobalVariableType`；解释器 `ClearDeclaredType` 同步清除。p07b `g:int <- 5; del g; g <- "hello"` 三端 `hello`。
  - 并发：`VariateManager._declaredGlobalTypes` 改为 `ConcurrentDictionary` 并在克隆管理器间整表按引用共享（`ClearDeclaredType` 用 `TryRemove`），消除无锁字典竞态且闭包可见晚声明注解。
- 问题 8（测试遗漏）：新增 13 份正式 `.old8`（各入 `TestFiles/{InterpreterTests,CompilerTests,VirtualMachine}/`，共 39 文件）：`annotation_null_contract_g1`、`g1_reject_{dynamic_null_local,closure_null_writeback,field_null_write,union_null,unknown_type_null,null_receiver_write}`、`g2_param_field_arith`、`g5_comprehension_stack`、`g7_string_forin`、`r06_global_null_reject`、`r06_del_annotation_clear`、`r02_locked_dynamic_members`；累计正式回归 16 套 × 3 目录 = 48 文件（含 P5 的 `locked_variable_members_r2`、`global_object_member_r8`、`sync_named_closure_r10`）。
  - CLI 实测 48 组（本轮复跑）：30 份成功文件 `exit 0` 且输出与文件头注释一致；18 份期望失败文件均为 `exit 1`（末行 `error` 按测试规范标记，三模式均先触发 SYNTAX_ERROR，属既有约定；运行期契约证据以下方 xUnit 为准）。
  - xUnit 新增 `Old8Lang.Tests/Compiler/TodoDeterministicGapRegressionTests.cs` 19 项，覆盖 R02 字符串锁解包/动态接收者、R03、R04、R05（动态 null/Operation/闭包/字段）、R06（全局写拒绝+值保留、del 注解除）、R07（引用 null 接受、联合/未知类型拒绝）、R08（null 接收者非托管 NRE）、R09、R10（`b.get` 成员访问与同名嵌套函数）、R11、R12、R13，全部三模式执行：**19 通过 / 0 失败**。
- 问题 9（R05 记录矛盾）：按 `artifacts/p0/baseline/summary.txt:13-15` 更正：§5 P1 的 R05 修前基线与 `changes/Todo.md` R05 关闭条目统一为「`-f` 抛 `TYPE_ERROR`、`-vm` 抛 `VmException` 已拒绝，仅 `-il` 接受」。
- 问题 10（文档）：`Docs/Old8Lang_Grammar.md` §5.3.1 补「非可空注解接受 `null` 的范围」（值类型/含值类型联合拒绝；`string`/用户类接受；`object`/`any`/无注解接受；未解析类型名不默认可空；后续写入持续校验；`del` 清除注解）；`Docs/CHANGELOG.md` 2026-12-08 语法组补 G1 可见行为；`Docs/MODE_SUPPORT.md` 2026-12-08 段补 G1 契约条，IL 已知限制新增 12（null 守卫消息差异）、13（无注解动态 null）、14（未知类型非 null 与 `list<int> <- null`）。
- 复审附带观察（R01 段）：`async func` 内同步 lambda 捕获外层局部导致 `-vm` NAME_ERROR 未复现（两简化变体三模式均 `local`），已记 `changes/Todo.md` 待完整变体复检；解释器逃逸闭包 NAME_ERROR、VM 同名嵌套函数冲突沿用既有 Todo 条目。
- 本轮无关既有问题另记 `changes/Todo.md`：IL 无注解动态变量写 null（p03e NRE / p03f 静默保留旧值）、IL 未知类型注解非 null 值放行（p04b）、IL `list<int> <- null` 编译期拒绝（p04d）。
- 全量验证：`dotnet test ... --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` → **74 通过 / 0 失败**；全量默认档复跑 **Failed 0 / Passed 7831 / Skipped 3 / Total 7834**（含上述 19 项新回归）。
- 全量默认档首跑发现 3 项失败并已修复：
  - `Interpreter.Classes.GenericClassTests.GenericClass_NullableTypeParameter_AcceptsValueAndNull`：泛型字段注解 `T?` 未按实例类型实参解析（`ValidateFieldValue` 只查 `T` 直接命中），补 `ResolveGenericAnnotation` 对复合注解（`T?`、`list<T>`）按词边界替换类型实参后，三模式恢复。
  - `Interpreter/VirtualMachine.Types.*AnnotatedLocalAssignmentTests.ClosureWriteback_NotCheckedAgainstOuterAnnotation`：两例编码的是旧豁免契约，按 G1 更名为 `ClosureWriteback_CheckedAgainstOuterAnnotation` 并断言写入点抛类型不匹配（与 P9-3 修复一致）。

### P10 — 第二轮复审（review.md #1–#7）缺陷修复与证据补齐（2026-12-08）

范围：`review.md:138-273` 的第二轮 3 高危 / 2 中危 / 1 文档措辞 / 1 覆盖盲区。处理方式同 P9：先用 `/tmp/o8r2/r2_*.old8` 探针（无 `error` 标记）逐项复现，修复后用同一探针三模式复检，再落正式回归与 xUnit。

- #1（高，IL `InheritLocalVarAnnotations` 遮蔽误杀）：外层 `x:int` + 内层同名形参 `x: object` 写 `null`，`-il` 报类型不匹配（复审原文为 lambda 变体）。
  - 修复：外层注解改存 `LocalManager.InheritedLocalVarAnnotations`；写入取注解统一走 `GetEffectiveLocalAnnotation`——本作用域声明优先，继承注解只对真正被捕获的外层变量（`CapturedLocals`/`SharedCapturedLocals`）生效，内层同名形参与局部自然遮蔽。
  - 复检：r2_01b（复审原文 lambda 变体）与 r2_01（具名函数变体）`-f/-il/-vm` 全部通过；xUnit `R14_InnerParamShadowsOuterAnnotation_AllModes` 同时覆盖具名函数与 lambda 两种内层形态。
- #2（高，IL `del` 不清注解）：全局/局部 `del` 后赋 `null`，`-il` 仍按旧注解拒绝；且原有 int 槽位会把 null 收窄成 `default(int)`。
  - 修复：① 局部侧新增 `LocalManager.AnnotationClearedFlags`（可能被 `del` 的绑定各一个 bool LocalBuilder，默认 false）+ `EmitMarkAnnotationCleared/EmitMarkAnnotationActive`；`del` 置 true，带注解显式声明置 false；无注解写入的守卫按 `skipWhenCleared` 先查 flag，死分支里的 `del` 不执行、flag 保持 false。② 全局侧 `RuntimeGlobals.Slot.AnnotationCleared` + `MarkAnnotationCleared/MarkAnnotationActive/IsAnnotationCleared`，`SetStatementRuntimeExtensions` 的全局写入守卫按 `hasOwnAnnotation` 决定是否查询清除状态。③ 存储加宽：`MayBeDeleted` 的局部与 `DeletionAnalysis.DeletedNames` 的全局槽位统一用 `object`，避免 null 收窄成 `0`。
  - 复检：r2_02a（全局）/r2_02b（局部）三模式 `ok:was-null`；r2_03（死分支 del）三模式拒绝；r2_07（del 后普通写入放行 → 带注解重声明重新拦截）通过；xUnit `R15_DelThenPlainRebindNull_Local/PromotedGlobal`、`R15_DeadBranchDelDoesNotClearAnnotation`、`R15_AnnotatedRedeclarationAfterDel_RearmsGuard`。
- #3（高，VM `del` 编译期清注解）：`if false { del g }` 后写 `null`，`-vm` 放行。
  - 修复：删除 `RemoveLocalVariableType/RemoveCapturedVariableType/RemoveGlobalVariableType` 编译期表变更；改为运行期操作码 `LoadAnnotationCleared=0xF6` / `MarkAnnotationCleared=0xF7` / `MarkAnnotationActive=0xF8`（int 操作数为帧局部下标，string 为全局/捕获名）；状态由 `CallFrame.ClearedAnnotationLocals`（池化重置）与 `GlobalTableState.ClearedAnnotations`（worker VM 共享）承载；`VisitSetStatement` 的无注解写入在守卫前查状态，带注解声明后发 `MarkAnnotationActive`；`BytecodeOptimizer` 两遍槽位压缩纳入新操作码的收集与重映射。
  - 复检：r2_03 三模式拒绝；xUnit `R15_DeadBranchDelDoesNotClearAnnotation_AllModes`。
- #4（中，IL 动态 `l.Value`）：`object` 接收者读取锁包装器 `.Value` 反射找不到成员。
  - 修复：`DotOperatorILHelper.GetDynamicObjectProperty` 在 null 检查后对 `LockedVariableLangValue` 的 `Value` 特判，返回 `GetIlValue()`。
  - 复检：r2_04 三模式 `7`；xUnit `R16_DynamicLockValueRead_AllModes`。
- #5（中，解释器方法内字段写校验延迟）：方法体内 `x <- getNull()` 的字段注解校验被推迟到方法返回后的 `SyncFieldsFromExecutionScope`，同一 `try/catch` 捕获不到。
  - 修复：新增 `AnyLangValue.ValidateDirectFieldWrite`（仅当 `InstanceData` 已含该字段时按字段注解校验），解释器普通赋值在 `this` 实例上写同名字段时就地校验。
  - 复检：r2_05 三模式 `caught:5`；xUnit `R17_MethodFieldWriteNullCaughtInsideTry_AllModes`。
- #6（低，联合 null 文档措辞）：三处文档由「含值类型的联合拒绝」改为「任一成员接受即接受（`int|string` 接受、`int|double` 拒绝），交叉类型要求所有成员接受」，并补 `del` 运行期语义（死分支不执行、不清除）与带注解重声明重新启用校验。已核对 `Old8Lang_Grammar.md:932`、`CHANGELOG.md:18`、`MODE_SUPPORT.md:52`。
- #7（低，覆盖盲区）：xUnit 新增 9 项（R14、R15×4、R16、R17、R06 联合两态），`TodoDeterministicGapRegressionTests` 现 28 项，**28 通过 / 0 失败**（230ms）；正式 `.old8` 新增 8 套 × 3 目录 = 24 文件：`r14_shadow_param_annotation`、`r15_del_rebind_null_local`、`r15_del_rebind_null_global`、`r15_dead_del_keeps_guard`、`r15_del_redeclare_rearm`、`r16_lock_dynamic_value`、`r17_field_trycatch_catch`、`r06_union_mixed_null`；累计 24 套 × 3 目录 = 72 文件。本轮 CLI 复跑 24 个新文件：18 个成功文件 `exit 0` 且输出与文件头注释一致（r14 为 `named-ok,lambda-ok`，含 lambda 与具名函数两种遮蔽），6 个期望失败文件 `exit 1`（两个 error 标记用例 × 3 目录；末行 `error` 按约定先触发 SYNTAX_ERROR，运行期拒绝契约以 xUnit 精确断言为准）。累计 72 文件全量复跑 **72/72 符合约定**（66 个成功 `exit 0` + 6 个期望失败 `exit 1`）。
- 边缘语义与无关既有问题（不属 #1–#7，记 `changes/Todo.md`）：IL 形参被 `del` 后赋 null 仍被原形参槽位拒绝（r2_08，`-f/-vm` 接受）；外层 `del` 后闭包写回 null 在 `-il/-vm` 仍按捕获注解拒绝（r2_09，`-f` 接受）；IL `try/catch` 块内直接 `return` 报 invalid program（复审 #5 附注，既有边界）。
- 全量验证：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` → **74 通过 / 0 失败**；全量默认档 **Failed 0 / Passed 7840 / Skipped 3 / Total 7843**（较 P9 的 7831/7834 恰增本轮 9 项新回归）。

### P11 — 第三轮复审（review.md #1–#4）缺陷修复与证据补齐（2026-12-08）

范围：`review.md:277-382` 的第三轮 3 高危 / 1 中危。处理方式同 P9/P10：先用 `/tmp/o8r3/p2–p6` 探针逐项复现，修复后用同一探针三模式复检，再落正式回归（三目录 `.old8`）与 xUnit（含持久化 DLL 进程内加载）。

- #1（高，IL `build-dll` 全局 `del` 注解清除失效）：
  - 复现：`build-dll TestFiles/CompilerTests/r15_del_rebind_null_global.old8` 产物执行抛 `TypeError`（持久化模式全局是生成类静态字段，`RuntimeGlobals._slots` 恒为 null，`MarkAnnotationCleared` 空操作、`IsAnnotationCleared` 恒 false）。
  - 修复：`RuntimeGlobals` 增进程级回退表 `PersistedClearedAnnotations` / `PersistedActiveAnnotations`（槽位字典不存在时读写）；`MarkAnnotationCleared/MarkAnnotationActive/IsAnnotationCleared/GetGuardAnnotation` 均落到回退表；新增 `ResetPersistedAnnotationState()`，`PersistedIlCompiler` 在生成的 `Execute` 序言调用，`Initialize` 同步重置，避免同进程重复加载持久化产物互相污染。
  - 复检：`build-dll` r15 产物输出 `was-null` / `was-null`；xUnit `R18_PersistedDll_DelThenRebindNullGlobal_Executes`。
- #2（高，VM 全局/闭包捕获清除状态串扰）：
  - 复现：`/tmp/o8r3/p2_vm_crosstalk.old8`（顶层 `x:int; del x` + 函数内闭包捕获同名局部 `x:int` 写 null）`-vm` 输出 `ACCEPTED-BUG`（应为 `REJECTED:10`）。
  - 修复：`ClosureEnvironment` 增捕获绑定的注解清除标记（`FindAnnotationOwner` 沿父链定位绑定、`HasCapturedBinding/IsAnnotationCleared/MarkAnnotationCleared/MarkAnnotationActive`）；VM 的 `0xF7/0xF8` 与无注解写入守卫对字符串操作数先查 `frame.ClosureEnvironment` 的捕获绑定，未捕获才落 `_globalsState.ClearedAnnotations`，同一张按名表不再混放两类绑定。
  - 复检：p2 三模式 `REJECTED:10`；正式 `r18_vm_capture_cleared_scope.old8` × 3 目录；xUnit `R18_GlobalDelDoesNotClearCapturedLocalAnnotation_AllModes`。
- #3（高，解释器字段写校验误杀形参遮蔽）：
  - 复现：`/tmp/o8r3/p3_shadow_param_field.old8`（字段 `x:int`，方法 `foo(x: object)` 写 null）`-f` 抛 `TYPE_ERROR`，`-il/-vm` 输出 `field:5`。
  - 修复：`AnyLangValue.ExecuteMethod` 计算「形参名 ∩ InstanceData 字段名」存 `VariateManager.ParameterShadowedFields`（`CloneInternal` 传播）；`SyncFieldsFromExecutionScope` 跳过这些字段；`InterpreterVisitor.VisitSetStatement` 的 `ValidateDirectFieldWrite` 在 `ParameterShadowedFields` 命中时跳过。
  - 复检：p3 三模式 `field:5`；正式 `r19_field_param_shadow.old8` × 3 目录；xUnit `R19_MethodParamShadowsField_SkipsFieldValidation_AllModes`。
- #4（中，IL `del` 后换类型重声明重新激活旧注解）：
  - 复现：`/tmp/o8r3/p4_redeclare_retag.old8`（`g:int` → `del g` → `g:string <- "hi"` → `g <- getNull()`）`-il` 抛 `TYPE_ERROR`。
  - 修复：全局写入守卫的注解来源从「首次声明注解」（`GlobalVariableAnalysis.Annotations.TryAdd` 只存首条）改为本次声明自身的 `Id.AssumptionType`；无注解写入改走 `RuntimeGlobals.EmitLoadGuardAnnotation(name, fallbackAnnotation, fallbackAcceptsNull)`（运行期「有效注解」优先，未执行过带注解声明才回退编译期注解）；带注解声明发射 `EmitMarkAnnotationActive(name, annotation, acceptsNull)`，换类型重声明即切换守卫。
  - 复检：p4 三模式 `ok:was-null`；`build-dll` r20 产物 `ok:was-null`；正式 `r20_redeclare_retag.old8` × 3 目录；xUnit `R20_DelThenRetypedRedeclaration_UsesNewAnnotation_AllModes`、`R20_PersistedDll_RetypedRedeclarationAfterDel_UsesNewAnnotation`。
- 官方套件复查中发现并处置的既有问题（非 #1–#4 代码缺陷）：
  - `TestFiles/InterpreterTests/annotated_local_assignment_test.old8`（tracked、本轮未改）：仍编码 P9-3 之前的「块作用域/闭包写回外层注解不守卫」豁免契约，官方 interpreter 套件唯一失败（308/309）。基线核查：最后提交 `f2c59a84`，`-f` 实测在闭包写回与块作用域写入点均拒绝，与第二轮更名后的 xUnit 契约一致，属第二轮契约变更漏改的正式文件。处置：改写为「拒绝并经 `try/catch` 验证原值保持」，`-f` 通过。
  - `TestFiles/VirtualMachine/AnnotatedLocalAssignmentTest.old8`（tracked）：同一豁免契约的 VM 版本。改写为拒绝契约后按「先取返回值再断言」（`closureResult <- closureWriteback()`）组织，避免触发一个与本次无关的既有 VM 缺陷（见下条），`-vm` 通过。
  - 无关既有问题（记 `changes/Todo.md`，未修）：① VM 注解守卫异常被 `catch` 后，守卫抛出瞬间的操作数残值（`"s"`/`null`）留在共享值栈并顶替调用方已压入的实参（`Assert.Equal(5, thrower())` 报「期望值 'bad' 但实际为 '5'」），普通 `throw` 不触发——**归因更正（第四轮复审）**：HEAD 既有缺陷（旧守卫路径 `Dup → IsType → LoadConst → Throw` 未在 `Throw` 前 `Pop`），P9/P10 扩展守卫后暴露面扩大；② IL 对块作用域/闭包写回注解局部变量无写入点守卫（块作用域放行，闭包写回后在 `ToStr()` 抛 `InvalidCastException`），`-f/-vm` 均拒绝。
  - **记录撤回（第四轮复审指出，P12 已核实）**：原第 ③ 项「解释器无注解全局写入不按运行期有效注重复核（p5/p6）」在现行工作区不复现——p5/p6 探针与复审给出的三组最小复现，`-f/-il/-vm` 均抛 `TYPE_ERROR`；该条已从 `changes/Todo.md` 删除，特此更正。
- 全量验证：
  - 官方套件（`TestFiles/run_*_tests.sh --no-build`，预期错误判定完全沿用脚本 `tail -n 1 | grep -i error`）：Syntax **121/121**、Compiler **279/279**、Interpreter **312/312**（含新增 r18–r20 × 3 目录）、VM **203/203**（含新增 r18–r20）。
  - xUnit：`TodoDeterministicGapRegressionTests` **33/33**（含 3 个三模式事实 + 2 个持久化 DLL 事实）；Architecture **74/74**；全量默认档 **Failed 0 / Passed 7845 / Skipped 3 / Total 7848**（较 P10 的 7840/7843 恰增本轮 5 项新回归）。

### P12 — 第四轮复审（review.md #1–#3）缺陷修复与记录更正（2026-12-08）

范围：`review.md:394-470` 的第四轮 1 中危 / 2 低危（含记录失实更正与临时文件清理）。处理方式同前：先用 `/tmp/o8r4/*.old8` 探针复现，修复后用同一探针三模式复检，再落正式回归。

- #1（中，解释器嵌套 lambda / init 形参遮蔽字段误杀）：
  - 复现：`/tmp/o8r4/lambda_field.old8`（类 C 字段 `x:int <- 5`，方法内 `f <- (x: object) -> { x <- null; return x ?? "ok" }`）`-f` 抛 TYPE_ERROR「字段 'C.x' 类型不匹配」，`-il/-vm` 输出 `ok`/`field:5`；`init_param.old8`（init 形参遮蔽字段）同样 `-f` 误杀。
  - 根因：P11-3 的 `ParameterShadowedFields` 只覆盖方法形参；嵌套 lambda 的形参与方法体处于同一 `VariateManager`（`CapturedHomeManager` 存活时 AddChildren 而非克隆），`VisitSetStatement` 的字段即时校验按名字命中，仍把内层绑定当字段直写。
  - 修复：`VariateManager` 新增 `FieldBindingScopeDepth`（字段克隆注入帧深度，`ExecuteMethod`/`CallInit` 经 `MarkFieldBindingScope()` 标记，`CloneInternal` 传播）与 `GetBindingScopeDepth(name)`（最近绑定扫描）；解释器赋值仅当「该名字最近绑定恰好落在字段帧」时才调 `ValidateDirectFieldWrite`——方法/init 形参、内层 lambda / 嵌套函数形参与局部遮蔽均自然跳过。
  - 复检：lambda_field 三模式 `ok`/`field:5`；init_param 三模式 `field:5`；`nested_fn.old8`（嵌套具名函数）`-f/-vm` `ok`/`field:5`（`-il` 报与本项无关的既有跨模块导入错误，见下）；P11-3 的 `r17_field_trycatch_catch` 三模式仍 `caught:5`（真字段直写校验不回归）。
  - 正式回归：`r21_nested_lambda_shadow.old8` × 3 目录（输出 `ok` / `field:5` / `init-field:5`）；xUnit `R21_NestedLambdaOrInitParamShadowsField_AllModes`。
- #2（低，记录失实更正）：
  - ②a「解释器：无注解全局写入不按运行期有效注重复核（p5/p6）」不复现：重跑 `/tmp/o8r3/p5_rearm_reject.old8`、`p6_nodel_rearm.old8` 与复审三组最小复现（`/tmp/o8r4/rearm1–3.old8`：`g:int <- 5; g <- getNull()`、`del g` 后 `g:int <- 6`、`if true { g <- getNull() }`），`-f/-il/-vm` 均抛 TYPE_ERROR。已从 `changes/Todo.md` 删除该条，P11 记录处补撤回说明。
  - ②b VM 值栈污染归因自相矛盾更正：改为「HEAD 既有缺陷——旧守卫路径 `Dup → IsType → JumpIfTrue → LoadConst → Throw` 本就未在 `Throw` 前 `Pop` 栈上副本；P9/P10 把守卫扩展到全局与捕获写入后暴露面扩大，非本轮新引入」。
- #3（低）：删除本轮误生成的根目录 `-o`（493B 二进制，`-compile <in> -o <out>` 用法错误产生），已确认不存在。
- 本轮无关既有问题（记 `changes/Todo.md`）：IL 对方法体内嵌套具名函数（捕获 `this`）编译报 "Unable to import a global method or field from a different module"（`-f/-vm` 正常，`RuntimeModuleBuilder.GetMethodTokenInternal` 路径）。
- 全量验证：
  - 官方套件（预期错误判定沿用脚本 `tail -n 1 | grep -i error`）：Syntax **121/121**、Compiler **280/280**、Interpreter **313/313**、VM **204/204**（后三者含新增 r21）。
  - xUnit：`TodoDeterministicGapRegressionTests` **34/34**；Architecture **74/74**；全量默认档 **Failed 0 / Passed 7846 / Skipped 3 / Total 7849**（较 P11 的 7845/7848 恰增 R21 一项）。

## 审核后最终验证（2026-12-08）

- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj`：退出码 0，7846 通过、0 失败、3 跳过。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：退出码 0，74/74 通过。
- 性能档首次与 Architecture 并行：209 通过、1 失败；`VMMemoryUsageTests.MemoryUsage_AsyncOperation_MemoryIncreases` 的全进程内存差为 -13975696 字节，未满足其增长断言。单独重跑 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --settings Old8Lang.Tests/performance.runsettings`：退出码 0，210/210 通过。首次失败保留记录，未据重跑认定根因。
- agy 第五轮复审无本任务必须修复的问题，详见 review.md。
