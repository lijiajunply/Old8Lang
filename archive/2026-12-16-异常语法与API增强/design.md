# 异常语法与 API 设计

[需求](spec.md) · [实施阶段](plan.md) · [任务](task.md) · [验收](test.md)

本文描述拟议契约。§1–7 供语言使用者和评审者阅读，§8–11 说明实现约束和替代方案。除明确标为现状的内容外，均待实现验证。

**阅读导航**

| 关注点 | 阅读章节 |
|---|---|
| 语言语义 | [抛出与传播](#propagation) · [语法和控制流](#syntax) · [类型与构造](#types) |
| 标准 API | [动态载荷](#wrap) · [诊断](#diagnostics) · [参数检查](#guards) · [聚合和异步](#aggregation) |
| 落地评审 | [分层](#architecture) · [后端](#backends) · [取舍](#decisions) · [迁移](#migration) |

<a id="propagation"></a>

## 1. 一次抛出怎样传播

区分三个概念。

- **载荷**是用户抛出的值，可能是字符串、集合、`null` 或错误对象。普通 `catch (e)` 绑定它。
- **错误对象**提供类型、消息、错误码、字段和诊断查询。内置错误、业务异常、由 `Wrap` 创建的对象共享这套接口。
- **一次抛出的记录**保存本次源位置、语言调用栈、关联原因和当前传播状态。相同的载荷可在不同位置、不同任务中被抛出多次。不得把这些记录合并。

```text
求值一次 → 建立抛出记录 → 从最内层受保护区查找
                         ├─ 类型不匹配或条件失败 → 同级下一个候选
                         ├─ 命中 → 执行处理体 → 离开本层并执行清理
                         └─ 无匹配 → 保持记录，执行清理，继续外层查找

try 正常落到末尾 → else（若有）→ finally（若有）→ 后继语句
try 提前退出     →               finally（若有）→ 原目标
```

不要从 `Message` 反推错误类型，不将 `null` 用作“无待处理异常”的哨兵。匹配、绑定和输出必须使用同一份归一化结果。

### 1.1 抛出与重新抛出

| 写法 | 用户值 | 源位置及调用栈 | 上下文 |
|---|---|---|---|
| `throw v` | 求值一次，按原类型绑定 | 从这条 throw 开始 | 在处理其他错误时自动关联，禁止自环 |
| 裸 `throw` | 当前处理器的原始载荷，忽略变量后来赋的新值 | 保留原始位置及已有帧 | 保留原有链、备注、请求标识 |
| `throw e`，e 是当前捕获对象 | 同一业务对象，保留字段、码、备注和已有显式原因 | 从此处建立新的抛出记录 | 不将自己作为上下文 |
| `throw newError from previous` | 抛出左侧的值 | 左右两项各自保留来源 | 显式原因优先展示 |
| `throw newError from null` | 同上 | 只展示本次可见记录 | 抑制当前隐式上下文的默认显示 |

显式写了 from 时，以本次指定的原因或抑制标记为准。裸重抛永远不改动已有记录。

旧版对 `throw e` 的路径可能复用原错误位置。实施前要录制基线，并在启用新定位规则时提供迁移提示。需要原始位置时使用裸 `throw`。

裸重抛取**当前函数最内层正在处理的 catch**。在嵌套 if、循环及该 catch 内的普通代码块里有效。内层 catch 退出后恢复外层。独立 finally、同级 else、过滤器以及新函数、方法、lambda、defer 的执行体不继承重抛资格。若内层 try 的 else 或 finally 在外层 catch 的词法范围内，可以指向仍有效的外层 catch。生成器挂起和 await 恢复属于同一个函数，资格随状态恢复。没有合格目标时在语法上下文检查阶段定位到 throw。

```old8
try {
    throw "外层"
} catch (e) {
    try {
        throw "内层"
    } catch (inner) {
        PrintLine(inner)
    }
    throw
}
```

先输出“内层”，继续传播“外层”。新任务不能通过继承执行上下文获得调用者的重抛资格。

### 1.2 因果与隐式上下文

1. 从左到右求值载荷和原因，各一次。左侧求值失败时不求右侧。右侧失败时传播求值期间的错误，未完成的左侧不进入链。
2. `from` 的非空右值通过与 `Exception.Wrap` 相同的规则取得错误对象。`from null` 专指求值结果为空，包括变量值为空。若要以一次真实的 `throw null` 为原因，写 `from Exception.Wrap(e)`。
3. 未写 `from` 且正在处理一个不同的错误时，自动记录 `Context`。指定显式原因后仍可单独查询上下文，默认链仅跟随 `Cause`。显式抑制时 `Cause` 为空，`Context` 仍供主动调试读取，不由 Format、GetChain、GetRootCause、ToDict 自动遍历。
4. `GetChain()` 返回从当前对象到最底层的可见链，至少含自身。每一跳依次选显式原因、抑制后停止、隐式上下文。`GetRootCause()` 取最后一项。不存在原因时返回自身。
5. 显式自引用或可确认的祖先环，报告可捕获的 `ValueError`，不修改原链。遇到来自宿主的异常环，按抛出记录身份去重并在 Format 标注截断。遍历采用迭代，避免长链造成递归溢出。聚合成员与因果链分开遍历。
6. 原始值也允许带原因。`throw "失败" from e` 的外层依然拿到字符串，`Exception.Wrap(value).Cause` 暴露链。单独序列化该字符串不会携带诊断记录。

<a id="syntax"></a>

## 2. 语法、作用域与控制流

### 2.1 EBNF 增量草图

这里的产生式只描述变更点。正式落地时与 [现行 EBNF](../../Docs/Old8Lang.ebnf) 的表达式层级合并，保留原有 finally 单语句解析、已有 try 形式和错误恢复。

```ebnf
tryStatement     = "try" blockStatement
                   ( catchBlock+ ( "else" blockStatement )? finallyClause?
                   | finallyClause ) ;
catchBlock       = "catch" ( "(" catchHead? ")" )?
                   ( "where" expression )? blockStatement ;
catchHead        = identifier ( "|" identifier )* identifier? ;
finallyClause    = "finally" ( blockStatement | statement ) ;

throwStatement   = "throw" ( throwOperand ( "from" causeOperand )? )? ;
throwExpression  = "throw" throwOperand ( "from" causeOperand )? ;
throwOperand     = expression ;
causeOperand     = expression ;

nullishCoalescingExpression
                 = logicalExpression ( "??" logicalExpression )*
                   ( "??" throwExpression )? ;
armResult        = expression | throwExpression ;
```

- `catchHead` 的单标识符仍用当前解析器的兼容判定。两个连续标识符表示类型和变量。存在 `|` 时，每个分隔项必为类型，只能在最后绑定一次。`catch (a | b err)` 可用于小写类型名。首版沿用现有普通标识符范围，不在 catch 头另做泛型、解构或命名空间解析。
- 规范写法要求至少一个 catch 或 finally。解析器当前的循环结构可能接受孤立 try，先锁定旧语料行为。若已可执行，首版保留并由工具提示，不把历史写法静默变为语法错误。无 catch 的 else 始终非法。
- `armResult` 接入 match/switch 表达式和三元表达式的结果分支。`??` 右端也允许 throw。首版不扩散到任意函数实参、算术子式、赋值右侧独立 throw 或过滤器顶层。裸 throw 永远是语句。
- `from` 仅在本层 throw 的载荷表达式完成后消费一次。括号、调用、字典和嵌套表达式内部各自消费自己的分隔符。不得截断 import、select 接收或其他已有 from 结构。缺少原因定位到 from，第二个同层 from 定位到重复词。
- 裸 throw 的判断优先兼容现有跨行表达式。遇到 `}`、明确的分号或文件结束，按无操作数处理。跨行且下一 token 能开始合法表达式时仍为带值 throw。跨行且下一个 token 只能开始新语句时可判裸 throw。需要在可达后续表达式之前明确断开时写 `throw;`。分号已经有独立 token，应在跳过它之前完成判断。
- `throw null` 有一个空字面量操作数。`throw` 无操作数。`throw X from null` 有显式原因子树。三者在语法树和字节码中都必须可区分。

### 2.2 捕获、绑定与过滤

| 形式 | 匹配 | 处理体内可见 |
|---|---|---|
| `catch` 或 `catch ()` | 全部可捕获失败 | 隐式 `exception` |
| `catch (e)` | 全部可捕获失败 | 原始载荷 e |
| `catch (_)` | 全部可捕获失败 | 弃元不创建变量 |
| `catch (ValueError)` | 指定类型及其子类 | 隐式 `exception` |
| `catch (ValueError e)` | 同上 | e |
| `catch (A \| B)` | 任一类型命中 | 隐式 `exception` |
| `catch (A \| B e) where ok(e)` | 任一类型且条件为真 | 条件和处理体共享 e |
| `catch (Exception e)` | 保留通用兜底，包括旧脚本的动态载荷 | 继续按原值绑定 |

现行单名规则把首字母大写或含 `Exception` 的名字视为类型。保持旧解释，不根据当次导入动态改变 AST。建议显式写 `catch (Type e)` 消除歧义。原先可运行的未知类型跳过匹配，LSP 可提示，不能提前改变后续兜底行为。旧别名 `Old8Exception` 只在基线验证过的兼容范围内保留，不新增公开入口。

**按源码顺序逐项执行。** 对同一候选先计算类型集合是否有交集。重叠父子类型或重复项只求值一次过滤器。未命中不绑定、不执行条件。类型命中时临时绑定变量。只有布尔真通过。非布尔或过滤器内发生可捕获的语言失败时，本项失败并恢复原异常。副作用不回滚，后续候选能观察到计数器更新。退出、挂起、内部控制信号和宿主致命故障不可当作 false 吞掉。过滤器直接使用 await/yield 在三模式统一拒绝，普通同步函数仍可调用。

绑定仅覆盖当前候选的过滤器与处理体。候选被拒绝、正常结束、重抛或提前退出都要恢复原同名变量。处理体中新闭包若捕获 e，按普通闭包规则保留该次绑定，不捕获重抛能力。对历史代码依赖 catch 后变量泄漏的情形，先对照旧测试和实际脚本，迁移方式见 §11。前置无条件兜底、重复项及被父类遮挡的分支给工具提示，不强制重排。

### 2.3 成功分支和 finally

```old8
try {
    text <- readConfig()
} catch (IOError e) {
    PrintLine(e.Message)
} else {
    parseAndPublish(text)
} finally {
    closeLog()
}
```

保证读取逻辑和成功处理逻辑有不同的保护范围。catch 或 else 自身抛出的错误不能回到同级候选。下表假定 finally 自身正常完成。

| try 结局 | 执行 catch | 执行 else | finally | 离开本层 |
|---|---|---|---|---|
| 顺序到末尾 | 否 | 有则一次 | 有则一次 | 交付 else 的完成状态 |
| 错误被处理 | 首个匹配项 | 否 | 有则一次 | 交付处理体的完成状态 |
| 无匹配、重抛、处理体失败 | 视匹配而定 | 否 | 有则一次 | 继续向外传播 |
| return、离开保护区的 break/continue | 否 | 否 | 有则一次 | 到原目标 |
| 内部循环跳转仍在保护区 | 否 | 暂不执行 | 暂不执行 | 留在保护区 |
| await/yield 挂起 | 暂停当前阶段 | 不新增 | 暂不执行 | 恢复原阶段 |
| 生成器提前关闭 | 不主动触发 | 否 | 已进入的清理各一次 | 完成释放 |

**变量可见性。** 进入 try 前可见的变量遵循现有赋值规则。try 内新建且每条正常落到末尾的路径都已赋值的局部变量，在对应 else 可读。顺序语句累加，分支对正常出口取交集，不正常结束的分支不参加交集，可零次执行的循环不提供新的确定赋值。嵌套函数、局部块不能越过本身的作用域。catch、finally、后继代码不因新增 else 而额外获得绑定。尚未确定赋值的新增局部在 else 读取时，三模式共同语义检查报错，定位到读取处。动态名称、既有外部变量和没有 else 的旧程序保留原规则。

**完成优先级。** 维持异常高于 return，return 高于 break/continue。异常展开中 finally 的普通控制转移只能结束清理体。IL 生成器与异步状态机 finally 内 return 仍按现有模式限制拒绝。显式 finally 再抛新错误时建议以新错误向外传播，旧错误进入其 Context，旧行为需先实测。保持已存在的同等级控制转移规则。资源管理自动生成的清理与用户显式 finally 分开处理，不改变现有 defer 或未来异步释放约定。

### 2.4 throw 表达式

```old8
name <- user?.Name ?? throw ValueError("缺少用户名")
port <- primary ?? fallback ?? throw ValueError("缺少端口")
label <- enabled ? "已启用" : throw StateError("已禁用")
text <- match status {
    case 200 -> "成功"
    default -> throw HttpError("请求失败", statusCode: status)
}
```

`a ?? b ?? throw E()` 按 `(a ?? b) ?? throw E()` 处理。左侧非空直接返回，包括 0、false、空串。左侧本身失败时传播原错。未选中分支既不构造错误也不求原因。throw 的操作数可包含普通运算，遇到本层分支冒号、右括号、逗号、下一 case/default 或右花括号停止。在 throw 表达式中，用多重 ?? 或三元作为待抛载荷时要求显式括号，避免 `a ?? throw x ?? y` 产生两种阅读方式。携带 from 时同样适用。

类型推断用内部“无正常出口”标记。正常类型 T 与无出口分支合并为 T。所有分支都抛出时没有后续可达值，允许满足函数的返回路径检查。不可把该标记解释成 null、void 或 object。IL 和 VM 的合并点只从可达前驱接收一个值，抛出路径不压占位值。

<a id="types"></a>

## 3. 类型体系与构造

### 3.1 名称解析

内置错误类型通过现有类型名和调用分派暴露。标识符不升格为关键字。已有局部函数、类、导入别名和模块按原规则优先解析，未解析时才回退到内置类型。已解析但实参错误不能再回退。用户定义的同名类不因拼写获得内置错误的身份。类型化 catch 优先解析可见类型身份，遗留的按名匹配路径单列回归，不能让不同模块的同名业务类互相误捕。未被识别为特殊错误的普通对象沿用现有动态载荷处理方式。

统一的语言层 Exception 契约由运行时描述。宿主 Old8Exception 的 C# 继承关系不需要跟随语言草案调整。类型信息来自共享描述，包含语言名称、父类型、默认码、可构造性、参数及公开成员。解释器、IL、VM、类型推断和 LSP 共用相同数据。不得按 CLR 类型公开构造器列表生成语言 API。位置、节点、宿主异常和请求标识均由运行时提供。

### 3.2 默认关系和备选迁移

| 类型或分组 | 交付决策 | 依据与影响 |
|---|---|---|
| Exception | 语言层统一诊断契约、Wrap 入口和通用兜底 | 兼容动态抛出。首版以 RuntimeError 作为业务继承入口，Exception 不开放宿主构造 |
| RuntimeError、SemanticError | 保留当前两支，均能被 Exception 兜底 | 不把解析错误变为脚本可捕获的运行时错误 |
| ValueError、TypeError、IndexError、KeyError、ZeroDivisionError、OverflowError | 保留 RuntimeError 祖先，支持构造 | 保证旧精确捕获、父类捕获和现有码 |
| ArgumentError | 保留 SemanticError 直接父类，开放参数检查 | [源定义](../../Old8Lang.Runtime/Error/Syntax/SemanticError.cs) 与初稿的 ValueError 父类不同 |
| IOError、NetworkError、HttpError、ConnectionError | 保留 RuntimeError → IOError → NetworkError → HttpError 或 ConnectionError | 避免旧 catch (IOError e) 漏掉网络错误，见 [IO 定义](../../Old8Lang.Runtime/Error/IO/IONetworkError.cs) |
| FileNotFoundError、PermissionError | 保留现有 RuntimeError 关系 | 迁入 IOError 会使更早的处理器截获，推荐显式联合 |
| OperationCancelledError | 沿用现有类型名和 `OPERATION_CANCELLED_ERROR` | [现有取消定义](../../Old8Lang.Runtime/Error/Common/SystemErrors.cs)，不引入另一个 CancellationError |
| AggregateError | 新增 Exception 下的独立可捕获类型，不匹配 RuntimeError | 仅表示一组失败，不能让成员类型冒充集合本身 |
| ArithmeticError、LookupError | 候选中间基类 | 先提供联合捕获。若增加，精确类型和原祖先须继续命中，检查同名旧类和原先永不命中的分支 |
| DirectoryNotFoundError | 候选 IOError 子类 | 只有文件 API 能稳定区分目录与文件缺失时才纳入映射 |

独立取消基类、将 ArgumentError 移入 ValueError、把文件错误迁入 IOError 等均为**需单独评审的破坏性变更**。评估时导出现有每一对“抛出类型 × 捕获类型”的布尔矩阵，给出先后顺序不同的最小脚本，核算新增命中与丢失命中。默认版本不实施这些重挂。

### 3.3 公开构造契约

签名用说明性记号表达，方括号表示可选参数，`T?` 表示允许空。命名实参沿用 `name: value`。

| 调用 | 返回值及约束 |
|---|---|
| `T(message: string [, errorCode: string])` | 新建 T。消息必传，允许空串。省略码使用类型的稳定默认码 |
| `HttpError(message: string, statusCode: int [, errorCode: string])` | 额外暴露只读 StatusCode。状态码须为 100 至 599 的整数 |
| `AggregateError(message: string, errors: list)` | 见 §7。固定默认码 `AGGREGATE_ERROR` |
| `Exception.Wrap(value)` | 见 §4。返回可诊断对象，不主动抛出 value |

基础构造开放清单为 RuntimeError、ValueError、TypeError、IndexError、KeyError、ZeroDivisionError、OverflowError、ArgumentError、NameError、AttributeError、NullReferenceError、InvalidOperationError、NotImplementedError、AssertionError、ImportError、IOError、FileNotFoundError、PermissionError、NetworkError、ConnectionError、TimeoutError、ConfigurationError、StateError、OperationCancelledError。HttpError 和 AggregateError 各自使用专用签名。其他已有错误仍能由引擎产生和捕获，扩展构造清单时逐个验证。禁止将错误流输出函数 `Error(...)` 改为工厂。

- 首参数须为字符串，不自动调用用户 ToStr。错误码须为非空白字符串，保留原大小写。类型错误抛 TypeError，空白码或无效状态码抛 ValueError。未知、重复、缺失参数遵循既有调用诊断，动态调用在运行期按参数错误处理。显式 null 不等于省略参数。
- 老错误码不按名字重新生成。`ValueError` 默认 `VALUE_ERROR`，`RuntimeError` 默认 `RUNTIME_ERROR`。业务类型未指定码时继承最近可构造祖先的默认码。业务 API 希望跨版本稳定识别时显式设置自己的码。
- 构造阶段不采集调用栈，不将构造行当作失败行。源位置取实际抛出处。由引擎产生的错误保留具体失败操作的位置。

### 3.4 业务异常类

```old8
class BusinessError : RuntimeError { }

class PaymentError : BusinessError {
    public OrderId <- ""
    public Amount <- 0
}

err <- PaymentError("余额不足", errorCode: "PAYMENT_BALANCE")
err.OrderId <- "ORD-10001"
err.Amount <- 500

try {
    throw err
} catch (BusinessError e) {
    PrintLine(e.OrderId)
    PrintLine(e.ErrorCode)
}
```

未声明 init 的异常子类透传最近祖先的公开构造签名。显式声明 init 后遵循原有类初始化规则，通过 `super.init(message, ...)` 初始化异常基部一次。需要保证所有正常返回的构造路径都完成初始化。遗漏或重复调用在可静态判断时给诊断，动态路径抛可捕获的构造错误。构造中失败时传播实际失败，不能把半初始化对象交给捕获方。

允许添加业务字段和方法。保留诊断成员名，声明覆盖 Message、Cause、Format 等时诊断指向冲突成员。业务字段通过捕获对象读写，父类 catch 不裁掉子类数据。ErrorCode 不参与继承判断。普通业务类仅因名称以 Error 结尾不会获得这些能力。

<a id="wrap"></a>

## 4. 动态载荷与 Wrap

| 输入 | 普通 catch 变量 | Wrap 的结果 |
|---|---|---|
| 内置或业务异常 | 相应错误对象 | 返回同一对象 |
| 字符串、数值、布尔值 | 原值 | RuntimeError 诊断对象，Value 为原值，ErrorCode 为 RUNTIME_ERROR |
| null | null | 诊断对象存在，Value 为 null，Message 为字符串 `null` |
| 列表、字典、普通类实例 | 同一语言对象 | Value 引用同一对象，不复制和序列化 |
| 已归一的宿主失败 | 语言错误对象 | 使用已有映射，不再产生第二层宿主包装 |

`Value` 是诊断对象上的只读载荷入口。原生错误对象的 Value 为 null。Wrap 包装字符串时以首行作 Message，普通标量用语言稳定显示，集合和自定义对象使用有限长度类型摘要，禁止执行任意用户格式化逻辑。需要显示原值的调用者直接读取 Value。

**记录如何找回。** 每次进入处理器登记原始绑定及抛出记录。Wrap 在当前函数的活跃处理器中由内向外查找，引用按同一实体，标量按同语言类型和同值，null 只匹配 null。重复标量无法从值判断来源，明确采用最近匹配项。需要跨作用域保留来源时，在原 catch 中先 Wrap 并保存对象。无匹配项则创建未抛出的独立包装，不伪造栈帧。不同任务不扫描彼此的处理器。

同一记录的多次 Wrap 共用备注、数据与诊断对象，裸重抛保留记录。将捕获变量重新赋值后 Wrap 使用新值，裸 throw 仍使用原记录。过滤器中的 Wrap 也必须使用该候选对应的记录。匹配失败时移除临时绑定，但不回滚对错误对象的显式修改。

<a id="diagnostics"></a>

## 5. 诊断 API

### 5.1 属性

对语言公开只读属性。Data 允许修改内容，Notes、Frames 和 Errors 返回独立的浅快照，修改列表不影响记录。已有 FriendlyMessage、ToString、Exception 等入口在旧实现可用的范围内保留兼容，不再新增同义成员。

| 成员 | 目标类型 | 内容与缺省值 |
|---|---|---|
| Message | string | 裸首行，去除行尾 CR，不含码、颜色、源码或栈。多行原文仅在主动格式化时使用 |
| Type、ErrorCode | string | 语言类短名、稳定错误码。typeof 与 Type 同源 |
| Cause、Context | Exception? | 显式原因、隐式上下文。无记录时为 null |
| Value | object? | 动态原值，见 §4 |
| Data | dict | 每个对象独立的空字典，按需创建。允许任意语言值 |
| Notes | list | 追加顺序的字符串快照，无备注为空集合 |
| Position、StackTrace | string | 保留原有文本访问，未知为空串 |
| FileName、Line、Column | string?、int、int | 真实可用位置按 1 起算，未知文件为 null，未知行列为 0 |
| Frames | list | 最内层失败点在前，随后是调用者。未抛出为空 |
| Suggestion | string? | 引擎建议或 null，禁止根据文本猜测错误类型 |
| Timestamp、RequestId | string | 保留现有可读取格式。未抛出且无记录时为空串，第一次抛出时确定，裸重抛不重生成 |
| HttpError.StatusCode | int | HTTP 状态码，供 where 判断 |

帧提供 FunctionName、ClassName、ModuleName、FileName、Line、Column、IsAsync。未知名称或文件可空，未知坐标用 0。IsAsync 标识语言异步边界。过滤运行时内部桥接、反射和状态机辅助帧，保留递归调用中真实重复的用户帧。没有调试源映射时给出可用信息，不能虚构文件路径和行号。

### 5.2 方法和输出

| 签名 | 行为 |
|---|---|
| `ToStr() -> string` | 与 Message 一致。PrintLine(error) 使用简短表示 |
| `AddNote(note: string) -> void` | 按调用顺序追加，允许相同内容，不修改类型、消息和错误码。非字符串抛 TypeError |
| `GetChain() -> list` | 可见链快照，见 §1.2 |
| `GetRootCause() -> Exception` | 返回最底层可见错误对象，自身也可能是结果 |
| `Format() -> string` | 便于本地排障的纯文本，不主动打印、不开 ANSI、不执行用户回调 |
| `ToDict() -> dict` | 每次新建结构化摘要，供上层挑选字段。输出约定见下方 |

Format 按类型与码、消息、位置、可用源码片段、帧、建议、备注、原因的次序输出。聚合成员另按输入顺序编号展示，共享同一显示预算。缺失的部分整段省略。显式原因与隐式处理期间失败使用不同连接文字。源码片段只能取已保存的上下文，不能在格式化时按异常中的文件名读磁盘。重复或超深引用要有明确截断提示。建议显示预算为最多 32 层原因、每层 128 帧、总计 64 KiB UTF-8，按字符边界截断并预留标记。预算只约束显示，GetChain 和 Frames 仍提供完整可用数据。

```text
ConfigError [CONFIG_PORT] 配置无效
  loadPort()  config.old8:14:9
原因
  ValueError [VALUE_ERROR] 端口越界
    checkPort()  config.old8:5:9
    备注  配置项 server.port
```

ToDict 固定为以下键，示例省略任何现场内容。Cause 和 Context 分别仅在相应链被选中时输出下一层同结构摘要，其余为 null。Errors 对普通错误为空列表。默认不带 Value、Data、Notes、Frames、文件路径、源文本、RequestId 或完整栈。截断时在被截断节点置 Truncated 为真，停止向下嵌套。对聚合宽度和因果深度共用节点预算，建议最多 256 个节点、32 层。Message 本身仍可能包含业务信息，对外响应由应用按白名单挑选。

```json
{
  "Type": "ValueError",
  "ErrorCode": "VALUE_ERROR",
  "Message": "端口越界",
  "Line": 5,
  "Column": 9,
  "Cause": null,
  "Context": null,
  "Errors": [],
  "Truncated": false
}
```

<a id="guards"></a>

## 6. 参数检查

签名均成功返回 void，失败定位到调用处。先检查参数类型与约束，再判断业务值。域内校验失败统一使用 ArgumentError 和 `ARGUMENT_ERROR`。不增加重复的全局函数。

| 静态方法 | 接受输入 | 失败条件 |
|---|---|---|
| `ArgumentError.ThrowIfNull(value)` | 任意值 | 仅 null 失败。0、false 和空字符串通过 |
| `ArgumentError.ThrowIfEmpty(value)` | 字符串、数组、列表、字典、元组 | 长度或计数为零失败，空白字符串通过，null 为参数错误。其他类型报 TypeError，不枚举惰性序列 |
| `ArgumentError.ThrowIfNegative(value)` | int、double | 小于 0 失败，负零通过。非数值报 TypeError |
| `ArgumentError.ThrowIfOutOfRange(value, min, max)` | 三个数值，按语言数值比较规则提升 | 闭区间外或 min 大于 max 失败。相等边界可用。非数值报 TypeError |

布尔值不作为数字。若宿主传入 NaN，数值检查判为参数错误，防止比较全部为假时误通过。无穷按通常数值顺序比较。所有实参按现有调用顺序各执行一次，错误文本不复制完整用户数据。

<a id="aggregation"></a>

## 7. 聚合错误与异步

### 7.1 构造及查询

```old8
errors <- [ValueError("缺少名称"), TypeError("年龄类型错误")]
throw AggregateError("批量校验失败", errors)
```

手工构造要求非空、可索引的列表或数组，复制成员次序，成员须是语言错误对象。空集合报 ValueError，类型错误报 TypeError，动态值可手工 Wrap。单成员的手工聚合仍为 AggregateError。Errors 返回直接子项快照，Count 为直接子项数。Flatten() 返回新的 AggregateError，按深度优先、从左到右展开聚合子项。保留重复引用和叶子身份，不沿 Cause 展开，不改变原集合。遇到当前遍历路径上的环报 ValueError。使用迭代遍历避免深度溢出。

### 7.2 await Task.WhenAll 的可见结果

等待所有输入结束，按输入槽位收集结果。完成时间不能决定错误次序。输入只枚举一次，重复的任务按多个槽位计算。空输入沿用空成功集合。以下规则仅调整 Task.WhenAll 组合结果，不全局改写每个 await 的行为。

| 结束状态 | 向调用者交付 |
|---|---|
| 全成功 | 保持原有结果集合和输入顺序 |
| 至少一个已取消，零个失败 | 保持组合任务取消状态，await 时呈现 OperationCancelledError |
| 一个失败，可有成功和取消 | 传播该失败的原记录和载荷。手工抛出的聚合也不自动拆开 |
| 两个或更多失败，可有取消 | 一个 AggregateError。Errors 只含失败槽位，原始动态值按各自记录 Wrap |

区分任务状态与恰好抛出同名异常的普通故障。主动 `throw OperationCancelledError(...)` 不凭名字把故障任务改成已取消。取消与真实故障混合时故障优先，取消槽位可从原任务观察。不得将已有的语言 AggregateError 与宿主组合任务的内部包装混淆。跨 await、Join 及回调桥接时保留原始因果链，不把框架生成的 TargetInvocationException 等名称交给语言层。

旧代码若只捕获首个业务错误，多错时需先单独捕获 AggregateError 并遍历 Errors。迁移示例见 §11。组合任务仍应让 Then、Catch、Finally、ContinueWith 观察到一致的终态，不能重复触发回调。

<a id="architecture"></a>

## 8. 实现分层与关键文件

路径用于定位现有代码。建议的新结构均为内部实现选项，不承诺新增同名 C# 公共类型。遵循 [开发流程 §2–4.1](../../Docs/DEVELOPMENT_WORKFLOW.md) 的程序集依赖方向。

| 层 | 现有入口 | 目标职责 |
|---|---|---|
| Core | [Old8Exception、CallStackFrame](../../Old8Lang.Core/Error/ErrorException.cs)、[词法](../../Old8Lang.Core/LangParser/LangToken.cs) | 保持基础位置和诊断独立，不引用语言值。复用 Semicolon、From、Where、Else 等 token |
| Syntax | [TryStatement](../../Old8Lang.Syntax/AST/Statements/TryStatement.cs)、[ThrowStatement](../../Old8Lang.Syntax/AST/Statements/ThrowStatement.cs)、[IVisitor](../../Old8Lang.Syntax/AST/IVisitor.cs) | 保存各子树、位置、类型列表和语法上下文，保持与运行时无关 |
| Syntax 解析 | [块语句](../../Old8Lang.Syntax/LangParser/Parsers/StatementParser.BlockStatements.cs)、[简单语句](../../Old8Lang.Syntax/LangParser/Parsers/StatementParser.SimpleStatements.cs)、[表达式](../../Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs)、[模式分支](../../Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.PatternMatching.cs) | 对应 §2 的 catch 头、throw/from、else、短路与结果分支 |
| Runtime | [ErrorLangValue](../../Old8Lang.Runtime/AST/Expression/Advanced/Other/ErrorLangValue.cs)、[原值异常](../../Old8Lang.Runtime/Compiler/Helpers/LangThrownException.cs)、[ExceptionWrapper](../../Old8Lang.Runtime/Compiler/Helpers/ExceptionWrapper.cs) | 统一错误描述、抛出记录、匹配、绑定、成员、因果快照和任务归一化。历史命名空间不代表程序集归属 |
| 类型推断 | [语句访问器](../../Old8Lang.Runtime/AST/Visitor/TypeInferenceVisitor.Statements.cs)及表达式合并路径 | 区分语句无值和表达式无正常出口，检查联合捕获的公共成员 |
| Interpreter | [语句访问器](../../Old8Lang.Interpreter/Visitors/InterpreterVisitor.Statements.cs)、[现有 Try 扩展](../../Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow/TryStatementRuntimeExtensions.cs) | 普通执行、生成器恢复、动态值和词法处理器状态。新增解释逻辑归解释后端，Runtime 只留共享契约及必要旧适配 |
| Compiler | [throw](../../Old8Lang.Compiler/Visitors/CompilerVisitor.Statements.cs)、[try](../../Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs)、[匹配](../../Old8Lang.Compiler/Helpers/ExceptionHelper.cs) | 普通 IL 与状态机分开处理，统一调用 Runtime 的语义判断 |
| VirtualMachine | [字节码生成](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Exception.cs)、[异常派发](../../Old8Lang.VirtualMachine/VM/VirtualMachine.Exceptions.cs) | 管理受保护地址区间、处理器栈、操作数栈和待执行清理 |
| Runtime 字节码格式 | [指令](../../Old8Lang.Runtime/Bytecode/Core/OpCode.cs)、[异常表](../../Old8Lang.Runtime/Bytecode/Core/ExceptionTableEntry.cs)、[文件](../../Old8Lang.Runtime/Bytecode/BytecodeFile.cs) | 明确编码、版本、写入和读取边界，禁止写入正在执行的现场对象 |
| LanguageServer | [符号表](../../Old8Lang.LanguageServer/Services/SymbolTableBuilder.cs)、[语义分析](../../Old8Lang.LanguageServer/Services/SemanticAnalyzer.cs) | 补全、跳转、作用域、不可达提示、成员签名和错误恢复 |

### 8.1 AST 和解析细节

- 将 catch 四元组逐步替换为有名子句结构，字段为类型标识及各自位置、可选变量、过滤表达式、体与子句跨度。空类型列表表示全匹配。声明弃元和省略变量不能混为一类。禁止把联合类型存成待 split 的字符串。
- TryStatement 增加可空 ElseBlock。Count、索引器和通用遍历按 try、各 catch、else、finally 排列。过滤器及类型位置由子句专用访问处理。排查所有元组解构、构造器调用、AST 克隆、变量扫描、控制流分析和调试器断点。
- ThrowStatement 使用可空操作数，并记录 CauseExpression 和 from 位置。裸重抛不允许附带原因。ThrowExpression 继承 LangExpression，与语句共用有值操作数的解析与生成辅助。Syntax 的 Accept、Position 和 ToString 同步添加。新增节点遵循手写基础 Visitor 和重新生成 Runtime Visitor 的流程，[生成器配置](../../Old8Lang.CodeGen/visitor-codegen.json) 扫描 Runtime，不能指望它替代 Syntax 接口变更。
- 解析栈记录函数边界和活跃 catch 深度。进入嵌套函数时清零，退出及解析恢复时还原。词法器已产生分号 token，应在通用跳过分号之前确定裸 throw。禁止误消费下一个 catch、else、finally 或外层右括号。
- 在条件、分支和嵌套 try 的分析中复用同一套正常出口信息。工具按同一数据推断 else 变量，后端不得各自猜测。语法错误采用现有 SyntaxError 及准确 token，运行时错误走语言错误类型。

### 8.2 Runtime 对象和生命周期

建议拆成三份内部数据，避免把每次抛出的可变现场挂到可共享的业务对象或全局单例上。

| 数据 | 生命周期 | 保存内容 |
|---|---|---|
| 错误主体 | 对象 | 语言类型、原文、默认或显式码、字段、Data、Notes、可选动态载荷 |
| 抛出记录 | 一次传播 | 主体或原值、位置、语言帧、时间、请求标识、Cause/Context 的记录引用、显式抑制位 |
| 处理器状态 | 逻辑调用帧内的一次处理 | 当前记录、原绑定、上一个处理器、作用域恢复信息、待交付完成状态、挂起位置 |

匹配和公开成员读取先看活跃记录，再看该语言引用保留的记录，最后回到未抛出的主体。捕获引用可用带记录的语言值视图保存，业务相等性和字段访问按底层主体比较。显式再抛同一主体得到新记录，早先保存的捕获引用仍能查询原位置。多任务复用同一主体时现场互不覆盖。Data 和业务字段仍按普通共享对象规则处理，用户并发写入不隐式获得新同步语义。

归一化顺序为内部控制信号排除、已知反射包装解包、原始载荷保留、已有语言错误复用、已有宿主映射。只解开框架明确声明的透明边界，不递归剥去每个 InnerException。不得将未获准映射的宿主致命失败变成可吞掉的普通错误。绑定、typeof、成员调用和类型匹配使用同一语言类型标识。

记录随逻辑调用帧或状态机保存。退出候选和处理体时在可靠的清理路径弹出。不同宿主、线程、并行任务和交错迭代器之间无共享“当前异常”变量。引用只保留必要帧信息，不持有整个作用域、源文件或任务树。普通无错路径不创建堆栈文本、链、字典、备注列表和聚合对象。

<a id="backends"></a>

## 9. 后端执行策略

### 9.1 共用状态转移

```text
进入保护区
  在内层保护区执行 try
  若发生语言失败
    保存原记录
    依次检查类型、临时绑定、过滤条件
    拒绝候选时撤销临时绑定并恢复原记录
    未选中则继续传播原记录
    选中后执行一次 catch，退出时恢复处理器
  仅 try 正常落底时执行 else
退出保护区
  如有 finally，保存待完成状态，执行一次清理，按优先级交付
```

不能用“没有待处理异常”判断是否进入 else，因为被 catch 处理后的状态也可能正常。应记录 try 自身是否自然落底。完成状态至少区分正常、返回值、循环目标、待传播记录和临时挂起，最后一项不会触发退出清理。

### 9.2 解释执行

现有 VisitThrowStatement 对错误值和普通值分流。两条路径均需记录语句位置并复用归一化逻辑。现有 RunStandard、RunWithGeneratorContext 与 FindMatchingCatchBlock 涵盖两种执行方式。将“选中块”扩展到“选中子句与待恢复绑定”，避免 manager.Set 永久覆盖旧名。过滤器的 try 范围仅包条件求值，不能吞掉处理体错误。生成器保存当前阶段、候选序号和已执行清理，恢复时不重入过滤器、不重复添加备注或执行 else。

### 9.3 IL 和状态机

- 普通方法使用外层 try/finally 包住内层受保护 try/catch 和外置 else。正常边经 leave 落到 else，处理器成功边跳过 else。return、break、continue 依据目标退出层数跳转，跨异常区不得直接 ret 或普通跳转进入处理器。
- 可在 CLR 原 catch 合法范围内使用 Rethrow 保留宿主现场。移出 catch 的异步处理体和生成器恢复点使用已保存的原记录及适用的宿主传播机制。禁止把重抛降级为重新构造异常或只传字符串。
- 统一检查推断为 object、ExceptionWrapper、语言值和业务实例的路径，防止装箱后再次包装。联合候选共享一次绑定及过滤判断，失败分支不残留栈值。显式 throw 的值和原因按顺序放入临时槽，保证发生第二次求值失败时没有残留状态。
- [异步状态机](../../Old8Lang.Compiler/AsyncGeneration/AsyncStateMachineGenerator.cs) 与 [await 降低](../../Old8Lang.Compiler/AsyncGeneration/AsyncExpressionAwaitLowerer.cs) 要遍历新增子树，保存未完成操作数、记录、阶段和 else 所需变量。`value ?? throw MakeError(await detail())` 仅在选中右侧后挂起。拒绝过滤器挂起时给源码位置。
- 对无正常出口路径验证条件分支汇合栈、局部槽位、异常区域嵌套和返回值转交。不得以动态调度到解释器作为 IL 回退。

### 9.4 VM 和持久化

现有异常表有 try、catch、finally 的起止范围，生成器中另有逐项类型检查。建议多类型仍生成多次检查加一次绑定，失败跳至下一候选。把 else 放在同层 catch 的保护范围之外、外层 finally 的保护范围之内。若当前区间不能直接表达，生成嵌套的只清理区和只捕获区。检查异常派发与快速路径对 catch、else 中失败的判定一致。

| 概念操作 | 正常输入栈 | 约束 |
|---|---|---|
| 现有有值抛出 | 载荷 | 消费 1 项，无正常后继，保留原语义 |
| 重新传播 | 空 | 从当前处理器取记录，不能从已被重赋值的局部取 |
| 带原因抛出 | 载荷、原因 | 先弹原因再弹载荷，空原因保留显式抑制位 |
| 候选拒绝 | 条件结果 | 恢复候选前栈深和局部绑定，原记录仍可继续匹配 |
| 离开处理器 | 待完成状态保存在帧内 | 清除本层记录并恢复上一层，挂起时不清除 |

优先复用可表达的指令与分支。需要新操作时追加独立操作码，不重排已有数值，不改变旧 Throw 的操作数个数。同步核对指令大小、反汇编、跳转修补、校验器、源映射、优化器及恢复路径。异常展开恢复当前帧基准栈深，保留调用方早先压入的其他实参。

**格式决策。** 当前 BytecodeFile 的主次版本为 1.2，读取条件拒绝不同主版本和更低次版本，不能依靠提高次版本阻止旧加载器误读。若完全复用旧编码和语义则保留 1.2。若出现新指令、异常表布局变化或旧加载器无法理解的必须语义，建议写 2.0，并让新读取器显式分开支持已验证的 1.2 与 2.0。旧读取器须在执行前拒绝 2.0，未知版本不猜测。发行前保留旧编译产物或源码以便回滚。严禁仅修改版本常量而丢失已支持的读取路径。

### 9.5 任务、工具及文档

- TaskLangValue.WhenAll、TaskClassLangValue、IL 的 StaticClassCompiler 和 DotOperatorILHelper 及 VM 静态类分派都须确认实际入口。共享收集器以输入槽位和任务终态工作，不能让 ContinueWith 访问取消任务的 Result 造成二次失败。状态机、任务值和命令行未捕获边界不得再次折叠聚合对象。
- LSP 对联合类型提示共同成员，对具体自定义异常提供继承成员和业务字段。无类型 catch 提示动态值及 Wrap。补全覆盖 where、else 可见变量、构造命名参数、根因查询与参数检查。跳转使用类型声明位置。半输入的 `catch (A |`、`throw X from` 不能破坏后续文档分析。
- 正式文档实施时同步现有 EBNF、语法 §5.11、API 参考、模式矩阵 §10 和相关异步限制。CHANGELOG 仅写语法与 API 的可见差异。方案进度保留在本目录。

<a id="decisions"></a>

## 10. 方案比较与取舍

| 问题 | 备选 | 推荐及理由 |
|---|---|---|
| 所有捕获变量是否强制包装 | 统一对象、保留原值并按需包装 | 保留原值。旧判断、索引和引用身份可继续工作 |
| 如何绑定原因 | 构造器增加 inner 参数、throw from | 选择 from，使已有实例和普通载荷也能声明因果，避免两个入口 |
| 过滤器如何实现 | 依赖 CLR 搜索阶段、语言层有序判断 | 三模式使用相同可观察顺序，不承诺 CLR 特有的跨帧展开时点 |
| 诊断现场存放位置 | 全局变量、只挂异常对象、调用帧持有抛出记录 | 选调用帧，避免相同载荷在重入、挂起或不同任务间串用 |
| 批量失败展示 | 首个错误、按完成时间、按输入次序 | 选输入次序，可稳定复现并保留所有失败 |
| 结构化输出 | 任意对象递归导出、固定摘要 | 选固定摘要，避免副作用、循环引用及意外输出原始数据 |

<a id="migration"></a>

## 11. 升级示例与风险处置

| 旧代码意图 | 推荐迁移 | 何时需要处理 |
|---|---|---|
| 仅记录后继续传播 | 将 catch 末尾的 `throw e` 改为裸 `throw` | 希望保留首次抛出位置时。若曾重赋 e，不可机械替换 |
| 对未知载荷读取 Message | `err <- Exception.Wrap(e)` 后读 `err.Message` | 抛出源可能是字符串或 null 时 |
| catch 外继续用同名变量 | 在 try 前声明不同名字，在命中分支中显式赋值 | 基线发现依赖候选绑定泄漏时 |
| 过滤函数抛错必须可见 | 把过滤调用放入处理体，条件不满足则裸 throw | 原脚本依赖过滤器失败覆盖原异常时 |
| 处理取消 | 更早写 `catch (OperationCancelledError e) { throw }` | 通用 RuntimeError 处理器不应吞掉取消时 |
| 文件缺失和 IO 统一恢复 | `catch (FileNotFoundError \| IOError e)` | 兼容现有继承树 |
| 捕获批量任务首错 | 增加独立 AggregateError 处理器，检查 Errors 或 Flatten().Errors | 启用多任务聚合契约时 |

```old8
try {
    await Task.WhenAll(tasks)
} catch (OperationCancelledError e) {
    throw
} catch (AggregateError group) {
    for item in group.Flatten().Errors {
        PrintLine(item.ErrorCode)
    }
    throw
} catch (e) {
    PrintLine(Exception.Wrap(e).Message)
    throw
}
```

涉及旧行为改变的项目均先执行基线复核。若不能证明兼容，保留原版本对应行为，单独提交迁移决定。新能力不自动放宽现有异步、生成器或外部互操作的可用范围。
