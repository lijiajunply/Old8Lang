# Playground 设计

§5 的 VM 递归保护已于 2026-12-28 实现，进度见 [task.md](task.md)。标注“实测”的结论来自临时副本中的原型，原型已删除，数据汇总在 [§9](#9-实测数据)。

## 1. 整体结构

```text
页面主线程（编辑器、输出、按钮）
    │  postMessage：run / output / done
    ▼
Web Worker（.NET wasm 运行时）
    │  [JSExport] Run(code, input)
    ▼
Old8Lang.Playground.Core：解析 → 编译字节码 → 预检 → VM 执行
```

VM 执行时会占住所在线程，所以必须放进 Worker。停止就是直接终止 Worker 再建一个新的，不需要在 VM 里加取消检查。

## 2. 项目划分

| 项目 | 目标 | 职责 | 项目引用 |
|---|---|---|---|
| `Old8Lang.Playground.Core/` | `net10.0` 类库 | 执行流程、模块清单、预检、错误转换。不含任何浏览器 API | Interpreter、VirtualMachine、Runtime、Old8LangLib |
| `apps/Old8Lang.Playground/` | `browser-wasm` 应用 | `[JSExport]` 入口、Worker 脚本、页面 | Playground.Core |

拆成两个，是为了让 Core 能直接用 xUnit 测试，wasm 项目只剩一层薄壳。这与 `Old8Lang.Ide.Core` 和 `apps/Old8Lang.Ide` 的划分一致。

**为什么要引用 Interpreter**：解析入口 `LangInterpreter.Build` 在其中，字节码编译器处理模块时也要通过它创建解释宿主。用户代码仍只由 VM 执行。

**为什么不用 `Old8Lang.Hosting`**：它引用 Compiler 和 GuiLib，会把 IL 后端带进下载包。Playground.Core 因此成为第二个组合根，自己注册两个后端和模块清单，且只使用自己的 `StandardLibraryCatalog`，不写进程默认目录。

需要同步修改：

- `Old8Lang.slnx`，以及 `ArchitectureProjectDependencyTests` 的白名单和项目总数（36 → 38）。
- 新增一条边界测试：Playground 的两个项目不得引用 Compiler、Hosting、Modules.Official。
- `AGENTS.md` 的项目表，以及 `DEVELOPMENT_WORKFLOW.md` §4.1 的组合根规则。

## 3. 一次运行的流程

1. 主线程向 Worker 发送 `run`，附带运行编号、代码和输入文本。
2. Core 解析代码，检查导入（§4），再编译为字节码。文件头写有 `#!typecheck` 时先做语义检查，`strict` 级别有错误就不执行，与命令行 `-vm` 一致。
3. 扫描字节码（§4）。发现不支持的能力就返回错误，**不执行任何一行**。
4. 用 `ExecutionOutput.PushOut` 和 `ExecutionInput.Push` 绑定输入输出，创建 VM 执行。
5. 前 200 次写入立即发给主线程，之后攒到 4 KB 或距上次发送超过 50 ms 时再发，结束时全部发出。VM 执行时占住线程，没法用定时器补发，前 200 次不攒批是为了让“先打印几行再长时间计算”的程序及时显示输出。
6. 返回结果：状态、错误码、说明、行列号、耗时。

消息都带运行编号，主线程丢弃编号不符的消息，避免停止后旧输出混进来。

### Worker 状态

| 状态 | 进入条件 | 页面表现 |
|---|---|---|
| 加载中 | 创建 Worker | 可以编辑，运行按钮显示进度 |
| 就绪 | 收到 `ready` | 可以运行 |
| 运行中 | 发出 `run` | 按钮变为“停止” |
| 重建中 | 停止、超时、输出超限、递归超限或运行时崩溃 | 终止旧 Worker 并创建新的，已有输出保留 |
| 加载失败 | 20 秒未就绪，或收到加载错误 | 显示原因和重试按钮 |

- **就绪空闲时 Worker 报错**只静默重建，不发结束事件，不覆盖上一次运行结论；加载中报错仍进入“加载失败”，运行中报错仍按崩溃提示并重建。
- **主线程脚本加载失败**时，`main.js` 一行都不会执行，上表的状态不起作用。`index.html` 中有一段不依赖模块的脚本监听加载错误，显示提示和“重新加载”按钮；`main.js` 开始执行后由自己处理异步载入错误，启动期监听不再禁用按钮。
- **运行中载入另一份代码**（示例或分享链接）会停止旧运行，并丢弃它的输出和结论。
- **运行中修改代码**不影响运行。结束时代码与运行时不同，就注明结果来自修改前，错误只列出，不在编辑器中标注。

实测重建约 60～130 ms，用户基本感觉不到。Worker 内要监听 `unhandledrejection`：原型中文件加载失败不会触发主线程的 `onerror`，只能表现为一直没有响应。

## 4. 不支持的能力如何拦截

必须在执行前拦截。实测中 `try { await f() } catch e { ... }` 会把平台错误吞掉，程序显示成功但结果是错的。

| 能力 | 检查位置 | 规则 |
|---|---|---|
| `async` / `await` / `Task` | 字节码 | 用到 async 函数的名字（调用或当值传递），创建 async lambda，或出现 `Await`、`AwaitUncancellable`、`AwaitYield`、`CallAsync`、`NewTask`、`NewAsyncGenerator`、`CallAsyncGenerator`，或以 `Task.` 开头的原生调用 |
| 线程 | 字节码 | 调用全局函数 `Spawn`/`Sleep`/`GetCurrentThreadId`（按 VM 注册表规则不区分大小写），调用 `Thread.*` 静态入口，或出现 `ThreadCreate` 至 `ThreadDispose` |
| `extern` / `native` | 字节码 | 出现 `LoadExtern`、`CallExtern`、`ImportNative` |
| 导入 | 顶层查 AST，函数和块内部查 `LoadModule` 指令 | 相对路径提示“只支持单文件”，清单外的模块提示可用模块，动态导入一律拒绝 |

- 选择扫描字节码而不是 AST，是因为写法很多，编译后都归到少数几条指令。扫描 `BytecodeFile.Functions` 即可，编译器把类、混入和扩展的方法体也登记在其中。指令自带行列号，实测能定位到具体的 `await`。
- 只声明 `async` 函数但从未调用不会报错。但只要代码里写了调用，即使执行不到也会拒绝，这是有意从严。
- 导入放在 AST 上检查，因为编译阶段抛出的 `ImportError` 位置是 `0:0`。所需信息已有公开属性（`ImportString`、`ModuleNamePosition`、`IsDynamicImport`），不用改语法层。动态导入的模块名运行时才知道，无法提前核对，所以直接拒绝。
- 只看 async 指令不够：`g <- async () -> 1` 后的 `g()`，以及 `h <- f` 后的 `h()`，编译结果都是普通的动态调用，所以还要按函数的 `IsAsync` 标记和名字判断。全局函数 `CaptureAsync`、`TaskCompletionSource` 和异步序列函数（名单取自 `AsyncSequenceCatalog`）同样按名字拒绝，用户声明的同名函数、类和变量除外。VM 全局函数注册表按不区分大小写解析名称，因此受限全局名也按同一规则匹配，`buffer`、`toListAsync`、`SPAWN` 等大小写变体同样要在执行前拒绝。`async for` 与普通 `for-in` 编译结果相同，所以必须在创建异步序列的地方拦截。
- 同名变量的放行不再扫描全程序 `StoreGlobal`：只有编译期声明的函数/类/导入名、捕获变量，或**同一函数内支配调用点的更早 `StoreGlobal`**（按 CFG 包括条件分支和异常处理边判定）才视为已绑定用户值。后置赋值、不可达分支、未执行的其他函数、含 `del` 的绑定和无法证明的分支一律保守拒绝。这不跨函数数据流，也不分析另一函数调用带来的写入；`Call` 仅在操作数带非负函数索引（无命名参数 3 项、有命名参数 5 项）时视为编译期已绑定用户函数，`CallNative` 没有函数索引，`NewObject` 按类名处理。
- 异步序列方法（`AsAsync`、`ParallelMap`、`Buffer`、`WithCancellation`、`ToListAsync`、`ForEachAsync`）和 Task 方法（`Await`、`Then`、`Catch`、`Finally`、`ContinueWith`、`WithTimeout`）编译成普通的 `CallMethod`，带实参展开时是 `CallSpread`。字节码中没有接收者类型，预检按抽象栈和接收者来源推断：字面量与构造器、类/混入/类扩展成员、`extension object` 回退及 `this` 沿继承链分别建模；参数类型注解当前不作为接收者证据，形参按未知接收者保守分析（VM 回调入口补齐参数校验后再放宽）；内置或未知接收者不会因其他类声明同名成员而获准。实参展开也参与检查，见 [FIX-09 核验](../2026-12-28-Playground同名分派核验/test.md)。
- `ChannelReceive` 等阻塞调用只在真的需要等待时才失败，同线程能立即完成的用法是合法的，因此不提前拦截。运行时遇到 `PlatformNotSupportedException` 时统一转换为“浏览器中不支持阻塞等待”。这类错误仍可能被用户的 `catch` 捕获，属于已知限制。

## 5. VM 递归保护

**问题**：VM 每调用一次函数就嵌套一层 `ExecuteFrameLoop`。栈耗尽时抛出的是无法捕获的致命错误，整个 wasm 运行时随之退出。桌面也有同样的问题：递归 5000 层正常，20000 层直接让进程栈溢出。IL 也有这个问题，本次只解决 VM 部分，待办见 [task.md](task.md#公共待办)。

**做法**：在 `VirtualMachine.ExecuteFrame` 压栈前调用 `RuntimeHelpers.TryEnsureSufficientExecutionStack()`，不足时抛出已有的 `RecursionError`，带上当前位置。VM 编译委托的互调不经过 `ExecuteFrame`，要在 `InvokeCompiledPrepared` 加同样的检查。

| 方案 | 结论 |
|---|---|
| 检查剩余栈空间 | **采用**。随实际栈大小自动调整，桌面仍可递归几千层。解释器已在用同一个 API |
| 固定层数上限 | 不采用。同一段代码在浏览器里的上限随写法和预热状态变化，定低了会误伤桌面 |
| VM 改为不嵌套的调用循环 | 能根本解决，也是将来支持 `await` 挂起的前提，但改动太大，不放在本次 |

- 实测保护触发后语言层的 `catch` 能捕获，后续代码正常执行。
- 保护触发后，同一个 Worker 内随后的可用深度有时会降到约 40 层，原因未查明。因此只要触发过，本次运行结束后就重建 Worker。用户用 `catch` 接住错误时也要重建，所以 Core 需要单独记录“是否触发过”。
- 这会改变 VM 的可见行为（崩溃变为 `RECURSION_ERROR`），需补 VM 测试并写入 CHANGELOG。
- 分层 JIT 合入后，普通帧和直接编译调用分别在 ExecuteFrame 与 InvokeCompiledPrepared 检查栈空间。循环替换复用当前帧。桌面编译调用在线程内记录已成功探测的最深栈位置，抵达更深位置才重测。浏览器始终使用运行时探针。
- 独立审核发现普通异常处理在栈接近上限时逐层 `catch` 后重抛仍会耗尽宿主栈，生成器恢复、扩展方法/属性访问器、`defer` 清理和 `try/finally`/`using` 也需要留出展开余量。现在检查栈空间时额外预留 128 KB；递归错误展开期间复用该预留而不叠加新的预留。只有当前帧存在语言 `catch` 时才进入异常分发；其余帧直接穿过 C# `catch`，在 `ExecuteFrame` 或生成器 `finally` 中运行语言 finally 与 `defer`。`ResumeGenerator`、`ResumeAsyncGenerator`、`AbortSuspendedGenerator` 都有栈检查，`ExecuteFunction` 只在 `finally` 恢复求值栈。
- 展开状态挂在每个 VM 的每线程调用状态上（`RecursionUnwindContext` 保存触发错误实例与待替换清理异常），不再使用跨实例静态标志；执行 `finally`/`using.dispose`/生成器 `finally`/`defer` 和异常分发阶段的 finally 时暂时挂起外层上下文并进入清理深度，清理内部捕获的普通异常或嵌套递归错误不会清除外层展开或误消费待替换异常。每个 finally 独立捕获非致命异常并暂存；后发生的同帧外层 finally 或父生成器清理异常覆盖先前异常，最后交给语言 `catch` 或在根帧抛出。热路径操作码仅在递归错误真正向外传播时由 `ExecuteFrameLoop` 的 `finally` 同步实际指令位置，保证外层 `try/finally`/`using` 能找到清理区域且不覆盖已命中的 `catch` 入口。生成器枚举器暴露所属生成器，深层挂起链先按帧内活动子枚举器深度优先收集并用显式栈由内到外迭代释放，既避免递归释放爆栈，也与解释器的清理顺序和错误优先级一致。
- 桌面默认 JIT 策略下，带 `int` 注记的简单非尾递归 5000 层仍正常返回。未进入 JIT 的写法（如带默认参数、异常表或未命中编译条件的函数）每层宿主栈更大，达到约 700 层时会收到可捕获的 `RECURSION_ERROR`，不会终止进程；不能把 5000 层结论推广到所有写法。

## 6. 资源限制

| 项目 | 限制 | 超出后 |
|---|---|---|
| 运行时间 | 30 秒 | 重建 Worker，提示已超时 |
| 输出 | 1 MB | 停止运行，提示已截断 |
| 代码长度 | 100 KB | 不运行，直接提示 |
| 内存 | 不单独设限 | 耗尽时按运行时崩溃处理并重建 |

计时和输出计数都放在主线程。输出超限不能靠在 VM 里抛异常，那样会被用户代码捕获。

## 7. 体积与构建

最大的几个包来自 `Old8Lang.Runtime` 对 Roslyn、Jint、dnlib 和 pythonnet 的直接引用，以及标准库间接引用的 MQTTnet 和 YamlDotNet，Playground 都用不上。

**首版做法**：在 wasm 项目里用 `TrimmableAssembly` 把这几个包标为可裁剪，不改动任何现有项目。Brotli 体积从 8.7 MB 降到 5.2 MB。Jint 仍剩约 0.7 MB，因为 Runtime 直接用到它。以后若把 extern 拆成独立程序集还能再减，但首版不需要。

wasm 项目的必要设置：

| 设置 | 原因 |
|---|---|
| `TrimMode=partial` | 只裁剪框架和指定的包。语言运行时大量使用反射，不能裁 |
| `JsonSerializerIsReflectionEnabledByDefault=true` | 否则 `record`、`union` 等用到 JSON 的 4 个语料失败 |
| `SuppressTrimAnalysisWarnings=true` | 仓库把警告视为错误，否则发布失败。裁剪是否正确改由浏览器语料测试保证 |
| `UseSystemResourceKeys=false` | 裁剪后系统异常只剩 `Arg_PlatformNotSupported` 这类键名，用户看不懂 |
| `InvariantGlobalization=true` | 省去 ICU 数据。日期数字格式可能与本机命令行不同 |
| `SatelliteResourceLanguages=en` | 去掉其他语言的资源包 |

不需要安装 `wasm-tools`，普通 `dotnet build` 即可构建。启用 AOT 才需要它，首版不用。

## 8. 页面

- 编辑器用 CodeMirror 6，通过 `package-lock.json` 锁定版本，打包成单个文件，不从 CDN 加载。wasm 发布前先执行这一步，但**不接入** `dotnet build`，避免没装 Node 的人无法编译解决方案。
- 高亮关键字由 Worker 就绪后从 `KeywordType` 和 `ContextualKeywordRegistry` 导出。不复用 VS Code 的语法文件，它缺少 `record`、`union` 等较新的关键字。
- 分享链接的格式为 `#v1=<deflate-raw 压缩后的 base64url>`。版本号便于以后更换格式。压缩前和解压后都按 UTF-8 限制 100 KB：前者避免生成打不开的链接，后者防止恶意链接。
- 输出和错误一律以纯文本插入，不解析 HTML。命令行错误文本中的 ANSI 颜色码不进入页面，页面只用结构化字段。
- 打开分享链接不自动运行，也不发送任何代码内容。
- 示例目录载入检查 HTTP 状态、合法 JSON 数组和每项 `file`/`title`/`input` 字段；失败、空目录或示例文件读取失败只显示可恢复的提示，环境就绪后核心编辑和运行仍可用，不因顶层未处理异常卡住启动。

## 9. 实测数据

环境：macOS、无头 Chrome 159、SDK 11.0.100、目标 `net10.0`、VM 模式，本机静态服务。除注明外均为单次测量，只用来判断方向，不作为性能基线。

| 项目 | 结果 |
|---|---|
| 同步语料 | 39/39。裁剪版和加递归保护的版本分别复测，均为 39/39 |
| 含 async/线程的语料 | 13 个全部被预检标记，同步语料零误报 |
| 首次启动 | 约 180～470 ms，不含真实网络下载 |
| 终止后重建 | 约 57～134 ms |
| 死循环期间的页面 | 50 ms 定时器实际 51 ms，未受影响 |
| 打印 10 万行 | 282 ms，分 144 条消息 |
| Brotli 体积 | 8.73 MB → 裁剪大包后 5.19 MB（gzip 6.43 MB） |
| `fib(25)` | 约 0.3 秒。分层 JIT 的未提交版本约 0.67 秒 |
| 100 万次循环 | 约 0.5 秒 |
| 无保护的递归上限 | 基线约 370～450 层，分层 JIT 的未提交版本约 113 层，超出即崩溃 |
| 有保护的递归深度 | 新 Worker 中 156～210 层，均正常报错 |
| 保护的开销 | `fib(23)` 在有无保护时各跑 4 次，差异在波动范围内 |

- **`fib(25)` 变慢**：分层 JIT 新增了 `IsDynamicCodeCompiled` 检查，推测浏览器中该值为假，因此只走字节码。这符合它“无动态代码环境走普通 VM”的约定，首版接受。
- **模块**：`Math.Sqrt`、`Regex.RegexReplace`、当前时间、上海时区、SHA-256、HMAC-SHA256 正常。AES 和 RSA 报平台不支持，已转换成可读的提示。`Csv`、`Scope`、`TemplateEngine` 正常。`Vector` 加载失败：它导出的是普通类，加载时需要程序集的文件路径，浏览器里没有。
- **曾出现启动超时**：原因是测试用的 Python 服务连接队列只有 5，5 次首次加载中有 3 次出现文件请求失败。队列调到 256 后 5 次全部正常。A8 的重试要求由此而来。
- **SDK 10.0.100**（CI 使用的版本）关闭分析器后能正常发布。不关则失败，因为 `Old8Lang.Runtime` 自身报 CA1708，与本方案无关，待办见 [task.md](task.md#公共待办)。它会挡住 CI 构建，需先解决。

**P2、P3 之后的变化**：Brotli 体积为 5.67 MB，比原型大约 0.5 MB，离 6 MB 上限不远。`UseSystemResourceKeys` 设为 true 或 false 对体积几乎没有影响。`extern` 已确认能拦截。

**尚未验证**：Firefox、Safari 和移动端真机，真实网络下的加载时间。

## 10. 测试

| 层次 | 位置 | 内容 |
|---|---|---|
| Core 单元测试 | `tests/Old8Lang.Tests.Integration/Playground/`，需加入 `file-layout.json` 白名单 | 预检规则、错误转换、输入输出、模块清单、全部示例 |
| VM 递归保护 | `tests/Old8Lang.Tests.Backends/VirtualMachine/` | 函数、方法、互相递归、回调，以及 `catch` 后继续执行 |
| 浏览器测试 | `tests/Tools/` 下的脚本 | 发布产物在无头 Chrome 中跑 Conformance 语料、停止、超限、加载失败重试、体积上限 |

浏览器测试的语料从 `manifest.json` 按条件筛选，不另存副本。它依赖 Chrome 和发布步骤，先作为独立命令，不进入 `dev_check.py` 的秒级自检。

## 11. 风险

| 风险 | 应对 |
|---|---|
| 裁剪掉运行时才通过反射使用的成员 | 只裁框架和确认用不到的包，以浏览器语料测试把关 |
| 后续改动加大 VM 栈帧，递归上限变小 | 浏览器测试加一条断言：至少支持 100 层 |
| Runtime 新增依赖导致体积回升 | 体积上限检查（A7） |
| 静态托管不提供 Brotli | 已确认 GitHub Pages 只提供 gzip：2026-12-28 线上 `_framework` 88 个请求均为 gzip，共 **7.07 MB**（7,069,883 字节）；A7 调整为“发布产物 Brotli ≤6 MB + 线上 gzip ≤7.5 MB” |
| 与分层 JIT 同时改 VM | 递归保护等它合入后再做，见 §5 |

**回滚**：Playground 是独立的两个项目，移除即可。VM 递归保护独立提交，桌面也受益，可单独保留。
