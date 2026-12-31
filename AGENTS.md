# Old8Lang 代理开发指南

本文件是代理（AI）的入口索引：只放必须知道的要点与硬规则，细节一律在 `Docs/`。
动手前按需打开对应文档章节，不凭记忆，也不通读整个 `Docs/`；查不到就直说查不到。
所有开发统一在主工作树 `master` 分支进行，不新建分支或工作树（用户另有约定除外）。

## 项目概述

Old8Lang 是用 C#（.NET 10.0）实现的**动态类型**编程语言，支持三种执行模式：

- **解释模式**（`-f`）：逐条执行 AST，启动最快，动态特性最全（泛型、运算符重载、Python 互操作）。
- **IL 模式**（`-il`，`-c` 为别名）：转译为 C# 14 再经 Roslyn 编译执行，性能最高。**建议写全类型注解**：赋给变量的 lambda 须标注形参类型，其余可省略（省略走动态分派，性能较低）；不支持动态脚本 `extern`。
- **虚拟机模式**（`-vm`）：编译为自定义字节码由 VM 执行，支持序列化、跨平台分发与调试（实验性）。

## 常用命令

```bash
dotnet build Old8Lang.slnx                                  # 构建
python3 tools/dev_check.py --tier fast | small | standard | full   # 分级自检（见下表）
python3 tools/dev_check.py --install-hooks                  # 启用版本化 Git Hooks（.githooks）
python3 tools/run_examples.py                               # Docs/examples 全文本三模式运行
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr  # 七项目默认档
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj                # 单项目诊断
dotnet run --project apps/Old8Lang.App -- -f|-il|-vm|-s <file.old8>                 # 运行/语法检查
```

### AI 分级验证矩阵（何时跑什么）

| 级别 | 适用任务 | 必跑命令 | 说明 |
|------|----------|----------|------|
| **L0 文档/配置** | 纯文档、注释、非代码配置 | `python3 tools/dev_check.py --tier fast` | 布局 + 文档门禁，~2s |
| **L1 小功能/局部修复** | 单点 Bug、小 API/小语法、单后端微调 | `python3 tools/dev_check.py --tier small --features <ID>` 或 `--tier small --project <项目> --filter <名>` | 布局 + 零警告编译 + CodeGen `--check` + **仅相关测试** + `Docs/examples` 三模式运行 |
| **L2 中等改动** | 跨三后端新特性、模块装配/作用域派生、新增 AST 节点 | `python3 tools/dev_check.py`（默认 `--tier standard`） | 布局 + 零警告编译 + CodeGen `--check` + Architecture + 受影响契约 + `Docs/examples` 三模式运行 |
| **L3 大改动/合入验收** | 改 Core/Runtime 公共基础设施、大规模重构、合入主线 | `python3 tools/dev_check.py --tier full` | 七项目默认档（Release / `--gate pr`，含 CodeGen `--check`）+ `Docs/examples` 三模式运行 |
| **L4 夜间/专项/发版** | 扩展矩阵、性能/长稳、三平台专项、Tag 发布 | 交给 GitHub Actions（[TESTING_GUIDE §3](Docs/TESTING_GUIDE.md#3-清单已知缺陷与门禁)） | 本地不要求 AI 手跑 |

完整 CLI 参数与包管理命令见 [Docs/CLI_GUIDE.md](Docs/CLI_GUIDE.md)。

## 必须遵守的硬规则

> 已机器化的规则由编译期 Analyzer、`.editorconfig`、`dev_check.py` / `check_layout.py` / `run_tests.py` 硬拦截，不再靠人工记忆。

1. **新增语法先写契约用例，逐级测试**：语法 → 解释 → IL → 虚拟机，前一级不过不进下一级（[DEVELOPMENT_WORKFLOW §1](Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)）。
2. **测试落点与 `.old8` 语料**：单行单模块用例写 C# 原始字符串（Conformance / Parser）；临时复现放 `tests/artifacts/scratch/`；多文件正式契约放 `tests/TestFiles/Conformance/` 并登记 `manifest.json`；`tests/TestFiles/Parser/Syntax/` 仅作历史金标准；禁止向 `tests/TestFiles/Backends/` 散放孤立 `.old8`，旧四模式目录与 runner 已退役。布局由 `R-LAYOUT-*` 把门（[TESTING_GUIDE §1–§2](Docs/TESTING_GUIDE.md#1-七个测试项目)）。
3. **`.old8` 写法**：注释用 `//` 不用 `#`；用 `PrintLine` 输出；期望失败在文件**最后一行**写 `error`。
4. **测试报告**：写入 `changes/<日期>-<简述>/test.md`，不再写 `Reports/`；一次性小改动在回复中给结论。
5. **性能/并发用例**标 `[Trait("Category", "Performance")]`（仅性能档运行）；粗阈值用例标 `PerformanceSmoke`（随默认档运行）。见 [TESTING_GUIDE](Docs/TESTING_GUIDE.md#11-性能并发用例分档)。
6. **无关问题**记入 `changes/Todo.md`，不顺手改；退役测试文件及时删除。
7. **新增代码先定程序集**：语法/解析器进 `Old8Lang.Syntax`，运行时值与共享契约进 `Old8Lang.Runtime`，执行能力进各自后端；Runtime 不引用后端，后端互不引用；官方模块只由组合根注册。**`O8A002` 编译期禁止非组合根修改进程默认标准库目录**。改模块装配或作用域派生后跑 Architecture 测试。见 [DEVELOPMENT_WORKFLOW §4.1](Docs/DEVELOPMENT_WORKFLOW.md#41-程序集边界与宿主模块迁移后)。
8. **长期开发留痕**：先在 `changes/<日期>-<简述>/` 按 `spec → design → plan → task → test` 建文件；废弃 change 整体移到 `archive/`，不删除。
9. **先查索引再读文档**：语法、API、模式支持、测试流程、程序集归属一律按下文索引定位章节，不凭记忆。
10. **方案与说明分离**：任务方案、阶段计划、进度只留在 change 文件夹，禁止写进 `AGENTS.md` 等说明文件。
11. **语法与 API 简洁易用**：优先复用现有表达，保持命名与调用一致，避免多余关键字、符号和重复入口。
12. **C# 14 规范与文件规模**：按根 `.editorconfig` 与 `.agents/skills/modern-csharp/SKILL.md` 执行（文件级命名空间、集合表达式 `[]`、`is null`/`is not null`、`field`、主构造函数等）；零新增构建警告；新增 `.cs` 文件 ≤ **600 行**（`R-LAYOUT-09`）；测试禁止 `Skip`（`xUnit1004=error`）、禁止私自 `Console.SetOut/SetError`（`R-LAYOUT-06`）与弱断言（`R-LAYOUT-08`）；**`O8A003` 禁止静默空 `catch`**。
13. **按级别自检**：每次改动后运行 `python3 tools/dev_check.py --tier <fast|small|standard|full>`；`small`/`standard` 构建后自动执行 **CodeGen `--check`**（防 `Generated/` 漂移），改动 AST 节点后重跑生成器。
14. **语法关键字正式登记**：新增/修改语法词必须进入统一词法定义与 Token 分类；**`O8A001` 编译期禁止 Parser 用字符串常量比较 `LangToken.Value` 分派关键字**（`"_"` 弃元与 `throw CreateSyntaxError` 诊断拒绝路径除外）。上下文关键字、`record`/`required`、`init` 等规则统一见 [DEVELOPMENT_WORKFLOW §4.2](Docs/DEVELOPMENT_WORKFLOW.md#42-关键字登记与识别规范)。

## CHANGELOG 规则

**`Docs/CHANGELOG.md` 只记录「语法」与「API」两类变更，且只做精简介绍。**

- **要写**：语法新增/改动（关键字、运算符、语句形式）、API 新增/改动（全局函数、实例方法、标准库方法、CLI 参数、配置格式）、跨模式行为差异。按版本或日期分节，每节分 `**语法**` / `**API**` 两组，一两句说清使用者看到的变化。
- **不要写**：实现细节与重构、测试数量与用例清单、文档整理、性能数据、文件路径级说明。
- 结构由 `R-DOCS-03` 校验：新版本节只允许 `**语法**` / `**API**` 分组标题且每节至少有一个合法分组；正文不贴多行围栏代码块。

## 长期开发：changes 目录

跨会话/多阶段或需先定方案时，在 `changes/<日期>-<简述>/` 建文件：`spec.md`（需求与验收）、`design.md`（方案取舍）、`plan.md`（阶段与回滚点）、`task.md`（清单进度）、`test.md`（测试报告）。全局待办只在 `changes/Todo.md`；任务的产物与报告都在 change 内；完成已久或被取代的整个文件夹移到仓库根 `archive/<原名>/`，不删除。

## 文档索引与按需阅读

| 你要做的事 | 读哪里 |
|---|---|
| 环境搭建、三模式运行、包管理入门 | [GETTING_STARTED](Docs/GETTING_STARTED.md) |
| 加/改语法、AST 节点、程序集边界、关键字登记 | [DEVELOPMENT_WORKFLOW §1–§4](Docs/DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程) |
| 跑测试、用例分档、`.old8` 放哪、三模式裁定 | [TESTING_GUIDE §1–§4](Docs/TESTING_GUIDE.md#1-七个测试项目) |
| 某语法在三模式是否支持 | [MODE_SUPPORT](Docs/MODE_SUPPORT.md#支持矩阵)、[已知限制](Docs/MODE_SUPPORT.md#已知限制)（唯一权威） |
| 函数/方法签名 | [API_REFERENCE](Docs/API_REFERENCE.md)（唯一出处） |
| 三模式 API 实现机制对比 | [API_Mode_Comparison](Docs/API_Mode_Comparison.md) |
| 常见问题与误区 | [FAQ](Docs/FAQ.md) |
| 模块划分、Visitor、39 项目分层清单 | [ARCHITECTURE §2](Docs/ARCHITECTURE.md#2-模块架构)、[§4](Docs/ARCHITECTURE.md#4-visitor-模式详解) |
| 性能优化与基准 | [PERFORMANCE_GUIDE](Docs/PERFORMANCE_GUIDE.md) |
| 环境变量、`o8package.json` | [ENVIRONMENT_GUIDE](Docs/ENVIRONMENT_GUIDE.md) |
| LSP、桌面 IDE、调试器、性能分析器 | [DEVELOPER_TOOLS](Docs/DEVELOPER_TOOLS.md) |
| CLI 参数、包管理 | [CLI_GUIDE](Docs/CLI_GUIDE.md) |
| 浏览器 Playground | [PLAYGROUND](Docs/PLAYGROUND.md) |
| extern、包开发、扩展点 | [ADVANCED_TOPICS](Docs/ADVANCED_TOPICS.md) |
| 语法、EBNF、特性清单、变更史 | [语法](Docs/Old8Lang_Grammar.md) · [EBNF](Docs/Old8Lang.ebnf) · [LANGUAGE_FEATURES](Docs/LANGUAGE_FEATURES.md) · [CHANGELOG](Docs/CHANGELOG.md) |
| 待办与开发方案索引 | [changes/Todo.md](changes/Todo.md) |
| 全部文档地图 | [Docs/README.md](Docs/README.md) |
