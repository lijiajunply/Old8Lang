# 语法精简设计与审查

**2026-12-22 已定稿，尚未实现。** 本文规定目标语法，现行行为见 [实测记录](test.md)。实现时一并迁移有效输入，删除旧入口，不提供兼容开关。后续 [候选扩展](../2026-12-22-语言扩展候选设计/design.md) 独立评审。

```old8
func square(x:int):int -> x * x

func show(results:list<Result<int, string>>):void {
    for Result.Ok(n) in results {
        PrintLine(square(n))
    }
}
```

这个例子只处理成功值。需要记录失败原因时，应遍历全部结果，在循环体内用穷尽的 `switch` 表达式分别处理两种标签。

## 1. 函数只有一种签名

| 场景 | 目标写法 |
|---|---|
| 普通函数、局部函数、实例方法、扩展方法 | `func add(a:int, b:int):int { return a + b }` |
| 同一签名的单表达式体 | `func add(a:int, b:int):int -> a + b` |
| 异步函数 | `async func load(id:int):int { ... }` |
| 类构造方法 | `func init(id:int) { this.id <- id }` |
| 接口签名 | `func draw():void` |
| 原生函数签名 | `extern "lib" func abs(x:int):int` |
| Lambda | `(x:int):int -> x * x` 或 `(x:int):int -> { return x * x }` |

### 声明、类型和函数体分开看

- 具名函数必须写 `func`。删去 `f(x) { ... }`、`f(x):T { ... }` 等省略形式，方法也遵守此规则。`funx` 不是关键字。
- 返回类型只在参数列表后写 `:T`。删除 `func f:T(x)`、`func f(x) -> T { ... }` 以及 Lambda 的 `(x) -> T { ... }`。允许省略注解的地方继续按现有规则推断，省略不等于 `void`。
- 具名函数直接接块体，或用 `->` 引出一条表达式。删除具名函数的 `-> { 语句 }`。单表达式体有实际用途，尤其是映射函数和小型计算，保留它可省去 `{ return ... }`。表达式体隐式返回结果，`void` 表达式体执行后结束。
- Lambda 没有声明头，用 `->` 分隔形参和函数体，保留两种体。箭头后直接出现的花括号按 Lambda 块处理。具名函数和 Lambda 返回花括号集合时统一加括号，如 `func options() -> ({"port": 8080})`。箭头后带初始化器的对象也加括号，如 `-> (User() { id <- 1 })`，避免旧箭头返回声明被误读。普通 `-> User()` 无需括号。
- 类内实例方法 `func init(...)` 只允许块体，无返回注解，允许空 `return`。删除构造方法显式 `:void`，拒绝返回值。属性访问器 `init` 仍只控制初始化时写入。类外的 `init` 按普通函数处理，解析器不再仅凭名字推断构造语境。当前 `constructor` 名字也会触发表达式体限制，迁移前先核对构造分派，目标只认类内 `init` 为构造协议。
- 异步、生成器、规约、接口和外部声明各自的能力限制保留。抽象方法、无实现的接口签名和外部签名没有函数体，统一在参数列表后标记返回类型，接口已有默认实现继续使用块体。使用 `func` 签名的外部声明统一返回注解位置，其他互操作导入协议不作合并。

精简后的核心产生式如下，省略修饰符、泛型约束、规约和上下文限制。

```ebnf
signature = "func" name genericParameters? parameters (":" type)? ;
function  = signature (block | "->" expression) ;
lambda    = parameters (":" type)? "->" (expression | block) ;
parameter = "params"? name (":" type)? ("<-" expression)? ;
```

**消歧收益**　看到 `f(x)` 就可以解析为调用。其后的对象初始化器仍按成员赋值规则解析。旧 `f() {}` 同时可能是对象空初始化器，无法单凭新语法还原作者意图。迁移须先用旧解析器检查声明，不能把所有 `名称(...) {` 机械替换成函数。

### 参数默认值

**默认值只决定省略实参时用什么值。只有显式类型注解才给形参加上声明类型约束。** 变量赋值与形参默认值虽都用 `<-`，语境不同。函数外的 `port <- 8080` 仍按普通赋值处理。

```old8
func show(port <- 8080):void { PrintLine(port) }
show()          // 8080
show("auto")    // auto
show(null)      // 显式传入 null，不取默认值

func listen(port:int <- 8080):void { PrintLine(port) }
listen()        // 8080
listen(9000)    // 9000
listen("auto")  // 类型不匹配
```

无注解时，某次调用使用了整数默认值，不能据此将后续调用限定为整数。推断或编译优化也必须保留这一行为。有注解时，默认值、显式实参和函数体内对该绑定的写入都遵守声明的类型约束。

```old8
func connect(host:string, port:int <- 8080, debug:bool <- false):void {
    PrintLine($"{host}:{port}")
}

connect("localhost", debug: true)
```

形参声明里 `:` 后面只读类型，`<-` 后面只读默认表达式。调用处 `debug: true` 是命名实参，保留。可变形参继续禁止默认值。

| 当前输入 | 目标 |
|---|---|
| `port:8080` | `port <- 8080`，保留无注解形参的动态行为 |
| `port:int:8080` | `port:int <- 8080` |
| `port:int <- 8080` | 原样保留 |
| `port <- 8080` | 合法的无类型注解默认形参。实现时修正解析器跳过默认表达式的问题 |

`port:DefaultPort` 一律是类型注解。迁移时用旧语法树区分类型和默认值。默认值的求值时机、显式传参优先级与类型检查沿用原规则。

**现状根因**　`FunctionParser.ParseTypedIdentifier` 目前仅在读到冒号后才提取默认表达式。无冒号时，`ParseIdList` 跳过了 `<- 8080`，语法树只留下形参名。解释器因此把它视为必传参数。修正时先读可选的类型注解，再独立读取可选的默认表达式，删除跳读分支。见 [执行对照](test.md)。

## 2. 循环直接接模式

```old8
for user in users { PrintLine(user) }
for (key, value) in settings { PrintLine(key) }
for Result.Ok(value) in results { PrintLine(value) }
for {name: n, age: a} in users { PrintLine(n) }
for [head, ..tail] in rows { PrintLine(head) }
for n:int in values if n > 0 { PrintLine(n) }
while readNext() is line:string and line != "" { PrintLine(line) }
```

**循环头不写 `case`。** `switch` 和 `select` 中的 `case` 标记多个分支的起点，仍有明确作用。

```ebnf
forIn    = "async"? "for" pattern "in" expression ("if" expression)? block ;
while    = "while" condition block ;
pattern  = name | "_" | name ":" type | literal | range | qualifiedTag
         | "(" pattern "," pattern ("," pattern)* ")"
         | "[" [pattern ("," pattern)* ["," ".." (name | "_")]] "]"
         | "{" field ":" pattern ("," field ":" pattern)* "}" ;
qualifiedTag = qualifiedType "." tagName ["(" pattern ("," pattern)* ")"] ;
```

该片段描述循环初版。保留现有 C 风格 `for i <- 0, ...`，按头部的赋值或顶层 `in` 区分。读取来源及守卫时顶层 `{` 开始循环体，来源需要对象初始化器时加括号。仅允许限定标签、字面量和结构模式参与匹配，不把任意函数调用当作模式。字段名后面的冒号引出子模式，如 `{age: a:int}` 将整数字段绑定到 `a`。

### 一条失败规则

循环头统一作筛选。裸名字和 `_` 总能匹配，元组按元数和结构匹配，数组或列表使用方括号，对象允许额外成员。类型不符、标签不符、缺成员、结构不符均跳过当前项。读取成员时执行的 getter 抛错、来源抛错、守卫抛错或守卫返回非布尔值都必须报错。绝不把执行错误解释为不匹配。

```old8
// 匹配遍历会跳过不符合二元组结构的元素
for (k, v) in pairs { PrintLine(k) }

// 必须逐项校验时，把严格解构写进循环体
for pair in pairs {
    (k, v) <- pair
    PrintLine(k)
}
```

现行 `for k, v in pairs` 在元素太短时可能报错。**移除不带括号的多绑定形式**，使元组模式与赋值左侧一致。仅已知二元组序列（如字典）可直接迁移到括号模式。来源未知时，迁移必须保留原来的解构检查，必要时人工核对来源类型、长度、额外元素和弃元。不可把原本会报错的代码默默变成跳过。

### 求值、绑定和退出

1. 来源求值一次，按原顺序取元素。每项只匹配一次，嵌套绑定全部成功后同时生效。重复名字报语法错误，`_` 可重复并且不可读取。
2. 每轮建立独立绑定，沿用原有循环变量遮蔽规则。守卫只在匹配成功后求值一次，仅布尔真进入循环体。循环体内重赋值不写回源，同一轮的闭包共享本轮绑定。失败或退出时不泄漏任何新名字。
3. `break`、`continue`、`return`、异常和提前释放按原枚举器协议执行。`async for` 使用同样的匹配规则，保持异步取项和清理。推导式已有尾随 `if`，后续可复用相同的绑定规则，首批不改变惰性消费时机。
4. `while` 复用 `if` 的条件绑定。每轮重新计算条件，匹配失败立即退出，避免空转。只允许成功路径的后续 `and` 与循环体读到变量，禁止在 `or`、否定和循环外读取。裸 `v is T` 仍是类型测试，绑定写 `v is n:T`。保留 `if` 对覆盖已有绑定的限制。
5. `Result.Ok(x)` 复用现有联合声明身份和实参匹配规则。循环筛选不要求穷尽，`switch` 表达式仍按原规则检查穷尽和不可达。需要处理所有错误的代码应明确遍历所有结果。

## 3. 其余语法的统一规则

| 领域 | 审查发现 | 定稿规则 |
|---|---|---|
| 异常 | `catch (e)` 与 `catch (E)` 可能分别表示变量和类型，解析器检查首字母及名字里是否含 `Exception` | 改为下节的无括号绑定，彻底消除命名猜测 |
| 匹配 | 表达式 `match` 和 `switch` 进入同一个解析方法 | 删除 `match` 语法，所有表达式迁移为 `switch`。保留语句块和返回值分支的区别，禁止混写 |
| 兜底 | `default -> e` 与 `case _ -> e` 生成相同兜底分支 | 只允许用 `default` 表示无条件通配兜底。可省略，出现时必须唯一并位于末尾。保留嵌套模式中的 `_` 和能绑定结果的 `case x` |
| 继承 | 继承关系有关键字和冒号两套写法 | 全部统一为 `: B, I, M`，旧继承子句不再合法。继承列表先于泛型约束，如 `class C<T> : B<T>, I where T:struct` |
| 条件 | `a ? b : c` 与 `if a then b else c` 均构建三元表达式 | 只留 `a ? b : c`，常规 `if/elif/else` 块保留。后缀传播 `?` 继续暂缓 |
| 属性 | 属性用 `=>`，函数、Lambda 和分支用 `->` | 只留 `->` 引出短体。纯计算属性写 `area:int -> w * h`，读写属性在访问器内用 `get -> ...` 和 `set -> ...`。单独一个短 getter 归并为计算属性 |
| 逻辑 | 普通表达式有 `and/or/not` 以及 `&&`、`\|\|`、`!` | 保留 `and/or/not/xor`，与 `is not` 一致。仅删除逻辑操作别名，保留 `!=`、联合与交叉类型符号。预处理指令和嵌入 DSL 独立处理 |
| 泛型 | 泛型无参构造约束支持 `new` 和 `new()` | 只留 `where T:new()`，明确表达无参限制，不引入 `new` 实例化语法 |

### 异常处理也采用名字在前

```old8
try {
    load()
} catch e:ValueError | TypeError where e.Message != "" {
    PrintLine(e.Message)
} catch :KeyError {
    PrintLine("missing")
} catch {
    PrintLine("failed")
}
```

| 目标捕获头 | 类型过滤 | 绑定异常 |
|---|---|---|
| `catch` | 全部 | 无 |
| `catch e` | 全部 | `e` |
| `catch :KeyError` | 仅匹配指定类型及其子类 | 无 |
| `catch e:KeyError` | 仅匹配指定类型及其子类 | `e` |

变量名与类型过滤可以独立省略。冒号后必须有类型，允许联合过滤，如 `catch :KeyError | ValueError`。只有名字时始终按绑定处理，与大小写无关。省略名字时不创建变量，不再接受冗余的 `catch _:T`、`catch _` 或旧括号形式。旧 `catch (KeyError)` 应提示改用 `catch :KeyError`，避免扩大捕获范围。

保留 `where` 的特殊异常过滤行为，过滤表达式抛错时继续寻找处理器。循环守卫的错误仍应传播。

### 统一 switch 和继承列表

```old8
message <- switch response {
    case Result.Ok(value) -> value
    case Result.Err(err) -> err.Message
}

class Dog : Animal, Runnable, Logger {}
interface ReadWrite : Readable, Writable {}
mixin TimedLogger : Logger {}
```

原有 `match` 表达式只更换入口词，保留模式、守卫、绑定、求值顺序、穷尽性和不可达检查。无守卫的顶层 `case _ -> e` 迁移为 `default -> e`。已经穷尽所有标签的表达式不需要额外兜底。源码中的字符串、注释和 DSL 正文保持原样。

类、接口和 mixin 的继承头统一用冒号，多个目标用逗号分隔。类按声明种类识别至多一个基类、多个接口与多个 mixin，保留同类项的源码顺序。接口只能继承接口，mixin 沿用其既有合法目标与组合规则。移除三种旧子句，也拒绝混写。未声明继承关系的类型省略整个列表。此修改不向 `record` 或 `union` 开放继承。

### 保持独立的结构

- `switch` 语句原本按表达式比较，`switch` 表达式中的裸名字可能创建绑定。保留语句 `case expr { ... }` 和表达式 `case pattern -> e` 两种语义，避免引用外部变量变成无条件匹配。
- 继承头中的 `with` 删除。`record` 的 `with { ... }` 表示复制更新，继续有效。
- `..` 在模式中收集剩余元素，`...` 在构造或调用中展开元素，方向相反。两者保留。数组、列表、元组、惰性推导也各自有不同的类型或求值时机。
- `for` 的计数循环、遍历循环与 `while` 的条件循环保留。`continue` 是否执行步进、何时取项和何时释放来源都有语义差异。
- 同步 `using`、函数退出时运行的 `defer`、显式 `finally` 的作用域与异常行为不同。无需为减少关键字数量而合并。

## 4. 实现与验收

按 [迁移计划](plan.md) 逐阶段交付。无法自动判定的旧语法须先恢复原意，重点审查无关键字的声明、类型捕获、多变量循环及箭头返回注解。每阶段的 [验证记录](test.md) 必须区分原有行为与目标结果。
