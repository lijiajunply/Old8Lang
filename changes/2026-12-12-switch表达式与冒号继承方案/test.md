# 验证计划与记录

## 1. 历史记录

2026-12-12：仅新增方案和 AGENTS.md 入口索引。已静态核对相关文档、解析器、ClassSyntax、模板工厂缓存与 LSP 符号读取点。

## 2. 2026-12-13 实施与验收实测记录

### 2.1 P1：switch 表达式

| 阶段 | 命令 | 结果 |
|---|---|---|
| Parser 单元测试 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~SwitchExpressionParserTests"` | 通过（10/10） |
| 语法检查 `-s` | `dotnet run --project apps/Old8Lang.App --no-build -- -s tests/TestFiles/Parser/Syntax/switch_expression.old8` | 通过（exit 0） |
| 解释模式 `-f` | `dotnet run --project apps/Old8Lang.App --no-build -- -f tests/TestFiles/Backends/Interpreter/switch_expression.old8` | 通过（输出 `zero,small,int:50,big` / `true,true,true` / `t:20,eval=1,side=20` / `adult:Alice|head=10,rest=2|sum=7` / `paren-ok` / `stmt=two`） |
| IL 模式 `-il` | `dotnet run --project apps/Old8Lang.App --no-build -- -il tests/TestFiles/Backends/Compiler/switch_expression.old8` | 通过（与解释模式输出逐字一致） |
| VM 模式 `-vm` | `dotnet run --project apps/Old8Lang.App --no-build -- -vm tests/TestFiles/Backends/VirtualMachine/switch_expression.old8` | 通过（与解释/IL 模式输出逐字一致） |
| Conformance 契约 | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~SwitchExpressionConformanceTests"` | 通过（6/6，覆盖三端 + Catalog 校验） |

实施过程中发现并修复：换行后独立书写的括号 switch/match 表达式语句 `(switch ...)` 曾被 `ExpressionParser` 误识别为上一行表达式的链式调用；已增加换行前瞻保护，避免与上一行粘连。

### 2.2 P2：冒号继承列表

| 阶段 | 命令 | 结果 |
|---|---|---|
| Parser 单元测试 | `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj --filter "FullyQualifiedName~ColonInheritanceParserTests"` | 通过（14/14） |
| Runtime 分类器单元测试 | `dotnet test tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj --filter "FullyQualifiedName~ClassInheritanceClassifierTests"` | 通过（6/6） |
| 语法检查 `-s` | `dotnet run --project apps/Old8Lang.App --no-build -- -s tests/TestFiles/Parser/Syntax/colon_inheritance.old8` | 通过（exit 0） |
| 解释模式 `-f` | `dotnet run --project apps/Old8Lang.App --no-build -- -f tests/TestFiles/Backends/Interpreter/colon_inheritance.old8` | 通过（exit 0） |
| IL 模式 `-il` | `dotnet run --project apps/Old8Lang.App --no-build -- -il tests/TestFiles/Backends/Compiler/colon_inheritance.old8` | 通过（与解释模式输出逐字一致） |
| VM 模式 `-vm` | `dotnet run --project apps/Old8Lang.App --no-build -- -vm tests/TestFiles/Backends/VirtualMachine/colon_inheritance.old8` | 通过（与解释/IL 模式输出逐字一致，无类型检查警告） |
| Conformance 契约（含泛型/嵌套/导入/错误/VM字节码往返） | `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~ColonInheritanceConformanceTests"` | 通过（11/11） |
| 多宿主共享 AST 上下文隔离 | `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~ColonInheritanceContextIsolationTests"` | 通过（1/1） |

与本任务无关的遗留问题已按硬规则 6 记入 `changes/Todo.md`：VM 模式下跨模块导入类后在子类方法体内调用 `super.<method>()` 运行期报 `CLASS_NOT_FOUND_ERROR`（新旧继承语法表现一致）。

### 2.3 P3：工具、文档与最终门禁

| 检查项 | 命令 | 结果 |
|---|---|---|
| LSP 回归测试 | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --filter "FullyQualifiedName~ColonInheritanceAndSwitchLspTests"` | 通过（1/1） |
| VS Code 扩展与 TextMate 语法测试 | `node vscode-old8lang/test/run-tests.js` | 通过（4/4） |
| 解决方案全量构建 | `dotnet build Old8Lang.slnx -v minimal` | 通过（0 警告，0 错误） |
| 架构与程序集边界测试 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 通过（74/74） |
| 七项目默认档 Release PR 门禁 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | **通过**（`runId: 20261213T125632Z-a41e61c4`；Parser 994/994、Conformance 1026/1026、Runtime 218/218、Backends 2450/2452(2 skipped)、Libraries 144/144、LanguageServer 563/563、Integration 155/155，0 失败） |

## 3. 结论

P1（switch 表达式）、P2（冒号继承列表）与 P3（LSP/VS Code/正式文档/语法清单/CHANGELOG）全部实现并通过四级验证及七项目 Release PR 门禁，满足验收标准。
