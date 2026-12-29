# Old8Lang 三种模式支持矩阵

本文档是三种执行模式下**各特性可用性的唯一权威说明**，只写现状。

- 语法定义见 [Old8Lang_Grammar.md](./Old8Lang_Grammar.md) 与 [Old8Lang.ebnf](./Old8Lang.ebnf)，内部实现差异见 [API_Mode_Comparison.md](./API_Mode_Comparison.md)。
- 修复经过看 git log，语法和 API 的变更看 [CHANGELOG.md](./CHANGELOG.md)。限制消除后，直接删除或改写对应条目，不在这里追加“已修复”记录。
- “已登记缺陷”表于 2026-12-24 在 `f23e5b5a` 上实测。标为 ✅ 的特性沿用此前的验收结果，边界情况仍可能列在该表中。

## 模式说明

- **解释器模式**（`-f`）：直接执行 AST，启动最快，动态特性最完整。
- **IL 模式**（`-il`，`-c` 为等价别名）：转译为 C# 14，再由 Roslyn 编译为 .NET 程序集执行，运行性能最高。
- **虚拟机模式**（`-vm`）：编译为自定义字节码后由 VM 执行，支持字节码序列化与调试工具。

## 图例

- ✅ **支持**
- ⚠️ **部分支持**：基本可用，限制见备注或 [已登记缺陷](#已登记缺陷)
- ❌ **不支持**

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
| 算术 (`+ - * / % ^`) | ⚠️ | ⚠️ | ⚠️ | 同类型的数组、列表可用 `+` 拼接，数组与列表混合拼接报错。溢出和除零仍有差异，见 [已登记缺陷](#已登记缺陷) |
| 比较 (`== != < > <= >=`) | ✅ | ✅ | ✅ | |
| 链式比较 `a < b <= c` | ✅ | ✅ | ✅ | 仅同方向有序比较；中间操作数每处只求值一次，首个失败短路；混方向、混入 `in`/`is` 或比较链作为 bool 比较报解析/类型错误 |
| `in` 运算符 | ✅ | ✅ | ✅ | 数组/列表按值、字典按键、字符串按字符或子串 |
| 逻辑 (`and` `or` `xor` `not`) | ✅ | ✅ | ✅ | `&&`、`\|\|`、`!` 已移除，使用时报 `SYNTAX_ERROR` |
| 赋值 (`<-`) | ✅ | ✅ | ✅ | |
| 复合赋值 (`??<-` `+<-` `-<-` `*<-` `/<-` `%<-`) | ✅ | ✅ | ✅ | 语句级写回；`??<-` 左侧只求值一次、仅语言 null 触发右侧；安全索引 `?[` 见下 |
| 后置自增/自减 (`++` `--`) | ✅ | ⚠️ | ✅ | 作为表达式返回旧值并写回变量，优先级高于 `*`；目标限标识符，否则报 `INVALID_OPERATION_ERROR`。IL 不支持在表达式中自增顶层变量 |
| 成员访问 (`.`) / 索引 (`[]`) | ✅ | ✅ | ✅ | 安全成员访问 `?.` 见下一行 |
| 安全索引 (`?[`) | ✅ | ✅ | ✅ | 接收者为 null 时直接返回 null 且索引表达式不求值；接收者非空时按普通索引取值，缺键/越界沿用原索引报错；接收者求值一次 |
| 安全成员访问 (`?.`) | ✅ | ✅ | ✅ | 接收者为 null 时结果为 null，参数不求值；只保护紧随的一次访问（`a?.b.c` = `(a?.b).c`），其后普通 `.` 遇空接收者三模式统一抛 `NULL_REFERENCE_ERROR`；成员缺失/方法异常照常传播。接收者类型已知时，IL 对 `.` 访问的缺失成员在编译期报错 |
| 空值合并 (`??`) | ✅ | ✅ | ✅ | 左侧只求值一次，仅语言 null 触发右侧；`false`/`0`/`""` 不触发；左结合；`void` 左侧按非 null 透传，右侧不求值。IL 中 `int?` 等可空值类型左侧按物理槽类型处理 |
| 三元 (`? :`) | ✅ | ✅ | ✅ | |
| **用户定义的运算符重载** | ✅ | ✅ | ✅ | Python 风格（`_add`/`_sub`/`_mul`/`_div`/`_mod`/`_pow`、`_eq`/自动 `!=`/`_lt`/`_gt`/`_le`/`_ge`、一元 `_neg`/`_not`、索引 `_getitem`/`_setitem`），普通类与泛型类三端语义一致 |

### 3. 数据类型

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本类型 | ✅ | ✅ | ✅ | `int` `double` `string` `char` `bool` `null` |
| 数组 `[]` | ✅ | ✅ | ✅ | 创建/索引/长度（含负索引）正常；直接 `print` 与 `.ToStr()` 一致 |
| 列表 `{}` | ✅ | ✅ | ✅ | `Add`/`Remove`/`Count`/索引（含负索引）正常；直接 `print` 同上 |
| 字典 | ✅ | ✅ | ✅ | 直接打印与 `.ToStr()` 一致；字面量重复键最后写入胜出 |
| 元组 `()` | ✅ | ✅ | ✅ | 索引（含负索引）、嵌套元组深层索引、`.Count()` 与 `ToDict()`（元组对子）可用；虚拟机按构造登记的真实形状解析嵌套 |
| 整数、步长及字符范围 | ✅ | ✅ | ✅ | 例如 `[1~10]`、`[1~10:2]`、`['A'~'Z']` |
| 可空类型 `int?` | ✅ | ✅ | ✅ | IL 的 `int?`/`double?`/`bool?` 形参、返回值、局部与全局统一用 `object` 槽承载 null 与装箱值；字符串等引用类型与非可空注解按各自规则校验 |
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
| 字符串模板 `$"..."` | ✅ | ✅ | ✅ | 支持 `{expr[,width][:format]}` 格式说明（F/P/D/X、精度 0–99、宽度 ±4096、固定文化、先格式化后填充不截断）、`{{`/`}}` 转义、顶层分隔解析（三元/切片/命名参数）、每处插值按从左到右求值一次；静态非法说明符/越界报 `SYNTAX_ERROR`，运行期类型不匹配报 `TYPE_ERROR` |
| 原始字符串 `"""..."""` / 原始模板 `$"""..."""` | ✅ | ✅ | ✅ | 起止定界符独占行；按结束行缩进去除公共前缀，缺少公共缩进按原始行报 `SYNTAX_ERROR`；反斜杠按字面保留；CRLF/CR 归一为 LF；原始模板去缩进后解析插值与转义并把错误映射回原始行 |
| `nameof(expr)` | ✅ | ✅ | ✅ | 解析期取名字文本；支持标识符、成员、类型、变量等名称形态，不求值操作数 |
| `switch` 表达式 | ✅ | ✅ | ✅ | 唯一匹配表达式入口 `x <- switch v { case p -> e ... default -> e }`（`match` 语法已移除）；`default` 只能出现一次且位于末尾，可省略；语句位置独立丢弃结果可用 `(switch v { ... })`；禁止同一结构混写箭头分支与块分支；三种模式均支持值、绑定、范围、类型、多元素元组解构、列表模式、对象模式与守卫 |
| 列表/对象结构模式（`switch`） | ✅ | ✅ | ✅ | 列表模式 `case []/[only]/[head, ..tail]` 按元素个数与前缀匹配，`..tail` 捕获剩余元素；对象模式 `case {name: n, age: a}` 成员存在且子模式匹配才算命中；支持嵌套与 `_`，`[1~3]` 仍按范围解析 |
| union 标签模式（`case LoadState<string>.Done(x)` / `case LoadState.Idle`） | ✅ | ✅ | ✅ | 按名义声明身份、标签与显式泛型实参匹配；泛型实参不一致不命中；只有覆盖标签全部负载的无守卫分支才计入穷尽覆盖，带守卫/字面量/部分负载不计覆盖；同一标签无守卫全覆盖后的同标签后续分支（含守卫/字面量/部分负载）报 `O8-UNR-001` |
| 字典推导式 `{键: 值 for ...}` | ✅ | ⚠️ | ✅ | 立即求值；重复键按字面量规则后写覆盖；支持多层 `for` 与 `if` 守卫；跳过项不执行投影；结果为空时为空字典；投影异常传播 |
| 字典展开 `{...a, "k": 2, ...b}` | ✅ | ✅ | ✅ | 按来源字典迭代顺序浅复制，后写同名键获胜且来源不变；来源为 null/非字典报错并停止后续求值；含键值对项的字典花括号才按字典构造；只含展开项 `{...xs}` 按列表字面量解析（来源须为数组/列表），空 `{}` 保持既有空集合语境 |
| `comptime` 编译期计算前缀 | ✅ | ✅ | ✅ | 仅允许受限纯表达式与同模块表达式体纯函数；拒绝外部变量、递归、I/O、装饰器/泛型/异步函数、超步骤/深度预算；结果为标量字面量；前缀需空白分隔并绑定右侧完整表达式（可作子表达式，`comptime -1`/`comptime (-1)` 均有效，`comptime - 1` 按减法解析）；同一程序函数表隔离，函数体变化使缓存失效 |
| 列表推导式 | ✅ | ⚠️ | ⚠️ | 立即求值，得到列表；支持多层、过滤和空源。IL 中元素为 lambda、VM 中元素为 lambda 或循环变量与外层同名时见 [已登记缺陷](#已登记缺陷) |
| 集合展开 `...items`（数组/列表字面量） | ✅ | ✅ | ✅ | `[...a, 1]`、`{0, ...xs}` 逐元素浅展开；源须为数组/列表，对 null、元组、其他值报错；同一字面量内可多次出现，求值顺序自左向右 |
| 圆括号惰性推导式 `(e for x in src if c)` | ✅ | ✅ | ✅ | 创建时只求值一次最外层来源；重复来源每次消费重新过滤/投影，单次来源第二次遍历报 `INVALID_OPERATION_ERROR`；外层变量晚绑定，函数返回后同帧闭包的写回对后续消费可见。IL 用 `NativeLazySequenceValue`，VM 用 `NativeLazySequenceRuntime` 原生实现，无解释回退；提前终止时三模式都释放来源生成器并执行其 `finally` |
| 原文嵌入 DSL 块 `dsl <id> """…"""` | ✅ | ✅ | ✅ | 三模式共用同一 Runtime 分发，IL/VM 无解释回退；正文逐字符保真，`-s` 与编译阶段不执行 DSL、不读取 DSL 内部导入；结果为插件所属 `object` 值，只能由该插件导出模块解包；缺失插件在求值期报 `DSL_PLUGIN_NOT_FOUND`；插件由 `o8package.json` 的 `old8lang.plugins` 显式启用 |

### 5. 语句与控制流

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 块语句 / 变量声明 / 类型注解 | ✅ | ✅ | ✅ | `{ }`、`<-`、`:type` |
| 控制流体内变量作用域 | ✅ | ✅ | ✅ | `if/elif/else`、`while`、C 风格 `for`、`for-in` 体内首次声明的变量在语句之后不可见，对已有外层绑定赋值写穿（，以解释器为准） |
| `if`-`elif`-`else` | ✅ | ✅ | ✅ | 条件必须为 `bool`：非布尔值不做隐式真值转换，三模式统一报 `TYPE_ERROR` |
| `if` 条件模式绑定 | ✅ | ✅ | ✅ | `if x is Pattern and ...` 在条件/分支内绑定变量；仅允许 `and` 左侧起始路径，绑定重复或覆盖已有变量、在 `or`/`xor`/否定中读取、成功前读取均在解析期报 `SYNTAX_ERROR` |
| `for` / `while` / `for-in` 循环模式 | ✅ | ✅ | ✅ | 循环头直接写模式：`for (k, v) in pairs`、`for Result.Ok(x) in results`、对象/列表/类型模式与可选 `if` 守卫；对象模式读取字段与属性 getter（getter 抛错传播）；匹配失败跳过当前项，执行错误传播；每轮绑定独立且不写穿同名外层变量，失败或退出不泄漏；范围写法 `for i in [0~10]` 保留计数快路径；`while` 复用条件绑定并每轮独立（`while read() is line:string and ...`）；跨模块 union 按声明身份匹配；字符范围与字符字面量模式可用 |
| `switch-case` | ✅ | ✅ | ✅ | `case [1~3]` 按“值在范围内”匹配 |
| `break` / `continue` / `return` | ✅ | ✅ | ✅ | `break`/`continue` 在循环外（含函数体内但无外层循环）报 `SYNTAX_ERROR` |
| Result 后缀传播 `v <- expr?` | ✅ | ✅ | ✅ | 仅显式返回内置 `Result<T,E>` 的同步普通函数/方法，以及具名普通异步函数赋值右端末尾；同步 Result 或 `(await read())?` 可传播，`await read()?` 在解析期提示加括号，`read()?` 不隐式等待 Task；操作数求值一次，`Ok(v)` 含 `Ok(null)` 解包，`Err(e)` 沿正常退出路径（异步任务成功携带 Err）传播且不写目标；目标限当前函数单个局部变量（全局/外层/导入/字段/析构/末尾非 `?` 拒绝）；错误类型须一致（动态边界按目标校验），非内置 Result/用户 union/Task 返回声明拒绝；保留 finally/defer、`await using` 与 `async scope` 清理；类/接口异步方法、生成器、lambda、构造器与清理块内拒绝；与 `??`/`??<-`/`?.`/`?[`/`T?`/三元换行解析兼容 |
| `while` 循环不变量 | ✅ | ✅ | ✅ | 条件与循环体之间写 `invariant { 谓词 }`；进入首轮前检查一次、每次回到条件前检查（含 `continue`），零轮也检查入口，`break` 额外检查退出状态一次；仅允许循环外已绑定局部/形参，循环体局部与条件绑定名拒绝；按源码顺序报告首条失败与行号，`INVARIANT_ERROR` |
| `using` 语句 | ⚠️ | ⚠️ | ⚠️ | 块结束时释放一次。解释器只识别小写 `dispose()`；块内变量的可见性不一致，见 [已登记缺陷](#已登记缺陷) |
| `await using` | ✅ | ✅ | ✅ | 仅异步函数内可用；资源须非空且提供零参 `DisposeAsync()` 返回可等待任务；正常/异常/取消/提前退出均等待释放一次，嵌套逆序；主体与清理双失败抛 `AggregateError`（主体在前），取消与清理双失败保留取消错误与清理失败；`DisposeAsync()` 返回非任务类型报 `TYPE_ERROR`；解释器/VM 清理等待沿用 worker 线程同步等待模型 |
| `select` 语句 | ✅ | ✅ | ✅ | Channel 多路选择 |
| `defer` 语句 | ⚠️ | ⚠️ | ⚠️ | 只能出现在函数、方法或 lambda 的函数体内，否则报 `SYNTAX_ERROR`；后进先出，循环内每轮注册一次并按轮捕获循环变量；`defer` 内的异常打印到 stderr，继续执行其余 `defer`，不传播。生成器内和与 `finally` 并用时见 [已登记缺陷](#已登记缺陷) |
| `del` 语句（变量删除） | ✅ | ✅ | ✅ | 三模式语义一致：读取、重复删除、删除不存在的名字都报错，重新赋值恢复同一绑定；类、函数、模块声明、导入与内置符号不能删除。IL 与 VM 对未声明/只读目标在编译期拒绝，解释器在运行期报错；`del` 为保留字，仅支持单个标识符。被 `lock(x)` 锁定的绑定不可 `del`，三模式一致（IL/VM 编译期拒绝，解释器运行期报错） |
| 弃元 `_`（赋值 / 解构目标 / 形参 / 循环变量 / 成员名） | ✅ | ✅ | ✅ | `_` 只能作为弃元：从不建立绑定、不可读取；`_ <- expr` 求值一次；元组、嵌套元组、数组解构目标一致；Lambda 与具名函数形参（含单个 `_`）以及 `for _ in` / `async for _ in` 循环变量均为弃元；`_ : T <- ...` 声明、类成员/字段/方法/枚举成员声明 `_`、`obj._` 与对象解构键 `{_: value}` 在解析期报错（IL 的 Lambda 参数仍需类型注解） |
| 对象解构赋值 `{field: name} <- obj` | ✅ | ✅ | ✅ | 支持普通属性、别名、别名弃元；右侧只求值一次 |
| 剩余解构 `[head, ..tail] <- 源` | ✅ | ✅ | ✅ | `..` 必须位于末尾，目标为简单标识符或 `_`；源须为数组/列表；右侧只求值一次，`tail` 为独立浅拷贝。元素不足时报 `INVALID_OPERATION_ERROR`，不部分绑定，无 `..` 的数组、元组解构相同 |
| `yield`（同步生成器） | ✅ | ✅ | ✅ | IL 通过 `IlSyncGenerator` 惰性同步状态机支持（0 额外线程占用，提前 `break` 触发清理）；含 `yield` 的异步生成器见第 8 节 |

### 6. 函数

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本函数声明 | ✅ | ✅ | ✅ | 统一签名 `func name(params):ReturnType { ... }`，具名函数必须写 `func`；返回类型只写参数列表后的 `:T`；构造方法仅类内 `func init(...)` 且只允许块体 |
| 函数规约（`requires` / `ensures` / `result`） | ✅ | ✅ | ✅ | 显式 `func` 同步块体、显式 `:int`/`:bool` 返回注解、`int`/`bool` 形参（允许同型字面量默认值）；谓词限字面量、形参、`ensures` 中 `result`、括号、`not`、短路 `and`/`or`、同型 `==`/`!=` 与整数大小比较，类实例方法另可直读本类私有标量字段；入口按顺序检查 `requires`（失败不执行函数体），正常出口在 `defer`/`finally` 后检查 `ensures`，异常退出跳过并保留原异常；形参入口快照不随函数体改写；`PRECONDITION_ERROR` / `POSTCONDITION_ERROR` 三模式均可捕获；静态诊断 `O8-CONTRACT-001/002/003`；不支持的组合见 [已知限制](#函数规约与类型不变量边界) |
| 表达式体函数 `func name(params):ReturnType -> expr` | ✅ | ✅ | ✅ | 省略块体大括号，按函数体返回值规则求值并转换/校验返回类型；无返回注解时按既有推断规则处理；具名函数不再支持 `-> T {}` 或 `-> {}` 写法 |
| 参数 / 默认参数 / 可变参数 | ✅ | ✅ | ⚠️ | 默认值写 `<-`：`port:int <- 8080` 或 `port <- 8080`；无注解形参不因默认值获得类型约束；形参名重复、`params` 非末位/非数组类型/带默认值报 `SYNTAX_ERROR`；实参数量不匹配报 `ARGUMENT_ERROR`；非常量默认值每次调用仅在缺省时按形参顺序在定义作用域求值 |
| 返回类型注解 | ✅ | ✅ | ✅ | 可省略；元组返回写 `tuple<int,int>`，按项校验，裸 `(int,int)` 报 `SYNTAX_ERROR` |
| Lambda 表达式 | ✅ | ⚠️ | ✅ | 返回注解写在形参列表后：`(x:int):int -> x * x` 或 `(x:int):int -> { ... }`。IL 中赋给变量且无函数类型目标的 lambda 需形参注解；文件或局部作用域中赋给唯一、数量匹配的函数类型目标时可省略形参注解，直接作实参时可省略 |
| 高阶函数 | ✅ | ✅ | ✅ | |
| 闭包（只读捕获） | ✅ | ✅ | ✅ | 具名函数与 lambda 都捕获定义时的外层作用域，外层函数返回后仍可读取 |
| 具名函数 / lambda / 类方法访问顶层变量 | ✅ | ✅ | ✅ | 同名参数、局部变量和字段会遮蔽顶层变量 |
| 函数体的名字解析作用域 | ✅ | ✅ | ✅ | 词法作用域：函数体只解析声明处可见的名字，看不到调用者的局部变量；全局变量可见 |
| **闭包写回外层局部变量** | ✅ | ✅ | ✅ | 写回后外层可见；多个闭包共享同一变量，循环变量每轮独立；异步函数内相同 |
| 泛型函数 | ✅ | ✅ | ✅ | 可省略类型参数，按实参推断（`second(1, 2.5)` 得 `double`）；显式类型实参可写容器名与嵌套形式（`id2<list>(xs)`）；类型实参与形参不匹配报 `TYPE_ERROR`；同名非泛型重载按参数类型精确匹配优先 |
| 泛型默认类型 `T <- DefaultType` | ✅ | ✅ | ✅ | 泛型函数与泛型类参数可声明默认类型；显式实参优先，未给足按序补默认并替换前置形参；非尾部默认参数、循环依赖与约束冲突拒绝；推断冲突不得回退默认项 |
| 泛型约束 | ✅ | ✅ | ✅ | 三模式均支持 `where` / `new()` / `class` / `struct` / 接口 / 交叉类型参数约束及泛型扩展方法约束；无参构造约束只保留 `new()`；继承列表中的接口与基类均满足对应约束 |
| 函数装饰器 | ✅ | ✅ | ✅ | 普通函数与异步函数都支持，含参数化、堆叠、改变返回类型。异步函数的装饰器须返回异步函数 |
| 访问修饰符 | ✅ | ⚠️ | ⚠️ | `public` / `private` / `static`。IL 和 VM 可经未注解的变量调用私有方法，见 [已登记缺陷](#已登记缺陷) |

### 7. 类和面向对象

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 基本类声明 / 字段 / 方法 | ✅ | ✅ | ✅ | 实例字段必须在类体中声明（`x:类型` 或 `x <- 值`）；只在 `init` 里 `this.x <- ...` 时三模式均报 `FIELD_NOT_DECLARED_ERROR`（IL 在编译期，解释器与 VM 在运行期）；`this.staticField` 读写三模式一致 |
| 扩展方法（内置类型 / 用户类） | ✅ | ✅ | ✅ | 用户类 `extension Box { func f(...) }` 三模式均可用；类自身同名方法优先于扩展，内置类型（string/int/list）扩展行为不变；扩展按执行会话隔离，导入模块声明的扩展仅对入口会话可见 |
| 构造函数 (`init`) | ✅ | ✅ | ✅ | |
| 类继承（冒号列表） | ✅ | ✅ | ✅ | 统一 `class A : Base, I, M`（接口/混入同样用冒号列表，继承列表位于泛型约束之前）；旧 `extends`/`implements`/`with` 继承子句已移除；双基类/重复/未知/不可继承/自继承在解释器于运行期、IL/VM 于编译期报 `TYPE_ERROR` |
| 接口 / 接口实现 | ✅ | ⚠️ | ✅ | 默认方法合并到实现类，类自身实现优先；调用缺失的实现报 `METHOD_NOT_FOUND_ERROR`；`as` 失败返回 null。IL 不能经接口类型的形参调用方法，见 [已登记缺陷](#已登记缺陷) |
| Mixin (`mixin` / `:`) | ✅ | ✅ | ✅ | `mixin M : A, B` 冒号列表；三模式均递归合并 mixin（含父 mixin）的字段与方法，且每实例字段初值独立 |
| 泛型类 | ✅ | ✅ | ⚠️ | 可显式写 `Box<int>()`，也可按构造实参推断（`Box(123)`）；静态成员在特化间共享，`Counter<int>.bump()` 与 `Counter.bump()` 等价；约束不接受 `object` 时裸类名调用须写类型实参；类型实参与构造实参不匹配报 `TYPE_ERROR`。VM 构造泛型类时不支持命名参数 |
| `this` / `super` | ✅ | ✅ | ✅ | |
| 枚举 | ✅ | ✅ | ✅ | 含显式值、混合值、常量表达式；`as string` 取成员名，`ToStr()` 为数值；跨枚举 `==` 为 false，排序报 `INVALID_OPERATION_ERROR`。缺失成员报 `NAME_ERROR`，IL 为 `ATTRIBUTE_ERROR` |
| 属性（自动/手写访问器/计算、`get/set/init`、`required`） | ✅ | ✅ | ✅ | 自动属性可带初始化器；短体统一用 `->`（`area:int -> w * h`、`get -> ...`、`set -> ...`）；单独短 getter 归并为计算属性；`init` 仅构造与对象初始化器阶段可写，构造失败不遗留可写状态；计算/只读属性写入三模式统一 `FIELD_NOT_DECLARED_ERROR`；继承链上的 `required` 字段在构造后统一校验并可由基类 `init` 赋值满足；IL 对跨类访问私有/受保护属性在编译期拒绝，解释器/VM 在运行期报 `ACCESS_VIOLATION_ERROR`；`record`/`required` 是正式保留关键字（专用 Token，不能作变量、参数、成员或函数名，无转义写法）；`get/set/init/nameof/dsl` 与调用约定保持上下文关键字，`value` 为访问器隐式参数名，`required` 缺失报 `INVALID_OPERATION_ERROR` |
| 类型不变量（`invariant`） | ✅ | ✅ | ✅ | 仅无继承/mixin/接口实现、非泛型、非抽象的普通类；不变量谓词仅可直读本类直接声明的 `private` 非静态 `int`/`bool` 字段，实例方法规约另支持整数算术、`result` 与同步 `ensures` 的 `old(this.field)` 入口快照；默认构造或同步 `init` 正常完成检查一次，实例方法按入口不变量 → `requires` → 方法体 → `ensures` → 出口不变量执行；构造期禁止泄露 `this`/调用实例方法/属性访问器，禁止通过属性 `set`/`init` 修改受约束字段及声明异步/生成器方法；外部直接写受约束字段被拒绝；`INVARIANT_ERROR` 可捕获、不回滚已有写入；互操作与并发不在保证内；record 不变量另见 `record invariant` 行 |
| 对象初始化器 `Type(args) { member <- value }` | ✅ | ✅ | ✅ | 项按书写顺序执行，重复成员解析期错误，setter 抛错终止后续项并触发 `required` 完整校验；独立语句、空初始化器与泛型初始化器三模式均支持 |
| 记录 `record` | ✅ | ✅ | ✅ | `record Name(fields)` 支持方法、计算属性、泛型身份、按声明身份与字段值相等/哈希、字典键、`with` 浅复制（重复更新解析期错误）、位置解构、`JsonSerialize` / `JsonDeserializeRecord`；记录体存储字段与继承解析期拒绝；记录不变量在构造、`with` 复制与反序列化后校验 |
| 记录不变量（`record invariant`） | ✅ | ✅ | ✅ | 记录主字段声明同形谓词；构造、`with` 复制和 `JsonDeserializeRecord` 对最终记录校验一次，失败抛 `INVARIANT_ERROR` 且原记录及哈希不变；非法/缺失字段沿用 JSON 校验错误 |
| 可辨识联合 `union` | ✅ | ✅ | ✅ | `union` 为上下文关键字；标签无负载为值、有负载为构造器；合成 `init` 校验封闭标签/负载类型并拒绝重复初始化（未知标签、错误负载、重调 `init` 三端 `TypeError`）；值身份含声明、泛型实参与负载，相等/哈希/字典键按 record 规则；跨模块别名/选择性导入保持名义身份；JSON 新版 `$union/$unionId/$typeArgs/$tag/$payload` 以项目/包命名空间+完整相对路径（或独立绝对定位）区分声明与泛型身份，拒绝错误模板/旧格式/截断或未知身份（报 `INVALID_OPERATION_ERROR` 与迁移提示）；显式包名及相对路径不变时项目整体重定位保持身份，无显式包名的项目与独立脚本保留绝对定位，移动须迁移；VM 字节码 v2.2 持久化 `UnionTypeArguments` 与特化标签字段类型；不支持继承/mixin、空声明、重复标签/尾随逗号/`_` |
| 泛型/命名元组与实参展开 | ✅ | ✅ | ✅ | 命名元组名称经赋值、返回、闭包传播并支持成员访问与位置解构；调用实参 `...expr` 位于位置实参尾部（可在命名实参之前），每处只求值一次，支持默认参数、`params` 与命名参数；同名命名实参简写 `label(name:)` 等价 `label(name: name)`，仅已有命名实参入口中标识符冒号后紧跟逗号或右括号时省略，读取调用点同名绑定一次且不回退默认值，`_:`、尾逗号与重复命名绑定拒绝；重复命名绑定 `ARGUMENT_ERROR` |

### 8. 异步编程

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `async` / `await` | ✅ | ⚠️ | ✅ | 支持顶层、`try`/`catch`/`finally`/`using` 及复合表达式内的 `await`；`catch` 过滤条件与 `defer` 内的 `await` 报 `SYNTAX_ERROR`。非 `await` 的异步调用立即启动，`await` 无返回值函数得到 `void`（不同于 `null`）；`await Task.WhenAny(tasks)` 直接得到首个完成任务的结果。异步函数抛出的值经 `await` 后保持原值；返回 `Task` 的宿主方法须显式 `await`。类中的 `async func` 方法不可调用。IL 不支持异步函数 `finally` 内的 `return` |
| 异步生成器 | ✅ | ✅ | ✅ | 可混用 `await` 与 `yield`。VM 恢复异步生成器时阻塞等待，见 [虚拟机模式](#虚拟机模式) |
| `async for-in` | ✅ | ✅ | ✅ | 三模式均支持 `async for pattern in ...` 循环模式与守卫，兼容异步流与普通可枚举集合；迭代同步生成器时提前 `break` 三模式都释放枚举器并执行生成器 `finally` |
| 结构化并发 `async scope { ... }` | ✅ | ✅ | ✅ | 仅异步函数内使用；当前块内直接发起的语言异步调用归最近作用域，外部任务/后台线程/`spawn` 不转移归属；正常结束等待全部子任务，外部队列不受影响；失败/主体抛错/取消/提前退出请求兄弟协作取消并等待全部结束；同一任务只登记一次，正常返回保留返回值；单故障传播原错误、多故障 `AggregateError`（主体故障在前，其余按登记顺序）；嵌套由内向外完成 |
| Task API | ✅ | ✅ | ✅ | 实例方法 `Then` / `Catch` / `Finally` / `ContinueWith` 与静态方法均可用，清单见 [API_REFERENCE.md](./API_REFERENCE.md) |
| `Task.WhenAll` 聚合 | ✅ | ✅ | ✅ | 等待全部结束、按输入槽位收集；单失败传播原记录与载荷，多失败抛 `AggregateError`（`Errors` 仅含失败槽位），纯取消保持组合取消并在 `await` 抛 `OperationCancelledError`；重复任务按多个槽位，回调终态一致且只触发一次 |
| 异步数据流 `ParallelMap` / `Buffer` / `WithCancellation` / `ToListAsync` / `ForEachAsync` | ✅ | ✅ | ✅ | 有界并发与容量背压、有序/无序交付、首故障优先、外部取消、清理错误原样上报；`concurrency`/`capacity` 必须大于 0，回调必须返回任务；构造期校验、创建期零回调。IL/VM 为原生流水线值（VM 的 `async for` 经同步桥接），无解释回退；外部 `CancellationTokenSource` 以资源 id 传入。链式入口 `src.AsAsync()` 支持 `.ParallelMap/.Buffer/.WithCancellation/.ToListAsync/.ForEachAsync` |
| `Task.Retry` / `task.WithTimeout` | ✅ | ✅ | ✅ | 工厂重试区分次数耗尽/谓词拒绝（原样业务错误）、取消（`OPERATION_CANCELLED_ERROR`）、谓词异常（`CUSTOM_ERROR`）；超时与业务错误区分（`TIMEOUT_ERROR`），负超时与非法 attempts 报 `ARGUMENT_ERROR`，已完成任务优先交付并观察迟到故障；旧解释器 `task.Retry(n, delay)` 与 `Thread.Retry`/`WithTimeout` 保持兼容 |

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
| `spawn` | ✅ | ✅ | ✅ | **只创建线程，必须再调用 `Start()` 才会执行**，之后 `Join()` 等待并取回返回值；三种模式一致；对象绑定方法可作入口（`spawn(c.work)`），带额外实参的 `spawn(c.work, 5)` 三模式可用 |
| `Lock(value)` 锁定包装器 | ✅ | ✅ | ✅ | 成员 `Value` / `Get` / `Set` / `Update` / `Increment` / `Decrement` / `Add`；非 `int` 值上增减、`Update` 传非函数抛 `TypeError`，锁在异常后仍可用；其他成员转发给内部值。未知成员：解释器和 IL 报 `ATTRIBUTE_ERROR`，VM 报 `METHOD_NOT_FOUND_ERROR` |
| `Sleep` / `GetCurrentThreadId` / `GetProcessorCount` | ✅ | ✅ | ✅ | 全局函数形式，无需 `Thread.` 前缀 |
| Thread API（静态类） | ✅ | ✅ | ✅ | 三种模式均支持 `Thread.Sleep`、`Thread.CurrentThread`（属性及无参调用）、`Lock` 共享锁变量及 `spawn` 全局上下文同步 |
| Thread 实例方法 `Then` / `Cancel` / `Retry` / `WithTimeout` | ⚠️ | ⚠️ | ✅ | `Retry` 须直接写在 `spawn(...)` 之后，返回的线程仍要 `Start()`；已启动的线程无法取消。`Cancel` 和 IL 的 `Retry` 见 [已登记缺陷](#已登记缺陷) |

### 10. 异常处理

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `try-catch-finally` | ✅ | ⚠️ | ✅ | `finally` 内允许 `return`/`break`/`continue`；异常展开期间只结束 `finally` 体，原异常优先。优先级为异常 > return > break/continue。IL 不支持生成器和异步函数 `finally` 内的 `return` |
| `throw` | ✅ | ✅ | ✅ | 默认绑定抛出原值（`null`、集合、字符串等）；语言错误对象 `Message` 为裸消息、`ErrorCode` 为码、`ToStr()`/`PrintLine` 输出裸消息 |
| 异常类型捕获 / 变量绑定 / 嵌套异常 | ✅ | ✅ | ✅ | 无括号捕获头：`catch`（不绑定变量）、`catch e`、`catch :ZeroDivisionError`、`catch e:ZeroDivisionError`；只写名字始终按绑定处理，与大小写无关；类型匹配按错误类型名与继承链，`catch e:Exception` 兜底非语言异常 |
| 联合捕获 / `where` 过滤 | ✅ | ✅ | ✅ | `catch e:ValueError \| TypeError where cond`、`catch :KeyError \| ValueError` 与 `where 条件` 三模式一致；过滤条件每候选只求值一次，非布尔或过滤抛错按拒绝处理，`await`/`yield` 在过滤条件中仍被拒绝；`_` 已不是捕获头合法写法 |
| `try` / `else` 成功分支 | ✅ | ✅ | ✅ | 至少一个 `catch`、至多一个 `else` 且位于所有 `catch` 之后；仅 `try` 正常完成时进入 `else`，被捕获、未匹配、`return`/`break` 均不进入；三模式一致 |
| 裸 `throw` 重抛 | ✅ | ✅ | ✅ | 仅在 `catch` 体内有效，重抛当前处理器记录；嵌套函数/lambda、`finally`、普通 `try` 体内的裸 `throw` 在解析期报错；重抛保留原始行、帧、备注与 RequestId |
| `throw ... from ...` | ✅ | ✅ | ✅ | `from` 左侧先于右侧求值；显式原因进入 `Cause`，`from null` 表示不关联；左侧失败或右侧失败均不产生部分链；隐式上下文进入 `Context` |
| `throw` 表达式 | ✅ | ✅ | ✅ | 仅限 `??` 末项、三元分支、`switch` 结果位；只支持 `from`（`where` 仅用于 catch 过滤），IL 汇合点与 VM 调用方操作数栈三模式一致 |
| 错误对象构造与成员 | ✅ | ✅ | ✅ | 内置错误按 `message`/`errorCode`（`HttpError` 另含 `statusCode`）构造；`Message`/`ErrorCode`/`Value`/`Type`/`Data`/`Position`/`Line`/`Notes`/`AddNote`/`Format`/`ToDict` 等三模式一致；`Frames` 的帧数因模式而异，VM 跨函数传播时为空；`Exception.Wrap` 包装任意动态值 |
| `AggregateError` | ✅ | ✅ | ✅ | `errors` 须为非空可索引列表/数组，`Errors`/`Count`/`Flatten()` 三模式一致；捕获层次为 `AggregateError` → `Exception`，不匹配 `RuntimeError`，不可作继承父类 |
| `ArgumentError` 参数检查 | ✅ | ✅ | ✅ | `ThrowIfNull`/`ThrowIfEmpty`/`ThrowIfNegative`/`ThrowIfOutOfRange` 三模式可用；失败为 `ARGUMENT_ERROR`，类型不符为 `TYPE_ERROR`，位置为调用点，惰性序列不枚举 |
| 业务异常类 | ✅ | ✅ | ✅ | `class X : RuntimeError` 等可直接继承内置错误；默认构造透传、父类捕获、字段与错误码三模式一致。不同模块的同名异常类各自保持身份，不会误捕获 |

### 11. 模块系统

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| `import` 简单导入 | ✅ | ✅ | ✅ | 标准库（`Math`/`Regex`/`Crypto`/`Csv`/`Time`/`Vector`/`Net` 等）与文件模块均可导入，含 VM 字节码往返；同一模块只执行一次 |
| 命名导入 / 别名导入 / 通配符导入 | ✅ | ✅ | ✅ | 同名符号后导入覆盖先导入，选择性别名按各模块自身导出绑定。经模块别名可以访问函数、变量和 `union`，不能写 `别名.类名()`，类须用选择性导入 |
| 模块注册表 / 加载器 | ✅ | ✅ | ✅ | `ModuleRegistry` / `ModuleLoader` |
| GUI 桌面 UI（`import "Gui"`） | ✅ | ✅ | ✅ | 解释（`-f`）、IL（`-il`/`-c`）与 VM（`-vm` 及字节码往返）均支持，各模式在当前后端执行回调且不回退解释器；无桌面环境可构建视图与操作状态，仅 `Gui.Run` 需要桌面 GUI 组件；列表与字典状态、`Checkbox`/`Select`/`Slider`/`Scroll`/`Table`、异步按钮、后台写状态和 `Gui.OpenWindow` 三模式一致；独立持久化 IL 发行物与 Windows/Linux 真窗待另行验收 |
| 行覆盖率（`--coverage`） | ✅ | ✅ | ✅ | 三种模式的可执行行与是否执行一致，用法见 [CLI_GUIDE](./CLI_GUIDE.md#行覆盖率) |
| 官方按需源码模块（`import "Scope"`） | ✅ | ✅ | ✅ | 官方模块目录注册的语言源码模块，导入后在当前执行会话作用域注册 `object` 的 `Let`/`Also` 扩展方法；未导入会话不可见；三模式按需导入行为一致 |

### 12. 外部互操作

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 原生 C 库（`extern "dll" func`） | ✅ | ✅ | ✅ | 三模式均支持 P/Invoke、调用约定、批量/单函数导入与别名；原生符号在**首次调用时**解析（只声明不调用不报错），缺库/库格式错误报可捕获的 `IO_ERROR`、缺符号报可捕获的 `METHOD_NOT_FOUND_ERROR`（） |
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
| `Print` / `PrintLine` | ✅ | ✅ | ✅ | 集合直接打印与 `.ToStr()` 一致（`[1, 2, 3]` / `{"a": 1}` / `(1, 2, 3)`） |
| `ReadLine` | ✅ | ✅ | ✅ | |
| `ToStr` / `ToInt` / `ToDouble` / `ToBool` | ✅ | ✅ | ✅ | |
| 集合方法（`Add` `Remove` `Count` 等） | ✅ | ✅ | ✅ | |
| 字符串方法（`Length` `ToUpper` `Split` 等） | ✅ | ✅ | ✅ | |
| 字符串安全转换与文本方法（`ToIntOrNull`/`ToDoubleOrNull`/`ToBoolOrNull`/`TryTo*`、`IsBlank`/`EqualsIgnoreCase`/`ContainsIgnoreCase`/`RemovePrefix`/`RemoveSuffix`/`SubstringBefore`/`SubstringAfter`/`Lines`/`Indent`/`Truncate`）与全局 `IsNullOrEmpty`/`IsNullOrWhiteSpace` | ✅ | ✅ | ✅ | 安全转换固定文化、失败返回 null/元组不抛错；空分隔符、负缩进、负截断报 `ARGUMENT_ERROR`；文本操作保持字面反斜杠 |
| 字典安全读写（`GetOrNull`/`TryGetValue`/`TryAdd`/`TryRemove`/`GetOrAdd`） | ✅ | ✅ | ✅ | 缺失键返回 null/false；`TryAdd` 不覆盖已存在键（含值为 null）；`GetOrAdd` 工厂零参仅在缺失时调用一次，异常不插入，重入保留先写入值；旧 `TryGet`/`GetOrElse` 双参立即求值兼容 |
| `JsonSerialize` / `json` | ✅ | ✅ | ✅ | 三模式均支持类实例字段、嵌套字典、列表、数组和标量；`JsonDeserialize("{}")` 三模式 `Count=0` |
| 反射函数与 `TypeLangValue` 实例方法 | ✅ | ✅ | ✅ | 见 [API_REFERENCE.md](./API_REFERENCE.md#24-反射) |
| 惰性序列函数 `Where` / `Select` / `SelectMany` / `Take` / `Skip` / `ToList` / `Any` / `Fold` / `ForEach` | ✅ | ✅ | ✅ | 返回惰性序列或立即消费；回调按需执行、单次来源语义与圆括号惰性推导式一致；`Take`/`Skip` 负数在调用时报 `ARGUMENT_ERROR`；链式入口 `src.AsLazy()`（列表/数组/范围/同步生成器，幂等）及其同名实例方法三模式一致 |
| 惰性序列扩展（`.DistinctBy` / `.MinBy` / `.MaxBy` / `.OrderBy[Descending]` / `.ThenBy[Descending]` / `.CountBy` / `.ToDictionary` / `.ToLookup` / `.WhereNotNull` / `.SelectNotNull` / `.Sum(selector?)` / `.OfType<T>()` / `.Random` / `.Shuffle`） | ✅ | ✅ | ✅ | 仅提供惰性序列链式实例方法（经 `.AsLazy()` 进入），不提供同名全局函数；排序键每个元素每级只计算一次且稳定；`Take(0)` 不消费上游；空源查询返回空结果/`0`；`ToDictionary` 重复键报 `INVALID_OPERATION_ERROR`；`ToLookup` 返回 `Dictionary<K, List<V>>`；`Random`/`Shuffle` 受控随机源可隔离 |
| `DateTime` / `TimeSpan` 值与 `Time` 适配 | ✅ | ✅ | ✅ | `DateTime.Parse/TryParse` 需明确偏移或 `"utc"`/`"local"` 模式，缺失报 `ARGUMENT_ERROR`；固定时钟 `SetClock`/`ClearClock` 按执行上下文隔离，`Today` 取固定时钟自身偏移日期；`UnixTimeMilliseconds` 与 `Ticks` 保持双精度不截断，时长除零报 `ZERO_DIVISION_ERROR`；月末钳制、UTC 比较、负时长 `Duration`；`Time.FormatOffset`/`ConvertTimeBetweenZones` 支持 `DateTime` 值，旧字符串 API 保持不变 |
| 异步序列链式入口 `AsAsync` | ✅ | ✅ | ✅ | 同步/异步序列可 `.AsAsync()` 后链式调用 `ParallelMap`/`Buffer`/`WithCancellation`/`ToListAsync`/`ForEachAsync`；旧全局函数保留 |
| 列表容量函数 `ListWithCapacity` / `ListWithCapacityHint` | ✅ | ✅ | ✅ | `ListWithCapacity(n)` 立即预留、不缩容；`ListWithCapacityHint(expected, min: 4)` 空列表零元素数组、首次按 `min`、渐进增长；负数/非整数报 `ARGUMENT_ERROR`；命名参数在 IL/VM 经原生重排分发 |
| `Result<T, E>` 值组合与捕获（`Result.Capture` / 全局 `CaptureAsync`） | ✅ | ✅ | ✅ | `Ok/Err`、成功 `null`、`GetOrNull/GetOrDefault/GetOrElse/GetOrThrow/Map/FlatMap/OnSuccess/OnFailure` 单次回调与异常传播三模式一致；`Map` 成功保留 `Result<any, E>` 身份与 E，`FlatMap` 校验同一声明身份与兼容 E（相等或任一侧 `any`/`object` 动态边界），不兼容/非 Result 三端 `TypeError`，Err 原对象透传；`Capture`/`CaptureAsync` 仅转换可恢复语言错误，取消（含真实 `CancellationTokenSource` 令牌取消经 `Task.Retry` 收敛的 `OperationCancelledError`）、`OutOfMemoryError`/`RecursionError`/`StackOverflowError`/`InternalError` 与宿主退出（`SystemExit`/`ProcessExit`）继续抛出；`CaptureAsync` 为全局异步入口（类内不支持 async 方法，无 `Result.CaptureAsync` 静态别名），可按函数值引用/高阶传递/直接调用，顶层同名声明优先且模块隔离 |
| 不可变集合（`ToImmutableList` / `ToImmutableDictionary`） | ✅ | ✅ | ✅ | 冻结快照与源容器解耦，`Add`/`SetItem`/`Remove` 返回新快照且旧快照不变；元素浅共享；破坏性 API（`Clear`/`Insert`/`Pop`/`RemoveAt`/`Update`/`AddList`/`TryAdd`/`TryRemove`/`GetOrAdd` 等）三模式统一抛 `InvalidOperationError`；列表 `SetItem` 越界 `IndexError`；`Add(null)` 与对象元素在 VM 保持原值而非转字符串；`ToList`/`ToDict`/`Clone`/`ToMutableCopy` 产生独立可变容器；采用复制基线更新 |
| 作用域扩展 `Let`/`Also`（`import "Scope"` 或用户扩展模块） | ✅ | ✅ | ✅ | 显式回调、`Let` 返回回调结果、`Also` 保持接收者身份、回调只执行一次、`null` 经 `?.` 短路且不调用回调、对象自有成员优先、回调为异步函数时不隐式等待；未导入会话三模式均不可见；`Apply`/`Run` 按计划暂缓 |

### 15. 类型系统

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| 动态类型 / 类型注解 / 类型推断 | ⚠️ | ⚠️ | ⚠️ | 带注解的局部变量在每次赋值时校验。形参、返回值、字段、属性的校验强度仍不一致，见 [已登记缺陷](#已登记缺陷) |
| 透明/字面量/精化/强类型别名（`type` / `distinct`） | ✅ | ✅ | ✅ | 模块级声明；透明别名展开同义且不创建构造器/新身份/重载；字面量类型限定精确标量联合并参与 `switch` 穷尽；精化类型底层仅 `int`/`bool`，谓词仅允许受限标量比较/布尔与 `value`；`distinct` 保留模块声明身份与不可变底层值、仅成员 `Value` 可读，跨模块重命名导入保持身份；循环/冲突诊断在绑定期；同名跨模块别名以内部限定键隔离 |
| 函数类型注解 | ✅ | ✅ | ✅ | 支持 `(T1, T2) -> R`、可空函数类型 `((T) -> R)?`、`async (T) -> R` 与命名函数类型别名；函数类型别名/形参按签名兼容检查，动态回调实参与返回值按声明签名校验 |
| 类型收窄 | ✅ | ✅ | ✅ | 基于稳定绑定、`is`/`is not`/`!(is)`、分支与入口/赋值证据；赋值回 null、可能写回调用、全局变量不缓存证据，catch 入口与不变量边界清除旧证据；仅改善静态诊断/补全，不删除运行期检查 |
| 泛型集合 / 泛型函数 | ✅ | ✅ | ✅ | 三模式均支持泛型集合与泛型函数；泛型函数的类型参数可省略，按实参推断（VM 的推断来源与边界见「泛型函数」行） |
| 泛型类 | ✅ | ✅ | ⚠️ | 可显式写 `Box<int>()`，也可按构造实参推断（`Box(123)`）；静态成员在特化间共享，`Counter<int>.bump()` 与 `Counter.bump()` 等价；约束不接受 `object` 时裸类名调用须写类型实参；类型实参与构造实参不匹配报 `TYPE_ERROR`。VM 构造泛型类时不支持命名参数 |
| 可空类型 / 联合类型 / 交叉类型 | ✅ | ✅ | ✅ | `A \| B` 为匿名联合注解（与命名 `union` 声明独立）；可空联合按成员可空性校验 |
| union 静态穷尽与不可达 | ✅ | ✅ | ✅ | Strict/Checked 对 `switch` 的 union 标签分支报告缺失标签 `O8-EXH-001` 与同标签不可达 `O8-UNR-001`；可空 union 需覆盖 `null`；带守卫/部分负载分支不计覆盖，随后的同标签分支仍报不可达；Dynamic 保持默认不阻止运行 |
| 类型转换 (`as`) | ✅ | ✅ | ✅ | |

### 16. 其他特性

| 特性 | 解释器 | IL | 虚拟机 | 备注 |
|------|--------|-----|--------|------|
| LINQ 查询 | ✅ | ✅ | ✅ | |
| 断言 API（`Assert`） | ✅ | ✅ | ✅ | 24 个静态方法（`Assert.Equal` 等）三模式可用，失败均可被 `try/catch` 捕获；捕获值三模式均为 `AssertionError`（IL 自 2026-12-13 起绑定语言错误对象，`Message`/`ErrorCode`/`typeof` 与解释器/VM 一致）。全局 `Assert(actual, expected)` 在三种模式下都执行检查，失败抛 `AssertionError`，通过返回 `true`。 |
| 测试运行器（`TestRunner`） | ✅ | ✅ | ✅ | 用例函数可为异步函数或返回任务的函数，任务结束后才判定结果；`Describe` 只接受同步函数，否则报 `ARGUMENT_ERROR`；`Each` 参数化用例三模式一致；`Assert.Throws`/`NotThrows` 同样等待任务 |
| 字节码序列化 | ❌ | ❌ | ✅ | `BytecodeFile` / `ConstantPool`；`-compile` 产出、`-execute` 载入，有 CLI 与测试覆盖 |
| 调试器 | ✅ | ❌ | ✅ | 解释器用 `debug-start <文件>`；虚拟机用 `--dap`（标准 DAP，含 VS Code 集成）；IL 可用 .NET 调试器调试生成的 PDB |
| 性能分析器 | ✅ | ✅ | ✅ | 解释器侧 `ProfilerManager`（`profile start/stop`）；IL 用 `-il --perf`（`IlFunctionProfiler`，含函数耗时与分配）；VM 用 `-vm --profile` / `--perf`（`VMProfiler`） |
| 反汇编器 | ❌ | ✅ | ✅ | IL 用 `-il --disasm`（`IlDisassembler`）；VM 用 `-vm --disasm`（字节码 `Disassembler`）；解释器不产出指令序列 |
| WebAPI 服务端 (`Net.WebApiServer`) | ✅ | ✅ | ✅ | 三模式均支持同步与异步语言回调（解释器、IL/`-c`、虚拟机），请求逐个处理：支持 `GET`/`POST`/`PUT`/`DELETE`/`PATCH`、路径参数 `{id}`、查询参数与请求头、`Net.WebApiResponse` 自定义状态码和响应头、`Before`/`After` 中间件与请求内数据、`request.Json()`、JSON/文本/204 响应、400/404/405/413/415/500/503 错误语义、单进程拥有者线程串行回调与优雅停机 |

---

## 已知限制

### 三种模式共同

- 类实例化直接写 `ClassName()` 或 `Box<int>()`，没有 `new` 关键字。
- `spawn` 只创建线程，调用 `Start()` 后才执行，未启动就 `Join()` 会报错。
- `&&`、`||`、`!` 只能用于预编译指令，其他位置用 `and`、`or`、`not`。
- 模块别名可以访问函数、变量和 `union`，不能访问类，即不能写 `别名.类名()`。使用模块中的类须写 `import { 类名 } from "模块"`。
- `catch` 过滤条件和 `defer` 块内不能写 `await`。

### 报错阶段不同

以下错误在 IL 模式于**编译期**报告，程序不会开始执行，也无法用 `try/catch` 捕获；解释器和虚拟机在运行期报告，可以捕获。这是设计差异，不是缺陷。

- 读取未声明的变量或弃元 `_`
- 接收者类型已知时，访问未声明的字段、方法或私有成员
- 函数实参数量不匹配
- 字面量元素与集合注解不符，如 `x:list<int> <- {1, "x"}`
- 选择性导入不存在的符号

`del` 未声明的变量、继承列表中有未知类型时，IL 和虚拟机都在编译期拒绝。

### 已登记缺陷

以下行为与语言设计不符，修复后删除对应行。原因和后续处理见 [统一待办清单](../changes/Todo.md)。“正确”表示该模式符合“应为”一列，“待定”表示正确行为尚未裁定。

每一行都绑定了用例，见 `tests/Catalog/mode-support-bindings.json`；行与用例不一致时测试门禁失败。

| 场景 | 应为 | 解释器 | IL | 虚拟机 |
|------|------|--------|-----|--------|
| **数值** |  |  |  |  |
| `2 ^ 40`、`[2147483647, 1].Sum()` | `OVERFLOW_ERROR` | 错误值 | 错误值 | 错误值 |
| `7 / 0.0` | `ZERO_DIVISION_ERROR` | 正确 | 正确 | `Infinity` |
| `7.5 / 0.0`、`7.5 % 0.0` | `ZERO_DIVISION_ERROR` | 正确 | 正确 | `Infinity`、`NaN` |
| `0.0 ^ -1` | `ZERO_DIVISION_ERROR` | `Infinity` | `Infinity` | `Infinity` |
| `1.0 / 0.0000001` | `10000000` | 报除零 | 正确 | 正确 |
| 枚举作 `/`、`%` 的右操作数 | 按数值计算 | 正确 | 正确 | 报错 |
| `x:double <- 3` 后 `x / 2` | `1.5` | `1` | 正确 | `1` |
| 整数传给 `double` 形参后除以 2 | `1.5` | `1` | 正确 | `1` |
| 正无穷加负无穷 | `NaN` | 报 `OVERFLOW_ERROR` | 报 `OVERFLOW_ERROR` | 正确 |
| **运算符与名称** |  |  |  |  |
| `true or false and false` | `true` | `false` | `false` | `false` |
| `await v() < 5` | 先等待再比较 | 报错 | 报错 | 报错 |
| 在表达式中自增布尔或字符串变量：`c <- b++` | `INVALID_OPERATION_ERROR` | 正确 | 编译失败 | 正确 |
| 数组字面量直接接含三元表达式的下标：`[7, 8][(true ? 1 : 0)]` | `8` | 按切片处理，得到数组 | 同左 | 同左 |
| 三元条件不是布尔值 | `TYPE_ERROR` | 报 `INVALID_OPERATION_ERROR` | 正确 | 按真假值取分支 |
| 函数内 `x:int <- 7` 与全局变量同名 | 声明局部变量 | 改写全局 | 正确 | 改写全局 |
| 函数名重新赋值为 lambda | 调用新值 | 调用旧函数 | 正确 | 调用旧函数 |
| 经模块别名读变量：`a.count` | 当前值 | 导入时的值 | 正确 | 正确 |
| **类型校验**（应为 `TYPE_ERROR`） |  |  |  |  |
| `-> int` 函数返回 `null` | 拒绝 | 正确 | 接受 | 正确 |
| `-> int` 函数返回 `3.7` | 拒绝 | 接受 | 接受 | 正确 |
| `x:int` 形参在函数内改写为字符串 | 拒绝 | 接受 | 正确 | 接受 |
| lambda 形参收到错误类型，含经函数值调用 | 拒绝 | 正确 | 正确 | 接受 |
| `int` 字段 `+<- "x"` | 拒绝 | 正确 | 仅原生存储的字段正确，其余接受；经 `object` 接收者写入字符串时相同，见 [IL 字段写入校验](#il-字段写入校验) | 正确 |
| 向 `static` 的 `int` 字段写字符串 | 拒绝 | 接受 | 接受 | 正确 |
| 向 `int` 属性写字符串 | 拒绝 | 正确 | 正确 | 接受 |
| 向 `list<int>` 变量或字段写 `{"x"}` | 拒绝 | 接受 | 正确 | 正确 |
| 解构写入带约束的变量 | 拒绝，目标不变 | 正确 | 元组、数组、对象解构都接受（`int`、`string` 的元组和数组解构正确） | 对象解构接受 |
| 异步函数形参、默认值不符合注解 | 拒绝 | 接受（别名约束除外） | 正确 | 正确 |
| `int \| string` 变量 `+<- 0.5` | 拒绝 | 接受 | 正确 | 正确 |
| `xs:list<T>` 执行 `xs[0] <- 错误类型` | 拒绝 | 部分元素类型接受 | 接受 | 接受 |
| `list<int?>`、`list<int \| string>` 按索引写入合法值 | 保留原值 | `null` 变为 `0`，字符串报错 | 正确 | 正确 |
| 枚举写入 `int` 变量或形参 | 拒绝 | 正确 | 接受，得到枚举的整数值 | 正确 |
| `type Number <- int` 作形参类型 | 等同 `int` | 正确 | 转为 `double` | 正确 |
| 类名为单个大写字母时的类型校验 | 拒绝其他类型 | 正确 | 接受 | 正确 |
| **类与接口** |  |  |  |  |
| 类中的 `async func` 方法 | 可调用 | 报错 | 报错 | 报错 |
| 调用接口类型形参的方法 | 可调用 | 正确 | 报错 | 正确 |
| 经未注解的变量调用私有方法 | 拒绝 | 正确 | 可调用 | 首个实参是该类实例时可调用 |
| 调用私有方法的错误码 | `ACCESS_VIOLATION_ERROR` | `ATTRIBUTE_ERROR` | 正确 | 正确 |
| 类没有实现接口方法 | 拒绝实例化 | 可实例化，调用时才报错 | 同左 | 同左 |
| 直接实例化接口或 mixin | `NAME_ERROR` | 可实例化 | 正确 | 正确 |
| 读取不存在的枚举成员 | `NAME_ERROR` | 正确 | `ATTRIBUTE_ERROR` | 正确 |
| 元组解构得到的类实例，再读取成员 | 正常 | 正确 | 报没有该成员 | 正确 |
| 泛型类构造使用命名参数：`Box<int>(v: 3)` | 可构造 | 正确 | 正确 | 报缺少参数 |
| 派生类以不同参数类型声明同名方法 | 按参数匹配 | 报错 | 正确 | 报错 |
| 静态字段默认值为非常量表达式 | 创建时求值 | 正确 | 引用顶层变量时报错 | 编译失败 |
| mixin 字段默认值为非常量表达式 | 创建时求值 | 正确 | 正确 | 编译失败 |
| `Pair<int,string>()` 的 `is Pair` | `true` | 正确 | 正确 | `false` |
| **函数与推导式** |  |  |  |  |
| 默认值引用其他形参 | `NAME_ERROR` | 正确 | 接受 | 正确 |
| 默认值为 `null` | 可省略该实参 | 正确 | 正确 | 报缺少参数 |
| 默认参数与 `params` 同时出现 | 默认值生效 | 报缺少参数 | 正确 | 报缺少参数 |
| 在 `finally` 内声明并调用块体 lambda | 正常 | 正确 | 报 `RUNTIME_ERROR` | 正确 |
| 在生成器内调用扩展方法 | 正常 | 报没有该成员 | 正确 | 正确 |
| 在异步函数内调用内置类型的扩展方法 | 正常 | 正确 | 正确 | 报没有该方法 |
| 在类方法内调用泛型函数 | 正常 | 正确 | 正确 | 编译失败 |
| 异步函数内联合类型变量赋值 | 接受匹配分支 | 报 `TYPE_ERROR` | 正确 | 正确 |
| 生成器内 `select` 的发送分支 | 输出发送分支 | 输出缺失 | 正确 | 正确 |
| 推导式的元素为函数调用 | 返回全部元素 | 正确 | 正确 | 结果为空 |
| 函数外的 `yield` | `SYNTAX_ERROR` | 忽略 | 编译期报错，没有错误码 | 忽略 |
| **模块与互操作** |  |  |  |  |
| 模块内未导入的函数与入口函数同名 | 互不影响 | 报 `DUPLICATE_NAME_ERROR` | 正确 | 正确 |
| 模块函数内的生成器 | 正常 | 正确 | 正确 | 抛出 .NET 异常 |
| 模块函数内的 `using` | 释放资源 | 见 `Dispose()` 一行 | 正确 | 不释放 |
| 模块函数内使用 `Task` | 可用 | 报 `NAME_ERROR` | 正确 | 正确 |
| 导入模块中的预编译指令 | 正常预处理 | 报 `SYNTAX_ERROR` | 报 `SYNTAX_ERROR` | 报 `SYNTAX_ERROR` |
| 模块函数内调用 `extern` 函数 | 正常 | 报参数错误 | 正确 | 报 `NAME_ERROR` |
| 含 `extern` 的程序保存为字节码 | 可保存 | — | — | 编译失败 |
| `list<int>` 字段的默认值为列表，程序保存为字节码 | 可保存 | — | — | 编译失败 |
| 在函数内使用 DSL 块 | 正常 | 报 `DSL_PLUGIN_NOT_FOUND` | 正确 | 正确 |
| 列表推导式的元素为 lambda | 每轮各自捕获 | 正确 | 编译失败 | 都得到最后一个值 |
| 字典推导式的值为 lambda | 每轮各自捕获 | 正确 | 编译失败 | 正确 |
| 列表推导式的循环变量与外层变量同名 | 外层变量不变 | 正确 | 正确 | 外层变量被覆盖 |
| **资源、线程与错误** |  |  |  |  |
| `using` 释放大写的 `Dispose()` | 调用一次 | 不调用 | 正确 | 正确 |
| `using` 块内首次声明的变量 | 块外不可见 | 可见 | 正确 | 可见 |
| 生成器内的 `defer` | 迭代结束时执行 | 不执行 | 编译失败 | 产出首个值前执行 |
| 生成器内的 `using` | 执行主体并释放 | 主体的输出丢失 | 正确 | 正确 |
| `spawn(f).Retry(n)` | 失败后重试 | 正确 | 不重试 | 正确 |
| 启动前 `Cancel()`，再 `Start()` | 待定 | 照常执行 | 照常执行 | `Start()` 报错 |
| `del` 在 `defer`、实例方法、静态方法内 | 可正常删除 | 正确 | 编译失败 | 正确 |
| `finally` 内循环的 `continue`/`break` | 正常控制循环 | 正确 | 报 `RUNTIME_ERROR` | 正确 |
| `finally` 内嵌套 `try`/`finally` | 正常执行 | 正确 | IL 校验失败 | 正确 |
| 无限递归 | 可捕获的错误 | 正确 | 进程终止 | 正确 |
| `Assert.Throws(() -> { Assert.True(false) })` | 待定 | 通过 | 通过 | 抛出 `ASSERTION_ERROR` |
| `TestRunner.RunTest` 失败结果的 `r["errorMessage"].Contains("x")` | `true` | 正确 | 正确 | 报错 |
| 类型值方法、数组 `Set` 等参数个数不符，`Task.Delay(-5)`，或等待 `Task.FromException("x")` | 语言级错误 | 抛出 .NET 异常 | 正确 | 正确 |
| `int(null)`、`GetEnv(null)`、`Exec(null)` 等 | 拒绝 | 仅 `GetEnv` 接受 | 接受 | 接受 |
| `Compiler("func g() { return 41 }")` 后调用 `g()` | 解释模式可用，其他模式不支持 | 报 `INVALID_OPERATION_ERROR` | 不支持 | 不支持 |
| 个别内置方法多传或少传参数（如元组 `ToStr(1)`） | 拒绝 | 字典 `GetValue()`、`SetItem("k")` 接受 | 元组 `ToStr(1)` 接受 | 正确 |
| `GetMemberInfo` 返回的方法形参数量 | 不含 `this` | 正确 | 正确 | 多计一个 |
| 等待已取消的异步序列 | `OPERATION_CANCELLED_ERROR` | 抛出 .NET 异常 | `RUNTIME_ERROR` | 正确 |
| **宿主模块调用** |  |  |  |  |
| 超过 7 个元素的元组传给 `Serialization.MsgPackToJson` | 输出平铺数组 | 报错 | 报错 | 输出右嵌套数组 |
| 给宿主只读属性赋值：`response.Status <- 500` | 报错 | 静默忽略 | 正确 | 正确 |
| 选择性导入的宿主函数使用命名实参：`MsgPackToJson(obj: 1)` | 可调用 | 正确 | 正确 | `NAME_ERROR` |
| **错误位置** |  |  |  |  |
| 形参或属性类型错误的行号 | 调用或写入所在行 | 正确 | 声明所在行 | 正确 |
| 运算、字段写入、解构等错误的行号 | 出错语句所在行 | 操作数或成员的定义行，或没有行号 | 正确 | 正确 |
| 条件、遍历、解构类型错误的行号 | 出错语句所在行 | 正确 | 没有行号 | 部分没有行号 |
| 内置函数报错的行号 | 调用所在行 | 没有行号 | 正确 | 正确 |
| 使用未声明的变量、列表字面量元素类型不符 | 带错误码 | 正确 | 编译期报错，没有错误码 | 正确 |
| 异步按钮抛出字符串，未捕获时的行号 | 出错语句所在行 | 函数声明所在行 | `await` 之后为该 `await` 所在行 | 正确 |
| **待定** |  |  |  |  |
| 函数体内声明类 | 待定 | 可用 | 报 `NAME_ERROR` | 可用 |
| `ShowValues` 的转储输出格式 | 待定 | 仅 Debug 构建输出类型名 | 无输出 | 无输出 |
| 按方法调用属性 `TaskScheduler.Default()` | 待定 | `ATTRIBUTE_ERROR` | 编译失败 | 接受 |

### 解释器模式

- 没有编译期优化，计算密集型脚本应选用其他模式。
- `await using`、`async scope` 等待异步任务时占用工作线程。

### IL 模式

`-il` / `-c` 与 `build-dll` 共用 Roslyn 后端。`--dump-csharp` / `--emit-csharp` 查看生成的源码，`--no-cache` 关闭编译缓存。

- 赋给无函数类型目标变量的 lambda 须标注形参类型；文件或局部作用域中赋给唯一且参数数量匹配的函数类型目标时可省略形参注解，由目标签名提供上下文。函数、方法和直接作实参的 lambda 可省略注解，省略后走动态分派，性能较低。
- 不支持 Python / JavaScript 动态脚本 `extern`，编译期拒绝。原生 C 库、托管 C# DLL 与托管库导入均可用。
- 不支持在生成器或异步函数的 `finally` 内 `return`，编译期拒绝。
- 类型错误的文案与其他模式不同，例如字段写入 `null` 时报“变量 'x' 赋值类型不匹配”。应按错误码断言。

#### IL 字段写入校验

经 `object` 接收者写入（`o.x <- "s"`）和复合赋值（`p.x +<- "x"`）时，IL 只校验原生存储的字段，其余字段会接受错误类型。接收者类型已知的直接赋值 `p.x <- "s"` 在下列实测情形中都报 `TYPE_ERROR`。

| `int` 字段所在的情形 | IL 结果 | 依据 |
|---|---|---|
| 普通类，初值为整数字面量（含负数） | 报 `TYPE_ERROR` | 实测 |
| 无初值（含在 `init` 中赋值），或初值为表达式、函数调用 | 接受 | 实测 |
| 子类重复声明的同名字段 | 接受 | 实测 |
| 泛型类、含混入的类、带 `invariant` 的类、业务异常类、类名为单个大写字母的类 | 接受 | 实测 |
| 与含混入的子类同在一棵继承树的父类 | 接受 | 实测 |
| `record`、跨模块同名的类、被其他模块继承的类、与类型别名同名的类 | 预计接受 | 按源码推断，未实测 |

表中未列全所有情形。解释器和虚拟机在上述实测情形中都报 `TYPE_ERROR`。另外实测：

- 无初值的 `bool` 字段经 `object` 写入时同样接受；无初值的 `string` 和类类型字段可以原生存储，会报 `TYPE_ERROR`。
- `{"x": "s"} as 类` 写入 `int` 字段时规则相同：初值为字面量时报 `TYPE_ERROR`，无初值或初值为表达式时接受。另外两种模式都拒绝，但错误类型不同：解释器为 `NullReferenceError`，虚拟机为 `CastError`。

### 虚拟机模式

- 异步生成器恢复时阻塞等待体内的 `await`，`await using` 等待释放时占用工作线程。
- 泛型类构造不支持命名参数，如 `Box<int>(v: 3)`。
- 部分错误的文案前缀不同，例如“Sqrt 方法调用失败”。应按错误码断言。
- Python / JavaScript `extern` 依赖宿主环境。
- 调试用 `Old8Lang.App --dap`，性能分析用 `-vm --profile` / `--perf`，反汇编用 `-vm --disasm`。

### 函数规约与类型不变量边界

- **函数规约支持形态**：仅显式 `func`、同步、块体、无装饰器/泛型/`params`/弃元形参的顶层具名函数或普通类实例方法（静态方法拒绝）；返回类型须显式 `:int`/`:bool`，构造函数 `init` 可省略返回类型且没有 `result`。嵌套函数、表达式体、旧式 `-> 类型`、接口方法、`extern`、异步与生成器组合明确报不支持。
- **谓词受限**：允许 `int`/`bool` 字面量（含负整数字面量）、形参、`ensures` 中的 `result`、括号、`not`、短路 `and` 与 `or`、同型 `==`/`!=`、整数 `>`/`<`/`>=`/`<=`，以及整数 `+`/`-`/`*` 与一元负号；类实例方法子句另可直读本类直接声明的 `private` 非静态标量字段，并在同步 `ensures` 中使用 `old(this.field)` 入口快照。禁止函数调用、属性 getter、索引、赋值、lambda、全局/闭包读取；谓词必须严格为 `bool`。声明绑定失败在 `dynamic`/`checked`/`strict` 所有级别均拒绝（`O8-CONTRACT-003`）。
- **静态判定边界**：仅对同文件、目标唯一的直接调用代入已知字面量、默认值、局部已知标量（含简单算术）检查 `requires`；会被循环、异常路径、嵌套闭包或其他函数改写的变量按未知处理，已知不可达的分支不报告；对无分支/返回区间与受限谓词检查 `ensures`（含 `result` 与入口快照），循环与类/记录不变量按各自声明期规则执行；`checked` 报告警告，`strict` 在执行前拒绝，未知保持运行时检查。跨模块推断、一般终止性证明与任意定理证明未实现；静态已满足的调用仍保留运行时检查。
- **类型不变量边界**：普通类不变量仅适用于无继承/mixin/接口实现、非泛型、非抽象的类，字段须为本类直接声明的 `private` 非静态 `int`/`bool` 字段；派生自带不变量的类、属性访问器写受约束字段、构造期泄露 `this`/调用实例方法、异步/生成器方法均拒绝；record 不变量在构造、`with` 与反序列化后按记录自身规则校验。不变量失败不回滚已有字段写入；直接字段读取不触发检查；解释器/VM 的等待仍受各自 worker 线程模型限制，外部互操作、并发可见性与跨线程时序不在保证范围。
- **存储格式**：虚拟机字节码 2.3 持久化函数规约、所属类不变量与类声明不变量；重载后继续检查并保留源码位置，旧版本加载器按既有策略拒绝较新版本字节码。
- **字节码中的源位置**：`-compile` 在 2.3 可选尾部段保存每条指令的行列，`-execute` 报错的行列与 `-vm` 直接执行一致，但错误位置处不显示主脚本的文件名（该段不保存源文件路径）。没有在运行时解析导入模块时也没有源码片段；导入过模块时，主脚本的错误可能显示该模块的片段（`-vm` 同样如此），应以行列为准。格式版本不变，新旧加载器可互读：旧文件没有该段，运行期错误仍为 `0:0`，重新编译后才有行号；该段损坏时拒绝加载。

### 候选语言扩展（01–17）边界（2026-12-23）

- **类型别名与跨模块**：模块内别名按声明位置生成内部限定键；`from ... as` 重命名导入保持原声明身份，平铺导入遇到不同声明同名别名报绑定冲突；精化谓词首版仅支持受限标量表达式；强类型别名仅不可变标量。
- **Result 后缀传播**：适用于显式返回内置 `Result<T,E>` 的同步普通函数/方法与具名普通异步函数，目标限当前函数单个局部变量；表达式必须是赋值右端末尾 `?`；异步只接受同步 Result 或 `(await read())?`，不隐式等待 Task；生成器、lambda、类/接口异步方法、类构造器、清理块、字段/索引/解构/全局目标、非内置 Result 或用户同名 union 拒绝，详见语法 §9.4。
- **`await using` 清理等待模型**：三模式均在正常、异常、取消和提前退出路径等待 `DisposeAsync()` 恰好一次并支持双故障聚合；**解释器与 VM 在工作线程上同步等待释放任务，不是无阻塞挂起**；IL 路径为原生异步状态机。取消与清理同时失败时保留取消错误与清理失败。
- **`async scope`**：只跟踪当前块内直接发起的语言异步调用；外部已有任务、原生线程、`spawn` 不自动归属；块内首次声明的变量仅块内可见；不响应协作取消的任务无法强制终止，不得声称已退出。
- **VM/IL 产物别名表快照**：VM 2.3 字节码可选尾部段在无别名时保持既有布局，有别名时快照声明并在执行前恢复；IL 生成入口内嵌别名描述登记，支持独立进程重新加载；复杂未满足受限谓词的别名仍按绑定期诊断拒绝。
- **LSP/静态证据**：上下文关键字高亮/补全覆盖循环与记录 `invariant`、别名精化 `value`、`old`（仅同步类方法 `ensures`）、`scope`/`comptime`；类型别名符号映射为 Document/Workspace/Completion 的 TypeAlias/Struct/Class；仅静态分析可判定时报告确定性违反，未知保持运行期检查。

### GUI 桌面模块

- `import "Gui"` 在解释模式（`-f`）、IL 模式（`-il` / `-c`）与 VM 模式（`-vm` 及字节码 `.o8c` 序列化往返）下均可用。三个后端各自通过原生调用上下文执行 `Body` 与按钮回调，不会静默回退到解释器。
- 只有 `Gui.Run` 会打开窗口，且需要带 GUI 组件的桌面环境；普通脚本、模板列举、模板帮助与纯逻辑测试不初始化图形平台。命令行发行版内置 Avalonia 桌面适配器；缺少适配器的宿主调用 `Gui.Run` 会报明确错误（`未注册 Gui 桌面适配器`）。
- 单次运行：`Gui.Run` 在 GUI 主线程进入同步事件循环；禁止嵌套调用、同一进程第二次运行、已有桌面事件循环时调用，以及异步 `Body`。其他窗口用 `Gui.OpenWindow` 打开。
- 渲染期间禁止创建或写入 `Gui.State`；后台线程可以写状态，刷新转到 GUI 主线程。同步的长回调会阻塞 UI，异步按钮在等待期间不会；异步动作与界面回调并行，共用的普通变量需要脚本自行保护。回调或渲染错误停止后续事件、关闭窗口并在 `Gui.Run` 边界用原异常信息重新抛出；已关闭会话忽略旧回调。
- 状态写入驱动整棵 `Body` 重新计算并合并同事件内的多次写入；字符串输入只在实际文本变化时写回绑定；键重复在同级刷新更新前报错。
- 独立持久化 IL 发行物（`PersistedIlCompiler`）与 Windows / Linux 真实桌面窗口尚未完成独立验收，暂不声明支持。macOS 真窗自动化测试已参数化覆盖 `-f` / `-il` / `-c` / `-vm`，需在授予系统辅助功能权限的交互桌面会话中执行。

### 扩展库宿主专用入口

`Database` / `Serialization` / `MachineLearning` 三个扩展库经宿主反射绑定，三种模式行为一致。
下列入口需要宿主 CLR 实参，语言侧**无法构造**，调用会得到可被 `try/catch` 捕获的
`ARGUMENT_ERROR`（消息注明「仅供宿主 C# 调用」）：

| 模块 | 宿主专用入口 | 原因 |
|------|--------------|------|
| `Database` | `Insert` / `Update` / `Delete(entity)`、`QueryAll` / `QueryById(entityType)` | entity 必须是带 `[Table]` / `[Key]` 标注的宿主 CLR 类实例，entityType 必须是 `System.Type`；语言侧的字典/列表/类实例与类型名都不是 CLR 实体（IL 动态生成的模式类也没有属性），无法参与 ORM 映射。语言侧请用 `Database.Table`，三种模式一致 |
| `Serialization` | `ProtobufSerialize` 等全部 Protobuf 入口；`MsgPackDeserialize` / `MsgPackDeserializeFromFile` 的可选参数 `targetType`（省略即可在语言侧使用） | 需要宿主 `System.Type`；语言侧 `GetType("X")` 交给宿主时只是类型名字符串，Protobuf 还要求 protoc 生成的 `IMessage` 类型 |
| `MachineLearning` | 无 | 「加载 → 拆分 → 训练 → 评估 → 保存 → 加载」全链路可由语言调用 |

`MachineLearning` 的补充约定：二分类训练器在绑定层把标签列规范化为 Boolean（数值非零即真、
文本按 `"true"`/`"false"`），CSV 的 `Single` 0/1 标签可直接训练；所有训练方法返回不透明的
`MlModelHandle`（不再按 `TransformerChain` 的集合语义展开成列表），语言侧只能观察类型名或把它
传回 Evaluate / SaveModel。

`Database.ExecuteQuery` 返回的行是 Dapper 的 `DapperRow`（只显式实现 `IDictionary<string, object>`）；
运行时按条目转换为语言字典（只读泛型字典 `IReadOnlyDictionary<,>` 同样可转换），
`rows[0]["Name"]` 可直接取值，三种模式一致。

### 原文嵌入 DSL

- 插件只在 `o8package.json` 的 `old8lang.plugins` 中显式启用，版本取自同文件 `References`；
  只读取已还原的包（项目 `packages/` 与 `~/.old8lang/packages/`），运行时不自动安装或联网。
- `-s` 不加载、不校验、不实例化插件；编辑器中的 DSL 检查由语言服务器在受信任的项目中单独提供，见
  [DEVELOPER_TOOLS](./DEVELOPER_TOOLS.md#dsl-插件支持)。没有启用插件时求值期报 `DSL_PLUGIN_NOT_FOUND`，
  不会退回解释器或其他进程级注册。
- `-il`、`-vm`、`-compile` + `-execute` 均在全新进程按项目配置解析插件；VM 字节码序列化后
  仍可重载执行，不依赖编译进程对象。
- `build-dll` 生成的可执行产物会嵌入插件包依赖，并在新进程启动时按本机已还原包解析插件；
  产物运行不读取 `o8package.json`，缺少包时以「DSL 插件配置无效」退出。插件工厂实现
  `IDslPluginModuleProvider` 时，其导出模块随插件自动装配，三种模式与产物行为一致。
- 插件包目录中的普通依赖 DLL 由宿主按包目录解析（契约程序集仍用宿主身份）；
  `libs/Old8Lang.SonqelraDsl` 已按此形态在解释、IL、虚拟机三模式与 `-compile`/`-execute`
  下可用：摘要与导出目录语义一致，Sonqelra 诊断映射回宿主源位置。

---

## 测试覆盖

运行方式与门禁见 [测试指南](./TESTING_GUIDE.md)。三模式行为由 `tests/Old8Lang.Tests.Conformance/` 验证。

## 推荐使用策略

| 场景 | 推荐模式 | 理由 |
|------|---------|------|
| 开发调试、快速原型 | 解释器 `-f` | 启动最快，动态特性最完整 |
| 性能敏感的生产环境 | IL 模式 `-il` | 运行性能最高 |
| 跨平台分发、序列化、调试工具 | 虚拟机 `-vm` | 字节码可序列化，带反汇编器与性能分析器 |

## 相关文档

- [语法文档](./Old8Lang_Grammar.md) - 各语法的完整说明与模式标记
- [EBNF 规范](./Old8Lang.ebnf) - 形式化语法定义
- [API 模式实现对比](./API_Mode_Comparison.md) - 三种模式的内部实现机制差异
- [API 参考](./API_REFERENCE.md) - 全局函数、实例方法与标准库模块
- [统一待办清单](../changes/Todo.md) - 未完成项与待复核问题
- [开发流程](./DEVELOPMENT_WORKFLOW.md) - 新语法如何依次落进三种模式
