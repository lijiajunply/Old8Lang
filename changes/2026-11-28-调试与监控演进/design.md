# 调试与监控体系演进 — 技术设计（Design）

## 1. 程序集归属与边界约束

严格遵循 [Docs/DEVELOPMENT_WORKFLOW.md §4.1](../../Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后) 与 `Old8Lang.Tests.Architecture` 依赖红线：

| 程序集 / 目录 | 变更职责 | 边界红线 |
|---|---|---|
| `Old8Lang.Syntax` | 在 `LangParser` 暴露 `ParseExpressionEntry()` 完整单表达式解析入口 | **只引用** `Old8Lang.Core`，不新增 AST 节点 |
| `Old8Lang.Observability` | 升级 `MemoryUsageStats`、`FunctionPerformanceStats`、`PerformanceCollector`（`IDisposable`）、`PerformanceMonitor` 与 `PerformanceReporter`（统一 JSON/Markdown/CSV 模型） | **不得引用** `Old8Lang.Runtime` 或任何执行后端 |
| `Old8Lang.Runtime` | 新增 `IDebugVariableProvider`、`DebugExpressionEvaluator`（只读 AST 求值 + 缓存）、`IDebugExecutionHook`（挂入 `VariateManager`）、`IlExecutionLocationTracker` | **不得引用** `Interpreter`/`Compiler`/`VirtualMachine`/`Modules.Official` |
| `Old8Lang.VirtualMachine` | 补齐 `ClosureEnvironment` Upvalue 帧变量暴露；`VMProfiler` 函数级内存分配统计；`VMDebugger` & `VmDapServer` 多文件断点、异常断点、`hitCondition`、`logMessage`、`disassemble`、`Memory & Runtime` 作用域、TCP `attach` 与路径映射 | 不得引用其他后端 |
| `Old8Lang.Interpreter` | `BreakpointManager` / `VariableWatcher` 切换至 `DebugExpressionEvaluator`；`InterpreterVisitor` 挂接可选 `IDebugExecutionHook` 与函数分配采集；实现 `InterpreterDapSession` | 不得引用其他后端 |
| `Old8Lang.Compiler` | 新增 `IlDebugMap`，扩展 `IlDisassembler` 支持源码穿插反汇编；在 `CompilerVisitor` / `Compiler` 接入 `IlExecutionLocationTracker` 还原运行期异常源码行列号 | 不得引用其他后端 |
| `Old8Lang.App` / `LanguageServer` | `DapCommand` 支持 `--listen` / `--auth-token` 与双模式会话分发；`-f`/`-il`/`-vm`/`profile` 统一 `--perf` 参数；`DebugProfilerService` 释放 `ProfilerManager` | 组合根宿主层 |
| `vscode-old8lang` | `debugAdapter.ts` 支持远程 `DebugAdapterServer` 与 `mode` 配置；新增 `profilerPanel.ts` 渲染性能与内存监控 Webview | TypeScript 客户端扩展 |

---

## 2. M1 设计：统一 AST 条件求值器与内存分配监控重构

### 2.1 无副作用 AST 调试求值器（`DebugExpressionEvaluator`）

1. **单表达式语法入口（`Old8Lang.Syntax`）**：
   - 在 `LangParser` 新增 `public LangExpression ParseExpressionEntry()`：复用内部 `_expressionParser.ParseExpression()`，跳过尾随分号或文档注释后校验 `_context.CurrentIndex >= _context.Tokens.Count`。若输入包含 `<-` 赋值、多条语句或非法尾随标记，直接抛出 `SyntaxError`，从源头阻断状态篡改语法。
2. **AST 编译缓存与值适配（`Old8Lang.Runtime/Debugging/`）**：
   - `DebugExpressionEvaluator` 内部维护容量受限（上限 512 条，超出按 FIFO/清空策略回收）的 `ConcurrentDictionary<string, LangExpression>`，使循环内高频触发的条件断点仅在首次命中时执行词法与语法解析。
   - 定义 `IDebugVariableProvider` 统一屏蔽双后端数据表示：
     - **VM 适配器**：基于当前帧 `Locals`（已合入 `ClosureEnvironment.SnapshotToDictionary()` 的 Upvalue，局部同名变量优先遮蔽外层）与 `Globals`，处理 `int`/`double`/`bool`/`string`/`BytecodeObjectInstance`/`IList`/`IDictionary`/`ITuple`。
     - **解释器适配器**：包装只读视图读取 `VariateManager`，将 `LangValueType`（`IntLangValue`、`AnyLangValue`、`ListLangValue`、`DictionaryLangValue` 等）解包或按统一协议读取成员，绝不调用 `VariateManager.Set` 或 `AddChildren`。
3. **支持的计算语义与白名单**：
   - **完整算术/比较/逻辑**：`+`、`-`、`*`、`/`、`%`、`**`、一元 `+`/`-`/`!`、短路 `&&` / `||`、`==` / `!=` / `<` / `<=` / `>` / `>=`、空合并 `??`、三元 `?:`、字符串插值 `$"..."`。所有二元运算天然遵循 `ExpressionParser` 的运算符优先级与左结合律。
   - **容器、下标与类型操作**：数组/列表/字典/元组字面量、多级成员访问 `a.b.c`、正负索引 `arr[i]` / `str[-1]`、字典键索引 `dict[k]`、切片 `arr[start:end:step]`、`x is T` / `x is not T`、`x in seq`。
   - **纯函数与只读实例方法白名单**：仅放行 `Len`、`Type`、`ToStr`、`Int`、`Double`、`Bool`、`Char`、`Abs`、`Min`、`Max`、`Round`、`Floor`、`Ceil`、`Sqrt` 及只读实例成员 `.Count` / `.Length` / `.IsEmpty` / `.Contains` / `.StartsWith` / `.EndsWith` / `.IndexOf` / `.Trim` / `.ToUpper` / `.ToLower` / `.Keys` / `.Values`。其余函数/方法调用一律返回只读安全拦截错误。

### 2.2 精确内存分配追踪与函数级归因（`Old8Lang.Observability` + 各后端）

1. **升级底层内存指标（免强制 GC）**：
   - 在 `MemoryUsageStats.RecordMemoryUsage()` 中调用 `GC.GetGCMemoryInfo()` 与 `GC.GetTotalAllocatedBytes(precise: false)`：
     - 记录 `AllocatedBytes`（相对会话起点的累计分配量，不受中途 Gen0/Gen1 回收清零影响）、`HeapSizeBytes`、`FragmentedBytes`、`Gen0/1/2/Loh/Poh` 分代字节数、`GcPauseTimePercentage`；
     - 将 `UnmanagedMemoryBytes` 修正为 `Math.Max(0L, PrivateMemoryBytes - HeapSizeBytes)`，彻底消除恒 `0` 缺陷。
   - 移除 `PerformanceMonitor.StartMonitoring` 默认的强制 `GC.Collect()`（改为 `ForceGcBeforeMeasurement = false` 可选开关）。
   - 为 `PerformanceCollector` 与 `ProfilerManager` 实现 `IDisposable`，在停止和清理会话时立即 `Dispose()` 内部 `Timer`。
2. **函数级内存分配归因**：
   - 在 VM `VirtualMachine.Tooling.OnFrameEnter` / `OnFrameExit` 与解释器函数调用点，使用线程本地计数器 `GC.GetAllocatedBytesForCurrentThread()` 记录进入与退出时的分配差值 `deltaAllocated = Math.Max(0L, endAlloc - startAlloc)`（单次读取为纳秒级寄存器/TLS 访问，零堆分配）。
   - 注意递归函数处理：统计每个函数的 **Inclusive Allocated Bytes**（含子调用）与 **Exclusive (Self) Allocated Bytes**（扣除直接子调用分配量，通过在调用栈帧记录 `ChildAllocatedBytes` 精确计算），让开发者一眼定位真正产生分配的函数本身。
3. **DAP 实时内存视图**：
   - 在 DAP `scopes` 响应中追加第 3 个作用域 `Memory & Runtime`（标记 `"expensive": true`，仅在用户在侧边栏主动点击展开时才拉取，避免单步时额外序列化开销），展示：托管堆大小、会话累计分配、GC 各代回收次数、VM 求值栈深与对象池/帧池复用率。

---

## 3. M2 设计：DAP 图形能力深化与 TCP 远程调试

### 3.1 多模块断点、异常断点、命中条件、日志点与反汇编

1. **跨模块多文件行断点**：
   - `BytecodeVisitor` 在编译期已将当前 AST 节点的 `Position.FileName` 写入 `Instruction.SourceFile`（需同步核实 `BytecodeVisitor.Statements.ImportAndNative` 编译被导入 `.old8` 模块时保留模块自身的完整路径）。
   - 将 `VmDapServer._lineBreakpoints` 按规范化路径（经 `PathMapper` 转换后的服务端本地绝对路径）存储，移除 `matchesProgram` 限制；`VirtualMachine.AddBreakpointsAtLine(string? sourceFile, int sourceLine, ...)` 遍历所有已加载 `FunctionMetadata`（含顶层与模块函数），匹配 `(SourceFile 相等或后缀匹配) && LineNumber == sourceLine` 的行首指令。当运行期动态导入新模块函数时，触发 `OnModuleFunctionsLoaded` 钩子补挂待决断点。
2. **异常断点（`caught` / `uncaught`）与 `exceptionInfo`**：
   - `VmDapServer` 在 `initialize` 中声明 `exceptionBreakpointFilters: [{ filter: "uncaught", default: true }, { filter: "caught", default: false }]` 及 `supportsExceptionInfoRequest: true`。
   - 在 `VirtualMachine.Exceptions` 中：
     - 若异常匹配到 `ExceptionTable` 中的 `catch` 块且启用了 `caught` 过滤器，在跳转至 `CatchStart` 前调用调试暂停回调（`reason = "exception"`）；
     - 若异常穿透至栈底未被任何帧捕获且启用了 `uncaught` 过滤器，在栈展开清空前保留现场栈帧快照并触发暂停回调，使开发者能在崩溃现场检查全部局部变量与调用栈；响应 `exceptionInfo` 返回异常类型名、错误码与消息。
3. **命中条件（`hitCondition`）与日志点（`logMessage`）**：
   - `HitConditionEvaluator` 支持标准写法：`N` / `== N`（第 N 次命中）、`>= N`、`> N`、`<= N`、`% N` / `% N == 0`（每 N 次命中）。
   - 若断点带有非空 `LogMessage`，命中且满足条件时不阻塞 VM 线程，而是将消息中的 `{expr}` 占位符交由 `DebugExpressionEvaluator` 求值替换后，通过 `SendOutputEvent("console", formatted + "\n")` 实时输出至调试控制台。
4. **DAP `disassemble` 反汇编视图**：
   - 栈帧的 `instructionPointerReference` 编码为 `"fn:{funcIdx}:ip:{ip}"`（或紧凑十六进制地址 `0x{funcIdx:X4}{ip:X4}`，每条指令占 1 地址单位）。
   - `HandleDisassemble` 解析参考地址与 `instructionOffset` / `instructionCount`，调用 `Disassembler` 生成对应区间的字节码文本、行号与源文件路径，直接点亮 VS Code 原生“Open Disassembly View”。

### 3.2 TCP 远程调试与路径映射

1. **传输与安全握手机制**：
   - `DapCommand` 解析 `--listen <host>:<port>`（可选 `--auth-token <token>`）：
     - 校验 `IPAddress.IsLoopback`（或 `localhost`）：若绑定 `0.0.0.0` 或局域网 IP 且未传 `--auth-token`，立即拒绝启动并打印安全提示。
     - 启动 `TcpListener` 接受调试客户端连接，将 `TcpClient.GetStream()` 传入 DAP Server。
   - 当服务端配置了 `authToken` 时，在收到 `launch` 或 `attach` 请求时采用常量时间比较校验 `args["authToken"]`，未通过立即返回错误响应并断开连接。
2. **`attach` 模式与 `PathMapper`**：
   - 支持两种远程工作流：
     - **远端启动脚本挂起等待附加**：`Old8Lang.App --dap --listen 127.0.0.1:4711 --program app.old8 --wait-for-attach`，客户端发送 `attach` + `configurationDone` 后开始运行或在入口暂停；
     - **远端守护适配器**：`Old8Lang.App --dap --listen 127.0.0.1:4711`，客户端通过 `launch` 指定远端路径启动。
   - `PathMapper(string? localRoot, string? remoteRoot)`：
     - 入站（`setBreakpoints`）：将客户端 `localRoot` 前缀转换为服务端 `remoteRoot`；
     - 出站（`stackTrace`）：将服务端 `remoteRoot` 映射回客户端 `localRoot`；若客户端未配置映射或本地文件不存在，则附带非零 `sourceReference`，在收到 `source` 请求时直接回传服务端缓存的源码内容。

---

## 4. M3 设计：解释模式 DAP、IL 源码位置映射与 VS Code Webview 面板

### 4.1 解释模式 DAP 双后端支持

- **零开销探针设计**：
  - 在 `VariateManager` 新增 `public IDebugExecutionHook? DebugHook { get; set; }`（默认 `null`）。
  - 在 `InterpreterVisitor.VisitBlockStatement` 循环体、单语句循环分支及函数调用入口/出口仅增加一次 `if (manager.DebugHook is { } hook)` 判断，未调试时不分配任何额外对象。
- **会话驱动与协议复用**：
  - 提取 `IDapBackendSession` 内部契约（`VmDapBackend` 与 `InterpreterDapBackend` 分别实现），共用同一套 DAP JSON-RPC 帧编解码、断点表、`PathMapper` 与 `DebugExpressionEvaluator`。
  - 同时让原有的 `Old8Lang.Debugger.Debugger` 实现 `IDebugExecutionHook`：当存在异步会话宿主时使用 `ManualResetEventSlim` 阻塞等待用户控制命令；当处于同步无宿主单测（如 `DebugProfilerHandlersTests`）时保持非阻塞状态切换，兼顾真实可用性与旧单测兼容。

### 4.2 IL 源码位置异常映射与对照反汇编（路线 C）

1. **轻量运行期语句位置追踪（`IlExecutionLocationTracker`）**：
   - 编译每次 `Compiler.Compile` 创建唯一 `unitId` 并在 `IlExecutionLocationTracker` 注册 `SourcePosition[]` 数组（紧凑值数组，按 `siteId` 索引，完成后通过弱引用或容量上限管理生命周期，避免长驻进程内存泄漏）。
   - 在 `CompilerVisitor.VisitBlockStatement` 每发射一条 `Position.Line > 0` 的语句前：
     1. 将 `(ilGenerator.ILOffset, statement.Position)` 记入 `IlDebugMap`；
     2. 发射两条极简无栈副作用指令：`ldc.i4 <packedUnitAndSiteId>; stsfld IlExecutionLocationTracker.CurrentToken`（高 12 位环形 `unitSlot`、低 20 位 `siteId`，单条 32 位整型写入，JIT 编译为单条内存写指令，零装箱、不改变求值栈深度）。
   - 当 `Compiler.Compile` 外层 `catch` 捕获到 `DivideByZeroException` 或其他原生 CLR `Exception`（非已携带位置的 `Old8Exception`）时，调用 `IlExecutionLocationTracker.GetCurrentPosition()` 还原精确 `SourcePosition`！
2. **源码穿插 IL 反汇编（`IlDisassembler.DisassembleWithSource`）**：
   - 利用 `MethodBase.Module.ResolveMethod / ResolveField / ResolveString / ResolveType` 解析元数据 Token（替代原有的裸十六进制 `0x0A000001`），并结合 `IlDebugMap` 在对应 `ILOffset` 上方输出 `; [file.old8:line] <源码文本>`。
   - 在 `CompilerCommand`（`-il`）接入 `--disasm` 开关，输出顶层方法、具名函数 `DynamicMethod` 与用户类的对照反汇编。

### 4.3 VS Code 性能与内存可视化 Webview 面板

- 在 `vscode-old8lang/src/profilerPanel.ts` 新增独立 Webview 管理类，注册命令 `old8lang.profileFile`（编辑器右键菜单与命令面板均可触发）：
  1. 调用 `Old8Lang.App <modeFlag> <file> --perf --perf-output <tempJsonPath>` 执行脚本并实时将标准输出转发至 Output 通道；
  2. 读取生成的结构化 JSON 报告，使用内联无外部 CDN 依赖的 HTML + CSS 变量（自动适配 VS Code 亮/暗主题 `--vscode-editor-background` 等）+ 原生 SVG 渲染：
     - **核心指标卡**：总耗时（解析 / 编译 / 执行占比条）、峰值工作集与托管堆、累计分配字节数（`TotalAllocatedBytes`）、GC Gen0/1/2 回收次数与暂停占比；
     - **SVG 内存时间线**：托管堆与累计分配随时间变化的折线图（悬停查看采样点数值）；
     - **双维度热点函数表**：支持按“总耗时”或“总分配内存 / 次均分配”排序，点击函数所在文件名与行号通过 `vscode.window.showTextDocument` 直接定位源码；
     - **对象池 / 帧池统计表**：展示命中率与池容量。

---

## 5. 备选方案与取舍

| 议题 | 备选方案 | 选定方案与理由 |
|---|---|---|
| 调试表达式求值器 | A. 继续扩写 `VmDapServer` 字符串切分器<br>B. 编译为临时字节码压入当前 VM 执行<br>C. 复用 `LangParser` + `Runtime` 只读 AST 求值器 + 缓存 | 选 **C**。A 存在结合律与嵌套括号硬伤且维护成本高；B 可能污染 VM 栈或重入断点死锁；C 100% 对齐语言语法、零副作用且一次实现双后端共用。 |
| IL 模式调试策略 | A. 全面改造为 `PersistedAssemblyBuilder` + Portable PDB + `vsdbg`<br>B. 语句级软探针插桩接入 DAP<br>C. `IlDebugMap` + 轻量静态槽异常位置还原 + 源码对照反汇编 | 选 **C**。日常单步已有 `-vm` 与 `-f` 双模式 DAP 覆盖；路线 C 不触碰 `DynamicMethod` 架构，以极小代价解决 IL 报错 `0:0` 和反汇编不可读两大核心痛点。 |
| 函数内存分配统计 | A. `GC.GetTotalMemory(false)` 函数前后相减<br>B. EventPipe / CLR Profiler 外部会话监听<br>C. `GC.GetAllocatedBytesForCurrentThread()` 前后差值 | 选 **C**。A 在触发 GC 时出现负数或归零失真；B 启动重且跨平台权限受限；C 是 .NET 运行时原生线程本地累计值，纳秒级开销且精确反映分配热点。 |
| 图形监控前端形态 | A. 独立桌面 GUI 程序<br>B. 在 VS Code 打包重型前端框架（React/ECharts）<br>C. DAP `Memory` 作用域 + 零外部依赖原生 SVG Webview | 选 **C**。保持 VSIX 体积轻巧（无需额外打包数百 KB 图表库），自动适配编辑器主题且安全符合 CSP 策略。 |
