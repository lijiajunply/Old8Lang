# Old8Lang 文档中心

欢迎查阅 Old8Lang 文档！Old8Lang 是一门用 C#（.NET 10.0）实现的**动态类型**编程语言，
支持解释模式（`-f`）、IL 模式（`-il`）和虚拟机模式（`-vm`）三种执行模式。

本文件是 `Docs/` 下全部文档的索引。

## 📚 文档目录

### 🚀 入门指南

- **[语言特性 (LANGUAGE_FEATURES.md)](./LANGUAGE_FEATURES.md)**
  - 模式匹配、高级控制流、并发模型、运算符重载、高级类型系统、互操作性。
- **[CLI 指南 (CLI_GUIDE.md)](./CLI_GUIDE.md)**
  - 三种模式的运行与编译命令、性能监控、包管理（`pack`/`unpack`/`sign`/`verify`/`cert`/`publish`）、调试命令。
- **[常见问题 (FAQ.md)](./FAQ.md)**
  - 语法、类型系统、错误处理、并发、互操作、开发工具的常见疑问。

### 📖 参考手册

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

- [方案一 · 管道退役、链式 API 与第一阶段开发体验](../changes/2026-12-16-管道退役与第一阶段开发体验/spec.md)（规划中，含逐项迁移表和退役条件）。
- [方案二 · 第二至第四阶段语言演进](../changes/2026-12-16-第二至第四阶段语言演进/spec.md)（规划中，含业务建模、静态检查、IDE 和高级语言能力）。

- **[Old8Lang.Ide 编辑与项目运行增强](../changes/2026-12-14-IDE编辑与项目运行增强/plan.md)** - 文件分流、补全与悬浮、断点、项目脚本、项目配置与 .env 表单（P0–P5 已实现，验收记录见 [test.md](../changes/2026-12-14-IDE编辑与项目运行增强/test.md)；使用与限制见 [DEVELOPER_TOOLS](./DEVELOPER_TOOLS.md#old8langide-桌面编辑器)）。
- **[Avalonia Old8Lang IDE 方案](../changes/2026-12-12-Avalonia-IDE方案/plan.md)** - 单文件与项目、实时 AST、VM/IL 构建分析、现有 VS Code 功能对齐；[需求与验收矩阵](../changes/2026-12-12-Avalonia-IDE方案/spec.md)、[设计](../changes/2026-12-12-Avalonia-IDE方案/design.md)、[任务](../changes/2026-12-12-Avalonia-IDE方案/task.md)、[验证](../changes/2026-12-12-Avalonia-IDE方案/test.md)（仅规划，未实施）。

- **[Todo 分阶段治理方案](../changes/2026-12-12-Todo分阶段治理方案/spec.md)** - 267 条待办的复检、分阶段修复与验收入口。

- **[测试体系重构方案](../archive/2026-12-08-测试体系重构方案/spec.md)** - Conformance 三模式契约、共享文件契约与 CI 门禁；R4 复验结果见 [test.md](../archive/2026-12-08-测试体系重构方案/test.md)。

- **[统一待办清单](../changes/Todo.md)** - 运行时、测试、语言服务器、性能及待复核的问题。

---

## 快速开始

运行一个 Old8Lang 脚本（示例见 [`examples/`](./examples/)）：

```bash
dotnet run --project apps/Old8Lang.App -- -f Docs/examples/interpretation_mode_example.old8
```

另外两种模式：

```bash
dotnet run --project apps/Old8Lang.App -- -il Docs/examples/compilation_mode_example.old8
dotnet run --project apps/Old8Lang.App -- -vm Docs/examples/vm_mode_example.old8
```

更多命令请参考 [CLI 指南](./CLI_GUIDE.md)。
