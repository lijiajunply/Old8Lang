# Old8Lang 代理开发指南

本文件是代理（AI）的入口索引：只放「必须知道的要点」和「必须遵守的硬规则」，细节一律在 `Docs/` 下。
**动手前请按需打开对应文档，不要凭记忆臆测**——尤其是测试与开发流程两类。
要读细节时，先用文末「[文档索引与按需阅读](#文档索引与按需阅读)」定位到**具体文档的具体章节**，只读那一节，不要通读整个 `Docs/`。

## 项目概述

Old8Lang 是一门用 C#（.NET 10.0）实现的**动态类型**编程语言，支持三种执行模式：

- **解释模式**（`-f`）：逐条执行 AST，启动最快，支持全部动态特性（泛型、运算符重载、Python 互操作）。用于开发与脚本。
- **IL 模式**（`-il`，`-c` 为等价别名）：转译为 C# 14，再由 Roslyn 编译成 .NET 程序集执行，运行性能最高。**建议写全类型注解**：赋给变量的 lambda 须标注形参类型；其余位置可省略，省略后走动态分派，性能较低。不支持动态脚本 `extern`。用于生产与性能敏感场景。
- **虚拟机模式**（`-vm`）：编译成自定义字节码由 VM 执行，支持字节码序列化、跨平台分发与高级调试（实验性）。用于分发与调试。

语言特性包括函数、类、异常处理、async/await、泛型，以及一套完整的标准库。

## 开发分支

后续开发统一在主工作树的 `master` 分支进行。已有独立工作树用于核对历史改动与验收记录。

## 常用命令

```bash
# 构建
dotnet build Old8Lang.slnx

# 分级开发自检（AI 按任务级别选档，不要一律跑全量）
python3 tools/dev_check.py --tier fast                                        # L0 纯文档/配置（布局 + 断链）
python3 tools/dev_check.py --tier small --features <ID>                       # L1 小功能：布局 + 零警告编译 + 相关契约 + Docs/examples 三模式运行
python3 tools/dev_check.py --tier small --project Backends --filter <Name>    # L1 局部修复：布局 + 零警告编译 + 定向单测 + Docs/examples 三模式运行
python3 tools/dev_check.py                                                    # L2 中等改动/跨后端新特性（标准档：+ Architecture + 受影响契约 + examples）
python3 tools/dev_check.py --tier full                                        # L3 大改动/公共运行时/合入前（七项目默认档 + Docs/examples 三模式运行）

# 单独运行全文本官方示例（Docs/examples/*.old8 × -f/-vm/-il）
python3 tools/run_examples.py

# 单元测试（七项目默认档，自动排除 Performance/EnvironmentRequired）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr

# 单项目诊断
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj

# 运行 Old8Lang 代码
dotnet run --project apps/Old8Lang.App -- -f  <file.old8>   # 解释模式
dotnet run --project apps/Old8Lang.App -- -il <file.old8>   # IL 模式
dotnet run --project apps/Old8Lang.App -- -vm <file.old8>   # 虚拟机模式
dotnet run --project apps/Old8Lang.App -- -s  <file.old8>   # 只做语法检查

# 加 -d 或 --log-level debug 打开调试输出
```

### AI 分级验证矩阵（何时跑什么）

| 级别 | 适用任务 | 必跑命令 | 说明 |
|------|----------|----------|------|
| **L0 文档/配置** | 纯文档、注释、非代码配置 | `python3 tools/dev_check.py --tier fast` | 布局门禁 + 文档断链，~2s |
| **L1 小功能/局部修复** | 单点 Bug、小 API/小语法、单后端微调 | `python3 tools/dev_check.py --tier small --features <ID>` 或 `--tier small --project <项目> --filter <名>` | 布局 + 零警告编译 + **仅相关测试** + **`Docs/examples` 全文本三模式运行**，不触发全量契约回退 |
| **L2 中等改动** | 跨三后端新特性、改模块装配/作用域派生、新增 AST 节点 | `python3 tools/dev_check.py`（默认 `--tier standard`） | 布局 + 零警告编译 + Architecture 边界 + 受影响契约 + `Docs/examples` 三模式运行 |
| **L3 大改动/合入验收** | 改 Core/Runtime 公共基础设施、大规模重构、合入主线验收 | `python3 tools/dev_check.py --tier full` | 七项目默认档（Release / `--gate pr`）+ `Docs/examples` 三模式运行 |
| **L4 夜间/专项/发版** | 扩展矩阵、性能/长稳、三平台专项验收、Tag 发布 | 交给 GitHub Actions（见 [TESTING_GUIDE §3](Docs/TESTING_GUIDE.md#3-清单已知缺陷与门禁)） | 本地不要求 AI 手跑 |

全量 CLI 命令（性能监控参数、包管理 init/install/pack/publish/sign/cert 等）见 [Docs/CLI_GUIDE.md](Docs/CLI_GUIDE.md)。

## 必须遵守的硬规则

1. **新增语法必须先写契约用例，再按顺序测试**：语法测试 → 解释模式 → IL 模式 → 虚拟机模式，逐级推进，前一级不过不进下一级。完整流程见 [Docs/DEVELOPMENT_WORKFLOW.md](Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)。
2. **测试落点与 `.old8` 语料**：新增语法/API 的单行单模块用例直接写 C# 原始字符串字面量（Conformance / Parser）；
   开发期临时复现写 `tests/artifacts/scratch/`；需要多文件/资源读取的正式跨模式文件契约放
   `tests/TestFiles/Conformance/` 并登记 `manifest.json`；`tests/TestFiles/Parser/Syntax/` 仅作历史差分金标准语料。
   **禁止**再往 `tests/TestFiles/Backends/` 散放孤立 `.old8`；旧的 `TestFiles/SyntaxTests` 等四模式目录与 runner 已退役。
   详细目录契约见 `Docs/TESTING_GUIDE.md` §1–§2。
3. **写 `.old8` 的约定**：注释用 `//` 而不是 `#`；用 `PrintLine` 打印结果；期望失败的用例在**文件最后一行**写 `error`。
4. **测试报告进对应的 change 文件夹**：报告写成 `changes/<日期>-<简述>/test.md`，**不要**再往 `Reports/` 里放新报告；没有建 change 的一次性小改动，在当次回复里给出测试结论即可。
5. **性能/并发用例**必须标 `[Trait("Category", "Performance")]`，它们只在 `tests/RunSettings/performance.runsettings` 档下运行。
   例外：关键场景的「粗阈值」用例（阈值放到实测值 5~10 倍）标 `[Trait("Category", "PerformanceSmoke")]`，
   它们会随默认档一起跑。详见 [Docs/TESTING_GUIDE.md](Docs/TESTING_GUIDE.md#11-性能并发用例分档)。
6. **测试中发现与本任务无关的错误**，不要顺手改，记录到 `changes/Todo.md`；不再使用的测试文件及时删除。
7. **新增代码先定程序集**：语法节点/解析器进 `Old8Lang.Syntax`，运行时值与共享契约进 `Old8Lang.Runtime`，
   各执行能力进各自后端；Runtime 不引用后端，三个后端互不引用，官方模块由 `Old8Lang.Hosting` 注册。
   浏览器例外仅限 `Old8Lang.Playground.Core` 在独立目录注册允许的模块。对照表与约束见 [Docs/DEVELOPMENT_WORKFLOW.md §4.1](Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)，
   改动模块装配或作用域派生后跑 `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"`。
8. **长期开发必须留痕**：跨多次会话/多阶段推进、或需要先定方案再动手的任务，先在 `changes/<日期>-<简述>/` 下
   按 `spec` → `design` → `plan` → `task` → `test` 建文件，产物与测试报告都写在里面；废弃的 change 整体
   **移动**到 `archive/`，不删除。规则见下文「长期开发：changes 目录」。
9. **细节先查索引再读文档**：涉及语法、API、模式支持、测试流程、程序集归属的问题，一律按
   「[文档索引与按需阅读](#文档索引与按需阅读)」定位到对应文档章节后回答，不凭记忆；读到够回答问题就停。

10. **方案与说明文件分离**：禁止将 `changes/` 下方案写入到 `AGENTS.md`、`agent.md` 等说明性文件中；任务方案、阶段计划与进度只保留在对应 change 文件夹，说明性文件仅记录通用规则与文档入口。
11. **语法与 API 简洁易用**：无论用户提出什么需求，新增语法和 API 时都必须遵循语法简洁和易用性原则；优先复用现有表达方式，保持命名与调用形式一致，避免不必要的关键字、符号和重复入口。

12. **C# 14 代码规范与文件规模**：全仓按根 `.editorconfig` 与 `.agents/skills/modern-csharp/SKILL.md` 执行
   `.NET 10 / C# 14` 规范（文件级命名空间、集合表达式 `[]`、`is null`/`is not null`、`field`、主构造函数等），
   新增代码必须零新增构建警告；新增 `.cs` 文件不得超过 **600 行**（推荐 ≤ 600 / 存量 ≥ 800 行文件只减不增）；
   测试文件禁止 `Skip`（`.editorconfig` 中 `xUnit1004 = error` 编译期拦截），禁止私自 `Console.SetOut/SetError`
   与弱断言（仅 `NotNull`/`True`/`False` 或无断言）。
13. **每次改动后按级别跑自检**：按上方「AI 分级验证矩阵」执行 `python3 tools/dev_check.py --tier <fast|small|standard|full>`。小功能/局部修复跑 `--tier small`（相关测试 + `Docs/examples` 全文本三模式运行），中等改动跑默认 `standard`，大改动或改公共基础设施跑 `--tier full`（可选 `--rider`）。
14. **语法关键字必须正式登记**：新增或修改合法语法词必须纳入统一的词法关键字定义与 Token 分类。禁止在 Parser 中以普通 Identifier 加字符串比较、字符串 switch 或局部单词表替代关键字登记。上下文关键字也必须有统一登记和明确的关键字身份，按语境识别并保留既有同名标识符兼容，不得以“上下文关键字”为由跳过登记。仅用于拒绝非法拼写并提示正确写法的诊断检查不属于合法语法词，无需登记为关键字，但不得借此扩展有效语法分派。完整要求见 [DEVELOPMENT_WORKFLOW §4.2](Docs/DEVELOPMENT_WORKFLOW.md#42-关键字登记与识别规范)。

关键字类别以已确认的语言设计为准。`record`、`required` 是正式保留关键字，必须使用保留词登记和专用 Token，不保留普通同名标识符用法；`init` 的旧类初始化方法及属性访问器按既定语境分别处理。不得将所有新增语法词一律实现为上下文关键字，详细规则见 DEVELOPMENT_WORKFLOW §4.2。

以上规则的完整说明见 [Docs/TESTING_GUIDE.md](Docs/TESTING_GUIDE.md)；分级自检命令为 `python3 tools/dev_check.py --tier <fast|small|standard|full>`（可选 `--rider`）。

## CHANGELOG 规则

**`Docs/CHANGELOG.md` 只记录「语法」与「API」两类变更，且只做精简介绍。**

- **要写的**：语言语法的新增与改动（关键字、运算符、语句形式）、
  API 的新增与改动（全局函数、实例方法、标准库模块方法、命令行参数、配置项格式）、
  跨模式的行为差异。
- **不要写的**：实现细节与重构（内部机制、生成的代码形态、数据结构）、
  测试数量与用例清单、文档整理、性能数据、文件路径级的技术说明——这些看 git log 即可。
- **写法**：按版本或日期分节，每节分「语法」「API」两组，用一两句话说清**使用者看到的变化**；
  不贴大段代码、不逐个罗列函数签名、不把已经能用的能力再数一遍。
- **反例**：写「`MakeClosure` 原先把外层局部变量的当前值快照进闭包环境……」是实现说明，
  应写成「闭包可写回外层局部变量」。

## 长期开发：changes 目录

**什么时候建**：任务预计跨多次会话或多阶段推进、需要先定方案再动手、或要留下决策依据时，先建一个 change 文件夹。
单点的文本/配置修改、一次就能验收完的小改动不建。

**命名**：`changes/<日期>-<简述>/`，日期用 `YYYY-MM-DD`，例如 `changes/2026-11-14-解释后端拆分/`。
同一天有多个任务时靠简述区分，不要在日期后追加时分。
`changes/Todo.md` 是全局待办清单，**唯一不放在子文件夹里的文件**，不要给它建同名文件夹。

**里面放什么**（按需写，不要求每份都满）：

| 文件 | 内容 |
|------|------|
| `spec.md` | 需求与约束：要解决什么问题、范围与明确不做的部分、验收标准 |
| `design.md` | 方案与取舍：备选方案、选定理由、受影响的程序集与接口 |
| `plan.md` | 阶段划分：每步做什么、依赖关系、回滚点 |
| `task.md` | 可勾选的执行清单与当前进度 |
| `test.md` | 测试计划与实测记录（即测试报告）：命令、结果、失败项与结论 |

**测试报告**一律写进 `changes/<日期>-<简述>/test.md`，不再在 `Reports/` 下新建报告文件。
`Reports/` 仅剩 VM 性能基准的输出目录用途（`Old8Lang.Benchmarks` 写入），历史功能测试报告已归档到 `archive/Reports/`。

**归档**：任务完成已久、被新方案取代、或决定不做时，把整个 change 文件夹**移动**到仓库根的
`archive/<原文件夹名>/`，保持原文件名以便追溯；不要删除。归档目录不参与当前任务，也不要往里面补写内容。

同一个任务里发现的、与本次无关的遗留问题仍按硬规则 6 记到 `changes/Todo.md`，不要散落在 change 文件夹里。

## 架构速览

`Old8Lang.Syntax/LangParser/LangParser.cs` 把源码解析成 AST，语法节点在 `Old8Lang.Syntax/AST/Expressions/`、
`Old8Lang.Syntax/AST/Statements/`，基类 `LangExpression`、`OldStatement` 在 `Old8Lang.Syntax/AST/`。
同一棵 AST 由各后端处理成三种执行方式。解释器和 VM 使用 Visitor，IL 后端是转译器：

| 实现 | 位置 | 作用 |
|------|------|------|
| `InterpreterVisitor` | `Old8Lang.Interpreter/Visitors/` | 解释执行 |
| `CSharpTranspiler` | `Old8Lang.Compiler/Roslyn/Transpilation/` | 转译为 C# 14，交给 Roslyn 编译 |
| `BytecodeVisitor` | `Old8Lang.VirtualMachine/Visitors/` | 生成字节码 |
| `StaticSemanticAnalyzer` | `Old8Lang.Runtime/Semantic/` | 静态类型与规约分析，不执行代码 |

`IVisitor<TResult>` 接口是自动生成的（`Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs`），
新增 AST 节点后必须用 `Old8Lang.CodeGen` 重新生成；扫描目录与输出目录见 `Old8Lang.CodeGen/visitor-codegen.json`。

程序集分层（箭头指向被引用方，下层不得引用上层，三个后端互不引用）：

```text
Old8Lang.App / LanguageServer / Benchmarks / Tests
        ↓
Old8Lang.Hosting（组合根：显式注册后端与官方模块）+ Old8Lang.Modules.Official（官方模块绑定）
        ↓
Old8Lang.Interpreter / Old8Lang.Compiler / Old8Lang.VirtualMachine
        ↓
Old8Lang.Runtime（运行时值、内置函数、模块/类型系统、字节码格式、共享契约）
        ↓
Old8Lang.Syntax（语法节点 + 解析器）→ Old8Lang.Core（源位置、诊断、词法、预处理）
```

侧向不依赖执行后端的程序集：`Old8Lang.Concurrency`、`Old8Lang.Observability`、`Old8Lang.ProjectSystem`、
`Old8Lang.Modules.Abstractions`。

详细内容见 [Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md)：

- 三种执行模式对比与选择 → [§1.3 执行模式](Docs/ARCHITECTURE.md#13-执行模式-execution-modes)
- Visitor 模式与各后端实现 → [§4 Visitor 模式详解](Docs/ARCHITECTURE.md#4-visitor-模式详解)
- 模块划分与目录结构 → [§2 模块架构](Docs/ARCHITECTURE.md#2-模块架构)、[§11 项目目录结构](Docs/ARCHITECTURE.md#11-项目目录结构)
- 类型系统 → [§7 Type System](Docs/ARCHITECTURE.md#7-type-system-类型系统)

## 主要项目

解决方案共 38 个项目（另含 `tests` 解决方案文件夹），按层列出（依赖方向见上方「架构速览」的分层图）：

| 层 | 项目 | 说明 |
|----|------|------|
| 基础 | `Old8Lang.Core/` | 源位置、语言元数据、`Old8Exception`/`SyntaxError`、词法与预处理器、文档注释模型（只引用 BCL） |
| 语法 | `Old8Lang.Syntax/` | `LangParser` 与全部专用解析器、AST 语法节点、`IVisitor` 生成模型（只引用 Core） |
| 运行时 | `Old8Lang.Runtime/` | 运行时值（`LangValueType` 及子类）、内置函数、实例方法与模块/类型系统、字节码格式、共享契约与执行状态（`RuntimeVisitors`、`ILangInterpreter`、`IVirtualMachine`、`IBytecodeCompiler`）、静态语义分析（`StaticSemanticAnalyzer`） |
| 后端 | `Old8Lang.Interpreter/` | `InterpreterVisitor`、`LangInterpreter`、解释器调试器 |
| 后端 | `Old8Lang.Compiler/` | `CSharpTranspiler`、Roslyn 编译与缓存、`Compiler` 驱动、持久化 DLL、IL 校验与反汇编 |
| 后端 | `Old8Lang.VirtualMachine/` | `BytecodeVisitor`、`BytecodeCompiler`、VM 引擎、VM 调试/分析/Interop |
| 装配 | `Old8Lang.Playground.Core/` | 浏览器组合根、导入与字节码预检、单文件 VM 执行 |
| 应用 | `apps/Old8Lang.Playground/` | WebAssembly 宿主、Worker 和编辑器页面 |
| 装配 | `Old8Lang.Hosting/` | 组合根：`Old8HostBuilder`/`Old8Host`，逐宿主装配三个后端与官方模块目录（`StandardLibraryCatalog`，类型在 Runtime） |
| 装配 | `Old8Lang.Modules.Abstractions/` | 模块描述接口（不含任何扩展程序集绑定） |
| 装配 | `Old8Lang.Modules.Official/` | 官方模块的具体类型绑定（标准库与扩展库） |
| 装配 | `Old8Lang.Tooling.Protocol/` | IDE 与语言服务器/Worker 间的纯 DTO 协议（不依赖执行后端与 AST） |
| 侧向 | `Old8Lang.Concurrency/` | 并发资源、线程调度与同步原语（不依赖执行后端） |
| 侧向 | `Old8Lang.Observability/` | 性能监控、分析与报告模型（对象池统计由 Runtime 注入） |
| 侧向 | `Old8Lang.ProjectSystem/` | `o8package.json` 与环境配置（不含运行时包加载） |
| 工具 | `Old8Lang.CodeGen/` | 生成 `IVisitor` 接口、标记 `partial`、生成 Visitor 骨架 |
| 应用 | `apps/Old8Lang.App/` | 命令行应用 |
| 应用 | `Old8Lang.Ide.Core/` | 桌面 IDE 的无 UI 核心（工作区、快捷键、搜索、纯视图模型契约） |
| 应用 | `apps/Old8Lang.Ide/` | Avalonia 桌面 IDE（禁止编译期引用执行后端、AST、LanguageServer 与 Worker） |
| 应用 | `apps/Old8Lang.Tooling.Worker/` | IDE 伴随进程（Tooling Worker） |
| 应用 | `Old8Lang.LanguageServer/`、`vscode-old8lang/` | LSP 服务与 VS Code 扩展 |
| 扩展库 | `libs/Old8LangLib/` | 标准库（数学、字符串、文件、集合、JSON、向量） |
| 扩展库 | `libs/Old8Lang.NetLib/`、`libs/Old8Lang.SerializationLib/`、`libs/Old8Lang.DatabaseLib/`、`libs/Old8Lang.MachineLearningLib/` | 网络、序列化、数据库、机器学习 |
| 扩展库 | `libs/Old8Lang.GuiLib/`、`libs/Old8Lang.GuiLib.Avalonia/` | GUI 运行时与 Avalonia 绑定 |
| 扩展库 | `libs/Old8Lang.SonqelraDsl/` | DSL 插件示例：Sonqelra 适配，按包依赖分发（不引用相邻仓库源码） |
| 测试 | `tests/Old8Lang.Tests.{Parser,Conformance,Runtime,Backends,Libraries,LanguageServer,Integration}/` | 七个可发现 xUnit 项目，职责/目录归属与依赖边界见 [TESTING_GUIDE §1](Docs/TESTING_GUIDE.md#1-七个测试项目)（程序集边界测试在 Integration 的 `Architecture/`） |
| 测试 | `tests/Old8Lang.Tests.Shared/` | 非测试工具库（IO、进程、配置、产物），禁止导入测试 SDK |
| 测试 | `Old8Lang.Benchmarks/` | 性能基准测量（非测试项目，保留测量工具与工作负载） |

## 文档索引与按需阅读

本文件只放**入口索引**与**硬规则**；任何细节都在 `Docs/` 里。**不要凭记忆回答，也不要一次通读整个 `Docs/`。**

按需阅读三条：

1. 先用下表定位到**具体文档的具体章节**，只读那一节。
2. 读到能回答当前问题就停；不要顺手翻相邻文档、旧快照或无关章节（那属于发散）。
3. 语法、API、模式支持的结论必须来自文件或实测命令，记忆不算依据；查不到就直说查不到。

| 你要做的事 | 读哪里 | 重点 |
|---|---|---|
| 环境搭建、三模式运行、包管理入门 | [GETTING_STARTED](Docs/GETTING_STARTED.md) | 面向新用户的快速上手、工具入口与核心能力概览 |
| 加/改语法、加 AST 节点 | [DEVELOPMENT_WORKFLOW §1–§2](Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程) | 四级测试顺序、节点规范、重生成 `IVisitor` |
| 新增或修改关键字、上下文关键字 | [DEVELOPMENT_WORKFLOW §4.2](Docs/DEVELOPMENT_WORKFLOW.md#42-关键字登记与识别规范) | 统一词法登记、Token 身份、禁止 Parser 手工字符串识别、同名兼容与测试 |
| 判断代码该放哪个程序集 | [DEVELOPMENT_WORKFLOW §4.1](Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后) | 程序集对照表与跨层约束 |
| 跑测试、用例分档、`.old8` 放哪 | [TESTING_GUIDE §1–§4](Docs/TESTING_GUIDE.md#1-七个测试项目) | 性能分档、目录归属、测试顺序 |
| 写契约用例（`Contract` 写法、已知缺陷登记） | [TESTING_GUIDE §4](Docs/TESTING_GUIDE.md#4-新语法的测试顺序) | 先写用例再实现；负例须有错误码和行号；不得自行创建后端 |
| 三种模式结果不一致，判断哪个正确 | [TESTING_GUIDE §4.3](Docs/TESTING_GUIDE.md#43-三种模式结果不一致时的裁定规则) | 书面语义 → C# 与 Python 一致 → 分领域参考 → 维护者决定 |
| 某语法在三种模式支不支持 | [MODE_SUPPORT 支持矩阵](Docs/MODE_SUPPORT.md#支持矩阵)、[已知限制](Docs/MODE_SUPPORT.md#已知限制) | **唯一权威**，逐行实测 |
| 函数/方法签名 | [API_REFERENCE](Docs/API_REFERENCE.md) | **API 唯一出处**，三种调用形式 |
| 浏览器 Playground | [PLAYGROUND](Docs/PLAYGROUND.md) | 支持范围、本地发布和测试 |
| CLI 参数、包管理 | [CLI_GUIDE](Docs/CLI_GUIDE.md) | 运行命令、`pack`/`publish`/`sign`/`cert` |
| 三种模式怎么选、执行流程 | [ARCHITECTURE §1.3](Docs/ARCHITECTURE.md#13-执行模式-execution-modes) | 模式对比与选择 |
| Visitor 结构、重生成接口 | [ARCHITECTURE §4](Docs/ARCHITECTURE.md#4-visitor-模式详解) | 接口生成与各后端实现 |
| 模块划分、目录结构 | [ARCHITECTURE §2](Docs/ARCHITECTURE.md#2-模块架构)、[§11](Docs/ARCHITECTURE.md#11-项目目录结构) | 模块图与目录树 |
| 类型系统 | [ARCHITECTURE §7](Docs/ARCHITECTURE.md#7-type-system-类型系统) | 推断、检查、泛型 |
| 性能优化与基准 | [PERFORMANCE_GUIDE](Docs/PERFORMANCE_GUIDE.md) | 写法优化 + 运行时内部优化 |
| 环境变量、`o8package.json` 环境段 | [ENVIRONMENT_GUIDE](Docs/ENVIRONMENT_GUIDE.md) | 加载优先级、`env` 命令 |
| LSP、桌面 IDE、调试器、性能分析器 | [DEVELOPER_TOOLS](Docs/DEVELOPER_TOOLS.md) | 编辑器集成、IDE 表单与运行、调试工具 |
| extern、包开发、扩展语言 | [ADVANCED_TOPICS](Docs/ADVANCED_TOPICS.md) | Extern 工厂、包发布、扩展点 |
| 语法怎么写 | [Old8Lang_Grammar](Docs/Old8Lang_Grammar.md)、[EBNF](Docs/Old8Lang.ebnf) | 每节带模式标记 |
| 语言特性清单 | [LANGUAGE_FEATURES](Docs/LANGUAGE_FEATURES.md) | 特性总览 |
| 语法/API 变更史 | [CHANGELOG](Docs/CHANGELOG.md) | 只收语法与 API（规则见上文） |
| 待办与已知缺口 | [Todo.md](changes/Todo.md) | 未完成项与分阶段治理入口 |
| 查找开发方案与任务清单 | [开发方案索引](changes/Todo.md#开发方案索引) | 各方案的需求与执行清单入口 |
| 全部文档地图 | [Docs/README.md](Docs/README.md) | 完整索引 |

表里没有的问题：先看 [Docs/README.md](Docs/README.md) 找到对应文档，再回到上表的读法。**新写文档时同步在本表补一行**，否则等于没写。
