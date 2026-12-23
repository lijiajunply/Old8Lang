# Old8Lang 三种模式支持矩阵

**最后更新**: 2026-12-22

本文档是 Old8Lang 三种执行模式下**各特性可用性的唯一权威说明**。
原先分散在 `MODE_COMPLETION_STATUS.md` 与 `Mode_Support_Summary.md` 两份文档里，
2026-10-09 合并为本文件——两份表出现过互相矛盾的单元格，合并前已逐格实机复核。

语法本身的定义见 [Old8Lang_Grammar.md](./Old8Lang_Grammar.md) 与 [Old8Lang.ebnf](./Old8Lang.ebnf)；
三种模式的**内部实现机制**差异见 [API_Mode_Comparison.md](./API_Mode_Comparison.md)。

## 模式说明

- **解释器模式**（`-f`）：直接执行 AST，启动最快，动态特性最完整。
- **IL 模式**（`-il`，`-c` 为等价别名）：AST 转译为 C# 14 后由 Roslyn 编译为 .NET 程序集执行，要求完整的类型注解。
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

## 支持矩阵

### 1. 词法规则

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 文件头指令 | ✅ | ✅ | ✅ | 元数据与配置指令 |
| 单行注释 (`//`) | ✅ | ✅ | ✅ | |
| 文档注释 (`///`) | ✅ | ✅ | ✅ | |
| 标识符 / 关键字 | ✅ | ✅ | ✅ | `record` / `required` 为保留关键字；上下文关键字统一登记 `type` / `distinct` / `requires` / `ensures` / `invariant` / `result` / `old` / `value` / `scope` / `comptime` 等（仅各自语法位置生效，其余位置保持普通同名绑定） |
| 字面量 | ✅ | ✅ | ✅ | 整数、浮点、字符串、字符、布尔、`null` |

### 2. 运算符

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 算术 (`+ - * / % ^`) | ✅ | ✅ | ✅ | 数组/列表的 `+` 按顺序拼接在三种模式都支持（2026-11-15 统一）；数组 + 列表的混合拼接仍一致报错 |
| 比较 (`== != < > <= >=`) | ✅ | ✅ | ✅ | |
| 链式比较 `a < b <= c` | ✅ | ✅ | ✅ | 仅同方向有序比较；中间操作数每处只求值一次，首个失败短路；混方向、混入 `in`/`is` 或比较链作为 bool 比较报解析/类型错误 |
| `in` 运算符 | ✅ | ✅ | ✅ | 2026-11-15 新增 `OpCode.In`：数组/列表按值、字典按键、字符串按字符/子串，语义与解释器一致 |
| 逻辑 (`and` `or` `xor` `not`) | ✅ | ✅ | ✅ | |
| 赋值 (`<-`) | ✅ | ✅ | ✅ | |
| 复合赋值 (`??<-` `+<-` `-<-` `*<-` `/<-` `%<-`) | ✅ | ✅ | ✅ | 语句级写回；`??<-` 左侧只求值一次、仅语言 null 触发右侧；安全索引 `?[` 见下 |
| 后置自增/自减 (`++` `--`) | ✅ | ✅ | ✅ | 2026-12-13 起作为表达式返回旧值并写回变量，优先级高于 `*`（`k++ * 2` = `(k++) * 2`）；目标限标识符，非变量目标（`true++`/`[1,2]++`）三模式统一 `INVALID_OPERATION_ERROR` |
| 成员访问 (`.`) / 索引 (`[]`) | ✅ | ✅ | ✅ | 安全成员访问 `?.` 见下一行 |
| 安全索引 (`?[`) | ✅ | ✅ | ✅ | 接收者为 null 时直接返回 null 且索引表达式不求值；接收者非空时按普通索引取值，缺键/越界沿用原索引报错；接收者求值一次 |
| 安全成员访问 (`?.`) | ✅ | ✅ | ✅ | 接收者为 null 时结果为 null，参数不求值；只保护紧随的一次访问（`a?.b.c` = `(a?.b).c`），其后普通 `.` 遇空接收者三模式统一抛 `NULL_REFERENCE_ERROR`；成员缺失/方法异常照常传播。IL 值类型成员结果装箱为 `object`；IL 对缺失成员在编译期报错（与 `.` 一致） |
| 空值合并 (`??`) | ✅ | ✅ | ✅ | 左侧只求值一次，仅语言 null 触发右侧；`false`/`0`/`""` 不触发；左结合；`void` 左侧按非 null 透传，右侧不求值（2026-12-13 三模式统一）。IL 中 `int?` 等可空值类型左侧按物理槽类型处理 |
| 三元 (`? :`) | ✅ | ✅ | ✅ | |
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
| 字符串模板 `$"..."` | ✅ | ✅ | ✅ | 支持 `{expr[,width][:format]}` 格式说明（F/P/D/X、精度 0–99、宽度 ±4096、固定文化、先格式化后填充不截断）、`{{`/`}}` 转义、顶层分隔解析（三元/切片/命名参数）、每处插值按从左到右求值一次；静态非法说明符/越界报 `SYNTAX_ERROR`，运行期类型不匹配报 `TYPE_ERROR`（2026-12-17） |
| 原始字符串 `"""..."""` / 原始模板 `$"""..."""` | ✅ | ✅ | ✅ | 起止定界符独占行；按结束行缩进去除公共前缀，缺少公共缩进按原始行报 `SYNTAX_ERROR`；反斜杠按字面保留；CRLF/CR 归一为 LF；原始模板去缩进后解析插值与转义并把错误映射回原始行（2026-12-17） |
| `nameof(expr)` | ✅ | ✅ | ✅ | 解析期取名字文本；支持标识符、成员、类型、变量等名称形态，不求值操作数（2026-12-17） |
| `switch` 表达式 | ✅ | ✅ | ✅ | 唯一匹配表达式入口 `x <- switch v { case p -> e ... default -> e }`（`match` 语法已移除）；`default` 只能出现一次且位于末尾，可省略；语句位置独立丢弃结果可用 `(switch v { ... })`；禁止同一结构混写箭头分支与块分支；三种模式均支持值、绑定、范围、类型、多元素元组解构、列表模式、对象模式与守卫 |
| 列表/对象结构模式（`switch`） | ✅ | ✅ | ✅ | 列表模式 `case []/[only]/[head, ..tail]` 按元素个数与前缀匹配，`..tail` 捕获剩余元素；对象模式 `case {name: n, age: a}` 成员存在且子模式匹配才算命中；支持嵌套与 `_`，`[1~3]` 仍按范围解析 |
| union 标签模式（`case LoadState<string>.Done(x)` / `case LoadState.Idle`） | ✅ | ✅ | ✅ | 按名义声明身份、标签与显式泛型实参匹配；泛型实参不一致不命中；只有覆盖标签全部负载的无守卫分支才计入穷尽覆盖，带守卫/字面量/部分负载不计覆盖；同一标签无守卫全覆盖后的同标签后续分支（含守卫/字面量/部分负载）报 `O8-UNR-001` |
| 字典推导式 `{键: 值 for ...}` | ✅ | ✅ | ✅ | 立即求值；重复键按字面量规则后写覆盖；支持多层 `for` 与 `if` 守卫；跳过项不执行投影；结果为空时为空字典；投影异常传播 |
| 字典展开 `{...a, "k": 2, ...b}` | ✅ | ✅ | ✅ | 按来源字典迭代顺序浅复制，后写同名键获胜且来源不变；来源为 null/非字典报错并停止后续求值；含键值对项的字典花括号才按字典构造；只含展开项 `{...xs}` 按列表字面量解析（来源须为数组/列表），空 `{}` 保持既有空集合语境 |
| `comptime` 编译期计算前缀 | ✅ | ✅ | ✅ | 仅允许受限纯表达式与同模块表达式体纯函数；拒绝外部变量、递归、I/O、装饰器/泛型/异步函数、超步骤/深度预算；结果为标量字面量；前缀需空白分隔并绑定右侧完整表达式（可作子表达式，`comptime -1`/`comptime (-1)` 均有效，`comptime - 1` 按减法解析）；同一程序函数表隔离，函数体变化使缓存失效 |
| 列表推导式 | ✅ | ✅ | ✅ | 立即求值，三模式一致：单层/多层/带过滤/空源/副作用顺序相同，结果为立即物化的列表；IL 自 2026-12-08 起为原生枚举循环实现（此前只生成空列表的缺口已修复） |
| 集合展开 `...items`（数组/列表字面量） | ✅ | ✅ | ✅ | `[...a, 1]`、`{0, ...xs}` 逐元素浅展开；源须为数组/列表，对 null、元组、其他值报错；同一字面量内可多次出现，求值顺序自左向右 |
| 圆括号惰性推导式 `(e for x in src if c)` | ✅ | ✅ | ✅ | 创建时只求值一次最外层来源；重复来源每次消费重新过滤/投影，单次来源第二次遍历报 `INVALID_OPERATION_ERROR`；外层变量晚绑定，函数返回后同帧闭包的写回对后续消费可见。IL 用 `NativeLazySequenceValue`，VM 用 `NativeLazySequenceRuntime` 原生实现，无解释回退；提前终止时三模式都释放来源生成器并执行其 `finally`（2026-12-13） |
| 原文嵌入 DSL 块 `dsl <id> """…"""` | ✅ | ✅ | ✅ | 三模式共用同一 Runtime 分发，IL/VM 无解释回退；正文逐字符保真，`-s` 与编译阶段不执行 DSL、不读取 DSL 内部导入；结果为插件所属 `object` 值，只能由该插件导出模块解包；缺失插件在求值期报 `DSL_PLUGIN_NOT_FOUND`；插件由 `o8package.json` 的 `old8lang.plugins` 显式启用（2026-12-13） |

### 5. 语句与控制流

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 块语句 / 变量声明 / 类型注解 | ✅ | ✅ | ✅ | `{ }`、`<-`、`:type` |
| 控制流体内变量作用域 | ✅ | ✅ | ✅ | `if/elif/else`、`while`、C 风格 `for`、`for-in` 体内首次声明的变量在语句之后不可见，对已有外层绑定赋值写穿（2026-12-13 三模式统一，以解释器为准） |
| `if`-`elif`-`else` | ✅ | ✅ | ✅ | 条件必须为 `bool`：非布尔值不做隐式真值转换，三模式统一报 `TYPE_ERROR`（2026-12-12） |
| `if` 条件模式绑定 | ✅ | ✅ | ✅ | `if x is Pattern and ...` 在条件/分支内绑定变量；仅允许 `and` 左侧起始路径，绑定重复或覆盖已有变量、在 `or`/`xor`/否定中读取、成功前读取均在解析期报 `SYNTAX_ERROR`（2026-12-17） |
| `for` / `while` / `for-in` 循环模式 | ✅ | ✅ | ✅ | 循环头直接写模式：`for (k, v) in pairs`、`for Result.Ok(x) in results`、对象/列表/类型模式与可选 `if` 守卫；对象模式读取字段与属性 getter（getter 抛错传播）；匹配失败跳过当前项，执行错误传播；每轮绑定独立且不写穿同名外层变量，失败或退出不泄漏；范围写法 `for i in [0~10]` 保留计数快路径；`while` 复用条件绑定并每轮独立（`while read() is line:string and ...`）；跨模块 union 按声明身份匹配；字符范围与字符字面量模式可用 |
| `switch-case` | ✅ | ✅ | ✅ | `case [1~3]` 范围字面量三模式均按「值在范围内」匹配（VM 于 2026-12-12 修复） |
| `break` / `continue` / `return` | ✅ | ✅ | ✅ | `break`/`continue` 在循环外（含函数体内但无外层循环）由解析期统一报 `SYNTAX_ERROR`（2026-12-12，三模式一致） |
| Result 后缀传播 `v <- expr?` | ✅ | ✅ | ✅ | 仅显式返回内置 `Result<T,E>` 的同步普通函数/方法赋值右端末尾；操作数求值一次，`Ok(v)` 含 `Ok(null)` 解包，`Err(e)` 沿正常退出路径传播 `Err` 且不写目标；目标限当前函数单个局部变量（全局/外层/导入/字段/析构/末尾非 `?` 拒绝）；错误类型须一致（动态边界按目标校验），非内置 Result/用户 union 拒绝；保留 finally/defer 清理；与 `??`/`??<-`/`?.`/`?[`/`T?`/三元换行解析兼容（2026-12-23） |
| `while` 循环不变量 | ✅ | ✅ | ✅ | 条件与循环体之间写 `invariant { 谓词 }`；进入首轮前检查一次、每次回到条件前检查（含 `continue`），零轮也检查入口，`break` 额外检查退出状态一次；仅允许循环外已绑定局部/形参，循环体局部与条件绑定名拒绝；按源码顺序报告首条失败与行号，`INVARIANT_ERROR` |
| `using` 语句 | ✅ | ✅ | ✅ | 块结束时调用用户类的 `dispose()`/`Dispose` 恰好一次，`using`+`defer` 不重复释放（2026-12-13 三模式统一） |
| `await using` | ✅ | ✅ | ✅ | 仅异步函数内可用；资源须非空且提供零参 `DisposeAsync()` 返回可等待任务；正常/异常/取消/提前退出均等待释放一次，嵌套逆序；主体与清理双失败抛 `AggregateError`（主体在前），取消与清理双失败保留取消错误与清理失败；`DisposeAsync()` 返回非任务类型报 `TYPE_ERROR`；解释器/VM 清理等待沿用 worker 线程同步等待模型 |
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
| 基本函数声明 | ✅ | ✅ | ✅ | 统一签名 `func name(params):ReturnType { ... }`，具名函数必须写 `func`；返回类型只写参数列表后的 `:T`；构造方法仅类内 `func init(...)` 且只允许块体 |
| 函数规约（`requires` / `ensures` / `result`） | ✅ | ✅ | ✅ | 显式 `func` 同步块体、显式 `:int`/`:bool` 返回注解、`int`/`bool` 形参（允许同型字面量默认值）；谓词限字面量、形参、`ensures` 中 `result`、括号、`not`、短路 `and`/`or`、同型 `==`/`!=` 与整数大小比较，类实例方法另可直读本类私有标量字段；入口按顺序检查 `requires`（失败不执行函数体），正常出口在 `defer`/`finally` 后检查 `ensures`，异常退出跳过并保留原异常；形参入口快照不随函数体改写；`PRECONDITION_ERROR` / `POSTCONDITION_ERROR` 三模式均可捕获；静态诊断 `O8-CONTRACT-001/002/003`；不支持组合见 §已知限制 |
| 表达式体函数 `func name(params):ReturnType -> expr` | ✅ | ✅ | ✅ | 省略块体大括号，按函数体返回值规则求值并转换/校验返回类型；无返回注解时按既有推断规则处理；具名函数不再支持 `-> T {}` 或 `-> {}` 写法 |
| 参数 / 默认参数 / 可变参数 | ✅ | ✅ | ✅ | 默认值统一写 `<-`：`port:int <- 8080` 或 `port <- 8080`；无注解形参不因默认值获得类型约束，显式注解仍约束默认值/实参/写入；形参名重复、`params` 非末位/非数组类型/带默认值在解析期报 `SYNTAX_ERROR`；实参数量不匹配三模式均报 `ARGUMENT_ERROR`，IL 为编译期（见 §已知限制） |
| 返回类型注解 | ✅ | ✅ | ✅ | IL 模式必需；元组返回写 `tuple<int,int>`（三模式按项校验），裸 `(int,int)` 三模式均为解析期 `SYNTAX_ERROR`（2026-12-13）；未声明名字的报错阶段见 §已知限制 |
| Lambda 表达式 | ✅ | ✅ | ✅ | 返回注解写在形参列表后：`(x:int):int -> x * x` 或 `(x:int):int -> { ... }`；旧 `(x) -> T {}` 写法已移除；参数类型注解要求见 §已知限制 |
| 高阶函数 | ✅ | ✅ | ✅ | |
| 闭包（只读捕获） | ✅ | ✅ | ✅ | 嵌套具名函数与 lambda 一样捕获定义时的外层作用域（解释器 2026-12-13 补齐；IL 的递归嵌套具名函数自 2026-12-13 第十五批起同样可捕获），逃逸后读外层局部变量三模式一致 |
| 具名函数 / lambda / 类方法访问顶层变量 | ✅ | ✅ | ✅ | IL 模式自 2026-11-11 起把被函数引用的顶层变量放入运行期全局槽位；同名参数、局部变量和字段仍遮蔽它。异步函数自 2026-11-22 起通过 `AsyncLocal` 上下文读写同一份槽位 |
| 函数体的名字解析作用域 | ✅ | ✅ | ✅ | 词法作用域：函数体只解析声明处可见的名字，调用者局部变量不可见（解释器 2026-12-13 前会解析到调用者局部 `y`，现与 `-vm` 同报 `NAME_ERROR`；`-il` 在编译期拒绝）；全局变量仍可见，闭包写回与 defer 行为不变 |
| **闭包写回外层局部变量** | ✅ | ✅ | ✅ | 虚拟机自 2026-10-09 起由共享单元（`UpValueCell`）支持；解释器自 2026-10-24 起在“外层帧仍存活”时直接在外层帧上执行闭包，自 2026-12-07 起函数返回后与惰性推导式共享同一捕获帧，写回对后续消费可见；IL 自 2026-11-11~28 起支持局部变量读写、形参捕获、嵌套闭包隔离、循环每轮快照与函数类型参数再捕获；IL（含内存 IL 同函数多闭包新增变量与持久化 DLL 标量/用户类字段捕获）自 2026-12-06 起写回后外层直接读取均可见 |
| 泛型函数 | ✅ | ✅ | ✅ | 三模式均支持省略类型参数、按实参静态类型推断（`second(1, 2.5)` → `double`）；显式类型实参接受容器名与嵌套写法（`id2<list>(xs)`、`id2<array>`、`id2<dict>`，2026-12-13 三模式一致）；VM 的推断来源是字面量、带类型注解的变量/形参/全局变量、函数声明的返回注解（含前向引用）与嵌套泛型调用，取不到静态类型时退回运行期动态特化（`identity(intVal)` 等变量/表达式实参也可直接调用，2026-12-13 补齐）；显式类型实参与形参不匹配三模式 `TYPE_ERROR`（IL 在编译期，2026-12-13）；同名非泛型专用重载按参数静态类型精确匹配优先、未命中回落泛型，三模式一致（VM 于 2026-12-13 补齐） |
| 泛型默认类型 `T <- DefaultType` | ✅ | ✅ | ✅ | 泛型函数与泛型类参数可声明默认类型；显式实参优先，未给足按序补默认并替换前置形参；非尾部默认参数、循环依赖与约束冲突拒绝；推断冲突不得回退默认项（2026-12-23） |
| 泛型约束 | ✅ | ✅ | ✅ | 三模式均支持 `where` / `new()` / `class` / `struct` / 接口 / 交叉类型参数约束及泛型扩展方法约束；无参构造约束只保留 `new()`；继承列表中的接口与基类均满足对应约束 |
| 函数装饰器 | ✅ | ✅ | ✅ | 三模式均支持普通函数与异步函数装饰器（含参数化、堆叠、改变返回类型及读写顶层变量，2026-11-23~28 补齐） |
| 访问修饰符 | ✅ | ✅ | ✅ | `public` / `private` / `static` |

### 7. 类和面向对象

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本类声明 / 字段 / 方法 | ✅ | ✅ | ✅ | 实例字段必须在类体中声明（`x:类型` 或 `x <- 值`）；只在 `init` 里 `this.x <- ...` 时三模式均报 `FIELD_NOT_DECLARED_ERROR`（IL 在编译期，解释器与 VM 在运行期）；`this.staticField` 读写三模式一致 |
| 扩展方法（内置类型 / 用户类） | ✅ | ✅ | ✅ | 用户类 `extension Box { func f(...) }` 三模式均可用（2026-12-13）；类自身同名方法优先于扩展，内置类型（string/int/list）扩展行为不变；扩展注册按执行会话隔离，解释/IL 不再写入进程级注册表（2026-12-18），导入模块声明的扩展仅对入口会话可见 |
| 构造函数 (`init`) | ✅ | ✅ | ✅ | |
| 访问修饰符 | ✅ | ✅ | ✅ | |
| 类继承（冒号列表） | ✅ | ✅ | ✅ | 统一 `class A : Base, I, M`（接口/混入同样用冒号列表，继承列表位于泛型约束之前）；旧 `extends`/`implements`/`with` 继承子句已移除；双基类/重复/未知/不可继承/自继承在解释器于运行期、IL/VM 于编译期报 `TYPE_ERROR` |
| 接口 / 接口实现 | ✅ | ✅ | ✅ | IL 自 2026-11-15 起通过 `MergeMixinMembers` 合并接口默认方法实现，类自身实现优先；仅声明无方法体的接口方法不进入实现类成员表，调用缺失实现三模式 `METHOD_NOT_FOUND_ERROR`（IL 编译期，2026-12-13）；接口 `is`/`as` 三模式一致，`as` 失败返回 null（2026-12-13） |
| Mixin (`mixin` / `:`) | ✅ | ✅ | ✅ | `mixin M : A, B` 冒号列表；三模式均递归合并 mixin（含父 mixin）的字段与方法，且每实例字段初值独立 |
| 泛型类 | ✅ | ✅ | ✅ | 三模式支持显式写 `Box<int>()`（含可空 `T?` 与静态成员）与省略类型参数、按构造函数实参推断（`Box(123)`）；静态成员三模式可用且特化间共享（IL/VM 于 2026-12-13 补齐）；静态方法显式 `Counter<int>.bump()` 与类原名 `Counter.bump()` 两种形态三模式一致，类原名按类型参数全取 `object` 的默认特化解析并与显式特化共享静态存储，形参注解为 `T` 时接受任意实参（2026-12-13 三模式补齐）；约束不接受 `object` 的裸类名调用三模式都报可读错误并要求显式类型实参（IL/VM 在编译期，解释器在运行期）；VM 的省略推断要求实参带静态类型信息（来源同「泛型函数」行）且不支持命名参数；显式类型实参与构造实参不匹配三模式 `TYPE_ERROR`（IL 在编译期，2026-12-13）；**`new` 关键字不存在** |
| `this` / `super` | ✅ | ✅ | ✅ | |
| 枚举 | ✅ | ✅ | ✅ | 含显式值、混合值、成员访问；成员值常量表达式三模式求值；`as string` 取成员名、`ToStr()` 为数值；`switch` 枚举标签、缺失成员 `NAME_ERROR`、跨枚举 `==` false / 排序 `INVALID_OPERATION_ERROR` 三模式一致（2026-12-13；IL 的缺失成员与排序在编译期） |
| 属性（自动/手写访问器/计算、`get/set/init`、`required`） | ✅ | ✅ | ✅ | 自动属性可带初始化器；短体统一用 `->`（`area:int -> w * h`、`get -> ...`、`set -> ...`）；单独短 getter 归并为计算属性；`init` 仅构造与对象初始化器阶段可写，构造失败不遗留可写状态；计算/只读属性写入三模式统一 `FIELD_NOT_DECLARED_ERROR`（2026-12-17 IL 对齐）；继承链上的 `required` 字段在构造后统一校验并可由基类 `init` 赋值满足；IL 对跨类访问私有/受保护属性在编译期拒绝，解释器/VM 在运行期报 `ACCESS_VIOLATION_ERROR`；`record`/`required` 是正式保留关键字（专用 Token，不能作变量、参数、成员或函数名，无转义写法）；`get/set/init/nameof/dsl` 与调用约定保持上下文关键字，`value` 为访问器隐式参数名，`required` 缺失报 `INVALID_OPERATION_ERROR` |
| 类型不变量（`invariant`） | ✅ | ✅ | ✅ | 仅无继承/mixin/接口实现、非泛型、非抽象的普通类；不变量谓词仅可直读本类直接声明的 `private` 非静态 `int`/`bool` 字段，实例方法规约另支持整数算术、`result` 与同步 `ensures` 的 `old(this.field)` 入口快照；默认构造或同步 `init` 正常完成检查一次，实例方法按入口不变量 → `requires` → 方法体 → `ensures` → 出口不变量执行；构造期禁止泄露 `this`/调用实例方法/属性访问器，禁止通过属性 `set`/`init` 修改受约束字段及声明异步/生成器方法；外部直接写受约束字段被拒绝；`INVARIANT_ERROR` 可捕获、不回滚已有写入；互操作与并发不在保证内；record 不变量另见 `record invariant` 行 |
| 对象初始化器 `Type(args) { member <- value }` | ✅ | ✅ | ✅ | 项按书写顺序执行，重复成员解析期错误，setter 抛错终止后续项并触发 `required` 完整校验；独立语句、空初始化器与泛型初始化器三模式均支持（2026-12-17） |
| 记录 `record` | ✅ | ✅ | ✅ | `record Name(fields)` 支持方法、计算属性、泛型身份、按声明身份与字段值相等/哈希、字典键、`with` 浅复制（重复更新解析期错误）、位置解构、`JsonSerialize` / `JsonDeserializeRecord`；记录体存储字段与继承解析期拒绝（2026-12-17）；记录不变量在构造、`with` 复制与反序列化后校验（2026-12-23） |
| 记录不变量（`record invariant`） | ✅ | ✅ | ✅ | 记录主字段声明同形谓词；构造、`with` 复制和 `JsonDeserializeRecord` 对最终记录校验一次，失败抛 `INVARIANT_ERROR` 且原记录及哈希不变；非法/缺失字段沿用 JSON 校验错误（2026-12-23） |
| 可辨识联合 `union` | ✅ | ✅ | ✅ | `union` 为上下文关键字；标签无负载为值、有负载为构造器；合成 `init` 校验封闭标签/负载类型并拒绝重复初始化（未知标签、错误负载、重调 `init` 三端 `TypeError`）；值身份含声明、泛型实参与负载，相等/哈希/字典键按 record 规则；跨模块别名/选择性导入保持名义身份；JSON 新版 `$union/$unionId/$typeArgs/$tag/$payload` 以项目/包命名空间+完整相对路径（或独立绝对定位）区分声明与泛型身份，拒绝错误模板/旧格式/截断或未知身份（报 `INVALID_OPERATION_ERROR` 与迁移提示）；显式包名及相对路径不变时项目整体重定位保持身份，无显式包名的项目与独立脚本保留绝对定位，移动须迁移；VM 字节码 v2.2 持久化 `UnionTypeArguments` 与特化标签字段类型；不支持继承/mixin、空声明、重复标签/尾随逗号/`_`（2026-12-18 R2） |
| 泛型/命名元组与实参展开 | ✅ | ✅ | ✅ | 命名元组名称经赋值、返回、闭包传播并支持成员访问与位置解构；调用实参 `...expr` 位于位置实参尾部（可在命名实参之前），每处只求值一次，支持默认参数、`params` 与命名参数；重复命名绑定 `ARGUMENT_ERROR`（2026-12-17） |

### 8. 异步编程

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `async` / `await` | ✅ | ⚠️ | ✅ | IL 支持顶层、`try`/`catch`/`finally`/`using` 及复合表达式内部 `await`；仅 `catch` 过滤器、`defer`、非异步生成器 `yield` 以及生成器/异步状态机 `finally` 内 `return` 保留编译期拒绝。非 `await` 异步调用即时启动、`await` 无返回值函数得到 `void`（与语言 `null` 不同），三模式一致（2026-12-08）。`await Task.WhenAny(tasks)` 三模式都直接得到首个完成任务的结果值（不是内层 Task，2026-12-13） |
| 异步生成器 | ✅ | ✅ | ✅ | 三模式均支持在异步生成器内混用 `await` 与 `yield`；IL 自 2026-11-28 起将 `yield` 纳入异步状态机实现非阻塞挂起（0 线程占用）；VM 见「已知限制」第 1 条 |
| `async for-in` | ✅ | ✅ | ✅ | 三模式均支持 `async for pattern in ...` 循环模式与守卫，兼容异步流与普通可枚举集合；迭代同步生成器时提前 `break` 三模式都释放枚举器并执行生成器 `finally` |
| 结构化并发 `async scope { ... }` | ✅ | ✅ | ✅ | 仅异步函数内使用；当前块内直接发起的语言异步调用归最近作用域，外部任务/后台线程/`spawn` 不转移归属；正常结束等待全部子任务，外部队列不受影响；失败/主体抛错/取消/提前退出请求兄弟协作取消并等待全部结束；同一任务只登记一次，正常返回保留返回值；单故障传播原错误、多故障 `AggregateError`（主体故障在前，其余按登记顺序）；嵌套由内向外完成（2026-12-23） |
| Task API | ✅ | ✅ | ✅ | 实例方法 `Then` / `Catch` / `Finally` / `ContinueWith` 自 2026-10-10 起三种模式都可用（IL 用原生 `Task` 表示，VM 用 `TaskLangValue`）；静态方法见「已知限制」第 3 条 |
| `Task.WhenAll` 聚合 | ✅ | ✅ | ✅ | 等待全部结束、按输入槽位收集；单失败传播原记录与载荷，多失败抛 `AggregateError`（`Errors` 仅含失败槽位），纯取消保持组合取消并在 `await` 抛 `OperationCancelledError`；重复任务按多个槽位，回调终态一致且只触发一次（2026-12-16） |
| 异步数据流 `ParallelMap` / `Buffer` / `WithCancellation` / `ToListAsync` / `ForEachAsync` | ✅ | ✅ | ✅ | 有界并发与容量背压、有序/无序交付、首故障优先、外部取消、清理错误原样上报；`concurrency`/`capacity` 必须大于 0，回调必须返回任务；构造期校验、创建期零回调。IL/VM 为原生流水线值（VM 的 `async for` 经同步桥接），无解释回退；外部 `CancellationTokenSource` 以资源 id 传入。链式入口 `src.AsAsync()` 支持 `.ParallelMap/.Buffer/.WithCancellation/.ToListAsync/.ForEachAsync`（2026-12-17） |
| `Task.Retry` / `task.WithTimeout` | ✅ | ✅ | ✅ | 工厂重试区分次数耗尽/谓词拒绝（原样业务错误）、取消（`OPERATION_CANCELLED_ERROR`）、谓词异常（`CUSTOM_ERROR`）；超时与业务错误区分（`TIMEOUT_ERROR`），负超时与非法 attempts 报 `ARGUMENT_ERROR`，已完成任务优先交付并观察迟到故障；旧解释器 `task.Retry(n, delay)` 与 `Thread.Retry`/`WithTimeout` 保持兼容（2026-12-17） |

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
| `spawn` | ✅ | ✅ | ✅ | **只创建线程，必须再调用 `Start()` 才会执行**，之后 `Join()` 等待并取回返回值；三种模式一致；对象绑定方法可作入口（`spawn(c.work)`），带额外实参的 `spawn(c.work, 5)` 三模式可用（2026-12-13 IL 补齐） |
| `Lock(value)` 锁定包装器 | ✅ | ✅ | ✅ | 七个成员 `Value` / `Get` / `Set` / `Update` / `Increment` / `Decrement` / `Add` 三模式一致（IL/VM 的 `Update` / `Increment` / `Decrement` 自 2026-12-08 起补齐）；非 `int` 值上增减、`Update` 传非函数抛可捕获的 `TypeError`，锁在异常后保持可用；未知成员：解释器转发内部值，IL 在编译期拒绝（含错误的实参数量），VM 运行期抛 `MethodNotFoundError` |
| `Sleep` / `GetCurrentThreadId` / `GetProcessorCount` | ✅ | ✅ | ✅ | 全局函数形式，无需 `Thread.` 前缀 |
| Thread API（静态类） | ✅ | ✅ | ✅ | 三种模式均支持 `Thread.Sleep`、`Thread.CurrentThread`（属性及无参调用）、`Lock` 共享锁变量及 `spawn` 全局上下文同步 |
| Thread 实例方法 `Then` / `Cancel` / `Retry` / `WithTimeout` | ✅ | ✅ | ✅ | IL 自 2026-10-10 起可用（配合 `spawn`）；虚拟机同日起可用（`VMThreadLangValue` 专属实现）。`Cancel` 是**协作式**的：只对尚未 `Start()` 的线程生效；`Retry` 只能用于 `spawn(...)` 创建的线程 |

### 10. 异常处理

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `try-catch-finally` | ✅ | ✅ | ✅ | `finally` 内允许 `return`/`break`/`continue`：正常完成时生效；异常展开期间只结束 finally 体，原异常优先。优先级为异常 > return > break/continue。IL 自 2026-12-08 起支持；生成器/异步状态机 `finally` 内 `return` 仍在 IL 编译期报错（见第 8 节） |
| `throw` | ✅ | ✅ | ✅ | 默认绑定抛出原值（`null`、集合、字符串等）；语言错误对象 `Message` 为裸消息、`ErrorCode` 为码、`ToStr()`/`PrintLine` 输出裸消息（2026-12-13 三模式统一） |
| 异常类型捕获 / 变量绑定 / 嵌套异常 | ✅ | ✅ | ✅ | 无括号捕获头：`catch`（不绑定变量）、`catch e`、`catch :ZeroDivisionError`、`catch e:ZeroDivisionError`；只写名字始终按绑定处理，与大小写无关；类型匹配按错误类型名与继承链，`catch e:Exception` 兜底非语言异常 |
| 联合捕获 / `where` 过滤 | ✅ | ✅ | ✅ | `catch e:ValueError \| TypeError where cond`、`catch :KeyError \| ValueError` 与 `where 条件` 三模式一致；过滤条件每候选只求值一次，非布尔或过滤抛错按拒绝处理，`await`/`yield` 在过滤条件中仍被拒绝；`_` 已不是捕获头合法写法 |
| `try` / `else` 成功分支 | ✅ | ✅ | ✅ | 至少一个 `catch`、至多一个 `else` 且位于所有 `catch` 之后；仅 `try` 正常完成时进入 `else`，被捕获、未匹配、`return`/`break` 均不进入；三模式一致（2026-12-16） |
| 裸 `throw` 重抛 | ✅ | ✅ | ✅ | 仅在 `catch` 体内有效，重抛当前处理器记录；嵌套函数/lambda、`finally`、普通 `try` 体内的裸 `throw` 在解析期报错；重抛保留原始行、帧、备注与 RequestId（2026-12-16） |
| `throw ... from ...` | ✅ | ✅ | ✅ | `from` 左侧先于右侧求值；显式原因进入 `Cause`，`from null` 表示不关联；左侧失败或右侧失败均不产生部分链；隐式上下文进入 `Context`（2026-12-16） |
| `throw` 表达式 | ✅ | ✅ | ✅ | 仅限 `??` 末项、三元分支、`switch` 结果位；只支持 `from`（`where` 仅用于 catch 过滤），IL 汇合点与 VM 调用方操作数栈三模式一致（2026-12-16） |
| 错误对象构造与成员 | ✅ | ✅ | ✅ | 内置错误按 `message`/`errorCode`（`HttpError` 另含 `statusCode`）构造；`Message`/`ErrorCode`/`Value`/`Type`/`Data`/`Position`/`Line`/`Notes`/`AddNote`/`Format`/`ToDict` 等三模式一致；`Frames` 在解释/IL 返回调用帧；VM 仅同函数直接抛出时返回当前帧（1 帧），跨函数传播时为空列表（既有边界）；`Exception.Wrap` 包装任意动态值（2026-12-16） |
| `AggregateError` | ✅ | ✅ | ✅ | `errors` 须为非空可索引列表/数组，`Errors`/`Count`/`Flatten()` 三模式一致；捕获层次为 `AggregateError` → `Exception`，不匹配 `RuntimeError`，不可作继承父类（2026-12-16） |
| `ArgumentError` 参数检查 | ✅ | ✅ | ✅ | `ThrowIfNull`/`ThrowIfEmpty`/`ThrowIfNegative`/`ThrowIfOutOfRange` 三模式可用；失败为 `ARGUMENT_ERROR`，类型不符为 `TYPE_ERROR`，位置为调用点，惰性序列不枚举（2026-12-16） |
| 业务异常类 | ✅ | ✅ | ✅ | `class X : RuntimeError` 等可直接继承内置错误；默认构造透传、父类捕获、字段与错误码三模式一致（2026-12-16）。两个模块分别声明同名业务异常类并通过模块别名 `import ... as` 导入时，三模式各自保持模块身份、交叉传递不会误捕获；已知限制（先于本方案存在，未修）：选择性别名导入 `import { SameError as EA }` 两个模块的同名类时，解释器在加载第二模块报 `DUPLICATE_NAME_ERROR`（IL/VM 允许并按别名区分）；选择性导入后未导入的原类名在 `catch` 中解释器仍可命中，IL/VM 落到 `Exception` 兜底 |

### 11. 模块系统

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `import` 简单导入 | ✅ | ✅ | ✅ | 2026-11-28 起三模式已打通 `Math`/`Regex`/`Crypto`/`Csv`/`Time`/`Vector`/`Net` 等标准库导入、函数体内调用、命名参数及原生静态类导出（含 VM 字节码往返） |
| 命名导入 / 别名导入 / 通配符导入 | ✅ | ✅ | ✅ | 三模式均支持别名导入、选择性导入与模块作用域隔离（2026-11-28 补齐）；同名符号按「后导入覆盖先导入」，选择性别名按各模块自身导出绑定（2026-12-13） |
| 模块注册表 / 加载器 | ✅ | ✅ | ✅ | `ModuleRegistry` / `ModuleLoader` |
| GUI 桌面 UI（`import "Gui"`） | ✅ | ✅ | ✅ | 解释（`-f`）、IL（`-il`/`-c`）与 VM（`-vm` 及字节码往返）均支持，各模式在当前后端同步执行回调且不回退解释器；无桌面环境可构建视图与操作状态，仅 `Gui.Run` 需要桌面 GUI 组件；独立持久化 IL 发行物与 Windows/Linux 真窗待另行验收（2026-12-15 实测） |
| 官方按需源码模块（`import "Scope"`） | ✅ | ✅ | ✅ | 官方模块目录注册的语言源码模块，导入后在当前执行会话作用域注册 `object` 的 `Let`/`Also` 扩展方法；未导入会话不可见；三模式按需导入行为一致（2026-12-18） |

### 12. 外部互操作

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 原生 C 库（`extern "dll" func`） | ✅ | ✅ | ✅ | 三模式均支持 P/Invoke、调用约定、批量/单函数导入与别名；原生符号在**首次调用时**解析（只声明不调用不报错），缺库/库格式错误报可捕获的 `IO_ERROR`、缺符号报可捕获的 `METHOD_NOT_FOUND_ERROR`（2026-12-13 起三模式一致） |
| 托管 C# DLL（`extern "C#:..."` / `dotnetdll:`） | ✅ | ✅ | ✅ | 三模式统一经 `CSharpDllProvider.ParseSource` 与 `AssemblyTypeCache` 解析加载静态方法 |
| 托管库导入（`extern "Old8LangLib" ...`） | ✅ | ✅ | ✅ | 三模式均支持单方法、选择性 `{ M1, M2 }` 与批量 `*` 导入 |
| `extern` 动态脚本运行时（Python / JavaScript） | ✅ | ❌ | ⚠️ | IL 明确拒绝（`SupportsCompilation == false`）；VM 经 `ExternFunctionWrapper` 通过 PythonNet / Jint 运行期桥接（依赖宿主机运行时环境） |
| Extern 函数包装 | ✅ | ✅ | ✅ | `ExternFunctionWrapper` |

### 13. 预编译指令

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `#define` / `#undef` | ✅ | ✅ | ✅ | |
| `#if` / `#elif` / `#else` / `#endif` | ✅ | ✅ | ✅ | |
| 条件表达式 (`&&` `\|\|` `!`) | ✅ | ✅ | ✅ | 仅用于预处理器指令，普通表达式使用 `and`/`or`/`not` |
| 命令行 `-D` 参数 | ✅ | ✅ | ✅ | **必须写在文件名之后**：`-f file.old8 -D SYMBOL` |

### 14. 内置函数

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `Print` / `PrintLine` | ✅ | ✅ | ✅ | 2026-10-10 起虚拟机直接打印集合与 `.ToStr()` 一致（`[1, 2, 3]` / `{"a": 1}` / `(1, 2, 3)`） |
| `ReadLine` | ✅ | ✅ | ✅ | |
| `ToStr` / `ToInt` / `ToDouble` / `ToBool` | ✅ | ✅ | ✅ | |
| 集合方法（`Add` `Remove` `Count` 等） | ✅ | ✅ | ✅ | 元组 `.Count()` 自 2026-10-10 起可用 |
| 字符串方法（`Length` `ToUpper` `Split` 等） | ✅ | ✅ | ✅ | |
| 字符串安全转换与文本方法（`ToIntOrNull`/`ToDoubleOrNull`/`ToBoolOrNull`/`TryTo*`、`IsBlank`/`EqualsIgnoreCase`/`ContainsIgnoreCase`/`RemovePrefix`/`RemoveSuffix`/`SubstringBefore`/`SubstringAfter`/`Lines`/`Indent`/`Truncate`）与全局 `IsNullOrEmpty`/`IsNullOrWhiteSpace` | ✅ | ✅ | ✅ | 安全转换固定文化、失败返回 null/元组不抛错；空分隔符、负缩进、负截断报 `ARGUMENT_ERROR`；文本操作保持字面反斜杠（2026-12-17） |
| 字典安全读写（`GetOrNull`/`TryGetValue`/`TryAdd`/`TryRemove`/`GetOrAdd`） | ✅ | ✅ | ✅ | 缺失键返回 null/false；`TryAdd` 不覆盖已存在键（含值为 null）；`GetOrAdd` 工厂零参仅在缺失时调用一次，异常不插入，重入保留先写入值；旧 `TryGet`/`GetOrElse` 双参立即求值兼容（2026-12-17） |
| `JsonSerialize` / `json` | ✅ | ✅ | ✅ | 三模式均支持类实例字段、嵌套字典、列表、数组和标量；`JsonDeserialize("{}")` 三模式 `Count=0`（2026-12-13） |
| 反射函数与 `TypeLangValue` 实例方法 | ✅ | ✅ | ✅ | 虚拟机下 9 个类型值方法自 2026-10-10 起可用；IL 的 `CreateInstance` / `GetField` / `SetField` / `InvokeMethod` 自 2026-11-15 起对原生对象可用；`TypeOf` / `GetType` 见 [API_REFERENCE.md](./API_REFERENCE.md#24-反射) |
| 惰性序列函数 `Where` / `Select` / `SelectMany` / `Take` / `Skip` / `ToList` / `Any` / `Fold` / `ForEach` | ✅ | ✅ | ✅ | 返回惰性序列或立即消费；回调按需执行、单次来源语义与圆括号惰性推导式一致；`Take`/`Skip` 负数在调用时报 `ARGUMENT_ERROR`；链式入口 `src.AsLazy()`（列表/数组/范围/同步生成器，幂等）及其同名实例方法三模式一致（2026-12-17） |
| 惰性序列扩展（`.DistinctBy` / `.MinBy` / `.MaxBy` / `.OrderBy[Descending]` / `.ThenBy[Descending]` / `.CountBy` / `.ToDictionary` / `.ToLookup` / `.WhereNotNull` / `.SelectNotNull` / `.Sum(selector?)` / `.OfType<T>()` / `.Random` / `.Shuffle`） | ✅ | ✅ | ✅ | 仅提供惰性序列链式实例方法（经 `.AsLazy()` 进入），不提供同名全局函数；排序键每个元素每级只计算一次且稳定；`Take(0)` 不消费上游；空源查询返回空结果/`0`；`ToDictionary` 重复键报 `INVALID_OPERATION_ERROR`；`ToLookup` 返回 `Dictionary<K, List<V>>`；`Random`/`Shuffle` 受控随机源可隔离（2026-12-17） |
| `DateTime` / `TimeSpan` 值与 `Time` 适配 | ✅ | ✅ | ✅ | `DateTime.Parse/TryParse` 需明确偏移或 `"utc"`/`"local"` 模式，缺失报 `ARGUMENT_ERROR`；固定时钟 `SetClock`/`ClearClock` 按执行上下文隔离，`Today` 取固定时钟自身偏移日期；`UnixTimeMilliseconds` 与 `Ticks` 保持双精度不截断，时长除零报 `ZERO_DIVISION_ERROR`；月末钳制、UTC 比较、负时长 `Duration`；`Time.FormatOffset`/`ConvertTimeBetweenZones` 支持 `DateTime` 值，旧字符串 API 保持不变（2026-12-17） |
| 异步序列链式入口 `AsAsync` | ✅ | ✅ | ✅ | 同步/异步序列可 `.AsAsync()` 后链式调用 `ParallelMap`/`Buffer`/`WithCancellation`/`ToListAsync`/`ForEachAsync`；旧全局函数保留（2026-12-17） |
| 列表容量函数 `ListWithCapacity` / `ListWithCapacityHint` | ✅ | ✅ | ✅ | `ListWithCapacity(n)` 立即预留、不缩容；`ListWithCapacityHint(expected, min: 4)` 空列表零元素数组、首次按 `min`、渐进增长；负数/非整数报 `ARGUMENT_ERROR`；命名参数在 IL/VM 经原生重排分发 |
| `Result<T, E>` 值组合与捕获（`Result.Capture` / 全局 `CaptureAsync`） | ✅ | ✅ | ✅ | `Ok/Err`、成功 `null`、`GetOrNull/GetOrDefault/GetOrElse/GetOrThrow/Map/FlatMap/OnSuccess/OnFailure` 单次回调与异常传播三模式一致；`Map` 成功保留 `Result<any, E>` 身份与 E，`FlatMap` 校验同一声明身份与兼容 E（相等或任一侧 `any`/`object` 动态边界），不兼容/非 Result 三端 `TypeError`，Err 原对象透传；`Capture`/`CaptureAsync` 仅转换可恢复语言错误，取消（含真实 `CancellationTokenSource` 令牌取消经 `Task.Retry` 收敛的 `OperationCancelledError`）、`OutOfMemoryError`/`RecursionError`/`StackOverflowError`/`InternalError` 与宿主退出（`SystemExit`/`ProcessExit`）继续抛出；`CaptureAsync` 为全局异步入口（类内不支持 async 方法，无 `Result.CaptureAsync` 静态别名），可按函数值引用/高阶传递/直接调用，顶层同名声明优先且模块隔离（2026-12-18 R2） |
| 不可变集合（`ToImmutableList` / `ToImmutableDictionary`） | ✅ | ✅ | ✅ | 冻结快照与源容器解耦，`Add`/`SetItem`/`Remove` 返回新快照且旧快照不变；元素浅共享；破坏性 API（`Clear`/`Insert`/`Pop`/`RemoveAt`/`Update`/`AddList`/`TryAdd`/`TryRemove`/`GetOrAdd` 等）三模式统一抛 `InvalidOperationError`；列表 `SetItem` 越界 `IndexError`；`Add(null)` 与对象元素在 VM 保持原值而非转字符串；`ToList`/`ToDict`/`Clone`/`ToMutableCopy` 产生独立可变容器；采用复制基线更新（2026-12-18） |
| 作用域扩展 `Let`/`Also`（`import "Scope"` 或用户扩展模块） | ✅ | ✅ | ✅ | 显式回调、`Let` 返回回调结果、`Also` 保持接收者身份、回调只执行一次、`null` 经 `?.` 短路且不调用回调、对象自有成员优先、回调为异步函数时不隐式等待；未导入会话三模式均不可见；`Apply`/`Run` 按计划暂缓（2026-12-18） |

### 15. 类型系统

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 动态类型 / 类型注解 / 类型推断 | ✅ | ✅ | ✅ | IL 模式的简单参数/返回值可由推断补全（默认启用），复杂场景仍建议显式注解。函数体内对带注解局部变量的中间赋值：解释器与虚拟机做声明类型校验（2026-12-06 起解释器补齐），IL 对已注解局部变量的后续赋值不做同等校验 |
| 透明/字面量/精化/强类型别名（`type` / `distinct`） | ✅ | ✅ | ✅ | 模块级声明；透明别名展开同义且不创建构造器/新身份/重载；字面量类型限定精确标量联合并参与 `switch` 穷尽；精化类型底层仅 `int`/`bool`，谓词仅允许受限标量比较/布尔与 `value`；`distinct` 保留模块声明身份与不可变底层值、仅成员 `Value` 可读，跨模块重命名导入保持身份；循环/冲突诊断在绑定期；同名跨模块别名以内部限定键隔离（2026-12-23） |
| 函数类型注解 | ✅ | ✅ | ✅ | 支持 `(T1, T2) -> R`、可空函数类型 `((T) -> R)?`、`async (T) -> R` 与命名函数类型别名；函数类型别名/形参按签名兼容检查，动态回调实参与返回值按声明签名校验 |
| 类型收窄 | ✅ | ✅ | ✅ | 基于稳定绑定、`is`/`is not`/`!(is)`、分支与入口/赋值证据；赋值回 null、可能写回调用、全局变量不缓存证据，catch 入口与不变量边界清除旧证据；仅改善静态诊断/补全，不删除运行期检查 |
| 泛型集合 / 泛型函数 | ✅ | ✅ | ✅ | 三模式均支持泛型集合与泛型函数；泛型函数的类型参数可省略，按实参推断（VM 的推断来源与边界见「泛型函数」行） |
| 泛型类 | ✅ | ✅ | ✅ | 三模式均支持显式与省略类型参数的泛型类；省略时按构造函数实参推断 |
| 可空类型 / 联合类型 / 交叉类型 | ✅ | ✅ | ✅ | `A | B` 为匿名联合注解（与命名 `union` 声明独立）；可空联合按成员可空性校验 |
| union 静态穷尽与不可达 | ✅ | ✅ | ✅ | Strict/Checked 对 `switch`/`match` 的 union 标签分支报告缺失标签 `O8-EXH-001` 与同标签不可达 `O8-UNR-001`；可空 union 需覆盖 `null`；带守卫/部分负载分支不计覆盖，随后的同标签分支仍报不可达；Dynamic 保持默认不阻止运行（2026-12-18） |
| 类型转换 (`as`) | ✅ | ✅ | ✅ | |

### 16. 其他特性

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| LINQ 查询 | ✅ | ✅ | ✅ | |
| 断言 API（`Assert`） | ✅ | ✅ | ✅ | 24 个静态方法（`Assert.Equal` 等）三模式可用，失败均可被 `try/catch` 捕获；捕获值三模式均为 `AssertionError`（IL 自 2026-12-13 起绑定语言错误对象，`Message`/`ErrorCode`/`typeof` 与解释器/VM 一致）。全局 `Assert(actual, expected)` 在三种模式下都执行检查，失败抛 `AssertionError`，通过返回 `true`。 |
| 测试运行器（`TestRunner`） | ✅ | ✅ | ✅ | 用例函数可为异步函数或返回任务的函数，任务结束后才判定结果；`Describe` 只接受同步函数，否则报 `ARGUMENT_ERROR`；`Assert.Throws`/`NotThrows` 同样等待任务（2026-12-23） |
| 字节码序列化 | ❌ | ❌ | ✅ | `BytecodeFile` / `ConstantPool`；`-compile` 产出、`-execute` 载入，有 CLI 与测试覆盖 |
| 调试器 | ✅ | ❌ | ✅ | 解释器侧提供 `debug-start <文件>` 交互调试；虚拟机侧自 2026-11-27 起提供 `Old8Lang.App --dap`（`VmDapServer`）标准 DAP 调试与 VS Code 集成 |
| 性能分析器 | ✅ | ✅ | ✅ | 解释器侧 `ProfilerManager`（`profile start/stop`）；IL 用 `-il --perf`（`IlFunctionProfiler`，含函数耗时与分配）；VM 用 `-vm --profile` / `--perf`（`VMProfiler`） |
| 反汇编器 | ❌ | ✅ | ✅ | IL 用 `-il --disasm`（`IlDisassembler`）；VM 用 `-vm --disasm`（字节码 `Disassembler`）；解释器不产出指令序列 |
| WebAPI 服务端 (`Net.WebApiServer`) | ✅ | ✅ | ✅ | 三模式均支持同步语言回调（解释器、IL/`-c`、虚拟机，2026-12-14 实测）：支持精确路径 `GET`/`POST`、`request.Json()`、JSON/文本/204 响应、400/404/405/413/415/500/503 错误语义、单进程拥有者线程串行回调与优雅停机 |

---

## 已知限制

### 函数规约与类型不变量边界（2026-12-21）

- **函数规约支持形态**：仅显式 `func`、同步、块体、无装饰器/泛型/`params`/弃元形参的顶层具名函数或普通类实例方法（静态方法拒绝）；返回类型须显式 `:int`/`:bool`，构造函数 `init` 可省略返回类型且没有 `result`。嵌套函数、表达式体、旧式 `-> 类型`、接口方法、`extern`、异步与生成器组合明确报不支持。
- **谓词受限**：允许 `int`/`bool` 字面量（含负整数字面量）、形参、`ensures` 中的 `result`、括号、`!`/`not`、短路 `&&`/`and` 与 `||`/`or`、同型 `==`/`!=`、整数 `>`/`<`/`>=`/`<=`，以及整数 `+`/`-`/`*` 与一元负号；类实例方法子句另可直读本类直接声明的 `private` 非静态标量字段，并在同步 `ensures` 中使用 `old(this.field)` 入口快照。禁止函数调用、属性 getter、索引、赋值、lambda、全局/闭包读取；谓词必须严格为 `bool`。声明绑定失败在 `dynamic`/`checked`/`strict` 所有级别均拒绝（`O8-CONTRACT-003`）。
- **静态判定边界**：仅对同文件、目标唯一的直接调用代入已知字面量、默认值、局部已知标量（含简单算术）检查 `requires`；会被循环、异常路径、嵌套闭包或其他函数改写的变量按未知处理，已知不可达的分支不报告；对无分支/返回区间与受限谓词检查 `ensures`（含 `result` 与入口快照），循环与类/记录不变量按各自声明期规则执行；`checked` 报告警告，`strict` 在执行前拒绝，未知保持运行时检查。跨模块推断、一般终止性证明与任意定理证明未实现；静态已满足的调用仍保留运行时检查。
- **类型不变量边界**：普通类不变量仅适用于无继承/mixin/接口实现、非泛型、非抽象的类，字段须为本类直接声明的 `private` 非静态 `int`/`bool` 字段；派生自带不变量的类、属性访问器写受约束字段、构造期泄露 `this`/调用实例方法、异步/生成器方法均拒绝；record 不变量在构造、`with` 与反序列化后按记录自身规则校验。不变量失败不回滚已有字段写入；直接字段读取不触发检查；解释器/VM 的等待仍受各自 worker 线程模型限制，外部互操作、并发可见性与跨线程时序不在保证范围。
- **存储格式**：虚拟机字节码版本升至 2.3 以持久化函数规约、所属类不变量与类声明不变量；重载后继续检查并保留源码位置，旧版本加载器按既有策略拒绝较新版本字节码。

### 候选语言扩展（01–17）边界（2026-12-23）

- **类型别名与跨模块**：模块内别名按声明位置生成内部限定键；`from ... as` 重命名导入保持原声明身份，平铺导入遇到不同声明同名别名报绑定冲突；精化谓词首版仅支持受限标量表达式；强类型别名仅不可变标量。
- **Result 后缀传播**：仅同步、显式返回内置 `Result<T,E>` 的普通函数/方法，目标限当前函数单个局部变量；表达式必须是赋值右端末尾 `?`；不支持异步/生成器、lambda、类构造器、字段/索引/解构/全局目标，非内置 Result 或用户同名 union 拒绝。
- **`await using` 清理等待模型**：三模式均在正常、异常、取消和提前退出路径等待 `DisposeAsync()` 恰好一次并支持双故障聚合；**解释器与 VM 当前仍沿用各自异步 worker 线程模型，通过工作线程同步等待释放任务，不是无阻塞状态机挂起/恢复**；IL 路径为原生异步状态机。取消与清理同时失败时保留取消错误与清理失败（各模式错误文案已统一）。
- **`async scope`**：只跟踪当前块内直接发起的语言异步调用；外部已有任务、原生线程、`spawn` 不自动归属；块内首次声明的变量仅块内可见；不响应协作取消的任务无法强制终止，不得声称已退出。
- **VM/IL 产物别名表快照**：VM 2.3 字节码可选尾部段在无别名时保持既有布局，有别名时快照声明并在执行前恢复；IL 生成入口内嵌别名描述登记，支持独立进程重新加载；复杂未满足受限谓词的别名仍按绑定期诊断拒绝。
- **LSP/静态证据**：上下文关键字高亮/补全覆盖循环与记录 `invariant`、别名精化 `value`、`old`（仅同步类方法 `ensures`）、`scope`/`comptime`；类型别名符号映射为 Document/Workspace/Completion 的 TypeAlias/Struct/Class；仅静态分析可判定时报告确定性违反，未知保持运行期检查。

### 第四阶段边界（2026-12-18）

- **`await using`**：三模式均支持；解释器与 VM 的清理等待沿用各自异步 worker 线程模型（以同步等待实现，不支持无阻塞挂起），IL 为原生异步状态机；取消与清理失败聚合见上一节。
- **扩展方法按会话隔离**：解释器与 IL 的脚本/模块扩展声明写入会话级作用域（`VariateManager.Extensions`），不再写入进程级实例方法注册表；导入模块的扩展对入口会话可见，同进程未导入脚本不可见；VM 继续使用每实例私有扩展表。官方按需入口为 `import "Scope"`。
- **不可变集合复制基线**：当前采用完整复制更新（未做结构共享优化），分配与查询成本高于复制基线与原生数组/字典；元素为浅共享，不保证跨线程修改元素安全。
- **LSP union 接入**：已接入 `union` 语境高亮、顶层补全、类型成员标签补全与声明/引用重命名；实际桌面 IDE / VS Code 扩展宿主窗口 UI 未在本阶段实机验证。
- **后缀 `?` Result 传播**：三模式已支持同步 `Result<T, E>` 函数/方法赋值右端传播；`??<-`、`??`、`?.`、`?[`、类型 `T?`、三元与换行解析矩阵保持兼容。
- **受保护示例**：`Docs/examples/*` 中存在旧复合赋值拼写（受用户保护未修改），属于已知真实冲突，按用户要求测试重写工具跳过保护文件。

### GUI 桌面模块（三模式支持与平台/分发边界，2026-12-15 实测）

- `import "Gui"` 在解释模式（`-f`）、IL 模式（`-il` / `-c`）与 VM 模式（`-vm` 及字节码 `.o8c` 序列化往返）下均可用。三个后端各自通过同步原生调用上下文执行 `Body` 与按钮回调，不会静默回退到解释器。
- 只有 `Gui.Run` 会打开窗口，且需要带 GUI 组件的桌面环境；普通脚本、模板列举、模板帮助与纯逻辑测试不初始化图形平台。命令行发行版内置 Avalonia 桌面适配器；缺少适配器的宿主调用 `Gui.Run` 会报明确错误（`未注册 Gui 桌面适配器`）。
- 单窗口、单次运行：`Gui.Run` 在 GUI 主线程进入同步事件循环，脚本回调与 UI 在同一线程串行执行；禁止嵌套调用、同一进程第二次运行、已有桌面事件循环时调用，以及异步 `Body` / 异步按钮回调。
- 渲染期间禁止创建或写入 `Gui.State`；GUI 主线程之外禁止写状态或直接派发事件（后台写状态会失败并关闭会话，后台派发事件被拒绝且不执行回调）。长回调会阻塞 UI。回调或渲染错误停止后续事件、关闭窗口并在 `Gui.Run` 边界用原异常信息重新抛出；已关闭会话忽略旧回调。
- 状态写入驱动整棵 `Body` 重新计算并合并同事件内的多次写入；字符串输入只在实际文本变化时写回绑定；键重复在同级刷新更新前报错。
- 独立持久化 IL 发行物（`PersistedIlCompiler`）与 Windows / Linux 真实桌面窗口尚未完成独立验收，暂不声明支持。macOS 真窗自动化测试已参数化覆盖 `-f` / `-il` / `-c` / `-vm`，需在授予系统辅助功能权限的交互桌面会话中执行。

### 三种模式跨模式语义核对表（2026-11-28 校正）

本表保留**仍存在的 2 项后端本质既定差异**（前 2 项）以及近期已逐项统一并有回归覆盖的跨模式行为：

| 场景 | 解释器 | IL | 虚拟机 | 说明 |
|------|--------|-----|--------|------|
| 32 位 `int` 溢出（`2147483647 + 2147483646`） | 提升为 `double`（`4294967293`） | 32 位 `unchecked` 回绕（`-3`） | 64 位整数 `Int64`（`4294967293`） | **既定差异**：IL 刻意保持 `int` 静态映射 CLR `Int32` 以保性能；VM 不提升为 `double` 而以 64 位整数保留（`TypeOf` 为 `Int64`）；超范围计算请使用 `double` 字面量 |
| 私有成员访问 / 未声明变量 / 未声明字段 / 未知方法 | 运行期报错 | 编译期报错 | 运行期报错 || 函数实参数量不匹配（过多/过少） | 运行期 `ARGUMENT_ERROR` | 编译期 `ARGUMENT_ERROR` | 运行期 `ARGUMENT_ERROR` | **既定差异**：IL 在发射调用前做静态数量检查；三端错误类别一致，仅阶段不同（2026-12-12 实测） |
 **既定差异**：2026-11-23 起 VM 补齐私有字段访问控制（`ACCESS_VIOLATION_ERROR`），2026-11-28 起三模式统一未声明字段报 `FIELD_NOT_DECLARED_ERROR`；编译期 vs 运行期阶段差异属后端模型本身 |
| `super` 缺失目标（`super.init()` / `super.foo()` 在父类链找不到） | 运行期 `METHOD_NOT_FOUND_ERROR` | 运行期 `METHOD_NOT_FOUND_ERROR` | 运行期 `METHOD_NOT_FOUND_ERROR` | 2026-12-13 批次 45 起三模式均为运行期可捕获错误，错误码、消息与调用点行号一致（IL 原先编译期 `INVALID_OPERATION_ERROR`） |
| `super` 目标存在但实参不匹配 | 运行期 `ARGUMENT_ERROR` | 运行期 `ARGUMENT_ERROR` | 运行期 `ARGUMENT_ERROR` | 2026-12-13 批次 46 起与「名字不存在」分开（后者仍 `METHOD_NOT_FOUND_ERROR`）；IL 原先统一报 `METHOD_NOT_FOUND_ERROR` |
| 无父类类里使用 `super` | 运行期 `INVALID_OPERATION_ERROR` | 运行期 `INVALID_OPERATION_ERROR` | 运行期 `INVALID_OPERATION_ERROR` | 2026-12-13 批次 46 起消息统一 `类 'X' 没有父类`（`X` 为方法声明类）；原 IL/VM 分别为 `METHOD_NOT_FOUND_ERROR`/`TYPE_ERROR` |
| `(-1.0).Sqrt()` 与 `number.Sqrt()` | ✅（负数抛错） | ✅（负数抛错） | ✅（负数抛错） | 2026-11-28 统一：三模式均支持 `int`/`double` 实例 `.Sqrt()`，有效值返回 `double`，负数统一抛「平方根函数的参数必须是非负数」 |
| `obj + 1`（`obj` 静态类型 `object`，运行期是 `double`） | ✅ | ✅ | ✅ | 2026-11-28 起 IL 六种算术运算均走 `IlDynamicArithmetic` 并在写回已定型变量时做动态转换 |
| 数组 / 列表 `+` 拼接 | ✅ | ✅ | ✅ | 2026-11-15 统一：同类型按顺序拼接；数组 + 列表混合一致报错 |
| 集合的 `.Length` 属性（无括号） | ✅ | ✅ | ✅ | 2026-11-15 统一：数组/列表/字符串/字典均支持，等价 `len(x)`；字典键名 `"Length"` 用 `d["Length"]` |
| `PrintLine(null)`、`null.ToStr()` 与字符串拼接显示 | `null` / `xtrue` / `x[1, 2]` | `null` / `xtrue` / `x[1, 2]` | `null` / `xtrue` / `x[1, 2]` | 2026-11-15 统一为小写 `null` 与语言显示规则；类型名仍是 `Null` |
| 字典缺失键 `d["missing"]` | `KEY_ERROR` | `KEY_ERROR` | `KEY_ERROR` | 2026-11-15 统一；安全访问用 `GetOrElse` / `TryGet` |
| `int?` / `string?` 联合类型的返回值 | ✅ | ✅ | ✅ | 2026-11-15 起 IL 用 `object` 承载并在返回路径做校验转换 |
| 集合注解的元素类型不匹配（`list<int> <- {1, "x"}`） | ❌ 运行期 `TYPE_ERROR` | ❌ 编译期报错 | ❌ 运行期 `TYPE_ERROR` | 2026-11-28 统一拒绝不匹配元素（含嵌套集合）；VM 在注解赋值点运行期报结构化错误（2026-12-12 实测） |
| `try { } catch e { x <- e }` 之后读 `x` | 保持原值 | 保持原值 | 保持原值 | 2026-11-28 起 IL 覆盖值类型与引用类型局部变量 |
| 线程内 `throw` 后 `Join()` | 保留原始语言错误 | 保留原始语言错误 | 保留原始语言错误 | 2026-11-28 统一：`catch e` 均获得原始抛出的错误消息 |
| LINQ `join` 内层变量与 `join ... into g` 分组延续 | ✅ | ✅ | ✅ | 2026-11-23~28 统一：支持多段 `join`/`let`/`orderby`/`group by`/`into`（165/165 全通过） |
| 类字段可变集合初值（如 `public items <- {1, 2}`） | 每实例独立 | 每实例独立 | 每实例独立 | 2026-11-28 统一：VM 实例化时深拷贝常量池集合初值，修改互不影响 |
| `type(枚举值)` / `TypeOf(枚举值)` 与内建类型名 | `Int` | `Int` | `Int` | 2026-11-28 统一返回语言类型名（`Int`/`Double`/`String`/`List`/`Array`/`Dictionary`/`Null` 等） |

### 扩展库宿主专用入口（2026-12-13）

`Database` / `Serialization` / `MachineLearning` 三个扩展库经宿主反射绑定，三种模式行为一致。
下列入口需要宿主 CLR 实参，语言侧**无法构造**，调用会得到可被 `try/catch` 捕获的
`ARGUMENT_ERROR`（消息注明「仅供宿主 C# 调用」）：

| 模块 | 宿主专用入口 | 原因 |
|------|--------------|------|
| `Database` | `Insert` / `Update` / `Delete(entity)`、`QueryAll` / `QueryById(entityType)` | entity 必须是带 `[Table]` / `[Key]` 标注的宿主 CLR 类实例，entityType 必须是 `System.Type`；语言侧的字典/列表/类实例与类型名都不是 CLR 实体（IL 动态生成的模式类也没有属性），无法参与 ORM 映射 |
| `Serialization` | `MsgPackDeserialize` / `MsgPackDeserializeFromFile` / `ProtobufDeserialize` / `ProtobufDeserializeFromFile` 的 `targetType` | 需要宿主 `System.Type`；语言侧 `GetType("X")` 交给宿主时只是类型名字符串，Protobuf 还要求 protoc 生成的 `IMessage` 类型 |
| `MachineLearning` | 无 | 2026-12-13 起「加载 → 拆分 → 训练 → 评估 → 保存 → 加载」全链路可由语言调用 |

`MachineLearning` 的补充约定：二分类训练器在绑定层把标签列规范化为 Boolean（数值非零即真、
文本按 `"true"`/`"false"`），CSV 的 `Single` 0/1 标签可直接训练；所有训练方法返回不透明的
`MlModelHandle`（不再按 `TransformerChain` 的集合语义展开成列表），语言侧只能观察类型名或把它
传回 Evaluate / SaveModel。

`Database.ExecuteQuery` 返回的行是 Dapper 的 `DapperRow`（只显式实现 `IDictionary<string, object>`）；
运行时自 2026-12-13 起按条目枚举转换为语言字典（只读泛型字典 `IReadOnlyDictionary<,>` 同样可转换），
`rows[0]["Name"]` 可直接取值，三种模式一致。

### 原文嵌入 DSL（2026-12-13）

- 插件只在 `o8package.json` 的 `old8lang.plugins` 中显式启用，版本取自同文件 `References`；
  只读取已还原的包（项目 `packages/` 与 `~/.old8lang/packages/`），运行时不自动安装或联网。
- `-s` 不加载、不校验、不实例化插件；没有启用插件时求值期报 `DSL_PLUGIN_NOT_FOUND`，
  不会退回解释器或其他进程级注册。
- `-il`、`-vm`、`-compile` + `-execute` 均在全新进程按项目配置解析插件；VM 字节码序列化后
  仍可重载执行，不依赖编译进程对象。
- `build-dll` 生成的可执行产物会嵌入插件包依赖，并在新进程启动时按本机已还原包解析插件；
  产物运行不读取 `o8package.json`，缺少包时以「DSL 插件配置无效」退出。插件工厂实现
  `IDslPluginModuleProvider` 时，其导出模块随插件自动装配，三种模式与产物行为一致。
- 插件包目录中的普通依赖 DLL 由宿主按包目录解析（契约程序集仍用宿主身份）；
  `libs/Old8Lang.SonqelraDsl` 已按此形态在解释、IL、虚拟机三模式与 `-compile`/`-execute`
  下实测：摘要与导出目录语义一致，Sonqelra 诊断映射回宿主源位置（2026-12-14）。

### 三种模式共同

1. **`new` 关键字不存在**：类实例化直接写 `ClassName()` 或 `Box<int>()`。
2. **`spawn` 必须配合 `Start()`**：只创建不启动时线程函数不会执行，未启动就 `Join()` 报 `Thread has not been started`。
3. **变量声明用 `<-`**，函数关键字是 `func`（不是 `function`），注释用 `//`（不是 `#`）；`function` 仍可作为类型名与普通标识符，类成员处误写会在解析期提示改用 `func`。

### 解释器模式

1. 性能低于 IL 模式与虚拟机模式，缺少编译时优化。

### IL 模式

> 2026-12-22 起 `-il` / `-c` 与 `build-dll` 的唯一引擎为 Roslyn C# 14 转译后端（`IlEngineKind.RoslynCSharp`）；旧手写 `ILGenerator.Emit` 管线与 `--il-engine legacy` 已退役，`--il-engine` 仅保留 `roslyn` 兼容取值。`--dump-csharp` / `--emit-csharp` 可直接查看生成源码，`--no-cache` 关闭 L1/L2 编译缓存。

1. **类型注解要求**：函数参数与返回值必须有类型注解或默认值。lambda 也必须有参数类型注解，
   否则生成的委托形参是 `object`。
   **2026-11-15 更新**：lambda 参数注解的白名单已补上 `array` / `dictionary` / `object` / `function`；
   lambda 现在也能捕获外层局部变量、函数形参以及外层闭包已捕获的变量。
   `object` 静态类型的操作数参与算术运算已于 2026-11-28 起走 `IlDynamicArithmetic` 运行期分派。
2. **动态与泛型边界**：同步生成器（`yield`）已于 2026-11-28 通过 `IlSyncGenerator` 惰性状态机全面支持；用户定义运算符重载（二元/一元/索引）已于 2026-11-28 在普通类与泛型类中全面支持；泛型函数与泛型类支持显式类型参数特化，也支持省略类型参数、按实参静态类型推断（2026-11-28 起，含 `Pair(1, 2.5)` 这类构造调用）；普通与异步函数装饰器均已通过转发委托支持。
3. 不支持 Python / JavaScript 动态脚本运行时 `extern`（编译期明确拒绝）；原生 C 库 P/Invoke、托管 C# DLL（`extern "C#:..."` / `dotnetdll:`）与托管库导入（`extern "Old8LangLib" ...`）均已支持。
4. **异步功能支持边界**（2026-12-22 Roslyn 后端更新）：`async func`、`await`、同步/异步 `yield` 与 `async for-in` 由 Roslyn 编译为 .NET 状态机/迭代器（非阻塞挂起，不占用线程池线程），
   `try` / `catch` / `finally` / `using` 区域及复合表达式内的 `await` 均由 C# 编译器生成合法状态机；
   用户 `finally` 与 using 的 Dispose 只在函数真正退出时执行一次。`Task.Completed` / `Task.WaitAll` / `Task.WaitAny` 在三种模式下统一实现。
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
10. **类内 `this.method()` 直接分派（2026-12-22 Roslyn 后端）**：转译器为类与泛型特化生成真实 C# 方法，类内 `this.method()`（含前向调用、私有方法、重载、命名实参与继承父类方法）直接由 C# 编译器分派；闭包、异步状态机与函数值字段保持相同语言语义。
11. **异步函数内的闭包捕获其局部变量**：`async func` 内定义并捕获该函数局部变量的 lambda 在 IL 下编译报「变量 … 未声明」；不使用 `del` 时同样失败，属既有缺口（记录于 `changes/Todo.md`），与变量删除无关。
12. **非可空注解错误消息差异（2026-12-08）**：动态 null 写入的拒绝时机三模式一致（均在写入点抛类型不匹配），但 IL 对闭包写回与字段写入复用局部变量守卫，消息为「变量 'x' 赋值类型不匹配」；解释器/VM 字段写入报「字段 'C.x' 类型不匹配」。按消息文本断言时需按模式区分。
13. **无注解动态变量写 null（2026-12-13 已对齐）**：闭包写回与普通重赋 `x <- 5; x <- getNull()` 在三种模式下均得 `x == null` 为 `true`；IL 对函数/脚本顶层直线代码把槽位拓宽为 `object`（循环/分支/闭包路径维持预计算槽位），重赋后 `typeof` 三模式均为 `Null`。`int` 等带注解变量重赋 null 仍三模式 `TYPE_ERROR`。回归见治理方案 test.md §8.74。
14. **未知类型注解与引用集合注解 null（2026-12-12 已对齐）**：`y:NonExistentType <- 1` 三模式均在声明点拒绝；`l:list<int> <- null` 三模式均接受（列表/数组/字典注解与 string/用户类一致）。回归见治理方案 test.md §8.23。
15. **读取弃元的错误时点差异（2026-12-12 登记）**：`_ <- 1; PrintLine(_)` 在解释器/VM 为运行期 `NAME_ERROR`，IL 为编译期 `CompilerException`（「变量 '_' 未声明」）；与第 1 条「未定义变量在 IL 为编译期报错」同源，按模式断言时需区分阶段。
16. **批次 12 对齐（2026-12-12）**：`ReadLine()` / `Input()` 读取标准输入并输出提示；`TestRunner` 静态方法（含 `GetStatistics` / `RunAllWithReport`）按语言静态类分派；`int` 注解拒绝 `double` 赋值（只允许 `int → double`）；`2 ^ 负整数常量` 返回 `Double`；同一模块重复 import 只执行一次模块体；`Vector` 值对象的 `GetHashCode()` 跨进程稳定。仍存差异：`catch` 变量读取 `.Message`（IL 报成员缺失），见 `changes/Todo.md`。
17. **模块原生类静态成员（2026-12-13 修复）**：统一模块导出的原生类静态属性与工厂（`Vector.Vector2.Zero`、`Vector.VectorN.Unit(3, 1)`）在模块链、别名链与选择性导入下均可编译，与解释器/VM 输出一致；`VectorN(params double[])` 构造可由多实参调用，零向量 `Normalize` 抛出的错误可在语言层捕获。回归见治理方案 test.md §8.60。
18. **Vector/原生实例方法实参校验（2026-12-13 对齐）**：零参实例方法的多余实参、半参构造、空参或非数值构造、`VectorN.Unit` 越界在三种模式下都报可捕获的 `ARGUMENT_ERROR`（解释器此前忽略多余实参、`Unit(3,9)` 报 `INVALID_OPERATION_ERROR`）。`d.Keys(1)` 等字典特判路径在解释器已按元数拒绝（批次 31），三模式均报错；内置实例方法的 `i.ToString("X")`、`i.Equals(1,2)` 已在批次 37 按同一契约对齐（见第 25 条）。
19. **IL 类方法体内嵌套具名函数捕获方法局部变量（2026-12-22 Roslyn 后端）**：`func run() { y <- 5; func inner():int { return y } }` 三模式一致；C# 14 局部函数/闭包由 Roslyn 统一生成捕获结构。回归见治理方案 test.md §8.62。
20. **继承字段共享与类方法内裸方法调用（2026-12-22 Roslyn 后端）**：多级继承中同名实例字段按「名字共享一份存储」，父类方法读取到最派生类写入的值（三模式一致）；类方法体内的裸实例方法调用按隐式 `this.method()` 分派，解析顺序为局部绑定 → 本类/父类实例方法 → 同名顶层函数；VM 从模块导入的类在继承链各级的字段默认值改按各自 `BytecodeFile` 常量池解析。非法目标调用 `Spawn` 三模式统一报可捕获的 `TYPE_ERROR`。回归见治理方案 test.md §8.63、§8.65。
21. **类成员 `function` 关键字在解析期拒绝（2026-12-13）**：类成员位置写 `function f(...)`（带 `public`/`static` 或不带修饰符）三种模式都在解析期报 `SYNTAX_ERROR`「类成员声明不支持 'function'，请改用 'func'」；此前带修饰符时被当成伪静态字段、方法退化为实例方法。合法写法只有 `func f(...)` 与省略 `func` 两种。回归见治理方案 test.md §8.66。
22. **显式 `this.method()` 改本类字段后调用方局部值回退（2026-12-13 修复）**：调用方方法内 `this.inc()` 改字段后，解释器不再在方法结束时用调用方旧局部值覆盖字段写回，三模式一致；递增字段、承接返回值与递归三种形态逐行一致。回归见治理方案 test.md §8.69。
23. **类体内裸静态方法名回落（2026-12-13 修复）**：实例方法体内裸名调用同类静态方法（含 private 与带实参）在 VM 已可用，三模式一致；静态方法体内裸名调用（解释器）与 IL 类体内裸名命名实参调用同批补齐。VM 的「裸名实例方法 + 命名实参」已于批次 37 补齐，三模式一致。回归见治理方案 test.md §8.70、§8.71、§8.72。
24. **静态方法字段经嵌套静态调用初始化（2026-12-13 修复）**：静态方法体内的嵌套静态调用经 `SetStaticMember` 写入的静态字段值不再被外层调用进入时的快照回写覆盖（`Registry.ensureInitialized()` 后 `getCount()` 三模式一致）。回归见治理方案 test.md §8.71。
25. **内置实例方法多余实参（2026-12-13 对齐）**：内置实例方法按语言侧声明的形参表绑定，多余实参在三种模式下都报可捕获的 `ARGUMENT_ERROR`（IL 编译期、解释器/VM 运行期），不再回落到 CLR 同名重载（`i.ToString("X")` 不再输出 `2A`、`i.Equals(42, 1)` 不再静默 `false`）。`ToString` 不开放 CLR 格式化重载。回归见治理方案 test.md §8.72。
26. **IL 装饰函数作实参与 async 装饰器共存（2026-12-13 修复）**：`FuncLangValue.Run` 还原调用方 `IsFunc` 后，装饰器求值不再把其后声明的顶层函数登记为局部，IL 装饰器转发委托按名查找不再报 `NAME_ERROR`。回归见治理方案 test.md §8.72。
27. **VM 字符比较（2026-12-13 修复）**：`'a' < 'b'`、`>=`、`<=` 等字符比较在 VM 不再抛 `INVALID_OPERATION_ERROR`，与解释器/IL 一致；`==`/`!=` 原有 Char 快路径不变。回归见治理方案 test.md §8.73。
28. **类字段非常量默认值（2026-12-13 修复）**：字段默认值引用顶层变量或表达式（`x:int <- g * 2 + 1`）时，VM 在首次创建实例时按「类层级 + 所属字节码模块常量池」求值，与解释器/IL 一致；多次实例化各取当前值，常量默认值仍走常量池。静态字段与 mixin 字段的非常量默认值暂未支持。回归见治理方案 test.md §8.73。
29. **IL 字符串 for-in 元素为 Char（2026-12-13 修复）**：`for c in "abc"` 的循环元素在三种模式下均为 `Char`（`TypeOf(c)`、字符比较、`ToInt`、`ToUpper` 与拼接一致）；删除历史上把 char 转单字符 string 的适配后，动态接收者的 Char 实例方法经 `CharLangValue` 分派，`object` 与 `char` 比较走动态比较。回归见治理方案 test.md §8.74。
30. **VM tuple 泛型返回注解（2026-12-13 修复）**：`func pair():tuple<int, int>` 在 VM 按元组直接元素逐项校验，不再报 `TYPE_ERROR 期望 tuple<int, int>，但得到 Tuple`；嵌套、`tuple<string,int>`、泛型 `tuple<T,T>` 与 union 含 tuple 均可；非元组或元素类型不符仍报语言级 `TYPE_ERROR`。回归见治理方案 test.md §8.74。
31. **VM 守卫异常后的调用方操作数栈（2026-12-13 修复）**：函数内守卫抛错被同函数 `catch` 后，异常展开按帧基准截断操作数栈，内联调用作为其他函数实参不再错位（`Assert.Equal(1, badReturn())` 三模式一致）。回归见治理方案 test.md §8.74。
32. **VM 同名同元数方法重载与 IL 嵌套类（2026-12-13 修复）**：`MethodOverloadList` 在 VM 登记为方法并按「元数 + 注解类型打分」选择重载（内联缓存以可接受重载数守卫），`int`/`string` 实参分别命中对应版本；IL 递归生成嵌套类型并登记短名别名，嵌套类字段初值跳过 `TypeTemplate`，不再抛 `InvalidCastException`。嵌套实例、两级嵌套、重载三模式逐行一致。回归 `OverloadDispatchAndNestedClassCrossModeTests` 5 例，见 test.md §8.75。
33. **`GetType()` 返回语言类型值（2026-12-13 裁决）**：语言层 `v.GetType()` 与 `TypeOf(v)` 等价，`.Name` 给出 `Int`/`String`/`Bool`/类名等语言名，不再暴露 `IntLangValue`/`Int32` 等宿主类型；IL 无参 `GetType()` 发射 `ReflectionHelper.TypeOf`，动态接收者与 null 同口径，用户类显式声明同名方法时保留用户实现。回归 `GetTypeNameCrossModeTests` 4 例，见 test.md §8.75。
34. **mixin 静态成员、MRO 与覆盖（2026-12-13 修复）**：`mixin C with A, B` 的方法解析顺序为「自身 > `with` 靠后 > 靠前 > `extends` 父 mixin」，类自身覆盖优先；IL 静态字段读写统一 `ldsfld`/`stsfld`（运算赋值路径不再误压 `ldarg.0` 生成无效程序），VM 把 mixin 静态成员登记为同名外壳类并按优先级深度优先展开方法链。回归 `MixinStaticAndMroCrossModeTests` 5 例，见 test.md §8.75。
35. **模块导入提升与别名快照（2026-12-13 修复）**：普通 `import "mod"` 提升模块导出（含顶层变量），同名按导入顺序后者覆盖；选择性导入在导入时刻按值拷贝；模块别名成员（`a.f()`、`a.payload`）按各自模块快照解析，IL 不再把不同别名的同名成员解析到最后一个模块。VM 现状已一致。回归 `ModuleImportScopeCrossModeTests` 6 例，见 test.md §8.75。
36. **泛型类的接口运行时检查（2026-12-13 修复）**：`class Box<T> : Tagged` 的实例 `b is Tagged` 三模式均为 `true`、`as` 取到实例；IL 把特化类型按模板登记进接口注册表，VM 特化类声明补传接口与 mixin 名；非匹配特化仍为 `false`/`null`。模块导出接口经选择性导入后 `as` 失败同样返回 `null`（VM 的类型名查询覆盖已加载模块）。回归 `InterfaceGenericAndModuleImportCrossModeTests` 4 例，见 test.md §8.76。
37. **IL 模块函数读取本模块顶层变量（2026-12-13 批次 41 修复）**：被导入模块的函数体按裸名读写本模块顶层变量在 IL 下可编译并取运行时当前值，别名/选择性导入仍按该模块快照取回；缺失的选择性导入符号由静默跳过改为编译期 `IMPORT_ERROR`（三模式错误码一致，但 IL 发生在编译期）。回归 `ModuleTopLevelVariableCrossModeTests` 4 例，见 test.md §8.76。遗留：同名模块变量共享全局槽位、VM 写回不持久，见 Todo。
38. **VM 泛型特化类继承父类（2026-12-13 批次 42 修复）**：`class Derived<T> : Base` 的特化类登记父类链，父类方法/字段与 `Derived<T> : Base<T>` 的泛型父类特化在 VM 可用；覆盖方法经子类调用三模式一致。回归 `GenericInheritanceParentChainCrossModeTests` 3 例，见 `batch42-vmgen.md`；方法体内裸名读写父类实例字段已由批次 43 补齐（见第 41 条）。
39. **宿主字典对象转换（2026-12-13 批次 42 修复）**：只显式实现 `IDictionary<,>`/`IReadOnlyDictionary<,>` 的宿主对象（如 Dapper 的 `DapperRow`）按条目转换为语言字典，`rows[0]["Name"]` 三模式可直接取值；非泛型 `IDictionary` 与 `Dictionary<,>` 行为不变。回归 `HostDictionaryConversionTests`、`DatabaseRowDictionaryTests`，见 `batch42-dapper.md`。
40. **`super` 缺失目标的错误语义（2026-12-13 批次 43 修复）**：父类链（已合并祖类方法）找不到 `init` 或 `super.foo()` 目标时，解释器由静默返回 null / `ATTRIBUTE_ERROR` 改为可捕获的 `METHOD_NOT_FOUND_ERROR`，与 VM 一致；合法的 `super.init()`/`super.method()` 不变。IL 自批次 45 起也改为运行期可捕获错误（`IlTypeErrors.ThrowMethodNotFound` 桩），三模式错误码/消息/调用点一致。回归 `SuperMissingTargetCrossModeTests` 6 例，见 `batch43-super.md`、`batch45-super.md`。
41. **VM 类方法裸名读写父类实例字段（2026-12-13 批次 43 修复）**：`class B : A { func readX():int { return x } }`（`x` 定义在 `A`）的裸名读与 `x <- x + 1` 写回在 VM 可编译，沿 `BaseClassName` 链解析（含泛型特化名、防环）；mixin 方法体的合成类上下文仍按本类字段直查。三模式一致。回归 `InheritedFieldBareNameCrossModeTests` 4 例，见 `batch43-vmfield.md`。静态字段的父链继承由批次 45 补齐（见第 44 条）。
42. **IL 泛型特化类实例方法虚表分派（2026-12-13 批次 43 修复）**：`GenericClassSpecializer` 生成的实例方法统一标为 `Public | Virtual | HideBySig`（不带 `NewSlot`），与普通类一致；父类方法体内的裸调 `hello()` 在兼容签名被 `Derived<T>` 覆盖时按运行期接收者分派（`derived`），未覆盖与私有方法行为不变。回归 `ParentMethodImplicitOverrideDispatchCrossModeTests` 6 例，见 `batch43-vmdispatch.md`。
43. **按名 `GetType` 类型值与桥接实参（2026-12-13 批次 43 修复）**：`GetType("User")`/`GetType("int")` 三模式返回类型值（`.Name`、`IsPrimitive()`、与字符串比较一致），未知类型名报可捕获 `INVALID_OPERATION_ERROR`；类型值作为模块/静态类桥接实参不再被二次求值（原 IL/VM 报「类型表达式求值失败」），`GetType(非字符串)` 统一报 `INVALID_OPERATION_ERROR`（IL 不再生成无效 IL）。回归 `GetTypeByNameCrossModeTests` 4 例，见 `batch43-gettype.md`。
44. **继承的静态字段裸名读写（2026-12-13 批次 45 修复）**：实例/静态方法体内的裸名静态字段沿「当前执行类 → 父类」解析，写入落在声明类唯一一份存储；`派生类.父类静态字段` 限定名同值；子类重声明同名静态字段时子类存储优先。IL 祖先字段登记进 `FieldVar`、静态字段发 `ldsfld/stsfld`（不再压 `ldarg.0`）；VM 编译期与运行期都沿父链查找声明类。回归 `InheritedStaticFieldCrossModeTests` 5 例，见 `batch45-static.md`。
45. **非泛型子类继承裸泛型父类（2026-12-13 批次 45 修复）**：`class IntBox : Box` 的父类类型参数按 `object` 特化（IL `Box_Object`、VM `Box$object`、解释器把 `T` 替换为 `object`），字段/`init`/`T` 注解形参与返回值可用；约束拒绝 `object` 时三模式统一 `TYPE_ERROR`。回归 `BareGenericParentInheritanceCrossModeTests` 7 例，见 `batch45-baregen.md`。
46. **IL `Task` / `Thread` 静态类（2026-12-13 批次 45 修复）**：`Task.Delay(...).Await()` 的无返回值结果保留语言空值（`ToStr()` 为空串）、桥接实例方法结果不再把 `VoidLangValue` 解包成原生 null；`Task.Factory.StartNew(...).Result` 与 `Thread.Sleep`/`TaskScheduler.Default`/`Thread.CurrentThread()` 不再触发 `ATTRIBUTE_ERROR` 或非法 IL。回归 `ApiTaskStaticClassConformanceTests`（strict 22 例），见 `batch45-taskstatic.md`。
47. **`super` 错误分类与父类构造映射（2026-12-13 批次 46 修复）**：实参不匹配统一运行期 `ARGUMENT_ERROR`（IL 新增 `ThrowParameterMismatchAt` 桩，VM 调用前 `ValidateSuperArguments`）；无父类统一 `INVALID_OPERATION_ERROR` 且消息 `类 'X' 没有父类`（解释器 `SuperProxy.CreateNoParentClassError`、IL `ThrowNoParentClass`、VM `CallSuperMethod`）；`super.父类名(...)` 映射父类 `init` 在 IL/VM 补齐。回归 `SuperMissingTargetCrossModeTests` 11 例，见 `batch46.md`。
48. **VM 继承静态方法与泛型静态外壳字段（2026-12-13 批次 46 修复）**：静态方法查找沿 `BaseClassName` 上溯并返回声明类（最近层优先，子类重声明遮蔽父类）；泛型特化类静态方法体内裸名读写静态字段回退到未特化静态外壳（`Holder$int` → `Holder`）。回归 `InheritedStaticMethodAndGenericStaticFieldCrossModeTests` 7 例，见 `batch46.md`。
49. **Task 值语义与 `StartNew` 调度器校验（2026-12-13 批次 46 修复）**：`Task.WhenAny([无结果任务]).Result` 为空串；裸 `Task.Factory` 为语言值（`ToStr()` = `TaskFactory`、可 `StartNew`、未知成员 `METHOD_NOT_FOUND_ERROR`）；`StartNew` 第二实参非 `TaskScheduler` 时三模式 `TYPE_ERROR`，命名形参统一 `scheduler`；IL 泛型约束错误文本改用语言类型名。回归 `TaskFactoryValueCrossModeTests` 6 例、`TASK017`–`TASK020`，见 `batch46.md`。
50. **前向类声明（2026-12-13 批次 47 修复）**：同一块内子类写在父类之前时三模式一致——父类字段、`super`、继承来的 `init`、静态方法与静态字段都沿父链解析。IL/VM 改为「先登记全部类声明元数据与方法签名，再统一编译方法体」；互相继承（`A : B` / `B : A`）在 IL/VM 报可捕获 `TYPE_ERROR`（消息含继承环）。普通父类、泛型父类、三级父链与泛型子类继承前向父类均有回归；IL 未注解返回值的泛型方法调用仍被当作无返回值，单独跟踪。回归 `ForwardClassDeclarationCrossModeTests`（Compiler 5 例、VM 8 例），见 test.md §8.81。
51. **继承父类静态成员的裸名访问（2026-12-13 批次 47 修复）**：解释器执行继承来的父类静态方法时，裸名读写静态字段按**方法声明类**而不是接收者类解析（`Child.tag()` 读 `Parent.count`）；子类重声明同名静态字段仍以子类为准。回归 `InheritedStaticMethodAndGenericStaticFieldCrossModeTests`、`BareGenericParentInheritanceCrossModeTests`，见 test.md §8.81。
52. **`super.字段` 与 `super` 命名实参（2026-12-13 批次 47 修复）**：没有父类的类里写 `super.field` 时三模式统一 `INVALID_OPERATION_ERROR`，消息 `类 'X' 没有父类`；`super.method(name: value)` 的解释器与 IL 路径接入普通方法调用的命名实参重排与形参校验（重复/未知/缺失统一 `ARGUMENT_ERROR`，与 VM 一致）。回归 `SuperMissingTargetCrossModeTests`（含无父类字段读写与命名实参两例），见 test.md §8.81。
53. **IL 模块别名同名函数（2026-12-13 批次 47 修复）**：`import "mod" as a` 后 `a.f(...)` 按该模块自身导出快照选择重载，不再落到后导入模块或全局同名符号；快照里无兼容签名时编译期 `TYPE_ERROR`，不静默改调他人函数。解释器/VM 现状一致。回归 `ModuleAliasSameNameFunctionCrossModeTests`，见 test.md §8.81。
54. **IL 缺失导入符号的阶段差异（2026-12-13 批次 47 裁决）**：选择性导入缺失符号保留 IL 编译期 `IMPORT_ERROR`（静态模块链接的既有设计），与解释器/VM 的运行期 `IMPORT_ERROR` 错误码一致、发生阶段不同；本批只对齐错误码与消息，不改运行期化。登记为阶段差异，见 `changes/Todo.md`。

### 虚拟机模式

1. **异步生成器与 `async for-in`（2026-10-10 修复）**：原先体内含 `await` 时报
   `STATE_ERROR` 求值栈为空（指令 `IteratorMoveNext`）。真实原因是恢复异步生成器时用了
   `await`：虚拟机的求值栈、调用栈与帧池都按线程存放，`await` 让线程池线程接管后，
   恢复出来的是那个线程上的空栈（`_callStack.Pop()` 也会抛 `Stack empty`）。
   现已改为同步恢复（生成器体内的 `await` 改为阻塞等待），并让异步生成器实现 `IEnumerable`
   以复用普通 for-in 的迭代协议；`async for pattern in ...` 循环模式同时可用。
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
4. **`await` 的结果 + 函数返回类型注解（2026-10-10 修复）**：原先 `func f():int { return await g() }`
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
23. **类型化 catch 三模式对齐（2026-12-13 批次 24）**：`catch e:ZeroDivisionError` 在三种模式都按错误类型名与继承链匹配，
    `catch e:RuntimeError` 可命中 `ZeroDivisionError`；CLR 类型名（如 `DivideByZeroException`）不匹配语言错误，
    由 `catch e:Exception` 兜底。回归 `TypedCatchCrossModeTests`。
24. **批次 29 对齐（2026-12-13）**：接口 `is`/`as` 三模式一致（IL 新增接口名注册表，`as` 失败返回 null）；装饰器错误码统一为 `TYPE_ERROR` / `ARGUMENT_ERROR`；
    解释器泛型推断覆盖列表/字典/数组字面量与大部表达式实参；泛型函数体内 `T` 类型局部注解按特化映射替换（三模式）；
    IL 布尔 `.ToInt()` 返回 1/0；断言失败消息统一带引号呈现；文件模块同名符号「后导入覆盖先导入」，`import { x as y }` 按各模块自身导出绑定。
    仍存差异：IL 模块函数引用模块级变量报「变量未声明」、命名空间别名成员访问只按同名符号展开，接口类型参数待补，见 `changes/Todo.md`。

---

## 测试覆盖情况

当前口径（2026-12-12 测试职责收敛后）：七个 xUnit 项目由统一入口执行，旧单项目与四模式文件 runner 已退役。
逐项目结果、失败项与门禁记录见
[测试指南](./TESTING_GUIDE.md) 与 `tests/artifacts/` 实测记录。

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

- **2026-12-21**: 函数规约（`requires`/`ensures`/`result`）与类型不变量（`invariant`）在解释、IL、VM 三模式强制执行；新增可捕获错误 `PRECONDITION_ERROR`/`POSTCONDITION_ERROR`/`INVARIANT_ERROR` 与静态诊断 `O8-CONTRACT-001/002/003`，`check --emit-contracts` 无执行导出 JSON，VM 字节码版本升至 2.3；模式支持与边界见上文。
- **2026-12-16**: 异常语法与 API 增强：`throw` 重抛/`from` 原因/`throw` 表达式，`catch` 联合类型、`where` 过滤与 `try`/`else`，错误对象成员与 `Exception.Wrap`、`AggregateError`、`ArgumentError` 静态检查，以及 `Task.WhenAll` 按槽位收集与取消映射；模式支持与已知限制已按实测更新。
- **2026-12-15**: `Gui` 单窗口桌面 UI 模块扩展至解释（`-f`）、IL（`-il`/`-c`）与 VM（`-vm` 及字节码往返）三模式；各后端通过 `NativeCallContext` 同步执行 `Body` 与按钮回调并保持宿主隔离；独立持久化 IL 发行物与 Windows/Linux 实机真窗仍待独立验收。
- **2026-12-15**: 新增仅解释模式可用的 `Gui` 单窗口桌面 UI 模块与 `old8lang new gui` 模板；`Gui.Run` 驱动状态刷新与事件串行，IL/VM 显式报 `MODE_UNSUPPORTED_ERROR`。支持矩阵与已知限制已按实测补上；真实窗口验收目前仅 macOS 通过，Windows/Linux 待各自实机验收后再声明支持。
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
