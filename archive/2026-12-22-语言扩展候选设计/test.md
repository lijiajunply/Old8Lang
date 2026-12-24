# 候选语法验收计划

以下均为**验收结果**（2026-12-23 实测）。编号与 [设计稿](design.md) 一致。

| 编号 | 正例及可观察结果 | 反例、边界或副作用 |
|---|---|---|
| 01 | 从 `[1, 2, 1]` 按元素作键、递增序号作值，结果键顺序为 1、2，键 1 最终取第三次的值 | 空源为空字典。跳过的项不执行投影。投影抛错仍释放生成器 |
| 02 | `{...a, "n": 2, ...b}` 中 b 的同名键获胜，a、b 均不变 | `{...a, ...b}` 仍走列表规则。字典展开遇 null 报错且后项零求值 |
| 03 | `0 <= next() < 10` 中 next 恰好一次 | `3 < 2 < fail()` 返回 false，fail 零调用。混向比较定位到第二个比较符 |
| 04 | `type Id <- int` 可直接接受整数，跨模块导入保持同义 | 循环别名给出路径。仅用别名区分签名不能形成新重载 |
| 05 | 相同声明、相同底层值相等，独立声明可作不同字典键 | 传 `OrderId(1)` 给 `UserId` 形参必须失败。模块重命名不能制造新身份 |
| 06 | 两个字符串字面量组成的联合可用两个无守卫分支穷尽 | 遗漏分支或仅带守卫的分支触发对应静态诊断。布尔真不能充当整数 1 |
| 07 | `Pair<int>()` 与 `Pair<int, string>()` 命中相同特化 | 拒绝非尾部默认参数、循环依赖和约束冲突，推断冲突不能回退默认项 |
| 08 | 同一闭包按函数类型传递并调用一次，捕获写回可见 | 元数不符拒绝。未知回调输出类型错误时指向调用点，不额外执行回调 |
| 09 | 对可空局部提前返回后，编辑器与静态分析看到非空类型 | 赋值回 null、可能写回的调用后不可沿用旧证据，属性读取次数不变 |
| 10 | Age 接纳 0、150。传入普通整数时按声明检查 | 负数和 151 拒绝，写入失败保留旧值。无注解变量不受约束 |
| 11 | `Ok(null)` 解包后仍继续。不同成功类型的 Err 保留错误载荷，退出执行清理一次 | 非 Result、错误类型冲突、禁用上下文报错。回归 `T?`、`?.`、`?[`、`??`、`??<-`、同一行和跨行三元 |
| 12 | 主体结束等待全部子任务，外部任务不受影响。嵌套作用域按内外顺序完成 | 失败取消兄弟任务，重复等待不重复记错。验证多故障顺序及主动提前退出 |
| 13 | 成功、异常、取消和提前返回都恰好等待一次释放，嵌套逆序 | 获取失败不释放。主体与释放双失败保留两个错误。重复释放不重复执行 |
| 14 | 余额 10 增加 3，后置比较 13 与入口 10 加 3。重复读取入口快照值一致 | 拒绝 getter 和嵌套快照。检查整数边界、清理后状态、三档静态诊断及异常退出 |
| 15 | 零轮检查 1 次，正常执行 3 轮检查 4 次，continue 回边只检查一次 | break 对退出状态检查一次。主体异常不被额外检查覆盖 |
| 16 | 构造、复制和反序列化均对最终记录校验一次 | 从合法记录复制非法值时抛不变量错误，原值及哈希不变 |
| 17 | `comptime square(16)` 三模式均得 256。修改函数体后缓存失效 | 拒绝 I/O、递归和预算超限。纯语法检查不执行函数，不读依赖文件 |

## 文档复查

设计、清单和验收表各包含 01 至 17 的全部编号，每个编号恰好一次。相对链接与章节锚点已核验。仓库检查结果见 [同轮定稿复查](../2026-12-22-语法精简与循环模式/test.md#定稿复查)。

## 执行要求

- 按 [测试指南 §4](../../Docs/TESTING_GUIDE.md#4-新语法的测试顺序) 逐级验证语法、解释、IL、VM。Parser 断言 AST 和位置。Conformance 断言值、输出、求值次数、错误阶段、错误码与行号。登记语法清单。
- 并发测试用可控任务和事件验证顺序，按仓库要求标记 Performance 并单独运行性能档。避免依赖固定休眠。静态分析场景记录 CLI 与 LSP 的一致性。
- 每项实现后运行 `python3 tools/dev_check.py` 及默认项目门禁。此处只列未来验收要求，本轮自检不能代替这些测试。

## 设计依据

- [表达式与集合支持矩阵](../../Docs/MODE_SUPPORT.md#4-表达式) 和 [集合产生式](../../Docs/Old8Lang.ebnf) 用于确认现有推导、展开、字典和花括号语境。
- [类型系统](../../Docs/ARCHITECTURE.md#72-核心组件)、[语义与类型推断](../../Docs/ARCHITECTURE.md#722-静态语义与类型推断) 和 [模式矩阵](../../Docs/MODE_SUPPORT.md#15-类型系统) 用于核对动态类型及静态证据的边界。
- [规约和暂缓项](../../Docs/MODE_SUPPORT.md#已知限制)、[异步编程](../../Docs/MODE_SUPPORT.md#8-异步编程) 和 [Result](../../Docs/API_REFERENCE.md#313-result-值) 用于核对现有运行语义。

## 实测记录（2026-12-23 修复复查）

17 项扩展已在解释（`-f`）、IL（`-il`）、虚拟机（`-vm`）三模式实现并通过验收；修复复查补齐了审核指出的解析歧义、语义边界、跨模块别名身份/产物快照、容器元素校验、并发/清理错误文案统一与静态分析问题。

- 三模式正式验收：
  - `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/CandidateExtensionsCrossModeTests.cs`（6 项）：集合扩展、透明别名/字面量/精化/strong distinct、泛型默认与函数类型（含 VM 函数类型别名参数校验、默认泛型返回注解、嵌套容器别名校验）、循环不变量、comptime 及拒绝边界。
  - `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/ResultPropagationAndAwaitUsingCrossModeTests.cs`（6 项）：Result 后缀传播（成功/错误、`Ok(null)`、错误不写目标、清理、非 Result/未注解/错误类型不匹配/同名用户 union 拒绝）与 `await using`（正常/提前返回/异常/嵌套逆序/取消仍等待清理/双失败 `AggregateError` 顺序/协议拒绝/清理失败传播）。
  - `tests/Old8Lang.Tests.Conformance/Language/Concurrency/AsyncScopeCrossModeTests.cs`：结构化并发取消、去重、多故障顺序与提前退出。
  - `tests/Old8Lang.Tests.Runtime/Semantic/ContractBranchStaticTests.cs`（含前置区间推理）：`checked` 警告、`strict` 错误、动态模式不报。
  - 补记：`SYN-OP-002` 场景目录同时保留正向链式比较与混向拒绝负例，目录覆盖率检查通过。
- 本轮额外修复：VM 函数类型别名与默认泛型注解匹配、解释器函数类型实参递归泛型替换、`function` 类型接受 async 返回值、嵌套容器（`list`/`dict`/`tuple`）别名与字面量元素校验、IL 热路径类型校验零额外分配（通过 `PerformanceSmoke` 分配预算）、LSP 上下文关键字补全测试同步。
- 全量门禁结果：
  - `python3 tools/dev_check.py`：布局/规范、全解决方案 `warnaserror` 编译、Architecture 边界测试（77 passed）全部通过。
  - `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（最终复核后全量）：
    - Parser 1442 passed；
    - Conformance 2831 passed；
    - Runtime 417 passed；
    - Backends 1749 passed；
    - Libraries 170 passed；
    - LanguageServer 932 passed；
    - Integration 572 passed；
    - 合计 8113 passed，失败 0、跳过 0、已知缺陷回归 0；场景映射由门禁脚本核验通过（2753/3092 已覆盖，3029 场景执行）。
  - 新增/强化用例：`CandidateExtensionsSyntaxTests`（AST/位置/关键字、`comptime` 负号与子表达式、Result 传播跨行三元/类型声明消歧、缺冒号诊断、async scope 非可恢复上下文拒绝）、`CandidateExtensionsLanguageServerTests`（高亮/符号/悬停/补全）、`ContractBranchStaticTests`（局部已知标量、区间补充、返回表达式区间）、`NarrowingFlowTests`（取反空值检查收窄）与 `CandidateExtensionsCrossModeTests`（单字面量别名、可空函数类型、嵌套函数容器、无效 distinct 底层拒绝）；既有 Parser 差分金标准保持不变。

### 本轮补充修复与验收（2026-12-23 复核后）

- IL 默认/显式泛型类字段写入校验：解析默认类型实参并代入字段注解，`Box()` / `Box<int>()` 错误底层值三模式均拒绝。
- 跨模块同名声明的透明/强类型别名改为模块内部限定键；`from ... as` 重命名导入保留声明身份，平铺导入同名冲突拒绝；三模式与 VM 字节码往返一致。
- `TypeAliasRuntime` 修复整体可空联名/交叉/函数类型匹配、嵌套 `dict`/`tuple` 元素校验与跨模块身份；VM 2.3 字节码可选尾部别名快照、IL 生成入口内嵌别名描述恢复（无别名时字节码布局不变）。
- `await using` 取消与清理双失败的三模式外层/内层 `AggregateError` 顺序与 `OPERATION_CANCELLED_ERROR` 文案统一；使用 `TaskCompletionSource` 握手消除固定休眠竞态。
- 静态规约补充局部已知标量（含简单算术）传入 `requires`、`ContractResultPredicate` 区间路径；record 不变量构造/`with`/反序列化与 `old(this.field)` 进入正式三模式测试。
- LSP/Parse 回归：新增 `CandidateExtensionsLanguageServerTests`、`CandidateExtensionsSyntaxTests`；`CandidateExtensionsCrossModeTests` 与 `ResultPropagationAndAwaitUsingCrossModeTests` 改为输出断言、三模式拒绝与确定性并发；清理断言弱项与空 catch。
- 最终复核补齐：VM 类型匹配对泛型引用容器恢复 null 契约（`list<int>`/`array<int>`/`dict<...>` 注解接受 null），`TaskLangValue.AwaitAsync()` 链接任务/外部取消令牌后保留 `Task.WhenAll` 组合取消到 `OperationCancelledError` 的映射；补充跨模式动态边界 `Err` 载荷、重复失败去重、单字面量/可空函数类型/嵌套函数容器与无效 distinct 底层拒绝回归。

## 仍存在的架构限制

- 解释器与 VM 的异步执行沿用各自 worker 线程模型：`await using` 的清理等待依赖该模型同步等待任务完成，未改造为无阻塞状态机挂起/恢复；IL 路径为真正的异步状态机。
- 类成员上的显式/推断泛型方法调用仍属既有未支持能力（不影响 01–17 在本轮验收范围内的类泛型特化与泛型函数调用）。

## 2026-12-23 审查回归

- 修复前新增解析测试在 `comptime - 1` 得到错误的前缀节点。修复后 `dotnet test tests/Old8Lang.Tests.Parser --no-build` 通过 1444 项。
- `dotnet test tests/Old8Lang.Tests.Conformance --no-build --filter 'FullyQualifiedName~CandidateExtensionsCrossModeTests|FullyQualifiedName~AsyncScopeCrossModeTests|FullyQualifiedName~ResultPropagationAndAwaitUsingCrossModeTests'` 通过 30 项。用例按解释、IL、VM 顺序验证。减法与负数结果为 4、4、-1，嵌套调用得 16，透明别名得 4，直接与间接递归及不满足精化谓词的返回值均拒绝。
- 首轮去重修改暴露 VM 同步等待包装异常导致的重复计数。修复后同一故障经 await 传播仅计一次，独立同文故障聚合数量为 2。后者另用 `--settings tests/RunSettings/performance.runsettings --filter FullyQualifiedName~IndependentThrowsWithSameMessageAreAggregated` 通过。
- `python3 tools/dev_check.py` 首次发现编译期求值文件超过 600 行。拆分注解校验后布局、全解决方案警告视为错误构建及 77 项 Architecture 测试均通过。
- 完整 `dotnet test tests/Old8Lang.Tests.Conformance --no-restore` 通过 2837 项，失败与跳过均为 0。该轮使用拆分注解文件前的构建，拆分后重跑了完整 Parser 和上述 30 项三模式定向测试。

## 2026-12-23 第二轮审查回归

`CandidateExtensionsCrossModeTests.Boundaries.cs` 新增 12 项。先用 CLI 的 `-s`、`-f`、`-il`、`-vm` 依次验证九个复现，再补延迟字段初始化、空异常加清理失败和泛型别名 Outcome<Age> 传播合法及非法载荷。每个正式用例通过共享助手依次断言解释、IL、VM 输出。

- `dotnet test tests/Old8Lang.Tests.Conformance --no-restore --filter 'FullyQualifiedName~CandidateExtensionsCrossModeTests|FullyQualifiedName~AsyncScopeCrossModeTests|FullyQualifiedName~ResultPropagationAndAwaitUsingCrossModeTests'` 默认档通过 41 项。VM 首轮捕获写回错误地得到 -1，原因是预声明只分配槽位；补充外层声明注解后得到 TypeError 且保留 1。
- `dotnet test tests/Old8Lang.Tests.Conformance --no-build --settings tests/RunSettings/performance.runsettings --filter 'FullyQualifiedName~Boundary_ScopeNull|FullyQualifiedName~IndependentThrowsWithSameMessageAreAggregated'` 通过 2 项。
- 首轮取消清理双故障用例出现清理任务继承取消的时序问题。解释器在启动释放时隔离外部取消作用域，`--filter FullyQualifiedName~AwaitUsing_Cancellation` 的两项测试连续五轮通过。
- Runtime 旧测试将两次独立创建的同文异常当成同一故障。现分别断言同一实例只传播一次和不同实例聚合两项。`dotnet test tests/Old8Lang.Tests.Runtime --no-restore` 通过 418 项。
- `dotnet test tests/Old8Lang.Tests.Parser --no-build` 通过 1444 项。Backends 使用 `--filter 'FullyQualifiedName~Closure|FullyQualifiedName~Field|FullyQualifiedName~DefaultParameter|FullyQualifiedName~GenericDefault|FullyQualifiedName~TypeTemplateTests'` 通过 101 项。
- `dotnet test tests/Old8Lang.Tests.Conformance --no-build` 默认档全量 2847 项通过，0 失败、0 跳过。全量启动后新增的 Outcome<Age> 正反例已在上述 41 项定向测试中通过。另发现普通函数调用作为默认参数时 VM 拒绝 CallExpression，已用无别名的脚本确认并登记到 changes/Todo.md。
- `git diff --check` 与 `python3 tools/dev_check.py` 通过，布局、零警告构建与 77 项 Architecture 验证通过。

## 2026-12-23 第三轮审查回归

新增 `CandidateExtensionsCrossModeTests.Signatures.cs` 共 12 项，按解释、IL、VM 顺序执行。首批 9 项在修复前均能复现，后补推断优先于默认类型、非有限浮点字面量两项，以及无默认泛型参数冲突推断保守拒绝一项。四项编译期溢出测试均按具体的 `CompileTimeError` 断言。

- `dotnet test tests/Old8Lang.Tests.Parser --no-build` 通过 1444 项。初版公开占位属性改变了 AST 差分快照，改为内部属性后通过，未为该属性改动金标准。
- `dotnet test tests/Old8Lang.Tests.Conformance --no-build --filter 'FullyQualifiedName~CandidateExtensionsCrossModeTests|FullyQualifiedName~Generic|FullyQualifiedName~FunctionType|FullyQualifiedName~Callback'` 通过 191 项，含新增 11 项。
- `dotnet test tests/Old8Lang.Tests.Runtime --no-build` 通过 418 项。
- `dotnet test tests/Old8Lang.Tests.Backends --no-restore --filter 'FullyQualifiedName~Generic|FullyQualifiedName~FunctionType|FullyQualifiedName~Callback|FullyQualifiedName~Field|FullyQualifiedName~Closure|FullyQualifiedName~TypeTemplateTests'` 通过 164 项。首次运行发现两项 VM 嵌套泛型回归，构造时内层 T、K、V 未特化。改用递归替换后通过，保留完整返回值校验。
- `python3 tools/dev_check.py` 通过布局、零警告构建和 77 项 Architecture 测试。
- 追加检查：IL 的 `ValidateGenericCallInference()` 改为复用 `GenericTypeInference.InferTypeArgumentsFromPatterns()` 合并约束（数值提升、类型冲突、默认类型与未知证据分开处理），修复无默认泛型 `func pick<T>(a:T,b:T)` 传 `1` 与 `"s"` 时 IL 仍输出 `1` 的遗漏。`CandidateExtensionsCrossModeTests` / `Generic` / `FunctionType` / `Callback` 过滤共 192 项通过，Backends 定向 164 项通过。直接全量 Conformance 时两项 IL 分配冒烟超出旧基线（5.6 MB / 3.75 MB、21.1 MB / 20 MB），与本轮编译期推断修改无关，已登记到 `changes/Todo.md`。

## 2026-12-23 第四轮审查回归

以提交 `f940ba27` 构建临时基线，与工作区逐项对照三模式输出，区分新增回归与存量问题。第三轮记录未提及的 `SYN-FN-006-N2`（VM 泛型扩展方法）失败在本轮确认为回归并修复。

- 新增 `CandidateExtensionsCrossModeTests.Regressions.cs` 共 17 项、`ContractFactsStaticTests.cs` 共 5 项，`ContractBranchStaticTests` 增加 4 项。`comptime` 负数断言类型，不只比较打印结果。
- 首轮全量门禁发现 `AsyncStreamTests.MultipleAsyncStreams_CompilesAndExecutesCorrectly` 偶发编译失败。生成的源码缺少与 `finally` 配对的 `try`，原因是转译期间重复读取进程级性能分析开关。改为每次转译只读取一次。
- 静态规约检查另发现 `requires` 在循环、`catch`、`finally`、解构、闭包与跨函数写回后沿用旧值而误报，已统一撤销；必然违反仍会报告。
- 字节码互读：基线生成的 `.o8c` 可由当前 VM 执行；当前生成的无别名 `.o8c` 可由基线 VM 执行；含别名的产物在独立进程中保留约束。
- 性能：200 个函数、2 万次循环内 `comptime`，解释模式由约 5.5 秒降至约 0.3 秒。
- `python3 tools/dev_check.py` 通过，零警告，Architecture 77 项通过。
- 默认档全量门禁（Release）结果：Parser 1444、Conformance 2879、Runtime 427、Backends 1749、Libraries 170、LanguageServer 932、Integration 572，合计 8173 项通过，失败 0、跳过 0。
- 第三轮登记的 IL 集合分配超基线未复现：Debug 单独运行 6 项通过，Release 全量也未失败。

审查中确认的存量问题已登记到 [Todo](../../changes/Todo.md)，未随本轮修改。
