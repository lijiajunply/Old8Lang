# Old8Lang 三种模式支持矩阵

**最后更新**: 2026-12-13

本文档是 Old8Lang 三种执行模式下**各特性可用性的唯一权威说明**。
原先分散在 `MODE_COMPLETION_STATUS.md` 与 `Mode_Support_Summary.md` 两份文档里，
2026-10-09 合并为本文件——两份表出现过互相矛盾的单元格，合并前已逐格实机复核。

语法本身的定义见 [Old8Lang_Grammar.md](./Old8Lang_Grammar.md) 与 [Old8Lang.ebnf](./Old8Lang.ebnf)；
三种模式的**内部实现机制**差异见 [API_Mode_Comparison.md](./API_Mode_Comparison.md)。

## 模式说明

- **解释器模式**（`-f`）：直接执行 AST，启动最快，动态特性最完整。
- **IL 模式**（`-il`，`-c` 为等价别名）：编译为 .NET IL 后执行，要求完整的类型注解。
- **虚拟机模式**（`-vm`）：编译为自定义字节码后由 VM 执行，支持字节码序列化与调试工具。

## 架构迁移说明

2026-11 的架构迁移只调整 C# 程序集与宿主组合方式（语法/后端/宿主拆分、模块目录隔离），
不改变本矩阵中任何语言可见行为；三种模式的执行结果仍以本表为准。宿主模块目录的 C# API
边界由 `tests/Old8Lang.Tests.Integration/Architecture/HostModuleIsolationTests.cs` 固化。

## 图例

- ✅ **完全支持**：已实现且实测通过
- ⚠️ **部分支持**：基本可用但有限制（限制写在备注里）
- ❌ **不支持**：未实现或实测报错

---

## 复核说明

> **做法**（2026-10-08 首次全量复核）：把 [语法文档](./Old8Lang_Grammar.md) 中每一节带 `**模式支持**`
> 标记的示例代码块原样落成 `.old8` 文件，分别在 `-f` / `-il` / `-vm` 下实际运行，按运行结果修正标记；
> 共 120 处标记，其中 80 处带有可运行代码块。对报告中点名的特性另外编写针对性用例复核。
>
> **做法**（2026-10-09 合并复核）：逐格 diff 两份旧文档，对 7 处冲突单元格重新编写用例实测裁决，
> 并把旧文档中 5 处标为「本次未单独验证」的单元格补齐实测。
>
> **复核的边界**（以下情况未取得可判定结论，相关标记保持原状）：
> - 示例本身不可运行（含占位符、依赖外部服务、依赖未实现功能），三种模式同样失败；
> - 依赖 IL 代码生成的项：本机环境下 IL 模式存在**既有的** IL 校验失败
>   （`Common Language Runtime detected an invalid program`），因此 IL 模式列中
>   「因环境而失败」的项已单独标注，未直接判为 ❌。

## 本次复核修正的条目

### 2026-12-12（Todo 分阶段治理第九批：IL/VM 遗留缺陷）

- **IL 无返回值调用的结果（2026-12-12）**：`r <- a.Insert(0, 9)`、`r <- MutexLock(m)` 等把 void 实例方法/全局函数的结果赋给变量不再生成无效 IL；结果按语言层「统一空值」（`VoidLangValue`）参与后续表达式。实例方法结果解释器/IL 显示为空值、VM 显示 `null`，全局函数结果三模式均为空值（既有显示差异，不影响可执行性）。
- **IL 字符串断言与多参 `Error(...)`（2026-12-12）**：`Assert.Equal("a", "a")` 不再因解包「原地返回」的语言值而栈溢出；`Error("a","b",3)` 三模式 stderr 均为 `ab3`。
- **VM `Reduce(fn, initial)`（2026-12-12）**：带初值重载真正以初值起算（`{1,2,3}` → 16），空集合直接返回初值，`Reduce(fn)` 仍为 6；List/Array/Tuple 共用该实现。
- **VM `break` 退出 `try` 执行同级 `finally`（2026-12-12）**：循环跳转（break/continue）在离开 `try` 区域前派发未完成的 finally，`P4-HRI-002` 三模式均输出 `break=23`，VM 覆写与 known-defect 基线已删除。
- **VM 模块导入（2026-12-12）**：选择性导入顶层变量（`import { helpValue } from "./mod.old8"`）可用；进程内 VM 的 `./` 相对导入优先按入口源文件所在目录解析，与解释器/IL/CLI 一致。
- **VM 异步回调闭包捕获（2026-12-12）**：`ForEachAsync` 的 async lambda 内可读写外层集合等局部变量（`res.Add(x)` 不再 `NAME_ERROR`）。
- **字典 `as` 类转换不写穿外层（2026-12-12）**：字段名与同名全局/外层变量重合时只更新实例字段，全局绑定保持不变。
- **IL `select` 接收分支写回既有变量（2026-12-12）**：`v <- 0` 后 `case v from ch` 接收值与普通赋值共用存储路径，按目标槽类型收敛；目标被闭包捕获或提升为全局槽时接收端可见。
- **IL 反射函数基元接收者（2026-12-12）**：`GetField`/`SetField`/`GetClassInfo`/`GetTypeInfo`/`GetMemberInfo` 以基元值或非字符串类型名调用不再生成无效 IL（IL001），三模式统一报 `INVALID_OPERATION_ERROR`（「对象不是类实例」/「类型名必须是字符串」）。

### 2026-12-12（Todo 分阶段治理第十批：IL 导入别名、反射与 LINQ）

- **IL 文件模块别名导入（2026-12-12）**：`import { f as g, C as D } from "./mod.old8"` 的函数、类、泛型与模块变量别名在 IL 正常绑定；模块变量别名是导入时刻的副本。VM 的变量别名仍失败（见 Todo）。
- **IL `GetMemberInfo` 类实例（2026-12-12）**：对 IL 编译出的类实例返回方法与字段元数据（`parameterCount` 不含接收者，含 `overloadCount`），与解释器一致；未命中成员抛 `AttributeError`。
- **IL 函数内 `select` 引用顶层 channel（2026-12-12）**：顶层 channel 被提升为全局槽位，接收值按同名变量槽类型写回。
- **IL 非流式 LINQ 查询结果 `.Length`（2026-12-12）**：分组/join 等结果为 `ListLangValue` 时 `.Length` 与 `.Count()` 一致，三模式均为元素个数。

### 2026-12-12（Todo 分阶段治理第十一批：VM OOP 与 IL 查询成员）

- **VM 接口默认方法回退（2026-12-12）**：实现类未覆盖接口默认方法时直接调用默认实现（含父接口、多接口、类写于接口之前/之后）；类自身方法与 mixin 同名方法优先。
- **VM 父 mixin 合并（2026-12-12）**：`mixin B extends A` 后 `class C with B` 可使用 A 的字段与方法，与解释器/IL 一致。
- **IL 分组查询结果成员（2026-12-12）**：`group ... into g`、join/group join 的 `g.Length` 与 `g.Count()` 在 IL 可用；非列表值仍报 `AttributeError`。VM 的 `group ... by ... into` 结果 `g.Length` 仍报错（见 Todo）。

### 2026-12-13（Todo 分阶段治理第十三批：IL 运算符/注解与 VM 元组）

- **IL 非数值算术与混合比较（2026-12-13）**：布尔/字符串/字典/混合集合的 `+ - * / % ^` 与混合静态类型的 `< > <= >=` 改走语言层分派，三模式统一抛 `INVALID_OPERATION_ERROR`；字符串拼接、列表相加、`2 ^ -1 = 0.5` 保持可用。
- **IL 无注解重赋值按声明注解校验（2026-12-13）**：`x: int <- 1` 后 `x <- "s"` 抛 `TYPE_ERROR`；`del x` 清除注解后允许改类型（顶层与函数局部一致）。
- **`?.` 单跳后的空接收者（2026-12-13）**：`b?.child.tag` 中 `child` 为 null 时三模式统一抛 `NULL_REFERENCE_ERROR`（IL 不再泄漏宿主 `NullReferenceException`）。
- **VM 元组形状与字符串重复（2026-12-13）**：嵌套元组的深层索引/切片/显示按构造时登记的直元素解析；`Tuple.ToDict()` 接受元组对子；`"abc" * n` 支持（n ≤ 0 得空串）。

### 2026-12-13（Todo 分阶段治理第十四批：解释器逃逸具名函数闭包）

- **解释器嵌套具名函数逃逸后保留外层捕获环境（2026-12-13）**：`makeCounter` 内的 `bump` 作为返回值逃逸后，经委托调用仍能读写外层局部变量；多次调用计数递增、每次外层调用各自独立，与 lambda 捕获及 IL/VM 一致（`11`/`12`、`1,2|101`）。非逃逸直接调用行为不变（`23`）。
- **静态类命名参数统一（2026-12-13）**：`Assert` / `Task` / `Thread` / `TestRunner` / `Mock` 的静态方法命名实参按 Runtime 的统一形参名表绑定，解释器不再丢弃命名实参，VM 参数名表与实现签名对齐（`PrintSummary` / `PrintDetailed` / `GetStatistics`、`StubReturns` / `PrintCalls` 等），IL 在静态类分派前重排。缺参/未知/重复参数统一 `ARGUMENT_ERROR`：解释器运行期，IL/VM 编译期。
- **Mock 错误与实例分派（2026-12-13）**：Mock 验证失败改抛语言级 `ASSERTION_ERROR`，解释器/VM 可 `try/catch`；虚拟机补上 `MockObject` 的 `Call` / `GetCallCount` 等实例方法分派。IL 的 Mock 静态类仍未实现（既有缺口）。
- **Task.WaitAll 故障传播（2026-12-13）**：等待的任务抛异常时三模式统一抛可捕获的 `RUNTIME_ERROR`，不再泄漏宿主 `Exception`；`WaitAny` 保持返回不抛的既有语义。

### 2026-12-13（Todo 分阶段治理第十五批：模块错误、遮蔽优先级与递归闭包）

- **用户函数优先于同名内置（2026-12-13）**：虚拟机两处调用发射仅在不存在同名用户函数时才走原生函数表；自定义 `ToInt` / `GetCurrentThreadId` / `PrintLine` 三模式行为一致。变量形式的同名绑定仍按原语义忽略、调用内置。
- **模块边界宿主异常（2026-12-13）**：标准库模块方法的宿主异常统一翻译为语言错误（`ArgumentException`/`FormatException`/`InvalidCastException` → `ARGUMENT_ERROR`，其余 → `RUNTIME_ERROR`），三模式均可 `try/catch`；IL 的 catch 变量支持 `e.ErrorCode` 与 `e.Message`。
- **IL 递归嵌套具名函数捕获（2026-12-13）**：递归调用自身的嵌套具名函数不再因自引用放弃闭包生成，可捕获并写回外层局部变量；无捕获递归仍走原 `DynamicMethod` 路径。三模式均 `120`。
- **全局函数实参与锁定变量成员（2026-12-13）**：`ToObj` 非字符串实参三模式统一 `TYPE_ERROR`（VM 此前静默返回 null）；`Len` / `GetType` 的非法实参三模式统一 `INVALID_OPERATION_ERROR`；对锁定变量调用未知成员时三模式都转发到被锁定的值。
- **短解构原子性（2026-12-13）**：定长数组/元组解构元素不足时三模式统一在执行期抛 `INVALID_OPERATION_ERROR`，且不改任何已有目标；IL 由编译期拒绝改为执行期校验。

### 2026-12-13（Todo 分阶段治理第十七批：异常绑定、错误对象、枚举与 IL 语句/OOP）

- **catch 绑定与错误对象（2026-12-13）**：`throw` 保留原值（`throw null` 的 `e == null`、抛出集合的索引与 `ToStr()` 三模式一致）；裸 `catch` 提供隐式 `exception`；语言错误对象的 `Message` 为裸消息、`ErrorCode` 为码、`ToStr()`/`PrintLine` 输出裸消息、`typeof` 为语言错误类型名（IL 不再泄漏 `ExceptionWrapper`/宿主消息）。抛出字符串的 `.Message` 三模式统一 `ATTRIBUTE_ERROR`。
- **枚举语义（2026-12-13）**：成员值常量表达式三模式求值；`as string` 取成员名、`ToStr()` 保持数值；IL `switch` 枚举标签命中；缺失成员统一 `NAME_ERROR`；跨枚举 `==` 为 false、排序抛 `INVALID_OPERATION_ERROR`（IL 编译期）。同一枚举与整数仍按数值比较。
- **IL 语句与 OOP 缺口（2026-12-13）**：`for a, b in pairs` 解构、`() -> void {}` lambda、`spawn(c.work)` 绑定方法入口三模式可用；仅声明的接口方法不进入成员表，调用缺失实现统一 `METHOD_NOT_FOUND_ERROR`；泛型显式实参与类型参数不匹配在 IL 编译期报 `TYPE_ERROR`（不再产出无效 IL）。

### 2026-12-08（Todo 确定性缺口修复：G1–G8）

- **可空物理表示与全局作用域（G1/T01/T02/T05）**：IL 的 `int?`/`double?`/`bool?` 形参、返回值、局部与全局统一用 `object` 槽承载 null 与装箱值；null 起步的全局在赋值前后读取一致；同名的函数局部/形参不再污染顶层全局槽与字段类型。三模式结果一致，证据见 `changes/2026-12-07-Todo确定性缺口修复方案/test.md` §8。
- **非可空注解 null 写入契约（G1/R05/R06/R07，2026-12-08 复审补齐）**：值类型拒绝 `null`；联合类型任一成员接受 `null` 即接受（`int|string` 接受，`int|double` 拒绝），交叉类型要求所有成员接受；`string`、用户类等已解析引用类型接受；`object`/`any`/无注解接受；未解析类型名不默认可空。声明后的持续写入（函数写全局、闭包写回外层局部、方法写字段）同样按注解校验；`del` 后注解在运行期清除（死分支里的 `del` 不执行、不清除），带注解的显式声明重新启用校验。动态 null 经 `??` 等 Operation 赋值、闭包写回、字段写入在 IL 均不再退化为 CLR 默认值或 NRE，三模式统一抛类型不匹配。证据见本 change `test.md` §5 P9–P10。
- **调用绑定与诊断（G2/T06/T07/T12）**：IL 带参静态类方法（位置/命名/默认参数与弃元形参）生成有效 IL；解释器 async 形参不再污染外层同名变量；VM `const` 重赋值给出专用只读诊断，普通类型错误仍可区分。证据见 test.md §7。
- **async 捕获存储（G3/T03/T04/T11）**：IL async 内闭包捕获局部/参数只读与可写均可用，写回在 await 前后对外层可见；保存局部类实例后 await 重绑定全局不再产生 NRE（T04 复检未复现）。证据见 test.md §9。
- **枚举清理与生成器恢复（G4/T15/T17）**：旧遍历路径在正常完成、`break`、`return`、`throw` 及获取/推进异常时均释放枚举器，嵌套按逆序清理；IL 生成器体内 for-in 跨 `yield` 保存枚举器，第二次 `MoveNext` 不再 NRE。证据见 test.md §10。
- **对象解构与列表推导（G5/T08/T14）**：`{field: name} <- obj` 三模式一致（含别名、别名弃元、缺失属性诊断与 RHS 单次求值）；IL 方括号列表推导改为原生枚举循环并立即物化，单层/多层/过滤/空源/副作用顺序与解释器、VM 相符。证据见 test.md §11–§12。
- **VM 深递归测试边界（G6/T18）**：`deep(120)` 在 16MB 专用栈线程/子进程隔离下正确返回，故障不再崩溃 xUnit 宿主；默认 1MB 线程的引擎限制仍在，见「已知限制」。证据见 test.md §13。
- **启动、void、内置名与 lock 契约（G7/T09/T10/T13/T16）**：非 `await` 异步调用在被调用时立即启动；`await` 一个无返回值异步函数得到 `void`（与语言 `null` 不同，`??` 不触发右侧）；词法用户绑定优先于同名内置函数；`lock` 锁定标记按绑定保存，三模式均可查询并阻止 `del`。证据见 test.md §14–§16。
- **finally 完成状态（G8/T19/T20）**：`finally` 内允许 `return`/`break`/`continue`，正常完成时生效；异常展开期间只结束 finally 体，原异常优先。优先级为**异常 > return > break/continue**。IL 不再在编译期拒绝 finally 内 `return`；生成器与异步状态机 finally 内 `return` 仍为 IL 编译错误。证据见 test.md §17。

### 2026-12-07（惰性推导式、管道、集合容量与异步数据流）

- **圆括号惰性推导式**三模式实测：创建期来源求值一次、零读取；重复来源重复消费；单次来源第二次遍历报 `INVALID_OPERATION_ERROR`；外层变量晚绑定；嵌套来源与生成器来源正常。IL/VM 为原生惰性值，无解释回退。
- **管道 `|>`** 三模式实测：左侧只求值一次且先于显式参数；函数引用、调用降级、默认/命名参数、左结合链、点链、语句形式与显式 `await` 均通过；右侧非法目标在解析期报错；左侧先抛错时参数副作用不发生。
- **9 个惰性序列函数**三模式实测：`Where`/`Select`/`SelectMany`/`Take`/`Skip`/`ToList`/`Any`/`Fold`/`ForEach`，创建期零回调、`Take(0)` 零上游触碰、无限来源 `Take` 预算、`Any` 首匹配短路；`Take`/`Skip` 负数报 `ARGUMENT_ERROR`。
- **2 个容量函数**三模式实测：`ListWithCapacity(n)` 立即预留且元素数为 0；`ListWithCapacityHint(expected, min: 4)` 空列表零分配、首次按 `min`、渐进增长不缩容；负数/非整数报参数错误；命名参数在 IL/VM 走原生分发。
- **5 个异步数据流函数**三模式实测：`ParallelMap`/`Buffer`/`WithCancellation`/`ToListAsync`/`ForEachAsync`；构造期校验、创建期惰性、有序/无序交付、背压（concurrency=1/capacity=1 时 break 后仅拉取 2 项）、首故障优先与外部取消、回调故障可捕获。证据见 `changes/2026-12-07-惰性推导式与管道/test.md`。
- 下方支持矩阵已新增对应行。

### 2026-12-07（空值合并 `??` 与安全成员访问 `?.`）

- **`??` 三模式实测**：左侧只求值一次，仅语言 null 触发右侧；右侧仅在需要时求值；`false`/`0`/`""` 不触发；左结合。VM 的 null 判定使用 `OpCode.IsNull`（语言 null 身份），不会触发用户 `_eq` 重载。
- **`?.` 三模式实测**：接收者为 null 时结果为 null 且实参不求值；接收者只求值一次；`a?.b.c` 只保护第一次访问；缺失成员（解释器/VM 运行期、IL 编译期）与方法异常照常传播；IL 值类型成员结果装箱为 `object`。证据见 `changes/2026-12-07-空值合并与安全访问/test.md`。
- 下方支持矩阵已新增 `??` 与 `?.` 两行。

### 2026-12-07（弃元规则收紧：`_` 只能作为弃元）

- **`_` 不再能作为变量名**：赋值、解构目标、Lambda 与具名函数形参（含单个 `_`）、`for _ in` / `async for _ in` 循环变量，以及 catch/using/select 绑定位置写 `_` 一律为弃元；带类型注解的声明 `_ : T <- ...` 在解析期报错。`_name`、`__` 仍是普通标识符。
- **三模式实测**：上述弃元位置在 `-f` / `-il` / `-vm` 下均通过（含 `async for _ in`、`catch (_)`、select 接收）；读取弃元、解构元素数量错误、带类型注解的 `_` 声明均按预期失败。证据见 `changes/2026-12-06-弃元与变量删除/test.md` §5.7。
- 下方支持矩阵中的弃元行已按新规则更新。

### 2026-12-07（成员名收紧：`_` 不能作为属性/成员名）

- **成员与属性位置拒绝 `_`**：类/接口/mixin 类型名、类字段与方法名、枚举成员名、函数名不能是 `_`；`obj._` 的读取、调用与赋值，以及对象解构属性键 `{_: value}` 在解析期报 `SyntaxError`。合法别名弃元 `{name: _}`、`_name`/`__` 与普通字典字符串键 `d["_"]` 不受影响。
- **三模式实测**：负例在 `-s` / `-f` / `-il` / `-vm` 下均按预期失败；成员名正例三模式通过。对象解构正例 `{name: _}` 目前只有解释器可用（IL/VM 对象解构为既有缺口，见 2026-12-06 一节；两项均已于 2026-12-08 修复，见当日条目）。证据见 `changes/2026-12-06-弃元与变量删除/test.md` §5.8。

### 2026-12-06（弃元 `_` 与变量删除 `del`）

- **`del` 语句与弃元 `_` 三模式实测**：`del identifier`（局部/参数/全局/捕获绑定）、`_ <- expr`、解构与 Lambda 参数弃元在 `-f` / `-il` / `-vm` 下结果一致；删除后读取、重复删除、删除未声明名字三模式均报错。IL 与 VM 对未声明/只读目标在**编译期**拒绝，解释器在**运行期**报错。证据见 `changes/2026-12-06-弃元与变量删除/test.md`。
- **对象解构赋值 `{field: name} <- obj` 为既有缺口**：解释器可用，IL 编译期与 VM 字节码生成均报「不支持的赋值左侧表达式」，因此 `{name: _}` 形式的弃元只在解释器可用；该缺口与弃元无关，已记录到 `changes/Todo.md`。（2026-12-08 已修复：三模式支持，见当日条目）
- **IL 异步函数内的闭包捕获其局部变量**为既有缺口（不使用 `del` 时同样失败），已记入下方 IL「已知限制」第 11 条。

### 2026-12-06（第四轮缺口修复）

- **函数体内带注解局部变量的中间赋值**：解释器补齐声明类型校验（`int` 形参/局部变量被赋 `"bad"` 时报「变量 'x' 赋值类型不匹配」），与虚拟机一致；IL 对已注解局部变量的后续赋值仍不做同等校验，属既有模式差异。证据见 `changes/2026-12-06-第四轮缺口修复/test.md`。
- **IL 闭包写回后外层直接读取**：顶层直线代码创建闭包时改走共享捕获环境，写回后外层直接读同一变量可看到新值；解释器/IL/VM 三模式结果一致（回写 11/21、合计 53）。
- **IL 嵌套闭包 `-> object` 返回 int**：修复 `return inner(100)` 等返回值经 object 返回路径丢失的问题，不再在显示时触发 NRE（三模式均输出 1110）。
- **VM lambda 内 `this.field`**：lambda 捕获列表加入 `this`，`LoadThis` 优先从闭包环境读取；VM 与解释器/IL 一致（输出 7）。

### 2026-11-28（续 2：三端彻底对齐收口——差异缩减至 2 项后端本质边界）

- **IL 补齐同步生成器（`yield`）**：新增 `IlSyncGenerator` 惰性同步状态机包装（复用状态机基础设施，0 额外线程占用），并在 `for-in` 退出（含提前 `break`）时释放枚举器触发 `finally`/`using` 清理，消除 IL 对同步生成器的 `❌` 缺口。
- **IL 补齐 `JsonSerialize`/`json` 与 `TaskCompletionSource`/`CancellationTokenSource`**：打通 IL 模式下类实例字段/嵌套集合/标量的 JSON 序列化；打通 `TaskCompletionSource()` / `CancellationTokenSource([ms])` 构造、全部 9 个实例方法、`Task`/`Token`/`IsCancellationRequested` 属性及 `Task.Delay(ms, cts.Token)`。
- **VM 补齐 Mixin 字段、未声明字段校验与静态类剩余限制**：`MixinMetadata` 持久化字段与父 Mixin，类实例化时递归合并并深拷贝字段初值；未声明类字段赋值三端统一报 `FIELD_NOT_DECLARED_ERROR`；VM 支持静态类方法命名参数与裸引用静态类名（如 `t <- Task`、`ts <- TaskScheduler`）。
- **`extern` 外部互操作三端对齐**：IL 与 VM 补齐托管库导入（`extern "Old8LangLib" ...` 单方法/列表/通配符）、托管 C# DLL（`extern "C#:..."` / `dotnetdll:`）与原生 C 库 P/Invoke；Python / JavaScript 外部运行时明确为解释器 ✅ / VM ⚠️ / IL ❌ 边界。
- **解释器/IL/VM 边角语义统一**：三端统一 `Assert` 24 个方法且失败统一抛 `AssertionError`（语言层 `try/catch` 均可捕获）；三端统一 `number.Sqrt()` 实例方法（负数抛相同错误）；修复解释器泛型函数体内显式类型参数转发（`func relay<T>(v:T)->T { return id<T>(v) }`）；修复三端 `this.staticField` 读写（IL 区分静态字段发射 `Ldsfld`/`Stsfld`）。

### 2026-11-28（续：IL 异步生成器非阻塞挂起、遗留项清理与矩阵校正）

- **IL 异步生成器非阻塞挂起**：将 `yield` 纳入 `AsyncStateMachineGenerator` 状态机挂起点与受保护区域派发链，`IlAsyncYieldEmitter` 改用非阻塞 `TaskCompletionSource`（`YieldAsync`），暂停期间占 0 个线程池线程，并支持在 `try`/`catch`/`finally`（含异步 `finally`）与 `using` 中安全挂起、恢复和提前取消清理。
- **IL 类内 `this.method()` 直接 `callvirt`**：普通类（`ClassInitRuntimeExtensions`）与泛型特化类（`GenericClassSpecializer`）改为两遍方法定义，预先在 `LocalManager.BuildingClassMethods` 登记全部 `MethodBuilder` 签名；类内 `this.method()` 恢复直接 `callvirt`/`call` 发射与精确返回类型推断（闭包 `DynamicMethod`、异步状态机及函数值字段仍安全回退动态分派）。
- **类字段集合初值三模式独立**：VM 的 `AllocateObjectInstance` 与导入类 `CreateObjectInstance` 对常量池中的列表/数组/字典（含嵌套）字段初值执行递归深拷贝，三种模式统一为「每实例独立」。
- **`type()` 与 `TypeOf()` 三模式语言类型名统一**：`EnumLangValue.TypeToString()` 返回 `"Int"`（枚举类型校验仍读取 `EnumTypeName`）；`TypeFunction` 与 `ReflectionHelper.TypeOf` 在三种模式统一输出语言类型名（`Int`/`Double`/`String`/`Bool`/`List`/`Array`/`Dictionary`/`Null` 等），不再暴露 `Value`/`Int32`/`EnumLangValue`。
- **支持矩阵全面校正**：同步修正历史过时单元格与限制说明（IL 闭包写回、泛型函数/类/约束、装饰器、接口默认方法、Mixin、异步生成器、`async for-in`、顶层 `for` 作用域、标准库 `import`；VM 异步函数装饰器、Match 元组解构、LINQ `join`/`into`、DAP 调试器）。报告见 `archive/2026-11-28-IL异步生成器与遗留项清理/test.md`。

### 2026-11-28（测试与工程问题全面清理与跨模式语义对齐）

- **IL 表达式内部 `await`**：新增 `AsyncExpressionAwaitLowerer` 将二元运算、调用参数、集合/字典/元组/模板字面量、短路逻辑及三元表达式中的 `await` 预降级提升为状态机临时字段，挂起点保持栈空，消除 `InvalidProgramException`（仅 `catch` 过滤器、`defer` 及非异步生成器 `yield` 保留编译期拒绝）。
- **IL `object` 操作数动态算术**：`NumericBinaryOpHelper`（`+ - * / % ^`）与 `IlDynamicArithmetic` 在任一操作数为 `object` 时按运行期实际数值/字符串类型分派，并在写入已定型局部变量/状态机字段时走 `CoerceDynamic` 写回；`ComparisonOpHelper` 同步补齐 `object` 与数值的动态比较。
- **IL 值类型变量在 `catch` 赋值保留成功分支值**：`CatchAssignmentScanner` 扩展至所有在 `catch` 内被赋值的外层局部变量，统一使用 `object` 槽位并在写入值类型时装箱。
- **三模式线程异常口径统一**：`ThreadLangValue` 在 `Join()` / `Result` 解包 `TargetInvocationException` 并直接重抛原始 `Old8Exception` / `LangThrownException`，不再额外包装「线程执行异常」。
- **既定 IL 边界明确化**：
  - 未定义变量/成员在 IL 下为**编译期报错**（保留静态拼写与成员检查，解释器/VM 为运行期报错）。
  - IL 的 `int` 固定映射 CLR 32 位 `unchecked Int32`（`2147483647 + 2147483646` 回绕为 `-3`；超过 32 位范围请使用 `double` 字面量），解释器溢出时提升为 `double`，虚拟机以 64 位整数 `Int64` 保留（`TypeOf` 为 `Int64`，值 `4294967293`）。
- **并发与运行时稳定性**：并发全局函数全部 `int` 实参补齐 `ConcurrencyIlHelpers.EmitLoadIntArgument` 拆箱与 `ChannelTryReceive` 结果展开；`Old8Exception` 异步调用栈改为不可变持久化链表避免多线程/并发任务共享可变 `List`；`PythonProvider` 初始化后调用 `BeginAllowThreads()` 消除多线程测试宿主 GIL 死锁；`RuntimeGlobals` 改用 `ConcurrentDictionary`。
- **全量验证基线（2026-11-28）**：默认档 **7,256 通过 / 0 失败 / 26 跳过**（47s，无挂起）；Architecture **73/73**；性能档 `SpawnTests` **13/13**；`run_syntax_tests.sh` **89/89**；`run_vm_tests.sh` **79/79**（以上为当时基线，同日后续又有用例与修复增补，最新数据见「测试覆盖情况」；旧脚本已于 2026-12-12 退役，当前入口见 [TESTING_GUIDE §1](./TESTING_GUIDE.md#1-七个测试项目)）。报告见 `archive/2026-11-28-测试与工程问题清理/test.md`。

### 2026-11-15（IL 缺陷修复轮次复核）

按 `changes/Todo.md` 的优先顺序逐项实测了 IL 模式，并把结论落回本文件：

- **不再崩溃**：`Compiler.Classes` 与 `Compiler.Expressions` 两组原先会让测试主机段错误退出
  （比较运算装箱顺序错误导致 `InvalidProgram`），现已完整跑完；`Compiler` 树合计
  252 失败 / 1678 通过 / 25 跳过。
- **整组转绿**：`Compiler.Statements`（186/186）、`Compiler.Reflection`（17/17）；
  `Compiler.Modules`、`Compiler.Linq`、`Compiler.Threading`、`Compiler.Unit`、
  `Compiler.FileHeader` 本就全通过。
- **矩阵修正**：`in` 运算符（2026-11-15 起虚拟机 ✅）、数组/列表 `+` 拼接（2026-11-15 起三模式 ✅）、
  集合 `.Length` 属性（解释器 ❌）、match 高级模式（IL ⚠️）、`yield`（IL ❌）、
  Mixin（IL ❌ / 虚拟机 ⚠️）、带默认实现的接口（IL ⚠️）、反射 API（IL ✅）。
- **新增**「三种模式共同的跨模式差异」小节，列出 10 条尚未统一的语义。

### 2026-10-24（P1 跨模式语义修复）

| 功能 | 旧标记 | 现标记 | 依据 |
|-----|-------|-------|------|
| lambda 写回外层局部变量（解释器） | ❌ | ✅ | 外层帧仍存活时闭包直接在外层管理器的帧上执行，写回与具名嵌套函数一致；外层帧已退出时退回捕获快照。虚拟机用共享单元，两模式结果一致（`122`） |
| 脚本顶层 C 风格 `for` 循环变量（虚拟机） | ⚠️ | ✅ | 循环变量改为循环作用域的局部变量，每轮换共享单元；闭包得 `012`，循环结束后变量不可见，均与解释器一致 |
| 负索引（IL / 解释器元组） | ⚠️ | ✅ | 新增 `IlIndexHelper` 统一归一化负下标；`.old8` 的 IL 套件中 `nested_slice_access_test` 转绿 |
| 同一模块符号重复导入（解释器） | ❌ | ✅ | 模块首次执行时记录导出，再次导入从记录恢复，不再重复执行模块体 |
| 泛型类省略类型参数（解释器） | ❌ | ✅ | 从 `init` 形参推断类型参数；接口约束按实际实现校验，`T?` 接受值或 `null` |

### 2026-10-10（虚拟机模式缺口逐条实测）

| 功能 | 旧标记 | 现标记 | 依据 |
|-----|-------|-------|------|
| 异步生成器（虚拟机） | ❌ | ✅ | 原判定把「体内含 `await`」当成整个特性不可用；实测不含 `await` 时本来就通过，含 `await` 的失败原因是恢复逻辑里的 `await` 会切线程（详见「已知限制」第 1 条），已修 |
| `async for-in`（虚拟机） | ❌ | ✅ | 与异步生成器同一处缺陷；同时补齐多标识符解构 `async for k, v in ...` |
| 元组 `.Count()`（虚拟机） | ⚠️ | ✅ | `(1,2,3).Count()` → `3`；顺带修好原生容器的负索引 |
| 集合直接打印（虚拟机） | ⚠️ | ✅ | 直接打印与 `.ToStr()` 一致：`[1, 2, 3]` / `{"a": 1}` / `(1, 2, 3)` |
| 原生函数「无返回值」与 `null`（虚拟机） | ⚠️ | ✅ | `r <- Sleep(1)` 后 `r == null` 为 `false`（与解释器一致） |
| `TypeLangValue` 实例方法（虚拟机） | ⚠️ | ✅ | 原为整族抛 `ArgumentException`（不是「固定返回 false」），现 9 个方法全部可用 |
| `TypeOf` / `GetType`（三模式） | 未记录 | ✅ | `TypeOf` 接受任意值，`GetType` 接受内建类型名（`int` / `list` / `dict` …） |
| 运行期错误位置（虚拟机） | ⚠️ | ✅ | 编译期把源码位置写进指令，错误报告带行列与上下文；除零改为 `ZERO_DIVISION_ERROR` |

### 2026-10-09（合并两份旧文档时实测裁决）

| 功能 | 旧标记 | 现标记 | 依据 |
|-----|-------|-------|------|
| 泛型类（虚拟机） | ❌ | ✅ | `class Box<T>` + `Box<int>()` + `set`/`get` 实测得 `42` |
| 函数装饰器（虚拟机） | ❌ | ✅ | `@twice` 包装的 `inc(10)` 实测得 `12`（写回正确） |
| Match 表达式（虚拟机） | ⚠️ | ✅ | 三种模式均输出 `two`；旧标「无法判定」是因文档示例漏了 `case` 关键字 |
| 异步生成器（虚拟机） | ✅ | ❌ | 报 `STATE_ERROR` 求值栈为空（指令 `IteratorMoveNext`） |
| `async for-in`（虚拟机） | ✅ | ❌ | 同上，两者是同一处缺陷 |
| 闭包写回外层局部变量（虚拟机） | ⚠️ | ✅ | 闭包内两次写回后外层读出 `2` |
| 闭包写回外层局部变量（解释器 / IL） | 未列 | ❌ → 解释器 ✅ | lambda 写回原不传回外层（得 `0`）；**解释器已于 2026-10-24 修复**，IL 仍为 ❌ |
| `#undef`、条件表达式、命令行 `-D`（虚拟机） | ⚠️ 未验证 | ✅ | 三者均实测通过 |

### 2026-10-08（首次全量复核）

| 功能 | 原标记 | 现标记 | 依据 |
|-----|-------|-------|------|
| 运算符重载（虚拟机） | ❌ | ✅ | `_add`/`_mul`/`_eq` 均正确生效 |
| 函数装饰器（IL 模式） | ⚠️ | ✅ | 原编译期报「返回类型不匹配」（期望 `Int32`，实际 `Object`）；2026-11-23~28 已补齐三模式支持 |
| Task API（虚拟机） | ✅ | ✅ | 静态方法、`Task.Factory.StartNew`、`Task.Delay` 的 `CancellationToken`、`Task.Delay` 作为函数值均可用（2026-10-24） |
| Thread API（虚拟机） | ✅ | ✅ | `Thread.Sleep` 与 `Thread.CurrentThread`（属性 / 无参调用两种写法）可用（2026-10-24） |
| Assert 断言（虚拟机） | ✅ | ✅ | 24 个断言方法可用，失败抛 `AssertionError`（语言层 `try/catch` 能捕获；解释器抛的普通异常捕获不到） |
| 原生库导入 extern（IL / 虚拟机） | ✅ | ⚠️ | 原生 C 库自 2026-10-09 起可用；Python / JavaScript / C# DLL 未验证 |
| 数组 / 列表 / 字典直接打印（虚拟机） | ✅ | ✅（已修） | 原直接 `print` 输出 .NET 类型名；2026-10-10 起与 `.ToStr()` 统一格式化 |
| 列表推导式（虚拟机） | ✅ | ✅（已修） | 原为 `VisitListComprehension => null` 的空实现，栈失衡后报 `Stack empty` |
| 无返回值调用参与表达式（虚拟机） | 未标 | ✅（已修） | 原报 `Stack empty`，现统一「一次调用在求值栈上留下一个值」 |
| 返回值残留（解释器） | 未标 | ✅（已修） | 函数走末尾无 `return` 时曾返回上一次调用的残留值 |

---

## 支持矩阵

### 1. 词法规则

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 文件头指令 | ✅ | ✅ | ✅ | 元数据与配置指令 |
| 单行注释 (`//`) | ✅ | ✅ | ✅ | |
| 文档注释 (`///`) | ✅ | ✅ | ✅ | |
| 标识符 / 关键字 | ✅ | ✅ | ✅ | |
| 字面量 | ✅ | ✅ | ✅ | 整数、浮点、字符串、字符、布尔、`null` |

### 2. 运算符

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 算术 (`+ - * / % ^`) | ✅ | ✅ | ✅ | 数组/列表的 `+` 按顺序拼接在三种模式都支持（2026-11-15 统一）；数组 + 列表的混合拼接仍一致报错 |
| 比较 (`== != < > <= >=`) | ✅ | ✅ | ✅ | |
| `in` 运算符 | ✅ | ✅ | ✅ | 2026-11-15 新增 `OpCode.In`：数组/列表按值、字典按键、字符串按字符/子串，语义与解释器一致 |
| 逻辑 (`and` `or` `xor` `not`) | ✅ | ✅ | ✅ | |
| 赋值 (`<-`) | ✅ | ✅ | ✅ | |
| 后置自增/自减 (`++` `--`) | ✅ | ✅ | ✅ | 2026-12-13 起作为表达式返回旧值并写回变量，优先级高于 `*`（`k++ * 2` = `(k++) * 2`）；目标限标识符，非变量目标（`true++`/`[1,2]++`）三模式统一 `INVALID_OPERATION_ERROR` |
| 成员访问 (`.`) / 索引 (`[]`) | ✅ | ✅ | ✅ | 安全成员访问 `?.` 见下一行 |
| 安全成员访问 (`?.`) | ✅ | ✅ | ✅ | 接收者为 null 时结果为 null，参数不求值；只保护紧随的一次访问（`a?.b.c` = `(a?.b).c`），其后普通 `.` 遇空接收者三模式统一抛 `NULL_REFERENCE_ERROR`；成员缺失/方法异常照常传播。IL 值类型成员结果装箱为 `object`；IL 对缺失成员在编译期报错（与 `.` 一致） |
| 空值合并 (`??`) | ✅ | ✅ | ✅ | 左侧只求值一次，仅语言 null 触发右侧；`false`/`0`/`""` 不触发；左结合；`void` 左侧按非 null 透传，右侧不求值（2026-12-13 三模式统一）。IL 中 `int?` 等可空值类型左侧按物理槽类型处理 |
| 三元 (`? :`) | ✅ | ✅ | ✅ | |
| 管道 (`\|>`) | ✅ | ✅ | ✅ | 左侧值作为右侧调用首个实参，左侧只求值一次且先于显式参数；左结合；右侧限函数引用/调用/点链，解析期校验；右侧目标必须与 `\|>` 同一行，跨行在解析期报 `SYNTAX_ERROR`（2026-12-13）。IL 用带类型的局部槽保存左值，VM 用局部槽，均未走解释回退 |
| **用户定义的运算符重载** | ✅ | ✅ | ✅ | Python 风格（`_add`/`_sub`/`_mul`/`_div`/`_mod`/`_pow`、`_eq`/自动 `!=`/`_lt`/`_gt`/`_le`/`_ge`、一元 `_neg`/`_not`、索引 `_getitem`/`_setitem`），普通类与泛型类三端语义一致 |

### 3. 数据类型

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本类型 | ✅ | ✅ | ✅ | `int` `double` `string` `char` `bool` `null` |
| 数组 `[]` | ✅ | ✅ | ✅ | 创建/索引/长度（含负索引）正常；直接 `print` 与 `.ToStr()` 一致 |
| 列表 `{}` | ✅ | ✅ | ✅ | `Add`/`Remove`/`Count`/索引（含负索引）正常；直接 `print` 同上 |
| 字典 | ✅ | ✅ | ✅ | 遍历语义与顺序 2026-10-09 起与解释器一致；直接 `print` 同上；字面量重复键三模式「最后写入胜出」，Count=1（2026-12-13） |
| 元组 `()` | ✅ | ✅ | ✅ | 索引（含负索引）、嵌套元组深层索引、`.Count()` 与 `ToDict()`（元组对子）可用；虚拟机按构造登记的真实形状解析嵌套 |
| 整数、步长及字符范围 | ✅ | ✅ | ✅ | 例如 `[1~10]`、`[1~10:2]`、`['A'~'Z']` |
| 可空类型 `int?` | ✅ | ✅ | ✅ | IL 的 `int?`/`double?`/`bool?` 形参、返回值、局部与全局统一用 `object` 槽承载 null 与装箱值（2026-12-08）；字符串等引用类型与非可空注解按各自规则校验 |
| 泛型集合 `list<T>` 等 | ✅ | ✅ | ✅ | |
| 联合 / 交叉类型 | ✅ | ✅ | ✅ | `A \| B`、`A & B` |

### 4. 表达式

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本表达式 | ✅ | ✅ | ✅ | |
| 成员访问 / 索引访问 | ✅ | ✅ | ✅ | |
| 切片 `arr[1:3]` | ✅ | ✅ | ✅ | |
| 类型转换 `as` | ✅ | ✅ | ✅ | VM 支持将字典转换为本地或导入类的实例。 |
| 三元表达式 | ✅ | ✅ | ✅ | |
| 字符串模板 `$"..."` | ✅ | ✅ | ✅ | |
| Match 表达式 | ✅ | ✅ | ✅ | 语法为 `x <- match v { case p -> e ... }`，分支必须带 `case` 关键字；三种模式均支持值、绑定、范围、类型、多元素元组解构、列表模式、对象模式与 `guard`（IL 通过 `IlMatchRegistry` 复用解释器匹配语义；VM 于 2026-11-28 补齐原生多元组展平解构，2026-12-08 补齐列表/对象结构模式） |
| 列表/对象结构模式（match） | ✅ | ✅ | ✅ | 列表模式 `case []/[only]/[head, ..tail]` 按元素个数与前缀匹配，`..tail` 捕获剩余元素；对象模式 `case {name: n, age: a}` 成员存在且子模式匹配才算命中；支持嵌套与 `_`，`[1~3]` 仍按范围解析 |
| 列表推导式 | ✅ | ✅ | ✅ | 立即求值，三模式一致：单层/多层/带过滤/空源/副作用顺序相同，结果为立即物化的列表；IL 自 2026-12-08 起为原生枚举循环实现（此前只生成空列表的缺口已修复） |
| 集合展开 `...items`（数组/列表字面量） | ✅ | ✅ | ✅ | `[...a, 1]`、`{0, ...xs}` 逐元素浅展开；源须为数组/列表，对 null、元组、其他值报错；同一字面量内可多次出现，求值顺序自左向右 |
| 圆括号惰性推导式 `(e for x in src if c)` | ✅ | ✅ | ✅ | 创建时只求值一次最外层来源；重复来源每次消费重新过滤/投影，单次来源第二次遍历报 `INVALID_OPERATION_ERROR`；外层变量晚绑定，函数返回后同帧闭包的写回对后续消费可见。IL 用 `NativeLazySequenceValue`，VM 用 `NativeLazySequenceRuntime` 原生实现，无解释回退；提前终止时三模式都释放来源生成器并执行其 `finally`（2026-12-13） |

### 5. 语句与控制流

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 块语句 / 变量声明 / 类型注解 | ✅ | ✅ | ✅ | `{ }`、`<-`、`:type` |
| `if`-`elif`-`else` | ✅ | ✅ | ✅ | 条件必须为 `bool`：非布尔值不做隐式真值转换，三模式统一报 `TYPE_ERROR`（2026-12-12） |
| `for` / `while` / `for-in` | ✅ | ✅ | ✅ | 范围写法是 `for i in [0~10]`；解释器对 `for i in [范围字面量]` 走计数循环快路径（2026-12-08，端点/步长/包含语义与物化路径共用同一校验公式，空范围、字符范围、溢出上限行为一致）；`for a, b in pairs` 逐元素解构三模式可用（IL 于 2026-12-13 补齐） |
| `switch-case` | ✅ | ✅ | ✅ | `case [1~3]` 范围字面量三模式均按「值在范围内」匹配（VM 于 2026-12-12 修复） |
| `break` / `continue` / `return` | ✅ | ✅ | ✅ | `break`/`continue` 在循环外（含函数体内但无外层循环）由解析期统一报 `SYNTAX_ERROR`（2026-12-12，三模式一致） |
| `using` 语句 | ✅ | ✅ | ✅ | 块结束时调用用户类的 `dispose()`/`Dispose` 恰好一次，`using`+`defer` 不重复释放（2026-12-13 三模式统一） |
| `select` 语句 | ✅ | ✅ | ✅ | Channel 多路选择 |
| `defer` 语句 | ✅ | ✅ | ✅ | 只能出现在函数、方法或 lambda 的函数体内；顶层或其他非函数块中的 `defer` 在解析期报 `SYNTAX_ERROR`（2026-12-13 三模式统一）；函数级 LIFO，循环内每轮各注册一次且循环变量按轮捕获；`defer` 内异常打印到 stderr、继续剩余 `defer`、不传播（2026-12-13 三模式统一） |
| `del` 语句（变量删除） | ✅ | ✅ | ✅ | 三模式语义一致：读取、重复删除、删除不存在的名字都报错，重新赋值恢复同一绑定；类、函数、模块声明、导入与内置符号不能删除。IL 与 VM 对未声明/只读目标在编译期拒绝，解释器在运行期报错；`del` 为保留字，仅支持单个标识符。被 `lock(x)` 锁定的绑定不可 `del`，三模式一致（IL/VM 编译期拒绝，解释器运行期报错） |
| 弃元 `_`（赋值 / 解构目标 / 形参 / 循环变量 / 成员名） | ✅ | ✅ | ✅ | `_` 只能作为弃元：从不建立绑定、不可读取；`_ <- expr` 求值一次；元组、嵌套元组、数组解构目标一致；Lambda 与具名函数形参（含单个 `_`）以及 `for _ in` / `async for _ in` 循环变量均为弃元；`_ : T <- ...` 声明、类成员/字段/方法/枚举成员声明 `_`、`obj._` 与对象解构键 `{_: value}` 在解析期报错（IL 的 Lambda 参数仍需类型注解） |
| 对象解构赋值 `{field: name} <- obj` | ✅ | ✅ | ✅ | 三模式一致（IL/VM 自 2026-12-08 起支持）：普通属性、别名、别名弃元、缺失属性诊断与 RHS 单次求值均相同 |
| 剩余解构 `[head, ..tail] <- 源` | ✅ | ✅ | ✅ | 三模式一致（2026-12-08 新增）：`..` 必须位于末尾，目标任务为简单标识符或 `_`；源须为数组/列表；固定位置不足时整体失败、不部分绑定；RHS 单次求值，`tail` 为独立浅拷贝；目标已有注解/常量时按各模式既有存储校验（IL 对已注解变量后续赋值的类型宽松校验属既有差异，见 §已知限制）。**注意**：该“整体失败、不部分绑定”保证只适用于含 `..rest` 的剩余解构；无 `..` 的普通固定位置解构在长度不足时三模式尚未统一（解释器静默部分绑定、VM 部分写入后抛错、IL 原子失败），见 `changes/Todo.md` |
| `yield`（同步生成器） | ✅ | ✅ | ✅ | IL 通过 `IlSyncGenerator` 惰性同步状态机支持（0 额外线程占用，提前 `break` 触发清理）；含 `yield` 的异步生成器见第 8 节 |

### 6. 函数

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本函数声明 | ✅ | ✅ | ✅ | `func name() { }`；`function` 不是关键字 |
| 参数 / 默认参数 / 可变参数 | ✅ | ✅ | ✅ | 形参名重复、`params` 非末位/非数组类型/带默认值在解析期报 `SYNTAX_ERROR`（2026-12-12，三模式一致）；实参数量不匹配三模式均报 `ARGUMENT_ERROR`，IL 为编译期（见 §已知限制）。 |
| 返回类型注解 | ✅ | ✅ | ✅ | IL 模式必需 |
| Lambda 表达式 | ✅ | ✅ | ✅ | 参数类型注解要求见 §已知限制；返回注解可写 `void`（`() -> void {}`，2026-12-13 三模式一致） |
| 高阶函数 | ✅ | ✅ | ✅ | |
| 闭包（只读捕获） | ✅ | ✅ | ✅ | 嵌套具名函数与 lambda 一样捕获定义时的外层作用域（解释器 2026-12-13 补齐；IL 的递归嵌套具名函数自 2026-12-13 第十五批起同样可捕获），逃逸后读外层局部变量三模式一致 |
| 具名函数 / lambda / 类方法访问顶层变量 | ✅ | ✅ | ✅ | IL 模式自 2026-11-11 起把被函数引用的顶层变量放入运行期全局槽位；同名参数、局部变量和字段仍遮蔽它。异步函数自 2026-11-22 起通过 `AsyncLocal` 上下文读写同一份槽位 |
| **闭包写回外层局部变量** | ✅ | ✅ | ✅ | 虚拟机自 2026-10-09 起由共享单元（`UpValueCell`）支持；解释器自 2026-10-24 起在“外层帧仍存活”时直接在外层帧上执行闭包，自 2026-12-07 起函数返回后与惰性推导式共享同一捕获帧，写回对后续消费可见；IL 自 2026-11-11~28 起支持局部变量读写、形参捕获、嵌套闭包隔离、循环每轮快照与函数类型参数再捕获；IL（含内存 IL 同函数多闭包新增变量与持久化 DLL 标量/用户类字段捕获）自 2026-12-06 起写回后外层直接读取均可见 |
| 泛型函数 | ✅ | ✅ | ✅ | 三模式均支持省略类型参数、按实参静态类型推断（`second(1, 2.5)` → `double`）；VM 的推断来源是字面量、带类型注解的变量/形参/全局变量、函数声明的返回注解（含前向引用）与嵌套泛型调用，二元运算等实参无法确定时明确要求显式类型参数（2026-11-28 补齐）；显式类型实参与形参不匹配三模式 `TYPE_ERROR`（IL 在编译期，2026-12-13）；同名非泛型专用重载按参数静态类型精确匹配优先、未命中回落泛型，三模式一致（VM 于 2026-12-13 补齐） |
| 泛型约束 | ✅ | ✅ | ✅ | 三模式均支持 `where` / `new()` / `class` / `struct` / 接口 / 交叉类型参数约束及泛型扩展方法约束（2026-11-28 补齐）；`implements` 接口与 `extends` 基类均可满足对应约束（三模式，2026-12-13） |
| 函数装饰器 | ✅ | ✅ | ✅ | 三模式均支持普通函数与异步函数装饰器（含参数化、堆叠、改变返回类型及读写顶层变量，2026-11-23~28 补齐） |
| 访问修饰符 | ✅ | ✅ | ✅ | `public` / `private` / `static` |

### 7. 类和面向对象

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本类声明 / 字段 / 方法 | ✅ | ✅ | ✅ | 实例字段必须在类体中声明（`x:类型` 或 `x <- 值`）；只在 `init` 里 `this.x <- ...` 时三模式均报 `FIELD_NOT_DECLARED_ERROR`（IL 在编译期，解释器与 VM 在运行期）；`this.staticField` 读写三模式一致 |
| 构造函数 (`init`) | ✅ | ✅ | ✅ | |
| 访问修饰符 | ✅ | ✅ | ✅ | |
| 类继承 (`extends`) | ✅ | ✅ | ✅ | |
| 接口 / 接口实现 | ✅ | ✅ | ✅ | IL 自 2026-11-15 起通过 `MergeMixinMembers` 合并接口默认方法实现，类自身实现优先；仅声明无方法体的接口方法不进入实现类成员表，调用缺失实现三模式 `METHOD_NOT_FOUND_ERROR`（IL 编译期，2026-12-13） |
| Mixin (`mixin` / `with`) | ✅ | ✅ | ✅ | 三模式均递归合并 mixin（含父 mixin）的字段与方法，且每实例字段初值独立 |
| 泛型类 | ✅ | ✅ | ✅ | 三模式支持显式写 `Box<int>()`（含可空 `T?` 与静态成员）与省略类型参数、按构造函数实参推断（`Box(123)`）；静态成员三模式可用且特化间共享（IL/VM 于 2026-12-13 补齐）；VM 的省略推断要求实参带静态类型信息（来源同「泛型函数」行）且不支持命名参数；显式类型实参与构造实参不匹配三模式 `TYPE_ERROR`（IL 在编译期，2026-12-13）；**`new` 关键字不存在** |
| `this` / `super` | ✅ | ✅ | ✅ | |
| 枚举 | ✅ | ✅ | ✅ | 含显式值、混合值、成员访问；成员值常量表达式三模式求值；`as string` 取成员名、`ToStr()` 为数值；`switch` 枚举标签、缺失成员 `NAME_ERROR`、跨枚举 `==` false / 排序 `INVALID_OPERATION_ERROR` 三模式一致（2026-12-13；IL 的缺失成员与排序在编译期） |

### 8. 异步编程

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `async` / `await` | ✅ | ⚠️ | ✅ | IL 支持顶层、`try`/`catch`/`finally`/`using` 及复合表达式内部 `await`；仅 `catch` 过滤器、`defer`、非异步生成器 `yield` 以及生成器/异步状态机 `finally` 内 `return` 保留编译期拒绝。非 `await` 异步调用即时启动、`await` 无返回值函数得到 `void`（与语言 `null` 不同），三模式一致（2026-12-08）。`await Task.WhenAny(tasks)` 三模式都直接得到首个完成任务的结果值（不是内层 Task，2026-12-13） |
| 异步生成器 | ✅ | ✅ | ✅ | 三模式均支持在异步生成器内混用 `await` 与 `yield`；IL 自 2026-11-28 起将 `yield` 纳入异步状态机实现非阻塞挂起（0 线程占用）；VM 见「已知限制」第 1 条 |
| `async for-in` | ✅ | ✅ | ✅ | 三模式均支持 `async for k, v in ...` 多标识符解构，并兼容异步流与普通可枚举集合；迭代同步生成器时提前 `break` 三模式都释放枚举器并执行生成器 `finally`（2026-12-13） |
| Task API | ✅ | ✅ | ✅ | 实例方法 `Then` / `Catch` / `Finally` / `ContinueWith` 自 2026-10-10 起三种模式都可用（IL 用原生 `Task` 表示，VM 用 `TaskLangValue`）；静态方法见「已知限制」第 3 条 |
| 异步数据流 `ParallelMap` / `Buffer` / `WithCancellation` / `ToListAsync` / `ForEachAsync` | ✅ | ✅ | ✅ | 有界并发与容量背压、有序/无序交付、首故障优先、外部取消、清理错误原样上报；`concurrency`/`capacity` 必须大于 0，回调必须返回任务；构造期校验、创建期零回调。IL/VM 为原生流水线值（VM 的 `async for` 经同步桥接），无解释回退；外部 `CancellationTokenSource` 以资源 id 传入 |

### 9. 并发编程

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `Mutex` | ✅ | ✅ | ✅ | 5 个函数 |
| `Semaphore` | ✅ | ✅ | ✅ | 5 个函数 |
| `AtomicInt` | ✅ | ✅ | ✅ | 8 个函数 |
| `Channel` | ✅ | ✅ | ✅ | 8 个函数 |
| `ReadWriteLock` | ✅ | ✅ | ✅ | 8 个函数 |
| `CountDownLatch` | ✅ | ✅ | ✅ | 6 个函数 |
| `CyclicBarrier` | ✅ | ✅ | ✅ | 6 个函数 |
| `CancellationTokenSource`（函数形式） | ✅ | ✅ | ✅ | 4 个函数 |
| `TaskCompletionSource`（类形式） | ✅ | ✅ | ✅ | 三模式均支持构造、`Task` 属性及 6 个实例方法（`SetResult` / `SetException` / `SetCanceled` / `TrySet*`） |
| `CancellationTokenSource`（类形式） | ✅ | ✅ | ✅ | 三模式均支持 `CancellationTokenSource()` / `(timeout)` 及 `Token` / `IsCancellationRequested` / `Cancel` / `CancelAfter` / `Dispose` |
| `spawn` | ✅ | ✅ | ✅ | **只创建线程，必须再调用 `Start()` 才会执行**，之后 `Join()` 等待并取回返回值；三种模式一致；对象绑定方法可作入口（`spawn(c.work)`，2026-12-13 IL/VM 补齐；IL 下绑定方法带额外实参暂不支持，见 `changes/Todo.md`） |
| `Lock(value)` 锁定包装器 | ✅ | ✅ | ✅ | 七个成员 `Value` / `Get` / `Set` / `Update` / `Increment` / `Decrement` / `Add` 三模式一致（IL/VM 的 `Update` / `Increment` / `Decrement` 自 2026-12-08 起补齐）；非 `int` 值上增减、`Update` 传非函数抛可捕获的 `TypeError`，锁在异常后保持可用；未知成员：解释器转发内部值，IL 在编译期拒绝（含错误的实参数量），VM 运行期抛 `MethodNotFoundError` |
| `Sleep` / `GetCurrentThreadId` / `GetProcessorCount` | ✅ | ✅ | ✅ | 全局函数形式，无需 `Thread.` 前缀 |
| Thread API（静态类） | ✅ | ✅ | ✅ | 三种模式均支持 `Thread.Sleep`、`Thread.CurrentThread`（属性及无参调用）、`Lock` 共享锁变量及 `spawn` 全局上下文同步 |
| Thread 实例方法 `Then` / `Cancel` / `Retry` / `WithTimeout` | ✅ | ✅ | ✅ | IL 自 2026-10-10 起可用（配合 `spawn`）；虚拟机同日起可用（`VMThreadLangValue` 专属实现）。`Cancel` 是**协作式**的：只对尚未 `Start()` 的线程生效；`Retry` 只能用于 `spawn(...)` 创建的线程 |

### 10. 异常处理

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `try-catch-finally` | ✅ | ✅ | ✅ | `finally` 内允许 `return`/`break`/`continue`：正常完成时生效；异常展开期间只结束 finally 体，原异常优先。优先级为异常 > return > break/continue。IL 自 2026-12-08 起支持；生成器/异步状态机 `finally` 内 `return` 仍在 IL 编译期报错（见第 8 节） |
| `throw` | ✅ | ✅ | ✅ | 默认绑定抛出原值（`null`、集合、字符串等）；语言错误对象 `Message` 为裸消息、`ErrorCode` 为码、`ToStr()`/`PrintLine` 输出裸消息（2026-12-13 三模式统一） |
| 异常类型捕获 / 变量绑定 / 嵌套异常 | ✅ | ⚠️ | ⚠️ | 命名 catch、裸 `catch`（隐式 `exception`）与嵌套异常三模式一致；`catch (ZeroDivisionError e)` 形式仅解释器按类型匹配，IL/VM 原样抛出（见 §已知限制，`changes/Todo.md` 批次 17） |

### 11. 模块系统

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `import` 简单导入 | ✅ | ✅ | ✅ | 2026-11-28 起三模式已打通 `Math`/`Regex`/`Crypto`/`Csv`/`Time`/`Vector`/`Net` 等标准库导入、函数体内调用、命名参数及原生静态类导出（含 VM 字节码往返） |
| 命名导入 / 别名导入 / 通配符导入 | ✅ | ✅ | ✅ | 三模式均支持别名导入、选择性导入与模块作用域隔离（2026-11-28 补齐） |
| 模块注册表 / 加载器 | ✅ | ✅ | ✅ | `ModuleRegistry` / `ModuleLoader` |

### 12. 外部互操作

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 原生 C 库（`extern "dll" func`） | ✅ | ✅ | ✅ | 三模式均支持 P/Invoke、调用约定、批量/单函数导入与别名；缺库报 `IO_ERROR`/加载错、缺符号报 `METHOD_NOT_FOUND_ERROR` |
| 托管 C# DLL（`extern "C#:..."` / `dotnetdll:`） | ✅ | ✅ | ✅ | 三模式统一经 `CSharpDllProvider.ParseSource` 与 `AssemblyTypeCache` 解析加载静态方法 |
| 托管库导入（`extern "Old8LangLib" ...`） | ✅ | ✅ | ✅ | 三模式均支持单方法、选择性 `{ M1, M2 }` 与批量 `*` 导入 |
| `extern` 动态脚本运行时（Python / JavaScript） | ✅ | ❌ | ⚠️ | IL 明确拒绝（`SupportsCompilation == false`）；VM 经 `ExternFunctionWrapper` 通过 PythonNet / Jint 运行期桥接（依赖宿主机运行时环境） |
| Extern 函数包装 | ✅ | ✅ | ✅ | `ExternFunctionWrapper` |

### 13. 预编译指令

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `#define` / `#undef` | ✅ | ✅ | ✅ | |
| `#if` / `#elif` / `#else` / `#endif` | ✅ | ✅ | ✅ | |
| 条件表达式 (`&&` `\|\|` `!`) | ✅ | ✅ | ✅ | |
| 命令行 `-D` 参数 | ✅ | ✅ | ✅ | **必须写在文件名之后**：`-f file.old8 -D SYMBOL` |

### 14. 内置函数

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `Print` / `PrintLine` | ✅ | ✅ | ✅ | 2026-10-10 起虚拟机直接打印集合与 `.ToStr()` 一致（`[1, 2, 3]` / `{"a": 1}` / `(1, 2, 3)`） |
| `ReadLine` | ✅ | ✅ | ✅ | |
| `ToStr` / `ToInt` / `ToDouble` / `ToBool` | ✅ | ✅ | ✅ | |
| 集合方法（`Add` `Remove` `Count` 等） | ✅ | ✅ | ✅ | 元组 `.Count()` 自 2026-10-10 起可用 |
| 字符串方法（`Length` `ToUpper` `Split` 等） | ✅ | ✅ | ✅ | |
| `JsonSerialize` / `json` | ✅ | ✅ | ✅ | 三模式均支持类实例字段、嵌套字典、列表、数组和标量；`JsonDeserialize("{}")` 三模式 `Count=0`（2026-12-13） |
| 反射函数与 `TypeLangValue` 实例方法 | ✅ | ✅ | ✅ | 虚拟机下 9 个类型值方法自 2026-10-10 起可用；IL 的 `CreateInstance` / `GetField` / `SetField` / `InvokeMethod` 自 2026-11-15 起对原生对象可用；`TypeOf` / `GetType` 见 [API_REFERENCE.md](./API_REFERENCE.md#24-反射) |
| 惰性序列函数 `Where` / `Select` / `SelectMany` / `Take` / `Skip` / `ToList` / `Any` / `Fold` / `ForEach` | ✅ | ✅ | ✅ | 返回惰性序列或立即消费；回调按需执行、单次来源语义与圆括号惰性推导式一致；`Take`/`Skip` 负数在调用时报 `ARGUMENT_ERROR` |
| 列表容量函数 `ListWithCapacity` / `ListWithCapacityHint` | ✅ | ✅ | ✅ | `ListWithCapacity(n)` 立即预留、不缩容；`ListWithCapacityHint(expected, min: 4)` 空列表零元素数组、首次按 `min`、渐进增长；负数/非整数报 `ARGUMENT_ERROR`；命名参数在 IL/VM 经原生重排分发 |

### 15. 类型系统

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 动态类型 / 类型注解 / 类型推断 | ✅ | ✅ | ✅ | IL 模式的简单参数/返回值可由推断补全（默认启用），复杂场景仍建议显式注解。函数体内对带注解局部变量的中间赋值：解释器与虚拟机做声明类型校验（2026-12-06 起解释器补齐），IL 对已注解局部变量的后续赋值不做同等校验 |
| 泛型集合 / 泛型函数 | ✅ | ✅ | ✅ | 三模式均支持泛型集合与泛型函数；泛型函数的类型参数可省略，按实参推断（VM 的推断来源与边界见「泛型函数」行） |
| 泛型类 | ✅ | ✅ | ✅ | 三模式均支持显式与省略类型参数的泛型类；省略时按构造函数实参推断 |
| 可空类型 / 联合类型 / 交叉类型 | ✅ | ✅ | ✅ | |
| 类型转换 (`as`) | ✅ | ✅ | ✅ | |

### 16. 其他特性

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| LINQ 查询 | ✅ | ✅ | ✅ | |
| 断言 API（`Assert`） | ✅ | ✅ | ✅ | 24 个静态方法（`Assert.Equal` 等）三模式可用，失败均可被 `try/catch` 捕获；捕获值三模式均为 `AssertionError`（IL 自 2026-12-13 起绑定语言错误对象，`Message`/`ErrorCode`/`typeof` 与解释器/VM 一致）。全局 `Assert(actual, expected)` 在三种模式下都执行检查，失败抛 `AssertionError`，通过返回 `true`。 |
| 字节码序列化 | ❌ | ❌ | ✅ | `BytecodeFile` / `ConstantPool`；`-compile` 产出、`-execute` 载入，有 CLI 与测试覆盖 |
| 调试器 | ✅ | ❌ | ✅ | 解释器侧提供 `debug-start <文件>` 交互调试；虚拟机侧自 2026-11-27 起提供 `Old8Lang.App --dap`（`VmDapServer`）标准 DAP 调试与 VS Code 集成 |
| 性能分析器 | ✅ | ✅ | ✅ | 解释器侧 `ProfilerManager`（`profile start/stop`）；IL 用 `-il --perf`（`IlFunctionProfiler`，含函数耗时与分配）；VM 用 `-vm --profile` / `--perf`（`VMProfiler`） |
| 反汇编器 | ❌ | ✅ | ✅ | IL 用 `-il --disasm`（`IlDisassembler`）；VM 用 `-vm --disasm`（字节码 `Disassembler`）；解释器不产出指令序列 |

---

## 已知限制

### 三种模式跨模式语义核对表（2026-11-28 校正）

本表保留**仍存在的 2 项后端本质既定差异**（前 2 项）以及近期已逐项统一并有回归覆盖的跨模式行为：

| 场景 | 解释器 | IL | 虚拟机 | 说明 |
|------|--------|-----|--------|------|
| 32 位 `int` 溢出（`2147483647 + 2147483646`） | 提升为 `double`（`4294967293`） | 32 位 `unchecked` 回绕（`-3`） | 64 位整数 `Int64`（`4294967293`） | **既定差异**：IL 刻意保持 `int` 静态映射 CLR `Int32` 以保性能；VM 不提升为 `double` 而以 64 位整数保留（`TypeOf` 为 `Int64`）；超范围计算请使用 `double` 字面量 |
| 私有成员访问 / 未声明变量 / 未声明字段 / 未知方法 | 运行期报错 | 编译期报错 | 运行期报错 || 函数实参数量不匹配（过多/过少） | 运行期 `ARGUMENT_ERROR` | 编译期 `ARGUMENT_ERROR` | 运行期 `ARGUMENT_ERROR` | **既定差异**：IL 在发射调用前做静态数量检查；三端错误类别一致，仅阶段不同（2026-12-12 实测） |
 **既定差异**：2026-11-23 起 VM 补齐私有字段访问控制（`ACCESS_VIOLATION_ERROR`），2026-11-28 起三模式统一未声明字段报 `FIELD_NOT_DECLARED_ERROR`；编译期 vs 运行期阶段差异属后端模型本身 |
| `(-1.0).Sqrt()` 与 `number.Sqrt()` | ✅（负数抛错） | ✅（负数抛错） | ✅（负数抛错） | 2026-11-28 统一：三模式均支持 `int`/`double` 实例 `.Sqrt()`，有效值返回 `double`，负数统一抛「平方根函数的参数必须是非负数」 |
| `obj + 1`（`obj` 静态类型 `object`，运行期是 `double`） | ✅ | ✅ | ✅ | 2026-11-28 起 IL 六种算术运算均走 `IlDynamicArithmetic` 并在写回已定型变量时做动态转换 |
| 数组 / 列表 `+` 拼接 | ✅ | ✅ | ✅ | 2026-11-15 统一：同类型按顺序拼接；数组 + 列表混合一致报错 |
| 集合的 `.Length` 属性（无括号） | ✅ | ✅ | ✅ | 2026-11-15 统一：数组/列表/字符串/字典均支持，等价 `len(x)`；字典键名 `"Length"` 用 `d["Length"]` |
| `PrintLine(null)`、`null.ToStr()` 与字符串拼接显示 | `null` / `xtrue` / `x[1, 2]` | `null` / `xtrue` / `x[1, 2]` | `null` / `xtrue` / `x[1, 2]` | 2026-11-15 统一为小写 `null` 与语言显示规则；类型名仍是 `Null` |
| 字典缺失键 `d["missing"]` | `KEY_ERROR` | `KEY_ERROR` | `KEY_ERROR` | 2026-11-15 统一；安全访问用 `GetOrElse` / `TryGet` |
| `int?` / `string?` 联合类型的返回值 | ✅ | ✅ | ✅ | 2026-11-15 起 IL 用 `object` 承载并在返回路径做校验转换 |
| 集合注解的元素类型不匹配（`list<int> <- {1, "x"}`） | ❌ 运行期 `TYPE_ERROR` | ❌ 编译期报错 | ❌ 运行期 `TYPE_ERROR` | 2026-11-28 统一拒绝不匹配元素（含嵌套集合）；VM 在注解赋值点运行期报结构化错误（2026-12-12 实测） |
| `try { } catch (e) { x <- e }` 之后读 `x` | 保持原值 | 保持原值 | 保持原值 | 2026-11-28 起 IL 覆盖值类型与引用类型局部变量 |
| 线程内 `throw` 后 `Join()` | 保留原始语言错误 | 保留原始语言错误 | 保留原始语言错误 | 2026-11-28 统一：`catch (e)` 均获得原始抛出的错误消息 |
| LINQ `join` 内层变量与 `join ... into g` 分组延续 | ✅ | ✅ | ✅ | 2026-11-23~28 统一：支持多段 `join`/`let`/`orderby`/`group by`/`into`（165/165 全通过） |
| 类字段可变集合初值（如 `public items <- {1, 2}`） | 每实例独立 | 每实例独立 | 每实例独立 | 2026-11-28 统一：VM 实例化时深拷贝常量池集合初值，修改互不影响 |
| `type(枚举值)` / `TypeOf(枚举值)` 与内建类型名 | `Int` | `Int` | `Int` | 2026-11-28 统一返回语言类型名（`Int`/`Double`/`String`/`List`/`Array`/`Dictionary`/`Null` 等） |

### 三种模式共同

1. **`new` 关键字不存在**：类实例化直接写 `ClassName()` 或 `Box<int>()`。
2. **`spawn` 必须配合 `Start()`**：只创建不启动时线程函数不会执行，未启动就 `Join()` 报 `Thread has not been started`。
3. **变量声明用 `<-`**，函数关键字是 `func`（不是 `function`），注释用 `//`（不是 `#`）。

### 解释器模式

1. 性能低于 IL 模式与虚拟机模式，缺少编译时优化。

### IL 模式

1. **类型注解要求**：函数参数与返回值必须有类型注解或默认值。lambda 也必须有参数类型注解，
   否则生成的委托形参是 `object`。
   **2026-11-15 更新**：lambda 参数注解的白名单已补上 `array` / `dictionary` / `object` / `function`；
   lambda 现在也能捕获外层局部变量、函数形参以及外层闭包已捕获的变量。
   `object` 静态类型的操作数参与算术运算已于 2026-11-28 起走 `IlDynamicArithmetic` 运行期分派。
2. **动态与泛型边界**：同步生成器（`yield`）已于 2026-11-28 通过 `IlSyncGenerator` 惰性状态机全面支持；用户定义运算符重载（二元/一元/索引）已于 2026-11-28 在普通类与泛型类中全面支持；泛型函数与泛型类支持显式类型参数特化，也支持省略类型参数、按实参静态类型推断（2026-11-28 起，含 `Pair(1, 2.5)` 这类构造调用）；普通与异步函数装饰器均已通过转发委托支持。
3. 不支持 Python / JavaScript 动态脚本运行时 `extern`（编译期明确拒绝）；原生 C 库 P/Invoke、托管 C# DLL（`extern "C#:..."` / `dotnetdll:`）与托管库导入（`extern "Old8LangLib" ...`）均已支持。
4. **异步功能支持边界**（2026-11-28 更新）：异步状态机在 `try` / `catch` / `finally` / `using` 区域以及
   复合表达式内部（如 `1 + await f()`、`PrintLine(await f())`、集合/字典/元组/模板字面量、短路逻辑与三元表达式）的
   `await` 均已通过 `AsyncExpressionAwaitLowerer` 支持；含 `yield` 的异步生成器已直接纳入异步状态机实现非阻塞挂起（0 线程池线程占用）并支持 `async for-in` 迭代；
   用户 `finally` 与 using 的 Dispose 只在函数真正退出时执行一次。仍不支持的位置会在编译期给出明确错误：
   `catch` 过滤器中的 `await`/`yield`、`defer` 中的 `await`/`yield`，以及非异步生成器内的 `yield`；
   生成器与异步状态机 `finally` 内的 `return` 仍为编译期错误（解释器/VM 允许，见 2026-12-08 条目）。
   `Task.Completed` / `Task.WaitAll` / `Task.WaitAny` 已于 2026-11-23 在三种模式下统一实现。
5. **IL 校验失败已清空（2026-11-15）**：`Common Language Runtime detected an invalid program`
   在 `TestFiles/CompilerTests/` 的 157 个用例里已不再出现。**2026-11-15 实测**：
   `dotnet test Old8Lang.Tests --filter "FullyQualifiedName~Compiler"` 逐组运行共 2017 例 →
   **26 失败 / 1965 通过 / 26 跳过**（含本日新增用例）。当天失败数从 252（更早尚有 323 失败，
   且 `Compiler.Classes` / `Compiler.Expressions` 会让测试主机直接崩溃）逐步降到 224，再到 212；
   期间修掉了字段写入段错误、`in` / `Task` 静态方法 / 类方法实参 / 异步状态机 / LINQ `where` /
   字符串实例方法与语言值相等 / 泛型 `T?` 实参 / 并发函数 int 实参等一批无效 IL；
   并统一了数组/列表 `+` 拼接、虚拟机 `in` 运算、范围端点排除语义、`.Length` 属性、null 显示，
   字符串实例方法的 IL 操作数包装（`"abc".StartsWith("a")` 曾生成无效 IL），
   元组实例方法在 IL / 虚拟机下的跨模式支持，链式比较 `a < b < c` 的 bool 比较拒绝，字典缺失键统一为 `KEY_ERROR`，以及实例 `Sqrt` 负数、VM 集合字段初值、
   IL 包装字典显示、枚举成员按 int 返回、object 间动态比较、`as` 转换走解释器语义、枚举函数签名、extern 提示、除零错误码、未解析函数调用回退、装饰器转发、lambda `object` 类型注解、集合注解元素类型检查、mixin/接口默认方法合并、类型错误运行期化、异常反射解包、命名实参校验、循环动态槽收敛、边界用例、逻辑运算校验、装饰器槽位同步、async 用例 await 迁移等修复。
   其余失败以异步、函数、类、表达式、集合的结果/类型推断缺口为主。另修掉「类体在文件结尾
   被截断时解析器死循环」的进程挂死问题。
   对 `TestFiles/CompilerTests`（157）、`InterpreterTests`（188）、`SyntaxTests`（91）
   共 436 个用例逐个用 `-il` 运行（10 秒超时）：段错误、invalid program、超时均为 0。
6. **高阶实例方法自 2026-10-10 起可用**：`List` 的 `FindAll`/`FlatMap`/`GroupAdjacentBy`/`Partition`/
   `Single`/`SingleOrDefault`/`SkipWhile(Indexed)`/`TakeWhile(Indexed)`、`Dictionary` 的
   `Map`/`Filter`/`ForEach`、泛型列表的 `SelectMany`/`SortBy`/`Zip3`/`Sum(selector)`/
   `Average(selector)`/`Max(selector)`/`Min(selector)`、`Array.GroupAdjacentBy` 在 IL 下都能真正执行
   （lambda / 具名函数会被编译成委托，运行期以「函数值」传给解释器语义的 helper）。
   用法限制：
   - lambda 必须有类型注解；
   - ~~lambda 内部不能读写外层普通局部变量~~：2026-11-11 起可读写，2026-11-15 起还能捕获
     函数形参与外层闭包的捕获变量；
   - ~~不能在方法调用结果上直接链式调用~~：2026-11-11 起 `l.Count().ToStr()`、
     `l.FindAll(f).Count()` 可用。
7. **扩展方法自 2026-10-10 起可用**：`extension X { func f(...) }` 的声明在编译前的解释器预执行阶段
   注册，调用点按普通实例方法解析，扩展方法体仍由解释器执行（因此函数体内可以使用全局函数/变量）。
8. **线程自 2026-10-10 起可用**：`spawn(f)` 会真的创建线程对象，
   `Thread.Start` / `Join` / `IsAlive` / `Then` / `Cancel` / `Retry` / `WithTimeout` 都可用；
   `Retry` 必须写成 `spawn(f).Retry(n)`（解释器把 `Retry` 特判为「重新执行函数调用」）。
9. **顶层 C 风格 `for` 循环变量作用域（已于 2026-11-13~15 修复）**：IL 模式现已将循环初始化变量收敛到独立局部绑定并在循环退出后恢复外层作用域，同名嵌套循环与每轮闭包捕获语义均与解释器、虚拟机一致。
10. **类内 `this.method()` 直接分派（2026-11-28 优化）**：普通类与泛型特化类在构建期间预先登记所有 `MethodBuilder`，类内 `this.method()`（含前向调用、私有方法、重载、命名实参与继承父类方法）直接发射 `callvirt`/`call` 并保留精确返回类型推断；闭包 `DynamicMethod`、异步状态机及函数值字段仍安全回退运行期分派。
11. **异步函数内的闭包捕获其局部变量**：`async func` 内定义并捕获该函数局部变量的 lambda 在 IL 下编译报「变量 … 未声明」；不使用 `del` 时同样失败，属既有缺口（记录于 `changes/Todo.md`），与变量删除无关。
12. **非可空注解错误消息差异（2026-12-08）**：动态 null 写入的拒绝时机三模式一致（均在写入点抛类型不匹配），但 IL 对闭包写回与字段写入复用局部变量守卫，消息为「变量 'x' 赋值类型不匹配」；解释器/VM 字段写入报「字段 'C.x' 类型不匹配」。按消息文本断言时需按模式区分。
13. **无注解动态变量写 null（2026-12-12 更新）**：闭包写回动态 null 已三模式一致（均为 `true`）；仅剩普通重赋 `x <- 5; x <- getNull()` 在 IL 静默保留旧值（`x == null` 为 `false`），属 IL 静态槽与动态值分裂的既有缺口，已记入 `changes/Todo.md`。
14. **未知类型注解与引用集合注解 null（2026-12-12 已对齐）**：`y:NonExistentType <- 1` 三模式均在声明点拒绝；`l:list<int> <- null` 三模式均接受（列表/数组/字典注解与 string/用户类一致）。回归见治理方案 test.md §8.23。
15. **读取弃元的错误时点差异（2026-12-12 登记）**：`_ <- 1; PrintLine(_)` 在解释器/VM 为运行期 `NAME_ERROR`，IL 为编译期 `CompilerException`（「变量 '_' 未声明」）；与第 1 条「未定义变量在 IL 为编译期报错」同源，按模式断言时需区分阶段。
16. **批次 12 对齐（2026-12-12）**：`ReadLine()` / `Input()` 读取标准输入并输出提示；`TestRunner` 静态方法（含 `GetStatistics` / `RunAllWithReport`）按语言静态类分派；`int` 注解拒绝 `double` 赋值（只允许 `int → double`）；`2 ^ 负整数常量` 返回 `Double`；同一模块重复 import 只执行一次模块体；`Vector` 值对象的 `GetHashCode()` 跨进程稳定。仍存差异：`catch` 变量读取 `.Message`（IL 报成员缺失），见 `changes/Todo.md`。

### 虚拟机模式

1. **异步生成器与 `async for-in`（2026-10-10 修复）**：原先体内含 `await` 时报
   `STATE_ERROR` 求值栈为空（指令 `IteratorMoveNext`）。真实原因是恢复异步生成器时用了
   `await`：虚拟机的求值栈、调用栈与帧池都按线程存放，`await` 让线程池线程接管后，
   恢复出来的是那个线程上的空栈（`_callStack.Pop()` 也会抛 `Stack empty`）。
   现已改为同步恢复（生成器体内的 `await` 改为阻塞等待），并让异步生成器实现 `IEnumerable`
   以复用普通 for-in 的迭代协议；`async for k, v in ...` 多标识符解构同时可用。
   同步生成器（`yield`）不受影响；`yield` 集合/类实例也不再丢值。
2. **异步函数的装饰器（已于 2026-11-28 支持）**：三模式现已补齐异步 Lambda / 异步函数值以及简单、参数化与堆叠异步函数装饰器（含 VM 字节码往返）。
3. **静态类 API 大部分可用**：编译期把 `类名.方法(...)` 改写成静态类原生调用，支持集合集中在
   `VmStaticClassRegistry`。可用：`Task.Delay`/`WhenAll`/`WhenAny`/`WaitAll`/`WaitAny`/`Completed`/`FromResult`/`FromException`/
   `Run`/`StartNew`、`Task.Factory`（属性）与 `Task.Factory.StartNew`、`TaskScheduler.Default`、
   `Thread.Sleep`、`Thread.CurrentThread`（属性 / 无参调用）、`Assert` 的 24 个断言方法、
   `TestRunner`（`Describe` / `It` / `Test` / `RunTest` 由虚拟机执行传入的函数值，其余复用解释器实现）、
   `Mock` 的全部静态方法、`TaskCompletionSource` / `CancellationTokenSource`（类形式）。
   2026-11-28 起已补齐静态类方法命名参数（按形参名重排）与裸引用静态类名（`VmStaticClassValue`，如 `t <- Task`、`ts <- TaskScheduler`），消除了静态类调用的 `VM_UNSUPPORTED_ERROR` 边界。
   上述静态类/属性支持自 2026-10-24 起生效。
4. **`await` 的结果 + 函数返回类型注解（2026-10-10 修复）**：原先 `func f() -> int { return await g() }`
   报 `类型不匹配: 期望 int，但得到 IntLangValue`。现在 `CheckTypeMatch` 会先拆开基本类型的
   `LangValueType` 包装，且异步任务结果改为无损转换（集合/类实例不再退化成 `VoidLangValue`），
   `-> int` / `-> string` / `-> list` 都能直接返回 `await` 的结果。
   2026-10-24 起，异步函数里**显式 `return null`** 也会保留为 `NullLangValue`
   （`Task(Completed: Null)`，与解释器一致），不再与「没有返回值」混为 `VoidLangValue`。
5. **集合直接打印（2026-10-10 修复）**：原先输出 `System.Collections.Generic.List`1[System.Object]`
   这类 .NET 类型名，现与 `.ToStr()` 用同一套格式化，输出 `[1, 2, 3]` / `{"a": 1}` / `(1, 2, 3)`。
6. **元组（2026-10-10 修复）**：`.Count()` 已可用；顺带修好原生 `List<object?>` / `object[]` /
   `string` / 元组的**负索引**（`l[-1]` 原先直接把 -1 交给 `IList` 索引器而抛
   `ArgumentOutOfRangeException`）。
7. **原生函数「无返回值」与 `null`（2026-10-10 修复）**：无返回值的原生/内置函数
   （`Sleep`、`PrintLine`、并发原语等）现在统一归一化成 `VoidLangValue`，
   因此 `r <- Sleep(1)` 后 `r == null` 为 `false`（与解释器一致）。
   判定依据是 IL 侧声明的返回类型（`GetReturnTypeInternal` 返回 `typeof(void)`），不另设清单。
8. **运行期错误位置（2026-10-10 修复）**：编译期现在把 AST 节点的位置写进每条指令
   （`Instruction.LineNumber/ColumnNumber/SourceFile`），运行期错误会带行列与源码上下文。
   同时整数除/模零改为语言层的 `ZERO_DIVISION_ERROR`（原先直接抛 .NET `DivideByZeroException`，
   既没有位置信息也不可被语言层 `try/catch` 识别）。
9. Python / JavaScript / C# DLL 三类 `extern` 未验证；C/C++ P/Invoke 已可用。
10. **调试与性能工具现状（2026-11-28 更新）**：虚拟机调试通过 `VmDapServer` 与 `Old8Lang.App --dap`（标准 DAP 协议，含 VS Code 集成）提供；虚拟机性能分析用 `-vm --profile` / `--perf`（`VMProfiler`），虚拟机反汇编用 `-vm --disasm`（字节码 `Disassembler`）；IL 侧用 `-il --perf`（函数级耗时与分配）与 `-il --disasm`（`IlDisassembler`）。解释器侧保留交互式 `debug-start` 与 `profile start/stop`。
11. **Thread 实例方法自 2026-10-10 起可用**：`Then` / `WithTimeout` / `Retry` / `Cancel` 注册在
    `VMThreadLangValue` 上（VM 的线程对象是整数线程 id + `Concurrency.ResourceManager`，
    与解释器的 `ThreadLangValue` 不同构）。语义与解释器对齐，但有两条协作式限制：
    `Cancel()` 只对尚未 `Start()` 的线程生效（启动后无法中断，解释器同样如此）；
    `Retry(n)` 只能用于 `spawn(...)` 创建的线程（需要重新执行原始函数）。
    顺带修复：`PrintLine(线程)` 不再栈溢出（`VMThreadLangValue` 补了 `ToString/ToDisplayString`）。
12. **数组排序自 2026-10-10 起可用**：`Array.QuickSort`/`HeapSort`/`SelectionSort`/`InsertionSort`/
    `MergeSort`/`BubbleSort` 以及通用 `Sort()` / `IsSorted()` 在 `object?[]` 上已实现
    （字符串按字典序排序，与解释器 `StringLangValue.Less` 的 `CompareOrdinal` 语义一致）。
13. **Task 实例方法自 2026-10-10 起可用**：`Then` / `Catch` / `Finally` / `ContinueWith` 在
    `TaskLangValue` 上已实现；continuation 会切到 worker 虚拟机执行（`VMContext.CurrentVM` 是
    `[ThreadStatic]`，不能在线程池线程上复用当前 VM 的求值栈）。
14. **`break` 退出 `try` 时执行同级 `finally`（2026-12-12 已对齐）**：VM 的循环跳转指令在离开
    `try` 区域前派发未完成的 finally 区域，`P4-HRI-002` 三模式均输出 `break=23`，Conformance
    已移除 VM 覆写与 known-defect 基线。
15. **实例方法越界参数的结构化包装（2026-12-12 更新）**：`"abc".Substring(5)` 三模式均报
    `ARGUMENT_ERROR`（`ArgumentError`，消息「起始索引 5 超出范围」）。IL 此前按原生
    `string.Substring` 的越界包装为 `RUNTIME_ERROR`，根因是 `StringSubstringMethod` 的
    `ParameterTypes` 让注册表解析匹配不到原生 int 实参、退回 CLR 原生调用；去掉该声明后
    走语言实现，三模式错误码与消息一致。Conformance 用例 `API-INS-S005-N1` 已无模式覆写。
16. **值类型转换错误的包装与返回类型名（2026-12-12 更新）**：`(-1).ToChar()` 三模式均报
    `CAST_ERROR`（`CastError`）；`(-4).Sqrt()` 三模式均报 `INVALID_OPERATION_ERROR`，VM 消息带
    「Sqrt 方法调用失败」前缀、解释器带「执行实例方法」前缀，主体文本一致。`TypeOf((42).ToInt())`
    三模式均返回 `Int`。`API-INS-V004/V005/V006-N1` 的 `KnownDefectLink`、IL 覆写与 known-defects
    基线均已移除。
17. **`TypeValue.IsAssignableFrom` 非类型实参（2026-12-12 修复）**：
    `TypeOf(42).IsAssignableFrom(42)` 三模式统一报 `INVALID_OPERATION_ERROR`
    （「IsAssignableFrom 参数必须是 TypeLangValue」）。此前解释器报错、IL 编译期产生无效 IL
    （`[IL001]`）、VM 返回 `false`；现由 `RequireTypeArgument` 共享校验，IL 对 `object` 装箱后
    运行期判定。回归 `TypeValueAssignableFromCrossModeTests`。
18. **空元组构造函数（2026-12-12 更新）**：`tuple()` / `Tuple()` 三模式均返回空元组
    （`Count()=0`、`ToStr()=()`）。IL 此前把该调用编译成 `null`，后续实例方法报
    `RUNTIME_ERROR`（「实例必须实现 ILangList 接口，实际是 NullLangValue」）；现在与元组字面量
    一致按 `ValueTuple` 构造。`API-GLB-001-N1` 直接断言 `Tuple().ToStr()=()`、`Count()=0`
    （`API-GLB-106` 的 boundary/return 维度已恢复），空元组构造本身已无模式差异。
19. **空元组集中查询方法（2026-12-12 更新）**：对 `(1, 2).Slice(1, 1)` 得到的空元组调用
    `First()` / `Last()` / `Reduce(fn)` 三模式均报 `INVALID_OPERATION_ERROR`；`ElementAt(0)` 三模式
    均报 `INDEX_ERROR`。VM 不再泄漏宿主异常。消息前缀因模式而异（解释器带「执行实例方法」、
    VM 带「X 方法调用失败」），VM 的 `INDEX_ERROR` 消息不含 `[0, -1]` 区间后缀。
    `API-INS-T008/T009/T013/T014-N1` 的 `KnownDefectLink`、IL 覆写与 known-defects 基线均已移除。
20. **集合转换方法（2026-12-12 更新）**：`{1, 2}.ToTuple()` 与 `[1, 2].ToTuple()` 三模式均返回
    `(1, 2)`、`Count()=2`（解释器/IL 此前返回空元组）。字典的 `ToArray()` / `ToTuple()` 三模式均返回
    键值对集合（`[("a", 1), ("b", 2)]` / `(("a", 1), ("b", 2))`，VM 此前抛 `INVALID_OPERATION_ERROR`）；
    VM 的 `d.Keys()` / `d.Values()` 返回语言列表，不再泄漏宿主 `KeyCollection`/`ValueCollection`。
    覆盖用例为 `API-INS-L009/L012/L013-N1`、`A003/A005/A006-N1`、`D002/D005-N1`，原先单列的声明
    Fact 已移除。
21. **IL：捕获 void 返回的实例方法结果（2026-12-12 已对齐）**：`r <- a.Insert(0, 9)` 后使用 `r`
    （如 `r.ToStr()`）不再于 IL 编译期报 `[IL001] invalid program`；void 实例方法/全局函数的结果
    按语言层统一空值参与后续表达式。回归用例见 `tests/Old8Lang.Tests.Backends/Compiler/IlVoidReturnRegressionTests.cs`。
22. **批次 12 对齐（2026-12-12）**：分组查询组值的 `g.Length` / `g.Count` 返回条目数；文件模块的
    变量选择性别名导入（`import { value as alias }`）可用；`extern "js:..."` 剥离前缀并按源文件目录
    解析脚本（脚本缺失抛语言错误，IL 仍按契约拒绝 JS extern）；`dict` / `dictionary` 注解的空
    `{}` 按空字典构造。
23. **类型化 catch 仅解释器匹配（2026-12-13 复核）**：`catch (ZeroDivisionError e)` 在解释器按错误类型匹配；
    IL/VM 不按类型过滤，异常原样抛出。命名 catch 与裸 catch 不受影响，见 `changes/Todo.md` 批次 17。

---

## 测试覆盖情况

当前口径（2026-12-12 测试职责收敛后）：七个 xUnit 项目由统一入口执行，旧单项目与四模式文件 runner 已退役。
逐项目结果、失败项与门禁记录见
[测试报告](../changes/2026-12-08-测试职责收敛与去重方案/test.md)。

| 套件 | 运行方式 |
|------|----------|
| 七项目默认档 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` |
| 程序集边界 | `tests/Old8Lang.Tests.Integration/Architecture/`（含在默认档内） |
| 性能档 | `python3 tests/Tools/run_tests.py --profile performance --gate strict` |
| 共享文件契约 | `tests/Old8Lang.Tests.Conformance/FileBridge/`（默认档内，manifest 为唯一期望） |

历史基线（2026-11-28，旧项目/旧脚本口径，保留供追溯）：

| 套件 | 2026-11-28 实测结果 | 说明 |
|------|--------------------|------|
| `Old8Lang.Tests` 全量默认档 | **7,423 通过 / 0 失败 / 3 跳过**（总计 7,426，耗时 52 s） | 覆盖解释器、IL、VM、Parser、LSP 与 Architecture，无挂起 |
| `Old8Lang.Tests.Architecture` | **73 通过 / 0 失败 / 0 跳过** | 程序集边界、宿主模块隔离与语法节点规范 |
| `IlAsyncGeneratorStreamTests`（性能档） | **1 通过 / 0 失败 / 0 跳过**（248 ms） | 1,000 挂起流 + 300 并发编译期异步生成器无线程池阻塞 |
| `SpawnTests`（性能档） | **13 通过 / 0 失败 / 0 跳过** | 含线程 `Sleep` 的并发用例分档隔离 |
| `TestFiles/run_syntax_tests.sh` | **90 通过 / 0 失败** | 旧语法文件 runner（已退役） |
| `TestFiles/run_interpreter_tests.sh` | **188 通过 / 0 失败** | 旧解释器文件 runner（已退役） |
| `TestFiles/run_compiler_tests.sh` | **155 通过 / 0 失败** | 旧 IL 文件 runner（已退役） |
| `TestFiles/run_vm_tests.sh` | **80 通过 / 0 失败** | 旧 VM 文件 runner（已退役） |

测试覆盖待复核事项见 [统一待办清单](../changes/Todo.md)。

## 推荐使用策略

| 场景 | 推荐模式 | 理由 |
|------|---------|------|
| 开发调试、快速原型 | 解释器 `-f` | 启动最快，动态特性最完整 |
| 性能敏感的生产环境 | IL 模式 `-il` | 运行性能最高，类型安全 |
| 跨平台分发、序列化、调试工具 | 虚拟机 `-vm` | 字节码可序列化，带反汇编器与性能分析器 |

## 相关文档

- [语法文档](./Old8Lang_Grammar.md) - 各语法的完整说明与模式标记
- [EBNF 规范](./Old8Lang.ebnf) - 形式化语法定义
- [API 模式实现对比](./API_Mode_Comparison.md) - 三种模式的内部实现机制差异
- [API 参考](./API_REFERENCE.md) - 全局函数、实例方法与标准库模块
- [统一待办清单](../changes/Todo.md) - 待办与治理入口，含各领域未完成项与待复核问题
- [开发流程](./DEVELOPMENT_WORKFLOW.md) - 新语法如何依次落进三种模式

## 更新日志

- **2026-10-10（续 2）**: 按「虚拟机模式缺口」逐条实测并修复 9 处：
  异步生成器含 `await`（改成同步恢复，`async for-in` 支持多标识符解构）、元组 `.Count()`、
  集合直接打印、原生函数「无返回值 vs `null`」、`await` 结果与返回类型注解（含异步结果无损转换）、
  `TypeLangValue` 实例方法整族、`TypeOf`/`GetType` 的内建类型与非类实例、运行期错误源码位置
  （并新增原生容器负索引、除零错误改为 `ZERO_DIVISION_ERROR`）、`TaskCompletionSource` /
  `CancellationTokenSource` 类形式。其中三处是**文档纠正**：异步生成器的缺口只在「体内含 `await`」；
  反射不是「固定返回 false」而是「整族抛错」；`TypeOf`/`GetType` 原文档未记录限制。
- **2026-10-10（续）**: 虚拟机模式补上 Thread 的 `Then` / `WithTimeout` / `Retry` / `Cancel`
  （注册在 `VMThreadLangValue` 上，`ResourceManager`/`VMThreadWrapper` 增加取消、超时等待与 spawn 负载记录），
  原「已知限制」第 11 条由「不可用」改为「可用 + 协作式限制」。**至此第 5 节清单的 14 个 VM 方法全部落地。**
- **2026-10-10**: 实例方法跨模式补齐。IL 模式新增「函数值」桥接（lambda / 具名函数 → 委托 → 函数值），
  29 个此前显式抛 `NotSupportedException` 的高阶实例方法、扩展方法、`spawn` 与
  `Thread.Start/Join/IsAlive/Then/Cancel/Retry/WithTimeout` 全部可用；虚拟机模式新增
  数组 6 个排序（含 `Sort()` / `IsSorted()` 兜底）与 Task 的 `Then`/`Catch`/`Finally`/`ContinueWith`。
  VM 的 Thread 4 个实例方法确认为线程模型缺口（已知限制第 11 条）。
- **2026-10-09（补）**: 核查「其他特性」表里的四项虚拟机专属能力，发现 `VMProfiler`、`VMDebugger`、
  字节码 `Disassembler` 三个类均无调用点（死代码），原表的 ✅ 系照抄类名而非验证可用性；
  真正的调试器与性能分析器都在解释器侧。已按实况修正并记入已知限制第 10 条（2026-11-28 起 `VMProfiler` 与 `Disassembler` 已分别有 `--profile` / `--disasm` 入口）。
- **2026-10-09**: 由 `MODE_COMPLETION_STATUS.md` 与 `Mode_Support_Summary.md` 合并而成。
  合并前对两份文档逐格 diff，实测裁决 7 处冲突单元格，并补齐 5 处旧标「未单独验证」的项。
  新增「运算符」「预编译指令」「内置函数」三节的合并来源标注与三种模式共同的限制一节。
- **2026-10-08（再续）**: 虚拟机模式支持静态类 API（Task / Thread / Assert）。
- **2026-10-08（续）**: 虚拟机模式支持函数装饰器；函数装饰器（虚拟机）标记 ❌ → ✅。
- **2026-10-08**: 按三种模式的实测结果全量复核支持矩阵，修正「标低了」与「标高了」两类错误。
- **2026-01-17**: 初始版本，基于 Old8Lang_Grammar.md 创建。
