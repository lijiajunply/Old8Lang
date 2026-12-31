# Old8Lang 开发流程指南

本文说明在 Old8Lang 上做开发时的流程与约定：新增功能/语法怎么推进、AST 节点和错误处理要守哪些规范、出了问题怎么查。
架构原理本身不在这里，见 [ARCHITECTURE.md](./ARCHITECTURE.md)。

相关文档：

- 测试怎么跑、测试文件怎么写：[TESTING_GUIDE.md](./TESTING_GUIDE.md)
- 三种执行模式的对比与选择：[ARCHITECTURE.md §1.3](./ARCHITECTURE.md#13-执行模式-execution-modes)、[CLI_GUIDE.md](./CLI_GUIDE.md)
- 代码规范与提交规范：见本文第 9、10 节

---

## 1. 新功能/新语法添加流程

Old8Lang 一个特性要同时落进三种执行模式。**先写契约用例，再逐级实现**，前一级没过不进下一级：

1. **登记特性，写契约用例**
   在 `tests/Catalog/syntax-catalog.json` 增加条目（API 用 `api-catalog.json`），声明适用的维度，再运行
   `python3 tests/Tools/scenario_coverage.py --register-dimensions`。然后在
   `tests/Old8Lang.Tests.Conformance/Language/`（或 `Api/`）用 `Contract` 写用例，每个维度至少一条：

   ```csharp
   public static IReadOnlyList<ConformanceCase> Cases { get; } =
   [
       Contract.Ok("SYN-OP-013-N1", "SYN-OP-013:normal", """
           count <- 1
           PrintLine(nameof(count))
           """, "count").Staged(),

       Contract.Error("SYN-OP-013-E1", "SYN-OP-013:negative_syntax", """
           x <- 1
           PrintLine(nameof(x + 1))
           """, code: "SYNTAX_ERROR", line: 2, stage: ExecutionStage.Parse).Staged()
   ];
   ```

   预期写**正确行为**，不照抄任何一端的现状；拿不准时按 [TESTING_GUIDE §4.3](./TESTING_GUIDE.md#43-三种模式结果不一致时的裁定规则) 裁定。
   `.Staged()` 按 语法 → 解释 → IL → VM → 字节码往返 推进，前一级失败时后面各级标为 Blocked。
   写法和完整示例见 [TESTING_GUIDE §4.1](./TESTING_GUIDE.md#41-contract契约用例的统一入口)。

2. **定义 AST 节点**
   在 `Old8Lang.Syntax/AST/Expressions/` 或 `Old8Lang.Syntax/AST/Statements/` 新建节点类并实现 `Accept()`，规范见第 2 节。
   （尚未迁出的运行时值节点仍在 `Old8Lang.Runtime/AST/` 下，改动前先看第 4.1 节的程序集对照表。）

3. **重新生成 Visitor 接口**
   访问接口分两处：基础契约 `IVisitor<TResult>` **手写**在 `Old8Lang.Syntax/AST/IVisitor.cs`（每个节点一个 `VisitXxx`），
   带运行时上下文的 `IRuntimeVisitor<TResult>` 由代码生成器输出到
   `Old8Lang.Runtime/AST/Visitor/Generated/IVisitor.generated.cs`。新增节点后两处都要补上，生成部分不要手改：

   ```bash
   cd Old8Lang.CodeGen
   dotnet run -- --preview      # 先预览要生成的内容
   dotnet run                   # 确认后正式生成
   ```

   同目录下还有 `make-partial`（把 AST 节点类标记为 `partial`）和 `generate-stubs`（生成解释器与字节码 Visitor 的实现骨架）两个命令；IL 后端使用转译器。

4. **实现解析**
   先按 §4.2 完成语法关键字登记及词法分类，再在 `Old8Lang.Syntax/LangParser/Parsers/` 里加入解析逻辑，
   同步更新 `Docs/Old8Lang.ebnf` 与 `Docs/Old8Lang_Grammar.md`。

5. **依次实现解释器、IL、虚拟机**
   每完成一级就运行该特性的契约用例，报告会指出停在哪一级：

   ```bash
   python3 tools/dev_check.py --tier small --features SYN-OP-013 --no-examples  # 迭代期快速验证
   python3 tools/dev_check.py --tier small --features SYN-OP-013                # 完成后：相关契约 + Docs/examples 三模式运行
   ```

   IL 的类型注解要求见 [MODE_SUPPORT](./MODE_SUPPORT.md#il-模式)。

6. **收尾**
   - 全部通过后去掉 `.Staged()`，此后每次回归都收集全部模式的结果。
   - 解析细节（AST 形状、位置）补到 Parser 项目，单个后端的机制补到 Backends 项目。
   - 在 `Combinatorial/Matrix/SyntaxSnippets.*.cs` 补一个最小片段，矩阵会把它放进各种语境（函数、闭包、循环、异步等）。
   - 更新 `MODE_SUPPORT`（新行须在 `tests/Catalog/mode-support-bindings.json` 绑定用例）与 CHANGELOG，按改动级别运行 `python3 tools/dev_check.py --tier <small|standard|full>`，记录测试报告。

> 临时复现可以写到 `tests/artifacts/scratch/`，用 CLI 的 `-s`、`-f`、`-il`、`-vm` 运行，但不能代替契约用例。
> 多文件契约放 `tests/TestFiles/Conformance/` 并登记 manifest；不再向 `TestFiles/Backends/` 散放孤立 `.old8`。
> 测试报告规则见 [TESTING_GUIDE §5](./TESTING_GUIDE.md#5-测试报告)。

---

## 2. AST 节点规范

新建 AST 节点时逐条对照（基类见 `Old8Lang.Syntax/AST/LangExpression.cs`、`Old8Lang.Syntax/AST/OldStatement.cs`）：

- **继承**：表达式继承 `LangExpression`，语句继承 `OldStatement`；两者都实现 `IOldLangTree`，带 `Position`（类型 `SourcePosition`）。
- **构造函数**：接受 `SourcePosition position`（基类默认参数为 `default`），便于报错定位。
- **实现 `Accept`**：`Accept<TResult>(IVisitor<TResult> visitor)` 是 Visitor 分发入口。
  `LangExpression`、`OldStatement` 和基础 `IVisitor` 位于 `Old8Lang.Syntax`。标量字面量直接调用
  Syntax 的 Visitor 方法；尚未迁出的 Runtime 节点暂通过 `IRuntimeVisitor` 分发，生成器负责生成这些节点的 `Accept`。
  执行与代码生成逻辑属于各后端 Visitor/转译器，节点基类不再提供 `Run`、`LoadIlValue` 或 `GenerateIl`。
- **重写 `ToString()`**，用于调试时打印。
- 新增节点后记得重新生成 `IVisitor`（见第 1 节第 3 步）。

Visitor 实现与接口的关系见 [ARCHITECTURE.md §4](./ARCHITECTURE.md#4-visitor-模式详解)。它们不在同一个程序集：
`InterpreterVisitor` 在 `Old8Lang.Interpreter/Visitors/`、`BytecodeVisitor` 在 `Old8Lang.VirtualMachine/Visitors/`；
IL 后端在 `Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler*.cs` 中把 AST 转译为 C# 14 后交由 Roslyn 编译。

---

## 3. 错误处理规范

- 使用 `Old8Lang.Error` 命名空间下的自定义异常（基类 `Old8Exception` 与 `SyntaxError` 在 `Old8Lang.Core/Error/`，
  其余按 `Common`、`Runtime`、`Syntax`、`IO`、`TypeSystem` 分目录放在 `Old8Lang.Runtime/Error/`）。不要直接抛 `Exception`。
- 异常必须携带位置信息，构造函数要能接受 `SourcePosition`，例如 `SyntaxError(SourcePosition position, string message)`。
- 优先选具体异常类型而非基类：语法错误用 `SyntaxError`，类型错误用 `TypeError` / `TypeInferenceError`，运行时错误用 `RuntimeError`，名称解析用 `NameError`，VM 不支持的特性用 `VmUnsupportedError`。

---

## 4. 解析器要点

- 词法：`LangTokenizer.TokenizeWithDirectives(code, preprocessorSymbols)` 返回 `(tokens, headerDirectives)`；
  Token 定义与词法实现在 `Old8Lang.Core/LangParser/LangToken.cs` / `LangTokenType.cs`。
- 语法：`new LangParser(tokens, headerDirectives, sourceCode, fileName)`，调用 `ParseProgram()` 得到 `BlockStatement`。
  两段衔接的实际样例见 `Old8Lang.Interpreter/LangInterpreter.cs`。
- 采用**递归下降**解析：主文件 `Old8Lang.Syntax/LangParser/LangParser.cs`，公共基类在 `Old8Lang.Syntax/LangParser/Core/ParserBase.cs`；
  每种语言结构在 `Old8Lang.Syntax/LangParser/Parsers/` 下有独立解析器
  （`ExpressionParser`、`StatementParser`、`PrimaryParser`、`FunctionParser`、`ClassParser`、`ExtensionParser`、`LinqParser`），
  其中只有 `StatementParser` 与 `PrimaryParser` 用 `partial class` 拆成了多个文件（`StatementParser.*`、`PrimaryParser.*`）。
- 改语法时，`Docs/Old8Lang.ebnf` 要同步改（见第 1 节第 4 步）。

### 4.1 程序集边界与宿主模块（迁移后）

代码该放哪：

| 内容 | 程序集 |
|------|--------|
| 语法节点、`IVisitor`、解析器 | `Old8Lang.Syntax`（只引用 Core） |
| 运行时值、内置函数、模块/类型系统、字节码格式、共享契约与执行状态 | `Old8Lang.Runtime` |
| 解释执行与调试器 | `Old8Lang.Interpreter` |
| C# 14 转译、Roslyn 编译驱动、缓存、持久化 PE+PDB、IL 验证与反汇编 | `Old8Lang.Compiler` |
| 字节码生成、VM 引擎、VM 调试/分析、模块加载 | `Old8Lang.VirtualMachine` |
| 浏览器独立模块目录和单文件 VM 执行 | `Old8Lang.Playground.Core` |
| 组合根、模块目录 | `Old8Lang.Hosting` |
| 官方模块的具体类型绑定 | `Old8Lang.Modules.Official` |

- Runtime 不得引用三个后端；后端之间不得互相引用。需要跨层能力时用 Runtime 的最小契约
  （`RuntimeVisitors`、`ILangInterpreter`、`IVirtualMachine`、`IBytecodeCompiler`），
  不要直接 `new` 另一种 Visitor/后端类型。
- 浏览器组合根例外仅限 `Old8Lang.Playground.Core`。为避免引入 Roslyn 和 GUI，它在独立的 `StandardLibraryCatalog` 中显式注册浏览器支持的模块，不引用 Hosting、Compiler 或 Modules.Official，不修改进程默认目录。
- 桌面官方模块只由组合根注册：`OfficialModules.RegisterAll(builder)`（宿主目录），不要在执行代码里
  调用会修改进程默认目录的 `RegisterAll()`。
- 执行实例只使用宿主传入的 `StandardLibraryCatalog`：新建 `VariateManager`、捕获闭包、克隆生成器时
  必须带上宿主目录；不要读取 `StandardLibraryRegistry`。没有宿主上下文的临时作用域使用
  `StandardLibraryCatalog.Empty`（失败关闭）。
- 改动模块装配或作用域派生后，运行：
  `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"`。
  边界约束由 `SyntaxParserBoundaryTests`、`BackendAssemblyBoundaryTests` 与
  `HostModuleIsolationTests` 固化。

---

### 4.2 关键字登记与识别规范

语言方案必须先逐词确定保留类别，再实现登记。保留关键字在所有标识符位置均不得当作普通名字，必须纳入 `KeywordType` 与专用 `LangTokenType`，由统一词法器识别，不能通过附带上下文身份保留普通名字用法。上下文关键字只在明确语法位置生效，其他位置按普通名字绑定。不得将新增语法词一律归为上下文关键字，也不得仅凭登记表存在就宣称语言设计完成。

Old8Lang 当前明确将 `record`、`required` 作为正式保留关键字。这一决定替代第二阶段早先对这两词的同名标识符兼容要求。新增保留词必须列出影响的声明/引用场景并提供明确诊断，不引入未经设计的自动降级或转义语法。`init` 的旧类初始化方法按构造协议保留，属性块内的初始化访问器按上下文识别，二者不能混淆。

类别选择以 Old8Lang 的语义及用户确认的产品规则为准。作为比较，[C# 词法规范 §6.4.4](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/lexical-structure#644-keywords) 将保留关键字与上下文关键字分开，其 `record`、`required` 属于上下文关键字，不能据此推导 Old8Lang 必须采用相同分类。语言规范也不规定具体实现必须采用哪一种枚举结构。

登记只确定词的身份。上下文词仍需定义触发产生式、名字绑定、消歧及错误边界，编辑器应按实际语法/绑定提供高亮、补全及重命名，不能把登记候选词在任意位置都当作有效关键字。

- 语法关键字必须先正式登记，再实现语法分派。现有保留关键字由 `Old8Lang.Core/LangParser/LangTokenType.cs` 中的 `KeywordType`、`LangTokenType` 及 `LangToken.cs` 中的统一词法映射定义，新增词必须维护对应关系。
- 上下文关键字同样必须进入统一词法登记，具有可供解析器判断的专用 Token 类型或统一关键字身份。需要保留普通标识符用法时，应由统一机制区分保留词与上下文词、提供按语境识别的接口。若现有机制不足，先补机制与测试，再接入语法。不得直接将所有上下文词改成全局保留词而破坏既有名字。
- Parser 应按 Token 类型或统一关键字身份分派。禁止通过 `Identifier + Value == "word"`、字符串模式匹配、字符串 switch、局部 HashSet、重复硬编码或包装同样比较的局部帮助方法识别语法关键字。关键字拼写到身份的映射仅维护在统一词法定义中。
- 区分语法词与普通名称。变量、成员、类型、模块、API 名称和协议约定名称按其既有名字绑定规则处理。若某个名字承担声明引导、语法修饰或访问器引导功能，则该语法用途必须登记。不能通过将关键字称为“普通名称”规避登记；也不得把非法拼写的诊断提示登记为关键字身份。仅用于拒绝错误拼写并提示正确写法的检查可在诊断层针对该拼写明确处理，不参与合法语法分派，类型名与同名标识符用途保持不变。
- 每个词应记录拼写、身份、保留或上下文类别、触发语境、大小写规则及同名标识符兼容规则。语法文档、编辑器关键字识别与补全应复用或同步该定义，避免重复维护不一致的词表。
- Token 枚举数值已有序列化兼容约束。新增身份不得移动已有值，涉及持久格式变化时必须提供版本处理与兼容证据。
- 验证必须覆盖词法身份、完整单词边界、字符串与注释不触发、上下文词的语法用法和同名变量/成员/函数用法、源码位置与错误恢复。随后遵循语法、解释、IL、VM 的测试顺序。代码审查需检查未登记语法词及 Parser 内手工字符串分派。

### 4.3 AI 治理与规则下沉原则

修复 AI 高频失误后，不要继续往 `AGENTS.md` 加散文补丁。按下面四级优先级把规则下沉为自动门禁；`AGENTS.md` 只保留索引与精简后的硬规则（`R-DOCS-04` 限制 180 行）：

1. **编译期**：Roslyn Analyzer（`Old8Lang.Analyzers` 的 `O8A*` 规则）或 `.editorconfig` 的 `CA*`/`IDE*` 规则；报错消息必须自带修法。
2. **仓库确定性门禁**：`tests/Tools/check_layout.py`（`R-LAYOUT-*`、`R-DOCS-*`）、`tests/Tools/contract_rules.py`、`dev_check.py`/`run_tests.py`（如 CodeGen `--check`）、`Architecture` 边界测试。
3. **行为契约**：`Conformance` 契约用例、性质测试或三模式差分测试。
4. **文档/技能**：只有确实无法机器化的条目才写入 `AGENTS.md` 或 `.agents/skills/`，且保持极简、单一真相源引用。

收尾时对照清单在 `.agents/skills/old8lang-dev/references/checklists.md` 的「F. 收尾」逐项确认。

## 5. 类型系统要点

- 解释模式：动态类型 + 运行时检查，类型注解可选。
- IL 模式：有注解处在编译时检查；赋给变量的 lambda 须标注形参类型；其余位置可省略，省略后走动态分派，性能较低。
- 泛型支持 `list<T>`、`array<T>`、`dict<K,V>` 等。
- 类型推断引擎能从上下文推断出很多类型，不必处处写注解；IL 模式推断不了的地方再补。

---

## 6. 调试

### 6.1 Old8Lang 代码

用 `PrintLine` 在 `.old8` 脚本里打印中间结果。

### 6.2 运行器

```bash
# 打开调试输出
dotnet run --project apps/Old8Lang.App -- -f test.old8 -d

# 指定日志级别
dotnet run --project apps/Old8Lang.App -- -f test.old8 --log-level debug
```

调试输出包含：词法分析得到的 Token 流、AST 结构、IL 生成步骤（编译模式）、变量作用域变化、类型推断决策。

C# 侧则直接用 IDE 调试器。

---

## 7. 排查 IL 模式的代码生成问题

IL 模式的问题往往出在生成出来的 IL 上，而不是源代码逻辑上。用 **ILSpy** 等工具反编译查看编译产物，对照生成的指令定位问题。

---

## 8. 性能

- 用 `Old8Lang.Benchmarks` 项目做基准测试：`dotnet run --project Old8Lang.Benchmarks --configuration Release`。
- 关注内存占用与执行时间；大数据量操作尤其要留意。
- 优化建议、既有优化技术栈与监控 API 见 [PERFORMANCE_GUIDE.md](./PERFORMANCE_GUIDE.md)。

---

## 9. 代码规范

### 9.1 C# 代码规范

**命名**：

```csharp
public class LangParser { }              // 类名 PascalCase
public void ParseExpression() { }        // 方法名 PascalCase
private int _currentIndex;               // 私有实例字段统一 _camelCase
public string FileName { get; set; }     // 属性 PascalCase
public const int MaxTokens = 1000;       // 常量 PascalCase
```

- 接口名以 `I` 开头（`IVisitor`、`ICommand`）
- 异常类以 `Exception` 或 `Error` 结尾

**风格**：即使只有一行语句也用大括号；用空行分隔逻辑块。

```csharp
if (condition)
{
    DoSomething();
}
```

**导入与类型系统**：

- `using` 按字母顺序排列，优先局部导入而非全局导入
- 项目启用 `Nullable` 与 `ImplicitUsings`，统一 `LangVersion=14`、.NET 10.0
- 命名空间使用文件级声明并与项目目录结构 1:1 对齐（`IDE0130`）
- 遵循根 `.editorconfig` 与 [modern-csharp 技能](../.agents/skills/modern-csharp/SKILL.md)：优先集合表达式 `[]`、
  `is null` / `is not null`、C# 14 `field`、主构造函数、`extension(...)` 扩展块；禁止静默空 `catch`
- 新增 `.cs` 文件不超过 600 行；每批改动后运行 `python3 tools/dev_check.py`

**XML 文档注释**：公共 API 必须写，注释用中文，说明参数、返回值与可能抛出的异常。

```csharp
/// <summary>
/// 解析表达式并返回 AST 节点
/// </summary>
/// <param name="tokens">Token 列表</param>
/// <returns>表达式 AST 节点</returns>
/// <exception cref="SyntaxError">当语法不正确时抛出</exception>
public Expression ParseExpression(List<LangToken> tokens)
{
    // ...
}
```

### 9.2 Old8Lang 代码规范

编写 `.old8` 文件时：

```old8
// 注释用 //，不是 #
// 赋值用 <-
value <- 10

// 类型标注紧跟变量名
name:string <- "Old8"

// 函数定义保持一致的格式
func add(a:int, b:int):int {
    return a + b
}
```

### 9.3 项目额外要求

- 公共 API 必须有完整的 XML 文档注释。
- 重要逻辑补行内注释。
- 新增 AST 节点遵循第 2 节的规范；新增错误类型遵循第 3 节的规范。

---

## 10. 提交规范

### Commit Message 格式

```
<type>(<scope>): <subject>

<body>

<footer>
```

**type 取值**：

| type | 含义 |
|------|------|
| `feat` | 新功能 |
| `fix` | Bug 修复 |
| `docs` | 文档更新 |
| `style` | 代码格式调整（不影响功能） |
| `refactor` | 重构（既不修 Bug 也不加功能） |
| `test` | 添加或修改测试 |
| `chore` | 构建工具或辅助工具的变动 |

**示例**：

```
feat(parser): 添加模式匹配语法支持

实现了 `switch` 表达式（原 `match` 入口已移除）的解析和 AST 节点定义，支持基本模式与通配符模式。

Closes #123
```

### 分支命名

- `feature/feature-name` — 新功能
- `fix/bug-description` — Bug 修复
- `docs/documentation-update` — 文档更新
- `refactor/component-name` — 重构

### 更新 CHANGELOG

CHANGELOG 的收录范围与写法见 [AGENTS.md 的 CHANGELOG 规则](../AGENTS.md#changelog-规则)，此处不重复。


---

## 11. 本地分级门禁与 Git Hooks

按改动级别选择对应自检档位（完整矩阵见 [AGENTS.md](../AGENTS.md#ai-分级验证矩阵何时跑什么)）：

```bash
# L0 纯文档/配置：仅布局与文档断链检查（~2s，pre-commit 钩子同款）
python3 tools/dev_check.py --tier fast

# L1 小功能 / 局部修复：布局 + 零警告增量编译 + 仅相关测试 + Docs/examples 全文本三模式运行
python3 tools/dev_check.py --tier small --features SYN-OP-013
python3 tools/dev_check.py --tier small --project Backends --filter TestName

# L2 中等改动 / 跨后端新特性（默认档）：+ Architecture 边界测试 + 受影响契约 + Docs/examples 三模式运行
python3 tools/dev_check.py
python3 tools/dev_check.py --rider   # 额外对 git diff 变更 .cs 运行 jb inspectcode

# L3 大改动 / 公共运行时 / 合入验收：七项目默认档（Release / pr）+ Docs/examples 三模式运行
python3 tools/dev_check.py --tier full

# 单独运行 Docs/examples 全文本三模式冒烟（-f / -vm / -il）
python3 tools/run_examples.py

# 启用版本化的提交前检查与提交信息校验（配置 git config core.hooksPath=.githooks 并确保钩子可执行）
python3 tools/dev_check.py --install-hooks
```

提交信息遵循 Conventional Commits：`<type>(<scope>): <subject>` 或 `<type>: <subject>`
（`feat|fix|docs|style|refactor|perf|test|chore|build|ci|revert`）。
