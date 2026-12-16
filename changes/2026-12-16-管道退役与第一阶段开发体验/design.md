# 方案一详细设计

[范围](spec.md) · [批次](plan.md) · [清单](task.md) · [测试](test.md)

## 1. M1、M2 · 链式 API 的精确契约

下表用 `L<T>` 表示同步惰性序列，`A<T>` 表示异步序列，`Task<T>` 表示等待后的结果为 T。这些是设计记号，不要求第一阶段新增可书写的泛型类型名。`s` 为来源，`l` 为 `s.AsLazy()`，`a` 为 `s.AsAsync()`。表中竖线管道省略，原全局函数的第一个参数即原管道左值。

### 1.1 接收者与求值策略

| 输入 | 推荐入口 | 约束 |
|---|---|---|
| 数组、列表、范围、同步生成器 | `s.AsLazy()` | 捕获来源一次，不预读、不复制、不缓存元素。来源表达式自身原有的求值成本不改变 |
| 圆括号惰性推导式、已生成的 L | `l.Where(p)` 等直接调用 | `AsLazy()` 幂等，不得绕过单次消费保护 |
| 同步来源转异步 | `s.AsAsync()` 或 `l.AsAsync()` | 转换本身不调度工作、不创建缓冲区、不消费来源。消费按现有异步运行时规则逐项适配 |
| 异步生成器、异步操作结果 A | `a.Buffer(4)` 等直接调用 | `AsAsync()` 幂等，不允许隐式阻塞转 L。只向既有可异步枚举的来源开放 |
| 普通列表的 `.Where`、`.Select`、`.Take` 等 | 保留原实现 | 仅在明确惰性接收者上选择新实现。原有别名、大小写、错误和立即求值均保持 |
| 字典、字符串、通道句柄、第三方对象 | 按原全局函数实际支持范围逐项验证 | 不依据 CLR 的 `IEnumerable` 或整数资源 ID 自动推断为序列。未证明可迁移时保留原调用 |

方法查找复用现行原生成员与扩展方法优先级。新入口可能遮蔽用户已有的同名扩展。过渡版先对导入范围做冲突检查，存在竞争绑定时给出明确的旧目标和新目标，保留原调用并阻止批量修改。对动态接收者，运行时依据真实值分派，不根据方法名全局重写。空接收者普通访问保持原错误；显式 `?.` 才短路。无法证明输入非空时，自动迁移保留原全局调用以免改变错误时机。

### 1.2 同步操作逐项对应

| 原入口 | 链式签名 | 结果 | 必须保持的行为 |
|---|---|---|---|
| `Where(s, predicate)` | `l.Where(predicate)` | L<T> | 逐项过滤，仅接受 bool 结果，消费到非法项才报错 |
| `Select(s, selector)` | `l.Select(selector)` | L<U> | 每个实际消费的元素投影一次，保留 null 结果 |
| `SelectMany(s, selector)` | `l.SelectMany(selector)` | L<U> | 按输入与内层顺序展开，短路时释放内外枚举器 |
| `Take(s, count)` | `l.Take(count)` | L<T> | 非负整数，0 不读取上游，到上限立即停止 |
| `Skip(s, count)` | `l.Skip(count)` | L<T> | 非负整数，超出长度得到空序列 |
| `ToList(s)` | `l.ToList()` | list<T> | 终结操作，按顺序消费，重复来源每次独立物化 |
| `Any(s)`、`Any(s, predicate)` | `l.Any()`、`l.Any(predicate)` | bool | 空源 false，首个命中短路，区分省略谓词和显式传 null |
| `Fold(s, accumulator)` | `l.Fold(accumulator)` | 累积值 | 无初值，首项作初值，单项不调回调，空源沿用原错误 |
| `ForEach(s, action)` | `l.ForEach(action)` | void | 立即顺序消费，动作失败后停止，不把 void 改成 null |

示例中 `Read` 返回同步生成器，`valid`、`project` 是带注解的函数。

```old8
// 过渡期对照
before <- Read() |> Where(valid) |> Select(project) |> Take(2) |> ToList()

// 目标写法
after <- Read().AsLazy()
    .Where(valid)
    .Select(project)
    .Take(count: 2)
    .ToList()
```

比较两版时使用独立但等价的来源，不能在同一个单次生成器上连续运行两版。对 `Where(s,p)` 和 `s.AsLazy().Where(p)` 测量回调和读取次数。不能用 `s.Filter(p)` 或列表直接点 `Where` 代替惰性语义。

### 1.3 异步操作逐项对应

| 原入口 | 链式签名 | 结果 | 必须保持的行为 |
|---|---|---|---|
| `ParallelMap(s, callback, concurrency, capacity, ordered)` | `a.ParallelMap(callback, concurrency, capacity, ordered)` | A<U> | 四个显式参数均必填，回调返回任务。两个上限均为正整数，ordered 为 bool |
| `Buffer(s, capacity)` | `a.Buffer(capacity)` | A<T> | 满载停止读取，释放时结束自建生产者并观察异常 |
| `WithCancellation(s, token)` | `a.WithCancellation(token)` | A<T> | 继续接受现有 `CreateCancellationTokenSource()` 资源标识，链接取消，不接管调用方资源 |
| `ToListAsync(s)` | `a.ToListAsync()` | Task<list<T>> | 调用即启动消费，显式 await 得到列表 |
| `ForEachAsync(s, action)` | `a.ForEachAsync(action)` | Task<void> | 按交付顺序逐项等待动作，首个失败后停止 |

```old8
async func idAsync(v:int) -> int { return v }
async func run() -> void {
    factor <- 2
    seq <- (x * factor for x in [1, 2])
    factor <- 10
    res <- await (seq.AsAsync()
        .ParallelMap(idAsync, concurrency: 2, capacity: 4, ordered: true)
        .ToListAsync())
    Assert.Equal(10, res[0])
    Assert.Equal(20, res[1])
}
await run()
```

- 建链时校验参数，回调计数应为 0。每次消费创建独立会话，原来源的一次性限制仍生效。`AsAsync()` 不隐式引入 `Buffer` 或 `ParallelMap`。
- `concurrency` 限制活动回调，`capacity` 限制已接收未交付项。两者独立，容量可小于并发。验证单个阶段的上限，不能把多个缓冲阶段的总量算作同一阶段。
- `ordered: true` 按输入顺序交付，false 按完成顺序交付。保持原始异常，区分外部取消与内部失败。清理失败不得遮盖已有主异常，仅清理失败时按原协议上报。
- 混合链在同步到异步处只转换一次。异步回到同步需显式等待终结操作。不会自动等待回调之外的普通 Task，也不自动关闭外部 Channel。

### 1.4 实现分层

1. 在 `Old8Lang.Runtime/InstanceMethods/Core/` 的注册与重载路径检查现有接收者分类。为 L、A、可转换来源提供最小分类信息。设计一份操作描述，含稳定标识、接收者范围、形参名、必选数、返回形态、惰性或终结标记及回调结果要求。全局与实例共享描述，实例签名剔除 source，禁止再次传入 `source:`。
2. 在 `Old8Lang.Runtime/GlobalFunctions/Implementations/` 的两组全局函数中提取可共享的值级操作。实例实现放在 `Old8Lang.Runtime/InstanceMethods/Implementations/`。已求值的接收者不能作为原始表达式再次访问。回调按原作用域执行，原始参数按源码顺序求值一次，再完成命名参数重排。若当前全局版对乱序命名参数有模式差异，记录对照并限制自动改写。
3. 解释器用 `LazySequenceLangValue`、`AsyncSequenceLangValue` 和当前管理器。IL 基于 `NativeLazySequenceValue`、`NativeAsyncSequenceValue` 发出原生调用，类型推断把实际结果传给下一个点号。VM 复用原生序列运行时、调用钩子与来源枚举钩子。不能为了链式调用将对象转为列表，不能回退解释。
4. 共享算法复用 `LazySequenceOperations`、`NativeLazySequenceRuntime`、`AsyncSequenceRuntime`、`NativeAsyncSequenceRuntime`。注意 `NativeAsyncSequenceValue` 同时可被同步枚举，分派时先判异步身份。保证类型擦除后的 object 接收者可正确分派或给出可解释错误。
5. LSP 从相同签名来源生成补全、悬停和签名帮助，展示求值方式、是否能重复消费、必要的 await。多行点链统一缩进，注释与空白保留。验证换行点号与独立语句、浮点字面量的边界。
6. Core 处理词法与位置，Syntax 仅负责解析和语法树，Runtime 处理值和公共契约。三个后端互不引用。若创建派生作用域须传宿主目录。新增官方模块只能经 Hosting 装配。本方案不新增官方模块作为链式迁移的依赖。

## 2. M3、M4 · 源码迁移与物理删除

### 2.1 迁移规则

过渡版利用旧 AST 的左结合结构从内向外转换，先解析符号与调用目标，再选择下表的改写。对转换后的源码重新解析，核对符号身份、求值轨迹和类型。禁止用正则批量替换。

| 旧表达式 | 推荐改写 | 条件 |
|---|---|---|
| `x \|> f`、`x \|> f()` | `f(x)` | f 确认为稳定函数声明，未改变查找顺序 |
| `x \|> f(b: 3)` | `f(x, b: 3)` | 保留命名、默认与重载选择 |
| `x \|> f \|> g` | `g(f(x))` 或分步局部变量 | 仅稳定目标可直接内嵌 |
| `s \|> Where(p) \|> Take(2)` | `s.AsLazy().Where(p).Take(2)` | 已绑定标准库、来源适配可证明且无同名冲突 |
| `l \|> ParallelMap(cb, 2, 4, true) \|> ToListAsync()` | `l.AsAsync().ParallelMap(cb, 2, 4, true).ToListAsync()` | 保留原有 await 和括号 |
| `x \|> c.plusOffset(3)` | 先 `tmp <- x`，再 `c.plusOffset(tmp, 3)` | c 仍是 this。不得写成 `x.plusOffset(3)` |
| `5 \|> double` 且 double 被用户函数遮蔽 | `double(5)` | 保留原用户定义，禁用内置转换捷径 |
| `flag ? a : b \|> f` | `f(flag ? a : b)` | 保留原三元整体为左值，`??` 同理 |

**保留求值顺序。** `Read() |> Factory().Add(Arg())` 的迁移需先运行 Read，再运行 Factory，最后运行 Arg。直接写 `Factory().Add(Read(), Arg())` 会提前求接收者。应在同一控制流内生成不冲突的临时名，并保留 this。左侧抛错时后两者均不能执行。遇到 `?.` 时左值仍先求值，空接收者只跳过随后显式参数。

**拒绝自动迁移的场合。** 动态函数变量可能被左值改写、目标重载不确定、有同名扩展、来源可能为 null、注释边界不清、需要把临时量提升到短路表达式或循环体外、顶层会暴露新名字时，仅给出手工步骤。优先保持原控制流内的普通调用；不得复制副作用表达式。字符串常量、注释、DSL 正文和未启用预编译分支不做文本改写。

**工具交付。** 过渡期提供 LSP 弃用诊断、逐处预览与安全快速修复。保存版本号和源范围，版本过期时撤销建议。命令行用户按迁移表处理并用 `-s` 验证。最终版移除旧 AST 依赖的修复，保留迁移说明和定位提示。没有自动改写用户目录的发布步骤。

### 2.2 删除清单

| 层 | 改动与保留项 |
|---|---|
| Core | 检查 `LangToken.cs` 两处 `\|>` 识别与 `LangTokenType.Pipeline`。退役后可在代码词法上下文给相邻字符专用非法运算符诊断，错误码 `SYNTAX_ERROR`，定位竖线。保留 `Pipe`、`\|\|`、`>` 及字符串内容。核对令牌数值是否进入持久格式 |
| Syntax | `ExpressionParser.cs` 移除最低优先级循环，表达式入口回到三元；检查 `StatementParser.Main.cs`、`StatementParser.SimpleStatements.cs`。删除 `PipelineExpression`、`PipelineCallLowering`、手写 `IVisitor` 方法 |
| Visitor | 移除 `InterpreterVisitor.Pipeline.cs`、`CompilerVisitor.Pipeline.cs`、`BytecodeVisitor.Pipeline.cs`、`TypeInferenceVisitor.Pipeline.cs`。同步 `AsyncExpressionAwaitLowerer.cs` 和 `AsyncStateMachineGenerator.cs` 中的专用分支 |
| 生成物与兼容 | 从 `Old8Lang.CodeGen` 预览后重生成，审阅差异。检查公共 Visitor 接口变化对扩展编译的影响。若旧字节码只含已有指令，验证可加载；若有不兼容则明确版本拒绝并要求重编，禁止静默误读 |
| 工具 | VS Code 的 `old8lang.tmLanguage.json` 同一正则还包括 `??` 和 `?.`，只移除管道分支并调整名称。复查语言服务器、桌面语法高亮、格式化、片段、DAP 和诊断恢复 |
| 测试 | 见 [M3 语料台账](plan.md#2-语料迁移台账)。退役 `SYN-OP-009` 的正向支持条目和悬空引用，保留独立的负向兼容测试。不可按文件名 Pipeline 批量删流水线测试 |
| 文档 | 修改 `Old8Lang.ebnf`、语法 `4.1/4.11`、`MODE_SUPPORT`、`API_REFERENCE` 与示例。检查后续 DSL 锚点。CHANGELOG 新增日期节记录使用者可见的破坏性变更，保留历史记录 |

## 3. 第一阶段语法与 API 规范

### 3.1 D1、D2、D3 · 目标求值与安全访问

```old8
profile.name ??<- LoadName()
first <- users?[0]?.name ?? "Guest"
items[NextIndex()] += Delta()
account.balance -= amount
```

- 建议文法为 `assignable ("??<-" | "+=" | "-=" | "*=" | "/=" | "%=") expression`，仅语句位置。`assignable` 限已有可写名字、普通成员和单项索引。禁止未声明变量、只读目标、弃元、解构、切片和安全访问链。普通 `<-` 可继续创建变量。`??<-` 不返回表达式结果。
- Core 最长匹配，`??<-` 先于 `??` 和 `<-`，仅相邻的 ASCII `?[` 可作安全索引。兼容 `?.`、`++`、`--`、`->`、比较和注释。专门回归旧写法 `flag?[1]:[2]`。在同一表达式层发现完整三元时优先保留旧义，使用括号消除歧义。`flag ? [1] : [2]` 始终为三元。不能靠搜索任意冒号判断，跳过字符串、字典、切片和嵌套括号。
- 解析器在 `StatementParser.Assignment.cs` 和表达式后缀入口处理。抽象出可写目标的准备、读、写三个步骤。变量绑定或接收者先求值，索引再求值，读取一次旧值，按需计算 RHS，执行原二元运算及写回检查，最后至多写一次。中间出现异常停止后续步骤，不承诺回滚用户回调已执行的外部副作用。
- `??<-` 仅语言 null 触发写回，`0`、`false`、空串不触发。缺失键仍按普通读取报错。`+=` 沿用现有 `+` 与运算符重载，列表拼接后重新绑定，不新增原地修改。其余运算沿用数值、除零和类型检查。异步 RHS 挂起前保存目标和旧值，恢复不重算。
- `a?[i]` 与普通索引同优先级，仅保护一次。接收者空则不算 i，非空沿用负索引、字典缺键、用户 `_getitem` 与越界语义。首版不增加安全切片。IL 合并非空值类型与 null 时正确装箱。赋值目标使用 `_setitem`，不得重复调用 getter。

### 3.2 D4 · 表达式函数体

```old8
func Square(x:int) -> int => x * x
func PrintId(id:int) -> void => PrintLine(id)
extension string {
    func Normalized() -> string => this.Trim().ToLower()
}
```

`=>` 紧随具名签名或返回注解，单个表达式按现有换行边界结束。首版要求显式 `func`，允许普通函数、普通方法和扩展方法。保留现有无 func 的块函数、Lambda `->`、switch 分支、接口声明、默认参数和 where 约束。不扩展构造函数、生成器、异步函数或赋值语句体。第二阶段计算属性独立解析。

解析成与单 return 块等价的 AST，并保存箭头和表达式源范围供断点及格式化使用。显式 void 必须是无值调用，执行后隐式结束。缺失返回注解沿用现有推断，IL 无法证明时要求补注解。验证空体、额外语句、返回值不匹配和递归。

### 3.3 D5 · 模式进入 if

```old8
if value is text:string and text.Length > 0 {
    PrintLine(text)
}
if user is {name: n, age: a} and a >= 18 {
    PrintLine(n)
}
if xs is [head, ..tail] {
    PrintLine(head)
}
```

复用 `PrimaryParser.PatternMatching.cs` 的类型、属性和列表模式。`is Type`、`is null`、`is not` 和 `isnot` 仍走原逻辑。新增判别入口仅限 if/elif 条件，类型绑定必须带 `name:Type`。对象缺字段或列表长度不匹配为 false。整个模式成功前将捕获放在临时环境，失败不泄漏，成功后仅在确定成功的后续 and 项和当前分支可见。

首版拒绝在 or、xor、否定和分支外读取不一定存在的名字。重复绑定、覆盖现有同作用域变量报明确诊断。`_` 不建符号。先按现有逻辑优先级构树，再判各路径的可见集，不能擅自改变 and/or 的结合关系。LSP 在成功路径提供成员、类型、定义和重命名，第三阶段再推广通用流分析。

### 3.4 D6、D11 · 模板和多行字符串

| 形式 | 建议规则与验收 |
|---|---|
| `$"{price:F2}"` | 固定小数，19.9 得到 `19.90`。首版 F、P 支持数值，D、X 只接受整数。格式字母后精度 0–99，确定性文化设置，百分号紧邻数字 |
| `$"{id:D6}"`、`$"{id:X}"` | 42 对应 `000042` 和 `2A`。类型不适用时返回语言错误 |
| `$"{name,-12}"`、`$"{price,10:F2}"` | 宽度为常量整数，负左正右，先格式化再补空格，不截断。按现有字符串长度单位计宽，限制绝对值不超过 4096 |
| `$"{(ok ? x : y):F1}"` | 仅在插值顶层拆分对齐和格式，先完整解析表达式。回归三元、命名参数、切片、字典、嵌套调用及 `{{`、`}}` |
| `"""…"""` | 多行原始文本，首尾定界符独立一行，按闭合行缩进逐行移除共同前缀。空白行归空，非空行缺前缀则定位报错。内部反斜线保真，换行规范为 LF |
| `$"""…"""` | 先去缩进，再按模板规则解析插值，保留原行号映射，双花括号转义。首版正文不允许连续三个引号 |
| `dsl id """…"""` | 优先走原有 DSL 专用路径，不去缩进、不规范换行、不插值。正文出现 `\|>` 保持原文 |

入口为 Core 词法和 `PrimaryParser.StringTemplate.cs`。保留无格式旧模板的原有输出，新增格式统一走 Runtime 的受限格式器，不向用户暴露宿主任意格式调用。非法说明符在能静态识别时解析失败，运行时类型不适用报 `TYPE_ERROR`。每个插值从左向右只求值一次。

### 3.5 D7 · nameof

`nameof(User)`、`nameof(User.name)`、`nameof(local)` 返回末段源码符号名。只解析名字和可证明的点链，类型成员可按声明查找，无需构造实例。拒绝调用、索引、字面量、任意运算和不可证明的动态成员。不得执行 getter、模块初始化或用户代码。未定义符号依现有名字错误规则处理。使用上下文语法，先扫描同名函数，存在旧名冲突时保留原绑定并提供迁移提示。重载组共享一个名字，重命名时连接到声明身份，普通字符串不跟随。

### 3.6 D8、D9 · 安全转换与文本

下表均为建议新增。签名里的可选参数用文字说明，`T?` 表示可空结果。旧 `ToInt/ToDouble/ToBool` 不改变。

| 入口 | 返回与边界 |
|---|---|
| `s.ToIntOrNull()`、`s.ToDoubleOrNull()`、`s.ToBoolOrNull()` | 分别为 int?、double?、bool?。先 Trim，空串或格式错误返回 null。十进制整数可带符号，拒绝分组符及越界；浮点允许小数点和指数，拒绝非有限结果；布尔只接受忽略大小写的 true、false |
| `s.TryToInt()`、`s.TryToDouble()`、`s.TryToBool()` | 与上一行共用解析器，成功 `(true, value)`，失败 `(false, null)`。不得吞掉调用者异常。null 接收者请用安全访问 |
| `IsNullOrEmpty(value)`、`IsNullOrWhiteSpace(value)` | 只接受 string 或 null，null 均返回 true。空格对前者为 false，对后者为 true |
| `s.IsBlank()`、`s.EqualsIgnoreCase(other)`、`s.ContainsIgnoreCase(part)` | 空串也算空白。比较采用不依赖区域设置的序号忽略大小写规则 |
| `s.RemovePrefix(prefix)`、`s.RemoveSuffix(suffix)` | 精确匹配仅移除一次，未匹配或空前后缀返回原串 |
| `s.SubstringBefore(separator)`、`s.SubstringAfter(separator)` | 按首次匹配切分，分隔符不存在返回原串，空分隔符报 `ARGUMENT_ERROR` |
| `s.Lines()`、`s.Indent(count)` | 识别 CRLF、LF、CR，Lines 保留末尾空项，空串得到一个空项。Indent 给每个非空行加空格并保留原换行，负数报错 |
| `s.Truncate(maxLength)` | 非负上限，0 返回空串，不额外加省略号。按 Unicode 文本元素截断，测试组合字符和表情 |

### 3.7 D10 · 字典安全操作

| 入口 | 缺失 | 存在（含 null） |
|---|---|---|
| `d.GetOrNull(key)` | null | 返回原值 |
| `d.TryGetValue(key)` | `(false, null)` | `(true, value)` |
| `d.TryAdd(key, value)` | 插入，true | 不覆盖，false |
| `d.TryRemove(key)` | `(false, null)` | 移除，`(true, oldValue)` |
| `d.GetOrAdd(key, factory)` | 调用零参工厂一次，成功后写入并返回 | 返回原值，不执行工厂体 |

键比较、类型约束、枚举顺序遵循现有字典。工厂失败时该操作不插入，若工厂自己写入同键则二次检查并保留已有值。普通字典不承诺跨线程原子性。`GetOrElse(key, defaultValue)` 与旧别名 `TryGet` 保持双参数和值实参求值规则。`MapValues`、`FilterKeys` 放到第二阶段集合批次。

## 4. 文档与诊断契约

新增语法在 Grammar 和 EBNF 各有一处正式定义。API_REFERENCE 按接收者区分同名方法与全局函数。MODE_SUPPORT 按实际三模式证据更新。诊断需包含出错运算符、成员或参数的源码范围、稳定错误码和一条可执行的替代建议。过渡版提示不污染 stdout。各后端沿用现有错误层级，禁止将宿主异常消息作为唯一断言。
