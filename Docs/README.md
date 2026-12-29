# Old8Lang 文档中心

欢迎查阅 Old8Lang 文档！Old8Lang 是一门用 C#（.NET 10.0）实现的**动态类型**编程语言，
支持解释模式（`-f`）、IL 模式（`-il`）和虚拟机模式（`-vm`）三种执行模式。

本文件是 `Docs/` 下全部文档的索引。

## 长期项目定位与开发方向

维护者于 2026-12-24 确认以下长期方向。此处说明未来目标与取舍，不是已经实现的能力声明，也不替代 [模式支持矩阵](./MODE_SUPPORT.md) 的实测结果。

### 项目目标

Old8Lang 既是探索语言设计、编译器与运行时技术的实验平台，也要逐步成为可用于实际软件开发的通用编程语言。以真实程序的可用性、语义正确性、稳定性和可维护性为核心，而非追求语法或功能数量。

### 三种执行模式的长期职责

| 执行模式 | 长期定位 | 发展重点 |
| --- | --- | --- |
| VM（虚拟机） | 未来的主力运行时 | 优先保证稳定性、语言契约覆盖与性能，支持实际应用开发。 |
| IL | 与 .NET 生态互操作的后端 | 可靠地与 .NET 类型、程序集及宿主体系协作，不以取代 VM 为目标。 |
| 解释器 | 新语言特性的实验平台 | 验证语义、探索实现；成熟特性逐步迁移到 VM，长期可逐步收缩解释器职责。 |

共同支持的语言特性遵循统一的语言契约。实验性能力须明确标注，不自动视为稳定能力；是否收缩或退役现有解释器功能，仍需结合迁移条件及兼容性另行决定。本方向不表示当前 VM 已达到生产主力条件，也不改变现行模式支持标记、CLI 默认行为或既有语义。

### 开发优先级

1. **语言正确性与稳定性**：补齐语言契约与测试证据，共同支持的功能行为一致；优先解决现存缺口，而非增加实验性功能。
2. **VM 性能与可靠性**：满足实际程序的性能和稳定性需求，并逐步缩小与 C#/.NET 的性能差距。
3. **实用开发能力**：完善标准库、真实应用场景与 .NET 互操作能力。
4. **生态与工具链**：完善 IDE、包管理、WASM 等能力，按真实需求和依赖成熟度安排。

### 需求取舍与验收原则

- 新语法、API 或运行时特性必须对应明确的真实使用问题，并优先考虑复用现有表达方式、保持简洁与兼容性。
- 共同语言契约以可执行的正例、负例、错误与跨模式对照为证据；不以手写声明代替实测覆盖率，不通过删弱测试或门禁宣称完成。
- 性能优先满足真实工作负载的速度和稳定性；使用可复现、同环境、同语义的基准与 C#/.NET 比较，记录回归及收益。不将所有场景必须达到 C# 性能作为强制承诺，具体阈值由相应性能方案明确。
- 运行时角色调整、产品语义变更、兼容性破坏与退役策略必须先评估影响并明确决策；长期方向本身不视作具体实施或合并的授权。
- 近期先完成云端验收能力与语言契约测试体系，再集中收口 VM；各任务的依赖、执行顺序与验收记录仍见 [统一待办清单](../changes/Todo.md) 及对应 `changes/` 方案，避免在本文件重复维护临时进度。

## 📚 文档目录

### 🚀 入门指南

- **[快速上手 (GETTING_STARTED.md)](./GETTING_STARTED.md)**
  - 环境准备、构建与三模式运行、桌面 IDE / Playground 启动、语言能力概览与包管理入门。
- **[语言特性 (LANGUAGE_FEATURES.md)](./LANGUAGE_FEATURES.md)**
  - 模式匹配、高级控制流、并发模型、函数规约与类型不变量、运算符重载、高级类型系统、互操作性。
- **[CLI 指南 (CLI_GUIDE.md)](./CLI_GUIDE.md)**
  - 三种模式的运行与编译命令、性能监控、包管理（`pack`/`unpack`/`sign`/`verify`/`cert`/`publish`）、调试命令。
- **[常见问题 (FAQ.md)](./FAQ.md)**
  - 语法、类型系统、错误处理、并发、互操作、开发工具的常见疑问。

### 📖 参考手册

- [浏览器 Playground](PLAYGROUND.md) · 支持范围、本地发布和浏览器测试

- **[语法参考 (Old8Lang_Grammar.md)](./Old8Lang_Grammar.md)**
  - 完整的语法说明与示例代码，每节带各模式的实测支持标记。
- **[EBNF 语法定义 (Old8Lang.ebnf)](./Old8Lang.ebnf)**
  - 形式化的语法定义，适合语言研究者和工具开发者。
- **[标准库 API 参考 (API_REFERENCE.md)](./API_REFERENCE.md)**
  - 全局函数、数学/字符串/集合/文件/JSON 操作、并发原语。

### 🧩 执行模式

- **[模式支持矩阵 (MODE_SUPPORT.md)](./MODE_SUPPORT.md)**
  - 三种模式逐行实测的特性支持矩阵、已知限制与推荐使用策略。**这是模式可用性的唯一权威说明。**
- **[API 模式实现对比 (API_Mode_Comparison.md)](./API_Mode_Comparison.md)**
  - 三种模式下全局函数、标准库、基本类型方法的内部实现机制差异。

### 🔧 高级主题

- **[高级主题 (ADVANCED_TOPICS.md)](./ADVANCED_TOPICS.md)**
  - Extern 功能工厂架构、渐进式类型推断系统、包开发与发布指南、扩展 Old8Lang。
- **[性能指南 (PERFORMANCE_GUIDE.md)](./PERFORMANCE_GUIDE.md)**
  - 上半部分讲怎么写得更快（模式选择、内存与并发优化、常见陷阱、基准测试）；
    下半部分讲运行时内部优化（解析器/解释器的优化技术、监控 API、性能目标）。
- **[环境配置 (ENVIRONMENT_GUIDE.md)](./ENVIRONMENT_GUIDE.md)**
  - `o8package.json` 环境段、`.old8env` 变量加载优先级、`env` 命令。
- **[开发工具 (DEVELOPER_TOOLS.md)](./DEVELOPER_TOOLS.md)**
  - Language Server 与 VS Code 扩展、内置调试器、性能分析器。

### 🛠️ 开发与贡献

- **[架构文档 (ARCHITECTURE.md)](./ARCHITECTURE.md)**
  - 模块划分、Visitor 模式、AST/Parser 结构、类型系统、目录结构。
- **[开发流程 (DEVELOPMENT_WORKFLOW.md)](./DEVELOPMENT_WORKFLOW.md)**
  - 新语法添加流程、AST 节点与错误处理规范、解析器/类型系统要点、调试与 IL 问题排查。
- **[测试指南 (TESTING_GUIDE.md)](./TESTING_GUIDE.md)**
  - 单元测试分档、`.old8` 测试文件规范、测试目录与测试报告要求。
- **[变更日志 (CHANGELOG.md)](./CHANGELOG.md)**
  - 只收「语法」与「API」两类变更的精简记录（收录规则见 [AGENTS.md](../AGENTS.md#changelog-规则)）。

### 📊 项目待办

- 已落地的语言演进记录见 [CHANGELOG.md](./CHANGELOG.md) 与 [LANGUAGE_FEATURES.md](./LANGUAGE_FEATURES.md)，进行中的待办统一经 [统一待办清单](../changes/Todo.md) 索引。

- **[Old8Lang.Ide 桌面编辑器](./DEVELOPER_TOOLS.md#old8langide-桌面编辑器)** - 工作区、补全与悬浮、断点、项目脚本与 .env 表单等能力说明。

- **测试体系与门禁** - Conformance 三模式契约、共享文件契约与 CI 门禁契约见 [TESTING_GUIDE.md](./TESTING_GUIDE.md)。

- **[统一待办清单](../changes/Todo.md)** - 运行时、测试、语言服务器、性能及待复核的问题。

---

## 快速开始

运行一个 Old8Lang 脚本（语法与 API 示例见 [`examples/`](./examples/)，总目录为
[`examples/examples.old8`](./examples/examples.old8)）：

```bash
dotnet run --project apps/Old8Lang.App -- -f Docs/examples/examples.old8
python3 tools/run_examples.py   # 一键以 -f/-vm/-il 三模式运行全部官方示例
```

其余示例按主题拆分在 `Docs/examples/` 下（语言基础、函数与类、进阶语法、预编译指令、
全局 API、集合实例方法、值 API、标准库、扩展库、测试静态类），均可用 `-f` 运行，
三模式兼容矩阵见 `Docs/examples/examples.old8` 与 `tools/run_examples.py`。

更多命令请参考 [CLI 指南](./CLI_GUIDE.md)。
