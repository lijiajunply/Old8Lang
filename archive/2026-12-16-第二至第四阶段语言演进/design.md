# 方案二详细设计

[范围](spec.md) · [交付批次](plan.md) · [清单](task.md) · [测试](test.md)

## 0. 已有能力核对与增量边界（2026-12-16）

核对当前工作树中的文档、注册表、Parser、运行路径和测试。下表“未发现”指没有找到用户可调用的语言实现，不把 C# 内部同名类型、CLR 互操作能力或其他 change 的目标当成已交付。只有本目录 test.md 记录的回归是此次实测；其余为源码核对，未据此改写三模式支持矩阵。

| 项 | 现状与证据 | 本方案处理 |
|---|---|---|
| B1 | const 已有，见本节下方语料；[Parser](../../Old8Lang.Syntax/LangParser/Parsers/) 与 [Syntax AST](../../Old8Lang.Syntax/AST/) 未发现 get/set/init 属性声明节点或访问器解析 | const 复用；属性仍是新增 |
| B2 | 上述 Parser / AST 未发现对象初始化器、required 成员语法；已有 init 构造器不等于 init 访问器 | 保留初始化器和 required 增量 |
| B3 | 未发现 record 声明及记录 with 复制实现；[模式矩阵](../../Docs/MODE_SUPPORT.md#4-表达式)已有对象/列表/元组结构模式，[类头](../../Docs/Old8Lang_Grammar.md#575-mixin混入)的 with 已用于 mixin | 复用解构、模式、JSON 和类基础，只补记录身份、生成成员与复制等契约 |
| B4 | [Parser](../../Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.LambdaAndTuple.cs) 已解析命名/混合元组，[TupleLangValue](../../Old8Lang.Runtime/AST/Expression/Value/Collections/TupleLangValue.cs) 保存名称并按名称访问；[IL](../../Old8Lang.Compiler/Visitors/CompilerVisitor.ExpressionsAndValues.cs) 生成 ValueTuple，[VM](../../Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Values.cs) NewTuple 仅带元素数量，当前路径未传字段名 | 从“新增命名元组”改为跨模式元数据补齐；保留旧混合语法 |
| B4 展开 | [现有 Parser 测试](../../tests/Old8Lang.Tests.Parser/Statements/SpreadRestAndStructuralPatternSyntaxTests.cs) 明确拒绝调用实参展开；[矩阵](../../Docs/MODE_SUPPORT.md#4-表达式) 的 ... 仅覆盖集合字面量 | 调用实参展开仍新增；不重做字面量展开、params 或命名参数 |
| B5 聚合/排序 | [API §3.5–3.7](../../Docs/API_REFERENCE.md#35-高阶方法generic适用于列表等集合)、[注册表](../../Old8Lang.Runtime/InstanceMethods/Core/InstanceMethodInitializer.cs) 已有 Sum/Min/Max(selector)、SortBy、GroupBy、Distinct、ToDict；[SortBy](../../Old8Lang.Runtime/InstanceMethods/Implementations/Generic/LangListSortByMethod.cs) 已稳定键排序，LINQ 多键排序/分组已有[矩阵证据](../../Docs/MODE_SUPPORT.md#三种模式跨模式语义核对表2026-11-28-校正) | 删除 SumBy 别名；排序只增惰性排序计划与 ThenBy 链式契约。MinBy/MaxBy 返回原元素，仍保留 |
| B5 安全索引/字典 | [ElementAtOrDefault](../../Old8Lang.Runtime/InstanceMethods/Implementations/List/ListElementAtOrDefaultMethod.cs)、[DictMap](../../Old8Lang.Runtime/InstanceMethods/Implementations/Dictionary/DictMapMethod.cs)、[DictFilter](../../Old8Lang.Runtime/InstanceMethods/Implementations/Dictionary/DictFilterMethod.cs) 已覆盖主要用途；后二者回调失败会保留原项 | 删除集合 GetOrNull、MapValues、FilterKeys 提议；用现有表达式，保留原错误契约 |
| B5 其余候选 | 在实例方法注册表和 API_REFERENCE 未发现 DistinctBy、MinBy/MaxBy、ThenBy、CountBy、ToLookup、WhereNotNull、SelectNotNull、OfType、集合 Random/Shuffle；[Math.Random](../../Docs/API_REFERENCE.md#41-math53-个) 是数值随机数 | 保留有独立契约的候选，复用已有查询/随机源；ToDictionary 只补双选择器与严格重复键语义，不替换 ToDict |
| B6 | [Time API](../../Docs/API_REFERENCE.md#43-time25-个) 已有时间字符串、时间戳、格式化、时区、日历加法和计时器，未发现本提案的语言时间值入口 | 仅新增时间/时长值、运算与旧入口适配 |
| B7 | [异步 API](../../Docs/API_REFERENCE.md#29-异步数据流) 和[实现](../../Old8Lang.Runtime/GlobalFunctions/Implementations/AsyncSequenceFunctions.cs) 已有 ParallelMap、Buffer、WithCancellation、ToListAsync、顺序 ForEachAsync；[任务 API](../../Docs/API_REFERENCE.md#39-任务与线程task--thread) 的 Retry/WithTimeout 属于 Thread | 删除 Task.ForEachAsync 重复入口，使用流水线组合；Task 超时与任务工厂重试仍为增量，取消资源复用 |
| C1 | [类型系统 §7.2](../../Docs/ARCHITECTURE.md#72-核心组件) 已有基础推断、泛型推断与约束求解；现有 Lambda 可不注解，解析测试不证明上下文推断完整 | 仅补跨调用约束、泛型结果传递与 LSP 共享分析；简写另评审 |
| C2/C3 | [矩阵](../../Docs/MODE_SUPPORT.md#15-类型系统) 已有可空注解、is 与模式匹配；未发现本提案完整 CFG 空值分析或有限域穷尽诊断实现 | 保留分析增量，不新增同义判空或模式语法 |
| C4 | [VMCommand](../../apps/Old8Lang.App/Commands/VMCommand.cs)、[CompileBytecodeCommand](../../apps/Old8Lang.App/Commands/CompileBytecodeCommand.cs) 已有 --no-type-check；[TypeInferenceConfig](../../Old8Lang.Runtime/TypeSystem/TypeInferenceConfig.cs) 已隔离推断开关；未发现 Dynamic/Checked/Strict 三级配置或独立 check 子命令 | 只增检查策略和无执行入口，明确旧开关映射，保留原默认行为 |
| C5 | [开发工具架构](../../Docs/DEVELOPER_TOOLS.md#架构说明)、[InlayHintHandler](../../Old8Lang.LanguageServer/Handlers/InlayHintHandler.cs)、[RenameHandler](../../Old8Lang.LanguageServer/Handlers/RenameHandler.cs) 已有提示开关、绑定、补全、诊断、快速修复及带版本的跨文件编辑 | 改为扩展既有服务与安全门，只补新语法/分析结果和专属操作 |
| E1/E2 | 未发现语言 union 标签声明、Result<T,E> 及其组合/传播接口；[现有联合注解](../../Docs/Old8Lang_Grammar.md#64-联合类型-union-types) 和[错误对象 API](../../Docs/API_REFERENCE.md#311-错误对象语言异常值) 已有 | 保留带标签状态与 Result 增量，复用泛型、模式和错误值，避免第二套异常模型 |
| E3 | [using](../../Docs/Old8Lang_Grammar.md#546-using-语句资源管理) 已有；异步枚举器已有内部 DisposeAsync；Parser 未发现用户 await using 语法 | 只新增用户异步资源语法与协议，不重做同步 using 或异步流清理 |
| E4/E5 | 实例方法注册表与 API_REFERENCE 未发现 Let/Also 作用域函数和 ToImmutableList/ToImmutableDictionary；旧集合有返回副本的方法，但结构仍可变 | 保留可选作用域方法与不可变容器候选；复制集合不计为不可变集合已实现 |

## 1. 第二阶段 · 业务建模和标准库

### B1 复用 const 只读绑定与新增属性

```old8
initialPort : const <- 8080
tags : const <- {"public"}
tags.Add("v1")

class Account {
    private _balance:double <- 0.0
    public id:int { get; init; }
    public name:string { get; private set; }

    public balance:double {
        get => this._balance
        set {
            if value < 0 { throw "余额不能为负数" }
            this._balance <- value
        }
    }
    public isEmpty:bool => this._balance == 0.0
}
```

- 只读变量已有 `name : const <- expr`，直接复用现有声明与校验，不新增 `let` 或其他等价声明入口。`const` 是现有类型注解标识符，不新增关键字；`let` 保持 LINQ 子句用途。既有依据见 [Grammar §5.2.2](../../Docs/Old8Lang_Grammar.md#522-剩余解构-head-tail)、[只读声明语料](../../tests/TestFiles/Backends/Interpreter/const_declaration.old8)和[重绑失败语料](../../tests/TestFiles/Backends/Interpreter/const_readonly_reassign.old8)。与方案一可写目标衔接时复用只读校验，不改变 `lock` 和并发包装器行为。
- 将既有 `const` 对再次赋值、复合赋值、自增减、解构写入、del 和闭包写回的限制作为回归项；引用对象仍可按权限修改，绑定只读不等于深度不可变。作用域、重复声明、遮蔽与循环绑定沿用现有规则，不借本批次重新定义；与新增属性组合时发现的缺口需单独记录和验证。
- 自动属性允许 `get`、`get/set`、`get/init`，首版不接受仅写、重复、同时 set 与 init。分号仅作为访问器分隔符，避免改动普通语句的结束规则。访问器权限不得高于属性。`init(...)` 构造器与 `init;` 访问器按位置区分。
- 自动属性由运行时生成不可见存储，反射、解构、打印和 JSON 只暴露公共成员，不能重复展示隐藏字段。计算属性采用 D4 的表达式体，不生成存储。手写 setter 的 `value` 只在访问器内可见，禁止局部重复绑定。
- `init` 仅能在当前对象构造或初始化器阶段赋值，不能借由别名、逃逸闭包或建设完成后的方法调用越权。使用构造目标身份与有界写入状态，异常出口也关闭。属性 getter、setter 在 `+=`、`??<-` 中遵守方案一的单次调用规则。
- 与已有字段、方法、继承成员冲突时沿用既有可见性与冲突检查。第一版禁止通过扩展方法伪造访问器或隐式覆盖基类存储。IDE 补全区分可读、当前可写、仅初始化可写。

### B2 对象初始化器与 required

```old8
class ServiceConfig {
    public required host:string { get; init; }
    public port:int { get; init; } <- 8080
}
config <- ServiceConfig() {
    host <- "127.0.0.1"
    port <- 9000
}
```

1. 仅接受已识别的构造调用接初始化块，首版限定显式类型名或导入类型名。成员为简单名字加 `<-`，允许嵌套构造，换行或逗号分隔，不接受任意语句、动态键和重复成员。对 `if f() { ... }`、`using x <- Open() { ... }`、无 func 声明等原有块语法优先保留旧解析；有歧义时用括号包裹整个构造表达式。Parser 不能依赖执行或加载用户模块来消歧，先产生候选形态，绑定时确认类型。
2. 解析目标和检查显式重复后，构造参数按源码顺序求值，按既有构造流程建立对象，再按书写顺序求值并写入成员。右侧名字在外部词法作用域解析，禁止自动切换 this。setter 抛错停止后续成员，失败结果不赋给外层变量，不承诺回滚用户构造器外部副作用。
3. `required` 首版只用于公开可初始化的实例成员。每个具有明确声明初值或可证明已由构造器所有正常出口写入的成员视为满足，否则要求初始化器提供。null 是否可写由类型决定，显式 null 与未赋值分开。基类要求传递到派生类。
4. 静态已知的缺失或不可访问在检查期指出，动态构造在对象交付前用已写集合兜底检查。编辑器按声明顺序列出缺失项，生成占位符需要用户确认，禁止使用猜测的合法值。

### B3 Record 与非破坏性复制

```old8
record User(id:int, name:string, age:int) {
    func IsAdult() -> bool => this.age >= 18
}

a <- User(1, "Alice", 18)
b <- a with { age <- 19 }
(id, name, _) <- b
Assert.Equal(18, a.age)
Assert.Equal(19, b.age)
```

| 能力 | 建议规则 |
|---|---|
| 声明 | 命名引用类型，主参数生成公开只读属性与按顺序构造器。可加方法和计算属性。首版不支持可变实例字段、记录继承、自定义相等重载或用户复制钩子 |
| 身份与相等 | 模块身份、记录声明、泛型实参相同且所有主字段相等才相等。不同声明同形不等。标量与嵌套记录按值；可变引用容器按引用身份比较并按同一身份哈希，避免内容改变破坏键 |
| 哈希与打印 | 哈希只用类型身份和参与相等的字段，不固化跨进程数值。按声明顺序打印名称和值，遇循环或过深嵌套截断。测试用相等蕴含等哈希，禁止假设不同值绝不碰撞 |
| with | 左值求一次，浅复制主字段，更新右值在调用方作用域按顺序求值一次。重复、未知、计算属性或类型不符拒绝。原值保持，不重复运行原始初始化副作用。仅在表达式后缀识别，类头 mixin with 保留 |
| 解构与模式 | 按主参数位置解构，项数一致，支持弃元。先校验再写入。对象模式按公开名称读取，后续 E1 可复用位置模式 |
| JSON | 首版序列化主字段，按源码名称输出，嵌套记录递归。普通 JsonDeserialize 仍返回既有形态。显式恢复记录走受检查构造，不按 JSON 中任意类型名反射创建。缺字段、null 类型和额外字段需单独测试 |

实现建议在 Syntax 保留原 record 声明和源范围，绑定后生成共享的成员描述与构造计划。三后端消费同一字段顺序、相等和哈希规则。不能仅在 IL 生成 C# record，再让另两端各自模拟。

### B4 命名元组补齐与新增实参展开

```old8
func Info() -> tuple {
    return (name: "Alice", age: 18)
}
u <- Info()
PrintLine(u.name)
(name, age) <- u
args <- [2, 3]
PrintLine(Add(...args))
```

- `(name: value, age: value)`、AST `FieldNames` 和运行时按名访问已经存在，直接沿用。Parser 已允许命名与匿名元素混用，运行时重复名当前覆盖前项；本批次不以“首版”名义收紧既有合法语法。新增范围是让名称跨函数返回、局部、泛型、闭包及 IL/VM 字节码往返保持，并补开发工具支持。名称重复或现有成员冲突的诊断若会拒绝旧程序，另行评审兼容策略。
- 普通 `-> tuple` 注解、位置解构、比较、哈希和长度沿用现有能力。`tuple<name:string, age:int>` 的具名类型注解尚无实现证据，暂不列为必交语法；先通过现有声明和推断传递字段名。赋给无名 tuple 允许按位置消费，项名不能单独区分重载。
- `...args` 仅在调用位置展开数组、列表，一次求值，浅展开，不改变现有字面量展开和 `..tail`。仅允许一个末尾位置展开，后面可跟命名参数，禁止重复绑定、命名后位置参数、null 和无限生成器。保留常规参数数量、默认值、params 和泛型检查。IL 无法静态确认长度时使用本后端的参数绑定与检查，不回退解释。
- 先区分 `f(name: value)` 与 `f((name: value, age: 18))`。重命名只修改真实元组成员引用，禁止用字符串全局替换。

### B5 链式查询扩展

以下默认从 `source.AsLazy()` 进入，L<T> 表示惰性序列，O<T> 表示含排序计划的序列。现有 `SortBy(selector, ascending)` 已有稳定键排序，LINQ 已有多键 orderby、分组与 join；`GroupBy`、`Distinct`、`ToDict` 和 `Sum(selector)` 也已实现。直接复用相同算法和入口，本批次只补惰性接收者、排序计划与确实缺少的操作。不要改变列表原方法物化行为，不新增 `SumBy` 等纯别名。

| 提议 API | 结果、求值和边界 |
|---|---|
| `DistinctBy(keySelector)` | 流式，保留每个键首次出现的元素，按不同键数量占空间 |
| `MinBy(keySelector)`、`MaxBy(keySelector)` | 新增返回原元素的终结操作；现有 `Min(selector)` / `Max(selector)` 返回投影后的最值，不能替代。单次扫描，同键保留第一项，空输入先冻结与同类操作一致的测试 |
| `OrderBy(keySelector)`、`OrderByDescending(keySelector)` | 返回 O，延迟至首次消费后完整读取并稳定排序。键按元素和层级各计算一次，最终用原始下标破同序 |
| `ThenBy(keySelector)`、`ThenByDescending(keySelector)` | 仅在 O 上追加键，不能重新按单键全局排序。普通 L 上报易懂错误 |
| `CountBy(keySelector)`；复用 `Sum(selector)` | CountBy 补按首见顺序的计数字典，空源为空字典。求投影总和沿用 Sum(selector)，只补惰性序列适配，不增加 SumBy；空源和混合数值等沿用已有 Sum 契约 |
| `ToDictionary(keySelector, valueSelector)`、`ToLookup(keySelector, valueSelector)` | 复用现有 ToDict 的键值对转换基础；仅新增双选择器与严格重复键检查、按序分组契约。重复键前者报错，后者按源顺序分组为列表，不能覆盖旧 ToDict 或字面量行为 |
| `WhereNotNull()`、`SelectNotNull(selector)` | 惰性去除语言 null，保留 false、0 和空串。第三阶段将元素可空性收窄 |
| `OfType<T>()` | 惰性复用 is 语义，跳过不匹配项，不执行强制转换。先确认现有泛型判断的运行时边界 |
| 复用 `ElementAtOrDefault(index, null)` | 列表已有安全索引与负索引，不新增集合 GetOrNull 别名。数组首选现有 ToList 后调用；只有证明直接数组适配必要时才补同名方法，不能隐式消费单次生成器 |
| `Random()`、`Shuffle()` | 仅有限集合，Random 空源报错，Shuffle 返回新集合，原序不动。测试使用受控随机源，不断言某次恰好不同 |
| 复用字典 `Map(selector)`、`Filter((key, value) -> predicate(key))` | 已返回新字典，Map 传值，Filter 传键和值；不新增 MapValues / FilterKeys 别名。既有实现回调失败时保留原项，不能借复用静默改成抛错；更改异常契约需独立评审 |

排序键的可比性和 null 策略沿用现有比较规则，不能比较时指出出错键。标明排序与分组可能完整读入来源。`Take(0)` 不启动上游。首版不自动把 Take 推到排序之前。

### B6 时间值

- 现有 Time 已有取本地/UTC 时间、Unix 时间戳、日历加法、格式化、时区转换和计时器；它们不是本批新增。增量是可由语言直接构造并运算的时间值及旧入口适配。提议 `DateTime.Now`、`UtcNow`、`Today`、`Parse(text)`、`TryParse(text)`。首版输入为明确偏移的 ISO 8601 日期时间；纯日期按指定的本地日历零点处理并保留偏移来源。无偏移的带时分秒文本要求显式选择解释方式。TryParse 返回 `(success, value)`，失败值为 null。
- `TimeSpan.FromMilliseconds/FromSeconds/FromMinutes/FromHours/FromDays` 产生时长。`TotalMilliseconds` 等读取总量。时间点相减按实际时刻得到时长，时间点加时长保留偏移。`AddDays/AddMonths` 表示日历调整，月末收敛至目标月最后一天。确认范围、舍入、负时长、闰年和溢出。
- 时间保留可比较的 UTC 时刻与显示偏移。带命名时区换算由 Time 既有入口适配，重复或不存在的当地时间拒绝隐式猜测。旧方法返回字符串的继续返回字符串。为需 CLR DateTime 的入口增加显式适配，测试不能丢失偏移却不告知调用方。
- 先交付固定时钟可测的基础形式。`(5).Seconds()` 等扩展待与内置类型成员冲突评估后再开放，不新增数字字面量后缀。

### B7 异步任务

```old8
using cts <- CreateCancellationTokenSource() {
    CancelAfter(cts, 5000)
    result <- await (Task.Retry(fetch, attempts: 3, delay: 100, shouldRetry: IsTransient, token: cts))
    PrintLine(result)
}
```

| 入口 | 目标契约 |
|---|---|
| `task.WithTimeout(timeout)` | 毫秒整数或 B6 时长，负值拒绝，0 只检查是否已完成。已完成任务优先。超时停止等待并报告超时，不承诺取消不支持令牌的底层任务，需观察迟到故障 |
| `Task.Retry(factory, attempts, delay, shouldRetry, token)` | factory 为零参任务工厂，attempts 包含第一次，至少 1。delay 非负，最后一次失败后不再等待。token 可省略。外部取消停止新尝试，工厂通过捕获令牌协作取消。仅当 shouldRetry(error) 返回 true 时继续尝试，谓词必填且不得将外部取消转换为重试 |
| 复用 `ParallelMap`、`WithCancellation`、`ForEachAsync` | 已有全局 ForEachAsync(source, action) 顺序等待；有界并发由 ParallelMap(source, callback, concurrency, capacity, ordered) 组合终结消费，取消由 WithCancellation 链接。不新增 Task.ForEachAsync 静态入口。沿用现有背压、首故障和清理协议；方案一只负责已约定的点链适配 |
| 取消资源 | 继续支持 `CreateCancellationTokenSource`、`CancelAfter`、`Cancel` 和 `using`。可选对象包装器需单独证明释放职责清晰，不直接改变现有资源 ID |

已有 Thread.Retry / WithTimeout 作用于线程，不视为 Task 工厂重试或任务超时已完成；只复用适用的内部机制，保留旧签名。任务重试不适用于未经调用方确认可安全重复的写操作。对持久化 DLL、IL 状态机字段提升和 VM 挂起恢复分别留回归。超时、操作取消、业务失败和回调异常必须可分别识别。
## 2. 第三阶段 · 类型检查与开发工具

### C1 补齐调用上下文的 Lambda 和泛型结果推断

```old8
func Names(users:list<User>) -> list<string> {
    return users.AsLazy()
        .Where((u) -> u.age >= 18)
        .Select((u) -> u.name)
        .ToList()
}
```

现有 TypeInferenceEngine、GenericTypeInference、约束收集/求解和 LSP TypeResolver 已提供部分推断，普通无注解 Lambda 也已能解析与动态执行；本节仅补下面尚缺的跨调用上下文约束与共享分析结果，不重建基础推断。Parser 的 LambdaTypeInferenceTests 只证明可解析，不能作为完整语义推断已实现的证据。

1. 从词法作用域和实际导入解析候选。保留成员、内置与扩展的既有优先级，完成命名参数到形参映射，先约束非 Lambda 参数和接收者。
2. 为每个可行候选创建独立推断环境，将 L<User> 的元素 User 代入 predicate 和 selector。显式注解优先，有冲突时报告具体的形参与实参位置，不偷偷替换用户声明。
3. 在候选环境里绑定 Lambda 的 u，检查 Where 的返回为 bool，从 `u.name` 推出 U 为 string。将 L<string> 传给下一次成员查找，ToList 产生 list<string>。多层嵌套按作用域身份区分同名参数。
4. 将返回注解与期望类型作为反向约束送入现有 `TypeConstraintCollector`、`TypeConstraintSolver`、`TypeUnifier` 与 `GenericTypeInference`。对于递归调用按依赖组迭代，有上界与循环检测。不可收敛时保留未知与理由，不能无限实例化。
5. 只有唯一可证明的候选才用于补全和后端选择。动态场景保留运行时分派；IL 必须具体化而证据不足时，精确指出需补的参数注解。旧显式写法永久有效。泛型返回值、空列表、null、只读捕获、方法重载与异步结果分别留证据。
6. 候选简写 `u => u.name` 另作兼容实验，限制在明确需要 Lambda 的实参位置。禁止与 D4 具名函数体、属性箭头、switch 分支、命名参数冲突。若无法证明显著收益，继续采用 `(u) -> u.name`，C1 推断不依赖简写。

### C2 可空流分析

按函数生成控制流图，跟踪每个符号版本的非空、必为空、可能为空、未知和不可达状态。以显式注解和初始化为起点，根据判断、赋值与流程出口更新，汇合处取各可达路径共同保证。动态未知不自动视为错误，保留信息不足原因。

| 事件 | 规则 |
|---|---|
| `if u == null { return }` | 之后存活路径 u 非空。throw、break、continue 分别连到正确出口 |
| `u != null and u.enabled` | 仅在右侧可依赖前项非空前提；or 走相反前提，xor 不提供短路证明 |
| `is`、switch、guard | 复用 D5 成功绑定；guard 失败继续查找下一分支，变量不可泄漏 |
| `u?.name`、`u?[i]`、`u ?? fallback`、`u ??<- value` | 结果由接收者和成员可空性共同决定。合并赋值后 RHS 可能为空时仍保留风险 |
| 循环、try、finally、defer | 循环求稳定状态，异常边可绕过赋值。清理中的写入按实际退出顺序合并 |
| 可变字段、别名、闭包、await | 对可能被修改的共享状态撤销证明。稳定只读局部可保留。不会为带副作用 getter 的下一次访问背书 |

快速修复按可证明的意图列候选。添加安全访问可能改变结果类型，必须重新检查上下文。对副作用接收者只允许生成一次求值的局部变量。不能凭空插入 0、空串或空对象作为业务默认值。

### C3 穷尽性与不可达分支

检查表达式形式的 switch/match，首版有限域含 bool、声明枚举成员和可空附加的 null，第四阶段加入 union 标签。语句形式允许只处理部分情况。动态开放集合、数值区间和无法穷举的组合只做可证明的重复或遮蔽检查。

- 遍历分支，维护剩余取值集合。无 guard 且覆盖整项的分支才能移除该项。普通 guard 不当作恒真。`default`、`_` 或无条件绑定清空剩余域。相同底层值的枚举成员按既有相等规则处理。
- 先验证枚举能否构造未声明数值。若能，完整列举声明成员仅代表具名集合已覆盖，仍提示需要默认分支。已有 default 时添加新成员不应产生错误，可另给信息提示。
- 快速修复按声明顺序补缺失分支，保留注释和缩进，在 default 前插入。需要业务返回值时提供待填写片段或只预览，不生成无依据的常量。新增状态后跨文件索引须使旧结论失效。

### C4 检查级别和模式诊断

现有 IL 类型检查、VM 的 EnableTypeChecking 与 `-vm` / `-compile` 的 `--no-type-check`、TypeInferenceConfig 及推断文件头均须保留并明确与新级别的关系。Dynamic 仅关闭新增检查策略，不撤销原有检查或后端硬限制。当前 CLI_GUIDE 尚未完整列出 VM 检查开关，以上以命令实现为核对依据。

建议复用[文件头语法](../../Docs/Old8Lang_Grammar.md#21-文件头指令)，新增 `#!typecheck checked`。项目配置候选为 `o8package.json` 的 `old8lang.typeCheck`。两者均是待实现接口，需查配置绑定、模板和未知键处理。优先级建议为显式命令行覆盖、当前文件头、项目默认、Dynamic。覆盖参数名候选 `--type-check`。导入文件使用自身上下文，不继承入口文件头。非法或冲突配置报告来源与可选值。

| 检查 | Dynamic 默认 | Checked | Strict |
|---|---|---|---|
| 原有语法、运行时类型约束、后端硬限制 | 保持原行为 | 同左 | 同左 |
| 可证明的注解冲突、可能空解引用、有限域漏分支 | 不额外阻止运行 | 检查警告 | 执行前错误 |
| 确实动态、缺少分析依据 | 不猜测 | 显示未知原因 | 仅在必须证明契约时要求注解或显式动态边界 |
| 当前后端能运行、切换目标后端有缺口 | 手动请求时列出 | 针对所选目标提示 | 严格校验用户明确选定的目标集合 |

类型推断开关继续决定是否寻找类型证据，检查级别决定新诊断的严重度。`-s` 保持只做语法检查，另设不执行脚本的语义检查入口，候选 `check`，定名前核对 CLI 子命令。静态检查不启动外部进程、不加载 DSL 插件执行代码、不执行静态初始化。未知模块显示分析范围与原因。检查和实际执行共用规则，不借严格模式改变语言赋值或异常语义。

### C5 在已有编辑器能力上共享新增语义结果

- 沿用已有 BindingResolver、TypeResolver、CallResolutionService、WorkspaceIndex、DiagnosticCodes、InlayHintHandler、CodeActionHandler 与 RenameHandler，以及桌面 WorkspaceEdit 安全流程；不新建平行符号表、诊断编号体系或重命名协议。新增分析通过适配接入这些能力。
- Runtime 提供只读分析结果，含符号身份、源范围、类型及理由、调用候选、是否可空、模式限制和相关位置。不得把某后端的 CLR 临时槽当作用户可见的类型名。ProjectSystem 保存配置，Hosting 按项目与模式组装上下文。LanguageServer 消费结果，避免运行用户程序。
- 缓存键至少含项目根、文件版本、依赖导出版本、目标后端、检查强度与推断配置。编辑时只使受影响函数和调用方失效，切换项目或模式撤销旧诊断。后台取消后不覆盖新快照。
- 诊断类别至少区分类型不匹配、空引用、非穷尽、不可达、模式不兼容和未知证据。分配稳定编号前查询已有编号表，携带相关声明与可修复范围，禁止客户端解析错误文案判定类型。
- 参数提示、可选推断类型提示及分别配置的开关已经存在，复用现有入口；同名和命名实参抑制也已有测试。只补 record、具名元组、上下文 Lambda 和流分析后的高置信类型；显式注解隐藏沿用既有策略。链式签名不暴露 source，短路访问保留可空标记。
- 新增操作限于补 Lambda 注解、空值保护、补分支、补 required，以及为既有跨文件重命名补 record、具名元组和 union 等新符号位置。先构造带版本的工作区编辑，再对修改后的临时快照重新绑定。碰到文件版本变化、只读文件、符号歧义或新增错误时不应用并给出原因。桌面和 VS Code 各跑真实协议与撤销回归。

## 3. 第四阶段 · 状态建模、错误与资源

### E1 可辨识联合类型

```old8
union LoadState<T> {
    Loading
    Success(data:T)
    Failed(message:string)
}

func Label(state:LoadState<string>) -> string {
    return switch state {
        case LoadState.Loading -> "加载中"
        case LoadState.Success(text) -> text
        case LoadState.Failed(reason) -> reason
    }
}
```

采用带类型限定的标签，避免不同模块出现同名 Success 时误绑定。声明定义封闭标签集，无负载项为值，有负载项为构造器，示例构造 `LoadState<string>.Success("ok")`。模式中可由已知接收者补全泛型实参。匿名 `A | B` 仍是现有类型注解。首版不支持跨文件追加标签、标签继承、任意递归值布局或隐式注入。

值身份包含声明、泛型实参、标签和负载。按 Record 规则比较与哈希。模式先校验类型和标签，再按位置匹配负载，失败不写入任何捕获。只有覆盖某标签全部负载的模式才能从穷尽域移除该标签。跨模块序列化使用稳定声明和标签名，未知标签应明确失败，禁止按枚举序号误解码。变更名称视为外部格式变化。

### E2 Result、Try 和传播

先交付显式组合。`Result<T,E>` 以 E1 的 Ok、Err 两标签表达，可写 `Result<int,string>.Ok(1)`。通过方法或 switch 处理，禁止隐式转 bool 或自动吞异常。

| 能力 | 规则 |
|---|---|
| `IsSuccess`、`IsFailure` | 只检查标签。Ok(null) 仍是成功 |
| `GetOrNull()`、`GetOrDefault(value)`、`GetOrElse(factory)` | 分别提供可空、立即默认值、失败才执行的工厂。GetOrNull 会丢失失败与成功 null 的差别 |
| `GetOrThrow()` | 成功返回原值，错误为语言异常时保留原错误信息，其他 E 明确包装并保留 payload |
| `Map(f)`、`FlatMap(f)` | 仅对 Ok 调用一次；`Map` 成功返回 `Result<any, E>` 保留声明身份与错误类型 E，`FlatMap` 必须返回同一 Result 声明且兼容 E 的 Result（规范化后 E 相等，或任一侧为动态边界 `any`，`object` 视为 `any`）。Err 返回原对象，回调新抛出的异常按正常异常处理 |
| `OnSuccess(action)`、`OnFailure(action)` | 只触发对应分支，原 Result 透传，回调异常继续传播 |
| `Try(action)` | 先检查与 try 关键字及大小写解析冲突。若冲突用 `Result.Capture(action)`。只捕获约定的可恢复语言错误，取消、宿主退出和内部故障不转换。异步另用显式 CaptureAsync 并等待任务 |

**传播符号待评审。** 候选 `value <- Read()?` 只允许当前函数返回兼容 Result 的位置。Ok 提取一次，Err 触发当前函数早退，不能跳出外层闭包，必须经过 finally、defer、using 和异步清理。异步情形先显式 await，验证与 `?:`、`?.`、`?[`、`??`、`??<-`、`T?` 的优先级和换行。旧合法语料出现歧义、无法保证清理或推断不稳定时，保留显式 switch 和 FlatMap，传播符号不进入默认语法。

### E3 异步资源释放

```old8
async func ReadTitle() -> string {
    await using reader <- OpenReader() {
        return await reader.ReadLineAsync()
    }
}
```

同步 using 与异步流枚举器的内部 DisposeAsync 清理已存在；后者不等于用户源码支持 await using。本批次只新增该语法及用户资源协议，复用现有生命周期机制。限定 async 函数或已允许 await 的上下文，`await using` 等待释放，不自动等待资源创建。工厂返回任务时写 `await using r <- await OpenAsync() { ... }`。成功获取后才登记，按逆序每个资源释放一次。首版要求可访问的零参 `DisposeAsync()` 返回任务，普通 using 保留旧语义，双协议对象按写法选择。缺少异步协议要给明确诊断。

| 离开方式 | 可观察顺序 |
|---|---|
| 正常、return、break、continue | 保存待交付结果或控制流，等待释放成功后继续。仅释放失败则抛释放错误 |
| 业务异常或取消 | 保存原始失败，等待释放。清理再次失败时保留主异常，附加清理诊断 |
| 嵌套或部分构造失败 | 内到外释放已成功取得的资源，失败的获取不释放。内层失败不阻止外层清理 |
| defer 或 Result 早退 | 保留原有块级 using 和函数级 defer 顺序，禁止对同一已登记资源重复释放。清理不直接复用已取消的业务令牌 |

IL 通过状态机保存待交付值、异常和释放进度，禁止在 finally 塞入当前 IL 不支持的 return。VM 挂起后恢复同一个清理进度，解释器遵循同一退出模型。不得采用同步 Wait 伪装异步释放。

### E4 作用域函数

先将提案做成可按需导入的扩展方法组，参数显式，不切换 this。`x.Let(f)` 返回 f(x)，`x.Also(f)` 执行动作后返回同一 x。`Apply` 若采用显式参数则与 Also 重叠，`Run` 同理与 Let 重叠，先做对照示例，缺乏独立语义时不新增别名。`x?.Let(f)` 的短路由安全访问负责。回调只执行一次，禁止隐式等待，检查与 LINQ let 及现有同名成员的冲突；B1 不引入 let 声明。

### E5 不可变集合

建议先交付 `ToImmutableList()`、`ToImmutableDictionary()`，提供只读索引、枚举、Count、`Add`、`SetItem`、`Remove` 返回新值。旧可变集合 API 不变。冻结时建立独立结构，元素引用保持浅共享。不可通过旧列表、字典、迭代器、索引器或宿主桥接修改已冻结结构。转换回可变集合应产生新容器。

以可验证的复制实现建立基线，再评估持久化树的结构共享。明确重复键、越界、无效更新时沿用对应集合错误，枚举顺序稳定。首版不承诺跨线程修改元素安全。记录随机更新下旧快照、分配和读取成本，达到目标后才推广到大规模配置快照。

## 第二阶段审核修复与关键字统一登记（2026-12-17 补充）

以下分类按用户最新决定调整，record/required 的旧同名兼容要求由保留字规则取代，其他构造协议与同名兼容要求继续适用。

- **保留字与上下文词分离**：`KeywordType` 继续承载全局保留词；新增 `ContextualKeywordType` 与统一登记表 `ContextualKeywordRegistry`（Core/LangParser），词法器为登记词的 `Identifier` Token 写入 `LangToken.ContextualKeyword` 身份。仅上下文词的 Token 保持 `Identifier`，其同名变量、成员、参数、类型和函数保留名字绑定；`record`、`required` 必须走专用保留词 Token，普通标识符位置拒绝这两个名字；Parser 只在语法位置按 `ContextualKeyword` 身份分派，不再比较 `Identifier.Value` 或重复维护局部词表。新增身份追加为独立枚举，不移动 `LangTokenType` 既有数值。
- **登记范围**：保留词为 `record`、`required`，录入 `KeywordType` / `LangTokenType`；上下文词为 `get`、`set`、`init`、`nameof`、`dsl`、`cdecl`、`stdcall`、`winapi`。`from` 已是全局保留词，选择导入分支改用 `LangTokenType.From`。`function` 不作为关键字登记：类成员位置的误写只在诊断层拦截并提示改用 `func`，不参与合法语法分派；类型注解中的 `function` 类型名及普通同名标识符兼容保持不变。`value` 是访问器隐式绑定名而非引导语法词，文档按绑定契约说明，不加入关键字表；`int`/`string`/`function` 等类型名保持类型名规则。
- **`init` 双用途冻结**：类成员声明中的 `func init`、省略 `func` 的 `init(...)` 及继承/泛型/默认参/`constructor` 别名继续走既有构造函数协议（按方法名绑定，不重命名、不合并为属性访问器）；属性块内的 `init;`/`init { ... }`/`init => ...` 是初始化访问器语法，按 `ContextualKeywordType.Init` 识别。同一类可同时拥有 `init` 构造方法与 `init` 访问器；普通变量/成员/函数名 `init` 不改变绑定。构造器与对象初始化器可写 init-only 属性，初始化完成后拒绝写入。
- **审核修复口径**：字节码写版本 2.1、2.0 含类只读兼容、未知版本拒绝并提示重建；时钟使用 `AsyncLocal` 与显式偏移，`Today` 取对应偏移日期；`UnixTimeMilliseconds`/`Ticks` 返回双精度值，时长除零抛 `ZeroDivisionError`；`required`/getter 权限/默认初值/普通字段/setter 表达式体/独立与空/泛型初始化器/旧隐式声明消歧按 design 原契约补齐；展开实参拒绝命名后位置参数，重复命名元组字段三端 last-wins；普通函数与抽象方法 `=>` 撤回，仅访问器箭头与既有 `->` 表达式体保留；`OfType<T>()` 沿用 design 实例方法，删除未实现的全局 `OfType(source, typeName)` 及其他虚构全局入口文档/Catalog，不为错误文档增加新入口。


### 新语法词分类重新确认（2026-12-17）

用户明确要求 record 与 required 为正式保留关键字，旧“全部上下文登记”的验收结论作废。此处决定的是词法保留类别，不改变 record 值语义或 required 成员义务本身，其他功能语义仍须按原验收矩阵逐项验证。

| 拼写 | 类别 | 语法与兼容边界 |
|---|---|---|
| record | 全局保留关键字 | 引导记录声明，变量/参数/成员/函数/类型命名不得使用该词；字符串、注释与更长标识符不受影响 |
| required | 全局保留关键字 | 成员修饰语法仅在合法成员位置使用，其他位置给明确语法错误，不回退为名字；并不因保留类别改变而自动新增非空或深度不可变语义 |
| get / set / init | 上下文关键字 | 仅在属性访问器位置特殊解释；init 旧构造方法与普通同名绑定保留，初始化阶段权限独立于拼写分类校验 |
| nameof / dsl | 上下文关键字 | 沿用各自已批准语境与同名兼容，不因登记身份全局保留 |
| cdecl / stdcall / winapi | 调用约定上下文词 | 仅在 extern/native 对应语法位置生效，按既有大小写规则识别 |
| value | 隐式参数绑定 | 访问器内代表写入值，其他位置按名字处理；不能把它作为引导语法的保留词 |
| function | 类型名或非法声明诊断拼写 | 保留类型名与误写提示，不登记关键字 |

Qoder 负责迁移保留词 Token、Parser、编辑器及测试，旧 Token 数值不能漂移。补保留词声明/引用拒绝、词边界、字符串注释隔离、其余上下文词同名兼容与 init 双用途三端测试。受影响旧语料应明确登记，不通过错误回退或新增未经授权的转义写法掩盖兼容变化。完成停写后与第二阶段其他修复一起交 agy 复审。

## 第三阶段 3.6 Lambda 简写评审结论（2026-12-18）

按 C1 第 6 条单独评审，不改动语法、不新增保留字或 Token；结论为**暂缓引入 `u => expr` 简写，继续使用 `(u) -> expr`**。

- 现状证据：`=>`（`FatArrow`）已由类计算/初始化属性访问器占用，`->`（`Arrow`）承担函数声明与表达式体、Lambda、match/switch 分支及返回类型等语境；Parser 语料与既有语法说明中 Lambda 标准形式为 `(u) -> expr`，没有 `u => expr` 用法。
- 冲突与收益：无括号单品名简写需在实参、命名参数、D4 具名函数体、属性箭头与 switch 分支之间消歧；缺少语法硬需要，收益仅省略括号。新增语法会扩大 Parser 与编辑器边界并须单独登记/迁移验证，而 C1 调用上下文推断对简写无依赖，显式与省略注解的 `(u) ->` 两版已在三模式输出一致。
- 处理：保持旧语料零变化；如后续需要，须作为独立语法评审携带消歧规则与迁移方案，不在本阶段实施。

## 第三阶段 R1 审核修复决定（2026-12-18）

- **共享语义而非平行求解**：静态分析只补跨语句/编辑期分析层，类型合并与模式匹配继续调用 `TypeConstraintSolver`、`TypeUnifier.FindLogicalCommonType`、`GenericTypeInference`（公开只读包装 `TryMatchTypePattern`/`InferTypeArgumentsFromPatterns`）及 `TypeAnnotationManager`；符号身份从 3.0 `SemanticAnalysisSnapshot` 解析。执行后端接收同一调用上下文推断结果，解释器经共享运行时推断入口、IL 经 `GenericMethodSpecializer`/`CompilerVisitor`、VM 经 `BytecodeVisitor.Generics`/`BytecodeCompiler`。
- **Parser Golden 零漂移**：表达式 Lambda 合成块不增加 `EndPosition`（保持基线 AST 记录）；LSP 所需 Lambda 作用域结束位置由 `SymbolTableBuilder` 在持有 token 时计算。具名元组字段位置作为 Syntax 内部元数据暴露给 LanguageServer（`InternalsVisibleTo`），不进入公共 AST 记录。
- **枚举匹配**：枚举常量模式可带 `if` 守卫；解释器与 VM 对常量模式同样计算守卫。枚举仍按开放域要求兜底分支，未声明数值跨模式既有差异留待产品决定。
- **LSP 入口**：C5 复用既有补全/签名/悬停/重命名处理器与绑定/类型解析服务，新增语义通过 `Stage3SemanticService` 适配；`ValidateQuickFix` 应用后复验并拒绝引入错误或破坏语义的修复。

## 第四阶段 4.4 传播符号评审结论（2026-12-18，R2 证据复核修订）

按 E2 第 4 条与 `evidence/stage4-44-codex-verification.md` 复核。结论仍为**暂缓引入后缀 `?` 结果传播语法，继续使用显式 `switch`/`FlatMap` 与早退展开**；暂缓理由建立在下列尚未定义的规则和未完成的验证缺口上，不将“候选被当前 Parser 拒绝”当作语法歧义证据，也不宣称所有阻塞点均已证实完成。

| 核验项 | 状态 | 事实依据与仍缺内容 |
|---|---|---|
| 旧 `??<` 与六种复合赋值新词法边界（用户追加迁移） | 已解除 | 六种语句级复合赋值统一迁为 `??<-`、`+<-`、`-<-`、`*<-`、`/<-`、`%<-`，不保留旧拼写别名；最长匹配验证 `a ??<- 1` 为单个 `NullishCoalescingAssignment("??<-")`、`a ??<- -1` 为 `??<-` 与负数 `-1`，旧拼写 `a ??< 1` 按 `??`+`<` 拒绝。该迁移解决的是赋值词法占用问题，不等于发布或验收后缀传播。 |
| 既有问号表达式兼容 | 已有验证，但不实现候选 | 既有三元 `flag?[1]:[2]`/`flag ? [1] : [2]`（含换行）、安全访问/索引 `?.`/`?[`、空合并 `??` 与换行回归通过；这只证明旧表达式未因赋值迁移换义。 |
| 候选 `expr?` 的消歧与优先级 | 未定义规则、未完成验证 | 尚无候选文法、遗留 `?` 相邻/换行与嵌套组合（含 `T?`、三元、`?.`、`?[`、`??<-`）的完整消歧表与优先级规则；当前 `v <- x?`、`v <- (Read())?`、`value?`、`return x?` 被拒绝仅说明候选尚未发布。没有列出“具体 token 序列 + 两种合法解释”的反例，因此本结论不声称已证明必然歧义，只记为尚未评估/未完成验证。 |
| 当前函数的 Result 返回类型与兼容 E 约束 | 候选规则未完成；FlatMap 约束已单独修复 | 后缀传播所需的合法位置、函数返回兼容性与诊断矩阵尚未定义/实测。R2-3 已单独修复 `Result.FlatMap` 对兼容 E 的运行期检查（同名声明身份、规范化 E 相等或 `any`/`object` 动态边界），该修复不构成后缀传播返回类型规则的验收。 |
| 单次求值、循环、闭包、await、finally、defer、资源清理等价性 | 部分验证 | 正式显式展开语料 `tests/TestFiles/Conformance/stage_4/e2_propagation_expansion.old8`（`STAGE4-E2-PROPAGATION-EXPANSION`）只覆盖普通函数中的 Ok/Err 早退、`FlatMap` 与 `finally`，三端输出一致；尚缺循环、闭包、await、defer、显式异步释放与候选展开的逐项轨迹对照，不能由单个资源测试推定传播组合矩阵已完成。 |
| `await using` 清理路径 | 暂缓依赖 | 4.3 已暂缓且移除 `await using` 语法（解析期拒绝），不得把其当作已发布清理路径；当前三端验证的是显式 `try/finally` + `await 资源.DisposeAsync()` 范式，未来若发布 `await using` 须补测。 |

- 兼容性表述修正：旧问号表达式保持既有解析；但用户追加授权已移除旧复合赋值拼写（`??<`、`+<` 等）并迁移为尾部带 `-` 的新拼写，因此不能笼统声称“旧合法语料零变化”。准确表述为：除已登记并完成的复合赋值拼写迁移外，未因 4.4 启用任何新后缀传播语法，既有问号表达式语义保持。
- 处理：4.4 候选仍仅处于评审暂缓状态，不自动发布后缀 `?`，不以新赋值符号通过推断传播已完整验收。后续如需发布，须作为独立语法评审提交候选文法、消歧/优先级表、函数返回兼容 E 规则、控制流清理等价轨迹与迁移方案。

## 第四阶段 4.5/4.6 实现决定与真实边界（2026-12-18）

- **4.5 E4**：`Let`/`Also` 作为 `extension object` 扩展方法组按需导入，显式回调、只调用一次、不隐式等待；未导入脚本不绑定同名全局成员且调用失败。`Apply` 与 `Also`（显式参数下均执行动作并返回原值）、`Run` 与 `Let`（均把转换结果作为返回值）缺乏独立语义，按 plan 4.5 暂缓，不新增别名。R1 修复后解释器/IL 的扩展声明写入会话级 `VariateManager.Extensions`（克隆与模块管理器按引用共享作用域），不写入进程级 `InstanceMethodRegistry`，同进程未导入会话不可见；VM 使用每实例私有扩展表。官方按需入口为 `import "Scope"`（语言源码型标准库模块，注册 `object` 的 `Let`/`Also`）。
- **4.6 E5**：`ToImmutableList`/`ToImmutableDictionary` 以独立容器冻结并返回新快照，更新 `Add`/`SetItem`/`Remove` 生成新快照，旧快照不变；元素引用为浅共享（元素自身可变属性不做深拷贝）；破坏性变更 API 对不可变容器抛出 `InvalidOperationError`；宿主桥接解包为独立可变副本、桥接 `Add` 返回新快照，转换回可变集合产生新容器。实现采用可验证的复制基线，不承诺结构共享优化；随机更新分配与查询成本相对可变复制基线记录在 `test.md`，R1 修复将测试对照模型与预创建参数移出分配统计区间并修正 VM 冻结集合对象/null 保真及错误类型一致。


## 第四阶段 R1 审核修复与语法迁移决定（2026-12-18）

依据 `evidence/stage4-review-r1.md` 与用户追加授权批量修复，各项决定如下（产品/架构边界与实测证据见 `test.md` 第四阶段 R1 章节及 `evidence/stage4-r1-fix-evidence.md`）：

- **4.3 E3 真实暂缓（不发布 `await using`）**：VM 沿用每异步调用 worker 线程与阻塞 `OpCode.Await`，没有与 IL 状态机一致的无阻塞挂起/恢复机制；本阶段禁止以同步阻塞或解释回退交付，也不把改造扩展为独立 VM 提速。因此移除 Parser 降级与内部 `__Old8AwaitUsingRelease` 预置 helper，`await using` 在解析期明确拒绝并提示改用显式 `try/finally` + `await 资源.DisposeAsync()`；三端以显式回退范式覆盖退出/失败/嵌套矩阵。原 Parser 降级带来的 AST 身份破坏、`exception` 局部覆写与 async 上下文歧义随语法暂缓一并消除，不再存在降级路径。
- **4.5 E4 会话级隔离与官方入口**：解释器/IL 扩展声明从进程级 `InstanceMethodRegistry.Instance` 解耦到会话级 `ExtensionMethodScope`（`VariateManager.Extensions`，克隆/模块管理器共享引用）；统一解析器保持“内置/原生优先、会话扩展兜底”；VM 继续使用每实例私有表。官方模块目录注册源码型 `Scope` 模块（`import "Scope"` 导出 `object.Let`/`Also`）；未导入会话三端均不可见。
- **4.1 E1 持久化与静态/LSP 补齐**：字节码 v2.2 的 union 元数据显式持久化 `UnionTypeArguments`（按声明顺序），泛型特化标签字段类型执行类型参数替换；新增带显式泛型实参模式匹配、严格 JSON 与序列化往返测试。测试区分“当前 v2.2 读取器读取 v2.1 降级载荷（新读旧）”“未知高版本头拒绝”与“篡改 2.1 头解析 v2.2 union 载荷被拒绝”，不再表述为存在可用旧读取器。静态分析对“身份与类型实参匹配且标签已被前序无守卫分支全覆盖”的同标签后续分支（含守卫/字面量/部分负载）统一报 `O8-UNR-001`。LSP 接入 `union` 语境高亮、顶层补全、类型成员标签补全与声明/引用重命名。
- **4.2 E2 捕获边界与真实取消**：`Result.Capture` / `CaptureAsync` 显式不转换 `OperationCancelledError`、`OutOfMemoryError`、`RecursionError`、`StackOverflowError`、`InternalError` 与宿主退出（`SystemExit`/`ProcessExit`）；VM 异步 worker 补齐宿主作用域上下文以保留跨异步业务/内部错误类型。跨模式回归覆盖自定义 `InternalError` 经同步/异步捕获继续抛出，以及真实 `CancellationTokenSource` 令牌取消（`Task.Retry` 收敛为 `OperationCancelledError`）不被吞为 `Err`。`CaptureAsync` 保持全局异步入口并在文档说明为何无 `Result.CaptureAsync` 静态别名。
- **4.6 E5 VM 保真与成本口径**：VM `List.Add` 统一经 `IlValueBridge.Wrap` 保持对象/null 而非转字符串；VM `ListLangValue`/`DictionaryLangValue` 的 `TryAdd`/`TryRemove`/`AddList` 补齐 `EnsureMutable` 与三端一致的 `InvalidOperationError`；VM `Equals` 将 `NullLangValue` 与 null 等价。分配成本测量移出对照容器与 `snapshots`/键值构造（预创建参数），只统计不可变更新本身；同步更新 `test.md` 数据与过期批次状态。
- **复合赋值语法迁移（用户追加授权）**：六种语句级复合赋值统一改为 `??<-`、`+<-`、`-<-`、`*<-`、`/<-`、`%<-`（`LangTokenType` 数值不变，不保留旧拼写）；词法最长匹配覆盖紧接负数（`a+<--1` 等）并把复合赋值纳入负数字面量前缀上下文；测试、正式语料、用户文档与 Catalog 全部迁移，历史原始失败日志/审核报告与归档目录保持原样。受保护的 `Docs/examples/*` 保留旧拼写，作为真实冲突在报告中记录且不修改。4.4 后缀 `?` 传播继续仅评审暂缓，不因本次赋值拼写改动自动发布。
- **文档与 Catalog**：同步 `Old8Lang_Grammar.md`、`Old8Lang.ebnf`、`API_REFERENCE.md`、`MODE_SUPPORT.md`、`CHANGELOG.md` 与 `tests/Catalog/{syntax,api,scenario}-catalog.json`；受保护的 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md` 未触碰。

## 第四阶段 R2 审核修复与格式边界决定（2026-12-18）

依据 `evidence/stage4-codex-review-r2.md` 与 `stage4-44-codex-verification.md` 批量修复：

- **R2-1 union 构造守卫**：Parser 生成的合成 `init` 首条语句调用非公开运行期校验入口；三端统一检查标签属于封闭集合、负载槽位与声明类型匹配（泛型实参已替换）、且禁止对已初始化 union 重调 `init`，违规抛 `TypeError`。用户经普通构造入口提交合法标签/负载时按同等校验通过（不泄露可用非法状态），未知标签、已知标签错误负载/多余负载与重调 `init` 三端一致拒绝；普通类构造不受影响。
- **R2-2 JSON 声明/泛型身份与旧格式边界**：union JSON 改为必填 `$union`、`$unionId`、`$typeArgs`、`$tag`、`$payload`。`$unionId` 为 `union:<moduleKey>:<line>:<column>:<name>`；模块键方案经 R3-1 修订为「项目/包命名空间+完整相对路径」或独立绝对定位（见下方 R3 决定），不再使用临时目录/末尾段截断；虚拟源码 `<ResultPrelude>` 保持原样。`$typeArgs` 按声明顺序规范化（基础类型名统一语言拼写，`any`/`object` 统一为 `any`）。恢复时校验短类名、`$unionId` 与 `$typeArgs` 均与模板一致，跨模块同名声明或泛型实参不一致明确拒绝。旧仅含 `$union/$tag/$payload` 的格式及 R2 截断身份不再静默接受，报 `INVALID_OPERATION_ERROR` 并提示迁移；迁移规则为用当前版本重新 `JsonSerialize` 或按新规则补齐/改写身份与类型实参。
- **R2-3 Result 组合类型与兼容 E**：`FlatMap` 回调结果必须与源 `Result` 具有相同声明身份且规范化 E 相等，或任一侧 E 为动态边界 `any`（`object` 规范化后等同 `any`）；不兼容 E/非 Result 统一报 `TypeError`。`Map` 成功返回 `Result<any, E>.Ok(...)`，保留源 `Result` 声明身份与错误类型 E；`Err` 分支的 `Map`/`FlatMap` 返回原对象。API 文档补齐该约束，不以删除约束掩盖。
- **R2-4 CaptureAsync 符号注入与模块隔离**：预置注入按符号引用检测 `CaptureAsync`（排除 `.?` 成员名），覆盖函数值赋值/高阶传递/直接调用，不新增关键字。顶层同名声明（函数/异步函数/类/枚举/变量/导入别名）优先，跳过内置 helper；模块构建独立注入（`ILangInterpreter.BuildModule`，IL/VM 模块源码加载统一使用），不因导入方同名绑定被抑制；IL 别名/选择性导入恢复模块内联的函数/泛型函数绑定避免 helper 泄漏；补齐 VM 模块异步函数解析/常量池共享/模块类全局回退与 IL 模块函数不穿透入口全局槽位，保证三端模块隔离一致。
- **R2-5 4.4 评审结论重写**：按上表区分已解除（六种赋值词法迁移）、已有验证（旧问号表达式兼容）与未定义规则/未完成验证（候选消歧/优先级/`T?` 嵌套、返回兼容 E、循环/闭包/await/finally/defer/显式异步清理轨迹）；明确 `await using` 已暂缓，不将其作为已发布清理路径；纠正“旧合法语料零变化”为“除已登记复合赋值迁移外未启用新后缀传播”；不把候选被拒绝当作歧义证据，不发布后缀 `?`。

## 第四阶段 R3 外部身份碰撞修复决定（2026-12-18）

依据 `evidence/stage4-codex-review-r3.md` 修复 R3-1：

- **外部模块键不再按路径长度/临时目录猜测截断**：`UnionRuntime.GetExternalDeclarationIdentity` 的模块键为：
  - 项目/包内：`project:<转义逻辑项目身份>:<转义完整项目根相对路径>`。逻辑项目身份仅取最近项目根 `o8package.json` 中显式非空的 `name`；没有有效 name 或仅有 `.git` / `Old8Lang.slnx` 根标记时按独立脚本保留完整绝对定位。相对路径保留完整层级并逐段转义，因此同一项目 `one/lib/state.old8` 与 `two/lib/state.old8`、不同项目同路径、不同包同路径均生成不同身份；同一项目内相同声明身份唯一。
  - 无稳定项目根的独立脚本：`standalone:<转义规范化绝对路径>`，唯一区分不同目录同末尾路径；移动或改名改变身份，旧 JSON 对新模板恢复明确失败，须迁移/重序列化（不得以便携为由截断身份）。虚拟源码名 `<...>` 与无文件名内联源码保留原样，后者仅限同一内联源码上下文。
- **迁移与重定位契约**：项目整体移动到新绝对位置且逻辑项目身份与内部相对路径不变时，`$unionId` 不变，JSON 可继续往返（正式回归覆盖）；项目改名、包 `name` 变化或独立脚本移动会改变身份，必须重新序列化/校正 `$unionId`；两个共享相同逻辑身份与相对路径的根按同一逻辑项目命名空间处理（需用不同的显式 `name` 隔离）。旧仅 `$union/$tag/$payload` 或 R2 截断前缀 `$unionId` 一律身份不匹配拒绝，未知身份明确失败，不做猜测兼容。
- **持久化补齐**：IL 持久化 DLL 在独立进程/AssemblyLoadContext 中加载时，`RecordRuntime.TryGetIlRecord` 从持久化 `IlUnionMetadataAttribute` 恢复 union 隐藏字段视图，使持久化 IL 的 union 相等与 JSON 往返成立；VM v2.2 字节码往返保持文件路径下的项目身份。新增正式回归覆盖碰撞目录/项目命名空间、同声明往返、项目重定位、独立脚本移动拒绝、IL 持久化与字节码往返，并同步注释、文档与 `e1_union_identity.old8` 不再输出含绝对定位的原始 JSON 文本。