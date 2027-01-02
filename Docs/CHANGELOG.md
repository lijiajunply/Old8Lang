# 更新记录

本文档**只记录语法与 API 的变更**，且只做精简介绍。
实现细节、重构、测试调整、文档整理都**不在此列**——那些看 git log。
收录范围与写法见 [AGENTS.md 的 CHANGELOG 规则](../AGENTS.md#changelog-规则)。

各特性的模式支持现状见 [MODE_SUPPORT.md](./MODE_SUPPORT.md)，
完整语法见 [Old8Lang_Grammar.md](./Old8Lang_Grammar.md)，API 见 [API_REFERENCE.md](./API_REFERENCE.md)。

---

## 2027-01-02

**语法**

- Result 传播改为赋值绑定运算符 `v <-? expr` / `v:T <-? expr`，支持同步与异步（可直接写 `v <-? await read()`）；移除旧后缀写法 `v <- expr?`，不保留兼容与迁移提示。
- 类、接口、Mixin、Record 与抽象类支持 `async func` 实例/静态方法；`async func init` 解析期拒绝；`await using` 可直接使用 `async func DisposeAsync()`。
- 新增 `or` 模式（`|`）：用于 `switch` 分支、`is` 匹配与嵌套结构模式元素，要求各分支绑定相同变量名集合。
- 函数、Lambda、异步函数与方法形参支持元组/对象/列表解构（含嵌套、`_`、元素/整体类型注解与整体默认值）；解构形参仅支持位置传参。
- `const` 作为类型位置注解表示只读绑定，三模式统一拒绝写入与删除；`const` 仍可作普通标识符。
- 内置测试装饰器 `@test` / `@beforeEach` / `@afterEach` 在三模式登记并按执行会话隔离；`@test` 支持异步函数。
- 原生 `Set<T>` 与 `Bytes`：`Set` 支持构造/成员/集合运算/遍历/`.AsLazy()`/相等哈希/JSON；`Bytes` 为不可变字节序列，支持索引、切片、拼接、Hex/Base64/UTF-8 转换与 `in`/迭代。

**API**

- 新增 `Path`（`Join`/`Combine`/`Normalize`/`DirName`/`BaseName`/`Extension`/`WithoutExtension`/`IsAbsolute`/`RelativeTo`/`SeparatorText`）、`Log`（分级日志、结构化字段、`text`/`json`、输出目标与会话隔离）与 `Args`（标志/选项/位置参数/帮助文本，默认读取脚本运行期实参）标准库模块。
- `File`、`Regex`、`Math` 新增现代简洁别名（`File.Read`/`Write`/`Append`/`Exists`/`Delete`、`Regex.IsMatch`/`Match`/`Matches`/`Replace`/`Split`、`Math.PI`/`Math.E`），旧名保留兼容。
- 新增并发资源对象入口 `Mutex()`、`Semaphore(initial, max)`、`Channel(capacity?)`、`AtomicInt(value)`、`ReadWriteLock()`、`CountDownLatch(count)`、`CyclicBarrier(parties)`，支持 `using` 自动释放与 `select` 对象/整数通道 ID 互通；原全局并发函数保持兼容。
- `Bytes` 接入 `File.WriteBytes`/`ReadBytes`/`AppendBytes`、`Crypto.*Bytes`（`Sha256Bytes`/`Sha512Bytes`/`HmacSha256Bytes`/`AesEncryptBytes`/`AesDecryptBytes`/`Base64EncodeBytes`/`Base64DecodeBytes`/`XorBytes`）、`Net.WebSocketClient.SendBinaryAsync` 与 `Serialization` 二进制接口，旧整数列表入参保持兼容。
- `Result.CaptureAsync` 静态入口与全局 `CaptureAsync` 等价可用。
- 新增 CLI `test` 子命令：`old8 test [--mode f|il|vm] [--filter 关键字] [路径...]` 递归运行 `*_test.old8` / `*.test.old8`，失败时以非零状态退出；文件命令支持 `--` 分隔将尾部实参传给 `Args`。
- 异步生成器在 `await` 处挂起时不阻塞调用线程，提前退出或取消时仍执行清理 `finally`。
- 浏览器 Playground 支持 `async` / `await` 与 `Task.Delay` / `FromResult` / `WhenAll` / `WhenAny`、`TaskCompletionSource`、`CaptureAsync` 等安全异步原语，以及 `import "Gui"` 的右侧「预览（GUI）」交互面板；关闭窗口后继续执行 `Gui.Run` 后续语句，点击停止会取消交互会话。阻塞等待、线程、异步序列、异步生成器与 extern/native 仍在执行前拒绝。
- 新增 CLI 全局 GUI 选项 `--gui <avalonia|web>`、`--gui-port <1..65535>`、`--no-open` 与环境变量 `OLD8_GUI_BACKEND`；`web` 后端通过本机回环 HTTP/WebSocket 提供浏览器 GUI 宿主。
- `Old8Lang.Playground.Core` 公开 `RunAsync` 与经过上限/结构校验的 `.o8c` 入口 `RunBytecodeAsync`；`Gui.Run` 签名保持同步 `void`。

---

## 2027-01-01

**语法**

- 不同模块的同名类按声明区分，方法内带类型注解的同名局部变量遮蔽字段。
- 解释器支持类内异步生成器，提前退出会执行 `defer`。IL 支持在 `using` 内 `yield`。递归字段初始化和生成器嵌套过深时可捕获 `RECURSION_ERROR`。

**API**

- `check` 对签名已知的函数类型变量直接调用检查位置实参数量与类型。

- `check` 新增 `--explain-performance`（需同时显式 `--target il` 或 `--target vm`）：输出按文件和位置定位的静态性能提示与覆盖范围，不运行脚本、不改变普通诊断/退出码/契约导出，`strict` 下也不计为错误；支持 `IL01`/`IL02`/`VM01`/`VM02`/`U01` 原因编号。

---

## 2026-12-31

**语法**

- 接口实现不完整的类在三种模式实例化时即报 `TYPE_ERROR`，错误定位到类声明行；直接实例化接口或 mixin 报 `NAME_ERROR`。
- 类中声明的 `async func` 方法在三种模式都可调用并可 `await` 结果；泛型类方法的返回类型按实际类型实参检查。
- 私有和受保护方法访问控制按调用点所在类判定，跨类访问在三种模式都报 `ACCESS_VIOLATION_ERROR`。
- 选择性模块导入只引入指定符号，模块内同名的其他函数不再与主脚本声明冲突。
- `using` 在生成器、模块函数与推导式中按预期顺序释放资源；推导式在 IL 模式逐轮捕获循环变量，VM 推导式与 LINQ 连续求值互不影响。
- 静态字段初值引用顶层变量、函数或构造类时，在顶层定义完成后首次访问才求值；求值异常可在 `try/catch` 中捕获，失败后下次访问会重试。
- `defer`/`finally` 中的 `del`、`break`、`continue` 与嵌套 `try` 在 IL 模式可用；静态方法和函数体内的 `del` 保持删除语义。
- 接口类型形参调用方法、泛型类命名实参构造与默认值引用其他形参在 IL/VM 的错误定位和拒绝时机与解释器一致。
- 八元及以上元组传给宿主、泛型类未写类型实参的推断、`is` 泛型判型与 `using` 资源隔离在三种模式一致。
- Lambda 块体中的 `yield` 在解释器按生成器处理；`x <- "s"` 后的 `x++` 三模式统一报 `INVALID_OPERATION_ERROR`。
- 字典 `as` 类写入错误类型统一报 `TYPE_ERROR`；`double` 字段写入整数时转换为 `double`（`x / 2` 得 `1.5`）。
- 具名函数在声明后被重新赋值为其他函数、Lambda 或不可调用值时，调用按最新绑定解析，不再直连旧函数体；不可调用时报 `TYPE_ERROR`。
- 浮点 `/`、`%` 的除数为 `±0.0` 以及零的负数次幂在三种模式统一报 `ZERO_DIVISION_ERROR`；整数负幂不再截断为 `0`。
- 不可变列表 `SetItem(i, null)` 在无注解和可空元素列表保留 `null`；显式非可空 `list<int>` 仍沿用 `null` 转为 `0` 的既有规则。
- 联合类型注解中的集合元素与类型别名列表按声明校验；`int` 列表赋给 `list<double>` 或传入 `list<double>` 形参时元素转换为 `double`，且不修改原列表。
- IL 模式对带泛型注解集合字面量的元素类型错误按 `TYPE_ERROR` 报告，与运行期错误码一致。
- 函数类型变量调用实参数量不符与 IL 内置函数参数个数不符统一报 `ARGUMENT_ERROR`；缺失扩展方法与未重载运算符分别报 `ATTRIBUTE_ERROR` / `INVALID_OPERATION_ERROR`。
- 类与接口声明的空泛型参数列表在解析期报 `SYNTAX_ERROR`。
- 整数最小值对 `-1` 取余三模式均得 `0`；整数最小值除以 `-1` 在解释器与 VM 报 `OVERFLOW_ERROR`（与 IL 一致）。

**API**

- `using` 释放阶段可读写全局/模块变量，释放异常向外传播并在主体已有异常时取代之；`using` 块内声明的变量块外不可见。
- `ToStr` 等无参内置方法传入多余实参时，IL 模式与解释器/VM 一样抛出语言错误。
- VM 模式下 `TestRunner.RunTest` 返回值与解释器一致，可直接按字符串访问错误信息；选择性导入的宿主原生函数支持命名参数。
- 直接 `await` 宿主任务超时/取消报告 `TaskCanceledException` 对应的 `RUNTIME_ERROR`，不会误报为脚本操作取消。
- 宿主任务超时/取消后读取 `.Result` 报 `OPERATION_CANCELLED_ERROR` 并保留宿主异常消息；VM 宿主任务的 `typeof` 返回 `Task`，`Task.WhenAll`/`Task.WhenAny` 接受宿主任务。
- 递归过深在 IL 模式也会抛出可被 `catch` 捕获的 `RECURSION_ERROR`，不再终止进程。
- `Task.Run`、`Filter` 等回调抛出的字符串保持原值，不泄漏宿主包装类型。
- GUI 异步按钮回调抛出的字符串错误在解释器与 IL 模式定位到实际 `throw` 行。
- 导入模块后主脚本错误的源码上下文恢复为入口脚本；无实参语句调用报错定位到调用行。
- VM 宿主实例方法支持命名实参（含乱序与省略可选形参），IL 宿主回调签名支持逐参默认值与生成器标记；`Task.WhenAll`/`WhenAny`、失败任务 `.Result`、`list<list<T>>` 与字典推导等集合 API 在三种模式的错误码和类型行为一致。
- 原生列表 `Add`/`SetItem` 按元素类型注解校验，支持用户类与 `list<double>` 元素；`List.Add` 返回加入的元素。`Task` 结果在宿主与脚本间转换保留原值，`using` 会等待异步 `Dispose` 完成并传播其中的异常。
- 空模块不再导入预设内建静态类；`protected` 成员可在派生类内跨模块访问（含 `?.` 调用），基类方法调用派生类重写保持虚派发。
- `-compile` 生成的字节码升级到 2.7，记录被重绑定函数名；2.6 及更早的 `.o8c` 仍可读取执行，重新编译后函数重绑定才在字节码中保留。

---

## 2026-12-30

**语法**

- 整数非负次幂超出 32 位范围时抛出 `OVERFLOW_ERROR`。
- `yield` 只能用于函数、Lambda 或异步流，其他位置在解析时报错。
- `async scope` 必须带花括号语句块，函数的泛型参数列表不能为空。
- 导入模块会处理预编译指令并继承主脚本符号；模块内定义仅作用于该模块。
- `await` 先结合成员访问、调用和索引，再参与二元运算；对等待结果索引时使用 `(await task)[i]`。
- 逻辑运算符现在按 `and`、`xor`、`or` 从高到低结合；依赖旧的同级左结合顺序时请显式加括号。
- 函数、方法和 lambda 的函数体内不再允许类声明，解析时报告 `SYNTAX_ERROR`。
- 解释器的浮点除法和取余、IL 模式的浮点取余接受非零的极小除数。

**API**

- 整数集合 `Sum()` 超出 32 位范围时抛出 `OVERFLOW_ERROR`；混合浮点数时按浮点计算。
- `-s` 语法检查支持预处理指令和 `-D <SYMBOL>`，仍只解析代码。
- CSV 读取和转换保留带引号字段中的换行，支持与写出结果往返。
- `Assert.Throws` 不再吞掉回调中的断言失败，而是原样传播。
- `TaskScheduler.Default` 作为方法调用时会报错；属性读取保持可用。
- 线程在启动前取消后不会执行主体，`Join()` 立即返回。

---

## 2026-12-28

**语法**

- 同名命名实参 `label(name:)` 等价 `label(name: name)`；已有同名绑定时，旧的漏值错误成为合法调用。编辑器可展开为显式写法，并分别重命名标签或调用点值，歧义光标须先展开。
- 显式返回内置 `Result<T,E>` 的具名普通异步函数也可使用单局部 Result 传播：同步 Result 或 `(await read())?`，`await read()?` 提示加括号，`read()?` 不隐式等待 Task；Err 按声明提前返回，异常和取消保持原语义，清理与显式 `return` 一致。

**API**

- VM 在递归过深时抛出可由 `catch` 捕获的 `RecursionError`（`RECURSION_ERROR`）。可用深度取决于平台和调用方式。

---

## 2026-12-25（解释器与虚拟机的整数溢出）

**语法**

- 解释器与虚拟机模式中两个 `int` 的 `+`、`-`、`*`、一元负号、`++`、`--`、复合赋值及最小值除以 `-1` 溢出时抛可捕获的 `OVERFLOW_ERROR`，不再回绕、提升为 `double` 或 `Int64`。混合 `double`、超范围整数字面量和浮点 `Infinity` 的行为不变；写入失败时变量保持原值。

---

## 2026-12-25（字节码保留错误行列）

**API**

- `-compile` 生成的 `.o8c` 保留源码行列：`-execute` 时错误的位置和 `e.Line`、`e.Column` 与 `-vm` 直接执行一致，不再为 0。旧 `.o8c` 仍可执行，重新编译后才有行列。

---

## 2026-12-25（Net 模块接受语言函数与集合）

**API**

- `WebSocketClient` 的六个 `Set...Handler` 方法在三种模式中都可传入 Old8Lang 函数（含 `async`）；错误处理函数收到错误值，二进制处理函数收到整数数组。
- `WebSocketClient.SendBinaryAsync` 接受 `0..255` 的整数列表或数组，`HttpWebClient.UploadFilesAsync` 接受字符串列表或数组，`additionalFields` 等字符串字典参数可直接传入字典；元素类型不符时报 `ARGUMENT_ERROR`。
- `WebSocketClient` 的消息处理函数出错后，`IsConnected` 变为 `false`，错误交给错误处理函数，未设置时由 `DisposeAsync` 报告。

---

## 2026-12-25（虚拟机原生调用的错误）

**API**

- 虚拟机模式中，内置函数、`Task` 等静态类和宿主对象的方法因实参或状态无效而失败时，抛出可捕获的语言错误，带错误码和调用位置，不再是 .NET 异常。例如 `GetField(5, "x")` 报 `INVALID_OPERATION_ERROR`。
- 虚拟机模式中，内置函数的参数个数不符时报 `ARGUMENT_ERROR`，与解释器一致；IL 模式仍为 `INVALID_OPERATION_ERROR`。
- 虚拟机模式中，`Task.Run`、`Task.StartNew` 的函数抛出 `ValueError` 等错误时，`await` 后得到原类型，不再是 `CustomError`；等待已取消的 `ToListAsync`、`ForEachAsync` 时报 `OPERATION_CANCELLED_ERROR`。

---

## 2026-12-25（命令行参数检查）

**API**

- `-f`、`-il`、`-vm`、`-s` 的文件不存在时报告“文件不存在”，不再把路径当作源码解析。`-f` 仍可直接执行源码文本。
- **不兼容**：`--log-level`、`--perf-output`、`--disasm-filter`、`--break` 和 `run --mode` 的取值缺失或无效时返回 1，不再忽略后继续执行。
- `publish` 与 `pack` 使用相同的包名规则，识别 `o8package.json` 的 `name`；没有包名，或包名会使产物写到输出目录之外时报错。

---

## 2026-12-25（异步抛出、`Map` 回调与宿主异步方法）

**语法**

- 虚拟机模式的异步函数 `throw` 任意值，`await` 后 `catch` 得到原值，不再变为 `CustomError`，与另外两种模式一致。原来读取 `e.Message` 的脚本须改用 `e`，或抛出 `ValueError("...")` 等错误对象。

**API**

- **不兼容**：解释器和 IL 模式调用返回 `Task` 的宿主方法（如 `client.GetAsync(x)`）时不再自动等待，与虚拟机模式一致。原来的 `response <- client.GetAsync(x)` 改为 `response <- await client.GetAsync(x)`，或先 `r <- client.GetAsync(x)`，再 `response <- await r`。
- 虚拟机模式 `await` 宿主方法返回的 `Task<T>` 时得到其结果，不再得到 `null`。
- `Map` 的回调抛出的值在三种模式下都原样传给调用方，不再包装为 `InvalidOperationError`。

---

## 2026-12-24（IL 整数溢出与后缀更新）

**语法**

- IL 模式两个 `int` 运算（`+`、`-`、`*`、一元负号、`++`、`--`、复合赋值、最小值除以 `-1`）溢出时抛可捕获的 `OVERFLOW_ERROR`，不再回绕或提升为 `double`；需要更大范围时使用 `double`。解释器与 VM 行为不变。
- IL 模式的 `b <- a++` / `b <- a--` 支持带 `int`、`double` 注解或推断为这两种类型的变量。
- IL 模式经 `object` 接收者、反射或 `字典 as 类` 向 `int`、`bool`、`char`、`string` 及类类型字段写入不匹配的值时报 `TYPE_ERROR`，不再静默接受。前两种写法与另外两种模式一致；`字典 as 类` 三种模式都拒绝，但解释器报 `NullReferenceError`，虚拟机报 `CastError`。仅对原生存储的字段生效，无初值或初值不是字面量的 `int` 字段、泛型类的字段等仍会接受，见 [IL 字段写入校验](./MODE_SUPPORT.md#il-字段写入校验)。
- IL 模式把枚举值写入 `int` 字段时报 `TYPE_ERROR`，与另外两种模式一致；写入 `int` 变量或形参时得到其整数值，不再崩溃。
- IL 模式中，直接调用顶层 lambda 时实参类型错误的位置指向调用处，遍历中修改列表的错误指向 `for` 语句。
- IL 模式中字符串大小比较可赋给 `bool` 变量；`string` 变量接收与 `null` 的拼接结果时得到 `"null"` 文本，与另外两种模式一致。

---

## 2026-12-24（整数与浮点数混合运算）

**语法**

- 修正 `int` 除以 `double`、`int` 对 `double` 取模的结果：`7 / 2.0` 在解释模式得 `3.5`，`7 % 2.5` 三种模式都得 `2`。
- 虚拟机模式支持 `int` 与 `double` 混合取模，除数为零时报除零错误；解释模式的 `7 / 0.0` 同样改为报错。

---

## 2026-12-24（IL 与 VM 覆盖率）

**API**

- `--coverage <文件>` 可与 `-il`、`-c`、`-vm` 一起使用，结果与解释模式一致。
- `extension`、`enum`、`type` 声明不再计入可执行行。

---

## 2026-12-24（DSL 编辑器集成）

**API**

- DSL 插件可以实现 `IDslLanguageService`，为桌面 IDE 和 VS Code 提供错误检查、补全、悬停和高亮。插件只在使用者信任的项目中加载。现有插件无需修改。

---

## 2026-12-24（异步回调与 GUI 多窗口）

**API**

- `Net.WebApiServer` 的处理器、`Before`、`After` 可以是异步函数或返回任务，请求仍逐个处理。停止时最多等待异步处理器 5 秒。
- `Gui.Button` 的动作可以是异步函数，等待期间界面可以继续操作，同一按钮不会重复执行。
- 后台线程可以写 `Gui.State`，不再报错并关闭窗口。
- 新增 `Gui.OpenWindow(title, body)`，返回带 `Close()`、`IsOpen` 的窗口对象。
- VM 模式的异步函数中可以调用需要回调的模块方法，如 `Gui.Button`、`Gui.OpenWindow`；异步函数返回循环引用时报错，不再使进程崩溃。

---

## 2026-12-24（中间件、单表操作、GUI 控件与覆盖率）

**语法**

- 数组中靠后的元素包含列表推导式时不再报语法错误，如 `[a, f([x for x in items])]`。
- 解释模式下函数体内可以使用列表推导式，结果中的类实例保留原类型，循环变量不再覆盖外层同名变量。

**API**

- `Net.WebApiServer` 新增 `Before`、`After`；请求对象新增 `Set`、`Get`；`Net.WebApiResponse` 新增 `Status`、`Header`、`SetHeader`。
- 新增 `Database.Table(conn, name, key?)`，提供 `Insert`、`Update`、`Delete`、`Find`、`All`、`Where`，行可以是字典或类实例。
- `Serialization.MsgPackSerialize` 等入口接受类和记录的实例，写入公开字段与属性。`DeepClone` 传入类实例报 `ARGUMENT_ERROR`。
- `Gui.State` 支持列表和字典；`Bind()` 支持布尔和数值；新增 `Gui.Checkbox`、`Gui.Select`、`Gui.Slider`、`Gui.Scroll`、`Gui.Table`。
- 解释模式新增 `--coverage <文件>`，输出 Cobertura 行覆盖率报告。
- 类实例转 JSON 的结果三种模式一致：IL 输出继承的公开字段；VM 不再输出基类的私有和受保护字段，元组输出为数组；解释模式的 `JsonSerializeToFile` 正确输出类实例和元组。
- 解释模式下，标准库方法原样返回的类实例和函数可以继续使用。

---

## 2026-12-24（官方模块基础能力）

**API**

- `Net.WebApiServer` 新增 `Put`、`Delete`、`Patch` 和路径参数。**此前按字面匹配的 `/users/{id}` 现在表示参数。** 含空格或中文的路径可以直接匹配。
- 路由请求对象新增 `Param`、`Query`、`Header`；新增 `Net.WebApiResponse(status, body?, headers?)`，用于自定义状态码和响应头。
- `Serialization.MsgPackDeserialize` / `MsgPackDeserializeFromFile` 的 `targetType` 改为可选，省略时还原为列表、字典和标量，语言侧可直接使用。
- 新增参数化测试 `TestRunner.Each(testName, cases, testAction)`，每组数据可用 `用例ID#序号` 单独运行。
- 命令行新增 `--test-junit <文件>`，输出 JUnit XML 报告。
- 标准库模块方法返回 `null` 时（如没有匹配的 `Regex.RegexMatch`），语言侧得到 `null`，可以用 `== null` 和 `??` 判断，打印时显示 `null` 而不是空字符串；传给模块方法的字典和元组中的 `null` 不再变成空对象。
- 解释模式下测试脚本因未捕获的 `throw` 退出时，测试完成事件的状态为 `failed`，与 IL、VM 一致。

---

## 2026-12-23（官方模块缺陷修复）

**API**

- `TestRunner.It` / `Test` / `RunTest` 与 `Assert.Throws` / `NotThrows` 接受异步函数，并等待函数返回的任务结束后再判定，三模式一致。**此前未等待任务而误报通过的测试现在会失败。**
- `TestRunner.Describe` 只接受同步函数，传入异步函数或返回任务的函数报 `ARGUMENT_ERROR`。
- IL 模式下 `Net.WebApiServer` 注册异步处理器时报 `ARGUMENT_ERROR`，与解释器、虚拟机一致，不再等到请求时返回 500。
- IL 模式下把类实例传给 `Database.Insert` / `Update` / `Delete` 报 `ARGUMENT_ERROR`，与另外两种模式一致。
- 宿主 ORM 的 `Insert` 支持回填 MySQL 与 PostgreSQL 的自增主键。

---

## 2026-12-23（17 项候选语言扩展）

**语法**

- 新增字典推导式 `{键: 值 for ... if ...}`、字典展开 `{...a, "k": v}` 与同向链式比较 `a < b <= c`；混向比较和混入 `in`/`is` 的连续比较报错。
- 新增模块级 `type` / `distinct` 声明（透明别名、字面量类型、精化类型与强类型别名）、泛型默认类型 `class Box<T <- string>` 与函数类型 `(T) -> U`；静态分析支持局部类型收窄。
- 新增 Result 后缀传播 `v <- expr?`，仅可用于显式返回内置 `Result<T, E>` 的同步函数或方法赋值右端；`Err` 沿正常返回路径传播且不写入目标。
- 新增 `async scope { ... }` 结构化并发块与 `await using` 异步资源语句；资源须提供零参 `DisposeAsync()`，成功、异常、提前退出和取消都等待释放一次。
- 规约谓词支持整数加、减、乘与一元负号及 `old(...)` 入口快照；新增 `while ... invariant { ... }` 循环不变量、`record` 类型不变量与 `comptime` 编译期计算表达式。`comptime -1` 折叠负数，`comptime - 1` 保留同名变量的减法语义。

**API**

- 规约静态验证在 `checked` 下对确定违反给出警告、`strict` 下阻止执行，确定满足与未知不报告；动态模式不产生契约静态诊断。
- `await using` 支持多层逆序释放；主体与清理同时失败时抛出 `AggregateError`（主体在前），取消与清理双失败保留 `OperationCancelledError` 与清理错误，三模式错误文案一致。
- `Result<T, E>` 错误类型不一致、非内置 Result 或同名用户联合类型在传播时报类型错误；动态边界由目标 Result 构造检查载荷，目标仅允许当前函数单个局部变量。

---

## 2026-12-23（语法精简与循环模式）

**语法**

- 具名函数统一为 `func name(参数):返回类型`，返回类型只写参数列表后的 `:类型`，块体直接写 `{ ... }`，单表达式体写 `-> 表达式`；删除省略 `func` 的声明与 `-> 类型 { ... }` 写法。Lambda 返回注解同样写在参数列表后；类型注解支持 `[T]` 数组与 `(T) -> U` 函数类型。
- 形参默认值统一用 `<-`，与类型注解独立：`port <- 8080` 不约束实参类型，`port:int <- 8080` 才按 `int` 校验。
- 循环头直接写模式：`for (k, v) in pairs`、`for Result.Ok(x) in results`、对象/列表/类型模式与 `if` 守卫；`while` 复用条件绑定，裸 `is T` 仍是类型测试，绑定写 `v is n:T`。
- 捕获头改为名字在前的无括号形式：`catch e`、`catch :KeyError`、`catch e:ValueError | TypeError`，省略变量不创建绑定；不再接受 `catch (e)`、`catch _:T` 等旧写法。
- 匹配表达式只保留 `switch`，`default` 表示唯一且末位的无条件兜底；类、接口、mixin 继承统一为冒号列表 `: B, I, M`，位于 `where` 之前；删除 `match`、继承语境的 `extends`/`implements`/`with`、`if ... then ... else`、属性 `=>`、逻辑别名 `&&`/`||`/`!` 与 `where T:new`（只留 `new()`）。
- 构造方法只认类内非静态 `func init(...)`，只允许块体且不能声明返回类型；属性短体与访问器统一使用 `->`。
- 对象模式读取属性 getter 且 getter 异常向循环外传播；循环模式变量每轮独立并遮蔽同名外层绑定，跨模块 union 按声明身份匹配，字符范围/字符字面量模式可用。
- 无注解默认形参保持动态类型；`(T) -> U` 函数类型只接受函数值；`switch` 允许带守卫的 `case _ if 条件`，守卫为假时继续尝试后续分支。
- 对象模式读取类实例属性/字段时执行访问控制，IL 与解释器、VM 一致拒绝外部读取 private/protected 成员。

---

## 2026-12-22（IL 后端切换为 Roslyn C# 14 转译）

**API**

- `-il` / `-c` 与 `build-dll` 统一使用 C# 14 转译 + Roslyn 编译后端：`build-dll` 输出标准 Portable `.pdb`，内存执行与持久化产物共用同一管线；旧手写 `ILGenerator.Emit` 引擎与 `--il-engine legacy` 退役（`--il-engine` 仅保留 `roslyn` 兼容取值）。
- `-il` 新增 `--no-cache`（关闭 L1 内存 / L2 磁盘编译缓存）、`--dump-csharp` 与 `--emit-csharp <路径>`（输出实际编译的 C# 14 源码，含 `#line` 源码映射）；`-il` 默认启用 Roslyn 编译缓存，L2 目录可通过 `O8_IL_CACHE_DIR` 配置。

---

## 2026-12-21（函数规约与类型不变量）

**语法**

- 新增上下文关键字 `requires` / `ensures` / `invariant` / `result`：函数签名可声明前置与后置条件，类体可声明类型不变量；规约谓词仅允许受限标量比较与布尔运算，实例方法/不变量可直读本类私有标量字段。
- 三模式（解释 / IL / 虚拟机）在函数入口、正常出口及类型不变量边界强制执行已声明规约；**新增可捕获错误** `PRECONDITION_ERROR`、`POSTCONDITION_ERROR`、`INVARIANT_ERROR`，异常退出保留原异常并跳过 `ensures`。

**API**

- 新增静态诊断 `O8-CONTRACT-001/002/003`（前置条件、后置条件、声明绑定），`--type-check checked` 报告警告、`strict` 在执行前拒绝，未知情况保留运行时检查。
- `check` 新增 `--emit-contracts <json文件>`：不执行脚本，导出带 `schemaVersion` 的函数规约与类型不变量 JSON；失败时返回非零并保留旧文件。

## 2026-12-21（Todo 存量问题修复）

**语法**

- 数字字面量支持下划线分隔符：`_` 只能位于两个数字之间，整数的十进制、小数部分与科学计数法指数均适用；连续、尾随及紧邻小数点/指数符号的下划线在词法阶段报 `SYNTAX_ERROR`。

**API**

- `Task.WhenAny` 返回首个完成任务的结果（多个已完成按输入顺序），空任务列表抛 `InvalidOperationError`，首个失败/取消按语言错误映射，其余任务保持原状态。
- `Exec` / `exec` 明确为仅解释模式执行的 Old8Lang 动态代码入口；IL 与虚拟机模式为合法无操作，系统命令统一使用 `OS.Process(code)`。
- 枚举形参不再隐式接受原始整数（三模式报 `TYPE_ERROR`）；`as` 转换失败返回 `null`，直接以枚举名调用构造报 `InvalidOperationError`。

## 2026-12-19（桌面 IDE 键位预设与补全接受）

**API**

- 桌面 IDE 快捷键预设统一为 VS Code（默认）与 VS（Visual Studio 2022 General），`navigation.shortcutPreset` 写入 `vscode`/`vs`，旧 `old8Lang`/`visualStudio` 自动迁移，设置页、菜单、命令面板、工具栏与速查表继续由同一绑定表派生。
- 桌面 IDE 补全弹窗打开时按 Enter 直接接受当前高亮候选（默认首项），Tab 同样接受；无候选时 Enter 关闭补全并换行。

## 2026-12-18（第四阶段语言演进）

**语法**

- 新增上下文关键字 `union`：`union Name<T> { Empty Value(field:T) }` 声明封闭可辨识联合类型，支持命名标签构造（`LoadState<string>.Done("x")`）、不可变值身份相等/哈希/字典键、严格 `$union/$unionId/$typeArgs/$tag/$payload` JSON 往返（项目/包命名空间+完整相对路径或独立绝对定位区分声明与泛型身份，旧格式/截断身份明确拒绝并提示迁移）、跨模块名义身份与泛型特化；匹配新增 union 标签模式 `case LoadState<string>.Done(x)`，支持穷尽性/不可达诊断（`O8-EXH-001` / `O8-UNR-001`）。
- 语句级复合赋值统一迁为尾部带 `-` 拼写：`??<-`、`+<-`、`-<-`、`*<-`、`/<-`、`%<-`，替代此前 `??<`、`+<`、`-<`、`*<`、`/<`、`%<`，不保留旧拼写别名；`??<-` 仍仅左侧为语言 `null` 时求值并写回右侧，目标接收者/键/旧值只求值一次。

**API**

- 新增内置 `Result<T, E>` 值（`Ok`/`Err`）及 `IsSuccess` / `IsFailure` / `GetOrNull` / `GetOrDefault` / `GetOrElse` / `GetOrThrow` / `Map` / `FlatMap` / `OnSuccess` / `OnFailure`；新增 `Result.Capture(action)` 与全局 `CaptureAsync(action)`（可按函数值引用/高阶传递/直接调用，同名用户声明优先且模块隔离），仅转换可恢复语言错误，取消、内部/致命故障与宿主退出继续抛出；`Map` 成功保留 `Result<any, E>`，`FlatMap` 校验回调 Result 声明身份与兼容 E（相等或任一侧 `any`/`object`）。
- 新增不可变集合入口 `ToImmutableList()` / `ToImmutableDictionary()` 及 `Add` / `SetItem` / `Remove` 返回新冻结快照的方法；冻结容器禁止原地修改（`InvalidOperationError`），`ToList`/`ToDict`/`Clone`/`ToMutableCopy` 返回独立可变容器。
- 新增官方按需模块 `import "Scope"`，导入后在当前会话提供 `object` 扩展方法 `Let` / `Also`；扩展声明按执行会话隔离，不再污染同进程其他脚本；`Apply`/`Run` 暂缓。

## 2026-12-18（第三阶段语言检查与编辑工具接入）

**语法**

- `match` / `switch` 的常量模式支持枚举成员（如 `case Color.Red -> ...`）及枚举成员守卫（`case Color.Red if cond -> ...`），三模式结果一致。
- 新增文件头配置 `#!typecheck dynamic|checked|strict`；默认 `dynamic` 保持原有行为。
- 新增语义诊断编号 `O8-TYPE-001/002/003`、`O8-NULL-001`、`O8-EXH-001`、`O8-UNR-001`、`O8-MODE-001`、`O8-SEM-003` 与配置诊断 `O8-CONFIG-001`。

**API**

- 新增命令行 `check` 子命令（无执行语义检查，可用 `--target f|il|vm` 指定目标后端）；`-f`/`-il`/`-vm`/`-c` 支持 `--type-check dynamic|checked|strict`，原有 `--no-type-check` 映射到 `dynamic`，显式 CLI 配置优先于文件头与项目配置；`-s` 仍为纯语法解析。
- `o8package.json` 支持 `old8lang.typeCheck` / `type-check` 配置检查级别；无效或冲突配置报告 `O8-CONFIG-001`，`strict` 下的确定契约错误在执行前阻止运行。
- 语言服务器在现有诊断、补全、签名帮助、悬停、内联类型提示、代码操作与重命名中接入第三阶段语义结果：提供集合回调成员补全、record/具名元组重命名，以及缺少分支、空值守卫、安全访问、缺少必填字段、显式动态类型等版本化修复；模式切换会重新分析已打开文档，过期文档版本与只读文件不写入修复。

## 2026-12-17（第二阶段语言演进）

**语法**

- `record` 与 `required` 为正式保留关键字，不能再用作变量、参数、成员或函数名（不提供转义写法）；`get`/`set`/`init`/`nameof`/`dsl` 与调用约定继续按上下文关键字识别。
- 类支持自动属性、手写 `get`/`set`/`init` 访问器、`=>` 计算属性与 `required` 必填属性；对象初始化器 `Type(args) { member <- value }` 按顺序初始化并校验必填项。
- 新增 `record Name(fields)` 声明：按声明身份与字段值比较相等、可作字典键、`with { ... }` 浅复制、位置解构及 JSON 往返；记录体不允许存储字段或继承。
- 元组支持命名元素 `(name: value, ...)` 并随赋值/返回/闭包传播；函数调用支持尾部实参展开 `...expr`（可位于命名实参之前）并与默认值、`params`、命名参数组合使用。

**API**

- 惰性序列新增链式实例方法 `DistinctBy`、`MinBy`、`MaxBy`、`OrderBy`/`OrderByDescending`、`ThenBy`/`ThenByDescending`、`CountBy`、`ToDictionary`、`ToLookup`、`WhereNotNull`、`SelectNotNull`、`Sum(selector)`、`OfType<T>()`、`Random`、`Shuffle`，经 `.AsLazy()` 调用，不新增同名全局函数。
- 新增全局 `DateTime` / `TimeSpan` 值与 `DateTime.Now/UtcNow/Today/Parse/TryParse/SetClock/ClearClock`、日期运算与时区/格式化、`TimeSpan` 构造与时长运算；`Time` 模块新增 `FormatOffset`、`ConvertTimeBetweenZones`，旧字符串接口保留。
- 新增 `Task.Retry(factory, attempts, delay, shouldRetry, token?)` 与 `task.WithTimeout(ms)`，区分业务失败、取消与超时；新增 `JsonDeserializeRecord(json, template)`。

## 2026-12-17（第一阶段开发体验）

**语法**

- 新增语句级复合赋值（现拼写 `??<-`、`+<-`、`-<-`、`*<-`、`/<-`、`%<-`，初始拼写已于 2026-12-18 统一迁移）与安全索引 `?[`；`??<-` 仅在左值为语言 `null` 时写回右侧，安全索引在接收者为空时短路得到 `null`（不计算索引表达式），接收者非空时缺键/越界仍按普通索引报错。
- 函数声明支持 `func name(params):ReturnType -> expr` 表达式体写法（复用既有 `->`，原 `-> ReturnType { ... }` 保留）；新增 `nameof(expr)`；`if` 条件支持 `is` 模式绑定，绑定仅在成功匹配后的条件/分支可见。
- 字符串模板 `$"..."` 支持格式说明与对齐 `{expr:format}`、`{expr,width}`、`{expr,width:format}`、`{{`/`}}` 转义，以及顶层表达式的三元、切片、命名参数调用；新增原始字符串 `"""..."""` 与原始模板 `$"""..."""`，按结束行定界符缩进统一去缩进、反斜杠按字面保留、CRLF/CR 归一为 LF；`dsl` 原始块不做去缩进、归一或插值。

**API**

- 新增惰性序列链式入口 `.AsLazy()`（列表/数组/范围/同步生成器，幂等）及 `.Where/.Select/.SelectMany/.Take/.Skip/.ToList/.Any/.Fold/.ForEach` 实例方法；异步入口 `.AsAsync()` 及 `.ParallelMap/.Buffer/.WithCancellation/.ToListAsync/.ForEachAsync` 链式方法；原全局函数保留。
- 新增全局 `IsNullOrEmpty` / `IsNullOrWhiteSpace`；字符串新增 `ToIntOrNull` / `ToDoubleOrNull` / `ToBoolOrNull`、`TryToInt` / `TryToDouble` / `TryToBool`、`IsBlank`、`EqualsIgnoreCase`、`ContainsIgnoreCase`、`RemovePrefix`、`RemoveSuffix`、`SubstringBefore`、`SubstringAfter`、`Lines`、`Indent`、`Truncate`；字典新增 `GetOrNull`、`TryGetValue`、`TryAdd`、`TryRemove`、`GetOrAdd`（旧 `TryGet`/`GetOrElse` 语义不变）。

## 2026-12-17（管道预览语法退役）

**语法**

- 移除预览管道运算符 `|>`；原先的管道链请改用普通嵌套调用或分步赋值，其余全局函数与参数形式不变。

## 2026-12-16（异常语法与 API 增强）

**语法**

- `throw` 语句支持裸 `throw` 重抛当前捕获、`throw 值 from 原因` 显式关联原因（`from null` 表示不关联）；`??` 末项、三元分支及 `match`/`switch` 结果位支持有值 `throw` 表达式。
- `catch` 头支持联合类型 `catch (ValueError | TypeError e)`、省略变量或 `_` 弃元、`where 条件` 过滤；`try` 新增 `else` 成功分支，只在 `try` 正常完成时执行。

**API**

- 错误对象提供 `ErrorCode`、`Message`、`Value`、`Type`、`Data`、`Position`、`Line`、`Column`、`Cause`、`Context`、`GetChain()`、`GetRootCause()`、`Frames`、`Notes`、`AddNote()`、`Timestamp`、`RequestId`、`Suggestion`、`Format()`、`ToDict()`；内置错误按 `message`/`errorCode`（`HttpError` 另含 `statusCode`）构造。`Frames` 在解释/IL 模式返回调用帧；VM 仅在异常于当前函数直接抛出时返回 1 帧，跨函数传播时为空列表。
- 新增 `Exception.Wrap(value)`，把任意动态值包装为可读取上述成员的错误对象。
- 新增 `AggregateError(message, errors)`：`errors` 须为非空可索引列表或数组，`Errors` 返回直接成员快照，`Count` 为直接成员数，`Flatten()` 深度优先展开并检测环；捕获层次为 `AggregateError` → `Exception`，不可再被继承。
- `ArgumentError` 新增 `ThrowIfNull` / `ThrowIfEmpty` / `ThrowIfNegative` / `ThrowIfOutOfRange` 静态检查方法。
- 业务异常类可直接继承内置错误类型（如 `class PaymentError : RuntimeError`），沿用父类捕获、错误码与字段。两个模块声明同名业务异常类并通过模块别名导入时，三模式各自保持模块身份；已知限制：选择性别名导入两个模块的同名类时解释器报重复定义，且选择性别名导入后未导入的原类名在解释器 `catch` 中仍可命中（IL/VM 只认别名）。
- `Task.WhenAll` 的 `await` 结果按输入槽位收集：全成功保持输入顺序，单失败传播原记录与载荷，多失败抛出 `AggregateError`（`Errors` 只含失败槽位），纯取消保持任务取消并抛 `OperationCancelledError`；经 `Then` / `ContinueWith` / `Finally` 派生的任务保持相同取消终态。旧代码若只捕获首个错误，需先接 `AggregateError` 再遍历 `Errors`。

## 2026-12-15（Gui 多后端支持）

**API**

- `Gui` 模块在解释模式（`-f`）之外新增支持 IL 模式（`-il` / `-c`）与 VM 模式（`-vm` 及字节码 `.o8c` 序列化往返），`Body` 与按钮动作均由当前执行后端同步执行，`old8lang new gui` 生成的同一份源码可直接跨三模式运行。

## 2026-12-15（Rider 式开发体验）

**API**

- 诊断新增稳定规则编号 `O8-SEM-001` / `O8-SEM-002` / `O8-SYN-001` / `O8-SYN-002` / `O8-MODE-001`；VS Code 新增 `old8lang.diagnostics.rules` 按编号覆盖严重级别。
- LSP 代码动作按 `context.only` 精确筛选并提供禁用原因；新增整理导入、同规则批量修复、纯字面量局部内联与只读输入提取，无法安全改写时不提供编辑。
- LSP 引用镜头计数排除声明并支持完整去重位置；新增 `old8lang/inspectProject` 可取消项目检查、`old8lang/changeSignatureImpact` 签名影响预览与非导出无逃逸函数的受限参数改名。
- 桌面 IDE 新增位置后退/前进/最后编辑/最近位置、调用与类型层次、项目检查与取消、查看签名影响命令，以及参数提示、推断类型提示、引用 CodeLens、高亮、折叠、链接、语义令牌和诊断级别设置；`OLD8LANG_IDE_DATA_ROOT` 可隔离桌面数据根。
- VS Code 扩展新增 `old8lang.mode`、`old8lang.editor.parameterHints`、`old8lang.editor.inferredTypes`、`old8lang.editor.codeLensReferences` 配置，以及“检查项目”“取消项目检查”“查看签名影响与参数改名预览”命令。

## 2026-12-15（远程项目模板包）

**API**

- `old8lang new install <包ID[@版本]>` 与 `old8lang new update [包ID]` 支持从 `Old8Lang.PackageManager.Server` 远程下载、校验签名与发布者信任、原源更新及精确版本回退；新增 `--registry` / `--api-key` 选项、全局配置 `trustedTemplatePublishers` 与环境变量 `OLD8LANG_TRUSTED_TEMPLATE_PUBLISHERS`，且与普通项目依赖缓存和类型隔离。
- `old8lang publish` 支持在含 `o8templates.json` 的纯模板包目录直接打包、签名并发布为模板包。

## 2026-12-15（编辑器错误定位）

**API**

设置 `OLD8_EDITOR_DIAGNOSTICS=1` 后，CLI 执行文件或检查语法时会为可定位的错误额外输出一行文件路径和从 1 开始的行列，便于编辑器跳转。

## 2026-12-15（持久解释会话）

**API**

- CLI 新增 `old8lang session`：stdin/stdout JSON lines 协议（`protocolVersion: 1`）在持久解释器中增量执行片段，保留变量与定义，支持 `stdin` 应答、`reset` 与 `exit`；结果带错误位置（可换算回原文件行偏移）与来源。
- VS Code 扩展新增「在解释会话中运行选区/当前语句」（`Shift+Enter`）、「重置解释会话」「停止解释会话」命令；按项目/工具/环境复用会话进程，无选区时发送光标处完整顶层语句，残缺语句提示补全，错误可跳回源码位置。
- 桌面 IDE 新增底部「解释会话」面板与运行选区/当前语句、重置、停止命令，同样按项目/环境/工具复用会话并在配置或项目切换时回收。

## 2026-12-15（IDE 与 CLI 测试运行协议）

**API**

- CLI 显式测试运行新增 `--test-filter`、`--test-events`、`--test-run-id`：按用例 ID 或 `套件/用例` 精确筛选 `TestRunner` 用例，把版本化 JSONL 事件写入独立文件；有失败或零匹配时返回非零退出码，解释、IL、VM 三模式共用同一协议。
- 新增 LSP 请求 `old8lang/discoverTests`，只根据 `TestRunner.Describe/It/Test` 字符串字面量返回测试套件/用例位置与稳定用例 ID，不执行源码。
- DAP `launch` 支持 `testFilter`、`testEvents`、`testRunId`：按精确用例筛选执行测试脚本，并把版本化事件写入独立 JSONL 文件（取消/中断不写完成事件）；VS Code 与桌面测试树提供单个可精确筛选用例的调试入口。
- VS Code 扩展与桌面 IDE 新增测试树/测试面板、运行全部与所选用例、失败定位与重跑失败、运行记录；测试结束状态按 CLI 事件汇总，缺少完成事件或进程被中断时显示为未完成。

## 2026-12-15（桌面数据根隔离）

**API**

- 桌面 IDE 支持 `OLD8LANG_IDE_DATA_ROOT` 环境变量覆盖全局会话文件所在的 AppData 根目录，与现有 `OLD8LANG_IDE_SETTINGS_PATH` 一起用于隔离开发/测试实例。

## 2026-12-15（LSP 依赖包索引与安全重构）

**API**

- LSP 工作区索引新增已安装包入口导出索引（项目/工作区 `packages/` 与全局 `~/.old8lang/packages/`，包升级/替换后自动失效）；自动导入快速修复与补全支持包导出并以包名作为导入模块；`old8lang/workspaceIndexStatus` 增加 `installedPackageCount`。
- 新增安全重构「提取为变量」：仅从单行简单赋值右侧提取完整 token 表达式，不完整、含控制流/声明/导入/注释的选区不提供操作。

## 2026-12-15（IDE 与 LSP 工作区索引、自动导入）

**API**

- 新增 LSP 自定义请求 `old8lang/workspaceIndexStatus`、`old8lang/workspaceIndexContinue`、`old8lang/workspaceIndexRebuild`，返回工作区索引的已索引数量、预算、截断/错误/完整状态，并支持追加预算继续索引或清空缓存重建。
- 语言服务的定义、引用、补全、诊断与重命名改为按项目和实际 `import` 解析模块导出；独立脚本的同项目唯一候选仅作推测导航，不能据此跨文件重命名；未导入的符号可生成保留头部注释/条件编译边界/导入顺序的自动导入快速修复，补全可附带导入编辑或复用已有模块别名。
- VS Code 扩展新增命令 `old8lang.showIndexStatus`、`old8lang.continueIndexing`、`old8lang.rebuildIndex` 与状态栏索引状态；桌面 IDE 在状态栏及「设置 → 语言服务与诊断」展示索引状态并提供继续/重建操作。

## 2026-12-15（Gui 桌面模块与 gui 模板）

**API**

- 新增 `Gui` 桌面 UI 模块（仅解释模式，需带 GUI 组件的桌面环境）：以 `Gui.State` 管理状态，`Gui.Run` 打开单窗口并由 `VStack`/`HStack`、文本、按钮、输入框等视图组合界面，状态变化驱动刷新，字符串状态可通过 `Bind()` 与 `TextField` 双向绑定；IL/VM 显式报 `MODE_UNSUPPORTED_ERROR`。
- `old8lang new` 内置模板新增 `gui`（支持 `--tests` 生成不打开窗口的纯逻辑测试），产出纯 Old8Lang 源码项目；GUI 入口仅解释模式可运行。

## 2026-12-14（桌面 IDE 快捷键预设）

**API**

- 桌面 IDE「设置 → 导航与快捷键」新增快捷键预设，可在 `Old8Lang` 与 `Visual Studio 2022` 之间切换并持久化到 `settings.json` 的 `navigation.shortcutPreset`（缺失或未知值回退 `Old8Lang`），切换前列出将改变用途、新增或移除的键。
- 桌面 IDE 快捷键提示与分发统一：命令面板、设置页、原生菜单与工具栏提示随预设与平台变化；新增全部保存、注释/取消注释选中行、当前文档查找/替换/转到行、上下一条诊断与 `Ctrl+K` 连续按键；命令面板支持按按键查找，未绑定命令仍可执行。

---

## 2026-12-14（原生项目模板与 Net.WebApiServer）

**API**

- 新增 `old8lang new` 原生项目模板命令族（`list`、`<短名>`、`install`、`uninstall`、`update`），内置离线 `console`、`library`、`webapi` 模板，并支持本地多模板包快照安装与卸载；`old8lang init` 保留向后兼容并改用基于 `TestRunner`/`Assert` 的真实业务测试。
- `Net` 模块的 `WebApiServer` 支持解释、IL（含 `-c`）与虚拟机三种模式，提供 `Get`、`Post`、`Run`、`Stop`、`Dispose`，路由回调可为具名函数、闭包或导入函数（仅限同步函数）；请求对象提供 `Method`/`Path`/`ContentType`/`Body`/`Json()`，支持 JSON/文本/204 响应、错误状态码与优雅停机释放端口。
- `webapi` 模板支持 `--port` 与 `--tests` 参数及 `start-il`/`start-vm`、`dev-il`/`dev-vm`、`prod-il`/`prod-vm`、可选 `test-il`/`test-vm` 脚本，默认运行时仍为解释模式；`OLD8_WEB_PORT` 在三种模式下按项目环境优先级加载并在无配置时回退入口内置端口。

---

## 2026-12-13（原文嵌入 DSL 块与插件）

**语法**

- 新增原文嵌入 DSL 表达式 `dsl <id> """…"""`：正文逐字符保留（不转义、不插值、不去缩进、不规范化换行），解释、IL、虚拟机三模式一致；`-s` 与编译阶段不执行 DSL、不读取 DSL 内部导入。

**API**

- `o8package.json` 新增 `old8lang.plugins` 配置项（`packageId`、`entryAssembly`、`entryType`），包版本取自 `References`，只加载已还原的包；入口类型需实现 DSL 插件工厂契约。
- DSL 求值结果为插件所属的 `object` 值，只能由该插件导出的普通模块解包；缺失插件报 `DSL_PLUGIN_NOT_FOUND`，插件执行失败与空结果分别报 `DSL_EXECUTION_FAILED`、`DSL_INVALID_RESULT`。
- 插件工厂可实现 `IDslPluginModuleProvider`，随插件自动把导出模块注册进宿主；`build-dll` 可执行产物会嵌入已启用插件依赖，在全新进程按已还原包执行 DSL。
- DSL 插件包可携带普通依赖 DLL（与入口程序集同目录），宿主在运行时按包目录解析；`Old8Lang.*` 契约程序集仍只使用宿主身份。
- 新增 Sonqelra 适配插件（DSL id `se`），导出 `Sonqelra.Summary` / `Export` / `ExportTo` / `ExportCount`，默认导出目录为包含原文块的源文件目录。

---

## 2026-12-13（switch 表达式与冒号继承列表）

**语法**

- 新增前缀 `switch` 表达式（`x <- switch v { case p -> e ... default -> e }`），支持既有全部模式匹配能力，与 `match` 完全等价；语句位置直接以 `switch` 开头仍为旧 `switch` 语句，独立丢弃表达式结果可写 `(switch v { ... })`；禁止在同一结构中混写箭头分支与块分支。
- 类声明新增冒号继承列表（`class A : Base, Drawable, Logger`），在单一列表内统一书写最多一个基类、任意多个接口与任意多个 mixin，按实际声明种类自动识别并保留同类源码顺序；旧 `extends` / `implements` / `with` 写法完整保留，同一类头不可混写新旧两种形式。

---

## 2026-12-13（导入形态的裸名边界与别名成员实参）

**API**

- IL 模式下，别名导入只绑定别名对象、选择性导入只提升列表内的名字；列表外与改名后的原名不再成为导入方裸名，未绑定名字的报错阶段与另两模式一致。
- IL 模式下，入口函数写在别名导入之前且函数体调用 `别名.成员()` 时三模式输出一致。
- IL 模式下，别名成员调用作为字符串形参实参时传入实际结果而非类型名。

---

## 2026-12-13（IL 导入模块变量的声明顺序与多模块同名）

**API**

- IL 模式下，入口函数写在 `import` 之前也能读取该导入模块的模块级变量，三种模式输出一致。
- 先后普通导入多个模块且它们导出同名变量时，IL 模式各模块函数读自己的值、裸名归后导入模块；只有顶层变量（没有函数）的模块也能被导入方函数读取。三种模式一致。
- IL 模式下，模块函数体内通过别名调用导入模块的成员函数不再生成无效程序。

---

## 2026-12-13（`Thread.Then` 的 void 结果、`Task.WhenAny` 取值与嵌套导入变量）

**API**

- `Thread.Then` 的 continuation 返回无返回值的线程时，解释器不再报 `INVALID_OPERATION_ERROR`；对组合后的线程 `Join`，三种模式都得到空值。
- `Task.WhenAny([...])` 的 `.Result` 在 IL 模式返回首个完成任务的结果值，与解释器/VM 一致（无结果任务仍为空值）。
- IL 模式下，模块函数可以读取它导入的下层模块的模块级变量（普通、别名与选择性导入形态一致），与解释器/VM 的输出相同。
- IL 模式下，入口程序的函数体可以读取它导入模块的模块级变量；入口顶层对同名变量重新赋值只改入口自己的绑定，不回写模块存储。
- IL 异步函数里，分支或循环体内首次赋值的变量不再泄漏到函数作用域（退出块后按未声明处理），与解释器/VM 的块作用域一致。
- VM 模式下，mixin 方法体内对后声明方法做裸名调用（如 `return name()`）不再报 `NAME_ERROR`，与解释器/IL 一致。
- VM 模式下，模块函数写入导入模块的模块级变量会回写提供方存储，导入方随后调用提供方函数能读到新值；普通、别名与选择性导入三种形态一致。
- 解释器普通导入（`import "mod"`）也把模块函数的导入写回传播到提供方，与别名/选择性导入一致。
- 相对导入统一以入口（或导入来源）文件所在目录为基准，找不到时回退当前工作目录；三种模式对同一入口文件从任意工作目录执行结果一致。

---

## 2026-12-13（前向类声明与 `super` 命名实参）

**语法**

- 同一块内可以把子类写在父类之前：父类字段、`super`、继承的 `init` 与静态成员在三种模式下都可用；互相继承（`A extends B` / `B extends A`）报可捕获的 `TYPE_ERROR`。
- `super.method(命名实参)` 在解释器与 IL 模式也可用，按父类形参重排；`super.字段` 与 `super.方法()` 在类没有父类时统一报 `INVALID_OPERATION_ERROR`（消息 `类 'X' 没有父类`）。

**API**

- 通过模块别名访问同名导出函数时，调用该别名模块自己的版本，不再落到后导入模块或全局同名符号。
- `Vector.VectorN(...)` 的 `Normalize()` 三模式行为一致，包括零向量时的可捕获错误。
- 跨模式差异：IL 模式下选择性导入缺失符号仍在编译期报 `IMPORT_ERROR`，解释器/VM 在运行期报同码错误。

---

## 2026-12-13（`super` 错误分类、Task 值对象与继承静态方法）

**语法**

- `super.父类名(...)` 与 `super.init(...)` 等价，都调用父类构造；父类方法名存在但实参不匹配时统一报 `ARGUMENT_ERROR`，类没有父类时统一报 `INVALID_OPERATION_ERROR`（消息 `类 'X' 没有父类`）。

**API**

- `Task.WhenAny` 结果为无返回值任务时，`.Result` 在三种模式下都是空串；`Task.Factory` 可直接作为值使用（打印为 `TaskFactory`、可调 `StartNew`）。
- `Task.Factory.StartNew` 的第二个实参必须是 `TaskScheduler`，传入其他类型报 `TYPE_ERROR`；命名实参为 `scheduler`。
- 派生类可用类名调用继承来的静态方法；泛型类的静态方法体内按裸名读写静态字段三模式一致。
- 泛型约束拒绝时的错误消息使用语言类型名（如 `object`），不再出现 `Object`。

---

## 2026-12-13（继承静态字段、裸泛型父类与 Task 静态类）

**语法**

- 非泛型类继承裸泛型父类（`class IntBox extends Box`）时，父类未写出的类型参数按动态类型处理；父类约束不接受动态类型（如 `where T: struct`）时报 `TYPE_ERROR`，提示保留类型参数。

**API**

- 类的静态字段可被派生类方法按裸名读写，写入落在声明该字段的类；派生类重声明同名静态字段时以派生类存储为准。
- IL 模式下 `Task.Delay(...).Await()` 的无返回值结果、`Task.Factory.StartNew(...).Result`、`Thread.Sleep`、`TaskScheduler.Default`、`Thread.CurrentThread()` 与其他两种模式一致。
- `super` 调用的目标不存在时，IL 也在运行期报可捕获的 `METHOD_NOT_FOUND_ERROR`。

---

## 2026-12-13（泛型父类继承、模块变量与泛型接口检查）

**语法**

- 非泛型类直接继承泛型父类特化（`class IntBox extends Box<int>`）在解析期拒绝，提示让子类声明类型参数；`class Child<T> extends Box` 省略父类实参时按位置绑定到子类的类型参数（等价 `extends Box<T>`）。
- `b is Container<int>` / `b as Container<int>` 三模式都可用：只按接口名判定，泛型实参不参与。

**API**

- 模块顶层变量按模块隔离，模块函数写回的变量值在后续调用中可见（IL/VM 补齐）；后导入模块的裸名仍覆盖先导入模块。
- mixin 声明的静态字段可在混入类（及 mixin 自身、父 mixin）的实例方法体内按裸名读写，与限定名 `MC.count` 共用同一份存储。
- 泛型父类的字段初值与继承来的 `init` 在三种模式下一致执行。

---

## 2026-12-13（继承分派与按名 `GetType`）

**API**

- `super` 调用的目标在父类链中不存在时统一报可捕获的 `METHOD_NOT_FOUND_ERROR`（解释器此前静默返回 `null` 或报 `ATTRIBUTE_ERROR`；IL 仍在编译期报出，见 MODE_SUPPORT 已知限制）。
- 方法体内可直接按裸名读写父类声明的实例字段（VM 补齐）；泛型特化类覆盖父类方法时按运行期接收者分派（IL 补齐）。
- `GetType("X")` 返回的类型值可作为模块/静态类调用实参；`GetType` 收到非字符串实参时三种模式统一报可捕获的 `INVALID_OPERATION_ERROR`。

---

## 2026-12-13（泛型接口检查、extern 解析时点与扩展库宿主入口）

**语法**

- 泛型类实现的接口可用于 `is`/`as` 运行时检查：`class Box<T> implements Tagged` 的实例 `is Tagged` 为 `true`，三种模式一致。
- 被导入模块的函数可读写本模块顶层变量（IL 补齐），取运行时当前值。

**API**

- `extern` 原生函数在**首次调用时**解析符号：只声明不调用不报错；缺符号抛可捕获的 `METHOD_NOT_FOUND_ERROR`，缺库或库格式错误抛可捕获的 `IO_ERROR`，三种模式一致。
- 机器学习扩展库：分类标签自动规范化为布尔；训练结果以不透明模型句柄返回（打印为 `MlModelHandle`），不再被展开为内部管线。
- Database / Serialization 扩展库的宿主专用入口（实体/目标类型需传宿主 `System.Type`）在语言侧统一报可捕获的 `ARGUMENT_ERROR`；Database 的语言字典参数按具名参数绑定。

---

## 2026-12-13（GetType 语言语义、mixin 与模块导入契约）

**语法**

- `GetType()` 是语言类型查询而非宿主反射：任意值的 `v.GetType()` 与 `TypeOf(v)` 等价，`.Name` 为语言类型名（`Int`/`String`/`Bool`/类名），三种模式一致；用户类显式声明的 `GetType()` 优先。
- mixin 的方法解析顺序为「类自身 > `with` 靠后 > 靠前 > `extends` 父 mixin」，类自身覆盖优先；mixin 的静态成员在三种模式下可读写。
- IL 模式下类体内可声明嵌套类并按短名引用，嵌套实例、两级嵌套可用。
- 虚拟机对同名同元数的重载方法按实参类型选择（`int`/`string` 分别命中对应版本）。

**API**

- 普通 `import "mod"` 提升模块导出（含顶层变量），同名符号按导入顺序后者覆盖；`import { x }` 在导入时刻按值拷贝；模块别名成员（`a.f()`、`a.payload`）按各自模块快照解析，互不串味。
- 类型值新增 `.Value` 与 `.Name` 属性，均返回类型名字符串。

---

## 2026-12-13（字符串迭代、动态 null 与 tuple 返回注解）

**语法**

- `for c in "abc"` 的循环元素在三种模式下都是 `Char`，字符比较、`ToInt`、`ToUpper` 与拼接一致。
- 返回注解 `tuple<...>` 在虚拟机按直接元素逐项校验，嵌套、泛型与 union 含元组均可。

**API**

- 无类型注解的变量重赋 `null` 后，`x == null` 与 `typeof` 在三种模式一致（IL 不再静默保留旧值或抛空引用）；`int` 等非可空注解仍报 `TYPE_ERROR`。

---

## 2026-12-13（类型化捕获与语法边界裁决）

**语法**

- `catch (错误类型 e)` 为正式特性：三种模式都按错误的类型名与继承链匹配（`catch (RuntimeError e)` 可捕获 `ZeroDivisionError`），`catch (Exception e)` 兜底非语言异常。
- `() -> void` 可作空 lambda 体；`void` 也允许直接作为返回表达式。
- 字面量接收者可直接调用方法：`42.ToStr()`、`"abc".Length()`。
- 显式泛型实参接受容器类型名：`id2<list>(xs)`、`id2<array>(...)`、`id2<dict>(...)` 及嵌套写法。
- 泛型类的静态方法支持两种调用形态：显式特化的 `Counter<int>.bump()` 与类原名 `Counter.bump()`。类原名按「类型参数全取 `object`」的默认特化解析、不做实参推断，静态存储与显式特化共享；约束不接受 `object` 时 IL 在编译期报错并要求写出类型实参。
- 类方法体内可直接以裸名调用本类/父类的实例方法（隐式 `this`），三种模式都按运行期类型分派；解析优先级为局部绑定 → 实例方法 → 同名顶层函数。
- 子类重声明父类的同名实例字段时，两者共享同一份存储：子类初值覆盖父类初值，父类方法读到的是子类写入的值。
- 类方法体内声明的泛型嵌套具名函数在 IL 模式也可调用，隐式推断与显式 `f<T>(...)` 都支持多实例化。
- 类成员声明只接受 `func` 或省略 `func`；写 `function`（无论是否带修饰符）在解析期报语法错误，不再被当成字段并把方法静默降级为实例方法。

**API**

- 解释器对 `Keys`/`Values` 特判与反射兜底方法的多余实参报 `ARGUMENT_ERROR`，与 `Vector` 实例方法口径一致（此前静默忽略）。
- `GetFunctionInfo` 对函数对象与全局函数返回完整的 `parameters`；`GetTypeInfo` 的字段包含继承字段（三种模式一致）。
- `CreateInstance` 缺少必需 `init` 参数时三种模式都报 `ARGUMENT_ERROR`，不再返回半初始化实例。
- 元组越界统一为运行期 `INDEX_ERROR`（`索引越界: 索引 N 超出范围 [0, M]`），IL 不再在编译期抛 CLR 异常。
- IL 模式下 `spawn(obj.method, args...)` 支持额外实参，与解释器/VM 结果一致；全局函数的宿主异常在 IL 统一包装为 `INVALID_OPERATION_ERROR`。
- `Csv.WriteCsv`/`WriteCsvFromDictionary` 与 `TemplateEngine.RenderHtml`/`RenderConfig` 直接接受语言列表与字典实参，三种模式都能写入与渲染，不再因宿主类型不匹配失败。
- `Vector` 模块的静态成员（`Vector2/3/4.Zero`、`VectorN.Zero/Unit`）在三种模式下都可用，覆盖模块别名与选择性导入；`VectorN(...)` 支持任意维度实参构造，零向量 `Normalize()` 抛出的错误可在语言层捕获。
- 无类型标注的 `int` 乘法溢出时，IL 模式不再按 32 位回绕，与解释器/VM 一致地提升为更宽数值；整数的减法溢出在 IL 仍按 32 位回绕。
- 虚拟机模式下省略类型参数的泛型函数调用支持变量实参：`identity(intVal)` 与 `identity(5)` 一样可直接调用；同一函数用不同类型实参连续调用互不影响。
- 声明返回类型为用户类、`string` 或容器等引用类型的函数与方法可以返回 `null`，三种模式一致；返回 `null` 给 `int` 等非可空值类型仍报 `TYPE_ERROR`。
- `Math.VectorAdd` 可直接接收语言二维列表（内层每行一个向量），不再因无法强转宿主 `double[][]` 抛宿主异常；维度不一致、单元格非数值或实参不是列表时报语言可捕获的参数错误。
- Vector 实例方法与构造/静态工厂的非法实参（零参方法的多余实参、半参构造、空参或非数值构造、`VectorN.Unit` 越界）统一为语言可捕获的 `ARGUMENT_ERROR`，三种模式都可在 `try/catch` 中处理。
- `Spawn` 的非函数实参在三种模式都抛可捕获的 `TYPE_ERROR`，不再在 VM 静默创建线程或由 IL 生成无效代码。
- 字典转换成导入类的实例时保留父类定义的默认字段，字典可覆盖继承字段（含跨模块继承）。
- 接口的 `is`/`as` 检查三种模式一致，`as` 转换失败返回 `null`。
- 装饰器本身或其返回值不是函数时统一抛 `TYPE_ERROR`，包装函数签名不匹配统一抛 `ARGUMENT_ERROR`。
- 省略类型参数的泛型函数可推断列表、字典、数组等容器实参与常见表达式实参的类型；泛型函数体内的局部变量可直接用类型参数注解（`y:T <- x`），三种模式一致。
- `ToInt()` 对布尔接收者在 IL 模式返回 `1`/`0`；断言失败消息中的期望值/实际值统一带引号呈现。
- 文件模块导出同名符号时按「后导入覆盖先导入」生效，`import { greet as a }` 分别绑定各自模块的导出。

---

## 2026-12-13（命名实参、元组契约与下标错误）

**语法**

- 元组切片结果保持元组形态（`(1, 2, 3)[1:]` 显示为 `(2, 3)`），元组相等性按元素递归比较。
- 命名实参、默认值与 `params` 的绑定在三种模式一致；命名参数相关错误统一为 `ARGUMENT_ERROR`，消息文本一致（IL 在编译期、解释器/VM 在运行期报告）。
- 单标识符字典迭代（`for pair in dict`）的 `pair` 是可索引的 `(键, 值)` 元组。

**API**

- 列表使用非整数下标赋值（如 `{}` 后 `x["k"] <- 1`）三模式统一返回 `TYPE_ERROR`，消息为「期望 IntValue，但得到 StringLangValue」。

---

## 2026-12-13（集合写入与 JSON/通道契约）

**语法**

- 切片赋值与切片删除在三种模式都可用，列表支持替换、插入、删除与省略边界，嵌套切片（`a[0][1:3] <- ...`）同样生效；数组只允许等长替换，字符串不可写，步长必须为 1。
- 元组不支持索引赋值，`t[0] <- x` 三种模式统一报 `TYPE_ERROR`。

**API**

- `ToObj` / `JsonDeserialize` 接受顶层 JSON 数组与标量：数组得到列表（`Len` 为元素数），标量得到对应的原始值。
- `ChannelTryReceive` 在超时或空通道时统一返回 `null`；`HasMember` 现在包含类的静态字段与静态方法，`IsInstanceOf` 按精确类名判断。

---

## 2026-12-13（反向切片与步长校验）

**语法**

- 负步长切片省略起点/终点时按反向语义取边界：`xs[::-1]` 从末尾到开头，`s[14::-1]` 等写法在三种模式结果一致（IL/VM 原先返回空）。
- 切片步长为 0 时三模式统一报 `INVALID_OPERATION_ERROR`。

---

## 2026-12-13（错误对象文本与模块别名导入）

**API**

- 捕获到的错误对象三模式都支持 `e.ToString()`，文本与 `PrintLine(e)` 一致（解释器原先缺少该方法）。
- `import "mod" as m` 与 `lazy import "mod" as m` 的文件模块别名三模式都可读取成员并调用（VM 原先别名未绑定）；`if`/`switch` 分支内的条件导入按实际分支生效。
- `dynamic import` 仅解释器支持，IL/VM 会报 `IMPORT_ERROR`。

---

## 2026-12-13（异步完成时序与 await 位置约束）

**语法**

- `try` 的 `finally` 中有 `await` 时，`finally` 会完整执行完，待完成的 `return`/`break`/`continue` 在语句结束后才生效（此前解释器会在 finally 第一条语句后截断）。
- `defer` 块内与 `match` 守卫内不再允许 `await`，三模式在解析期统一报 `SYNTAX_ERROR`；需要时请先 `await` 并保存到变量再使用。

---

## 2026-12-13（反射元数据与集合语义）

**API**

- 列表与数组新增 `Length()` / `length()`，与 `Count()` 等价。
- 反射：`GetType("缺失名")` 三模式统一抛 `INVALID_OPERATION_ERROR`；`IsInterface()`、`GetAllTypes()` 在虚拟机包含接口与 mixin；独立类的 `baseClass` 为 `null`，显式 `extends LangObject` 保留为 `LangObject`。
- 集合的 `==`/`!=` 按内容深度比较（嵌套数组、列表、字典均支持，字典与键顺序无关），不同集合类型之间仍不相等；`Array + List` 等混合拼接三模式统一报 `INVALID_OPERATION_ERROR`。
- 虚拟机的 `SortBy` 支持双参数比较器（如 `SortBy((a, b) -> b - a)`），单参数仍按取值器升序。
- 字典的点访问统一为键访问：`d.a` 取键值，`Count`/`Length` 为长度，`Keys`/`Values` 返回列表；缺失键三模式统一报 `KEY_ERROR`（IL/VM 原先报 `ATTRIBUTE_ERROR`）。

---

## 2026-12-13（扩展优先级、显式泛型与重载）

**语法**

- 顶层嵌套元组解构目标（如 `(x, (y, z)) <- ...`）可紧接在任意前置语句之后书写，换行以 `(` 开头时也会被识别为新的解构语句。

**API**

- 扩展方法调用统一为「类型原生方法优先、扩展方法兜底」：同名扩展不再覆盖 `string` / `list` 等内置方法，并提供按类型回收注册扩展的能力。
- 显式泛型调用（如 `process<int>(42)`）不再要求泛型声明排在同名函数首位，三种模式结果一致。
- IL 重载选择按实参静态类型精确匹配：`double` 实参不再落到 `int` 专用重载，无匹配时三模式一致报 `TYPE_ERROR`（不再截断或产出无效 IL）。
- 带约束的泛型扩展方法在解释器与 IL 可执行；虚拟机注册的扩展不再污染同进程后续解释器/IL 的扩展解析。
- 带类型注解的解构目标在三种模式都先校验后写入：类型不匹配抛可捕获 `TYPE_ERROR`，失败时不改动任何目标。
- 缺失方法调用统一报 `METHOD_NOT_FOUND_ERROR`；普通属性访问仍报 `ATTRIBUTE_ERROR`，错误消息中的类型名统一为语言层名称（如 `String`），不再出现内部类型名或锁定变量包装器。
- 模块桥接的实参转换失败统一为 `CAST_ERROR`，三种模式带同一错误码与调用点位置。

---

## 2026-12-13（用户类扩展、块作用域与整数/解构边界）

**语法**

- `if/elif/else`、`while`、`for`、`for-in` 体内首次声明的变量在语句之后不可见，三种模式一致；对已有外层变量的赋值仍然写穿。

**API**

- `extension 用户类 { func ... }` 的扩展方法在三种模式都可用，类自身同名方法优先，内置类型扩展行为不变。
- 同步生成器在异步生成器上下文的 `async for` 中会被完整消费，并在完成、`break` 或异常时执行其 `finally`。
- 数值显示统一为最短往返格式：超出 Int32 的整数字面量三模式一致显示为科学计数（`9223372036854775807` → `9.223372036854776E+18`），`1e-9` 不再被压成 `0`；VM 的 32 位整数减法溢出提升为 64 位，`-2147483648 - 1` 得 `-2147483649`（IL 保持回绕）。
- 元组/定长数组解构任一目标长度不足时，三种模式都先校验后写入，失败不改动任何目标；IL 的解构错误为可在 `try/catch` 中捕获的语言错误。
- 泛型函数返回参数化 lambda（经 `function` 形参传递）在解释器可直接调用，三模式结果一致。

---

## 2026-12-13（生成器提前退出、异步形态与重载分派）

**语法**

- 圆括号惰性推导式与 `async for` 提前 `break` 时，三种模式都会释放来源生成器并执行其 `finally`。

**API**

- `await Task.WhenAny(tasks)` 三种模式都直接得到首个完成任务的结果值（不再是可二次 `await` 的 Task；参与任务都无结果时为 `null`）。
- 同名函数存在非泛型专用重载时，按参数静态类型精确匹配优先，未命中再回落泛型；虚拟机此前永远命中泛型。
- 异步异常经 `await` 传到外层 `catch` 后，错误值 `Message` 为裸首行文本、`ErrorCode` 为语言错误码，错误值也可直接作为异步返回值。

---

## 2026-12-13（异常绑定、枚举语义与 IL/VM 缺口）

**语法**

- Lambda 可声明 `void` 返回：`() -> void {}` 三种模式都能定义并调用。
- `for a, b in pairs` 的解构迭代在 IL 模式可用。
- 裸 `catch { ... }` 在三种模式都提供隐式异常变量 `exception`。
- 枚举成员值可用常量表达式（如 `ReadWrite <- 1 + 2`）。

**API**

- `throw` 保留原值：`throw null` 后 `e == null` 为 true，抛出集合/字典后可直接索引，`ToStr()` 为原值文本。
- 语言错误对象统一为「`Message` 裸消息、`ErrorCode` 错误码」，`ToStr()` / `PrintLine(e)` 输出裸消息，`typeof(e)` 返回语言错误类型名（如 `ZeroDivisionError`）。
- 枚举 `as string` 返回成员名，`ToStr()` 仍为数值；`switch` 支持枚举标签；访问缺失成员三模式 `NAME_ERROR`；不同枚举的 `==` 为 false、排序抛 `INVALID_OPERATION_ERROR`。
- `spawn` 支持以对象绑定方法为入口（`spawn(obj.method)`）。
- 仅声明未实现的接口方法在调用时三模式报 `METHOD_NOT_FOUND_ERROR`（实例化仍允许）。
- 泛型显式类型实参与形参不匹配时 IL 在编译期报 `TYPE_ERROR`，与解释器/虚拟机的运行期错误一致。

---

## 2026-12-13（生命周期、泛型约束与泛型类静态成员）

**语法**

- `using` 在块结束时调用用户类的 `dispose()`/`Dispose` 一次（IL 此前从不调用；VM 的 `using`+`defer` 会重复调用）。
- `defer` 在三种模式统一为函数级 LIFO：循环内每轮各注册一次，循环变量按轮捕获（`Defer 3/2/1`），IL 不再丢失循环内 `defer`。
- `defer` 块内抛出的异常在三种模式都打印到 stderr、继续执行剩余 `defer`、不向调用方传播（VM 此前会逃逸到外层 `catch`）。
- `class X implements I` / `class X extends B` 可满足 `where T: I` / `where T: B` 泛型约束（此前解释器与 IL 误报 `TYPE_ERROR`）。

**API**

- 泛型类的静态成员在 IL 与虚拟机可用（`Holder.count`、`Holder.bump()`），静态字段在各特化之间共享。
- 泛型类静态方法在裸类名调用下按全部类型参数取 `object` 的默认特化，形参注解为 `T` 时三模式都接受任意实参（`Box.put(5)`）；约束不接受 `object` 时三模式都报可读错误并要求显式类型实参（如 `Num<int>.bump()`）。

---

## 2026-12-13（解析断句与运算符表达式）

**语法**

- 数组字面量或数组解构：上一行表达式在此终止，同行的 `arr[0]` 索引访问不受影响。
- 管道 `|>` 的右侧目标必须与 `|>` 在同一行；目标写在下一行时三模式在解析期报 `SYNTAX_ERROR`（`|>` 放在行首继续上一行仍然可用）。
- `defer` 只能出现在函数、方法或 lambda 的函数体内；顶层或其他非函数块中的 `defer` 在解析期报 `SYNTAX_ERROR`，不再被解释器/IL 静默忽略。

**API**

- 模块方法抛出的语言错误现在指向源码调用点的行列，不再恒为 `0:0`。
- IL 模式下把无返回值模块方法的调用结果赋给变量不再报无效 IL，三模式一致得到空值。

---

## 2026-12-12（IL 与虚拟机行为对齐）

**语法**

- `dict` / `dictionary` 注解的空字面量 `{}`（`d:dict <- {}`）三模式都按空字典解释；非空字面量不变。

**API**

- IL 模式 `ReadLine()` 读取标准输入，`Input(prompt)` 先输出提示再读入。
- `TestRunner` 静态方法（含 `GetStatistics` / `RunAllWithReport` 等）在 IL 模式可用，与解释器/VM 同一套实现。
- IL 的 `int` 注解拒绝 `double` 赋值（只允许 `int → double` 提升），与解释器/VM 一致；反向需显式 `as int`。
- `int ^ 负整数` 三模式都返回 `Double`（如 `2 ^ -1 = 0.5`），不再截断成 `0`。
- 同一模块被重复导入时模块体只执行一次（IL 此前执行两次）。
- 虚拟机分组查询的组值 `g.Length` / `g.Count` 返回条目数；`extern "js:..."` 剥离 `js:` 前缀并按源文件目录解析脚本。
- 虚拟机支持文件模块的变量选择性别名导入（`import { value as alias }`）。
- `Vector2` / `Vector3` 等值对象的 `GetHashCode()` 跨进程稳定，三种模式数值相同。
- IL 模式的非数值算术（布尔/字符串/字典/混合集合的 `+ - * / % ^`）与混合静态类型的 `< > <= >=` 改为抛 `INVALID_OPERATION_ERROR`，不再静默产生数值垃圾。
- IL 模式对带注解变量的无注解重赋值做类型校验，`del` 清除注解后允许改类型。
- `?.` 之后再接普通成员访问时，空接收者三模式统一抛 `NULL_REFERENCE_ERROR`。
- 虚拟机嵌套元组的深层索引/切片/显示按真实形状解析，`Tuple.ToDict()` 接受元组对子，字符串支持 `"abc" * n`（n 为 0 或负数得空串）。

---

## 2026-12-13（批次 15：模块错误、遮蔽优先级与递归闭包）

**语法**

- IL 模式下递归的嵌套具名函数也能捕获外层局部变量，并与解释器一样可写回（此前编译期报「变量未声明」）。
- 定长数组/元组解构在元素不足时，三种模式都先校验再写回：抛 `INVALID_OPERATION_ERROR` 且不改任何已有目标（IL 此前可能编译期拒绝或部分写入）。

**API**

- 用户定义函数优先于同名内置函数：虚拟机不再按硬编码原生函数名表跳过同名用户函数（如自定义 `ToInt`、`GetCurrentThreadId`）。
- 标准库模块方法参数非法或宿主内部失败时，三种模式统一抛可被 `try/catch` 捕获的语言错误（`ARGUMENT_ERROR` / `RUNTIME_ERROR`），不再泄漏 `.NET` 异常；IL 的 catch 变量支持 `e.ErrorCode` 与 `e.Message`。
- `ToObj` 的实参不是字符串时，IL 与 VM 统一抛 `TYPE_ERROR`（此前 VM 静默返回 null）；对锁定变量调用未知成员时，三模式都转发到被锁定的值。

---

## 2026-12-13（静态类命名参数与 Mock/Task 错误语义）

**语法**

- 解释器中嵌套具名函数与 lambda 一样捕获定义时的外层作用域：作为返回值逃逸后经委托调用仍能读写外层局部变量，多次调用计数递增且各自独立。

**API**

- `Assert` / `Task` / `Thread` / `TestRunner` 静态方法支持命名实参，三种模式按同一张形参名表绑定；缺参、未知参数或重复参数统一抛 `ARGUMENT_ERROR`（解释器为运行期，IL/VM 为编译期）。
- `Mock` 静态方法与 `MockObject` 实例方法（`Call` / `GetCallCount` 等）支持命名实参，虚拟机不再报「未找到方法」；Mock 验证失败改为语言级 `ASSERTION_ERROR`，可被 `try/catch` 捕获（IL 的 Mock 仍未实现）。
- `Task.WaitAll` 等待的任务抛出异常时，三种模式统一抛可捕获的 `RUNTIME_ERROR`（消息包含各故障任务信息），不再泄漏宿主 `Exception`。

---

## 2026-12-12（VM 接收写回与任务结果）

**API**

- 函数体内的 `select` 接收分支 `case v from ch` 按目标变量的实际存储位置写回：写全局或写外层函数局部（闭包捕获）在返回后对调用方可见，与解释器一致。
- 任务续延（`Task.Then` / `Catch` / `ContinueWith`）返回任务的 `.Result` 在虚拟机模式等待任务完成后返回回调值；此前常读到 `null`，取值随任务完成时序漂移。

---

## 2026-12-12（跨平台运行时行为对齐）

**语法**

- `for-in` 循环变量限定在循环作用域：不再写穿同名外层变量，每轮迭代的闭包捕获当轮值，循环结束后外层值恢复（三模式一致）。
- `match` 的 case 变量/类型/元组/结构绑定限定在分支内，守卫与分支结果不再改写同名外层变量。
- 脚本顶层元组解构 `(a, b) <- ...` 在虚拟机模式建立全局绑定，脚本结束后宿主可见。
- `if` / `elif` 条件必须是布尔值：整数、字符串、`null` 等不再隐式判真，三模式统一报 `TYPE_ERROR`。
- 函数形参在解析期校验：形参名重复、`params` 参数不在末位或类型不是数组（以及带默认值）统一报 `SYNTAX_ERROR`，三模式一致。
- `break` / `continue` 只能用于循环体内：出现在循环外（含函数体内但无外层循环）时解析期报 `SYNTAX_ERROR`，三模式一致。
- `switch` 的 `case [1~3]` 在虚拟机模式也按「值在范围内」匹配；`match` 的范围模式对 bool、字符串、`null` 等非数值输入一律不匹配（三模式一致）。

**API**

- `Assert(actual, expected)` 在 IL 与虚拟机模式也执行检查：失败抛 `AssertionError`（可被 `try/catch` 捕获），通过返回 `true`；集合按元素比较。
- `OS.Process(command)` 统一通过系统 shell 执行（Windows `cmd.exe /c`，其他平台 `/bin/bash -c`），返回去除末尾换行的标准输出；Windows 不再混入命令解释器横幅，`echo` 等内建命令与重定向在三种平台都可直接用。
- `Clear()` 在标准输出被重定向（管道、CI、测试捕获）时为空操作；此前 Windows 上会抛“句柄无效”。
- `JsonSerialize`、`JsonPrettify`、`JsonMerge` 与 JSON 文件写入统一使用 `\n` 换行，跨平台得到的字符串长度与内容一致。
- 数组、列表、字符串与元组的索引必须是整数：三种模式统一抛 `TypeError`（IL 不再报无效程序，虚拟机不再截断浮点索引或把字符串索引变成 `FormatException`）。
- `void` 函数结果可参与 `==`/`!=` 比较（IL 不再生成无效程序）。
- 虚拟机模式的数值与类型判定对齐解释器/IL：`int ^ int` 返回整数、`double as int` 向零截断、`42 is double` 为假、`xor` 按真值异或、`is null` / `is not` 正常求值。
- `len` 对非集合/非字符串实参在三种模式均报 `INVALID_OPERATION_ERROR`，虚拟机不再返回 `0`。
- 双精度 `==`/`!=` 按 IEEE 精确值比较：`0.1 + 0.2 == 0.3` 三模式均为 `false`。
- 未定义函数统一报 `NAME_ERROR`，非法 `int()` 转换统一报 `CAST_ERROR`，`GetType` 传入不存在的类型统一报 `INVALID_OPERATION_ERROR`。
- `null` 的成员调用与索引统一报 `NULL_REFERENCE_ERROR`。
- 空元组的 `First()`/`Last()`/`Reduce()` 统一报 `INVALID_OPERATION_ERROR`，`ElementAt()` 报 `INDEX_ERROR`（虚拟机不再泄漏宿主异常）。
- `ToChar()` 越界统一报 `CAST_ERROR`，`Sqrt()` 负数统一报 `INVALID_OPERATION_ERROR`，`ToInt()` 返回 `Int`。
- `match` 无分支命中统一报 `INVALID_OPERATION_ERROR`，消息为「Match 表达式没有匹配的分支」。
- 字符串 `Repeat`/`PadLeft`/`PadRight`/`FromBase64` 的参数错误统一报 `INVALID_OPERATION_ERROR`。
- `Substring` 的起始索引/长度越界三模式统一报 `ARGUMENT_ERROR`（IL 此前为 `RUNTIME_ERROR`，消息也不再是 .NET 原文）。
- `List`/`Array` 的 `ToTuple()` 三模式返回完整元素（解释器/IL 此前返回空元组）；`Tuple()`/`tuple()` 在 IL 也构造出真正的空元组。
- 字典的 `ToArray()`/`ToTuple()` 三模式统一返回键值对集合，`Keys()`/`Values()` 在虚拟机模式返回语言列表而不是宿主集合视图。
- `Reduce(fn, initial)` 在虚拟机模式以初值起算（空集合返回初值）；无初值重载不变。
- `break`/`continue` 离开 `try` 时虚拟机模式也执行同级 `finally`，与解释器/IL 一致。
- 文件模块的选择性导入支持顶层变量，进程内虚拟机的 `./` 相对导入按入口源文件目录解析。
- 捕获 void 实例方法/全局函数的结果不再让 IL 生成无效程序；多参 `Error(...)` 在 IL 输出全部实参（`ab3`）。
- 字典 `as` 类转换只写实例字段，不再覆盖同名的全局/外层变量。
- 反射函数（`GetField`/`SetField`/`GetClassInfo`/`GetTypeInfo`/`GetMemberInfo`）以基元接收者或非字符串类型名调用时，IL 不再生成无效程序，三模式统一报 `INVALID_OPERATION_ERROR`。
- IL 的 `select` 接收分支写回既有变量（含被闭包捕获或提升为全局的变量），与解释器/VM 一致。
- 虚拟机的集合 `Aggregate`（含初值）、`First`/`Last`（谓词）与元组选择器聚合/`IndexOf` 接受语言函数与原生实参，与解释器/IL 一致。
- `TypeValue.IsAssignableFrom` 传入非类型实参时，IL/VM 也报 `INVALID_OPERATION_ERROR`。
- 并发/原子函数与 `Sleep` 的非法实参在解释器与 IL 下抛可被 `try/catch` 捕获的语言错误，不再泄漏宿主异常或生成无效程序。
- IL 支持文件模块的选择性导入别名（函数、类与模块变量）；`GetMemberInfo` 对类实例返回与解释器一致的成员元数据；非流式 LINQ 查询结果支持 `.Length`。
- 虚拟机模式实现接口默认方法回退，并合并父 mixin 的字段与方法，与解释器/IL 一致。
- `group ... into g` 等分组结果的 `g.Length`/`g.Count()` 在 IL 可用（VM 仍报错，待后续）。

---

## 2026-12-08（剩余解构、集合展开与结构模式）

**语法**

- 新增剩余解构 `[head, ..tail] <- 源`：`..` 目标必须位于末尾且为简单标识符或 `_`；源须为数组/列表；源长度不足固定位置时整体失败、不产生部分绑定；`tail` 是独立浅拷贝，三模式一致。
- 数组与列表字面量支持展开元素 `...表达式`（如 `[1, ...xs, 4]`、`{0, ...xs}`），逐元素浅展开数组/列表来源，非集合值报错。
- `match` 新增列表模式与对象模式：列表模式 `case []` / `[only]` / `[head, ..tail]` 按元素个数与前缀匹配；对象模式 `case {name: n, age: a}` 要求成员存在且子模式匹配；均支持嵌套与 `_`。

---

## 2026-12-08（三模式一致性修复）

**语法**

- `finally` 块内允许 `return` / `break` / `continue`：`try` 正常完成时生效；有异常正在传播时只结束 `finally` 体，原异常继续传播（异常 > return > break/continue）。IL 模式不再在编译期拒绝 `finally` 内 `return`；生成器与异步状态机 `finally` 内的 `return` 在 IL 仍为编译错误（解释器与虚拟机允许）。
- 对象解构赋值 `{field: name} <- obj` 在 IL 与虚拟机模式可用，三模式行为一致。
- 非可空注解写入 `null` 的契约三模式对齐：值类型拒绝 `null`；联合类型任一成员接受 `null` 即接受（`int|string` 接受，`int|double` 拒绝），交叉类型要求所有成员接受；`string`、用户类等已解析引用类型接受 `null`；`object`/`any`/无注解接受；未解析类型名不默认可空。声明后的后续写入（函数写全局、闭包写回外层局部、方法写字段）持续按声明注解校验，`del` 后注解随绑定清除，重绑定不再受旧注解约束，带注解的显式声明重新启用校验。

**API**

- `lock(x)` 的锁定标记三模式一致：被锁定的绑定不可 `del`（IL/VM 编译期拒绝，解释器运行期报错）。
- `lock(x)` 返回的锁定包装器在 IL 与虚拟机模式补齐 `.Update(callback)`、`.Increment()`、`.Decrement()`：七个成员（`Value`、`Get`、`Set`、`Update`、`Increment`、`Decrement`、`Add`）三模式行为一致；非 `int` 值上增减、`Update` 传非函数会抛可捕获的 `TypeError`，锁在异常后保持可用。
- 非 `await` 的异步调用在被调用时立即启动；`await` 一个无返回值异步函数得到 `void`（与语言 `null` 不同，`??` 不触发右侧）。

## 2026-12-07（惰性推导式、管道与集合容量）

**语法**

- 新增圆括号惰性推导式 `(投影 for 变量 in 来源 if 条件)`，支持多段 `for`；方括号列表推导式保持立即求值不变。创建时只求值一次最外层来源，取遍历器、读取、过滤与投影延迟到消费；重复来源每次重新计算，单次来源第二次遍历报错。外层变量按绑定读取：同一帧内闭包在函数返回后的写回对后续消费可见，三模式一致。
- 新增管道运算符 `|>`：把左侧值作为右侧调用的第一个参数，`a |> F(b)` 等价于 `F(a, b)`；左侧只求值一次且先于右侧显式参数求值，左结合，优先级低于三元/`??`/逻辑/比较/算术；右侧支持函数引用、调用表达式和点链，管道本身不隐式 `await`。

**API**

- 新增惰性序列全局函数 `Where`、`Select`、`SelectMany`、`Take`、`Skip`，均返回可流式组合的惰性序列，回调按需执行；`ToList`、`Any`（短路）、`Fold`、`ForEach` 立即消费。`Take`/`Skip` 负数在调用时即报参数错误，`Take(0)` 不触碰上游。
- 新增列表容量全局函数 `ListWithCapacity(n)` 立即预留至少 `n` 个位置（元素数量仍为 0，超过 `n` 继续正常扩容）；`ListWithCapacityHint(expected, min: 4)` 空列表不分配元素数组，首次追加按 `min` 分配，之后参考 `expected` 渐进增长，不一次跳到提示值、不缩容。`n`/`expected`/`min` 为负数或非整数报参数错误。
- 新增异步有界数据流全局函数 `ParallelMap(source, callback, concurrency, capacity, ordered)`、`Buffer(source, capacity)`、`WithCancellation(source, token)`、`ToListAsync(source)`、`ForEachAsync(source, action)`：创建只建流水线不执行回调；`concurrency` 与 `capacity` 必须大于 0，回调必须返回任务；按输入顺序或完成顺序交付，`capacity` 为已接收未交付项数上限形成背压；首个回调故障取消流水线并保留原异常，外部取消单独上报；流水线只关闭自建的 Channel。

## 2026-12-07（空值合并与安全成员访问）

**语法**

- 新增空值合并运算符 `??`：左侧只求值一次，仅当结果为 `null` 时求值并返回右侧；`false`、`0`、空串不触发；左结合，优先级低于逻辑运算、高于三元。
- 新增安全成员访问 `?.`：接收者为 `null` 时直接得到 `null`，方法实参不求值，接收者只求值一次；非空时与普通 `.` 一致。只保护紧随的一次访问（`a?.b.c` 等价于 `(a?.b).c`），缺失成员与方法异常照常传播。
- `?.` 只用于读取：作为赋值目标（含嵌套成员链）或 `del` 目标会在解析期报错，`del obj?.x` 有专用诊断；LSP 同步给出同一错误。
- 模式差异：IL 模式中 `?.` 的值类型成员结果按 `object` 装箱；IL 对不存在的成员在编译期报错（与 `.` 的既有行为一致）。

## 2026-12-06（弃元与变量删除）

**语法**

- 新增弃元 `_`：`_` 只能作为弃元，不能作为变量名或成员/属性名——赋值、解构目标、Lambda 与具名函数形参（含单个 `_`）、`for _ in` / `async for _ in` 循环变量写 `_` 时只求值不绑定、不可读取；`_ : T <- ...` 声明、类成员/字段/方法/枚举成员声明 `_`、`obj._` 的读取与赋值、对象解构属性键 `{_: v}` 在解析期报错。迁移注意：原先靠 `_` 保存值或作成员名的代码需改用正常名字（如 `_name`），`__` 与普通字典字符串键（如 `d["_"]`）不受影响。
- 新增 `del identifier` 删除变量绑定：删除后读取、重复删除、删除未声明名字都会报错，重新赋值恢复同一绑定，闭包捕获的绑定双向可见删除状态；类、函数、模块声明、导入与内置符号不能删除，普通变量保存的函数值可以删除。迁移注意：`del` 成为保留字，小写 `del` 不能再作标识符（`Del`、`delX` 不受影响）。
- 模式差异：对象解构赋值 `{field: name} <- obj` 仍只在解释模式可用，IL 与虚拟机模式报不支持；`del` 在 IL 与虚拟机模式对未声明/只读目标于编译期报错，解释器在运行期报错。

## 2026-12-06（声明类型运行时校验）

**语法**

- 解释模式在函数体内对带类型注解的局部变量做声明类型校验：后续赋不相容类型的值会报错，与虚拟机模式一致；IL 模式不做同等校验。

## 2026-12-05（持久化全局值）

**API**

- `build-dll` 中值类型全局变量从动态集合取值后，可正常调用实例方法和作为动态方法实参传递。

## 2026-12-05（集合验收缺口）

**语法**

- VM 闭包内可读取和修改捕获集合的下标，包括捕获的索引键与嵌套索引。

**API**

- `build-dll` 生成的原生泛型集合可正常加载和运行；解释模式 JSON 嵌套集合往返保留小数、空值及转义文本，JSON 对象支持字符串键索引。

## 2026-12-05（持久化闭包状态）

**API**

- 持久化 DLL 中的逃逸闭包在连续调用及异常退出后保留自身捕获变量的修改，与内存 IL 执行一致；IL 闭包内部重绑定捕获的函数变量后，后续调用可见新绑定。

## 2026-12-04（数值相等比较）

**语法**

- 解释模式数值相等比较使用精确比较，与 IL 模式一致。

## 2026-12-03（网络边界契约）

**API**

- `SocketClient` 正确接收跨读取边界的 UTF-8 字符，并提供 `IsReadClosed` 区分远端发送方向结束与连接关闭；`WebSocketClient` 派发空消息。
- `MqttClientWrapper` 按订阅顺序等待异步事件处理，显式断开时向调用方传播取消和错误。
- 解释模式向 .NET 原生方法传递数组参数时，保留引用类型和可空值类型数组中的 null；非空值类型数组中的 null 会报错。

## 2026-12-03（三端边角对齐与工具链收尾）

**语法**

- 虚拟机模式 `&&` / `||` 补齐短路求值，与解释器及 IL 模式语义一致。
- 解释器模式同步生成器支持在 C 风格 `for` 循环中使用 `yield`。

**API**

- `init` 生成的 `o8package.json` 脚本模板统一省略 `old8lang` 前缀；`run <脚本名>` 兼容历史 `old8lang`/`Old8Lang.App` 前缀，新增 `-vm` / `build-dll` 脚本分发，并将文件名后的 `--env`、`--perf`、`-D` 选项透传给目标命令。
- IL 模式补齐 `Task.Await()`、`Char(int)`、`GetType(string)`、`IsInstanceOf`/`HasMember`、`Len(Dict())`/`Dict().Count()`，并统一 `Type.IsClass()` / `IsInterface()` / `IsPrimitive()` / `IsGeneric()` / `IsAssignableFrom()` 返回原生 `bool`。
- IL 与虚拟机模式补齐全部扩展 JSON 全局函数（`JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonIsValid`、`JsonMinify`、`JsonPrettify`、`JsonMerge`、`JsonCompare`、`JsonGetValue`）。
- 虚拟机模式字符串 `PadLeft`/`PadRight` 支持第二个填充字符参数，运算符重载支持 Mixin 方法，`.o8c` 字节码序列化支持枚举/数组常量与类 Mixin 元数据往返。

## 2026-12-03（既有工程与跨模式一致收尾）

**语法**

- 虚拟机模式逻辑运算符 `&&` / `||` 对齐短路求值语义，左侧决定结果时不再执行右侧表达式。
- 解释器同步生成器支持在 C 风格 `for` 循环体内使用 `yield` 并通过 `for-in` 迭代（含嵌套循环与提前 `break`）。

**API**

- `old8lang init` 生成的 `o8package.json` 脚本模板不再附带冗余 `old8lang ` 前缀；`run <脚本名>` 自动兼容剥离历史配置中的 `old8lang` / `Old8Lang.App` 前缀，新增 `-vm`、`build-dll` 调度并向目标命令透传 `--env` / `--perf` / `-D` 等尾随参数。
- IL 模式补齐 `Task.Await()` 实例方法、`Char(int)`、`Len(Dict())` / `Dict().Count()`、反射 `GetType(string)` / `IsInstanceOf` / `HasMember` / `Type.IsClass()` 等返回原生布尔，并同步为 IL 与虚拟机模式补齐全部扩展 JSON 全局函数（`JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonIsValid`、`JsonPrettify`、`JsonMinify`、`JsonMerge`、`JsonCompare`、`JsonGetValue`）。
- 虚拟机模式补齐字符串 `PadLeft` / `PadRight` 第二个填充字符参数、`Mixin` 运算符重载查找，以及含数组常量的 `.o8c` 字节码二进制序列化往返。

## 2026-12-03（跨模式对齐收尾与工具链完善）

**语法**

- 虚拟机模式逻辑运算符 `&&` / `||` 对齐短路求值语义（与解释器、IL 一致），且支持 Mixin 提供的运算符重载方法。
- 解释器同步生成器中 C 风格 `for` 循环内使用 `yield` 现已可正常推进与恢复，与 `while`、IL、虚拟机模式一致。

**API**

- `old8lang init` 生成的 `o8package.json` 脚本模板统一省略冗余的 `old8lang` 前缀；`run <脚本名>` 新增自动剥离历史配置前导 `old8lang` / `Old8Lang.App` 前缀、支持 `-vm` / `build-dll`，并透传文件名后的 `--env`、`--perf`、`-D` 等参数。
- IL 模式补齐 `Task.Await()` 实例方法、`Char(int)`、`Len(Dict())` / `Dict().Count()`、`GetType(string)`、`IsInstanceOf` / `HasMember` 用户类反射，`TypeLangValue.IsClass()` / `IsInterface()` / `IsPrimitive()` / `IsGeneric()` / `IsAssignableFrom()` 统一返回原生 `bool`；IL 与虚拟机模式补齐全部扩展 JSON 全局函数（`JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonIsValid`、`JsonMinify`、`JsonPrettify`、`JsonMerge`、`JsonCompare`、`JsonGetValue`）。
- 虚拟机模式字符串 `PadLeft` / `PadRight` 补齐第二个字符串填充字符参数，与解释器、IL 一致；字节码序列化补齐数组常量与类 Mixin 元数据往返支持。

## 2026-12-03（既有工程与跨模式 API 对齐）

**语法**

- 虚拟机模式 `&&` / `||` 逻辑运算对齐短路求值语义，与解释器和 IL 模式一致。
- 解释器同步生成器支持 C 风格 `for` 循环内的 `yield`（含嵌套 `for` 与提前 `break`）。

**API**

- `init` 生成的 `o8package.json` 脚本模板去除前导 `old8lang` 前缀；`run <脚本名>` 自动剥离历史配置中的 `old8lang`/`Old8Lang.App` 前缀，新增支持 `-vm`/`build-dll` 子命令，并透传文件后的 `--env`、`--perf`、`-D` 等选项。
- IL 模式补齐 `Task.Await()`、`Char(int)`、`GetType(string)`、`IsInstanceOf`/`HasMember`/`HasMethod`/`HasField`（用户类）、`Dict()` 与 `Len(Dict())`/`Dict().Count()`，以及 `TypeLangValue.IsClass()` 等返回原生 `bool`。
- IL 与虚拟机模式统一补齐扩展 JSON 全局函数：`JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonIsValid`、`JsonMinify`、`JsonPrettify`、`JsonMerge`、`JsonCompare`、`JsonGetValue`。
- 虚拟机模式 `string.PadLeft`/`PadRight` 支持第二个字符串填充字符参数；类混入（`mixin`）与跨模块类的运算符重载（如 `_getitem`）在虚拟机模式下可用。

## 2026-12-03（IL CLI DLL 输出与工具链增强）

**语法**

- IL 模式增强类型推断覆盖：异步函数支持从调用点推断无注解参数类型；作为已知委托实参传入的 Lambda 支持反向推断参数类型。
- 虚拟机模式 `&&` / `||` 与解释器、IL 对齐短路求值语义；解释器同步生成器支持 C 风格 `for` 循环内 `yield`。

**API**

- 新增 `build-dll`（别名 `-dll`、`compile-dll`）命令行入口：支持将 `.old8`/`.ol` 源码编译为标准 .NET CLI `.dll`（`--type exe` 可直接通过 `dotnet <out>.dll` 独立运行，`--type lib` 导出顶层静态函数与用户定义类供 C# 等 .NET 语言引用），支持 `-o/--output`、`--name`、`--namespace`、`--entry-class`、`--no-runtimeconfig`、`--no-deps`、`--no-copy-runtime` 选项。
- `-il` 新增 `--disasm-all` 与 `--disasm-filter <名称>` 选项，支持反汇编全部已编译方法或按名称筛选，并在运行摘要中输出 `IL Compile Time`。
- `run` 命令新增 `--mode <il|f|vm|s>` 与 `-vm` 模式切换支持；`init` 生成的 `scripts` 统一省略 `old8lang` 前缀，`run <脚本名>` 自动兼容历史 `old8lang`/`Old8Lang.App` 前缀并透传文件参数后的选项（如 `--env`、`--perf`、`-D`）。
- IL 与虚拟机模式补齐扩展 JSON 全局函数（`JsonIsValid`、`JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonPrettify`、`JsonMinify`、`JsonMerge`、`JsonCompare`、`JsonGetValue`）；IL 模式对齐 `Task.Await()`、`Char(int)`、`Dict()`、`GetType(string)`、`IsInstanceOf`/`HasMember` 与 `TypeLangValue.IsClass()` 等返回原生布尔；虚拟机模式对齐 `PadLeft`/`PadRight` 填充字符参数与 Mixin 运算符重载。

## 2026-11-28（运算符重载三端对齐）

**语法**

- IL 模式补齐用户自定义运算符重载（普通类与泛型类均支持 `_add`、`_sub`、`_mul`、`_div`、`_mod`、`_pow`、`_eq`、自动 `!=`、`_lt`、`_gt`、`_le`、`_ge`、`_getitem`、`_setitem`，支持链式运算、动态 `object` 上下文、继承多态与 `null` 安全比较）。
- 解释器、IL 与虚拟机三种模式统一新增一元运算符重载：`_neg()`（`-x`）与 `_not()`（`!x` / `not x`），并补齐虚拟机模式的索引运算符重载 `_getitem(key)` / `_setitem(key, value)`。

## 2026-11-28（调试与性能监控）

**API**

- `-f`、`-il`、`-vm` 统一支持 `--perf`、`--perf-detailed` 与 `--perf-output <文件>`；报告格式按扩展名选择 text/json/csv/markdown，`profile stop` 也可输出报告。
- DAP 变量作用域新增 `Memory & Runtime`：托管堆、累计分配、GC 堆、工作集、GC 次数/暂停占比，以及函数级分配 Top 5。
- DAP `evaluate`、条件断点与变量监视共用只读表达式求值器：支持括号与优先级、短路、算术/比较、索引与切片、成员访问与只读方法调用、`is`/`in`/`??`/三元与字符串插值，并可读取闭包捕获变量；求值不会修改程序状态。
- DAP 断点新增 `hitCondition`（如 `5`、`%3`、`>=2`）与 `logMessage`（`{expr}` 插值，只记录不暂停）；支持跨文件/模块断点，模块动态加载后自动补挂。
- DAP 新增 `caught`/`uncaught` 异常断点与 `exceptionInfo` 请求。
- 新增 `attach` 请求与 `Old8Lang.App --dap --listen [host:]port --program 文件 --wait-for-attach --auth-token 令牌`；绑定非回环地址时强制令牌校验，`pathMappings` 支持客户端/服务端路径双向映射。
- DAP 栈帧新增 `instructionPointerReference`，新增 `disassemble` 请求与按 `sourceReference` 拉取模块源码的 `source` 请求。
- DAP `launch` 新增 `"mode": "interpreter"`，无需编译字节码即可在解释模式下断点/单步/求值，`Memory & Runtime` 的 `Execution mode` 会显示 `interpreter`。
- `-il` 新增 `--disasm`：反汇编穿插 `.old8` 源码行并解析方法/字段/类型/字符串 Token；IL 模式未捕获异常的报错位置改为精确的语句行列号。
- `-il --perf` 报告新增同步命名函数的调用次数、耗时与线程分配排行。
- VS Code 扩展新增 `Old8Lang: 性能与内存分析当前文件` 命令，用 Webview 展示 `--perf-output` JSON 的执行统计、托管堆趋势、函数耗时/分配热点与对象池复用率。
- DAP 的 `setExceptionBreakpoints` 在 `mode: "interpreter"` 下支持 `uncaught`（暂停后可查询 `exceptionInfo`），`caught` 返回 `verified: false`。

## 2026-11-28（类型推断补遗）

**语法**

- 泛型函数与泛型类的类型参数可以省略：三种模式都按实参（构造函数则按构造实参）的静态类型推断，例如 `second(1, 2.5)` 推断为 `double`、`Pair(1, 2.5)` 推断为 `Pair<double>`。
- 解释模式与 IL 模式下，若类实例写入的字段未在类体中声明（只在 `init` 里写 `this.x <- ...`），现在会明确报 `字段 'x' 未声明`；IL 模式在编译期报错，不再出现运行期 `invalid program`。虚拟机模式仍允许动态新增字段。

**API**

- 新增错误类型 `FieldNotDeclaredError`，错误码 `FIELD_NOT_DECLARED_ERROR`。

## v1.0.0 (2026-11-28)

Old8Lang 1.0.0 正式发布：解释模式、IL 模式与虚拟机模式三大后端核心语义对齐，完整提供异步与并发、泛型与约束、LINQ、LSP/DAP 工具链与统一远程包管理。

**语法 / 语义**

- 三种模式均支持步长范围 `[1~10:2]` 和字符范围 `['A'~'Z']`。
- 三种模式统一类字段可变集合初值为每实例独立（虚拟机模式下不同实例不再共享同一集合初值）。
- 三种模式均支持异步 Lambda、异步函数装饰器，以及三元及以上元组解构的 `match` 匹配。
- IL 模式支持在复合表达式内部（算术、调用实参、集合/字典/元组/模板字面量、短路逻辑与三元表达式）使用 `await`，支持对动态 `object` 操作数进行算术运算，且异步生成器的 `yield` 采用非阻塞挂起（暂停时不占用线程池线程）。
- 三种模式统一在变量赋值时递归校验带元素类型注解的集合（如 `list<int>`、`dict<string, int>`），并统一 `spawn` 线程 `Join()` 后的异常消息口径。

**API**

- 命令行新增 `-v` / `--version`（等价于 `-var`）与 `--help`（等价于 `-h`）别名，版本号正式更新为 `1.0.0`。

- 统一远程包管理协议为 `Old8Lang.PackageManager.Server`：新增 `old8lang search` 与 `old8lang registry` 命令（支持通过 `--registry`、`OLD8LANG_REGISTRY`、`o8package.json` 的 `registry` 字段或 `~/.old8lang/config.json` 切换到自建私有服务器），`old8lang publish` 支持直接上传包及签名到远程仓库（`--local-only` 保留仅本地打包），安装包自动解压到 `{packagesDir}/{packageId}@{version}/` 并支持读取 `o8package.json` 的 `main` 入口。
- 移除直接从 HTTP/HTTPS URL 导入模块（`import "https://..."`），统一改为通过 `old8lang install` 安装第三方包。
- `Type` / `type` 与 `TypeOf` 在三种模式下统一返回语言类型名（如 `Int`、`Double`、`String`、`List`、`Array`、`Dictionary`、`Null`），枚举成员值统一返回 `Int`。
- IL 与虚拟机模式补齐 `Math`/`Regex`/`Crypto`/`Csv`/`Time`/`Vector`/`Net` 等标准库的导入、别名、选择性导入与命名参数调用。

---

## 2026-11-27

**语法 / 语义**

- VM 模式支持用 `as` 将字典转换为本地或导入类的实例。字典中省略的字段保留类声明中的默认值。

**API**

- VM 模式下，`JsonSerialize` 及其别名可将类实例字段、嵌套集合和标量序列化为 JSON。
- `Old8Lang.App` 新增 `--dap` 模式，通过标准 Debug Adapter Protocol（stdio）提供虚拟机断点、条件断点、函数断点、按行单步、调用栈、局部/全局变量查看与表达式求值。
- Language Server 新增 Call Hierarchy、Type Hierarchy 与 Inline Values（支持通过 `old8lang/updateDebugSnapshot` 同步调试变量快照），成员补全按访问位置过滤私有/受保护成员。
- VS Code 扩展新增 `old8lang` 调试配置（`launch`）与「Old8Lang: 调试当前文件」命令。

---

## 2026-11-24

**语法 / 语义**

- 分组查询与查询延续修复了多处跨模式差异，包括空键分组和延续变量遮蔽外层变量。

---

## 2026-11-23

**语法 / 语义**

- IL 模式的异步函数现已支持在 `catch` 与 `finally` 块中使用 `await`，并支持含 `yield` 的异步生成器与 `async for-in` 迭代。
- 虚拟机模式对类的 `private` / `protected` 实例字段与静态字段补齐了运行期访问控制，外部读写私有字段现在会报 `ACCESS_VIOLATION_ERROR`（不再静默放行）。
- IL 模式的元组赋值可从数组或列表中解构元素，也支持运行时确定类型的右值。
- 三种模式的元组赋值支持嵌套模式，例如 `(a, (b, c)) <- (1, (2, 3))`。
- IL 查询中的连接结果可在后续过滤、投影和排序中使用对应行的内层变量与分组。

**API**

- 三种执行模式统一新增 `Task.Completed()`、`Task.WaitAll(tasks)` 与 `Task.WaitAny(tasks)` 静态方法。
- 虚拟机模式的数组和列表集合方法支持更多混合调用；数组专用排序方法对字符串按字典序排序。
- 虚拟机模式的原生全局函数支持按名称绑定参数，并校验重复、未知和缺失的参数。

---

## 2026-11-22

**语法 / 语义**

- IL 模式的异步函数现在可以读写顶层变量：`await` 前后对全局变量的读写与解释器、虚拟机一致。
- IL 模式的异步 `try/catch/finally` 组合不再导致进程崩溃；`return` 位于 `try` 中时会先执行
  `finally`，再完成任务。

**API**

- IL 模式的 `Task.Run` / `Task.StartNew` 会在线程池上真正调用传入的函数值并等待结果，
  不再返回空的已完成任务。

---

## 2026-11-15

**语法 / 语义**

- 数组与列表的 `+` 现在在三种模式下都按顺序拼接：数组 + 数组得到数组、列表 + 列表得到列表；
  混合数组与列表仍报「不支持加法」。
- 虚拟机补齐 `in` 运算符（数组/列表按值、字典按键、字符串按字符或子串），
  与解释器、IL 模式结果一致。
- 范围字面量的 `>` / `<` 只排除端点、不再翻转方向：端点相等且被排除时（如 `[5>~<5]`）
  三种模式都得到空数组。
- 数组、列表、字符串与字典支持 `.Length` 属性（等价 `len(x)`），三种模式一致；
  字典上键名为 `"Length"` 时用 `d["Length"]` 访问。
- `null` 的显示与 `null.ToStr()` 在三种模式下都输出小写 `null`（类型名仍是 `Null`）；
  IL 的字符串插值不再把 `null` 变成空串。

---

## 2026-11-14

**API**

- IL 模式的 `List` / `Dictionary` / `Array` 其余实例方法（如 `Chunk`、`Flatten`、`Slice`、`Pairwise`、
  `Aggregate`、`GroupBy`、`Zip`、`Clone`、`Merge`、`Permutations` 等）现在可以在集合字面量或原生集合接收者上调用，
  行为与解释器一致；列表与字典的增删改清、数组的 `Set` 会作用到原集合本身，别名可见修改。

---

## 2026-11-13

**语法 / 语义**

- 泛型 `class` 与 `mixin` 声明支持在类型参数列表后使用 `where` 子句声明约束，例如 `class Box<T> where T: int { ... }`；三种执行模式均可解析和执行已验证的约束类。

**API**

- .NET 宿主可通过 `Old8HostBuilder` 显式注册标准库模块并创建独立的模块目录；官方模块注册入口为
  `Old8Lang.Modules.Official.OfficialModules.RegisterAll(...)`。CLI 的现有命令和 Old8 `import` 名称不变。

---

## 2026-11-11

**语法 / 语义**

- IL 模式的具名函数、lambda 和类方法可以读写顶层变量（包括函数声明在变量之前的前向引用）；
  被函数引用的顶层变量会作为运行期全局槽位共享，函数内的同名参数、局部变量和字段仍按原有作用域遮蔽。
  异步函数尚未接入该模型。
- IL 模式的基础 LINQ 查询可按每个输入元素正确计算 `let`、`where` 和 `select`，并支持在投影前按多个键稳定排序。
- IL 模式的泛型类方法可返回引用自身或另一组类型参数的泛型类实例。
- IL 模式支持对列表 `FindAll` 的结果继续调用实例方法。
- IL 模式的泛型列表扩展方法可保留已验证的嵌套列表别名和返回接收者，并写回列表修改；部分泛型约束与集合类型仍待完善。
- 解释器与 IL 模式支持使用元组模式给变量赋值；IL 模式要求右侧具有元组类型。
- VM 模式支持通过模块名、模块别名或选择性导入调用已验证的 `Math` 标准库函数。

**API**

- IL 模式的 `Print` / `PrintLine` 会输出全部参数，布尔值和集合使用语言显示格式。
- IL 模式中捕获的异常可调用 `ToStr()` 查看错误信息。
- IL 模式的字符串 `Length()` / `Count()` 返回整数并可继续参与表达式。
- 解释器和 IL 模式支持通过 `Thread.CurrentThread` 和 `Thread.CurrentThread()` 获取实际执行线程。

---

## 2026-10-24

**语法 / 语义**

- **lambda 可写回外层局部变量**：闭包内对局部变量的赋值会传回外层，外层在闭包创建后重新赋值时闭包也能读到；
  解释器与虚拟机行为一致，也与其具名嵌套函数一致。
- **脚本顶层 C 风格 `for` 循环变量属于循环作用域**：循环体内创建的闭包捕获当轮的值（`012` 而非 `333`），
  循环结束后该变量不可见；解释器与虚拟机一致。
- **泛型类可以省略类型参数**：由构造函数实参推断（`Box(123)` 推断 `T = int`），并会按实际类型校验接口 /
  `new()` 等约束；可空类型参数 `T?` 接受具体值或 `null`。
- **同一模块的符号可以重复导入**：模块体只执行一次，再次导入返回其导出符号。
- **负索引在三模式统一**：数组 / 列表 / 字符串 / 元组都支持 `[-1]` 表示末尾元素，IL 模式同样生效；
  越界统一抛 `INDEX_ERROR`。
- **虚拟机支持数组解构赋值** `[a, b] <- 序列`（此前只有解释器支持）；右值可以是列表或数组，
  多余元素忽略。
- **虚拟机异步函数显式 `return null` 保留为 null**：任务结果显示为 `Task(Completed: Null)`，
  与解释器一致，不再与「没有返回值」混同。

**API**

- 虚拟机静态类补齐 `TestRunner`（`Describe` / `It` / `Test` / `RunTest` 可执行虚拟机里的函数值）、
  `Mock`（全部静态方法）与 `TaskScheduler.Default`。
- 虚拟机补齐 `Task.Factory.StartNew`、`Thread.CurrentThread`、`Task.Delay` 的 `CancellationToken` 参数；
  静态类方法可取值为函数后调用（`f <- Task.Delay; await f(10)`）。
- 虚拟机错误信息统一使用语言类型名（`List` / `Dict` / `Tuple` …），不再泄露 ``List`1`` / `Int32` 这类 .NET 名字。
- `-vm` 新增工具参数：`--disasm` 执行前反汇编、`--profile` 执行后打印性能报告、
  `--debug-session` + `--break <行号>` 启动交互式断点调试。

---

## 2026-10

**语法 / 语义**

- 扩展声明现在接受目标类型的泛型参数、声明级约束和 `where` 子句；当前这些参数仅参与语法解析，
  运行时仍按基础目标类型注册，约束不会自动校验。
- 执行模式的「编译模式」更名为 **IL 模式**：命令行为 `-il`，`-c` 保留为等价别名；
  `o8package.json` 的 `runtime` 取值由 `compiler` 改为 `il`，旧值继续识别。
- 虚拟机模式支持**函数装饰器**（`@decorator`）；**异步函数**的装饰器报 `VM_UNSUPPORTED_ERROR`。
- 虚拟机模式闭包改为**按引用捕获**：闭包可写回外层局部变量，外层在闭包创建后的赋值闭包也能读到。
- 虚拟机模式字典遍历语义与顺序对齐解释器 / IL：单变量绑定到 `(键, 值)` 元组，按插入顺序。
- `spawn` 明确为「只创建线程，**必须再调用 `Start()`** 才会执行」；`Join()` 可取回线程函数的返回值。
- **`super.method(args)` 修正**：此前任何 `super.xxx(...)` 都被当成父类构造函数调用（只查 `init`），
  于是 `super.speak()` 会去调父类的 `init` 或静默返回 `null`；现在只有 `super.init(...)` /
  `super.父类名(...)` 走构造函数，其余按普通父类方法调用并返回其结果。
- 线程组合方法修正：`t.Then(f)` 会自动启动 continuation 返回的线程；`t.WithTimeout(ms)` 现在真的会超时
  （超时抛 `TimeoutException`），此前只是启动定时器却仍然无限等待。

**API**

- 虚拟机模式新增 `TaskCompletionSource()` 与 `CancellationTokenSource()`（含 `(timeout)` 重载）
  的类形式：前者支持 `SetResult` / `SetException` / `SetCanceled` / `TrySet*` 与 `.Task`，
  后者支持 `Cancel` / `CancelAfter` / `Dispose` / `IsCancellationRequested`。
- **`GetType` 支持内建类型名**（`int` / `double` / `bool` / `char` / `string` / `null` /
  `array` / `list` / `dict` / `tuple`），取到的类型值可用于 `.IsPrimitive()`；
  **`TypeOf` 支持任意值**（非类实例返回 `Int` / `List` / `Dictionary` / `Tuple` 等类型名，
  错误值返回异常类名如 `ZeroDivisionError`）。
- 类型值现在可与同名的类型值或字符串比较（`GetType("A") == GetType("A")`）。
- 虚拟机模式下 `TypeLangValue` 的 9 个实例方法（`IsClass` / `IsInterface` / `IsPrimitive` /
  `IsGeneric` / `IsAssignableFrom` / `GetBaseType` / `GetInterfaces` / `GetMethodNames` /
  `GetFieldNames`）全部可用，此前整族抛 `ArgumentException`。
- **跨模式行为差异收敛（虚拟机模式）**：集合直接打印与 `.ToStr()` 一致；元组 `.Count()` 可用；
  原生容器支持负索引；无返回值的原生函数归一化为 `VoidLangValue`（`r == null` 为 `false`）；
  `await` 的结果可直接满足 `-> int` / `-> string` / `-> list` 等返回类型注解；
  运行期错误带源码行列与上下文，整数除/模零改抛语言错误 `ZERO_DIVISION_ERROR`；
  含 `await` 的异步生成器与 `async for k, v in ...` 多标识符解构均可用。
- 虚拟机模式支持静态类 API：`Task.Delay` / `WhenAll` / `WhenAny` / `FromResult` / `FromException` /
  `Run` / `StartNew`，`Thread.Sleep`，以及 `Assert` 的 24 个断言方法。
- 虚拟机模式下断言失败改抛 `AssertionError`（语言层 `try/catch` **可以**捕获；
  解释器下抛普通异常，捕获不到——这是有意的跨模式差异）。
- **IL 模式支持高阶实例方法**：列表的 `FindAll` / `FlatMap` / `GroupAdjacentBy` / `Partition` /
  `Single` / `SingleOrDefault` / `SkipWhile(Indexed)` / `TakeWhile(Indexed)`，字典的
  `Map` / `Filter` / `ForEach`，以及 `SelectMany` / `SortBy` / `Zip3` / `Sum(selector)` /
  `Average(selector)` / `Max(selector)` / `Min(selector)` / `Array.GroupAdjacentBy` 不再抛
  `NotSupportedException`（lambda 需带参数类型注解，且仍不支持读写外层局部变量）。
- **IL 模式支持扩展方法与线程**：`extension` 声明的方法可在 IL 下调用；`spawn(f)` 会创建真实线程，
  `Thread` 的 `Start` / `Join` / `IsAlive` / `Then` / `Cancel` / `Retry` / `WithTimeout` 可用
  （`Retry` 写作 `spawn(f).Retry(n)`）。
- **虚拟机模式支持数组排序与 Task 实例方法**：`Array` 的 `QuickSort` / `HeapSort` /
  `SelectionSort` / `InsertionSort` / `MergeSort` / `BubbleSort` 及通用 `Sort()` / `IsSorted()`；
  Task 的 `Then` / `Catch` / `Finally` / `ContinueWith`。字符串排序统一按长度（与解释器一致）。
  虚拟机模式下 `Thread` 的 `Then` / `WithTimeout` / `Retry` / `Cancel` 同日起可用
  （`Cancel` 只对尚未 `Start()` 的线程生效；`Retry` 只能用于 `spawn(...)` 创建的线程）。
- **移除 `Image` 标准库**：图像读写与处理（加载/保存、缩放、裁剪、旋转、翻转、滤镜、绘制等）
  已整体删除，`import "Image"` 不再可用。

---

## 1.0.0 rc8

**语法**

- **运算符重载**（Python 风格）：`_add` `_sub` `_mul` `_div` `_mod` `_pow`、比较运算 `_eq` `_lt` `_gt` `_le` `_ge`、
  索引 `_getitem` / `_setitem`；`!=` 由 `_eq` 取反自动实现。
- **函数装饰器**：`@decorator`、`@decorator(args)`、多层堆叠（自下而上应用）。
- **结构化文档注释**：`///` 支持 Google / Sphinx / JavaDoc / 中文四种风格。

**API**

- `extern` 新增 `dotnetdll:` 前缀，区分 .NET 托管 DLL 与 C/C++ 非托管 DLL。
- `extern "C#:程序集名" 类名 { ... }` 导入程序集静态方法（`C#:` / `cs:` / `csharp:` 前缀）。
- 全局函数（60+ 个）与原生函数（.NET 方法 / P/Invoke / Python）均支持**命名参数**。
- 新增 `GetFunctionInfo(...)` 查询函数的参数信息。
- **反射**：类型信息查询、动态方法调用与字段访问（含 private 成员）、动态实例创建、类型检查。

---

## 1.0.0 rc7

**语法**

- `native` 与 `native extern` 统一为 **`extern`**（旧写法需替换）。
- 一元 `!` 运算符支持前缀与嵌套（`!val`、`!!a`、`!(10 > 5)`）。

---

## 1.0.0 rc6

**API**

- 语言服务器新增：文档符号、签名帮助、代码格式化、代码操作、文档链接。

---

## 1.0.0 rc5

**语法**

- **`extern` 原生函数导入（P/Invoke）**：三种调用约定 `cdecl`（默认）/ `stdcall` / `winapi`、
  函数别名、块级批量导入、按函数指定调用约定。

---

## 1.0.0 rc4

**语法**

- `params` 可变参数：必须是最后一个参数、必须声明为数组类型（`array<T>`）。
- 泛型集合类型注解：`list<T>`、`array<T>`、`dict<K,V>`，支持嵌套；IL 模式下做编译期元素类型检查。
- `///` 结构化文档注释。
- **`using` 语句**：自动资源管理，块结束时调用对应 `Dispose`（两种形式：`using v <- 资源` 与 `using 已有变量`）。
- **`select` 语句**：Go 风格 Channel 多路选择（`case ch <- value ->`、`case value from ch ->`、`default ->`）。
- 并发原语由 `Async` 标准库迁为**内置全局函数**，共 8 类 57 个，无需导入。

**API**

- 数组新增 `Length()` 方法（与 `Count()` 等效）。

---

## 1.0.0 rc3

**语法**

- **枚举** `enum`：自动递增、显式值、混合使用。
- **Mixin、抽象类、接口**。
- **泛型**：泛型函数与泛型类、约束（`&` 组合）、`where` 子句、可空泛型类型参数（`<T?>`）。
- **类型注解**：联合类型 `A | B`、交叉类型 `A & B`、可空类型 `T?`。
- **表达式**：三元表达式、`match` 模式匹配（值匹配、变量绑定、通配符 `_`、元组解构、
  类型匹配 `case x:int`、守卫条件 `if`、范围匹配 `[0~12]`）、`is`、`in`。
- **生成器与异步**：`yield`、异步流 `async for-in`、异步生成器；`spawn`、`async`/`await`、`lock`。
- 列表声明语法改为 `{...}`，与字典 `{"key": value}` 风格统一。
- `this` / `super` 关键字。

**API**

- 新增标准库：机器学习、序列化、数据库、图像、模板引擎、网络。
- 包管理：`o8package.json` 项目文件、第三方库目录 `~/.old8lang/packages/`。

---

## 1.0.0 rc2

- 新增三元表达式、`break` / `continue`、`try-catch`。
- 列表声明语法一度改为 `list[...]`（后续版本改回 `{...}`）。

---

## 1.0.0 rc1

- 类声明调整、类型系统改进。

---

## 0.8.0（2024-10-04）

- 新增 JSON 操作与基本方法。
- 用反射支持自定义方法。
- 新增类型转换。
- 缩进解析改为大括号块。

---

## 0.2.0 / 0.3.0

- 支持字典、列表、数组、元组（当时仅二元）。

---

## 0.1.0

- 原生函数与引用语句：`import <context>`、`[import "<dll>" <class> <method> <nativemethod>]`。
