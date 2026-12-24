# 现状验证与后续验收

2026-12-22 · 基线 `8db2c267` · 使用工作区已有 Debug CLI。仅验证现行语言，定稿语法尚未实现。

## 方法

在 `tests/artifacts/scratch/` 的临时目录分别创建单模块样例，执行后清理临时目录。每个样例独立进程，依次运行下列命令，单纯解析探针只执行第一步，某一步失败即停止该样例。

```sh
dotnet apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -s  "$file"
dotnet apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -f  "$file"
dotnet apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -il "$file"
dotnet apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll -vm "$file"
```

## 解析探针节选

| 输入 | 现行结果 |
|---|---|
| `func init() -> int {}`、`init():int {}` | 都通过解析，未检查空块能否返回整数 |
| `funx init():int -> 1` | 拒绝，`funx` 被读成表达式 |
| `func init():int -> 1` | 拒绝，顶层也报构造函数不支持表达式体 |
| `func f:int() { return 1 }`、`func f() -> int { return 1 }`、`func f():int { return 1 }` | 都通过 |
| `f() { return 1 }`、`func f() -> { return 1 }` | 都通过 |
| `func f():int -> 1`、`func f() -> 1` | 都通过 |
| `a <- (x:int) -> int { return x }`、`a <- (x:int):int -> x` | 都通过 |
| `for k,v in pairs {}` | 通过 |
| `for (k,v) in pairs {}`、`for Result.Ok(x) in results {}`、`for case Result.Ok(x) in xs {}` | 均拒绝 |
| `if v is int n and n > 0 { PrintLine(n) }`、`while v is n:int { PrintLine(n) }` | 均拒绝 |
| `try {} catch () {}`、`try {} catch (e) {}`、`try {} catch (E) {}` | 均通过，具体绑定规则见源码 |
| `x <- if x > 0 then 1 else 0` 和 `x <- x > 0 ? 1 : 0` | 解析输出一致 |
| `func f<T>(x:T):T where T:new {return x}` 与 `where T:new()` 版本 | 都通过 |
| `a <- match v { case _ -> 1 }`、`a <- switch v { default -> 1 }`、`a <- switch v { case _ -> 1 }` | 都通过 |

## 执行探针

默认值统一用 `func portOf(形参):int { return port }`，下一行调用 `PrintLine(portOf())`。

| 形参或程序 | 语法 | 解释 | IL | VM |
|---|---|---|---|---|
| `port:8080` | 通过 | 8080 | 8080 | 8080 |
| `port:int:8080` | 通过 | 8080 | 8080 | 8080 |
| `port:int <- 8080` | 通过 | 8080 | 8080 | 8080 |
| `port <- 8080` | 通过 | `ARGUMENT_ERROR`，缺少实参且没有默认值 | 未运行 | 未运行 |
| `v <- 42` 后执行 `if v is n:int and n > 0 { PrintLine(n) }` | 通过 | 42 | 42 | 42 |
| `for key, value in [(1, 2), (3,)] { PrintLine(key) }` | 通过 | 先输出 1，再报 `INVALID_OPERATION_ERROR`，解构索引超出范围 | 未运行 | 未运行 |

### 评审补测

使用 `func show(形参):void { PrintLine(port) }` 逐项比较。各行独立执行，遇到首个错误停止。

| 形参及调用顺序 | 语法 | 解释 | IL | VM |
|---|---|---|---|---|
| `port <- 8080`，先 `show("auto")` 再 `show()` | 通过 | 输出 auto，再报缺少默认值的 `ARGUMENT_ERROR` | 未运行 | 未运行 |
| `port:8080`，先 `show()` 再 `show("auto")` | 通过 | 8080、auto | 8080、auto | 8080、auto |
| `port:int <- 8080`，先 `show()` 再 `show("auto")` | 通过 | 输出 8080，再报 `TYPE_ERROR`，预期 int，实际 string | 未运行 | 未运行 |
| 普通变量依次执行 `port <- 8080`、`port <- "auto"` 和 `PrintLine(port)` | 通过 | auto | auto | auto |

另以 `-s` 验证现状。类头 `class C : Base, I, M {}` 通过。接口和 mixin 各自的 `extends` 通过，改用冒号均被拒绝。现行 `try {} catch :KeyError {}` 也被拒绝。上述新入口列入实现计划。

### 证据位置

- [函数解析器](../../Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs) 中的 `ParseFunctionSignature`、`ParseIdList`、`ParseTypedIdentifier` 显示两处冒号返回注解，以及未标类型时跳过赋值文本的分支。[语句探测](../../Old8Lang.Syntax/LangParser/Parsers/StatementParser.SimpleStatements.cs) 先尝试解析无关键字函数，再回退到调用。
- [条件绑定测试](../../tests/Old8Lang.Tests.Parser/Statements/IfPatternParserTests.cs) 和执行结果支持 `n:int`。[语法指南 §5.4.1](../../Docs/Old8Lang_Grammar.md#541-if-elif-else-语句) 的 `int n` 与当前实现不符，后续更新说明时一并校正。
- [异常解析器](../../Old8Lang.Syntax/LangParser/Parsers/StatementParser.BlockStatements.cs) 在单标识符捕获头中按名称包含 `Exception` 或首字符大写判断类型。[模式解析器](../../Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.PatternMatching.cs) 将 `default` 转为通配分支。[主表达式解析器](../../Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.Main.cs) 将 `if ... then ... else ...` 转为三元表达式。
- [类解析器](../../Old8Lang.Syntax/LangParser/Parsers/ClassParser.cs) 对 mixin 声明的冒号列表有专门限制，不能直接全局删除继承关键字。

### 迁移范围抽样

对已跟踪的 282 份 `.old8` 文件（排除归档、冻结 Parser 语料和 `Docs/examples/`）与 383 份 Parser、Conformance 项目 C# 文件做正则扫描。下表为每类命中的文件数，含注释和负例，不能相加或当作精确迁移量。

| 文本形态 | Old8 文件 | C# 文件 |
|---|---:|---:|
| 简单 `func f(...) -> T {` | 73 | 188 |
| 简单 `func f:T(` | 2 | 2 |
| `for k,v in` | 0 | 5 |
| 类名后接旧继承子句 | 8 | 45 |
| `match 标识符 {` | 3 | 11 |
| `catch (单个名字)` | 24 | 117 |

## 设计初稿自检

`python3 tools/dev_check.py` 通过。布局检查通过，解决方案构建 0 警告、0 错误，Architecture 通过 77 项、失败 0 项、跳过 0 项。此结果针对现有实现与设计文件。

## 定稿复查

两组设计文件的相对链接、章节锚点及代码围栏已检查。定稿时再次运行 `python3 tools/dev_check.py`，在 R-DOCS 步骤因三处无关文档链接失效而停止，见 [全局待办](../../changes/Todo.md)。单独运行 `dotnet build Old8Lang.slnx --configuration Debug -warnaserror` 得到 0 警告、0 错误，单独执行 Integration 的 Architecture 筛选测试通过 77 项，失败和跳过均为 0。尚未执行目标语法的实现验收。

## 实现阶段的验收计划

- Parser 断言语法树、位置、错误阶段。覆盖裸声明与空对象初始化器、箭头返回与表达式体、默认值、嵌套结构、循环来源、旧写法拒绝和迁移提示。
- 形参 `port <- 8080` 的语法树必须同时满足无显式类型注解和保留默认表达式。三模式分别校验省略实参、显式传入字符串、零和 null，带 `:int` 的对照组校验类型不匹配。覆盖嵌套调用默认值与多个形参。
- 覆盖 `catch :T` 无绑定、联合过滤和未匹配时继续传播。拒绝旧 `match` 入口与继承关键字子句。验证 `switch` 仍有守卫和穷尽检查，类、接口、mixin 的冒号列表保留各自继承约束，记录的 `with` 复制不受影响。
- 核验 `default` 唯一且末位、穷尽分支可省略兜底、继承列表先于 `where`、逻辑词短路、属性短体及 `new()` 约束。对应旧拼写须给出迁移诊断，保留预处理器、字符串与 DSL 的原文。
- Conformance 覆盖缺字段与 getter 抛错、错误标签、空来源、守卫短路、每轮闭包、失败不泄漏、严格解构、异步枚举及提前退出清理。对照验证默认表达式副作用、异常过滤顺序和泛型继承顺序。
- 登记 `tests/Catalog/syntax-catalog.json`，按语法、解释、IL、VM 逐级通过，执行 Conformance 项目、`python3 tools/dev_check.py` 和 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。本轮不执行未来语法的验收。


## 实现验收记录（2026-12-23）

实现完成后按语法 → 解释 → IL → VM 顺序验证，并执行仓库门禁。

| 检查 | 命令 | 结果 |
|---|---|---|
| 布局与规范门禁 | `python3 tools/dev_check.py` | 通过；0 警告、0 错误，Architecture 77/77 |
| Parser | `dotnet test tests/Old8Lang.Tests.Parser --no-build --nologo` | 1412/1412 通过（含 `O8_PARSER_GOLDEN_REGEN=1` 重建差分金标准与清单） |
| Runtime | `dotnet test tests/Old8Lang.Tests.Runtime --no-build --nologo` | 405/405 通过 |
| Libraries | `dotnet test tests/Old8Lang.Tests.Libraries --no-build --nologo` | 170/170 通过 |
| LanguageServer | `dotnet test tests/Old8Lang.Tests.LanguageServer --no-build --nologo` | 929/929 通过 |
| Backends | `dotnet test tests/Old8Lang.Tests.Backends --no-build --nologo` | 1749/1749 通过 |
| Integration | `dotnet test tests/Old8Lang.Tests.Integration --no-build --nologo` | 572/572 通过 |
| Conformance（三模式） | `dotnet test tests/Old8Lang.Tests.Conformance --no-build --nologo` | 2790/2790 通过；含 `A6-D7-NAMEOF-001` 解释/IL/VM 三模式 |
| 默认门禁 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | 通过（exit 0，所有测试项目 0 失败） |

验证重点：

- `nameof` 属性 getter 别名在解释、IL、VM 三模式都只做声明解析并返回源码末段名称（`A6-D7-NAMEOF-001`）。
- 函数签名、默认值、循环模式、`while` 条件绑定、`catch` 新捕获头、`switch`/`default`、冒号继承、属性 `->`、逻辑词与 `new()` 均按新语法与旧写法拒绝的正反例覆盖。
- 历史冻结语料未批量改写，51 个旧正例已按语料规则追加 `error` 作为新诊断预期并更新差分基线。


## 评审问题修复验证（2026-12-23）

新增三模式 Conformance 套件 `LoopPatternAndSyntaxFixesConformanceTests`（13 项），覆盖：

- 对象模式计算属性读取、缺字段跳过、getter 抛错传播；
- `for n:int` / `for n in ... if ...` 同名外层变量遮蔽与每轮独立闭包，`while` 条件绑定闭合；
- 跨模块同名 union 按声明身份过滤；
- 字符范围与字符字面量模式、非布尔守卫错误；
- 列表/对象嵌套前瞻与 `case _ if` 守卫；
- `port <- 8080` 动态默认值与 `port:int <- 8080` 类型约束对照；
- `catch :T` 不绑定与 `catch e:T` 绑定；
- `mixin M : Base` 三模式拒绝；
- `(int)->int` 函数类型拒绝非函数值。

新增 Parser 边界用例 `ConstructorBoundaryTests`（5 项），覆盖 `static func init`、局部类构造限制、构造方法内嵌套 Lambda return、表达式体下一行独立块与带守卫通配分支。

修复后回归结果：

- `python3 tools/dev_check.py`：通过；布局检查通过（存量大文件行数均未增长），构建 0 警告 0 错误，Architecture 77/77。
- Parser：1417/1417 通过。
- Runtime：405/405 通过。
- Backends：1749/1749 通过。
- Libraries：170/170 通过。
- LanguageServer：929/929 通过。
- Integration：572/572 通过。
- Conformance：2803/2803 通过（含新增 13 项）；已由 inventory 重新生成 `tests/Catalog/scenario-catalog.json`。
- Release 默认门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：exit 0，`conformance_report` 契约门禁通过。


## 第二轮复核收口（2026-12-23）

- 修复 VM 带守卫 `case _ if ...` 忽略守卫问题，Conformance 增加真/假守卫对照。
- IL 生成类补齐字段/方法访问修饰符元数据，对象模式对 `IlClassInstance` 按外部访问检查 private/protected；新增 `SYN-CTL-005-LOOP-PRIVATE-PROPERTY-ERR` 三模式负例。
- LSP `SymbolTableBuilder` / `SemanticAnalyzer` 与 `StaticSemanticAnalyzer` 接入 `ForInStatement.Filter` / `AsyncForInStatement.Filter`：注册模式绑定并分析守卫表达式；补 LSP 与静态语义单测。
- `AsyncForInStatementRuntimeExtensions.cs` 由 985 行拆分为 875 行（新增同目录 `AsyncForInStatementRuntimeExtensions.GeneratorSync.cs` 112 行），满足存量文件只减不增规则。
- 对象模式非公有成员（字段与属性 getter，含 `AnyLangValue`、`BytecodeObjectInstance`、`IlClassInstance`、`LangObject`）三模式统一抛 `AccessViolationError`（`ACCESS_VIOLATION_ERROR`），`LangObject` 反射调用属性 getter 时解包 `TargetInvocationException` 保留原始异常；新增 `SYN-CTL-005-LOOP-PRIVATE-FIELD-ERR` 与 `SYN-CTL-005-LOOP-PRIVATE-PROPERTY-ERR` 三模式负例，并重新生成 `tests/Catalog/scenario-catalog.json`（executableCases 704）。
- 最终 Release 默认门禁 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（runId `20261223T014046Z-f515efe0`）：exit 0；构建 0 警告 0 错误；总计 8049/8049 通过（Parser 1417、Conformance 2805、Runtime 406、Backends 1749、Libraries 170、LanguageServer 930、Integration 572，均 0 失败 0 跳过），`conformance_report` 契约门禁通过（scenarios mapped 2752/3091，executed 3028）。
