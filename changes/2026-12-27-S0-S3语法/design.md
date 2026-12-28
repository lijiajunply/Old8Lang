> 2026-12-27 当前 WT 副本。原文历史实测仅属于旧基线；当前源码未实测。18:59:17 用户批准完整 S0–S3，包含 S1 漏值兼容取舍。本轮禁止 .NET restore/build/test 和 dev_check，交 Dot 后续验收。

# 语义设计与兼容边界

[需求](spec.md) · [基线实测](test.md)

## S0 已有能力的边界

[IL 的 EmitSet](../../Old8Lang.Compiler/Roslyn/Transpilation/CSharpTranspiler.TopLevelSets.cs) 在左侧注解可解析为函数类型且参数数量相符时，允许省略 Lambda 形参注解。这个检查本身不能证明运行期会按所有参数和返回类型校验。[静态语义分析](../../Old8Lang.Runtime/Semantic/StaticSemanticAnalyzer.Expressions.GenericConstraintSolving.cs) 另有上下文证据。当前 [模式矩阵](../../Docs/MODE_SUPPORT.md) 对赋值场景的限制需要补上实测例外。

建议用明确的成功用例和反例区分三件事。解析时保留用户有没有写注解，静态分析按现有签名产生可追溯的推断证据，执行时保持已有类型契约。若证据充足却被 LSP 误报，修正该消费方。若不同模式的参数或返回值校验不同，交给语言契约缺陷任务登记，尤其对照 CMD-001、002。禁止仅为了 IL 直接调用而给动态变量添加用户未声明的运行时限制。

首版不推断无目标变量中所有 Lambda 的参数，不从一次调用反推整个闭包，也不采用重载候选中的第一个签名。只在唯一目标、形参数一致且无显式冲突时提供上下文证据。

## S1 同名命名实参

```old8
func label(name:string, age:int):string -> name + age.ToStr()
name <- "Ada"
age <- 36
PrintLine(label(name:, age:))
```

对应 `label(name: name, age: age)`，预期输出 Ada36。调用者不用修改函数声明。与直接省略参数不同，简写一定读取同名值，找不到该名字时不会触发形参默认值。

建议的 EBNF 局部变更：

```ebnf
argument = identifier ":" [ expression ] | "..." expression | expression ;
```

- 仅在已有命名实参入口内，标识符和冒号之后的下一个有效 Token 为逗号或右括号才省略表达式。右侧仍有表达式时一律走原分支，包括跨行、注释和嵌套调用。不额外开放尾逗号。
- 在 [FunctionParser.ParseArgList](../../Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs) 生成现有 [NamedArgument](../../Old8Lang.Syntax/AST/Expressions/NamedArgument.cs)，Value 是指向该词的普通 LangId。复用既有关键字身份和标识符合法性，禁止 `_:` 读取弃元。无需新 Visitor 节点。若编辑器无法由源码范围恢复简写，给 NamedArgument 补仅供源码工具使用的简写标记。
- 名字左侧由被调用方签名解析，值由调用方当前作用域解析。局部遮蔽、未定义名字、命名冲突、参数数量、默认值、展开、参数求值顺序和异常位置全部用显式写法做对照。重复名称沿用 `ARGUMENT_ERROR`。不扩展本来不支持命名参数的调用。
- 只在调用实参中有效。具名元组、字典、类型标注、三元表达式和对象模式保持原语法。空缺值后面若为非法 Token，报告原表达式错误。
- 编辑器同一个词有两个绑定。重命名局部 name 为 userName 时输出 `label(name: userName)`，重命名形参为 title 时输出 `label(title: name)`。多实参调用中其余项保持不动。两者都改到同名才可保留简写。无法唯一解析时拒绝自动编辑，提供展开动作。格式化保持用户写法。

风险是漏写实参值时恰有同名变量，原本的语法错误会变成合法调用。评审若认为这个成本高于省下的重复输入，可单独放弃 S1，保留 S2。

## S2 异步 Result 后缀传播

```old8
async func read():Result<int, string> {
    return Result<int, string>.Ok(2)
}

async func next():Result<int, string> {
    x <- (await read())?
    return Result<int, string>.Ok(x + 1)
}

r <- await next()
PrintLine(r.GetOrNull())
```

本例预期输出 3。沿用 [Result 规则](../../Docs/Old8Lang_Grammar.md#94-result-后缀传播) 的单局部赋值形式。放开显式返回内置 Result 的具名异步普通函数。函数内同步产生的 Result 也可以传播。直接等待的形式要求 `(await read())?`，首版拒绝 `await read()?` 并提示加括号，避免依赖 CMD-029 的修复顺序。`read()?` 不隐式等待 Task。

| 情形 | 语义 |
|---|---|
| `Ok(v)`，含合法的空值 | 操作数只求值一次，校验后只写目标一次，继续执行 |
| `Err(e)` | 按返回声明重新构造目标 Err，走普通提前 return，外层任务成功完成并携带 Err。目标旧值不变 |
| 源与目标错误类型不兼容、用户同名 union、传入 Task | 复用内置 Result 身份与动态载荷检查，报 `TYPE_ERROR`，定位到传播点 |
| 等待失败或取消 | 保留原错误或取消，不转成 Err，不执行后续语句 |
| `try/finally`、`defer`、`await using` | 与显式 return 相同。释放恰好一次。Err 是返回值，释放失败时按返回途中的清理错误处理，不能将 Err 当作异常加入聚合 |
| `async scope` | 等价于显式提前 return，请求兄弟任务协作取消并等到结束。子任务故障处理与同位置显式 return 一致 |

在 [FunctionParser](../../Old8Lang.Syntax/LangParser/Parsers/FunctionParser.cs) 的异步函数入口替换目前无条件禁止的传播帧。沿用 [ParserContext](../../Old8Lang.Core/LangParser/Core/ParserContext.ResultPropagation.cs) 检查清理块、嵌套函数与前后出现的 yield，不能用返回类型的字符串拼写代替声明身份校验。保留同步函数原有诊断阶段。异步函数无显式返回类型时解析拒绝，类型身份在绑定或运行期按原规则判定。

沿用 [ResultPropagationLowering](../../Old8Lang.Runtime/Execution/ResultPropagationLowering.cs) 的验证、分支和普通 return，传入函数声明的结果类型，不能误用 Task 包装类型。若后端不能保证 await 只执行一次，先将等待结果保存在不可与用户变量冲突的临时槽，再做验证。拒绝在 finally、defer、Lambda、异步生成器、构造器、字段、索引、解构、外层变量及弃元上使用。`??`、`??<-`、`?.`、`?[`、`T?` 和跨行三元保持原有解析。

## 共同约束

两个候选均只使用已登记的 Token。没有新增语法词。新节点确有需要时按开发流程更新手写接口和 CodeGen，禁止手改生成文件。Syntax 只处理语法，Runtime 保持共享契约，三个后端独立消费。工作区索引、补全和改名需要验证现有语法兼容。

## 2026-12-27 源码候选与硬依赖 checkpoint

S1 在原 ParseArgList 命名入口构造普通 NamedArgument/LangId，仅增加工具用 IsShorthand。原大文件抽出 Arguments partial，未增加 Visitor/Token/关键字。LSP 显式保存标签和值两个身份；不同身份的单光标改名拒绝并提供版本化展开动作。由声明发起的改名按身份展开对应一端；同一绑定同时改名可保简写。保留跨文件参数改名既有只读边界；新版本/只读保护仅作用于含简写的编辑。

S2 当前候选开放具名普通 async、显式声明返回类型的解析帧，仍拒绝类/接口 async 方法、Lambda、生成器与清理块。括号提示限新 async 传播路径，原同步解析不变。异步解释执行补当前函数局部作用域边界，沿用共享 Result 验证与普通 return；内部临时名改为源标识符不可拼写的前缀，目标声明错误定位到问号。尚未验证任何后端。

**B1 最小精确 IL 修正（已合入当前源码，尚未运行验证）**：按用户 21:52:18 对 S2 的续作授权，在 `CSharpTranspiler` 仅增加函数体作用域基线深度 `_currentFunctionScopeBaseDepth`（在 `EmitFunctionBody` 进入/退出、`ResetScopes`、`TryProveReturn` 维护）与 `FindLocalInCurrentFunction(name)` 辅助，并在 `EmitStatementCore` 的 `ResultPropagationExpression` 分支改为 `FindLocalInCurrentFunction(targetId.IdName) is null && (FindLocal(targetId.IdName) is not null || ...)` 拒绝外层捕获局部目标；同时在 `CSharpTranspiler.Functions.cs` 的 `PreRegisterFunctions` 补齐嵌套 `AsyncFuncInit` 预登记（与已有 `EmitLocalFunction`/`EmitGlobalCall` 本地异步路径对齐）。该修正不重写共享 IL 核心/性能降级/ABI、不影响既有嵌套函数闭包写回与同步传播。`SYN-ERR-007-S2-CAPTURED-TARGET-BLOCKER` 保持正确预期 `TYPE_ERROR` 第 4 行（不降级、不写 Known/Awaiting）。此外在静态审查中修复 `RenameHandler.BuildVersionedWorkspaceEdit` 构造 `DocumentParseResult` 遗漏 `required Diagnostics` 的编译错误。所有改动均待 Dot 统一构建与实测验证。
