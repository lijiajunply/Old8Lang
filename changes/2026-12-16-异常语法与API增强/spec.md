# Old8Lang 异常语法与 API 增强

2026-12-16 · 方案稿 · 尚未实施。本文定义目标行为，不能据此判断当前版本支持情况。

**阅读入口**　[语义与实现设计](design.md) · [分期和回滚](plan.md) · [执行清单](task.md) · [验收场景与记录](test.md)

## 1. 用户要解决的问题

写库的人希望调用方按类型处理错误，排障的人希望看到最初失败的位置，脚本作者仍希望能直接抛出字符串、集合或 `null`。同一段程序切换解释、IL、VM 后，不能因包装、恢复执行或跨线程传递而改变捕获分支。

| 场景 | 用户希望写出的代码 | 能观察到的结果 |
|---|---|---|
| 业务校验 | `throw ValueError("端口无效")` | 可按类型捕获，调用方不分析中文消息 |
| 中间层记录 | `e.AddNote(path)` 后裸 `throw` | 上层仍看到原始错误类型、位置、栈与新增备注 |
| 边界转换 | `throw ConfigError("加载失败") from e` | 业务层只处理配置错误，排障仍能找到底层原因 |
| 多种错误同一处理 | `catch (IOError \| TimeoutError e) where retryable(e)` | 共享处理体，条件最多执行一次 |
| 减小受保护范围 | 成功逻辑放进 `else` | 成功逻辑自己的错误不会误入读取失败的处理器 |
| 必填值 | `name <- value ?? throw ValueError("缺少名称")` | 非空时不求值右侧，无额外临时变量 |
| 动态脚本 | `throw null` 后 `catch (e)` | `e == null`，需要详情时主动调用 `Exception.Wrap(e)` |
| 批量任务 | `await Task.WhenAll(tasks)` | 可区分单错、多错、取消，所有真正失败都有去向 |

## 2. 建议的使用体验

以下示例均为目标语法。第一个示例同时给出构造、类型继承、原始错误转换和调用方的恢复策略。示例中没有依赖项目外的数据库或 HTTP 服务。

```old8
class ConfigError : RuntimeError { }

func checkPort(port: int) -> int {
    if port < 1 || port > 65535 {
        throw ValueError("端口越界")
    }
    return port
}

func loadPort(port: int) -> int {
    try {
        return checkPort(port)
    } catch (ValueError e) {
        e.AddNote("配置项 server.port")
        throw ConfigError("配置无效", errorCode: "CONFIG_PORT") from e
    }
}

try {
    port <- loadPort(70000)
} catch (ConfigError e) where e.ErrorCode == "CONFIG_PORT" {
    PrintLine(e.Message)
    PrintLine(e.Cause.Message)
    PrintLine(e.GetRootCause().Notes[0])
} else {
    PrintLine(port)
} finally {
    PrintLine("检查结束")
}
```

传入 `70000`，标准输出依次为 `配置无效`、`端口越界`、`配置项 server.port`、`检查结束`。改为 `8080`，只输出 `8080`、`检查结束`。若成功分支打印前主动抛出 `ConfigError`，同层处理器不再运行，清理后交给外层。

第二个示例说明动态值与结构化诊断如何共存。

```old8
try {
    try {
        throw null
    } catch (e) {
        PrintLine(e == null)
        info <- Exception.Wrap(e)
        info.AddNote("读取旧插件响应")
        throw
    }
} catch (value) {
    PrintLine(value == null)
    PrintLine(Exception.Wrap(value).Notes[0])
}
```

两次比较都为真，备注只出现一次。即使异常载荷为空，也能区分「当前正在处理一次抛出」和「当前没有异常」。

## 3. 起点和依据

基于工作区源码与文档静态核对，基准提交 `e215f99f`。未对当前实现执行新的模式测试。下列“已有”仅限引文明确的范围，单后端存在一条路径不代表三模式已对齐。

| 证据 | 当前约束及设计含义 |
|---|---|
| [语法 §5.11](../../Docs/Old8Lang_Grammar.md#511-异常处理)、[模式矩阵 §10](../../Docs/MODE_SUPPORT.md#10-异常处理) | 多 catch、按继承链匹配、裸 catch 的隐式 `exception`、原值抛出和 finally 完成优先级均须回归 |
| [EBNF](../../Docs/Old8Lang.ebnf)、[try 解析器](../../Old8Lang.Syntax/LangParser/Parsers/StatementParser.BlockStatements.cs)、[throw 解析器](../../Old8Lang.Syntax/LangParser/Parsers/StatementParser.SimpleStatements.cs) | EBNF 的 catch 头没有覆盖已有类型和 where。解析器支持单类型与过滤，throw 当前需要表达式。先补基线，再把新增规则独立登记 |
| [API 参考](../../Docs/API_REFERENCE.md)、[错误值成员](../../Old8Lang.Runtime/Execution/LegacyNodeExtensions/RuntimeValues/ErrorLangValue.Split.cs)、[IL 绑定](../../Old8Lang.Runtime/Compiler/Helpers/ExceptionWrapper.cs) | `Error` 已是错误流输出函数。部分运行时成员已有实现，不能直接推导出统一的公开 API。按实际绑定做成员矩阵 |
| [现有匹配测试](../../tests/Old8Lang.Tests.Backends/Compiler/TypedCatchCrossModeTests.cs)、[解释器特征测试](../../tests/Old8Lang.Tests.Backends/Interpreter/Statements/TryCatchMatchingCharacterizationTests.cs) | 已有精确类型、父类型、顺序、过滤、生成器的证据。扩展时复用这些场景 |
| [异常语法清单](../../tests/Catalog/syntax-catalog.json) 的 `SYN-ERR-001`、[共享用例](../../tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/ExceptionsAsyncConformanceTests.cs) | 清单有 IL 直接 return 的历史提示。模式文档也保留过往成员读取差异。只列为复核项，不能直接当作现存故障或豁免 |
| [任务值](../../Old8Lang.Runtime/AST/Expression/Value/Async/TaskLangValue.cs)、[IL 任务桥](../../Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs) | 一条 WhenAll 路径读取首个 InnerException，另一条返回宿主组合任务。多失败契约必须从各输入任务收集，不能只包一层 await 结果 |

参考 [C# 的重抛、过滤与 throw 表达式](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/statements/exception-handling-statements)、[Python 的异常链和成功分支](https://docs.python.org/3/tutorial/errors.html)、[Python 异常备注](https://docs.python.org/3/library/exceptions.html#BaseException.add_note)。下文的捕获顺序、动态原值与清理规则以 Old8Lang 约定为准。

## 4. 需求、优先级与验收归属

P0 构成可独立交付的异常基础。P1 缩短调用代码，补齐诊断。P2 涉及常用校验与现有任务失败行为，独立评估发布。优先级描述用户价值，具体依赖次序见 [plan.md](plan.md)。

| 编号 | 优先级 | 交付范围 | 验收组 |
|---|---|---|---|
| EX01 | P0 | 标准异常可构造，支持消息、默认码和自定义码，统一基础成员 | B、C |
| EX02 | P0 | 业务类继承、隐式转发构造、显式 init、字段与父类匹配 | C |
| EX03 | P0 | 保留任意值 throw、同一引用与裸 catch，按需 Wrap | B、W |
| EX04 | P0 | 裸 throw、显式 throw e、嵌套与挂起后的重抛 | R |
| EX05 | P0 | from、from null、隐式上下文、链查询和环保护 | H |
| EX06 | P0 | 单类型和联合捕获、变量与弃元、按源码顺序选择 | U |
| EX07 | P1 | where 匹配、条件失败隔离、过滤器控制流限制 | U |
| EX08 | P1 | 成功分支 else、确定赋值、所有退出路径的 finally 次数 | E |
| EX09 | P1 | throw 表达式、短路、优先级、无正常返回的类型合并 | X |
| EX10 | P1 | Notes、Frames、Format、ToDict 与输出边界 | D |
| EX11 | P2 | 参数检查静态方法、类型和区间边界 | G |
| EX12 | P2 | AggregateError、取消、任务次序、异步链 | A |
| EX13 | 全程 | 三模式一致性、字节码、工具、文档、清单、回归 | P、I |

## 5. 兼容决策

1. 旧脚本的 `catch (e)`、`catch`、`catch ()` 和兜底 `catch (Exception e)` 保留原值绑定。统一读取诊断用 `Exception.Wrap(e)`。强制把所有捕获变量改为对象会破坏 `null`、字符串和集合操作。
2. 默认不改变既有父类型。草案中的 `ArithmeticError`、`LookupError`、`DirectoryNotFoundError` 与独立取消基类列为扩展评估，详见设计 §3。既有 `OperationCancelledError` 继续使用，无双拼写。新增业务错误仍可直接继承 `RuntimeError`。
3. 复用 `where`、`from`、`else`、`|` 和 `??`。不增加 `raise`、`when`、`rethrow`、受检异常声明、`try?`、`try!`、`except*` 或重复构造入口。
4. 继续提供简短消息。完整诊断由调用者主动请求。序列化默认不带任意业务对象、源码、绝对路径和完整调用栈。
5. 首批不改变同步 using、defer、Thread.WhenAll、Task.WhenAny、WaitAll 的错误策略。与[语言演进 E2、E3](../2026-12-16-第二至第四阶段语言演进/design.md)共用控制流边界，Result 早退和异步释放由原任务定义。
6. 本次只交付五份方案文件。后续实施才改解释器、库、工具、清单和正式文档。未通过的特性不进入支持矩阵或 CHANGELOG。

## 6. 总体验收标准

- 对每个需求都有正常、失败和组合场景。类型、错误码、消息、对象身份、求值顺序、退出目标、源码位置及可见因果链分别断言。
- 仅使用三模式共同语法的程序应输出一致。IL 原有类型注解和生成器限制单列。新增差异必须有明确原因、用户可见诊断和批准的支持矩阵记录。
- 不把内部控制信号当作错误，不让宿主包装名替代语言类型。切换任务、函数、宿主或恢复生成器后不串用捕获上下文。
- 框架门禁、清单、架构、永久回归和文档同时满足 [test.md](test.md)。完成一项时能从需求编号追到任务、场景、命令与结果。
- 更改已有匹配关系、过滤器失败行为及 WhenAll 多错可见结果前，须给出旧版复现、差异、迁移写法和可独立撤回的边界。
