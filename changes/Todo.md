# 全局待办清单（Todo）

## 开发方案索引

2026-12-29 核对。下表列出仍在推进的专项，各自的清单记录实施与验收进度。

| 专项 | 当前进度 | 下一步 |
|---|---|---|
| [语言能力增强与语法/API 演进（W1–W6）](2026-12-29-语言能力增强与语法API演进/task.md) | 总方案已定稿（W1 `<-?`、W2 类 `async func`、W3 API 现代化、W4 `Set`/`Bytes`、W5 `or` 模式与形参解构、W6 工程库/`@test`/异步底座），待开始实施 | 确认后按 M1（W1 `<-?` 重构）起跑 |
| [VM 性能优化达到原生 0.75 倍](2026-12-29-VM性能优化达到原生0.75倍/task.md) | 方案已定稿（D1 `VmList` 对标 `List<int>`、D2 无写屏障标量对象、D3 `ILGenerator` 提前至 P1 均已确认），基线 `d78c710b` | 按 P0–P5 推进，首步执行 P0 差分护栏与热路径止血 |
| [Todo 遗留问题修复](2026-12-29-Todo遗留问题修复/task.md) | 方案已写：90 条按根因分为 10 个工作包，附 16 项待裁定推荐结论 | 维护者确认裁定 R1–R16；并行开展单点修复与门禁稳定性（P1） |
| [语言契约测试体系](2026-12-23-语言契约测试体系/task.md) | 默认 PR 档 13,075 条全部通过，扩展档全量矩阵与随机对比通过，覆盖缺口基线清零，VM 等待项已转为精确 KnownDefect，夜间全量矩阵入口已合入；严格档仍受既有已知缺陷与待裁定契约阻断 | 修复严格档既有缺陷与待裁定行为，补齐三平台 strict 与云端耗时验收 |
| [GitHub 云端专项验收](2026-12-24-GitHub云端专项验收/task.md) | 三平台 default/PR 与单独 30 分钟长稳均为 `accepted`；full 被 Linux strict 的 869 KnownFailure / 24 Undecided 阻断；性能云端筛查与本机控制组均为 `local-review`；连续三次完整通过条件未满足，项目提醒未启用 | 在所属专项修复严格档缺陷后重跑 full；低负载环境按原方案复测性能；继续累计可追溯的完整通过运行 |
| [DSL 编辑器集成](2026-12-23-DSL编辑器集成/task.md) | macOS/Linux 自动化与两编辑器真实窗口信任、补全、悬停、语义高亮通过（2026-12-29 修复 IDE 三处问题，见 test.md §9） | 在同一最终候选复验 Windows 进程清理 |
| [性能诊断与优化建议](2026-12-24-性能诊断与优化建议/task.md) | 已有静态诊断收集器和 IL 提示规则（35 项测试），解释器性能基线设计与计时边界已并入 | 补 P0/P1 对照与信息不足提示，实现 VM 规则与 CLI 入口，完成解释器性能基线 P0–P4 |

2026-12-29 归档包括 [VM 自适应分层 JIT 与热点优化](../archive/2026-12-22-VM自适应分层JIT与热点优化/task.md)（最终保持默认 Eager，Adaptive、`shared-osr` 与 Tier 2 关闭）、[IL 与 VM 覆盖率](../archive/2026-12-23-IL与VM覆盖率/task.md) 和 [S0–S3 语法与类型推断](../archive/2026-12-27-S0-S3语法/task.md)。

2026-12-28 归档包括 [IL 强类型特化](../archive/2026-12-23-IL强类型特化达到原生性能/task.md#p5-状态)、[浏览器 Playground](../archive/2026-12-23-WebAssembly在线Playground/task.md)、[同名分派核验](../archive/2026-12-28-Playground同名分派核验/task.md) 和 [主线开发整合](../archive/2026-12-28-主线开发整合/task.md)。

## 遗留问题索引

[多模式](#语言行为多个模式) · [解释器](#语言行为解释器) · [IL](#语言行为il) · [VM](#语言行为虚拟机) · [测试与门禁](#测试与门禁) · [语法与文档](#语法与文档契约测试发现未裁定) · [扩展库](#扩展库) · [CLI 与预处理](#cli-与预处理)

- 这里记录专项之外的待办。修复合入后移除对应条目，同步更新[模式缺陷表](../Docs/MODE_SUPPORT.md#已登记缺陷)。
- CMD 编号对应[裁定表](2026-12-23-语言契约测试体系/design.md#6-裁定表)。[缺陷清单](2026-12-23-语言契约测试体系/defects.md)保留历史调查，当前登记见 [known-defects.json](../tests/Catalog/known-defects.json)。
- [IL 特化调研](../archive/2026-12-23-IL强类型特化达到原生性能/spec.md)在 `335615e9` 上发现的差异已按归属并入下方各节。未复测的现象仍需验证。

## 语言行为：多个模式

- [ ] **导入模块中的预编译指令未被处理**（CMD-115）。

- [ ] **整数幂与集合求和溢出**（CMD-026）：`2 ^ 40` 与 `[2147483647, 1].Sum()` 应报 `OVERFLOW_ERROR`，须补齐三模式的溢出检查。
- [ ] **浮点除零**（CMD-027、CMD-032）：`7 / 0.0`、`7.5 % 0.0`、`0.0 ^ -1` 应统一报 `ZERO_DIVISION_ERROR`。复核 VM 返回 `Infinity` 或 `NaN`、IL 取余定位到 `0:0` 的情况。
- [ ] **逻辑运算符优先级**（CMD-028）：改为 `and` 高于 `xor` 高于 `or`，同步修改语法文档 §4.1 和 EBNF。
- [ ] **`await` 的结合方式**（CMD-029）：`PrimaryParser` 用完整表达式解析 `await` 的操作数，应只取基本表达式。
- [ ] **类中的 `async func` 不可调用**（CMD-021）：`await using` 的 `DisposeAsync()` 目前须写成返回任务的普通方法。
- [ ] **生成器内的 `defer`**（CMD-005）：三个模式各不相同，都不正确。
- [ ] **推导式内的 lambda**（CMD-019）：IL 引用了不存在的 `__lambda_N`；VM 没有逐轮捕获。
- [ ] **超过 7 个元素的元组不能传给宿主方法**（CMD-099）：解释器和 IL 的 `TupleLangValue.GetValueTupleTypeStatic` 对第 8 个元素又包了一层元组类型，因此找不到 `ValueTuple` 构造函数；VM 传出内部的嵌套编码，7 个元素时也是如此。
- [ ] **抛出字符串时 `catch` 得到的类型仍有不一致**：VM 的 `Task.Run` 回调包装为 `CustomError`；`Filter` 等其他带回调的方法，解释器和 VM 包装为 `InvalidOperationError`，IL 保留原值。异步函数和 `Map` 回调已统一为原值（CMD-103、CMD-104），这些不在那次裁定范围内，须另行确定。
- [ ] **异步按钮抛出字符串时行号错误**（CMD-102）：解释器和 IL 不指向 `throw` 所在行，抛出错误对象时正常。
- [ ] **不可变列表 `SetItem(i, null)` 写入的是 `0`**：三个模式都如此，应保留 `null`。
- [ ] **CSV 写出后读回会丢失双引号**：`FormatCsvLine` 把 `"` 写成 `""`，`ParseCsvLine` 只把它当作引号开关。三个模式相同。
- [ ] **VM 中宿主任务的类型名**：`typeof(client.GetAsync("x"))` 在 VM 得到 .NET 内部类型名（如 ``AsyncStateMachineBox`1``），解释器和 IL 得到 `Task`；读取失败任务的 `.Result` 时，VM 得到没有 `ErrorCode` 的 `AggregateException`，解释器和 IL 得到原错误。
- [ ] **宿主任务的组合与 `.Result`**：VM 的 `Task.WhenAll`、`Task.WhenAny` 不接受宿主任务，报 `TYPE_ERROR`，解释器和 IL 可以；宿主任务超时后读取 `.Result`，解释器和 IL 得到 `CustomError`（“A task was canceled.”），丢失原类型和消息。直接 `await` 已修正（CMD-105）。
- [ ] **VM 导入模块后，主脚本错误显示模块的源码片段**：运行时解析模块会改写当前的源码上下文，结束后没有恢复。行列正确，片段取自最后解析的模块；`-vm` 和 `-execute` 都如此。2026-12-25 实测。
- [ ] **VM 把整数当作函数索引**：`{1, 2}.Map(5)` 在 VM 会调用字节码中的第 5 个函数，解释器和 IL 报 `INVALID_OPERATION_ERROR`。
- [ ] **`Thread.Cancel()` 在启动前调用**（CMD-056）：解释器和 IL 无效果，VM 使 `Start()` 报错。须先确定正确行为。
- [ ] **`Assert.Throws` 吞掉断言失败**（CMD-057）：解释器和 IL 把回调内的断言失败当作“抛出了异常”，可能造成假通过，异步函数相同。VM 原样上报，更合理。统一前须确认现有测试没有依赖解释器的行为。
- [ ] **`using` 块内变量的可见性**（CMD-018）：解释器和 VM 应与 `if`、`await using` 一致，块外不可见。
- [ ] **无实参的语句调用报错时行号不对**：`x <- 1` 后另起一行写 `ParallelMap()` 或缺参数的 `f()`，VM 报上一条语句的行号，解释器报 `0:0` 或函数声明处。解析器没有给语句形式的调用节点及其函数名填位置；有实参时 VM 取实参所在行，结果正确。
- [ ] **类型校验与同名局部变量**（CMD-011、012、013、017）。统一静态字段、属性和 `list<int>` 字段的写入校验，确保带注解的局部声明不改写全局同名变量。
- [ ] **`:int` 函数的返回值校验**（CMD-007）：`return null` 在 IL 返回 `null`，解释器和 VM 报 TYPE_ERROR。返回 `3.7` 时，解释器和 IL 接受，VM 报 TYPE_ERROR。
- [ ] **目标函数类型变量的实参数量错误码不一致**：`square:(int) -> int <- (x) -> x` 后调用 `square(1, 2)`，解释器与 VM 报 `ARGUMENT_ERROR`，IL 报 `TYPE_ERROR`（回调参数数量不匹配）。错误实参 `square("bad")` 与返回类型冲突 `(x) -> "bad"` 三模式均报 `TYPE_ERROR`；2026-12-28 实测，待统一动态契约。
- [ ] **派生类以不同参数类型声明同名方法**（CMD-015）：基类 `score(x:int)`、派生类 `score(x:string)`，对派生实例调用 `score(1)`，IL 调用基类版本，解释器和 VM 报 TYPE_ERROR。
- [ ] **函数名被重新赋值**（CMD-016）：`func f(n:int):int { return 1 }` 后执行 `f <- (n:int) -> 2`，`f(0)` 在 IL 得 `2`，解释器和 VM 得 `1`。
- [ ] **形参改写为其他类型**（CMD-008）：`x:int` 形参执行 `x <- "s"`，IL 报 TYPE_ERROR，解释器和 VM 接受。
- [ ] **`double` 变量或形参接收整数**（CMD-009）：`x:double <- 3` 后 `x / 2`，IL 得 `1.5`，解释器和 VM 得 `1`。
- [ ] **`字典 as 类` 写入错误类型时三种模式的错误类型不同**：`{"x": "s"} as Pt`（`x:int`）解释器报 `NullReferenceError`，VM 报 `CastError`，IL 在字段初值为字面量时报 `TypeError`。解释器泄漏了空引用错误，应使用哪种错误须先确定。
- [ ] **`double` 字段接收整数的语义待裁定**：写入 `3` 后三种模式都保留 `Int`，`x / 2` 得 `1`。CMD-009 只写明变量和形参应转为 `double`，须确认字段是否相同。IL 的 `double` 字段因此只能动态存储，读取累加比 `int` 字段慢两个数量级，见 [评估](../archive/2026-12-23-IL强类型特化达到原生性能/design.md#51-字段存储)。
- [ ] **`double` 加法产生 NaN**（CMD-052）：正负无穷相加，解释器报 OVERFLOW_ERROR；IL 赋给 `double` 局部变量时得 NaN，直接返回时报错；VM 得 NaN。

## 语言行为：解释器

- [ ] **模块函数内使用 `Task` 报 `NAME_ERROR`**（CMD-111）。
- [ ] **生成器内 `select` 的发送分支输出缺失**（CMD-112）。
- [ ] **异步函数内联合类型变量赋值误报 `TYPE_ERROR`**（CMD-113）。

- [ ] **生成器内的具名局部函数读不到外层形参**（2026-12-28）：遍历 `gen(2)`，其中 `func gen(n:int) { func add(x:int) { return n + x } yield add(1) }`，解释器在读取 `n` 时报 `NAME_ERROR`，IL 和 VM 均输出 `3`。改用 `add <- (x:int) -> { return n + x }` 后三模式均输出 `3`。
- [ ] **`using` 不调用大写的 `Dispose()`**（CMD-004）。
- [ ] **`using` 释放时读不到全局变量，异常也被吞掉**：`dispose()` 内访问模块变量会失败，但没有任何提示，释放动作因此中断；直接调用 `r.dispose()` 正常。IL 能读到变量，但同样吞掉 `dispose()` 抛出的异常，VM 会上报。须先确定释放异常的正确行为。
- [ ] **静默忽略对宿主只读属性的赋值**（CMD-100）：如 `r.Status <- 500`，应与 IL、VM 一样报错。
- [ ] **极小除数被当作零**（CMD-035）：`DoubleLangValue.Divide`、`Mod` 以 `0.000001` 为阈值，应只判断恰为零。IL 的 `%` 也受影响。
- [ ] **经模块别名读变量得到旧值**（CMD-091）：`a.bump()` 修改模块变量后，`a.count` 仍为导入时的值，`a.get()` 正确。

## 语言行为：IL

- [ ] **`del` 在 `defer`、实例方法、静态方法内编译失败**（CMD-108）。
- [ ] **`finally` 内循环的 `continue`/`break` 报 `RUNTIME_ERROR`**（CMD-109）。
- [ ] **`finally` 内嵌套 `try`/`finally` 触发 IL 校验失败**（CMD-110）。

- [ ] **不能调用接口类型形参的方法**（CMD-040）：`func f(x:Shape):int { return x.area() }` 在编译期报 METHOD_NOT_FOUND_ERROR，接口方法有无默认实现都一样。接口类型的变量、字段、返回值和列表元素正常。
- [ ] **`spawn(f).Retry(n)` 不重试**（CMD-041）：首次失败后直接抛出。现有用例只覆盖首次即成功的函数。
- [ ] **表达式中自增布尔或字符串变量**（CMD-092）：报 `ROSLYN_R1_UNSUPPORTED`，应为 `INVALID_OPERATION_ERROR`。数值变量已正常。
- [ ] **私有方法检查可绕过**（CMD-022）：`A().p()` 或经未注解形参调用时不检查。
- [ ] **解构绕过别名约束**（CMD-003）：元组和数组解构都可写入越界值。
- [ ] **字段 `+<-` 不校验类型**（CMD-010）。
- [ ] **静态字段默认值引用顶层变量**（CMD-044）：报 NAME_ERROR。
- [ ] **默认值可引用其他形参**（CMD-031）：应拒绝。
- [ ] **缺失的枚举成员**（CMD-047）：报 ATTRIBUTE_ERROR，其他模式为 NAME_ERROR。
- [ ] **内置函数参数个数不符时，IL 的错误码不同**：`ParallelMap()` 在解释器和 VM 报 `ARGUMENT_ERROR`，IL 报 `INVALID_OPERATION_ERROR`。IL 的调用边界把个数检查失败与执行失败归为一类。
- [ ] **无限递归**：IL 栈溢出并终止进程（CMD-023）。解释器和 VM 已提供可捕获的 RecursionError。
- [ ] **类型别名遮蔽标量注解名**（CMD-050）：`type Number <- int` 后 `func f(x:Number):object { return x }`，`f(3)` 在 IL 按内置 `number` 转成 double，解释器和 VM 保持 int。
- [ ] **单个大写字母的类名跳过类型校验**（CMD-051）：`class A {...}` 的 `a:A` 变量在 IL 可改写为 `5`（`A` 被当成泛型形参），解释器和 VM 报 TYPE_ERROR。
- [ ] **IL 不校验非原生存储字段的动态写入**：`p.x +<- "x"` 与经 `object` 接收者的 `o.x <- "s"` 能写入这类 `int` 字段，解释器和 VM 报 TYPE_ERROR。不限于未特化的类，普通类中无初值或初值不是字面量的 `int` 字段也受影响，IL 的 `字典 as 类` 同样会接受，情形见 [IL 字段写入校验](../Docs/MODE_SUPPORT.md#il-字段写入校验)。原因：`GetConstrainedFieldAnnotation` 只覆盖原生存储和带别名约束的字段，其余字段由 `TrySetField` 直接写入。
- [ ] **枚举写入 `int` 变量或形参**（CMD-053）：`x:int <- Color.Green` 解释器和 VM 报 TYPE_ERROR，IL 得到整数 `1`（字段已按 2026-12-24 裁定报错）。

## 语言行为：虚拟机

- [ ] **推导式的元素为函数调用时结果为空**（CMD-114）。

- [ ] **私有方法访问判定过宽**（CMD-022）：`ExecuteBytecodeInstanceMethodCall` 把“任一活跃帧的首个实参是同类实例”当作类内调用，因此首参恰为该类实例的普通函数会被放行。
- [ ] **函数值的形参注解未校验**（CMD-001、CMD-002）：`CallDynamic` 只校验附着了声明签名的函数值，lambda 自身的注解没有检查。
- [ ] **静态字段与 mixin 字段的默认值为非常量表达式**（CMD-030、CMD-044）：VM 的 `EvaluateConstantExpression` 仍只接受常量，字段初始化尚未改用运行期初始化函数。
- [ ] **列表推导式的循环变量覆盖外层同名变量**（CMD-097）：函数内的局部变量同样受影响。
- [ ] **lambda 直接返回含外层变量的数组时报 `NAME_ERROR`**：函数内 `p <- 1`，`q <- () -> [p, 2]`，调用 `q()` 时找不到 `p`；解释器和 IL 正常。
- [ ] **选择性导入的宿主函数不支持命名实参**（CMD-101）：写成 `模块.函数(名称: 值)` 时正常。
- [ ] **`is Pair` 对泛型实例为假**（CMD-014）。
- [ ] **`/`、`%` 不接受枚举作右操作数**（CMD-043）：`7 + C.D`、`C.D % 2` 正常。
- [ ] **泛型类构造不支持命名参数**（CMD-046）：`Box<int>(v: 3)` 报缺少参数，`Box(v: 3)` 编译失败。
- [ ] **`TestRunner` 结果中的字符串不能调用字符串方法**（CMD-048）：`r["errorMessage"].Contains("x")` 报错，拼接空串后仍报错。推测 `ConvertTestResult` 返回的字典保留了语言值包装，未深查。
- [ ] **VM 回调入口未校验参数类型注解**：`CallFunctionObject`、`CallCallableReentrant`、可调用字段、运算符重载和属性访问器等路径直接调用函数，不走 `ValidateParameterTypes`。带注解形参的函数被 `Map` 等回调以错误类型调用时，函数体会按错误类型执行（例如标注 `flow: Flow` 的形参实际收到 list，可命中 `list` 的内置异步方法）。Playground 预检当前不把参数类型注解当作接收者证据；应统一校验 VM 回调入口并补跨模式测试。
- [ ] **VM 异步生成器提前关闭吞掉清理异常**：`async for ... { break }` 关闭异步生成器时，若其 `finally` 抛出异常（如递归耗尽 `RECURSION_ERROR` 或 `ValueError`），解释器会向外传播，VM 的异步枚举器走 `CloseQuietly` 吞掉了该错误；同步生成器、`VmRecursionTests` 与 Playground 不受影响。

## 测试与门禁

- [ ] **Windows 上 `IdeExecutionSessionTests` 临时目录清理报文件占用**：2026-12-29 GitHub Actions run `52558695239` Windows 默认档唯一 Integration 失败为 `IdeExecutionSessionTests.MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing`，`Directory.Delete(dir, recursive: true)` 抛 `IOException`（临时目录被另一进程占用，可能与后台监视器/任务释放时机有关）；非 DSL 编辑器问题。
- [ ] **`DirectedReplayPilotEvidenceTests` 依赖未入库的契约设计文档**：2026-12-29 GitHub Actions 三平台默认档均因缺少 `changes/2026-12-23-语言契约测试体系/design.md` 导致 `PilotManifest_RepeatableAndReferencesExactlyFiveExistingCases` 失败；需在仓库中保留该文件或让测试对缺失给出明确基线登记。非 DSL 编辑器问题。
- [ ] **统一测试 runner 未拒绝 testhost 在全 Passed 后退出 1**：`run_tests.py` 接受带 TRX 的子项目退出 1，整轮结论主要由结果行和失败列表决定；如果宿主在所有用例 Passed 后异常退出，可能仍给出整轮 0。2026-12-29 云端专项独立审核按控制流确认；本专项核验器已单独拒绝这种证据，未改共享 runner。后续须为共享入口补进程退出码与 TRX 终态一致性回归。

[语言契约专项](2026-12-23-语言契约测试体系/task.md)已清零[覆盖缺口基线](../tests/Catalog/coverage-gaps.json)（0 项），VM 等待项已转为精确 KnownDefect 登记；夜间全量矩阵入口见 `.github/workflows/contract-nightly.yml`。严格档与云端统计见[验证记录](2026-12-23-语言契约测试体系/test.md#8-2026-12-29-收口vm-等待项元数据缺口与夜间入口)。

- [ ] **函数类型变量直接调用的静态参数检查待核**（S0，已复核现状）：`StaticSemanticAnalyzer.Expressions.BuiltinCallResolution.cs` 的函数类型变量分支记录返回类型证据，但没有普通实参数量/类型验证；错误实参 `square("bad")` 与返回值冲突三模式均在运行期报 `TYPE_ERROR`，实参数量错误见上方多模式差异。S0 不改写动态契约、CMD-001/002/037 保持原登记；后续单独补静态诊断并统一动态错误码阶段。详见[语法验证记录](../archive/2026-12-27-S0-S3语法/test.md)。
- [ ] **复核早期发现的 42 个场景与 API 的关联**：独立复审按源码比对得出，例如 `API-GLB-039:normal` 关联的 `API-GLB-007-N1` 只调用了 `CyclicBarrierAwaitTimeout`。P1-07 已更正接收者登记，仍需逐项核实调用，修正残留关联或补用例。
- [ ] **`VMTaskStaticApiTests.TaskCompleted_WaitAll_WaitAny_WorkInVM` 偶发顺序失败**：2026-12-28 并行筛选运行 Backends 异步/任务用例时 `firstIndex` 得 1（期望 0），隔离重跑通过；该用例依赖 `Task.Delay(10)` 与 `Task.Delay(80)` 的调度先后，应改用受控同步点。
- [ ] **VM 值表示分配冒烟用例在并行直跑下偶发越过 64 KB 阈值**
  - **来源**：本轮全七项目直接复跑时 `VMValueRepresentationTests.ClosureUpValueWriteBackLoop_ZeroPerIterationAllocation` 单次测得 66824 B（阈值 < 64 KB）；单测重跑与 Backends 全项目重跑 1749 用例全绿。
  - **再次出现（2026-12-23）**：官方模块缺陷修复的 Release 全量门禁中测得 166456 B；单独运行 5 次、Backends 全项目运行 3 次均通过。
  - **待办**：复核该分配阈值与并行测试背景噪声敏感度，避免门禁偶发抖动。
- [ ] **`Old8Lang.CodeGen` 仍生成已删除后端的骨架**：`generate-stubs` 会输出 `CompilerVisitor` 和 `TypeInferenceVisitor`，两者已不存在。
- [ ] **作用域扩展用例依赖延时顺序**：`STAGE4-E4-SCOPE-EXTENSIONS` 已改为 100 ms，`ScopeExtensionsCrossModeTests.ImportedLetAlso_...` 仍为 10 ms。两者都要求 `after-call` 先于 `slow-end`。IL 无缓存运行 25 次，特化改动前的版本失败 2 次。应改为由主线程放行的同步点。

## 语法与文档（契约测试发现，未裁定）

- [ ] **`async { ... }` 异步流块没有写入 EBNF**：四种执行都支持，用例 `SYN-ERR-005-CN1`。
- [ ] **没有语句块的 `async scope`、空类型参数 `func f<>(x)` 都能通过解析**：应报 `SYNTAX_ERROR`，或在语法文档中说明。
- [ ] **`x <- "s"` 后 `x++` 得到 `s1`**：按 `x + 1` 处理。是否允许须裁定。
- [ ] **lambda 块体内的 `yield`**：解释器不当作生成器，IL 和 VM 可以。C# 不允许，Python 允许，须裁定。
- [ ] **对没有的扩展方法、没有重载的运算符，错误码不一致**：解释器和 IL 报 `ATTRIBUTE_ERROR`、`INVALID_OPERATION_ERROR`，VM 报 `METHOD_NOT_FOUND_ERROR`、`UNSUPPORTED_OPERATION_ERROR`。
- [ ] **`ShowValues` 与 `TaskScheduler.Default` 的契约待裁定**（CMD-106、CMD-107）：用例 `CMD-106-SHOWVALUES`、`CMD-106-SHOWVALUES-EMPTY`、`CMD-107-TASKSCHEDULER` 记录现状，待维护者决定后改为断言。
  - `ShowValues`：文档写“转储当前全部变量”，没有规定格式。解释器只在 Debug 构建输出类型名，Release、IL 和 VM 都没有输出。
  - `TaskScheduler.Default`：是属性，没有说明按方法调用时应如何处理。三种模式分别为 `ATTRIBUTE_ERROR`、编译失败、接受。
- [ ] **`FileHeaderDirective` 节点没有任何代码构造它**：可以删除。

## 扩展库

- [ ] **IL 模式不能准确判断宿主回调的签名**：`c.SetTextMessageReceivedHandler((m, extra <- 5) -> { ... })` 在解释器和 VM 可用，IL 报 ARGUMENT_ERROR。IL 函数值只记录是否有默认值，没有逐个参数的信息，因此全部按必填处理；也不记录是否为生成器，生成器函数会被接受但函数体不执行，解释器和 VM 报 ARGUMENT_ERROR。`WebApiServer` 的处理函数共用同一判断。
- [ ] **VM 模式不支持宿主实例方法的命名参数**：必填参数用命名形式时报 ARGUMENT_ERROR；可选参数用命名形式时被忽略并改用默认值，例如 `h.UploadFilesAsync(url, files, parameterName: "doc")` 仍以 `files` 上传。解释器和 IL 正常。2026-12-25 实测，早于本次改动存在。
- [ ] **API-MOD-240 选择性导入用例的 VM 网络失败未闭环**：`API-MOD-240-import_alias_and_selective` 曾在 VM 模式的单次运行中失败（原 `runs/13-final/result.trx`：第 9 行 `Wait`，`call().Wait()` 以 `InvalidOperationError` 包装 `AggregateException`，内层 `InvalidOperationException`，WebSocket 状态 `Aborted`）；同例解释器、IL、VM 字节码往返均通过，随后连续 3 次 Net 客户端测试也通过。根因未查明，不能排除并发/回环时序或宿主反射边界交互回归。见 [test.md §6.14](2026-12-23-语言契约测试体系/test.md#614-cmd-024-修复)。

## CLI 与预处理

- [ ] **`-s` 不执行预处理**：含 `#define`、`#if` 的合法文件用 `-s` 检查会报 `O8-SYN-001`「无法识别的字符 '#'」并返回 1，用 `-f` 运行正常。复现：`Docs/examples/language-preprocessor.old8`。需修改 `SyntaxTestCommand`，并支持 `-D`。
- [ ] **语法文档的预编译条件示例写错**：`Old8Lang_Grammar.md` 第 8 节的示例写成 `#if DEBUG and FEATURE_A`、`#if not PRODUCTION`，预处理器只识别 `&&`、`||`、`!`（同节正文与 `MODE_SUPPORT.md` 均如此说明）。
