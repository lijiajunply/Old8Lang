# Old8Lang 项目架构文档

> 迁移状态（2026-11-14）：架构迁移阶段 1–4 已完成。语法模型与解析器位于
> `Old8Lang.Syntax`，三个执行后端分别位于 `Old8Lang.Interpreter`、
> `Old8Lang.Compiler`、`Old8Lang.VirtualMachine`；`Old8Lang.Runtime` 只保留运行时值、
> 内置函数、模块/类型系统、字节码格式与最小共享契约。宿主通过 `Old8Lang.Hosting`
> 组合根显式注册后端与官方模块。阶段验收记录见 `archive/Reports/` 中的阶段报告。

## 1. 项目概述

### 1.1 项目简介
Old8Lang 是一种动态类型编程语言，支持解释、IL 和字节码虚拟机三种运行方式。它设计简洁，易于学习和使用，同时提供了完整的编程语言特性，包括函数、类、异常处理、异步与生成器等。

### 1.2 技术栈
- **开发语言**: C#
- **目标框架**: .NET 10.0
- **外部库**（按项目隔离，Runtime 仅依赖 BCL）:
  - Microsoft.CodeAnalysis.Common / CSharp (5.12.0)：IL 后端
  - Jint (4.18.1)、pythonnet (3.2.1)：`libs/Old8Lang.Extern.Scripting` 脚本提供者
  - Colorful.Console (1.2.15)、YamlDotNet (18.1.2)：标准库
  - MQTTnet (4.3.7.1207)：网络库
  - `dnlib` 已从仓库移除

### 1.3 执行模式 (Execution Modes)

Old8Lang 支持三种执行模式，每种模式有不同的实现机制、性能特征和适用场景：

#### 1.3.1 解释模式 (Interpretation Mode)

**实现位置**:
- 核心类: `Old8Lang.Interpreter/LangInterpreter.cs`
- Visitor: `Old8Lang.Interpreter/Visitors/InterpreterVisitor*.cs`
- 变量管理: `Old8Lang.Runtime/Interpreter/VariateManager.cs`（共享执行状态）

**工作机制**:
```
源代码 → LangParser (词法+语法分析) → AST → InterpreterVisitor → 直接执行
```

**执行方法**: 每个 AST 节点实现 `Run(VariateManager manager)` 方法

**特点**:
- ✅ 完全动态类型，运行时类型检查
- ✅ 支持类型推断
- ✅ 支持泛型函数和泛型类
- ✅ 支持运算符重载
- ✅ 支持 Python 互操作
- ✅ 快速启动，无编译开销
- ✅ 灵活的运行时行为

**完成度**: 90-95%

**适用场景**:
- 快速开发和原型验证
- 脚本和自动化任务
- 需要动态特性的场景
- 调试和学习语言特性

**命令行参数**: `-f <file.old8>` 或 `--file <file.old8>`

#### 1.3.2 IL 模式 (IL Mode)

**实现位置**:
- 核心类: `Old8Lang.Compiler/Compiler.cs` (静态类)
- 转译器: `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler*.cs` 与 `RoslynModuleGraph.cs`
- 编译驱动: `Old8Lang.Compiler/Roslyn/RoslynIlCompiler.cs`、`RoslynPersistedCompiler.cs`

**工作机制**:
```
源代码 → LangParser → AST → C# 14 转译（带 #line 映射）→ Roslyn 编译 → 可回收 ALC 执行 / PE+PDB 输出
```

**生成方式**: 转译器为每个 Old8Lang 模块生成真实 C# 14 类（顶层变量为模块字段，动态分派走 `Old8Lang.Runtime.IlSupport` 语义原语，不使用 C# `dynamic`），由 Roslyn 统一完成异步状态机、闭包、泛型、异常表与 Portable PDB 生成。

**特点**:
- ✅ 更高的运行时性能
- ✅ 有注解时做静态类型检查
- ✅ 支持泛型函数、泛型类、泛型约束与运算符重载
- ❌ 不支持 Python / JavaScript 互操作
- ⚠️ 建议写全类型注解：赋给变量的 lambda 须标注形参类型；其余位置可省略，省略后走动态分派，性能较低
- ⚠️ 类型检查更严格

**完成度**: 70-85%

**适用场景**:
- 生产环境部署
- 性能关键的应用
- 需要静态类型保证的场景
- 长时间运行的服务

**命令行参数**: `-il <file.old8>`（别名 `-c`）

#### 1.3.3 VM 模式 (Bytecode VM Mode) ⚠️ 实验性

**实现位置**:
- 核心类: `Old8Lang.VirtualMachine/VM/VirtualMachine*.cs`
- 编译器: `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs`
- Visitor: `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor*.cs`
- 操作码: `Old8Lang.Runtime/Bytecode/Core/OpCode.cs`（共享字节码格式）

**工作机制**:
```
源代码 → LangParser → AST → BytecodeVisitor → 字节码 → VirtualMachine 执行
```

**字节码生成**: 每个 AST 节点通过 BytecodeVisitor 生成 `Instruction` 序列

**特点**:
- ✅ 字节码可序列化和分发
- ✅ 跨平台执行（无需重新编译）
- ✅ 内置调试器支持（断点、单步、变量查看）
- ✅ 性能分析器支持
- ✅ 完整的异常处理
- ✅ 支持异步和生成器
- ✅ 独立的指令集架构
- ⚠️ 性能介于解释模式和 IL 模式之间

**完成度**: 90-95% ✅ **已完整实现**

**适用场景**:
- 跨平台分发（一次编译，到处运行）
- 沙箱执行环境（虚拟机模式另有 `--dap` 调试与 `--profile` / `--disasm` 工具，见 [MODE_SUPPORT](./MODE_SUPPORT.md)）
- 实验性功能测试

**命令行参数**: `-vm <file.old8>`

**字节码操作**:
- 编译字节码: `-compile <file.old8> <output.o8c>`
- 执行字节码: `-execute <file.o8c>`

**⚠️ 注意**: VM 模式仍有限制（异步生成器、`async for-in`、泛型约束等不可用，详见
[MODE_SUPPORT.md 的已知限制](./MODE_SUPPORT.md#虚拟机模式)），建议在生产环境中谨慎使用。适合沙箱执行与跨平台分发场景。

#### 1.3.4 三种模式对比

| 特性 | 解释模式 | IL 模式 | VM 模式 |
|------|---------|---------|---------|
| **启动速度** | 快 | 慢（需编译） | 中等 |
| **运行性能** | 中等 | 高 | 中等偏高 |
| **类型系统** | 动态类型 | 静态类型 | 动态类型 |
| **类型注解** | 可选 | 建议写全，赋给变量的 lambda 必需 | 可选 |
| **泛型支持** | ✅ | ✅ | ✅ |
| **运算符重载** | ✅ | ✅ | ✅ |
| **Python 互操作** | ✅ | ❌ | ⚠️ 依赖宿主环境 |
| **调试支持** | 基础 | 基础 | 高级（内置调试器） |
| **性能分析** | 无 | 无 | ✅ |
| **跨平台分发** | 需源代码 | 需源代码 | ✅ 字节码 |
| **完成度** | 90-95% | 70-85% | 90-95% |
| **适用场景** | 开发/脚本 | 生产/性能 | 分发/调试 |

## 2. 模块架构

### 2.0 宿主与官方模块装配

语言核心不再直接引用网络、数据库、机器学习、序列化或标准库程序集。标准库通过
`Old8Lang.Modules.Abstractions` 的模块描述由宿主显式注册；官方发行版的具体类型绑定位于
`Old8Lang.Modules.Official`。CLI、LSP、测试和基准各自在组合根创建 `Old8HostBuilder`、注册官方模块，
再安装生成的 Host。

`Gui` 语言绑定独立在 `Old8Lang.Modules.Gui`，由官方发行版与 Playground 共同引用，
两边共享同一套参数校验与绑定实现。`Old8Lang.GuiLib.Web` 承载 `GuiWebProtocol v1`、
`WebRenderHost` 与浏览器 `WasmWebGuiDesktop`，`Old8Lang.GuiLib.Web.Local` 只由 CLI 引用。

`Old8Lang.Hosting` 为每个宿主创建独立的 `StandardLibraryCatalog`，并通过
`CreateInterpreter` / `CreateBytecodeCompiler` / `CreateVirtualMachine` 把目录注入执行实例。
执行上下文克隆出的作用域、闭包捕获与生成器沿用宿主目录；没有宿主上下文的辅助作用域使用
冻结空目录（失败关闭）。进程级 `StandardLibraryRegistry` 仅作为 CLI/LSP 与无参构造器的兼容边界，
入口清单与隔离测试由 `tests/Old8Lang.Tests.Integration/Architecture/HostModuleIsolationTests.cs` 覆盖。

### 2.0.1 全部项目分层清单（43 个项目）

解决方案 `Old8Lang.slnx` 共 43 个项目，依赖方向与白名单由
`tests/Old8Lang.Tests.Integration/Architecture/ArchitectureProjectDependencyTests.cs` 固定。

| 层 | 项目 | 职责与边界 |
|---|---|---|
| 治理与工具 | `Old8Lang.Analyzers` | `netstandard2.0` 编译期 Roslyn 分析器（`O8A001`–`O8A003`），由根 `Directory.Build.targets` 挂载 |
| 治理与工具 | `Old8Lang.CodeGen` | `IVisitor` 与 `Accept` 生成器，支持 `--check` 防漂移与孤儿清理 |
| 基础 | `Old8Lang.Core` | 源位置、语言元数据、`Old8Exception`/`SyntaxError`、词法与预处理器、文档注释模型（只引用 BCL） |
| 语法 | `Old8Lang.Syntax` | `LangParser` 与专用解析器、AST 语法节点、`IVisitor` 生成模型（只引用 Core） |
| 运行时 | `Old8Lang.Runtime` | 运行时值、内置函数、实例方法与模块/类型系统、字节码格式、共享契约、静态语义分析 |
| 后端 | `Old8Lang.Interpreter` | `InterpreterVisitor`、`LangInterpreter`、解释器调试器（只引用 Runtime） |
| 后端 | `Old8Lang.Compiler` | `CSharpTranspiler`、Roslyn 编译驱动与缓存、持久化 DLL、IL 校验与反汇编（只引用 Runtime） |
| 后端 | `Old8Lang.VirtualMachine` | `BytecodeVisitor`、`BytecodeCompiler`、VM 引擎、调试/分析/Interop（只引用 Runtime） |
| 侧向 | `Old8Lang.Concurrency` | 并发资源、线程调度与同步原语（不依赖执行后端） |
| 侧向 | `Old8Lang.Observability` | 性能监控、分析与报告模型（不依赖执行后端） |
| 侧向 | `Old8Lang.ProjectSystem` | `o8package.json` 与环境配置（不含运行时包加载） |
| 装配 | `Old8Lang.Modules.Abstractions` | 模块描述接口（不含任何扩展程序集绑定） |
| 装配 | `Old8Lang.Modules.Gui` | `Gui` 语言绑定（官方发行版与 Playground 共用，仅依赖 Runtime/Abstractions/GuiLib） |
| 装配 | `Old8Lang.Modules.Official` | 官方模块具体类型绑定（标准库与扩展库，引用 `Modules.Gui`） |
| 装配 | `Old8Lang.Hosting` | 组合根：`Old8HostBuilder`/`Old8Host`，逐宿主装配后端与官方模块目录 |
| 装配 | `Old8Lang.Playground.Core` | 浏览器组合根：导入与字节码预检、`.o8c` 安全加载、真异步单文件 VM 执行与托管 GUI（独立模块目录） |
| 应用支撑 | `Old8Lang.Tooling.Protocol` | IDE 与语言服务器/Worker 间的纯 DTO 协议 |
| 应用支撑 | `Old8Lang.Ide.Core` | 桌面 IDE 的无 UI 核心（工作区、快捷键、搜索、视图模型契约） |
| 应用支撑 | `Old8Lang.LanguageServer` | LSP 服务 |
| 应用 | `apps/Old8Lang.App` | 命令行应用 |
| 应用 | `apps/Old8Lang.Ide` | Avalonia 桌面 IDE（禁止编译期引用执行后端、AST、LanguageServer 与 Worker） |
| 应用 | `apps/Old8Lang.Playground` | WebAssembly 宿主、Worker 与编辑器页面 |
| 应用 | `apps/Old8Lang.Tooling.Worker` | IDE 伴随进程（Tooling Worker） |
| 扩展库 | `libs/Old8LangLib` | 标准库（数学、字符串、文件、集合、JSON、向量等） |
| 扩展库 | `libs/Old8Lang.NetLib` | 网络库 |
| 扩展库 | `libs/Old8Lang.SerializationLib` | 序列化库 |
| 扩展库 | `libs/Old8Lang.DatabaseLib` | 数据库库 |
| 扩展库 | `libs/Old8Lang.MachineLearningLib` | 机器学习库 |
| 扩展库 | `libs/Old8Lang.Extern.Scripting` | 脚本互操作提供者（Jint / pythonnet），由宿主显式注册 |
| 扩展库 | `libs/Old8Lang.GuiLib` | GUI 运行时（视图、状态、会话与同步/异步桌面契约） |
| 扩展库 | `libs/Old8Lang.GuiLib.Avalonia` | GUI 的 Avalonia 绑定 |
| 扩展库 | `libs/Old8Lang.GuiLib.Web` | `GuiWebProtocol v1`、服务端节点对账、DOM 渲染资源与 `WasmWebGuiDesktop` |
| 扩展库 | `libs/Old8Lang.GuiLib.Web.Local` | 本机回环 HTTP/WebSocket GUI 桌面（仅 CLI 引用） |
| 扩展库 | `libs/Old8Lang.SonqelraDsl` | DSL 插件示例（按包依赖分发，不引用相邻仓库源码） |
| 测试 | `tests/Old8Lang.Tests.Parser` | 词法、预处理、语法、AST 与语法诊断 |
| 测试 | `tests/Old8Lang.Tests.Conformance` | 三模式共享契约、Api 语言绑定、组合与文件桥接 |
| 测试 | `tests/Old8Lang.Tests.Runtime` | 运行时值、类型系统、分派、诊断与并发机制 |
| 测试 | `tests/Old8Lang.Tests.Backends` | 解释 / IL / 字节码后端专属机制与现场验证 |
| 测试 | `tests/Old8Lang.Tests.Libraries` | 扩展库的直接 C# 能力 |
| 测试 | `tests/Old8Lang.Tests.LanguageServer` | LSP 协议端到端与文档状态 |
| 测试 | `tests/Old8Lang.Tests.Integration` | CLI、项目系统、程序集边界（`Architecture/`）与测试工具自测 |
| 测试 | `tests/Old8Lang.Tests.Shared` | 非测试工具库（IO、进程、配置、产物），禁止导入测试 SDK |
| 测试 | `Old8Lang.Benchmarks` | 性能基准测量（非测试项目） |

### 2.1 模块关系图

```text
CLI / LSP / 基准 / 测试
            ↓
   Old8Lang.Hosting（组合根：显式注册后端与官方模块）
   ├── Old8Lang.Interpreter
   ├── Old8Lang.Compiler
   └── Old8Lang.VirtualMachine
            ↓（三者互不引用）
   Old8Lang.Runtime（运行时值、内置函数、模块/类型系统、字节码格式、最小契约）
            ↓
   Old8Lang.Syntax（纯语法模型与解析器）
            ↓
   Old8Lang.Core（源位置、诊断、词法、预处理）
```

侧向依赖：`Old8Lang.Concurrency`、`Old8Lang.Observability`、`Old8Lang.ProjectSystem`、
`Old8Lang.Modules.Abstractions` 不引用执行后端；官方的 Gui 绑定位于
`Old8Lang.Modules.Gui`，官方模块组合 `Old8Lang.Modules.Official` 只由组合根引用；
Playground 不引用 `Modules.Official`、`Compiler` 与 `Hosting`。程序集引用图由
`tests/Old8Lang.Tests.Integration/Architecture/` 的边界测试固定。

### 2.2 各模块详细描述

#### 2.2.1 Old8Lang.Runtime（共享运行时与执行模型）
**功能**: 承载运行时值（`LangValueType` 及其子类）、内置函数、模块/类型系统、反射与实例方法、
字节码格式（`BytecodeFile` 与指令/元数据），以及后端共享的最小契约
（`RuntimeVisitors`、`ILangInterpreter`、`IVirtualMachine`、`IBytecodeCompiler`、
`IlCompilerOptions`）和共享执行状态（`VariateManager`、静态语义与类型系统）。
它不引用任何执行后端、官方扩展或宿主组合根，也不包含手写 `ILGenerator`/`LocalManager` 发射逻辑。

语法节点、解析器、解释器、IL 编译器与 VM 引擎均已迁出，详见下表。

#### 2.2.1.1 Old8Lang.Syntax（后端无关语法模型与解析器）
**功能**: 承载 `LangExpression`/`OldStatement` 等语法节点、`IVisitor` 接口自动生成模型、
`LangParser` 及全部专用解析器。仅引用 `Old8Lang.Core`，不得引用 Runtime、官方模块或执行后端。
运行时值由 Runtime 的工厂/扩展按语法节点缓存适配。

#### 2.2.1.2 三个执行后端

| 项目 | 内容 | 边界 |
|---|---|---|
| `Old8Lang.Interpreter` | `InterpreterVisitor`、`LangInterpreter`、解释器调试器 | 直接引用 Runtime（间接 Core/Syntax） |
| `Old8Lang.Compiler` | C# 14 转译器、`Compiler.Compile` / Roslyn 驱动、L1/L2 缓存、持久化 PE+PDB 输出、`IlDisassembler`、`IlFunctionProfiler`、`EcmaIlVerificationService` | 直接引用 Runtime（间接 Core/Syntax） |
| `Old8Lang.VirtualMachine` | `BytecodeVisitor`、`BytecodeCompiler`、`VirtualMachine`、VM 调试/分析/Interop、模块加载 | 直接引用 Runtime（间接 Core/Syntax） |

三个后端互不引用；Runtime 通过 `RuntimeVisitors` 等契约创建访问器，组合根在
`Old8Lang.Hosting` 中显式注册。`BackendAssemblyBoundaryTests` 与
`SyntaxParserBoundaryTests` 固化这些约束。

#### 2.2.1.3 宿主与官方模块

`Old8Lang.Hosting` 的 `Old8HostBuilder` 收集官方模块并生成独立目录的 `Old8Host`；
`Old8Lang.Modules.Official` 提供标准库与扩展库的具体类型绑定；
`Old8Lang.Modules.Gui` 单独承载 `Gui` 模块，供官方组合根与 `Old8Lang.Playground.Core` 共用；
`Old8Lang.Modules.Abstractions` 只包含模块描述接口，不引用任何扩展程序集。
浏览器宿主 `Old8Lang.Playground` 通过 Worker 中的真异步 VM 运行源码/字节码，
`Gui.Run` 经 `WasmWebGuiDesktop` 把 `GuiWebProtocol v1` 帧发往前端预览面板。
模块目录的隔离与兼容边界见阶段 4.1 的审计文档。

#### 2.2.2 Old8Lang.Core（无执行后端的语言基础）
**功能**: 供解析器、语言服务器与三个执行后端共享，不能引用 `Old8Lang.Runtime`、AST 或任一执行后端。

**当前组成**:
- 源位置、语言元数据和源代码上下文契约
- `Old8Exception`、`CompilerException`、`SyntaxError` 与基础诊断格式化
- token 类型、完整词法器、预处理器及词法缓存
- token 索引缓存、语法期望消息和结构化文档注释模型

#### 2.2.3 Old8Lang.Concurrency（后端无关并发资源）
**功能**: 提供互斥锁、原子计数、channel、倒计时锁、循环栅栏及资源生命周期管理。它不引用 AST、解释器、IL 或 VM；语言运行时通过该程序集接入这些原语。

#### 2.2.4 Old8Lang.Observability（后端无关性能观测）
**功能**: 提供性能监控、采集、分析与报告模型。解释器仅在创建具体 `PerformanceMonitor` 时注入对象池统计来源，使观测层不依赖 Runtime。

#### 2.2.5 Old8Lang.ProjectSystem（项目与环境配置）
**功能**: 提供 `o8package.json` 配置读写、项目根目录发现及 `.old8env` 环境配置管理。运行时包加载仍留在 Runtime，因为它需要执行包内源码。

#### 2.2.6 Old8Lang.App（命令行应用）
**功能**: 提供命令行界面，用于运行和测试Old8Lang代码。

**主要命令**:
- `-f <file>`: 解释模式运行 Old8Lang 代码
- `-il <file>`: 以 IL 模式运行 Old8Lang 代码（别名 `-c`）
- `-s <file>`: 语法测试 Old8Lang 代码

#### 2.2.4 Old8LangLib（标准库）
**功能**: 提供Old8Lang语言的标准库，包括数学、文件操作、字符串处理等常用功能。

**主要组件**:
- `MathLib`: 数学函数与常量
- `FileLib`: 文件操作
- `OS`: 操作系统信息与进程/环境操作
- `RegexLib`: 正则表达式
- `Csv`: CSV 读写
- `CryptoLib`: 哈希、编码与加解密
- `Time`: 时间与计时
- `VectorLib`: 向量运算
- `Terminal` / `ColorfulTerminal`: 终端输出
- `TemplateEngine`: 模板渲染

#### 2.2.5 Old8Lang.NetLib（网络库）
**功能**: 提供网络相关功能，包括HTTP、MQTT、Socket等。

**主要组件**:
- HttpWebClient: HTTP客户端
- MqttClientWrapper: MQTT客户端封装
- SocketClient: Socket客户端
- WebApiClient: Web API客户端
- WebSocketClient: WebSocket客户端

#### 2.2.6 测试项目（`tests/`）
**功能**: 包含Old8Lang语言的各种测试，确保语言功能的正确性和稳定性。

七个可发现 xUnit 项目 + 一个非测试工具库：
- `Old8Lang.Tests.Parser`：词法、预处理、语法、AST 与语法诊断
- `Old8Lang.Tests.Conformance`：三模式共享契约、Api 语言绑定、组合与文件桥接
- `Old8Lang.Tests.Runtime`：运行时值、类型系统、分派、诊断与并发机制
- `Old8Lang.Tests.Backends`：解释 / IL / 字节码后端的专属机制与现场验证
- `Old8Lang.Tests.Libraries`：库的直接 C# 能力
- `Old8Lang.Tests.LanguageServer`：LSP 协议端到端与文档状态
- `Old8Lang.Tests.Integration`：CLI、项目系统、程序集边界（`Architecture/`）与测试工具自测
- `Old8Lang.Tests.Shared`：非测试工具库（IO、进程、配置、产物），禁止导入测试 SDK

## 3. 核心模块内部结构

### 3.1 AST模块
AST（抽象语法树）模块定义了Old8Lang语言的语法结构，包括表达式和语句的各种节点类型。

**主要组成**:
- `Old8Lang.Syntax/AST/Expressions/`：表达式节点（字面量、运算、调用、LINQ 子句等）
- `Old8Lang.Syntax/AST/Statements/`：语句节点（赋值、条件、循环、函数/类声明、extern 等）
- `Old8Lang.Syntax/AST/IVisitor.cs`：手写的语法访问契约 `IVisitor<TResult>`
- `Old8Lang.Runtime/AST/Expression|Statement/`：仍留在运行时的值类型节点（逐步迁出）
- `Old8Lang.Runtime/AST/Visitor/`：生成的 `IVisitor.generated.cs` 与执行 Visitor 共享契约

### 3.2 Compiler模块
Compiler模块负责将Old8Lang代码编译成中间代码。

**主要组件**:
- **Compiler**: 编译器入口，驱动 C# 14 转译与 Roslyn 编译（`Old8Lang.Compiler/Compiler.cs`）
- **RoslynModuleGraph / CSharpTranspiler**: 多文件模块图解析与 C# 14 源码生成（`Old8Lang.Compiler/Roslyn/`）
- **RoslynCompilationCache**: L1 内存与 L2 磁盘 SHA256 编译缓存（`Old8Lang.Compiler/Roslyn/Infrastructure/`）
- **EcmaIlVerificationService / IlDisassembler**: ECMA-335 `ILVerify` 校验与只读反汇编（`Old8Lang.Compiler/Verification/`）
- **IlDebugMap / IlFunctionProfiler**: `#line`/Portable PDB 源码映射与 `--perf` 函数埋点

### 3.3 Error模块
Error模块定义了Old8Lang语言的错误类型和异常处理机制。

基础诊断（`Old8Exception`、`CompilerException`、`SyntaxError`、源代码上下文）位于
`Old8Lang.Core`；依赖运行时状态的具体错误类型（`RuntimeError`、`TypeError`、`NameError`、`IndexError` 等）
在 `Old8Lang.Runtime/Error/`。

**主要错误类型**:
- **CompilerException**: 编译时异常
- **RuntimeError**: 运行时异常
- **SyntaxError**: 语法错误
- **TypeError**: 类型错误
- **NameError**: 名称错误
- **IndexError**: 索引错误

### 3.4 LangParser模块
`Old8Lang.Core` 负责词法分析（`LangTokenizer`、`LangToken`、`LangTokenType`）与预处理；
`Old8Lang.Syntax` 中的 `LangParser` 负责把 token 流构造成 AST，并保留解析状态与具体语法规则。

**主要组件**:
- **LangTokenizer / LangToken / LangTokenType**: 词法与预处理器（`Old8Lang.Core/LangParser/`）
- **LangParser**: 解析器主类（`Old8Lang.Syntax/LangParser/LangParser.cs`）
- **ParserBase / ParserContext**: 解析器公共基类与解析状态
- **Parsers**: 各语言结构的专用解析器（`Statement` / `Primary` / `Expression` / `Function` / `Class` / `Extension` / `Linq`）
- **LangInterpreter**: 解释执行入口（`Old8Lang.Interpreter`）
- **VariateManager**: 变量与作用域管理（`Old8Lang.Runtime/Interpreter/`）

## 4. Visitor 模式详解

### 4.1 Visitor 模式概述

Old8Lang 使用 Visitor 模式作为核心设计模式，实现了对 AST 的多种处理方式。这种设计允许在不修改 AST 节点类的情况下，添加新的操作和执行模式。

### 4.2 IVisitor 接口定义与生成

Visitor 接口由旧 `Old8Lang.CodeGen` 生成器产出：

- 生成配置：`Old8Lang.CodeGen/visitor-codegen.json`
  （扫描 `Old8Lang.Runtime/AST` 中的运行时值节点，排除 `Visitor/`、`ValueFunctions/`、`ModuleObjects/` 等目录；
  AST 语法节点与解析器已位于 `Old8Lang.Syntax`，不参与生成）。
- 生成产物：`Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs` 与每个节点的
  `<Node>.Accept.generated.cs`；当前识别 **48 个 Runtime 节点**（阶段 2 已迁入
  `Old8Lang.Syntax` 的节点自带 `Accept`，不再出现在生成结果中）。生成目录另有
  `SuperProxy.Accept.generated.cs`，其 `VisitSuperProxy` 由 `IVisitor.Extensions.cs` 手工声明，
  因此文件数会比接口方法数多 1。
- 基础语法接口为 `Old8Lang.Syntax` 的 `IVisitor<out TResult>`；Runtime 的
  `public partial interface IRuntimeVisitor<out TResult> : IVisitor<TResult>` 由生成器补全 Runtime 节点方法。
  生成器不覆盖的部分（如继承自
  `ImportInfo`、基类字面名不含 `LangExpression` 的运行时值）放在
  `Old8Lang.Runtime/AST/Visitor/IVisitor.Extensions.cs` 手工扩展中。
- `Accept` 方法只做分派：`public override TResult Accept<TResult>(IVisitor<TResult> visitor)
  => visitor.VisitXxx(this);`。节点不再提供 `Run/GenerateIl/LoadIlValue/OutputType/SetValueToIl`
  等执行入口（阶段 1 完成，见 §4.5）。

重新生成：

```bash
cd Old8Lang.CodeGen
dotnet run            # 生成 IVisitor 与 Accept 文件（幂等）
dotnet run -- --preview   # 仅预览
```

### 4.3 主要实现

#### 4.3.1 InterpreterVisitor (解释执行)

**位置**: `Old8Lang.Interpreter/Visitors/InterpreterVisitor.cs`

**返回类型**: `LangValueType`（实现 `IRuntimeVisitor<LangValueType>`）

**职责**:
- 直接执行 AST 节点并返回运行时值
- 管理运行时变量作用域
- 处理动态类型转换
- 支持泛型和运算符重载

**核心实现示例**（`VisitOperation`，`node.Opera` 是 `LangTokenType`）:
```csharp
public LangValueType VisitOperation(Operation node)
{
    // 一元运算：node.Left 为 null，直接按 node.Opera 分派
    // 二元运算：先递归求值左右子树，再按 node.Opera 分派
    var left = node.Left?.Accept(new InterpreterVisitor(manager));
    var right = node.Right?.Accept(new InterpreterVisitor(manager));
    // ... 返回对应的 LangValueType 子类
}
```

**使用场景**: 解释模式 (`-f` 参数)

#### 4.3.2 CSharpTranspiler (C# 14 代码生成)

**位置**: `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler*.cs`

**职责**:
- 将 AST 转译为真实 C# 14 源码（顶层变量为模块字段、函数为方法、闭包为局部函数/lambda）
- 为语句和表达式发出 `#line` 指令映射回 `.old8` 源码位置
- 通过 `Old8Lang.Runtime.IlSupport` 语义原语实现动态运算符、内建函数桥与类型检查，禁止 C# `dynamic`
- 与 `RoslynModuleGraph` 协作，把多文件 `import` 编译为同一 `CSharpCompilation` 中的多个模块类

**使用场景**: IL 模式 (`-il` / `-c`) 与 `build-dll`；`--dump-csharp` / `--emit-csharp` 可直接查看生成源码

#### 4.3.3 BytecodeVisitor (字节码生成)

**位置**: `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.cs`

**返回类型**: `Instruction?`（实现 `IBytecodeVisitor`，即 `IRuntimeVisitor<Instruction?>`；指令累积在构造时传入的 `BytecodeCompiler` 里）

**职责**:
- 将 AST 转换为自定义字节码
- 生成可序列化的指令序列
- 支持跨平台分发
- 提供调试信息

**核心实现示例**:
```csharp
public Instruction? VisitOperation(Operation node)
{
    // 左右子树依次把指令发射进 BytecodeCompiler 的指令流
    node.Left?.Accept(this);
    node.Right?.Accept(this);

    // 按 node.Opera 发射对应的 OpCode（Add / Sub / Mul / Div 等）
    // 返回最后一条指令，供调用方继续生成
}
```

**使用场景**: VM 模式 (`-vm` 参数)

#### 4.3.4 StaticSemanticAnalyzer (静态语义与类型证据)

**位置**: `Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer*.cs`、`Old8Lang.Runtime/TypeSystem/TypeConstraintCollector.cs`

**职责**:
- 不执行脚本地分析 AST 的静态类型、泛型实参与函数规约
- 为 `check` 子命令、语言服务器与 Roslyn 转译前的校验提供类型证据
- 旧的 `TypeInferenceVisitor`/`TypeInferenceEngine` 已随手写 IL 发射管线在 R6 移除

**使用场景**: 编译前静态校验、IDE 类型提示与补全、`check --target f|il|vm`

### 4.4 Visitor 模式的优势

1. **关注点分离**: 执行逻辑与 AST 结构解耦
2. **易于扩展**: 添加新的执行模式只需实现新的 Visitor
3. **代码复用**: 同一 AST 可用于多种处理方式
4. **类型安全**: 泛型接口提供编译时类型检查
5. **维护性**: 修改执行逻辑不影响 AST 定义

### 4.5 语法节点与执行后端的边界（阶段 1）

阶段 1「消除节点执行反向依赖」完成后的边界：

- **语法节点不持有执行实现**：`AST/Statement/**`、`AST/Expression/{Core,Advanced,Generics,Async,Linq,Generators}/**`
  的源码不出现解释器/IL/VM 后端类型；节点类型也不声明依赖这些类型的
  `Run/GenerateIl/LoadIlValue/OutputType/SetValueToIl` 方法。
- **执行实现位置**：解释器实现在 `Old8Lang.Interpreter/Visitors/InterpreterVisitor.*`，IL 在
  `Old8Lang.Compiler/Roslyn/`（C# 14 转译），VM 在 `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.*`。
  节点的运行期辅助方法位于 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/**`（partial class 文件），
  物理上位于 AST 目录之外，不属于 Syntax。
- **门禁测试**：`tests/Old8Lang.Tests.Integration/Architecture/SyntaxBackendBoundaryTests.cs`
  以源码扫描 + 反射检查两条测试保证上述边界。
- **首批字面量边界**：标量字面量已先生成 `Old8Lang.Syntax.LiteralSyntax`，再由 Runtime 的唯一转换点
  生成既有运行时值；集合与其他 `LangValueType` 子类仍同时承担语法/运行时职责。
  门禁测试见 `tests/Old8Lang.Tests.Integration/Architecture/ScalarLiteralSyntaxTests.cs`。

## 5. AST 节点组织

### 5.1 AST 节点分类

Old8Lang 的 AST 节点分为两大类：

#### 5.1.1 Expression (表达式节点)

**位置**: 已迁移语法节点在 `Old8Lang.Syntax/AST/Expressions/`；仍在 Runtime 的运行时值节点在
`Old8Lang.Runtime/AST/Expression/`。

**基类**: `LangExpression`

**特点**: 有返回值，可以嵌套组合

**主要节点类型**:

| 节点类型 | 文件 | 描述 | 示例 |
|---------|------|------|------|
| ScalarLiteralExpression | ScalarLiteralExpression.cs | 标量字面量 | `42`, `"hello"`, `true` |
| LangId | LangId.cs | 标识符/变量引用 | `x`, `count` |
| Operation | Operation.cs | 一元与二元运算（按 `Opera` 分派） | `a + b`, `-x`, `!flag` |
| FunctionCallExpression | FunctionCallExpression.cs | 链式/任意表达式调用 | `obj.get()(arg)` |
| CallExpression | CallExpression.cs（Syntax） | 标识符简单调用（求值时适配为运行时 Instance） | `print("hello")` |
| LambdaExpression | LambdaExpression.cs（Syntax） | Lambda 表达式语法（求值时转换为函数值） | `(x) -> x * 2` |
| ArrayLiteralExpression | ArrayLiteralExpression.cs | 数组字面量 | `[1, 2, 3]` |
| ListLiteralExpression | ListLiteralExpression.cs | 列表字面量 | `{1, 2, 3}` |
| DictionaryLiteralExpression | DictionaryLiteralExpression.cs | 字典字面量 | `{"key": "value"}` |
| TupleLiteralExpression | TupleLiteralExpression.cs | 元组字面量 | `(1, "a")` |
| RangeLiteralExpression | RangeLiteralExpression.cs | 范围字面量 | `[0~10]`, `[0~<10:2]` |
| IndexExpression | IndexExpression.cs | 索引访问 | `arr[0]`, `dict["key"]` |
| SliceExpression | SliceExpression.cs | 切片访问 | `arr[1:3]` |
| MatchExpression | MatchExpression.cs | 模式匹配 | `switch x { case 1 -> "a" }` |
| ThisExpression / SuperExpression | ThisExpression.cs / SuperExpression.cs | `this` / `super` | `this.name` |
| AwaitExpression | AwaitExpression.cs | 等待异步结果 | `await work()` |
| TernaryExpression | TernaryExpression.cs | 三元运算 | `x > 0 ? 1 : -1` |

#### 5.1.2 Statement (语句节点)

**位置**: 语法语句节点在 `Old8Lang.Syntax/AST/Statements/`；仍承载执行辅助的运行时节点在
`Old8Lang.Runtime/AST/Statement/`。另有 `CaseStatement`、`ImportItem`、
`ClassFieldSetStatement`、`FuncRunStatement`、`SwitchStatement`（分支由 `CaseStatement` 承载）、`TryStatement`、
`EnumInit`、`SelectStatement`、`ForInStatement`、`AsyncForInStatement`、`FuncInit`、
`AsyncFuncInit`、`ClassInit`、`ExtensionDeclaration`、`NativeStatement`、`ExternStatement`、
`ImportStatement` 等语句节点位于同一目录。

**基类**: `OldStatement`（位于 `Old8Lang.Syntax`）

**特点**: 无返回值，控制程序流程

**主要节点类型**:

| 节点类型 | 文件 | 描述 | 示例 |
|---------|------|------|------|
| SetStatement | SetStatement.cs（Syntax） | 赋值语句 | `x <- 10` |
| IfStatement | IfStatement.cs（Syntax） | 条件语句 | `if x > 0 { ... }` |
| ForStatement | ForStatement.cs（Syntax） | For 循环 | `for i <- 0, i < 10, i <- i + 1 { ... }` |
| WhileStatement | WhileStatement.cs（Syntax） | While 循环 | `while x > 0 { ... }` |
| FuncInit | FuncInit.cs（Syntax） | 函数声明（承载 FunctionSyntax，运行时值按需创建） | `func add(a, b) { return a + b }` |
| AsyncFuncInit | AsyncFuncInit.cs（Syntax） | 异步函数声明 | `async func fetch() { ... }` |
| ClassInit | ClassInit.cs（Syntax） | 类声明（承载 ClassSyntax，运行时模板按需创建） | `class Point { ... }` |
| ReturnStatement | ReturnStatement.cs（Syntax） | 返回语句 | `return result` |
| TryStatement | TryStatement.cs（Syntax） | 异常处理 | `try { ... } catch e { ... }` |
| SwitchStatement | SwitchStatement.cs（Syntax） | 多分支选择 | `switch x { case 1 { ... } }` |
| CaseStatement | SwitchStatement.cs（Syntax） | switch 分支 | `case 1 { ... }` |
| SelectCase | SelectCase.cs（Syntax） | channel select 分支 | `case v <- ch { ... }` |
| EnumInit | EnumInit.cs（Syntax） | 枚举声明 | `enum Color { Red, Green }` |
| SelectStatement | SelectStatement.cs（Syntax） | Channel 多路选择 | `select { case v <- ch { ... } }` |
| ForInStatement | ForInStatement.cs（Syntax） | 遍历集合/生成器 | `for x in items { ... }` |
| AsyncForInStatement | AsyncForInStatement.cs（Syntax） | 异步遍历 | `async for x in stream { ... }` |
| ImportStatement | ImportStatement.cs | 模块导入 | `import "Math"` |
| BreakStatement | BreakStatement.cs（Syntax） | 跳出循环 | `break` |
| ContinueStatement | ContinueStatement.cs（Syntax） | 继续循环 | `continue` |
| BlockStatement | BlockStatement.cs（Syntax） | 语句块，分离声明/导入与普通语句 | `{ x <- 1; print(x) }` |
| DeferStatement | DeferStatement.cs（Syntax） | 延迟执行语句 | `defer close(file)` |
| FuncRunStatement | FuncRunStatement.cs（Syntax） | 表达式语句（求值后丢弃结果） | `print(x)` |
| UsingStatement | UsingStatement.cs（Syntax） | 资源自动释放 | `using f <- open(path) { ... }` |

`BlockStatement` 通过语法层的 `IBlockDeclaration` / `IBlockImportDeclaration` 标记接口分类声明与导入语句，
不引用具体声明节点类型；其解释执行、IL 生成与类成员收集逻辑位于 Runtime 的
`BlockStatementRuntimeExtensions`。

### 5.2 AST 节点接口

所有 AST 节点都继承 `IOldLangTree`，并只声明位置信息与 `Accept`：

```csharp
public abstract class LangExpression : IOldLangTree
{
    public SourcePosition Position { get; set; }

    protected LangExpression(SourcePosition position = default) => Position = position;

    // Visitor 模式支持
    public abstract TResult Accept<TResult>(IVisitor<TResult> visitor);
}

public abstract class OldStatement : IOldLangTree
{
    public SourcePosition Position { get; }

    protected OldStatement(SourcePosition position = default) => Position = position;

    public abstract OldStatement? this[int index] { get; }
    public abstract int Count { get; }

    public abstract TResult Accept<TResult>(IVisitor<TResult> visitor);
}
```

节点不再提供 `Run` / `Execute` / `GenerateIl` / `LoadIlValue` 等执行入口，执行逻辑全部在各自的
Visitor 中（边界见 §4.5）。

### 5.3 AST 构建流程

```
源代码
    ↓
LangTokenizer（Old8Lang.Core）
    ↓
List<LangToken>
    ↓
new LangParser(tokens, sourceCode, fileName).ParseProgram()
    ↓
递归下降解析 + AST 节点构建
    ↓
完整 AST（BlockStatement）
```

## 6. Parser 结构

### 6.1 Parser 架构

Old8Lang 的 Parser 使用 **Facade 模式** 和 **递归下降解析** 实现。

**主入口**: `Old8Lang.Syntax/LangParser/LangParser.cs`

### 6.2 Parser 组件

#### 6.2.1 LangParser (Facade)

**位置**: `Old8Lang.Syntax/LangParser/LangParser.cs`

**职责**:
- 提供统一的解析入口
- 协调各个专用解析器
- 管理 Token 流
- 处理解析错误

**核心方法**:
```csharp
public class LangParser
{
    public LangParser(List<LangToken> tokens, string? sourceCode = null, string? fileName = null);
    public LangParser(List<LangToken> tokens, List<LangToken> headerDirectiveTokens,
                      string? sourceCode = null, string? fileName = null);

    public BlockStatement ParseProgram();
}
```

入口不再是静态 `Parse(string)`：先由 `LangTokenizer` 产出 token，再交给构造器；`ParseProgram()`
返回 `BlockStatement`（语句集合），解析过程中抛 `SyntaxError`。

#### 6.2.2 专用解析器

**位置**: `Old8Lang.Syntax/LangParser/Parsers/`

| 解析器 | 文件 | 职责 |
|--------|------|------|
| ExpressionParser | ExpressionParser.cs | 解析表达式（运算符优先级、幂、后缀运算） |
| StatementParser | StatementParser*.cs | 解析语句（赋值、控制流、特殊语句，多文件拆分） |
| PrimaryParser | PrimaryParser*.cs | 解析基本表达式、字面量、模式匹配（多文件拆分） |
| FunctionParser | FunctionParser.cs | 解析函数声明、参数默认值与泛型约束 |
| ClassParser | ClassParser.cs | 解析类、接口、mixin 与冒号继承列表 |
| ExtensionParser | ExtensionParser.cs | 解析扩展方法声明 |
| LinqParser | LinqParser.cs | 解析 `select` / `from` / `where` 等查询子句 |

#### 6.2.3 Token 定义

**位置**: `Old8Lang.Core/LangParser/LangToken.cs`, `LangTokenType.cs`

**Token 类型**（摘录，完整定义见 `LangTokenType.cs`；关键字另有 `KeywordType` 枚举）:
```csharp
public enum LangTokenType
{
    // 字面量与标识符
    Number, String, True, False, Null, Identifier,

    // 运算符
    Plus, Minus, Star, Slash, Percent,
    Equals, NotEquals, LessThan, GreaterThan, LessThanEquals, GreaterThanEquals,
    And, Or, Xor, Not, Exclamation,

    // 分隔符
    LeftParen, RightParen, LeftBrace, RightBrace, LeftBracket, RightBracket,
    Comma, Dot, Colon, Arrow,

    // 语句级与特殊
    Assignment, EndOfFile
}
```

### 6.3 递归下降解析机制

Old8Lang 使用递归下降解析，每层只负责一种优先级：先解析下一层，再循环消费本层运算符。

```csharp
// 比较与相等同层：< > <= >= == != in is is not 都在一个循环里
LangExpression ParseComparison()
{
    var left = ParseAdditive();
    while (CurrentToken.Type is LangTokenType.LessThan or LangTokenType.GreaterThan
           or LangTokenType.LessThanEquals or LangTokenType.GreaterThanEquals
           or LangTokenType.Equals or LangTokenType.NotEquals
           or LangTokenType.In or LangTokenType.Is or LangTokenType.IsNot)
    {
        var op = Advance();
        var right = ParseAdditive();
        left = new Operation(left, op.Type, right, op.Position);
    }
    return left;
}
```

**运算符优先级**（从低到高，与 §11 语法文档一致）:
1. `<-`（语句级赋值，不在表达式里）
2. 三元 `? :`
3. 空值合并 `??`
4. 逻辑 `and` / `xor` / `or`（同级）
5. 比较与相等 `< > <= >= == != in is is not`（同级）
6. 加减 `+ -`
7. 类型转换 `as`
8. 乘除模 `* / %`
9. 后缀 `++ / --`
10. 一元 `- ! not` 与幂 `^`（`-2^2` 解析为 `-(2^2)`）
11. 基本表达式与成员访问 `() [] .`
### 6.4 错误恢复

Parser 实现了错误恢复机制，在遇到语法错误时：
1. 记录错误信息（位置、消息）
2. 跳过错误的 Token
3. 同步到下一个语句边界
4. 继续解析后续代码

## 7. Type System (类型系统)

### 7.1 类型系统概述

Old8Lang 支持两种类型系统模式：
- **解释模式**: 动态类型 + 运行时检查
- **IL 模式**: 静态类型 + 编译时检查

### 7.2 核心组件

#### 7.2.1 TypeChecker (类型检查器)

**位置**: `Old8Lang.Runtime/TypeSystem/TypeChecker.cs`

**职责**:
- 验证类型正确性
- 检查类型兼容性
- 强制 IL 模式的类型注解

**核心方法**（`public static`，类型用名字字符串与 `ITypeInfo` 表示）:
```csharp
public static class TypeChecker
{
    public static void Initialize(VariateManager globalManager);

    public static bool IsTypeCompatible(string expectedType, string actualType);

    public static void ValidateParameterTypes(
        List<IOldLangTree> argumentExpressions,
        List<LangValueType> argumentValues,
        List<LangId> parameters,
        Dictionary<string, ITypeInfo>? typeArgumentMapping = null);

    public static void ValidateVariableAssignment(
        string? expectedType, LangValueType actualValue,
        IOldLangTree node, string variableName, bool isInitialAssignment = false);

    public static LangValueType ValidateAndConvertReturnType(
        string? expectedReturnType, LangValueType actualReturnValue,
        IOldLangTree returnStatement, string functionName,
        Dictionary<string, ITypeInfo>? typeArgumentMapping = null);
}
```

**使用场景**: IL 模式的类型验证

#### 7.2.2 静态语义与类型推断

**位置**: `Old8Lang.Runtime/Semantic/`（`StaticSemanticAnalyzer`、`StaticSemanticFrontend`）与
`Old8Lang.Runtime/TypeSystem/`（`TypeChecker`、`TypeInferenceConfig`、`TypeConstraintCollector`、`TypeUnifier`）

**职责**:
- 对 AST 做不执行脚本的静态语义与类型证据分析（供 `check`、LSP 与 Roslyn 转译器复用）
- 收集函数参数/返回类型约束并求解（`TypeConstraintCollector` + `TypeConstraintSolver`）
- 提供类型兼容性与注解解析（`TypeChecker`、`TypeAnnotationManager`）

**使用场景**: `-il` 编译前静态校验、`check --target f|il|vm`、语言服务器诊断与补全

#### 7.2.3 GenericTypeInference (泛型类型推断)

**位置**: `Old8Lang.Runtime/TypeSystem/GenericTypeInference.cs`

**职责**:
- 推断泛型类型参数
- 处理泛型约束
- 支持泛型函数和泛型类

**核心方法**:
```csharp
public class GenericTypeInference(TypeAnnotationManager typeAnnotationManager)
{
    public Dictionary<string, ITypeInfo>? InferFunctionTypeArguments(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        VariateManager manager,
        SourcePosition position);

    public Dictionary<string, ITypeInfo>? InferClassTypeArguments(
        TypeTemplate typeTemplate,
        List<LangExpression> constructorArguments,
        VariateManager manager,
        SourcePosition position);
}
```

非泛型函数/类的调用返回 `null`，调用方按「无需替换」处理。

**支持的泛型类型**:
- `list<T>` - 泛型列表
- `array<T>` - 泛型数组
- `dict<K, V>` - 泛型字典
- 用户定义的泛型类和函数

**示例**:
```old8lang
// 泛型函数
func map<T, R>(items: list<T>, fn):list<R> {
    result <- {}
    for item in items {
        result.Add(fn(item))
    }
    return result
}

numbers <- {1, 2, 3}
// 泛型实参需显式给出；lambda 的箭头是 `->`，不是 `->`
strings <- map<int, string>(numbers, (x) -> "Number: " + x.ToStr())
PrintLine(strings.ToStr())
```

### 7.3 类型系统特点

| 特性 | 解释模式 | IL 模式 |
|------|---------|---------|
| **类型检查时机** | 运行时 | 编译时 |
| **类型注解** | 可选 | 建议写全，赋给变量的 lambda 必需 |
| **类型推断** | 支持 | 支持 |
| **泛型支持** | ✅ 支持 | ✅ 支持 |
| **运算符重载** | ✅ 支持 | ✅ 支持 |
| **隐式转换** | ✅ 支持 | ⚠️ 有限支持 |
| **类型错误** | 运行时异常 | 编译时错误 |

### 7.4 执行模式实现位置

#### 7.4.1 解释模式

**核心文件**:
- `Old8Lang.Interpreter/LangInterpreter.cs` - 解释器宿主
- `Old8Lang.Interpreter/Visitors/InterpreterVisitor*.cs` - 解释执行 Visitor
- `Old8Lang.Runtime/Interpreter/VariateManager.cs` - 共享变量/作用域管理

**执行流程**:
```
AST → InterpreterVisitor.Visit() → 直接执行 → 返回结果
```

#### 7.4.2 IL 模式

**核心文件**:
- `Old8Lang.Compiler/Compiler.cs` - 编译器入口
- `Old8Lang.Compiler/Roslyn/RoslynModuleGraph.cs` - 多文件模块图与转译编排
- `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler*.cs` - C# 14 转译器
- `Old8Lang.Compiler/Roslyn/Infrastructure/RoslynCompilerDriver.cs` - Roslyn 编译驱动与可回收 ALC
- `Old8Lang.Compiler/Roslyn/RoslynPersistedCompiler.cs` - `build-dll` 的 PE+PDB 输出

**执行流程**:
```
AST → CSharpTranspiler → C# 14 源码（含 #line）→ Roslyn → Collectible ALC / .dll + .pdb → 执行
```

#### 7.4.3 VM 模式

**核心文件**:
- `Old8Lang.VirtualMachine/VM/VirtualMachine*.cs` - VM 核心与指令
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor*.cs` - 字节码生成 Visitor
- `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs` - 字节码编译器
- `Old8Lang.Runtime/Bytecode/` - 字节码格式与共享指令模型

**执行流程**:
```
AST → BytecodeVisitor.Visit() → 字节码 → VirtualMachine.Execute() → 结果
```

## 8. 依赖关系

### 8.1 项目间依赖

| 项目 | 依赖项目 |
|------|----------|
| Old8Lang.Core | 无（仅 BCL） |
| Old8Lang.Syntax | Old8Lang.Core |
| Old8Lang.Runtime | Old8Lang.Core、Old8Lang.Syntax、Old8Lang.Modules.Abstractions、Concurrency、Observability、ProjectSystem |
| Old8Lang.Interpreter | Old8Lang.Runtime、Old8Lang.Syntax、Old8Lang.Core |
| Old8Lang.Compiler | Old8Lang.Runtime、Old8Lang.Syntax、Old8Lang.Core |
| Old8Lang.VirtualMachine | Old8Lang.Runtime、Old8Lang.Syntax、Old8Lang.Core |
| Old8Lang.Hosting | 三个后端、Old8Lang.Runtime、Old8Lang.Modules.Abstractions、Old8Lang.Observability、Old8Lang.GuiLib |
| Old8Lang.Modules.Gui | Old8Lang.Runtime、Old8Lang.Modules.Abstractions、Old8Lang.GuiLib |
| Old8Lang.Modules.Official | Old8Lang.Modules.Abstractions、Old8Lang.Modules.Gui、官方扩展库 |
| Old8Lang.Playground.Core | Old8Lang.VirtualMachine、Old8Lang.Runtime、Old8Lang.Modules.Gui、Old8LangLib、Old8Lang.GuiLib.Web |
| Old8Lang.App / LanguageServer / Benchmarks | Old8Lang.Hosting、Old8Lang.Modules.Official |
| Old8Lang.Tests.*（七个测试项目 + Shared） | 按职责引用上述项目（Parser 只引用 Core/Syntax；Conformance/Backends 引用后端与扩展库；Libraries 只引用库） |

三个后端互不引用，Runtime 不引用任何后端；该表由 `Architecture` 测试验证。

### 8.2 外部库依赖

| 项目 | 外部库 |
|------|--------|
| Old8Lang.Runtime | 无（仅 BCL） |
| Old8Lang.Compiler | Microsoft.CodeAnalysis.Common / CSharp (5.12.0) |
| Old8Lang.Extern.Scripting | Jint (4.18.1)、pythonnet (3.2.1) |
| Old8Lang.LanguageServer | OmniSharp.Extensions.LanguageServer (0.19.9)、Microsoft.Extensions.Logging / Logging.Console (11.0.0) |
| Old8Lang.ProjectSystem | Old8Lang.PackageManager.Core (1.2.0) |
| Old8LangLib | Colorful.Console (1.2.15)、YamlDotNet (18.1.2) |
| Old8Lang.NetLib | MQTTnet (4.3.7.1207) |
| Old8Lang.Tests.*（七个测试项目） | xunit (2.9.3)、xunit.runner.visualstudio (4.0.1)、Microsoft.NET.Test.Sdk (18.12.0)、Moq (4.21.0)、coverlet.collector (10.1.1) |
| Old8Lang.Benchmarks | BenchmarkDotNet (0.15.8)（测量工具，不承载 xUnit 测试） |

`Old8Lang.App`、`Old8Lang.Runtime`、`Old8Lang.Interpreter`、`Old8Lang.VirtualMachine`、`Old8Lang.Observability`
不直接引用 NuGet 包（只引用 BCL 与项目）。

## 9. 工作流程

### 9.1 解释模式工作流程

1. **命令行输入**: 用户通过Old8Lang.App输入命令，指定要运行的Old8Lang文件
2. **文件读取**: 读取Old8Lang代码文件
3. **词法分析**: LangTokenizer 将代码转换为词法单元流
4. **语法分析**: 将词法单元流转换为抽象语法树(AST)
5. **解释执行**: LangInterpreter逐条解释执行AST节点
6. **输出结果**: 将执行结果输出到控制台

### 9.2 IL 模式工作流程

1. **命令行输入**: 用户通过Old8Lang.App输入命令，指定要编译运行的Old8Lang文件
2. **文件读取**: 读取Old8Lang代码文件
3. **词法分析**: LangTokenizer 将代码转换为词法单元流
4. **语法分析**: 将词法单元流转换为抽象语法树(AST)
5. **中间代码生成**: Compiler将AST转换为IL代码
6. **IL代码验证**: IlVerifier 验证生成的 IL 代码是否正确
7. **执行中间代码**: 执行生成的IL代码
8. **输出结果**: 将执行结果输出到控制台

## 10. 测试项目结构

### 10.1 测试目录

`.old8` 测试用例统一放在 `tests/TestFiles/` 下，按用途分目录：

| 目录 | 用途 | 运行方式 |
|------|------|----------|
| `tests/TestFiles/Parser/Syntax/` | 语法测试用例 | `-s` |
| `tests/TestFiles/Backends/Interpreter/` | 解释模式用例 | `-f` |
| `tests/TestFiles/Backends/Compiler/` | IL 模式用例 | `-il` |
| `tests/TestFiles/Backends/VirtualMachine/` | 虚拟机与字节码用例 | `-vm` |
| `tests/TestFiles/Conformance/` | 三模式共享文件契约 | xUnit 文件桥接（manifest 驱动） |
| `tests/TestFiles/Libraries/` | 库资源 | 由 Libraries 测试引用 |
| `tests/TestFiles/Integration/Projects/` | 项目/CLI 集成资源 | 由 Integration 测试引用 |
| `tests/TestFiles/Manual/` | 人工场景（调试器、extern） | 手动运行 |
| `tests/TestFiles/Performance/` | 性能输入 | 性能档引用 |

专项用例已并入用途目录：`Backends/Interpreter/Profiler/`、`Backends/Interpreter/Verification/`，
以及 `Backends/VirtualMachine/legacy/`（原 `VMTests/`）、`Backends/VirtualMachine/bytecode/`（原 `BytecodeTests/`）。
单元测试按职责分布在七个项目：`tests/Old8Lang.Tests.Parser`、`Conformance`、`Runtime`、`Backends`、
`Libraries`、`LanguageServer`、`Integration`，另有非测试工具库 `Old8Lang.Tests.Shared`。
职责与逐文件清单见 [TESTING_GUIDE §1](./TESTING_GUIDE.md#1-七个测试项目)。

### 10.2 测试运行方式

```bash
# 解释模式测试
dotnet run --project apps/Old8Lang.App -- -f <path-to-test-file.old8>

# IL 模式测试
dotnet run --project apps/Old8Lang.App -- -il <path-to-test-file.old8>

# 语法测试
dotnet run --project apps/Old8Lang.App -- -s <path-to-test-file.old8>

# 虚拟机模式测试
dotnet run --project apps/Old8Lang.App -- -vm <path-to-test-file.old8>

# 七个测试项目统一入口（默认档，PR 门禁）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

完整的测试约定（性能用例分档、`.old8` 文件规范、测试报告要求）见 [TESTING_GUIDE.md](./TESTING_GUIDE.md)。

## 11. 项目目录结构

```
Old8Lang/
├── .agent/                      # 代理（AI）规则
├── .github/workflows/           # CI/CD 工作流
├── .idea/                       # IDEA / Rider 编辑器配置
├── Docs/                        # 项目文档（架构、CLI、语法、测试、开发流程等）
├── Old8Lang.Core/               # 源位置、诊断、词法、预处理
├── Old8Lang.Syntax/             # 语法节点与解析器
├── Old8Lang.Runtime/            # 运行时值、内置函数、模块/类型系统、字节码格式、共享契约
├── Old8Lang.Interpreter/        # 解释后端
├── Old8Lang.Compiler/           # IL 后端
├── Old8Lang.VirtualMachine/     # 字节码编译器与 VM 后端
├── Old8Lang.Hosting/            # 宿主组合根与显式后端/模块注册
├── Old8Lang.Modules.Abstractions/ # 模块描述接口
├── Old8Lang.Modules.Gui/        # Gui 语言绑定（官方与 Playground 共用）
├── Old8Lang.Modules.Official/   # 官方模块绑定
├── Old8Lang.Concurrency/        # 并发资源
├── Old8Lang.Observability/      # 性能观测
├── Old8Lang.ProjectSystem/      # 项目与环境配置
├── apps/                        # 应用入口
│   └── Old8Lang.App/            # 命令行应用
├── tests/                       # 七个 xUnit 测试项目 + Shared 工具库 + TestFiles 资源 + Catalog/RunSettings/Tools
├── Old8Lang.Benchmarks/         # 性能基准测量（非测试项目）
├── libs/                        # 公共库与扩展库
│   ├── Old8LangLib/             # 标准库
│   ├── Old8Lang.NetLib/         # 网络库
│   ├── Old8Lang.SerializationLib/ # 序列化库
│   ├── Old8Lang.DatabaseLib/    # 数据库库
│   ├── Old8Lang.MachineLearningLib/ # 机器学习库
│   ├── Old8Lang.Extern.Scripting/ # Jint / pythonnet 脚本互操作
│   ├── Old8Lang.GuiLib/         # GUI 运行时
│   ├── Old8Lang.GuiLib.Avalonia/ # Avalonia 桌面后端
│   ├── Old8Lang.GuiLib.Web/     # GuiWebProtocol v1 / WebRenderHost / WASM 桌面
│   └── Old8Lang.GuiLib.Web.Local/ # 本地回环 Web GUI 后端
├── Old8Lang.LanguageServer/     # LSP 服务
├── Old8Lang.CodeGen/            # 代码生成器
├── changes/                     # 长期开发留档（「日期-简述」子文件夹：spec/design/plan/task/test）＋全局 Todo.md
├── archive/                     # 归档：废弃的 change 与历史测试报告（archive/Reports/）
├── Reports/                     # 基准输出目录（运行 Old8Lang.Benchmarks 时生成，不随仓库分发）
├── vscode-old8lang/             # VS Code 扩展
├── AGENTS.md                    # 代理开发指南（AI 入口）
├── CLAUDE.md                    # Claude Code 入口（导入 AGENTS.md）
├── Old8Lang.slnx                 # 解决方案文件
├── README.md                    # 项目说明
└── LICENSE                      # 许可证
```

## 12. 开发流程

新增功能/语法需要同时落进解释、IL、虚拟机三种模式，流程为：定义 AST 节点 → 实现解析 → 依次通过语法/解释/IL/VM 测试 → 更新 `Old8Lang.ebnf` 与 `Old8Lang_Grammar.md` → 补单元测试。

完整步骤、AST 节点与错误处理规范、调试与 IL 排查方法见 [DEVELOPMENT_WORKFLOW.md](./DEVELOPMENT_WORKFLOW.md)。

## 13. 代码规范

- 使用有意义的、描述性的名称
- 遵循C#命名规范
- 函数应该只做一件事
- 保持适当的抽象层次
- 为公共API提供清晰的文档
- 测试覆盖率应达到较高水平

## 14. 性能优化架构

Old8Lang 的优化分解析器与解释器两层。完整的优化技术说明、监控 API 与性能目标见
[PERFORMANCE_GUIDE.md 第二部分 · 运行时内部优化](./PERFORMANCE_GUIDE.md)（本文不重复其内容）。

| 层次 | 主要技术 | 实现位置 |
|------|---------|---------|
| 解析器 | 零拷贝切片（`Span<T>`）、内存池（`CharBufferPool` / `TokenListPool`）、字符串缓存、算法复杂度修复、递归深度保护、`SourceLines` 预切分 | `Old8Lang.Core/LangParser/LangToken.cs`、`Old8Lang.Core/LangParser/`、`Old8Lang.Syntax/LangParser/Core/ParserContext.cs` |
| 解释器 | 值类型对象池、作用域字典缓存、函数引用缓存、变量查找多级缓存、递归深度上限 | `Old8Lang.Runtime/Interpreter/VariateManager.cs`、`Old8Lang.Runtime/AST/Expression/Value/`、`Old8Lang.Observability/Profiler/PerformanceMonitor.cs` |
| 监控 | `ParserPerformanceMetrics`（解析器）、`PerformanceMonitor` + `PerformanceReporter`（解释器）、CLI 的 `--perf` 系列参数 | `Old8Lang.Core/LangParser/Optimization/`、`Old8Lang.Observability/Profiler/` |

性能目标、以及「优化前后对比数字」为何不再照抄历史快照，见
[PERFORMANCE_GUIDE.md 的性能目标](./PERFORMANCE_GUIDE.md#性能目标)。基准测试代码在 `Old8Lang.Benchmarks/`。

## 15. 未来发展方向

- 完善语言特性
- 优化性能
- 扩展标准库
- 改进错误处理和调试支持
- 提供IDE插件支持
- 支持更多平台
