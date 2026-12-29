---
name: old8lang-dev
description: Old8Lang 仓库的改代码流程。新增或修改语言语法、AST 节点、解析器、解释/IL/VM 后端行为，重生成 Visitor 接口，运行 .old8 测试与 xUnit，或判断代码该放进哪个程序集时使用。包含先写契约用例再逐级实现的顺序（语法→解释→IL→VM）、测试文件约定、changes 测试报告与程序集边界。
---

# Old8Lang 开发流程

这是本仓库改代码时的执行清单。**权威说明在 `AGENTS.md` 与 `Docs/`**；本技能只固化顺序、命令和检查点，两者冲突时以 `AGENTS.md` / `Docs/` 为准。

## 0. 先给任务分类与定级（何时跑什么）

先确定任务类型和改动级别，**按级别只跑对应命令**，不要把小功能当大改动反复跑全量七项目默认档：

| 级别 / 任务 | 走哪条路 | 必跑验收命令 |
|------|----------|--------------|
| **L0 纯文档 / 配置** | 改完在回复里给测试结论，不建 change | `python3 tools/dev_check.py --tier fast` |
| **L1 小功能 / 局部修复** | 单点 Bug（§2）或小型 API/语法改动 | `python3 tools/dev_check.py --tier small --features <ID>` 或 `--tier small --project <项目> --filter <名>`（仅跑相关测试 + `Docs/examples` 全文本三模式运行） |
| **L2 中等改动 / 跨后端新特性** | 新增完整语法（§1）、改模块装配/作用域派生（§3） | `python3 tools/dev_check.py`（布局 + 零警告编译 + Architecture + 受影响契约 + `Docs/examples` 三模式运行） |
| **L3 大改动 / 公共基础设施 / 合入前** | 改 Core/Runtime 公共层、跨多模块重构、合入验收 | `python3 tools/dev_check.py --tier full`（七项目默认档 + `Docs/examples` 三模式运行） |
| **L4 夜间 / 性能 / 三平台 / 发版** | 扩展矩阵、性能/30m 长稳、Tag 发布 | 交给 GitHub Actions（`contract-nightly.yml`、`performance-regression.yml`、`cloud-acceptance.yml`、`release.yml`） |

动手前按 `AGENTS.md` 末尾的索引定位到**具体文档的具体章节**再读，不要通读整个 `Docs/`。

## 1. 新增/修改语法：先写用例，再逐级实现

无论用户提出什么需求，新增语法和 API 时都必须遵循语法简洁和易用性原则：优先复用现有表达方式，保持命名与调用形式一致，避免不必要的关键字、符号和重复入口。设计与评审时先检查日常代码是否直观、易读、易写，再进入实现与验证。

顺序固定，**前一步不过不进下一步**。权威流程见 `Docs/DEVELOPMENT_WORKFLOW.md §1`，用例写法见 `Docs/TESTING_GUIDE.md §4`。

### 1.1 登记特性，写契约用例

1. 在 `tests/Catalog/syntax-catalog.json`（API 用 `api-catalog.json`）增加条目和适用维度，运行
   `python3 tests/Tools/scenario_coverage.py --register-dimensions`。
2. 在 `tests/Old8Lang.Tests.Conformance/Language/`（或 `Api/`）用 `Contract` 写用例，每个适用维度至少一条：

```csharp
Contract.Ok("SYN-OP-013-N1", "SYN-OP-013:normal", """
    count <- 1
    PrintLine(nameof(count))
    """, "count").Staged(),

Contract.Error("SYN-OP-013-E1", "SYN-OP-013:negative_syntax", """
    x <- 1
    PrintLine(nameof(x + 1))
    """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse).Staged()
```

- 预期写正确行为，不照抄某一端的输出。三端不一致时按 `Docs/TESTING_GUIDE.md §4.3` 裁定，定不下来就问维护者。
- 负例必须有错误码和行号。默认执行解释、IL、VM、字节码往返四种方式，关闭往返须写理由。
- 不要在测试里自行创建 `LangInterpreter`、`VirtualMachine` 或调用 `Compiler.Compile`，布局门禁会拒绝。
- `.Staged()` 只在开发期使用，全部通过后去掉。

### 1.2 定义 AST 节点

- 表达式继承 `LangExpression`，语句继承 `OldStatement`（均在 `Old8Lang.Syntax/AST/`）。
- 构造函数接受 `SourcePosition position`，基类已实现 `IOldLangTree.Position`。
- 实现 `Accept<TResult>(IVisitor<TResult> visitor)`。
- 重写 `ToString()`，便于调试输出。
- 新节点放 `Old8Lang.Syntax/AST/Expressions/` 或 `Statements/`；**尚未迁出的运行时值节点**仍在 `Old8Lang.Runtime/AST/`，动手前对照 §3 的程序集表。

### 1.3 重新生成 Visitor

两处都要补，生成的文件**不要手改**：

1. 手写基础接口 `Old8Lang.Syntax/AST/IVisitor.cs`（每个节点一个 `VisitXxx`）。
2. 运行代码生成器，更新 `Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs`：

```bash
cd Old8Lang.CodeGen
dotnet run -- --preview    # 先看会生成什么
dotnet run                 # 确认后写入
```

需要把节点类标记为 `partial` 时用 `dotnet run make-partial`（可加 `--dry-run`）；需要 Visitor 实现骨架时用 `dotnet run generate-stubs`，运行前先看 diff。

### 1.4 实现解析

先按 `Docs/DEVELOPMENT_WORKFLOW.md §4.2` 登记关键字，再在 `Old8Lang.Syntax/LangParser/Parsers/` 加入解析逻辑（`ExpressionParser`、`StatementParser`、`PrimaryParser` 等），并同步 `Docs/Old8Lang.ebnf` 与 `Docs/Old8Lang_Grammar.md`。

### 1.5 依次实现解释 → IL → VM

每完成一级就运行该特性的契约用例，失败报告会指出停在哪一级，后面各级标为 Blocked：

```bash
python3 tools/dev_check.py --tier small --features SYN-OP-013 --no-examples  # 迭代期最快反馈
python3 tools/dev_check.py --tier small --features SYN-OP-013                # 特性完成后：相关契约 + Docs/examples 三模式运行
```

- IL 模式建议写全类型注解：赋给变量的 lambda 须标注形参类型；其余位置可省略，省略后走动态分派，性能较低。
- 某模式确实不支持时，先查 `Docs/MODE_SUPPORT.md` 的「支持矩阵 / 已知限制」，不要凭记忆判断。
- 临时复现可写到忽略目录 `tests/artifacts/scratch/`，用 CLI 的 `-s`、`-f`、`-il`、`-vm` 运行；它不能代替契约用例，`-s` 通过也只说明能解析。

### 1.6 收尾

- 去掉 `.Staged()`；解析细节补到 Parser 项目，后端机制补到 Backends 项目。
- 三模式支持有差异时，更新 `Docs/MODE_SUPPORT.md`（该表是唯一权威，逐行实测）。
- `Docs/CHANGELOG.md` **只写语法/API 变化**，一两句话说明使用者看到的变化；不写实现细节、测试数量、文件路径。
- 按 §0 的任务级别收尾：小功能跑 `python3 tools/dev_check.py --tier small --features <ID>`（相关契约 + `Docs/examples` 三模式运行）；跨后端新特性跑 `python3 tools/dev_check.py`；大改动或涉及公共运行时跑 `python3 tools/dev_check.py --tier full`。断言耗时/分配的用例按 §5 分档。

## 2. 修单后端 bug / 改后端行为

1. **先复现**：用 `Contract` 写一条断言正确行为的用例，确认在哪一模式失败；哪个结果正确按 `Docs/TESTING_GUIDE.md §4.3` 裁定。
2. **只改相关后端**：`Old8Lang.Interpreter`、`Old8Lang.Compiler`、`Old8Lang.VirtualMachine` 互不引用，不要跨后端直接 `new` 另一种 Visitor。
3. 需要跨层能力时只用 Runtime 契约：`RuntimeVisitors`、`ILangInterpreter`、`IVirtualMachine`、`IBytecodeCompiler`。
4. **补回归测试**：保留第 1 步的契约用例；后端内部机制另在 Backends 补一条。用例原先登记了 `KnownDefect` 的，修复后移除它和 `known-defects.json` 中的条目。
5. 测试中发现与本次无关的问题，记到 `changes/Todo.md`，**不要顺手改**；不再使用的测试文件及时删除。

## 3. 程序集归属

| 内容 | 程序集 |
|------|--------|
| 语法节点、`IVisitor`、解析器 | `Old8Lang.Syntax`（只引用 Core） |
| 运行时值、内置函数、模块/类型系统、字节码格式、共享契约 | `Old8Lang.Runtime` |
| 解释执行与调试器 | `Old8Lang.Interpreter` |
| IL 生成、编译驱动、IL 验证、异步状态机 | `Old8Lang.Compiler` |
| 字节码生成、VM 引擎、VM 调试/分析 | `Old8Lang.VirtualMachine` |
| 组合根、模块目录 | `Old8Lang.Hosting` |
| 官方模块的具体类型绑定 | `Old8Lang.Modules.Official` |

- 依赖方向只能自上而下：`App/Hosting → 后端 → Runtime → Syntax → Core`；Runtime 不引用后端，三个后端互不引用。
- 官方模块只由组合根注册（`OfficialModules.RegisterAll(builder)`）；执行代码不得调用会改进程默认目录的 `RegisterAll()`。
- 新建 `VariateManager`、捕获闭包或克隆生成器时必须传宿主的 `StandardLibraryCatalog`；没有宿主上下文用 `StandardLibraryCatalog.Empty`。
- 细节与约束：`Docs/DEVELOPMENT_WORKFLOW.md §4.1`，以及本技能的 `references/assembly-map.md`。

改了模块装配或作用域派生后必须跑：

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"
```

## 4. `.old8` 测试文件约定

- 扩展名 `.old8`；注释用 `//`，**不是 `#`**；用 `PrintLine` 打印结果。
- 期望失败的用例：**文件最后一行**写 `error`（大小写不敏感），测试脚本据此把非零退出码视为通过。
- 落点约定：
  - 单行/单模块语法与 API 用例：直接写 C# 原始字符串字面量（Conformance / Parser），无需落 `.old8` 文件；
  - 多文件模块 / 相对导入 / 资源读取等正式跨模式契约：`tests/TestFiles/Conformance/<领域>/` 并登记同目录 `manifest.json`；
  - `tests/TestFiles/Parser/Syntax/`：历史差分金标准冻结语料，仅在需扩充基准时成套更新；
  - 开发期临时复现：`tests/artifacts/scratch/`（不入库）；
  - 后端专属夹具：`tests/TestFiles/Backends/Fixtures/<Backend>/`（仅被 C# 引用的必要夹具）。
- **禁止**再向 `tests/TestFiles/Backends/{Interpreter,Compiler,VirtualMachine}/` 散放孤立 `.old8`。
- `tests/TestFiles/Conformance/` 的入口、期望 stdout / 错误阶段与行号、依赖资源全部登记在同目录 `manifest.json`；
  未登记为入口的 `.old8` 只作资源，不会被单独执行。改该目录时必须同步 manifest。
- 旧的 `TestFiles/SyntaxTests` 等四模式目录与 `run_*_tests.sh` runner 已退役，新用例不要再放进去。

## 5. 测试命令与分档

```bash
# L1 小功能 / 局部修复：相关测试 + Docs/examples 全文本三模式运行
python3 tools/dev_check.py --tier small --features SYN-OP-013
python3 tools/dev_check.py --tier small --project Backends --filter TestName

# 单独运行 Docs/examples 全文本三模式冒烟（-f / -vm / -il）
python3 tools/run_examples.py

# L2 中等改动 / 跨后端新特性（标准档）
python3 tools/dev_check.py

# L3 大改动 / 合入前完整门禁（七项目默认档 + Docs/examples 三模式运行）
python3 tools/dev_check.py --tier full
# 等价直接调用七项目默认档（自动排除 Performance/EnvironmentRequired，包含 PerformanceSmoke）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr

# 性能档
python3 tests/Tools/run_tests.py --profile performance --gate strict

# 单项目 + 按名称筛选（定位用）
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~TestName"
```

- 断言墙钟耗时、GC/内存，或用 `Sleep` 同步线程的用例：`[Trait("Category", "Performance")]`。
- 关键场景的粗阈值用例（阈值放到实测值 5~10 倍）：`[Trait("Category", "PerformanceSmoke")]`，随默认档运行。
- **坑**：`--filter` 与 runsettings 的 `TestCaseFilter` 是 **AND** 关系。默认档下筛性能用例会「匹配不到任何测试」而不是报错；要跑性能档就显式 `--profile performance`，不要叠 `--filter`。

## 6. 测试报告

- 长期任务（跨会话/多阶段/需先定方案）先建 `changes/<YYYY-MM-DD>-<简述>/`，按需写 `spec.md` → `design.md` → `plan.md` → `task.md` → `test.md`。
- 测试报告**一律**写进该 change 的 `test.md`（命令、结果、失败项、结论），不要往 `Reports/` 新建报告。
- 一次性小改动不建 change，在当次回复里给出测试结论即可。
- 废弃的 change 整体**移动**到仓库根 `archive/`，不删除。

## 7. 常见坑

- 新增 AST 节点后只改了手写接口、忘了重跑 CodeGen，或反过来手改生成文件。
- 只跑 `-s` 就宣称语法可用。
- 照抄某一端的输出当预期，或用 `KnownDefect` 跳过没查清原因的失败。
- 仿照 `CandidateExtensionsCrossModeTests` 等存量文件自行创建后端；它们在只减不增的清单里，不是范例。
- `.old8` 测试文件放错用途目录（Parser/Backends/Conformance），不会被对应入口执行。
- 期望失败的用例把 `error` 写在文件中间或加了其它行。
- IL 模式少了类型注解，把「编译失败」当成语法 bug。
- 跨后端直接调用另一种 Visitor/后端类型，破坏程序集边界。
- 把与本任务无关的修复顺手塞进同一个改动。

## 8. 收尾

逐条过 `references/checklists.md`。按任务级别完成对应命令：
- **L0**：`python3 tools/dev_check.py --tier fast`；
- **L1（小功能/局部修复）**：`python3 tools/dev_check.py --tier small --features <ID>`（或 `--project ... --filter ...`），确认相关测试与 `Docs/examples` 全文本三模式运行全部通过；
- **L2（中等改动）**：`python3 tools/dev_check.py` 通过（含 Architecture、受影响契约、`Docs/examples`）；
- **L3（大改动/公共层）**：`python3 tools/dev_check.py --tier full` 通过；
以及文档与 CHANGELOG 已同步、长期任务的测试报告已落到 change 的 `test.md`。
