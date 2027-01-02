# Old8Lang 语法文档

**最后更新**: 2026年10月8日

> **模式支持标记的复核方式**：本章每节的 `**模式支持**` 标记用 `[解释器 | 编译器 | 虚拟机]`
> 表示，取值含义见 [§0 模式支持标记说明](#模式支持标记说明)。
> 2026-10-08 的复核做法是：把每一节的示例代码块原样写成 `.old8` 文件，分别在三种模式下实际运行
> （`-f` / `-il` / `-vm`），按运行结果修正标记。标记与实际不符的地方在对应小节附「复核说明」。
> 需要说明的是：本章部分示例并非完整可运行程序（含占位符、依赖外部服务或依赖尚未实现的功能），
> 这类示例在三种模式下同样失败，无法用于判断模式差异，本次不做改动。

## 1. 简介

Old8Lang（老八语言）是一种动态类型编程语言，具有类似 C#/Java 的语法。它支持三种执行模式：

- **解释模式** (`-f`): 直接执行代码，无需编译，支持完整的类型推断和动态特性
- **IL 模式** (`-il`): 转译为 C# 后编译执行，性能更高，建议写全类型注解
- **虚拟机模式** (`-vm`): 编译为字节码后在虚拟机中执行，支持序列化和跨平台，已基本可用（仍有限制，见各节「复核说明」）

### 模式支持标记说明

本文档中每个语法特性都会标注各模式的支持情况：

- ✅ **完全支持**: 功能已实现且测试通过
- ⚠️ **部分支持**: 功能基本可用但有限制
- ❌ **不支持**: 功能未实现
- 🚧 **开发中**: 功能正在开发

**标记格式**: `[解释器 | 编译器 | 虚拟机]`

> **本文档只写语法。** 集合方法、内置函数、标准库模块的 API 清单已迁至
> [API_REFERENCE.md](./API_REFERENCE.md)——那里是全局函数、实例方法与各模块方法的唯一出处。
> 各特性在三种模式下的可用性见 [MODE_SUPPORT.md](./MODE_SUPPORT.md)。
> 执行模式的命令行用法见 [CLI_GUIDE.md](./CLI_GUIDE.md)。


## 2. 词法规则

### 2.1 文件头指令

**模式支持**: `[✅ | ✅ | ✅]`

文件头指令用于在文件开头声明配置信息和元数据，类似 Python 的 shebang 或编码声明。

**语法格式**：
```old8
#!<指令名> <指令值>
```

**规则**：
- 必须在文件最开头（空行和注释除外）
- 每行一个指令
- 遇到第一个非文件头指令的语句后，不再解析文件头指令
- 大小写不敏感

**元数据指令**（用于记录文件信息）：
```old8
#!encoding utf-8             // 文件编码
#!author 张三                 // 作者
#!version 1.0.0              // 版本号
#!date 2025-12-28           // 创建日期
#!description 文件描述       // 文件说明
```

**编译器/解释器配置指令**：
```old8
#!debug true                 // 启用调试输出
#!verify-il true             // 启用 IL 代码验证（IL 模式）
#!type-inference true        // 启用类型推断
#!typecheck checked          // 新增语义检查级别，取 dynamic、checked 或 strict
#!type-inference-debug false // 类型推断调试输出
#!optimize 2                 // 优化级别 (0-3)
```

**示例**：
```old8
#!encoding utf-8
#!author 老八
#!version 2.0
#!debug false
#!verify-il true

// 正常的代码从这里开始
func main():void {
    PrintLine("Hello, Old8Lang!")
}
```

### 2.2 注释

**模式支持**: `[✅ | ✅ | ✅]`

Old8Lang 支持两种注释：

#### 2.2.1 单行注释

**模式支持**: `[✅ | ✅ | ✅]`

使用 `//` 开头的单行注释：

```old8
// 这是一个注释
a <- 123  // 行尾注释也支持
```

#### 2.2.2 文档注释

**模式支持**: `[✅ | ✅ | ✅]`

使用 `///` 三斜线开头的文档注释，用于为函数、类、接口等添加文档说明：

```old8
/// 这是一个加法函数
/// 用于计算两个整数的和
/// 参数 a: 第一个整数
/// 参数 b: 第二个整数
/// 返回: 两个整数的和
func add(a:int, b:int):int {
    return a + b
}

/// 计算器类
/// 提供基本的算术运算功能
class Calculator {
    /// 私有字段，存储当前值
    private value:int <- 0

    /// 加法方法
    /// 将给定值加到当前值上
    func add(n:int):int {
        this.value <- this.value + n
        return this.value
    }
}
```

**文档注释特点**：
- 必须紧邻在函数、类或接口声明之前
- 可以有多行，每行都以 `///` 开头
- 会被保存在 AST 节点的 `DocComment` 属性中
- 可用于 IDE 集成，在 VSCode 等编辑器中显示悬停提示

### 2.3 标识符

**模式支持**: `[✅ | ✅ | ✅]`

标识符用于表示变量、函数、类等名称，规则如下：

- 必须以字母或下划线 `_` 开头
- 可以包含字母、数字和下划线
- 区分大小写
- 不能是关键字
- 单独一个 `_` 不是可用的变量名，只能作为弃元使用（见 [5.2.1](#521-弃元-_)）；`_name`、`__` 等含下划线的名称不受影响

示例：`myVar`, `_private`, `MyClass123`

### 2.4 关键字

**模式支持**: `[✅ | ✅ | ✅]`

全部保留字来自 `KeywordType` 枚举（共 71 个，区分大小写）：小写关键字不可作为标识符使用，`IF`、`DEL` 等大写写法则是普通标识符。`record` 与 `required` 是正式保留关键字，不能作为变量、参数、成员或函数名，也没有任何转义写法。其余上下文关键字统一登记在上下文词表中：`get`、`set`、`init`、`nameof`、`dsl`、`cdecl`、`stdcall`、`winapi`、`union`、`requires`、`ensures`、`invariant`、`result`、`type`、`distinct`、`old`、`value`、`scope`、`comptime`。它们只在各自语法位置生效，其他位置继续保留普通同名绑定：`union` 仅在 `union 名称[<...>] { ... }` 声明位置；`type` / `distinct` 仅在模块级类型声明开头；`requires` / `ensures` 仅在函数签名尾部引导规约子句；`invariant` 仅在类成员/循环条件与循环体之间且紧跟 `{` 时引导不变量；`result` 仅在 `ensures` 谓词内表示返回值；`old` 仅在同步实例方法的 `ensures` 内读取入口快照（操作数限 `this` 直接声明的私有标量字段）；`value` 是 `set`/`init` 访问器隐式参数名，也在精化类型谓词中绑定当前值，不是保留字；`scope` 仅在 `async scope { ... }` 组合中生效；`comptime` 仅在编译期表达式前缀位置生效（`comptime(x)` 仍可是普通调用）。

```
not null true false
if elif else then for while switch case default
func class enum mixin interface extends implements with where
return break continue throw yield defer del
try catch finally using
import from as extern protected public private static abstract
in is isnot and or xor
this super
async await
match select orderby ascending descending group by join on into let
lazy dynamic params new struct extension record required
```

> `spawn` 不是关键字，它是全局函数（如 `spawn(worker).Start()`）。

### 2.5 字面量

**模式支持**: `[✅ | ✅ | ✅]`

#### 2.5.1 整数字面量

**模式支持**: `[✅ | ✅ | ✅]`

表示十进制整数的值：

```old8
123
-456
0
999_999_999  // 数字分隔符（可选）
```

数字分隔符 `_` 只能位于两个数字之间，整数的十进制、浮点小数部分与科学计数法指数均适用；前导、连续、尾随下划线，以及紧邻小数点或指数符号的下划线会在词法阶段报 `SYNTAX_ERROR`（定位到该下划线）。数字字面量仅支持十进制，不支持进制前缀。

#### 2.5.2 浮点数字面量

**模式支持**: `[✅ | ✅ | ✅]`

表示浮点数值，支持科学计数法与数字分隔符：

```old8
3.14
-0.5
1.0
1_000.5_0
1.23e3      // 1230
1.23E-4     // 0.000123
2e10        // 20000000000
1_2e3_4     // 120000000000000
```

#### 2.5.3 字符串字面量

**模式支持**: `[✅ | ✅ | ✅]`

使用双引号 `"` 包围，支持转义序列：

```old8
"hello world"
"line1\nline2"
"quote: \"hello\""
""  // 空字符串
```

支持的转义序列：`\n`, `\t`, `\r`, `\\`, `\"`

三引号原始字符串 `"""..."""` 的开启与结束定界符各占独立一行；正文按结束行的缩进前缀去缩进，空行保持为空行，反斜杠按字面保留，CRLF/CR 统一为 LF。`$"""..."""` 在去缩进后按字符串模板规则插值。语法见 [4.8 字符串模板](#48-string-templates字符串模板)。

#### 2.5.4 字符字面量

**模式支持**: `[✅ | ✅ | ✅]`

使用单引号 `'` 包围，表示单个字符：

```old8
'a'
'1'
'\n'
'\\'
```

#### 2.5.5 布尔字面量

**模式支持**: `[✅ | ✅ | ✅]`

```old8
true
false
```

#### 2.5.6 空值字面量

**模式支持**: `[✅ | ✅ | ✅]`

```old8
null
```

### 2.6 运算符和分隔符

**模式支持**: `[✅ | ✅ | ✅]`

#### 算术运算符

**模式支持**: `[✅ | ✅ | ✅]`

| 运算符 | 含义 | 示例 | 结果 |
|-------|------|------|------|
| `+` | 加法 | `5 + 3` | `8` |
| `-` | 减法 | `5 - 3` | `2` |
| `*` | 乘法 | `5 * 3` | `15` |
| `/` | 除法 | `6 / 2` | `3` |
| `%` | 取模 | `7 % 3` | `1` |
| `^` | 幂运算 | `2 ^ 3` | `8` |

#### 比较运算符

**模式支持**: `[✅ | ✅ | ✅]`

| 运算符 | 含义 | 示例 |
|-------|------|------|
| `==` | 等于 | `5 == 5` → `true` |
| `!=` | 不等于 | `5 != 3` → `true` |
| `<` | 小于 | `3 < 5` → `true` |
| `>` | 大于 | `5 > 3` → `true` |
| `<=` | 小于等于 | `3 <= 5` → `true` |
| `>=` | 大于等于 | `5 >= 5` → `true` |

数值的 `==` 使用精确比较，不使用浮点误差容限；整数与浮点数可按数值比较。

#### 逻辑运算符

**模式支持**: `[✅ | ✅ | ✅]`

| 运算符 | 含义 | 示例 |
|-------|------|------|
| `and` 或 `&&` | 逻辑与 | `true and false` → `false` |
| `or` 或 `\|\|` | 逻辑或 | `true or false` → `true` |
| `xor` | 逻辑异或 | `true xor false` → `true` |
| `not` | 逻辑非 | `not true` → `false` |

#### 赋值和成员访问

**模式支持**: `[✅ | ✅ | ✅]`

| 运算符 | 含义 |
|-------|------|
| `<-` | 赋值 |
| `.` | 成员访问 |
| `:` | 类型注解 |
| `->` | 函数返回类型注解 |
| `?` | 三元条件 / 可空类型后缀 |

## 3. 数据类型

**模式支持**: `[✅ | ✅ | ✅]`

Old8Lang 是动态类型语言，变量在运行时可以改变类型。但支持可选的类型注解进行静态检查。

### 3.1 基本数据类型

**模式支持**: `[✅ | ✅ | ✅]`

| 类型名 | 描述 | 示例 |
|--------|------|------|
| `int` | 整数 | `123`, `-456` |
| `double` | 浮点数 | `3.14`, `1.23e-4` |
| `string` | 字符串 | `"hello"` |
| `char` | 字符 | `'a'` |
| `bool` | 布尔值 | `true`, `false` |
| `null` | 空值 | `null` |

### 3.2 复合数据类型

#### 3.2.1 数组（Array）

**模式支持**: `[✅ | ✅ | ✅]`

> **复核说明**：2026-10-08 实测虚拟机直接 `print`/`PrintLine` 数组时输出 .NET 类型名
> （`System.Object[]`）而非 `[1, 2]`；该问题已于 2026-10-10 修复，现三种模式直接打印
> 与 `.ToStr()` 输出一致。

有序集合，使用方括号 `[]`，长度固定：

```old8
arr <- [1, 2, 3, 4, 5]
arr <- [1, "two", 3.0]  // 元素可以是不同类型
arr[0]  // 访问第一个元素，结果为 1
arr[1]  // 访问第二个元素，结果为 "two"
```

数组字面量支持 `...items` 展开，来源须为数组或列表，按顺序浅拷贝元素；字符串、字典与
`null` 在求值到该元素时立即报错，后续元素不再求值：

```old8
items <- [2, 3]
combined <- [1, ...items, 4]   // [1, 2, 3, 4]
copied <- [...items]           // 元素引用共享，容器独立
```

#### 3.2.2 列表（List）

**模式支持**: `[✅ | ✅ | ✅]`

> **复核说明**（2026-10-08 实测）：虚拟机模式下 `Add`、`Remove`、`Count()`、索引访问都正常，
> 但直接 `print`/`PrintLine` 列表时输出 .NET 类型名
> （`System.Collections.Generic.List\`1[System.Object]`），改用 `.ToStr()` 可以正确输出 `[3, 4]`。

动态数组，使用花括号 `{}`，长度可变：

```old8
list <- {1, 2, 3}
list <- {"apple", "banana", "cherry"}
list.Add(4)          // 添加元素
list.Remove(2)       // 删除元素
list[0]              // 访问元素
```

列表字面量同样支持 `...items` 展开，规则与数组一致；只含展开元素时 `{...xs}` 仍是列表，
不会被解析为字典：

```old8
merged <- {0, ...[1, 2], 4}    // {0, 1, 2, 4}
fromList <- [0, ...{8, 9}, 10] // 列表来源展开进数组：[0, 8, 9, 10]
```

#### 3.2.3 字典（Dictionary）

**模式支持**: `[✅ | ✅ | ✅]`

> **复核说明**（2026-10-09 复核）：虚拟机模式下字典的构造、索引读写都正常，
> 遍历语义与顺序已与解释器/IL 对齐（见 §5.4.4）。剩余差异只有一处：
> 直接 `print`/`PrintLine` 字典时输出 .NET 类型名
> （`System.Collections.Generic.Dictionary\`2[...]`），改用 `.ToStr()` 正常。

键值对集合，使用花括号 `{}` 和冒号 `:`：

```old8
dict <- {"name": "Alice", "age": 30}
dict <- {1: "one", 2: "two", 3: "three"}
dict["name"]  // 访问值，结果为 "Alice"
dict["city"] <- "New York"  // 添加或更新
```

**列表和字典的区分**：
- 列表：`{1, 2, 3}` 或 `{}`（空列表）
- 字典：`{"key": value, ...}`（包含冒号）

#### 3.2.4 元组（Tuple）

**模式支持**: `[✅ | ✅ | ✅]`

固定长度的有序集合，使用圆括号 `()`：

```old8
tuple <- (1, "hello")
tuple <- (10, 20, 30)
// 访问方式：通过结构化模式或索引
```

命名元组可写为 `(name: "Ada", age: 30)`，名称会随赋值、返回值和闭包传递，可用 `u.name` 访问，也可按位置解构为 `(name, age) <- u`。

```old8
func info(prefix:string):tuple {
    return (prefix: prefix + "!", age: 18)
}
u <- info("hi")
PrintLine(u.prefix)       // hi!
(p, age) <- u             // p = "hi!", age = 18
```

调用实参支持尾部展开 `...expr`，也必须出现在尾部，但可以位于命名实参之前；展开来源须为数组或列表，每个展开表达式只求值一次。命名元组与展开在三种模式均受支持。

```old8
func add(a:int, b:int, c:int):int -> a + b + c
add(1, ...[2, 3])
add(...[1, 2], c: 3)
```

注意：Old8Lang 中元组可以嵌套，如 `(1, ("a", true))`

元组赋值支持嵌套模式，也可从数组或列表读取元素。右侧只求值一次，多余元素忽略；
元素不足或嵌套位置不是集合时会报错。

```old8
(a, (b, c)) <- (1, (2, 3))
(x, y) <- [4, 5, 6]
```

#### 3.2.5 范围（Range）

**模式支持**: `[✅ | ✅ | ✅]`

范围表达式返回数组。两个端点须同为整数或同为字符。字符范围按 UTF-16 码元顺序生成字符数组。

```old8
range <- [1~10]          // 从 1 到 10，包含两端
range <- [1~<10]         // 排除终点 10
range <- [1>~10]         // 排除起点 1
range <- [1>~<10]        // 排除两端
odds <- [1~10:2]         // [1, 3, 5, 7, 9]
reverseOdds <- [9~1:2]   // [9, 7, 5, 3, 1]
letters <- ['A'~'Z']     // 从 'A' 到 'Z' 的字符数组
lettersByTwo <- ['A'~'F':2] // ['A', 'C', 'E']
```

步长默认为 1，显式步长须为正整数表达式。端点决定升序或降序，序列从起点按步长推进。排除起点时跳过第一项，终点仅在步长恰好到达且允许包含时入列。


#### 3.2.6 原生 `Set<T>` 集合

**模式支持**: `[✅ | ✅ | ✅]`

原生哈希集合，无独立字面量，用构造函数创建：`Set()`、`Set({1, 2, 3})`、`Set<int>()`（也接受单个数组/列表）。
支持 `in` O(1) 成员判断、`Add` / `Remove` / `Contains` / `Clear` / `Count` / `ToList`、集合运算
`Union` / `Intersect` / `Except` / `SymmetricExcept` / `IsSubsetOf` / `IsSupersetOf`、`for x in s` 与 `.AsLazy()`；
相等/哈希按语言值语义（可嵌套 `Set` 与 `record`/标量），`JsonSerialize` 输出数组。

```old8
s <- Set({1, 2, 2, 3})       // 去重后 3 项
PrintLine(2 in s)             // true
s.Add(4)
u <- s.Union(Set({5}))
for x in u { PrintLine(x) }
```

#### 3.2.7 原生 `Bytes` 字节序列

**模式支持**: `[✅ | ✅ | ✅]`

不可变字节序列，替代用 `0..255` 整数列表/数组处理二进制的旧写法。构造：`Bytes()`、`Bytes(length)`（零填充）、
`Bytes([1, 2, 3])`、`Bytes(otherBytes)`，工厂 `Bytes.Alloc(n)` / `Bytes.FromUtf8(s)` / `Bytes.FromHex(hex)` /
`Bytes.FromBase64(s)` / `Bytes.FromList(list)`。支持索引（返回 `0..255` 的 `int`，支持负索引）、切片（返回 `Bytes`）、
`+` / `Concat`、`Length` / `Count`、`Slice`、`ToList`、`in`、`for`、`.AsLazy()`、`ToHex` / `ToBase64` / `ToUtf8` / `ToUtf8String`。
与 `File`、`Crypto`、`Net.WebSocketClient.SendBinaryAsync`、`Serialization` 直接互操作，旧整数列表入参保持兼容。

```old8
b <- Bytes.FromUtf8("hello")
PrintLine(b.ToHex())           // 48656c6c6f
PrintLine(b[0])                // 104
PrintLine(b[1:3].ToHex())      // 656c
PrintLine((b + Bytes([33])).ToUtf8String())  // hello!
```

## 4. 表达式

**模式支持**: `[✅ | ✅ | ✅]`

### 4.1 运算符优先级（从高到低）

**模式支持**: `[✅ | ✅ | ✅]`

下表按解析器 `ExpressionParser` 的实际调用层次排列（序号越大优先级越低）：

1. 基本表达式与成员访问：字面量、`(...)`、`[...]`、`{...}`、函数调用、`a.member`、`a?.member`、`a[i]`（`ParsePrimary` + `ParseDotExpr`）
2. 幂运算与一元运算：`^`（右结合）、一元 `-` / `!` / `not`。一元运算符的操作数本身按幂表达式解析，因此 `-2^2` 等于 `-(2^2)`
3. 后缀自增自减：`++`, `--`（`a*b++` 等于 `a*(b++)`）
4. 乘、除、模：`*`, `/`, `%`
5. 类型转换：`as`
6. 加、减：`+`, `-`
7. 比较、相等与成员判断：`<`, `>`, `<=`, `>=`, `==`, `!=`, `in`, `is`, `is not`（**同级**、左结合）
8. 逻辑与、异或、或：`and` 高于 `xor`，`xor` 高于 `or`；同级左结合。`&&`、`||`、`!` 已移除，仅预编译指令可用
9. 空值合并：`??`
10. 三元运算符：`?` `:`
11. 赋值与复合赋值：`<-`、`??<-`、`+<-`、`-<-`、`*<-`、`/<-`、`%<-`——它们都是**语句级**语法，不是表达式运算符。`??<-` 仅在左值为语言 null 时求值并写回右侧，其余五种复用对应二元运算；目标接收者、键与旧值只求值一次，异常不写回。安全索引 `?[` 与普通 `[` 同属基本表达式层，空接收者返回 null 且不求值索引键。

### 4.2 基本表达式

**模式支持**: `[✅ | ✅ | ✅]`

```old8
a <- 10
b <- 20
c <- a + b
d <- a > b ? "a is greater" : "b is greater"
```

### 4.3 成员访问

**模式支持**: `[✅ | ✅ | ✅]`

使用点号 `.` 访问对象成员和方法：

```old8
obj.field              // 访问字段
obj.method()           // 调用方法
obj.method(arg1, arg2) // 带参数的方法调用
```

安全成员访问 `?.` 在接收者为 `null` 时直接得到 `null`，不抛错；接收者非空时与普通 `.` 完全一致：

```old8
obj?.field             // obj 为 null 时结果是 null
obj?.method(arg)       // obj 为 null 时方法不调用，arg 也不求值
(a?.b) ?? fallback     // 与空值合并组合
```

- 接收者只求值一次。
- 只保护紧随其后的那一次成员访问：`a?.b.c` 等价于 `(a?.b).c`，`a?.b` 为 `null` 时取 `.c` 仍会报错，需要写成 `a?.b?.c`。
- 成员不存在、方法执行抛出的异常照常传播，不会被 `?.` 吞掉。
- IL 模式对值类型成员的结果按 `object` 装箱（与 `??` 的类型合并规则一致），引用类型成员保持原类型。

### 4.4 索引访问

**模式支持**: `[✅ | ✅ | ✅]`

使用方括号 `[]` 访问数组、列表、字典元素：

```old8
arr[0]       // 数组访问
list[1]      // 列表访问
dict["key"]  // 字典访问
dict[1]      // 字典也可以用数字作为键
a?[0]        // 安全索引：接收者为 null 时返回 null，不求值索引键
```

安全索引 `?[` 仅短路语言 `null`；非空接收者按普通索引处理（含负索引、缺键、越界与用户 `_getitem`）。安全切片与把 `?[` 放在赋值目标位置均为语法错误。

### 4.5 切片（Slice）

**模式支持**: `[✅ | ✅ | ✅]`

对数组或列表进行切片操作：

```old8
arr <- [1, 2, 3, 4, 5]
slice <- arr[1:3]  // 从索引 1 到 3（不包含 3）
```

### 4.6 类型转换

**模式支持**: `[✅ | ✅ | ✅]`

使用 `as` 关键字进行显式类型转换：

```old8
a <- 123
b <- a as double      // 转换为 double
c <- b as int         // 转换为 int
d <- a as string      // 转换为 string
```

### 4.7 三元表达式

**模式支持**: `[✅ | ✅ | ✅]`

条件表达式：

```old8
max <- a > b ? a : b
message <- x == 0 ? "zero" : "non-zero"
```

### 4.8 String Templates（字符串模板）

**模式支持**: `[✅ | ✅ | ✅]`

使用 C# 风格的字符串模板，`$"..."` 中使用 `{}` 嵌入表达式：

```old8
name <- "Alice"
age <- 30
message <- $"My name is {name}, I'm {age} years old."

// 转义大括号
escaped <- $"This is {{escaped}} bracket"
mixed <- $"Value: {x + 1}, Literal: {{5}}"

// 格式说明与列宽（格式在补齐前生效，不做截断）
price <- 19.9
ratio <- 0.125
id <- 42
PrintLine($"{price:F2}")          // 19.90
PrintLine($"{ratio:P1}")          // 12.5%
PrintLine($"{id:D6}|{id:X4}")     // 000042|002A
PrintLine($"[" + $"{name,-4}" + "]") // 左对齐；正列宽右对齐

// 多行原始字符串与原始模板
text <- """
    line1
    c:\temp\new
    """
tpl <- $"""
    value={price:F2}
    brace={{ok}}
    """
```

- 插值表达式后可选 `:格式` 与 `,列宽`（如 `{price,10:F2}`），格式支持 `F`/`P`/`D`/`X`，精度 0–99，列宽绝对值不超过 4096；负数表示左对齐。格式按固定文化（InvariantCulture）输出，不随进程文化变化。
- 每个插值表达式按从左到右恰好求值一次；顶层三元、切片、字典索引、命名参数与嵌套调用可直接作为插值表达式；`{{`/`}}` 输出字面量花括号。
- 非法格式说明符、越界精度或列宽在解析期报 `SYNTAX_ERROR`；运行时值类型与格式不匹配报 `TYPE_ERROR`。
- 三引号原始字符串保留反斜杠、按结束行缩进去除公共缩进、规范化 CRLF/CR 为 LF；起始或结束定界符未独立成行、缺少共同缩进前缀或未闭合均在解析期报 `SYNTAX_ERROR`，位置映射回原始源行。
- 原始模板 `$"""..."""` 先去缩进再解析插值与转义 `{{`/`}}`；插值语法错误映射回原始行号。`dsl <id> """..."""` 不走本规则，原文块不插值、不去缩进。

### 4.9 Switch 表达式

**模式支持**: `[✅ | ✅ | ✅]`

Switch 表达式提供了模式匹配功能，是一种返回值的表达式（类似三元表达式）；`match` 已不再是合法入口。

#### 4.9.1 基本语法

**模式支持**: `[✅ | ✅ | ✅]`

```old8
// 推荐写法：前缀 switch 表达式
result <- switch value {
    case pattern1 -> expression1
    case pattern2 -> expression2
    default -> defaultExpression
}

// 另一条 switch 表达式
result2 <- switch value {
    case pattern1 -> expression1
    default -> defaultExpression
}

// 语句位置直接以 switch 开头仍按 switch 语句（块分支）解析；
// 若要在语句位置执行并丢弃 switch 表达式结果，可用括号包裹：
(switch value {
    case 1 -> PrintLine("one")
    default -> PrintLine("other")
})
```

> 同一结构中不允许混写箭头分支（`->`）与块分支（`{ ... }`）。

#### 4.9.2 模式类型

Switch 表达式支持以下 10 类模式：

1. **值匹配**：匹配特定的值

```old8
result <- switch 2 {
    case 0 -> "zero"
    case 1 -> "one"
    case 2 -> "two"
    default -> "other"
}
// result 为 "two"
```

2. **变量绑定**：将匹配的值绑定到一个变量

```old8
value <- 42
result <- switch value {
    case 0 -> "zero"
    case x -> "The value is " + x.ToStr()
}
// result 为 "The value is 42"
// 变量 x 在表达式中可用，作用域仅限于该 case
```

3. **通配符**：使用 `_` 匹配任何值（通常用作默认分支）

```old8
result <- switch 999 {
    case 1 -> "one"
    case 2 -> "two"
    default -> "unknown"
}
// result 为 "unknown"
```

4. **范围匹配**：`case [start~end] ->`，端点写法与范围字面量一致（`~` 含两端、`~<` 排末尾、`>~` 排起始、`>~<` 两端都排）

```old8
result <- switch score {
    case [90~100] -> "A"
    case [60~<90] -> "Pass"
    case [0~<60] -> "Fail"
}
```

5. **元组解构**：`case (x, 0) ->`，按位置匹配元组元素

```old8
pair <- (1, 0)
result <- switch pair {
    case (x, 0) -> "second is zero, first is " + x.ToStr()
    case (0, y) -> "first is zero, second is " + y.ToStr()
    case (_, _) -> "both non-zero"
}
```

6. **类型匹配 + 守卫**：`case x:int if condition ->`，同时绑定变量、校验类型并可附加条件

```old8
result <- switch value {
    case n:int if n > 0 -> "positive int"
    case n:int -> "non-positive int"
    case s:string -> "string"
    default -> "other"
}
```

7. **列表模式**：`case [a, b] ->`、`case [head, ..tail] ->`，匹配数组/列表；无剩余捕获时要求长度完全相等，剩余捕获是独立浅拷贝列表。`[start~end]` 仍优先按范围模式解析

```old8
result <- switch values {
    case [] -> "empty"
    case [only] -> "one: " + only.ToStr()
    case [head, ..tail] -> "head is " + head.ToStr()
}
```

8. **对象模式**：`case {name: n, age: a} ->`，按字段名读取类实例或字符串键字典的成员；任一字段缺失即不匹配，字段目标可继续嵌套结构模式或写 `_`

```old8
result <- switch person {
    case {name: n, age: a} if a >= 18 -> n
    case {name: n} -> "underage " + n
}
```

9. **可辨识联合标签模式**：`case LoadState<string>.Success(text) -> ...` 或省略可推断类型实参的 `case LoadState.Success(text) -> ...`。模式按名义声明身份、标签与显式泛型实参匹配；泛型实参不一致时不命中。只有覆盖某标签全部负载的无守卫分支才从穷尽域移除该标签；该标签全部覆盖后的同标签分支（含带守卫、字面量或部分负载）报不可达诊断。

```old8
union LoadState<T> {
    Loading
    Success(data:T)
    Failed(message:string)
}

func Label(state:LoadState<string>):string {
    return switch state {
        case LoadState.Loading -> "loading"
        case LoadState<string>.Success(text) -> text
        case LoadState.Failed(reason) -> reason
    }
}
```

10. **`default` 分支**：`default -> expr` 是无条件兜底且只能出现一次、位于末尾；顶层无守卫的 `case _ -> expr` 不再合法，带守卫的 `case _ if 条件 -> expr` 仍作为条件通配分支

```old8
result <- switch 9 {
    case 1 -> "one"
    default -> "other"
}
```

#### 4.9.3 支持的类型

Match 表达式支持所有基本类型的匹配：

```old8
// 整数匹配
int_result <- switch 2 {
    case 1 -> "one"
    case 2 -> "two"
    default -> "other"
}

// 字符串匹配
name <- "Alice"
greeting <- switch name {
    case "Bob" -> "Hello Bob!"
    case "Alice" -> "Hi Alice!"
    default -> "Hello stranger!"
}

// 布尔值匹配
flag <- true
status <- switch flag {
    case true -> "enabled"
    case false -> "disabled"
}

// 字符匹配
grade <- 'A'
description <- switch grade {
    case 'A' -> "Excellent"
    case 'B' -> "Good"
    case 'C' -> "Average"
    default -> "Invalid"
}

// 浮点数匹配
pi <- 3.14
constant <- switch pi {
    case 2.71 -> "Euler's number"
    case 3.14 -> "Pi"
    default -> "Unknown"
}
```

#### 4.9.4 返回值

Match 表达式可以返回任何类型的值：

```old8
// 返回字符串
message <- switch status {
    case 0 -> "OK"
    case 1 -> "Error"
    default -> "Unknown"
}

// 返回数值
multiplier <- switch level {
    case 1 -> 10
    case 2 -> 20
    case 3 -> 30
    default -> 1
}

// 返回复杂表达式的结果
result <- switch x {
    case 0 -> calculate(0)
    case n -> calculate(n * 2)
}
```

#### 4.9.5 匹配规则

- **顺序匹配**：从上到下依次检查每个 case，执行第一个匹配的分支
- **必须有匹配**：如果没有任何 case 匹配，会抛出 `InvalidOperationError` 异常
- **建议使用兜底分支**：建议在最后添加 `default ->` 作为无条件兜底，避免运行时错误

```old8
// 不推荐：可能抛出异常
result <- switch value {
    case 1 -> "one"
    case 2 -> "two"
}

// 推荐：添加默认分支
result <- switch value {
    case 1 -> "one"
    case 2 -> "two"
    default -> "other"
}
```

#### 4.9.6 变量作用域

变量绑定模式中的变量作用域仅限于该 case 的表达式：

```old8
outer_x <- 100

result <- switch 42 {
    case x -> "matched: " + x.ToStr()  // x = 42，仅在此表达式中有效
}

// outer_x 仍然是 100，不受影响
PrintLine(outer_x.ToStr())  // 输出: 100
```

#### 4.9.7 嵌套 Switch

Match 表达式可以嵌套使用：

```old8
result <- switch category {
    case "A" -> switch level {
        case 1 -> "A1"
        case 2 -> "A2"
        default -> "A-other"
    }
    case "B" -> switch level {
        case 1 -> "B1"
        case 2 -> "B2"
        default -> "B-other"
    }
    default -> "unknown"
}
```

#### 4.9.8 `or` 模式（`|`）

**模式支持**: `[✅ | ✅ | ✅]`

在 `switch` 分支与 `is` 匹配中用 `|` 组合多个模式（从左到右短路匹配），复用逻辑或符号：

```old8
switch state {
    case 1 | 2 | 3 -> "small"
    case State.Empty | State.Failed -> "none"
    case {kind: "a", value: v} | {kind: "b", value: v} -> v.ToStr()
    default -> "other"
}
if value is int | string { PrintLine("scalar") }
```

约束：若分支包含变量绑定，所有分支必须绑定**完全相同的变量名集合**，否则解析期报 `SYNTAX_ERROR`
（如 `State.Ok(x) | State.Err(x)` 合法，`State.Ok(x) | State.Err(y)` 拒绝）。嵌套结构模式元素也支持 `|`
（如 `[1 | 2, State.Ok(3 | 4)]`）；守卫条件只作用于整个 or 分支。穷尽性分析将无守卫 or 分支的标签展开为并集。

### 4.10 圆括号惰性推导式

**模式支持**: `[✅ | ✅ | ✅]`

圆括号形式 `(投影 for 变量 in 来源 if 条件)` 生成**惰性序列**：创建时只求值一次最外层来源，取遍历器、条件过滤与投影都推迟到消费时逐项进行。方括号列表推导式 `[...]` 保持立即求值不变。

```old8
lazy <- (x * 2 for x in [1, 2, 3])
PrintLine(lazy.ToList())          // [2, 4, 6]

odds <- (x for x in [1, 2, 3, 4] if x % 2 == 1)
PrintLine(odds.ToList())          // [1, 3]

pairs <- (x + y for x in [1, 2] for y in [10, 20])
PrintLine(pairs.ToList())         // [11, 21, 12, 22]
```

- 每个 `for` 段绑定一个变量，可带多个 `if` 条件（按逻辑与组合）。
- 可重复遍历的来源（数组、列表、范围）每次消费都重新执行过滤与投影；单次来源（生成器等）被消费后再遍历报 `INVALID_OPERATION_ERROR`。
- 外层变量晚绑定：消费时读取外层变量的当前值。
- 惰性序列可交给 `Where`/`Select`/`Take` 等惰性操作继续组合，见 [API_REFERENCE.md](./API_REFERENCE.md#27-惰性序列)。

### 4.11 原文嵌入 DSL 块

**模式支持**: `[✅ | ✅ | ✅]`

`dsl <id> """…"""` 把一段原文交给项目启用的 DSL 插件执行，结果是该插件所属的 `object` 值。
核心只识别原文边界，DSL 内部的解析与执行完全由插件负责；新增 DSL 不需要修改核心。

```old8
import TestDsl

piece <- dsl echo """
line1
// 原文：不是注释，也不是预处理指令
"引号" \ 反斜杠
"""
PrintLine(TestDsl.PayloadText(piece))
PrintLine(piece.TypeToString())   // object
```

**原文边界**

- 开启行为 3 个及以上连续双引号，其后只允许水平空白和换行；DSL id 是区分大小写的普通标识符，不接受运行期计算。
- 正文从开启行换行之后开始，到关闭行起始之前结束：**不转义、不插值、不去缩进、不规范化换行**，内部引号、注释、括号和反斜杠原样交给插件。
- 关闭行为水平空白 + 与开启行**等量**的双引号 + 水平空白，其后必须是换行或文件结尾；正文里出现等量引号串时，增大引号数量。关闭行的缩进不进入正文。
- `dsl` 是上下文关键字：只在完整匹配 `dsl <id> <原文块>` 时识别，字符串与注释里的 `dsl` 不触发；禁用的条件编译分支整块跳过。
- 空正文在语法上合法，是否接受由插件决定。

**执行与结果**

- 三种模式都在运行期求值且共用同一运行时服务：`-s` 和编译阶段不执行 DSL、不读取 DSL 内部导入、不写导出文件。
- 未到达的分支不执行；循环体每次迭代执行一次；结果未被使用的表达式也不会被优化删除。
- 结果是插件所属的 `object` 值：打印得到插件负载的文本，`TypeToString()` 为 `object`；领域操作只能通过该插件导出的普通模块完成，其他插件或宿主解包会报错。
- 宿主未注册对应 DSL 时在求值期报 `DSL_PLUGIN_NOT_FOUND`（不会退回解释器或其他注册）；插件内部错误统一包装为 `DSL_EXECUTION_FAILED`，插件返回空结果报 `DSL_INVALID_RESULT`；没有宿主上下文时 IL 报 `DSL_HOST_CONTEXT_MISSING`。
- 插件报告的诊断带正文行列与真实源文件：正文第 n 行映射到开启行之后的第 n 行，列号保持插件报告的正文列。

**插件启用**

插件在 `o8package.json` 的 `old8lang.plugins` 中显式声明，版本取自同文件 `References`，只读取已还原的包，运行时不自动安装：

```json
{
  "name": "demo",
  "old8lang": {
    "plugins": [
      {
        "packageId": "demo.dsl",
        "entryAssembly": "Demo.Dsl.dll",
        "entryType": "Demo.Dsl.PluginFactory"
      }
    ]
  },
  "References": [
    { "PackageId": "demo.dsl", "Version": "^1.0.0" }
  ]
}
```

### 4.12 `nameof` 名称解析

**模式支持**: `[✅ | ✅ | ✅]`

`nameof(名字)` 或 `nameof(obj.成员)` 在编译/解析期解析为名字末段的字符串，不执行任何 getter 或用户函数：

```old8
nameof(x)          // "x"
nameof(user.name)  // "name"
```

- 仅接受简单名字或可证明的点链；调用、索引、字面量与 `_` 弃元报 `SYNTAX_ERROR`。
- 名字必须在可见作用域、导入、类/继承/接口成员或待处理类语法中可解析，否则在解释模式执行期或 IL/VM 编译期报 `NAME_ERROR`；存在用户函数 `nameof` 时回退普通调用。

## 5. 语句

**模式支持**: `[✅ | ✅ | ✅]`

### 5.1 块语句

**模式支持**: `[✅ | ✅ | ✅]`

用花括号 `{}` 包围多个语句：

```old8
{
    a <- 1
    b <- 2
    c <- a + b
}
```

### 5.2 变量声明

**模式支持**: `[✅ | ✅ | ✅]`

使用赋值运算符 `<-` 声明和初始化变量：

```old8
a <- 123              // 声明并赋值
b <- 3.14             // 类型自动推断为 double
name <- "Alice"       // 类型自动推断为 string
```

#### 5.2.1 弃元 `_`

**模式支持**: `[✅ | ✅ | ✅]`

`_` 只能作为弃元存在，不能作为变量名：它从不建立绑定，也不能被读取。右侧表达式照常求值一次（副作用、异常都保留），结果被丢弃，也不进入闭包捕获环境。

```old8
_ <- Calculate()              // 求值一次并忽略结果
(value, _) <- GetPair()       // 解构中的元素弃元
(_, _, result) <- GetTriple()
(value, (_, result)) <- GetNested()
{name: _, age: personAge} <- person   // 对象解构：只有显式别名目标 `_` 是弃元，属性键不能写 `_`
```

- 带类型注解的弃元声明 `_ : int <- ...` 在解析阶段直接报错；需要保存值时请使用正常变量名。
- 解构仍执行原有的结构、元素数量与类型校验，忽略元素不隐藏错误。
- 弃元不能作为值读取；`_name`、`__` 等仍是普通标识符。
- 函数形参（Lambda 与具名函数）以及 `for _ in items` / `async for _ in items` 的循环变量写 `_` 时一律是弃元，规则见 [5.4.4](#544-for-in-循环)、[5.6.6](#566-lambda-表达式)。
- 成员、属性与类型名同样不能是 `_`：类/接口/mixin 类型名、类字段与方法名、枚举成员名、函数名，以及 `obj._` 形式的读取、调用与赋值和对象解构属性键 `{_: value}` 都在解析阶段报错。普通字典字符串键（如 `d["_"]`）不受影响；`switch` 模式中的 `_` 通配规则不变。

#### 5.2.2 剩余解构 `[head, ..tail]`

**模式支持**: `[✅ | ✅ | ✅]`

在数组解构末尾用 `..名称` 捕获其余元素；固定目标与剩余捕获之间用逗号分隔，`.._` 只校验
长度、不建立绑定。来源必须是数组或列表，固定目标与剩余捕获都在校验通过后才写入：

```old8
[head, ..tail] <- [1, 2, 3, 4]   // head = 1，tail = [2, 3, 4]
[first, second, ..rest] <- [10, 20, 30]  // rest = [30]
[a, b, .._] <- [7, 8]            // 恰好相等：只剩长度校验，不绑定剩余
[..all] <- [4, 5]                // 纯尾部捕获：all = [4, 5]
```

- `..tail` 必须位于末尾；同一模式内不得重复绑定变量，解析阶段即报错。
- 来源不是数组/列表报类型错误；固定元素不足时整个解构失败，已存在的目标保持原值。
- 右侧只求值一次；`tail` 是独立列表（浅拷贝），修改它不影响来源。
- 目标可以是已有变量或带类型注解/`const` 的绑定；类型或只读约束在写入处校验。

#### 5.2.3 复合赋值与空合并写回

**模式支持**: `[✅ | ✅ | ✅]`

`??<-`、`+<-`、`-<-`、`*<-`、`/<-`、`%<-` 为语句级复合赋值：`a ??<- b` 仅在 `a` 为语言 `null` 时求值 `b` 并写回；其余运算符复用对应二元运算与重载，成功后写回。目标接收者、索引键与旧值只求值一次；运算或右侧求值抛出异常时不写回；异步挂起恢复后使用保存的目标与旧值，不重复求值。只接受已有变量、普通成员或单项索引目标，切片、安全索引、`?.`、多级索引和 `_` 均报语法错误。

```old8
count <- 1
count +<- 2        // 3
value ??<- fallback // 仅 value 为 null 时求值 fallback
```

#### 5.2.4 `const` 只读绑定

**模式支持**: `[✅ | ✅ | ✅]`

`const` 作为类型位置（冒号后）的注解标记只读绑定：`ro : const <- 1`、参数 `ro: const <- 5`，绑定后写入/复合赋值
报 `TYPE_ERROR`，`del` 报 `INVALID_OPERATION_ERROR`。`const` 本身仍是可用标识符（如 `const <- 3`），不成为保留字。

```old8
ro : const <- 1
// ro <- 2       // TYPE_ERROR：不能修改 const 变量
func read(x: const <- 5):int {
    value: const <- x
    return value
}
```

### 5.3 类型注解

**模式支持**: `[✅ | ✅ | ✅]`

使用冒号 `:` 为变量添加类型注解：

```old8
a:int <- 123          // 明确指定为 int 类型
b:double <- 3.14      // 明确指定为 double 类型
c:string <- "hello"   // 明确指定为 string 类型

// 类型不匹配会导致错误
x:int <- 123
x <- "hello"  // ❌ 错误：不能将 string 赋值给 int 类型的变量
```

#### 5.3.1 可空类型

**模式支持**: `[✅ | ✅ | ✅]`

可空类型注解使用问号 `?` 后缀，表示变量可以存储指定类型的值或 `null`：

```old8
// 可空类型注解
a:int? <- 123         // 可以是 int 或 null
b:int? <- null        // 赋值为 null

c:string? <- "hello"  // 可以是 string 或 null
d:string? <- null

// 函数参数中的可空类型
func processValue(value:int?):void {
    if value == null {
        PrintLine("值为空")
    } else {
        PrintLine("值: " + value.ToStr())
    }
}

// 函数返回值的可空类型
func findValue(arr:list, target:int):int? {
    for i <- 0, i < arr.Length(), i <- i + 1 {
        if arr[i] == target {
            return i
        }
    }
    return null  // 没有找到，返回 null
}
```

**可空类型的特点：**
- 可空类型的变量既可以存储指定类型的值，也可以存储 `null`
- 非可空类型（如 `int`）不能被赋值为 `null`
- 可空类型在运行时会进行类型检查，确保类型安全

**非可空注解接受 `null` 的范围（三模式一致）：**
- 值类型注解（`int`、`double`、`bool`、`char` 等）拒绝 `null`。
- 联合类型任一成员接受 `null` 即接受：`int|string` 接受 `null`，`int|double` 拒绝；交叉类型 `A & B` 要求所有成员都接受。
- 已解析的引用类型注解（`string`、用户类等）接受 `null`。
- `object`、`any` 与省略注解的绑定接受 `null`。
- 未解析的类型名（如 `NonExistentType <- null`）**不**默认可空，按原有类型解析错误处理，不因赋 `null` 而放行。
- 声明后的后续赋值（含函数写全局、闭包写回外层局部、方法写字段）持续按声明注解校验，`del` 后注解随绑定一起清除。

**支持的可空类型：**
- `int?` - 可空整数
- `double?` - 可空双精度浮点数
- `string?` - 可空字符串
- `bool?` - 可空布尔值
- `char?` - 可空字符
- `any?` - 可空任意类型

### 5.4 控制流语句

**模式支持**: `[✅ | ✅ | ✅]`

#### 5.4.1 if-elif-else 语句

**模式支持**: `[✅ | ✅ | ✅]`

```old8
if x > 10 {
    PrintLine("x is greater than 10")
} elif x > 5 {
    PrintLine("x is greater than 5")
} else {
    PrintLine("x is less than or equal to 5")
}
```

**条件必须是布尔值**（2026-12-12 裁决）：`if` / `elif` 的条件表达式结果类型必须是 `bool`，整数、字符串、`null` 等非布尔值不做隐式真值转换，三模式统一在运行期报 `TYPE_ERROR`。

条件支持模式绑定：`if value is int n and n > 0 { ... }`，类型、对象、列表模式可在 `and` 左侧或后续 `and` 项中绑定变量，绑定只在成功路径可见，不泄漏到分支外。重复绑定、覆盖同作用域已有变量、在 `or`/`xor`/否定中绑定或在成功前读取均报语法错误；分支结束后可重新声明同名普通变量。

#### 5.4.2 for 循环

**模式支持**: `[✅ | ✅ | ✅]`

基于条件的循环：

```old8
for i <- 0, i < 10, i++ {
    PrintLine("i = " + i)
}

// 也可以使用 -- 递减
for i <- 10, i > 0, i-- {
    PrintLine("i = " + i)
}
```

#### 5.4.3 while 循环

**模式支持**: `[✅ | ✅ | ✅]`

```old8
while x < 100 {
    x <- x * 2
}
```

#### 5.4.4 for-in 循环

**模式支持**: `[✅ | ✅ | ✅]`

遍历集合的元素：

```old8
items <- [1, 2, 3, 4, 5]
for item in items {
    PrintLine(item)
}

// 遍历字典（键值对）
dict <- {"a": 1, "b": 2}
for (key, value) in dict {
    PrintLine(key + " = " + value)
}

// 单变量遍历字典：三种模式一致，绑定到 (键, 值) 元组，且按插入顺序
dict <- {"a": 1, "b": 2}
for pair in dict {
    PrintLine(pair[0] + " = " + pair[1])
}
// （2026-10-09 对齐：解释器一直是元组 + 插入序；IL 实测同为元组 + 插入序；
//   虚拟机此前绑定「键」且顺序为插入序的逆序，已修正为与二者一致。）

// 循环变量是每轮的局部绑定：允许在体内重新赋值（三模式一致）
for x in list {
    x <- x + 1  // 只影响本轮绑定，下一轮仍从集合元素重新赋值
}
```

**循环变量重新赋值**（2026-12-12 裁决）：`for x in items { x <- ... }` 三模式均允许，不修改源集合，也不影响后续轮次的取值；此前文档标注为错误的表述已按实测修订。

**循环变量弃元**：循环变量写 `_` 时一律是弃元（`for _ in items`、`async for _ in items`、字典多标识符解构中的任一位置）：遍历、元素获取及其副作用照常执行，但不创建名为 `_` 的绑定，循环体内不能读取 `_`。

#### 5.4.5 switch 语句

**模式支持**: `[✅ | ✅ | ✅]`

```old8
switch x {
    case 1 {
        PrintLine("x is 1")
    }
    case 2 {
        PrintLine("x is 2")
    }
    default {
        PrintLine("x is something else")
    }
}
```

#### 5.4.6 using 语句（资源管理）

**模式支持**: `[✅ | ✅ | ✅]`

using 语句提供自动资源管理，确保资源在使用完毕后自动释放：

```old8
// 形式1：带变量声明
using mutex <- MutexCreate() {
    MutexLock(mutex)
    PrintLine("持有互斥锁")
    MutexUnlock(mutex)
}  // 自动调用 MutexDispose(mutex)

// 形式2：使用已有变量
ch <- ChannelCreate()
using ch {
    ChannelSend(ch, 123)
    value <- ChannelReceive(ch)
    PrintLine(value)
}  // 自动调用 ChannelDispose(ch)
```

**特性**：
- 使用 try-finally 实现，即使发生异常也会正确释放资源
- 支持所有返回资源 ID（int）并具有对应 Dispose 函数的资源
- 所有三种模式均完全支持（解释器、编译器、虚拟机）
- 通道既可传 `Channel()` / `Channel(capacity)` 返回的并发资源对象，也可继续使用 `ChannelCreate()` 等全局函数返回的整数 ID

> **`await using`**：仅在允许挂起的异步函数内使用；资源须非空且提供零参 `DisposeAsync()` 返回可等待任务。正常结束、异常、提前返回、跳转和取消都等待释放一次；嵌套资源逆序释放；主体和清理同时失败时抛 `AggregateError`（主体错误在前）。

#### 5.4.7 select 语句（Channel 多路选择）

**模式支持**: `[✅ | ✅ | ✅]`

select 语句实现 Go 风格的 Channel 多路选择：

```old8
ch1 <- ChannelCreateBounded(1)
ch2 <- ChannelCreateBounded(1)
ch3 <- ChannelCreate()
ChannelSend(ch3, 999)

select {
    case ch1 <- 100 -> {
        PrintLine("成功发送 100 到 ch1")
    }
    case value from ch3 -> {
        PrintLine("从 ch3 接收到: " + value.ToStr())
    }
    default -> {
        PrintLine("所有 channel 都不可用")
    }
}
```

**语法**：
- **发送操作**：`case channel <- value -> { ... }`
- **接收操作**：`case variable from channel -> { ... }`
- **默认分支**：`default -> { ... }`

**特性**：
- 使用轮询策略检查多个 Channel
- 执行第一个可用的 case（发送或接收）
- 如果没有 case 可用且存在 default 分支，立即执行 default
- 如果没有 case 可用且没有 default，阻塞直到某个 case 变为可用
- 接收操作使用 `from` 关键字，清晰区分发送和接收，避免语法歧义
- 所有三种模式均完全支持（解释器、编译器、虚拟机）

#### 5.4.8 defer 语句（延迟执行）

**模式支持**: `[✅ | ✅ | ✅]`

defer 语句用于在函数返回前延迟执行语句或代码块，类似 Go 语言的 defer。

```old8
func example():void {
    PrintLine("开始执行")
    defer PrintLine("函数即将返回")
    PrintLine("函数主体")
}
// 输出：
// 开始执行
// 函数主体
// 函数即将返回
```

**defer 代码块**：

```old8
func cleanup():void {
    file <- OpenFile("data.txt")
    defer {
        CloseFile(file)
        PrintLine("文件已关闭")
    }
    // 文件操作...
}
```

**defer 执行顺序（后进先出 LIFO）**：

```old8
func testOrder():void {
    defer PrintLine("defer 1")
    defer PrintLine("defer 2")
    defer PrintLine("defer 3")
    PrintLine("函数体执行")
}
// 输出：
// 函数体执行
// defer 3
// defer 2
// defer 1
```

**defer 访问局部变量**：

```old8
func testVariable():void {
    x <- "初始值"
    defer PrintLine("defer看到的x: " + x)
    x <- "修改后的值"
    PrintLine("函数体中的x: " + x)
}
// 输出：
// 函数体中的x: 修改后的值
// defer看到的x: 修改后的值
```

**defer 与 return**：

```old8
func withReturn():int {
    defer PrintLine("即将返回")
    return 42
}
// defer 在 return 前执行，但不影响返回值
```

**特性**：
- **函数级作用域**：defer 在函数返回前执行，而非代码块结束时
- **LIFO 执行顺序**：多个 defer 按后进先出的顺序执行
- **变量访问**：defer 可以访问函数的局部变量，看到的是 defer 执行时的变量值
- **异常安全**：defer 使用 try-finally 实现，即使发生异常也会执行
- **defer 中的异常**：defer 语句中的异常会被捕获并打印，不会阻止其他 defer 的执行
- **适用场景**：资源清理、日志记录、性能统计等

**与 using 的区别**：
- `using`：专门用于自动资源管理（Dispose），作用域为代码块
- `defer`：通用的延迟执行机制，作用域为函数，支持任意语句

#### 5.4.9 del 语句（变量删除）

**模式支持**: `[✅ | ✅ | ✅]`

`del identifier` 删除最近可见的同名变量绑定：

```old8
data <- LoadData()
alias <- data
del data
// PrintLine(data)  // ❌ 读取已删除变量报错
PrintLine(alias)    // ✅ 别名仍指向原对象

data <- LoadData()  // 普通赋值恢复原绑定
```

**语义**：
- 删除让绑定进入“已删除”状态，与合法的 `null` 不同；保留名称、类型约束与绑定身份，直到作用域结束。
- 读取已删除的变量、重复删除、删除不存在的名字都会报错。
- 删除后不回退查找外层同名变量、导入符号或内置符号；重新赋值恢复同一绑定并沿用已有类型约束。
- 支持局部变量、参数、全局变量以及闭包捕获的绑定；捕获同一绑定的闭包双向观察删除与恢复。
- 只读（`const`）变量不能删除；解释器还会拒绝删除锁定变量（IL/VM 的 `lock` 本身不建立真实锁定，属既有差异）。类、函数、模块声明与导入符号不能删除；保存函数值的普通变量可以删除。
- 删除只清除该绑定保存的旧值引用，不影响别名指向的对象，不清空对象内容、不调用 `Dispose`、不强制 GC。
- 仅支持单个标识符：`del obj.field`、`del items[index]`、`del a, b` 均不合法。
- `del` 是保留字，只能小写书写；`Del`、`delX` 等仍是普通标识符。

**模式差异**：IL 模式与 VM 模式在编译期检查删除目标（未声明或只读变量直接编译/字节码生成失败），解释器在运行期报错，可观察结果都是失败。

### 5.5 函数装饰器

**模式支持**: `[✅ | ✅ | ✅]`

函数装饰器是一种语法糖，允许在函数定义时使用 `@decorator` 语法来包装和增强函数行为。装饰器在运行时自动应用，可以用于日志记录、缓存、权限检查等场景。

> **复核说明**（2026-10-08 实测，同日修复虚拟机模式）：
> - 解释器模式：`@decorator` 正常生效。
> - IL 模式：装饰器代码可以编译，但运行期抛 `Object reference not set to an instance of an object`。
> - 虚拟机模式：**已支持**。此前装饰器会被静默绕过（`@twice` 包装的 `inc(10)` 返回 `11` 而非 `12`），
>   原因有两处：包装闭包捕获不到「被装饰的函数」这个外部变量（闭包捕获分析漏掉了调用表达式里的
>   标识符），以及按函数名调用时走了编译期确定的函数下标、绕过运行期被改写的全局绑定。
>   两者均已修复，`tests/Old8Lang.Tests.Backends/VirtualMachine/Functions/VMDecoratorTests.cs` 覆盖了
>   无参/带参/多参/多层堆叠/递归/缓存/跨函数调用/序列化重载等写法。
> - 虚拟机模式**不支持异步函数的装饰器**（`@decorator async func`），会报
>   `VM_UNSUPPORTED_ERROR`，而不是像以前那样静默丢弃装饰器。

#### 5.5.1 基本装饰器语法

**无参数装饰器**：

```old8
// 定义装饰器函数
func log(targetFunc) {
    PrintLine("装饰器被调用")
    return targetFunc
}

// 使用装饰器
@log
func myFunc(x:int):int {
    return x * 2
}
```

**带参数的装饰器**：

```old8
// 定义带参数的装饰器
func cache(timeout) {
    PrintLine("缓存超时: " + timeout.ToStr())
    return (targetFunc) -> {
        // 返回包装函数
        return targetFunc
    }
}

// 使用带参数的装饰器（支持命名参数）
@cache(timeout: 60)
func expensiveOp(n:int):int {
    return n * n
}
```

**多个装饰器**：

```old8
// 多个装饰器从下到上依次应用
@decorator1
@decorator2
@decorator3
func myFunc(x:int):int {
    return x
}

// 等价于：myFunc = decorator1(decorator2(decorator3(myFunc)))
```

#### 5.5.2 装饰器工作原理

装饰器本质上是一个高阶函数，它接收一个函数作为参数，返回一个新的函数：

```old8
// 无参数装饰器：直接接收目标函数
func decorator(targetFunc) {
    // 返回包装后的函数
    return targetFunc
}

// 带参数的装饰器：返回一个接收目标函数的函数（柯里化）
func decorator(arg1, arg2) {
    return (targetFunc) -> {
        // 使用 arg1, arg2 和 targetFunc
        return targetFunc
    }
}
```

#### 5.5.3 装饰器应用顺序

多个装饰器按照**从下到上**的顺序应用（最接近函数的装饰器最先应用）：

```old8
@outer
@middle
@inner
func myFunc() { }
// 应用顺序：
// 1. inner(myFunc) -> result1
// 2. middle(result1) -> result2
// 3. outer(result2) -> finalFunc
```

#### 5.5.4 装饰器使用场景

**日志记录**：

```old8
func logCalls(f) {
    wrapper <- (args) -> {
        PrintLine("调用函数: " + f.Id.IdName)
        result <- f(args)
        PrintLine("返回: " + result.ToStr())
        return result
    }
    return wrapper
}

@logCalls
func add(a:int, b:int):int {
    return a + b
}
```

**性能计时**：

```old8
func timing(f) {
    wrapper <- (args) -> {
        start <- GetTime()
        result <- f(args)
        elapsed <- GetTime() - start
        PrintLine("耗时: " + elapsed.ToStr() + "ms")
        return result
    }
    return wrapper
}

@timing
func slowOperation(n:int):int {
    // 耗时操作
    return n
}
```

#### 5.5.5 已知限制

- **IL 模式**: 装饰器在 IL 模式下的支持需要进一步完善
- **闭包捕获**: Lambda 闭包捕获装饰器参数的场景需要特殊处理
- **类型推断**: 装饰器可能改变函数签名，类型推断需要额外处理

#### 5.5.6 内置测试装饰器（`@test` / `@beforeEach` / `@afterEach`）

**模式支持**: `[✅ | ✅ | ✅]`

内置测试装饰器在声明处识别并登记测试/钩子，不包装原函数，其他普通装饰器照常应用。三模式均支持；`@test`
可标记无参同步或 `async func`，`@beforeEach` / `@afterEach` 为同文件每个用例前后运行的无参钩子（按声明顺序执行，钩子异常
会记为用例失败并仍执行其他钩子）。通过 `old8 test [--mode f|il|vm] [--filter 关键字] [文件或目录...]` 递归发现
`*_test.old8` / `*.test.old8` 并执行，详见 [CLI_GUIDE](./CLI_GUIDE.md#test-子命令)。

```old8
state <- {}
@beforeEach func setup() { state.Add("before") }
@afterEach func cleanup() { state.Clear() }
@test func adds() {
    state.Add("test")
    Assert.AssertEqual(2, state.Count)
}
@test async func waits() {
    await Task.Delay(1)
    Assert.AssertTrue(state.Contains("before"))
}
```

### 5.6 函数声明

> 函数类型目标边界：函数类型目标可为省略注解的 Lambda 提供上下文证据；不从一次后续调用反推无目标闭包，也不以非唯一候选的首项作推断。文件与局部作用域中显式或省略形参注解的 Lambda 均保留目标签名证据；参数数量、形参类型或返回类型与目标冲突时产生静态诊断，动态参数与返回值校验沿用既有契约，CMD-001/002/037 保持原登记。

> 同名命名实参简写：`label(name:)` 等价 `label(name: name)`。仅已有命名实参入口中，标识符与冒号后的下一个有效 Token 为逗号或右括号时省略值；读取调用点同名变量一次，不回退形参默认值，无同名变量仍是未定义错误。显式表达式、位置/展开约束、重复参数和尾逗号规则不变，`_:` 禁止；字典、三元、类型标注不变，不扩展宿主命名调用。原漏值错误在已有同名绑定时变合法是已批准的兼容变化。编辑器标签和值为独立身份，调用方改名生成 `label(name: userName)`，形参改名生成 `label(title: name)`；歧义光标须先展开，两端同一合法绑定一起改名才保持简写。沿用只读、过期、跨文件签名改名的既有拒绝边界。

**模式支持**: `[✅ | ✅ | ✅]`

#### 5.6.1 基本函数声明

**模式支持**: `[✅ | ✅ | ✅]`

```old8
// 方式1：使用 func 关键字
func add(a, b) {
    return a + b
}

// 方式2：使用 : 指定返回类型
func add(a, b):int {
    return a + b
}

// 方式3：函数签名完整
func add(a:int, b:int):int {
    return a + b
}

// 方式4：参数列表后返回注解 + 表达式体（隐式返回）
func Square(x:int):int -> x * x
```

返回注解只能写在参数列表后的 `:类型`（如 `func Square(x:int):int -> x * x`）。具名函数支持 `-> 表达式` 表达式体，等价于单条 `return 表达式`；`void` 表达式体隐式结束。异步函数、生成器、构造函数与接口声明不支持表达式体；重复返回注解报语法错误。

#### 5.6.2 参数和默认值

**模式支持**: `[✅ | ✅ | ✅]`

```old8
// 有类型注解
func greet(name:string, age:int) {
    PrintLine("Hello, " + name)
}

// 有默认值
func greet(name:string, greeting <- "Hello") {
    PrintLine(greeting + ", " + name)
}

// 混合使用
func configure(host:string, port <- 8080, debug <- false) {
    // ...
}
```

##### 5.6.2.1 形参解构

**模式支持**: `[✅ | ✅ | ✅]`

函数、Lambda、异步函数与方法形参可直接写元组/对象/列表解构模式，支持嵌套、弃元 `_`、元素类型注解、整体类型注解与整体默认值；
解析期降级为隐藏位置形参 + 函数体首行解构语句，语义与赋值解构一致。解构形参只能位置传参，不能按名传参。

```old8
func dist((x1, y1), (x2, y2)) { return (x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2) }
func typed((x: int, y: int)) { return x + y }
func greet({name, age}) { return "Hi " + name + " (" + age.ToStr() + ")" }
func alias({name: n, age: a}) { return n + ":" + a.ToStr() }
func nested({user: {name, age}}) { return name + age.ToStr() }
func withDefault((x, y) <- (1, 2)) { return x + y }
add <- ((a, b)) -> a + b
```

同一形参模式内重复绑定变量、模式中出现非变量/嵌套结构元素、或给解构形参传命名实参会报错（重复/非法模式为解析期
`SYNTAX_ERROR`，命名实参为 `ARGUMENT_ERROR`）。类型注解在运行期按既有参数校验规则检查并报 `TYPE_ERROR`。

#### 5.6.3 可变参数（Params）

**模式支持**: `[✅ | ✅ | ✅]`

Old8Lang 支持使用 `params` 关键字声明可变参数，允许函数接受任意数量的参数。

**语法规则**：

```old8
func functionName(params paramName:array<T>):returnType {
    // 函数体
}
```

**规则说明**：

1. **位置限制**：`params` 参数必须是参数列表的最后一个参数
2. **数量限制**：一个函数只能有一个 `params` 参数
3. **类型要求**：`params` 参数必须声明为数组类型（`array<T>`）
4. **不能有默认值**：`params` 参数不能有默认值，会自动处理为空数组
5. **模式支持**：解释器模式和 IL 模式都完全支持

**基本示例**：

```old8
// 定义可变参数函数
func sum(params args:array<int>):int {
    result:int <- 0
    for arg in args {
        result <- result + arg
    }
    return result
}

// 使用可变参数
total1 <- sum()                    // 传入 0 个参数，result = 0
total2 <- sum(1, 2, 3)             // 传入 3 个参数，result = 6
total3 <- sum(10, 20, 30, 40, 50)  // 传入 5 个参数，result = 150
```

**结合普通参数使用**：

```old8
// params 参数必须在最后
func format(prefix:string, params items:array<string>):string {
    result:string <- prefix
    for item in items {
        result <- result + "_" + item
    }
    return result
}

// 使用示例
str1 <- format("start")                      // "start"
str2 <- format("start", "a", "b", "c")       // "start_a_b_c"
str3 <- format("prefix", "item1", "item2")   // "prefix_item1_item2"
```

**访问 params 数组**：

```old8
func describe(params values:array<int>):void {
    count <- len(values)  // 获取参数数量
    PrintLine("收到 " + count.ToStr() + " 个参数")

    for i <- 0, i < count, i++ {
        PrintLine("参数 " + i.ToStr() + ": " + values[i].ToStr())
    }
}

describe(10, 20, 30)
// 输出:
// 收到 3 个参数
// 参数 0: 10
// 参数 1: 20
// 参数 2: 30
```

**支持不同类型的 params**：

```old8
// 字符串类型的可变参数
func concat(separator:string, params words:array<string>):string {
    if len(words) == 0 {
        return ""
    }
    result <- words[0]
    for i <- 1, i < len(words), i++ {
        result <- result + separator + words[i]
    }
    return result
}

text <- concat(", ", "apple", "banana", "cherry")  // "apple, banana, cherry"

// 双精度类型的可变参数
func average(params numbers:array<double>):double {
    if len(numbers) == 0 {
        return 0.0
    }
    sum:double <- 0.0
    for num in numbers {
        sum <- sum + num
    }
    return sum / len(numbers)
}

avg <- average(1.5, 2.5, 3.5, 4.5)  // 3.0
```

**IL 模式注意事项**：

在 IL 模式下，`params` 参数的类型注解是必须的，且必须是数组类型：

```old8
// ✅ 正确：显式声明为数组类型
func sum(params args:array<int>):int {
    // ...
}

// ❌ 错误：缺少类型注解
func sum(params args):int {
    // ...
}

// ❌ 错误：类型不是数组
func sum(params args:list<int>):int {
    // ...
}
```

#### 5.6.4 IL 模式类型要求

**模式支持**: `[❌ | ✅ | ❌]`

在 IL 模式下 (`-il`)，**赋给变量的 lambda 必须标注形参类型**，否则编译期报错。

函数、方法和直接作实参的 lambda 可以省略注解，省略后走动态分派，性能较低，因此仍建议写全。

**正确示例**（IL 模式）：

```old8
// ✅ 完整类型注解
func calculate(x:int, y:int):int {
    return x + y
}

// ✅ 使用默认值推断参数类型
func process(value <- 0, name <- "default"):string {
    return name
}

// ✅ Lambda 参数需要类型注解
multiply <- (a:int, b:int) -> a * b

// ✅ void 返回类型
func printMsg(msg:string):void {
    PrintLine(msg)
}
```

**错误示例**（IL 模式）：

```old8
// ❌ Lambda 参数缺少类型
transform <- (x) -> x * 2
```

#### 5.6.5 泛型函数

**模式支持**: `[✅ | ✅ | ✅]`

泛型函数允许定义可以处理多种类型的函数，通过类型参数实现代码复用。

**语法格式**：

```old8
func functionName<TypeParam1, TypeParam2, ...>(params):ReturnType {
    // 函数体
}
```

**单个类型参数示例**：

```old8
// 泛型函数：返回传入的值
func identity<T>(value:T):T {
    return value
}

// 使用泛型函数
intResult <- identity<int>(42)           // 返回 42 (int)
stringResult <- identity<string>("hello")  // 返回 "hello" (string)
doubleResult <- identity<double>(3.14)    // 返回 3.14 (double)
```

**多个类型参数示例**：

```old8
// 泛型函数：创建键值对字符串
func makePair<K, V>(key:K, value:V):string {
    return key.ToStr() + ":" + value.ToStr()
}

result1 <- makePair<string, int>("age", 25)      // "age:25"
result2 <- makePair<int, string>(1, "first")     // "1:first"
```

**泛型函数特点**：

- 类型参数在调用时必须显式指定：`funcName<Type>(...)`
- 函数体内可以使用类型参数作为参数类型或返回类型
- 每次调用都会根据指定的类型参数创建类型化的函数实例
- 类型参数在函数作用域内有效
- 支持泛型类型推断，编译器可以从函数调用参数自动推断类型参数

**泛型约束**：

泛型函数和类可以使用约束来限制类型参数必须满足的条件。

**约束类型**：

Old8Lang 支持以下五种泛型约束类型：

| 约束类型 | 语法 | 说明 |
|---------|------|------|
| 类型名称约束 | `T: IComparable` | 要求 T 实现指定接口或继承指定基类 |
| `new()` 约束 | `T: new()` 或 `T: new` | 要求 T 有无参构造函数 |
| `class` 约束 | `T: class` | 要求 T 是引用类型 |
| `struct` 约束 | `T: struct` | 要求 T 是值类型 |
| 类型参数约束 | `T: U` | 要求 T 派生自另一个类型参数 U |

> **注意**：约束只校验调用方传入的类型实参，**不提供** `T()` 形式的类型参数构造。
> 函数体内不能写 `return T()`（三种模式分别报 `TYPE_ERROR`/`NAME_ERROR`/`METHOD_NOT_FOUND_ERROR`）；
> 需要新实例时由调用方构造后传入。

**基本约束示例**：

```old8
// 类型名称约束 - 要求实现接口
func process<T: IComparable>(value: T):T {
    // T 必须实现 IComparable 接口
    return value
}

// new() 约束 - 要求类型实参有无参构造函数
func createInstance<T: new()>(defaultValue: T):T {
    return defaultValue
}

// class 约束 - 要求是引用类型
func processRef<T: class>(item: T):T {
    return item
}

// struct 约束 - 要求是值类型
func processValue<T: struct>(item: T):T {
    return item
}
```

**组合约束**：

```old8
// 使用 & 符号组合多个约束（必须同时满足）
class Container<T: ISerializable & ICloneable> {
    value: T

    func init(v: T) {
        this.value <- v
    }
}

// class 和 new() 组合 - 引用类型且有无参构造函数
func create<T: class & new()>(fallback: T):T {
    return fallback
}

// 使用 | 符号组合约束（满足任一即可）
func create<T: class | new()>(fallback: T):T {
    return fallback
}

// 类型名称与特殊约束组合
func process<T: class & IComparable>(value: T):T {
    return value
}
```

**where 子句语法**：

```old8
// 使用 where 子句指定约束
func sort<T>(items: List<T>):List<T> where T: IComparable {
    // T 必须实现 IComparable 接口
    return items
}

// where 子句中的 new() 约束
func createInstance<T>(defaultValue: T):T where T: new() {
    return defaultValue
}

// where 子句中的 class 约束
func handleRef<T>(item: T):T where T: class {
    return item
}

// where 子句中的 struct 约束
func handleValue<T>(item: T):T where T: struct {
    return item
}

// 多个类型参数的 where 约束
func merge<K, V>(key: K, value: V):any where K: IComparable, V: ISerializable {
    // K 必须实现 IComparable，V 必须实现 ISerializable
    return null
}

// 混合约束语法
func complexFunc<T: IComparable>(value: T):T where T: ICloneable {
    // T 必须同时实现 IComparable 和 ICloneable
    return value
}

// where 子句中的组合约束
func create<T>(fallback: T):T where T: class & new() {
    return fallback
}
```

**类中的约束**：

```old8
// 类中使用 new() 约束
class Factory<T: new()> {
    private defaultValue: T

    func init(v: T) {
        this.defaultValue <- v
    }

    func create():T {
        return this.defaultValue
    }
}

// 类中使用 class 约束
class RefContainer<T: class> {
    private value: T

    func init(v: T) {
        this.value <- v
    }

    func getValue():T {
        return this.value
    }
}

// 类中使用 struct 约束
class ValueHolder<T: struct> {
    private value: T

    func init(v: T) {
        this.value <- v
    }

    func getValue():T {
        return this.value
    }
}
```

**约束冲突规则**：

某些约束之间存在冲突，不能同时使用：

| 约束组合 | 是否冲突 | 说明 |
|---------|---------|------|
| `class` + `struct` | 冲突 | 类型不能同时是引用类型和值类型 |
| `struct` + `new()` | 冲突 | `struct` 隐含 `new()`，不需要显式指定 |
| `class` + `new()` | 不冲突 | 引用类型可以有无参构造函数 |

```old8
// 错误示例 - 约束冲突
func invalid<T: class & struct>(item: T):T {
  // 编译错误
    return item
}

// 正确示例 - 无冲突
func valid<T: class & new()>(fallback: T):T {
    return fallback
}
```

**约束语法总结**：

- **单个约束**：`<T: IInterface>` 或 `where T: IInterface`
- **特殊约束**：`<T: new()>`、`<T: class>`、`<T: struct>`
- **多个约束（& 分隔）**：`<T: IInterface1 & IInterface2>`（类型必须同时满足所有约束）
- **多个约束（| 分隔）**：`<T: IInterface1 | IInterface2>`（类型满足任一约束即可）
- **where 子句**：`where T: IInterface` 用于函数级别的约束
- **多个类型参数约束**：`where T: IInterface1, U: IInterface2`

**泛型可空类型参数**：

泛型类型参数可以标记为可空类型，使用 `?` 后缀表示该类型参数可以接受 `null` 值。

```old8
// 定义可空类型参数的泛型类
class Box<T?> {
    value: T?

    func init(v: T?) {
        this.value <- v
    }

    func getValue():T? {
        return this.value
    }

    func hasValue():bool {
        return this.value != null
    }
}

// 使用可空泛型类（实例化不写 new）
box1 <- Box(123)      // T? 推断为 int?
box2 <- Box(null)     // T? 允许 null 值

// 定义可空类型参数的泛型函数
func identity<T?>(value: T?):T? {
    return value
}

result1 <- identity<int>(456)    // 返回 456
result2 <- identity<int>(null)   // 返回 null

// 混合可空和非可空类型参数
class Container<T, U?> {
    requiredValue: T    // 非可空类型
    optional: U?   // 可空类型

    func init(r: T, o: U?) {
        this.requiredValue <- r
        this.optional <- o
    }
}

container <- Container(100, "text")
container2 <- Container(200, null)  // U? 可以是 null

// 可空类型参数也可以带约束
class OptionalValue<T?: IComparable> {
    data: T?

    func init(d: T?) {
        this.data <- d
    }

    func hasValue():bool {
        return this.data != null
    }
}

// 可空类型参数与 where 子句结合
func process<T?>(value: T?):T? where T: IValue {
    return value
}
```

**可空类型参数特点**：

- 使用 `?` 后缀标记类型参数为可空类型
- 可空类型参数可以接受 `null` 值作为实参
- 可以与约束语法组合使用
- 支持在函数和类中使用
- 可以与非可空类型参数混合使用

**使用场景**：

```old8
// 获取第一个元素
func getFirst<T>(a:T, b:T):T {
    return a
}

// 包装值并转换为字符串
func wrap<T>(value:T):string {
    return "[" + value.ToStr() + "]"
}

// 组合多个类型参数
func combine<A, B, C>(a:A, b:B, c:C):string {
    return a.ToStr() + "-" + b.ToStr() + "-" + c.ToStr()
}

result <- combine<int, string, double>(1, "two", 3.0)  // "1-two-3"
```

#### 5.6.6 Lambda 表达式

**模式支持**: `[✅ | ✅ | ✅]`

匿名函数，用于简洁表达：

```old8
// 表达式形式
square <- (x:int) -> x * x
add <- (a:int, b:int) -> a + b

// 块形式
greet <- (name:string) -> {
    PrintLine("Hello, " + name)
}
```

**参数弃元**：Lambda 与具名函数的形参写 `_` 时一律是弃元，单个 `_` 参数也不例外：不建立绑定、不可读取；实参照常按位置求值，参数数量与类型检查不变。

```old8
single <- (_:int) -> 41         // 单个 `_` 也是弃元
pair <- (_, _) -> 42            // 全部弃元
mixed <- (a:int, _, b:int) -> a + b

func ignoreFirst(_, b) {
    // 具名函数同样适用
    return b
}
```

`_name`、`__` 等写法不参与弃元规则，仍是普通参数名。

#### 5.6.7 访问修饰符

**模式支持**: `[✅ | ✅ | ✅]`

可以为函数添加访问修饰符：

```old8
public func publicFunc() {
    // 公开函数
}

private func privateFunc() {
    // 私有函数
}

static func staticFunc() {
    // 静态函数
}
```

#### 5.6.8 函数规约（requires / ensures）

**模式支持**: `[✅ | ✅ | ✅]`

在显式 `func` 声明的返回类型之后、块体之前，可写有序的 `requires` 与 `ensures` 子句；`requires` 必须写在 `ensures` 之前，每个子句花括号内只能有一条严格为 `bool` 的谓词表达式（允许跨行）：

```old8
func floorAt(x:int, lower:int):int
    requires { lower >= 0 }
    ensures { result >= lower }
    ensures { result >= x }
{
    if x < lower { return lower }
    return x
}

PrintLine(floorAt(-3, 2).ToStr())   // 2
```

**支持范围**：

- 仅支持显式 `func`、同步、块体、无装饰器、无泛型、无可变参数 `params`、无弃元形参的顶层具名函数或普通类实例方法。嵌套函数、表达式体、旧式 `-> 返回类型` 箭头写法、接口方法、`extern`、异步函数与生成器均明确报不支持。
- 返回类型必须写成后缀注解 `:int` 或 `:bool`；类构造函数 `init` 可不写返回类型或写 `void`。每个形参必须显式标注 `int` 或 `bool`，允许同类型字面量默认值（含负整数）。
- 含 `ensures` 的函数拒绝名为 `result` 的形参并提示改名；函数体内同名的普通局部变量仍可正常使用。`requires` 不能引用 `result`；无返回值的构造/void 函数也没有 `result`。
- 谓词允许 `int` / `bool` 字面量（含负整数字面量）、形参、`ensures` 中的 `result`、括号、`not`、短路 `and` / `or`、同型 `==` / `!=`、整数 `>` / `<` / `>=` / `<=`，以及整数 `+` / `-` / `*` 与一元负号（溢出按该子句失败处理）。类实例方法的子句还可直接读取本类直接声明的 `private` 非静态 `int`/`bool` 字段 `this.field`，并在同步实例方法 `ensures` 中用 `old(this.field)` 读取入口快照。禁止函数调用、属性 getter、索引、赋值、lambda、全局/闭包读取与未绑定名字。
- `requires`、`ensures`、`result` 是上下文关键字：在非规约位置仍可作为普通变量、函数、字段或成员名；`func requires(...)` 等旧代码不受影响。

**执行语义**：

- 实参只按原语言规则求值一次。完成默认值绑定与标量转换后按源码顺序检查 `requires`，首个失败立即抛出 `PRECONDITION_ERROR`，函数体不执行。动态实参不是标量时先报 `TYPE_ERROR`，不调用用户转换或重载。直接调用、递归与通过函数值调用均经过同一入口。
- 返回表达式只求值一次。等待 `defer` 与 `finally` 完成并确定最终返回值后绑定 `result`，按源码顺序检查 `ensures`，失败抛出 `POSTCONDITION_ERROR`。异常退出跳过 `ensures`，保留原异常。
- 前后条件读取形参入口快照：即使函数体改写形参，`result >= x` 中的 `x` 仍是调用时的值。
- 检查位于被调函数自身处理区之外，调用者可用 `try/catch` 捕获；规约错误不回滚函数体已产生的副作用。
- 三种执行模式（`-f` / `-il` / `-vm`）对已声明规约一律强制执行，与静态检查级别无关；`-s` 只做解析。

**错误与静态检查**：

- 契约违例错误码为 `PRECONDITION_ERROR`、`POSTCONDITION_ERROR`、`INVARIANT_ERROR`，主位置取失败子句声明位置，消息包含限定名、子句序号与谓词文本（不输出实参值）。声明绑定失败抛 `CONTRACT_DECLARATION_ERROR`，静态诊断编号为 `O8-CONTRACT-003`。
- `check` / 运行命令的 `--type-check checked` 对确定的同文件直接调用前置条件违反与单返回字面量后置条件违反报告 `O8-CONTRACT-001` / `O8-CONTRACT-002` 警告；`strict` 在执行前以错误拒绝；信息不足时保持未知并仍由运行时检查。`dynamic` 跳过新增的静态推断。CLI 与 LSP 共享同一分析结果。

### 5.7 类声明

**模式支持**: `[✅ | ✅ | ✅]`

类声明不能出现在函数、方法或 lambda 的函数体内；违反时解析报 `SYNTAX_ERROR`。

#### 5.7.1 基本类声明

**模式支持**: `[✅ | ✅ | ✅]`

```old8
class Person {
    public name <- ""
    age <- 0
    
    func init(n:string, a:int) {
        name <- n
        age <- a
    }
    
    func sayHello() {
        PrintLine("Hello, I'm " + name)
    }
}

// 实例化
p <- Person("Alice", 30)
p.sayHello()
```

#### 5.7.2 访问修饰符

**模式支持**: `[✅ | ✅ | ✅]`

```old8
class Example {
    public publicField <- 1      // 公开字段
    private privateField <- 2    // 私有字段
    static staticField <- 3      // 静态字段
    
    public func publicMethod() { }
    private func privateMethod() { }
    static func staticMethod() { }
}
```

#### 5.7.3 类继承

**模式支持**: `[✅ | ✅ | ✅]`

类声明统一使用**冒号继承列表**，在一个列表内书写单基类、多接口与多 mixin，按符号实际声明种类自动分类，不依赖名称惯例或首项位置，同类项保留源码顺序；继承列表位于泛型约束之前：

```old8
// Base 是类，Drawable 是接口，Logger、Serializable 是 mixin
class A : Base, Drawable, Logger, Serializable {
    func draw():string {
        return "A"
    }
}

// 允许仅接口、仅 mixin 或基类位于非首项
class OnlyInterface : Drawable { }
class OnlyMixin : Logger, Serializable { }

// 带 where 约束的泛型类冒号继承
class NamedBox<T> : Box<T>, Drawable, Logger where T: struct { }

class Animal {
    public name <- ""
    
    func speak() {
        PrintLine("Some sound")
    }
}

class Dog : Animal {
    func speak() {
        PrintLine("Woof!")
    }
}

dog <- Dog()
dog.speak()  // 输出：Woof!
```

泛型父类的继承要求子类保留类型参数：

```old8
class Box<T> {
    val: T <- 3
}

class Child<T> : Box<T> { }   // 父类实参可省略：: Box 等价 : Box<T>
class IntBox : Box<int> { }   // 解析期拒绝：非泛型子类不能直接继承泛型特化
class ObjBox : Box { }        // 父类类型参数按动态类型处理（val 视为 object）
```

`ObjBox` 这类非泛型子类继承裸泛型父类时，父类未绑定的类型参数按动态类型
（`object`）处理；若父类约束不接受动态类型（如 `where T: struct`），三种模式
统一报 `TYPE_ERROR`，需要让子类保留类型参数。

#### 5.7.4 泛型类

**模式支持**: `[✅ | ✅ | ✅]`

泛型类允许定义可以处理多种类型的类，通过类型参数实现代码复用。

**语法格式**：

```old8
class ClassName<TypeParam1, TypeParam2, ...> {
    // 类体
}
```

**单个类型参数示例**：

```old8
// 定义泛型类 Box<T>
class Box<T> {
    private value:T

    func set(v:T):void {
        this.value <- v
    }

    func get():T {
        return this.value
    }
}

// 使用泛型类
box <- Box<int>()
box.set(42)
result <- box.get()  // result = 42

// 不同类型的实例
stringBox <- Box<string>()
stringBox.set("hello")
text <- stringBox.get()  // text = "hello"
```

**多个类型参数示例**：

```old8
// 定义泛型键值对类
class Pair<K, V> {
    private key:K
    private value:V

    func set(k:K, v:V):void {
        this.key <- k
        this.value <- v
    }

    func getKey():K {
        return this.key
    }

    func getValue():V {
        return this.value
    }
}

// 使用多个类型参数
pair <- Pair<string, int>()
pair.set("age", 25)
k <- pair.getKey()      // k = "age"
v <- pair.getValue()    // v = 25
```

**带构造函数的泛型类**：

```old8
class Wrapper<T> {
    private wrapped:T

    func init(w:T) {
        this.wrapped <- w
    }

    func unwrap():T {
        return this.wrapped
    }
}

// 创建实例时传入构造参数
wrapper <- Wrapper<int>(123)
result <- wrapper.unwrap()  // result = 123
```

**泛型类特点**：

- 类型参数在实例化时必须显式指定：`ClassName<Type>()`
- 类体内可以使用类型参数作为字段类型、参数类型或返回类型
- 每个实例都有独立的类型参数绑定
- 不同类型参数的实例是不同的类型
- 支持泛型约束（使用 `:` 和 `&` 符号），约束类型参数必须满足特定条件

**泛型类约束示例**：

```old8
// 类型名称约束
class SortedList<T: IComparable> {
    private items: list

    func add(item: T) {
        // T 必须实现 IComparable 接口
        this.items.Add(item)
    }
}

// new() 约束 - 要求有无参构造函数
class Factory<T: new()> {
    func create():T {
        return T()
    }
}

// class 约束 - 要求是引用类型
class RefContainer<T: class> {
    private value: T

    func init(v: T) {
        this.value <- v
    }
}

// struct 约束 - 要求是值类型
class ValueHolder<T: struct> {
    private value: T

    func init(v: T) {
        this.value <- v
    }
}

// 多个约束组合（& 分隔）
class Cache<T: ISerializable & ICloneable> {
    private data: T

    func store(value: T) {
        this.data <- value.clone()
    }

    func serialize():string {
        return this.data.serialize()
    }
}

// class 和 new() 组合约束
class ObjectFactory<T: class & new()> {
    func createNew():T {
        return T()
    }
}
```

类也可以把约束写在类型参数列表之后的 `where` 子句中：

```old8
class NumericBox<T> where T: int {
    private value: T
}
```

**实用示例 - 泛型栈**：

```old8
class Stack<T> {
    private items:list

    func init() {
        this.items <- {}
    }

    func push(item:T):void {
        this.items <- this.items.Add(item)
    }

    func pop():T {
        lastIndex <- this.items.Count() - 1
        item <- this.items[lastIndex]
        this.items.RemoveAt(lastIndex)
        return item
    }

    func peek():T {
        return this.items[-1]
    }
}

// 使用泛型栈
stack <- Stack<string>()
stack.push("first")
stack.push("second")
stack.push("third")

top <- stack.peek()    // top = "third"
popped <- stack.pop()  // popped = "third"
```

#### 5.7.5 Mixin（混入）

**模式支持**: `[✅ | ✅ | ⚠️]`

Mixin 提供可重用的功能模块：

```old8
mixin Logger {
    public func log(message:string) {
        PrintLine("[LOG] " + message)
    }
}

mixin Serializable {
    public func serialize() {
        return "Serialized"
    }
}

class User : BaseClass, Logger, Serializable {
    public name <- ""
    
    func init(n:string) {
        name <- n
        this.log("User created")
    }
}

user <- User("Bob")
user.log("Doing something")
```

#### 5.7.6 接口声明

**模式支持**: `[✅ | ✅ | ✅]`

接口定义方法签名但不实现方法体：

```old8
interface Drawable {
    func draw():void
}

interface Resizable {
    func resize(width:int, height:int):void
}

class Rectangle : Drawable, Resizable {
    func draw():void {
        PrintLine("Drawing rectangle")
    }
    
    func resize(width:int, height:int):void {
        PrintLine("Resizing to " + width.ToStr() + "x" + height.ToStr())
    }
}
```

#### 5.7.7 运算符重载

**模式支持**: `[✅ | ✅ | ✅]`

Old8Lang 支持 Python 风格的运算符重载，允许用户为自定义类定义运算符行为。

**支持的运算符**

通过在类中定义特殊方法（以 `_` 开头），可以重载以下运算符：

| 运算符 | 特殊方法 | 说明 |
|--------|---------|------|
| `+` | `_add(other)` | 加法运算 |
| `-` | `_sub(other)` | 减法运算 |
| `*` | `_mul(other)` | 乘法运算 |
| `/` | `_div(other)` | 除法运算 |
| `%` | `_mod(other)` | 取模运算 |
| `^` | `_pow(other)` | 幂运算 |
| `-x` | `_neg()` | 一元负号运算 |
| `not x` | `_not()` | 逻辑非运算（须返回 `bool`） |
| `==` | `_eq(other)` | 相等比较 |
| `!=` | 自动实现 | 自动通过 `not _eq(other)` 实现 |
| `<` | `_lt(other)` | 小于比较 |
| `>` | `_gt(other)` | 大于比较 |
| `<=` | `_le(other)` | 小于等于比较 |
| `>=` | `_ge(other)` | 大于等于比较 |
| `obj[key]` | `_getitem(key)` | 索引获取 |
| `obj[key] <- value` | `_setitem(key, value)` | 索引设置 |

**基本示例**

```old8
class Vector {
    public x
    public y

    func init(x, y) {
        this.x <- x
        this.y <- y
    }

    // 向量加法
    func _add(other) {
        return Vector(this.x + other.x, this.y + other.y)
    }

    // 向量数乘
    func _mul(scalar) {
        return Vector(this.x * scalar, this.y * scalar)
    }

    // 相等比较
    func _eq(other) {
        return this.x == other.x and this.y == other.y
    }
}

v1 <- Vector(1, 2)
v2 <- Vector(3, 4)

// 使用重载的运算符
v3 <- v1 + v2        // 调用 v1._add(v2)，结果: Vector(4, 6)
v4 <- v1 * 2         // 调用 v1._mul(2)，结果: Vector(2, 4)

if v1 == v2 {        // 调用 v1._eq(v2)
    PrintLine("相等")
}
```

**索引运算符示例**

```old8
class SparseArray {
    private data

    func init() {
        this.data <- {"dummy": 0}
    }

    // 索引获取：arr[index]
    func _getitem(index) {
        key <- index.ToStr()
        return this.data[key]
    }

    // 索引设置：arr[index] <- value
    func _setitem(index, value) {
        key <- index.ToStr()
        this.data[key] <- value
    }
}

arr <- SparseArray()
arr[0] <- 10         // 调用 arr._setitem(0, 10)
val1 <- arr[0]       // 调用 arr._getitem(0)
```

**注意事项**

1. **返回类型**：比较运算符（`_eq`、`_lt`、`_gt` 等）与逻辑非（`_not`）必须返回 `bool` 类型
2. **参数数量**：
   - 一元运算符方法（`_neg`、`_not`）不接受参数
   - 二元算术、比较与 `_getitem` 方法必须接受恰好 1 个参数
   - `_setitem` 方法必须接受恰好 2 个参数（key 和 value）
3. **自动实现**：`!=` 运算符会自动通过 `_eq` 方法的取反实现，无需单独定义；未定义 `_eq` 时回退引用相等，与 `null` 比较均返回 `false`
4. **模式支持**：解释器模式、IL 模式与虚拟机模式均已完整支持（含普通类与泛型类）

#### 5.7.8 扩展方法

**模式支持**: `[✅ | ✅ | ✅]`

扩展方法允许为现有类型添加新方法，而无需修改原始类型的定义。这是一种强大的功能，可以增强内置类型或第三方类型的功能。

**语法格式**：

```old8
extension TargetType {
    func methodName(params):ReturnType {
        // 方法体
        // 使用 this 关键字访问实例
    }
}
```

**基本示例**：

```old8
// 为 int 类型添加扩展方法
extension int {
    func double():int {
        return this * 2
    }

    func isEven():bool {
        return this % 2 == 0
    }
}

// 使用扩展方法
x <- 5
doubled <- x.double()      // 10
isEven <- x.isEven()       // false
```

**为字符串添加扩展方法**：

```old8
extension string {
    func repeat(n:int):string {
        result <- ""
        i <- 0
        while i < n {
            result <- result + this
            i <- i + 1
        }
        return result
    }

    func reverse():string {
        chars <- this.ToCharArray()
        reversed <- []
        for i in [this.Length() - 1 ~ 0] {
            reversed.Add(chars[i])
        }
        return reversed.Join("")
    }
}

// 使用
text <- "Hello"
repeated <- text.repeat(3)    // "HelloHelloHello"
reversed <- text.reverse()    // "olleH"
```

**为列表添加扩展方法**：

```old8
extension list {
    func sum():int {
        total <- 0
        for item in this {
            total <- total + item
        }
        return total
    }

    func average():double {
        if this.Count() == 0 {
            return 0.0
        }
        return this.sum() / this.Count()
    }
}

// 使用
numbers <- [1, 2, 3, 4, 5]
total <- numbers.sum()        // 15
avg <- numbers.average()      // 3.0
```

**泛型扩展方法**：

> **复核说明**（2026-10-10）：解析器现在接受目标类型上的泛型参数、声明级约束和 `where` 子句，
> 但 `ExtensionDeclaration` 目前只保存基础目标类型名；类型参数与约束不会参与运行时注册或校验。
> 因此，方法体中依赖 `T`/`K`/`V` 的泛型绑定以及约束语义仍未落地，下面的示例仍不能视为完整的
> 泛型扩展方法实现。

```old8
// 为泛型类型添加扩展方法
extension list<T> {
    func first():T {
        if this.Count() > 0 {
            return this[0]
        }
        return null
    }

    func last():T {
        if this.Count() > 0 {
            return this[this.Count() - 1]
        }
        return null
    }
}
```

**泛型约束**：

扩展方法支持泛型约束，可以限制类型参数必须满足特定条件：

```old8
// new() 约束：类型必须有无参构造函数
extension list<T: new()> {
    func createDefault():T {
        return T()
    }
}

// class 约束：类型必须是引用类型
extension list<T: class> {
    func filterNull():list<T> {
        result <- []
        for item in this {
            if item != null {
                result.Add(item)
            }
        }
        return result
    }
}

// struct 约束：类型必须是值类型
extension list<T: struct> {
    func sumValues():T {
        // 仅适用于值类型
    }
}

// 类型约束：类型必须实现特定接口或继承特定类
extension list<T: IComparable> {
    func sortItems():list<T> {
        // 使用 IComparable 接口排序
    }
}

// 多重约束：使用 & 组合多个约束
extension list<T: class & new()> {
    func createInstances(count:int):list<T> {
        result <- []
        for i in [0 ~ count] {
            result.Add(T())
        }
        return result
    }
}
```

**where 子句**：

对于更复杂的约束，可以使用 `where` 子句：

```old8
// 使用 where 子句指定约束
extension list<T> where T: class & new() {
    func populate(count:int):void {
        for i in [0 ~ count] {
            this.Add(T())
        }
    }
}

// 多个类型参数的约束
extension dict<K, V> where K: class, V: struct {
    func getOrDefault(key:K, defaultValue:V):V {
        if this.ContainsKey(key) {
            return this[key]
        }
        return defaultValue
    }
}
```

**重要说明**：

1. **this 关键字**：在扩展方法中，`this` 关键字引用被扩展类型的实例
2. **支持的类型**：可以为以下类型添加扩展方法：
   - 内置类型：`int`、`double`、`string`、`bool`、`char` 等
   - 集合类型：`list`、`array`、`dict`
   - 自定义类型：用户定义的类和接口
3. **方法解析**：扩展方法的优先级低于类型本身定义的方法
4. **作用域**：扩展方法只对声明所在的执行会话可见（同一入口脚本及其导入模块共享会话作用域），不写入进程级全局表，也不会污染同进程内未导入该模块的其他脚本；官方按需模块 `import "Scope"` 提供 `object` 的 `Let`/`Also` 扩展方法
5. **模式支持**：
   - ✅ 解释器模式：完全支持
   - ❌ IL 模式：暂不支持
   - ✅ 虚拟机模式：完全支持
6. **泛型约束支持**：
   - `new()`：要求类型有无参构造函数
   - `class`：要求类型是引用类型
   - `struct`：要求类型是值类型
   - 类型名称：要求类型实现特定接口或继承特定类
   - 多重约束：使用 `&` 组合多个约束
   - `where` 子句：用于更复杂的约束表达

#### 5.7.9 属性、必填属性与对象初始化器

**模式支持**: `[✅ | ✅ | ✅]`

属性用类型注解和访问器声明，支持自动属性、`get/set/init`、`->` 短体访问器、计算属性和 `required`。`record`、`required` 是正式保留关键字，使用专用 Token，不能作为变量、参数、成员或函数名，也没有转义写法；`get`、`set`、`init`、`nameof`、`dsl`、`old`、`value`、`scope`、`comptime` 等上下文关键字统一登记，只在各自语法语境生效，其余位置仍可作普通标识符；`value` 同时是 `set`/`init` 访问器内的隐式参数名与精化谓词中的当前值绑定。类成员误写 `function` 会在解析期提示改用 `func`，`function` 本身仍是类型名且可作普通标识符。`init` 只在构造及对象初始化器阶段可写，`set`/`init` 块内的隐式 `value` 表示传入值；计算属性（`->`）只读，写入报 `FIELD_NOT_DECLARED_ERROR`。

```old8
class Account {
    private _balance:double <- 10.0
    public id:int { get; init; }
    public name:string { get; private set; } <- "none"
    public required token:string { get; init; }
    public isEmpty:bool -> this._balance == 0.0
    public balance:double {
        get { return this._balance }
        set { this._balance <- value }
    }
}

a <- Account() { id <- 1, token <- "t" }
a.balance <- 20.0
a.balance +<- 5.0
```

对象初始化器写在构造调用之后：`Type(args) { member <- expr, ... }`。初始化项按书写顺序执行，重复成员为解析期错误；缺少 `required` 成员报 `INVALID_OPERATION_ERROR`。嵌套初始化可写为 `Outer() { inner <- Inner() { x <- 9 } }`。构造失败不会使已逸出的对象保持可写 `init` 状态。独立语句、空初始化器与泛型初始化器均受支持。类成员中的 `init` 方法仍是构造协议（`func init(...)`），与属性访问器 `get/set/init` 共存于同一类而不改变各自语义。

#### 5.7.10 记录（record）

**模式支持**: `[✅ | ✅ | ✅]`

记录用主构造字段声明数据成员，可带方法和计算属性，不允许继承，也不允许在记录体中声明存储字段（解析期错误）。记录按声明身份与字段值比较相等，可作字典键，支持 `with { ... }` 生成修改后的新实例、位置解构及 JSON 序列化/反序列化。

```old8
record User(id:int, name:string) {
    public func Label():string -> this.name + "#" + this.id.ToStr()
}

a <- User(1, "Ada")
b <- a with { name <- "Bob" }
(id, name) <- b
PrintLine(a == User(1, "Ada"))  // true
```

泛型记录与泛型类一样显式指定类型实参：`record Box<T>(value:T) {}`，`Box<int>(1)` 与 `Box<string>("1")` 是不同类型。`with` 中重复更新同一字段为解析期错误。

记录体可声明 `invariant { 谓词 }` 对主字段做约束（如 `record User(age:int) { invariant { this.age >= 0 } }`）：构造、`with` 复制与 `JsonDeserializeRecord` 在产生最终实例后各校验一次；失败抛 `INVARIANT_ERROR`，`with`/反序列化失败不改变原实例及哈希。记录体仍不允许存储字段、继承或自定义 `init`。

#### 5.7.11 可辨识联合类型（union）

**模式支持**: `[✅ | ✅ | ✅]`

`union` 为上下文关键字，用于声明标签集合封闭的命名可辨识联合类型：

```old8
union LoadState<T> {
    Idle
    Busy(mark: int)
    Done(value: T)
}

a <- LoadState<string>.Done("x")
b <- LoadState<int>.Done(1)
idle <- LoadState<string>.Idle
```

- 无负载标签是值（`LoadState.Idle`），有负载标签是构造器（`LoadState<string>.Done("x")`）；显式泛型实参须与构造值一致，不匹配报 `TYPE_ERROR`。合成 `init` 仅供标签工厂构造，运行时会按封闭标签集合、负载槽位/类型与重复初始化校验；直接调用内部构造入口提交未知标签、错误负载或重调 `init` 三模式统一报 `TYPE_ERROR`，合法标签/负载须通过同等校验。
- 值身份包含声明身份、泛型实参、标签与负载；相等、哈希与字典键沿用 record 规则，不同声明或不同泛型实参的 `Idle` 不相等。
- 泛型 union 跨模块别名/选择性导入按声明身份解析，不同模块的同名声明保持独立；泛型特化类在 VM 字节码 v2.2 中持久化类型实参与特化标签字段类型。
- 匹配使用 [§4.9.2](#492-模式类型) 的 union 标签模式；只有覆盖标签全部负载的无守卫分支才计为覆盖，可空 union 还需覆盖 `null`；无守卫覆盖后的同标签后续分支（守卫、字面量、部分负载）报不可达诊断 `O8-UNR-001`。
- JSON 仅接受严格的 `{"$union": "...", "$unionId": "...", "$typeArgs": [...], "$tag": "...", "$payload": {...}}` 结构：未知声明/标签、额外字段、缺失或类型不匹配负载、声明身份或泛型实参与模板不一致报 `INVALID_OPERATION_ERROR`；`JsonSerialize` 输出同样结构。`$unionId` 为 `union:<moduleKey>:<line>:<column>:<name>`，其中 `moduleKey` 明确区分命名空间与完整路径：项目/包内为 `project:<逻辑项目身份>:<项目根相对路径>`（逻辑项目身份仅取 `o8package.json` 中显式非空的 `name`，无有效 `name` 或只有 `.git` / `Old8Lang.slnx` 根标记时按独立脚本保留完整绝对路径；相对路径保留完整层级并以 POSIX `/` 分隔，各段与身份做转义，**不按临时目录或末尾段数截断**），无稳定项目根的独立脚本为 `standalone:<规范化绝对路径>`（唯一定位），虚拟源码 `<ResultPrelude>` 与无文件名内联源码保持原样。项目整体移动时若逻辑项目身份与内部相对路径不变，`$unionId` 保持可重定位；独立脚本移动/改名或项目改名/包名变化会改变身份，须按迁移规则重序列化或校正；`$typeArgs` 按声明顺序规范化（基础类型统一语言名，`any`/`object` 统一为 `any`）。旧仅含 `$union/$tag/$payload` 的 JSON（缺 `$unionId`/`$typeArgs`）与 R2 截断/未带项目命名空间的 `$unionId` 均不再接受，报 `INVALID_OPERATION_ERROR` 并提示迁移：用当前版本重新 `JsonSerialize`，或按上述规则补齐/改写 `$unionId` 与 `$typeArgs`（不可猜测截断路径）。
- 首版不支持跨文件追加标签、标签继承、任意递归值布局或隐式注入；union 声明不支持继承与 mixin，空声明、重复标签、重复负载字段名、尾随逗号与 `_` 名称均在解析期拒绝。

#### 5.7.12 类型不变量（invariant）

**模式支持**: `[✅ | ✅ | ✅]`

类体成员位置可写 `invariant { 谓词 }`，用于在构造完成与实例方法边界检查对象不变量；`invariant` 仅在类成员位置且紧跟 `{` 时是上下文关键字，其他位置仍是普通字段、方法或变量名：

```old8
class Counter {
    private count:int <- 0
    invariant { this.count >= 0 }

    public func set(n:int):int
        requires { n >= 0 }
        ensures { result == n }
    {
        this.count <- n
        return this.count
    }
}
```

**支持范围**：

- 普通类仅支持无继承、无 mixin、无接口实现、非泛型、非抽象的类；接口、`union`、`mixin` 与派生自带不变量类的子类明确拒绝。`record` 可声明不变量，校验对象为其声明的主字段（等价于受约束的不可变字段）；构造、`with` 复制与反序列化均对最终记录检查一次，失败不回滚原值。引用不变量或规约的字段必须是本类直接声明的 `private` 非静态 `int` / `bool` 标量字段（或记录主字段）。
- 谓词受限操作与 [§5.6.8](#568-函数规约requires--ensures) 相同，并允许 `this.field` 直接读取受约束字段；属性隐藏存储、静态字段、公开字段、属性 getter 与其他成员访问均拒绝。
- 构造期只允许无参默认构造或简单同步 `init`：构造体中不允许泄露 `this`、调用实例方法或属性访问器、声明嵌套函数/lambda/嵌套类；只能直接读写 `this.field`。
- 含不变量的类禁止异步或生成器方法，并禁止通过属性 `set`/`init` 访问器修改受约束字段；不支持继承与 mixin 组合。
- 外部代码直接写入受约束字段会被拒绝；实例字段的普通读取不触发检查。

**执行语义**：

- 默认构造或显式 `init` 正常完成后检查一次不变量；显式 `init` 的 `requires` 仍在进入方法体前检查。构造失败或异常退出保留原异常，不检查类型不变量。
- 每次实例方法调用按“入口不变量 → `requires` → 方法体 → `ensures` → 出口不变量”顺序执行，包含类内调用、重入与通过 `this` 调用其他方法。
- 方法执行中途可以暂时破坏不变量，但返回前必须恢复；异常退出保留原异常并跳过出口检查，下一次方法入口重新检查不变量。检查失败不回滚已有字段写入。
- 三种执行模式均强制执行；错误码 `INVARIANT_ERROR`（类型不变量失败）与 `PRECONDITION_ERROR` / `POSTCONDITION_ERROR` 均可被 `try/catch` 捕获。互操作、并发可见性与跨线程时序不在保证范围内。

### 5.8 枚举声明

**模式支持**: `[✅ | ✅ | ✅]`

#### 5.8.1 基本枚举声明

**模式支持**: `[✅ | ✅ | ✅]`

枚举（Enum）用于定义一组命名的整数常量，提供更好的代码可读性和类型安全。

**语法格式**：

```old8
enum EnumName {
    Member1,
    Member2,
    Member3
}
```

**基本示例**：

```old8
// 定义颜色枚举
enum Color {
    Red,      // 自动赋值为 0
    Green,    // 自动赋值为 1
    Blue      // 自动赋值为 2
}

// 访问枚举成员
colorCode <- Color.Red
PrintLine(colorCode.ToStr())  // 输出: 0
```

**枚举特点**：

- 枚举成员自动从 0 开始递增赋值
- 枚举成员的值是整数类型
- 使用点号 `.` 访问枚举成员
- 枚举成员可以用于比较和算术运算

#### 5.8.2 显式值枚举

**模式支持**: `[✅ | ✅ | ✅]`

可以为枚举成员显式指定整数值：

```old8
// HTTP 状态码
enum HttpStatus {
    OK <- 200,
    Created <- 201,
    BadRequest <- 400,
    NotFound <- 404,
    InternalServerError <- 500
}

status <- HttpStatus.OK
if status == 200 {
    PrintLine("请求成功")
}
```

#### 5.8.3 混合自动和显式值

可以混合使用自动值和显式值，未指定值的成员会在前一个成员值的基础上递增：

```old8
enum Priority {
    Low,          // 0（自动）
    Medium <- 5,  // 5（显式）
    High,         // 6（自动，基于上一个值 +1）
    Critical <- 10 // 10（显式）
}

PrintLine(Priority.Low.ToStr())      // 输出: 0
PrintLine(Priority.Medium.ToStr())   // 输出: 5
PrintLine(Priority.High.ToStr())     // 输出: 6
PrintLine(Priority.Critical.ToStr()) // 输出: 10
```

#### 5.8.4 枚举值的使用

**在条件语句中使用**：

```old8
enum Status {
    Success,
    Pending,
    Failed
}

currentStatus <- Status.Success

if currentStatus == 0 {
    PrintLine("操作成功")
} elif currentStatus == 1 {
    PrintLine("等待中")
} else {
    PrintLine("操作失败")
}
```

**在 switch 语句中使用**：

```old8
enum Direction {
    North,
    South,
    East,
    West
}

direction <- Direction.North

switch direction {
    case 0 {
        PrintLine("向北")
    }
    case 1 {
        PrintLine("向南")
    }
    case 2 {
        PrintLine("向东")
    }
    case 3 {
        PrintLine("向西")
    }
}
```

**在函数参数中使用**：

```old8
enum LogLevel {
    Debug,
    Info,
    Warning,
    Error
}

func log(level:int, message:string):void {
    levelName <- switch level {
        case 0 -> "DEBUG"
        case 1 -> "INFO"
        case 2 -> "WARNING"
        case 3 -> "ERROR"
        default -> "UNKNOWN"
    }
    PrintLine("[" + levelName + "] " + message)
}

log(LogLevel.Info, "应用程序启动")
log(LogLevel.Error, "发生错误")
```

#### 5.8.5 空枚举和单成员枚举

```old8
// 空枚举（语法合法）
enum Empty {}

// 单成员枚举
enum SingleValue {
    OnlyOne
}

value <- SingleValue.OnlyOne  // 值为 0
```

#### 5.8.6 枚举的特性

**访问修饰符**：

枚举支持访问修饰符（`public`、`private`）：

```old8
public enum PublicEnum {
    Value1,
    Value2
}

private enum PrivateEnum {
    Value1,
    Value2
}
```

**枚举作用域**：

- 枚举在当前模块作用域中定义
- 枚举成员通过 `EnumName.MemberName` 访问
- 枚举值是不可变的整数常量

**类型兼容性**：

```old8
enum ErrorCode {
    Success <- 0,
    FileNotFound <- 1,
    AccessDenied <- 2
}

// 枚举值可以与整数进行比较和运算
code <- ErrorCode.FileNotFound
if code > 0 {
    PrintLine("发生错误")
}

// 枚举值可以参与算术运算
nextCode <- code + 1
PrintLine(nextCode.ToStr())  // 输出: 2
```

#### 5.8.7 枚举的局限性

- 枚举成员的值必须是整数常量（不支持字符串或其他类型）
- 枚举不支持方法定义
- 枚举成员在定义后不可修改
- 枚举没有命名空间隔离，所有成员必须唯一

### 5.9 异步编程

**模式支持**: `[✅ | ⚠️ | ✅]`

#### 5.9.1 async/await 基础

`await` 的操作数包含紧随的成员访问、调用和索引，但不包含加法、比较等二元运算。例如 `await fetch() + 1` 先等待再相加；对等待结果索引应写 `(await fetch())[0]`。

**模式支持**: `[✅ | ⚠️ | ✅]`

```old8
// 定义异步函数
async func fetchData():string {
    return "Data from server"
}

// 在异步函数中使用 await
async func main() {
    data <- await fetchData()
    PrintLine(data)
}
```

#### 5.9.2 异步生成器（Async Generator）

**模式支持**: `[✅ | ✅ | ✅]`

> **复核说明**（2026-10-08 实测，同日更新）：本节的示例内部调用了 `Task.Delay`；
> 该 API 自 2026-10-08 起在虚拟机模式下已可用（见 §5.9.3），示例不再报错。
> 异步生成器本身在虚拟机模式下不报错，但本次复核中其输出与解释器模式一样为空，
> 未能取得可判定的结果，故本小节标记暂维持原状。

结合 `yield` 和 `async` 创建异步流：

```old8
async func countAsync() {
    i <- 1
    while i <= 5 {
        await Task.Delay(100)
        yield i
        i <- i + 1
    }
}

// 使用 async for-in 消费异步流
async func processStream() {
    stream <- countAsync()
    async for num in stream {
        PrintLine(num.ToStr())
    }
}
```

#### 5.9.3 Task API

**模式支持**: `[✅ | ✅ | ✅]`

> **复核说明**（2026-10-08 实测，同日更新）：解释器模式会把 `Task`（以及 `Thread`、
> `TaskScheduler`、`TaskCompletionSource`、`CancellationTokenSource`、`Assert`、`TestRunner`、
> `Mock`）注册为全局对象；虚拟机模式没有这套对象，改为在编译期把 `Task.方法(...)`
> 改写成静态类原生调用。
>
> 虚拟机模式下**可用**：`Task.Delay`、`Task.WhenAll`、`Task.WhenAny`、`Task.FromResult`、
> `Task.FromException`、`Task.Run`、`Task.StartNew`。
> **不可用**（报 `VM_UNSUPPORTED_ERROR` 并给出位置与支持清单）：`Task.Factory`、
> `Task.Delay` 的第二个参数（虚拟机无法构造 `CancellationToken`）、把 `Task` 或其方法当作值
> 传递（如 `f <- Task.Delay`）、静态类方法使用命名参数，以及 Task 实例方法
> `t.Then`/`t.Catch`/`t.Finally`/`t.ContinueWith`。
> `await` 某个任务、`t.Result`、`t.IsCompleted`、`t.Status`、`t.Wait()` 在虚拟机模式下均可用。
>
> 注意 `async`/`await` 本身在虚拟机模式下是可用的。

```old8
// 延迟执行
await Task.Delay(1000)  // 延迟 1 秒

// 等待多个任务
results <- await Task.WhenAll([
    asyncAdd(1, 2),
    asyncAdd(3, 4),
    asyncAdd(5, 6)
])

// 等待第一个完成
first <- await Task.WhenAny([asyncFunc1(), asyncFunc2()])
```

#### 5.9.4 重试与超时

**模式支持**: `[✅ | ✅ | ✅]`

`Task.Retry(factory, attempts, delay, shouldRetry)` 调用异步任务工厂并重试失败任务；`task.WithTimeout(ms)` 可为等待设置超时，超时与业务异常、取消分别抛出 `TIMEOUT_ERROR`、原业务错误和 `OPERATION_CANCELLED_ERROR`。`attempts <= 0` 或负超时报 `ARGUMENT_ERROR`。

```old8
func retryable(e):bool -> e.Type == "ValueError"
result <- await Task.Retry(work, attempts: 3, delay: 100, shouldRetry: retryable).WithTimeout(2000)
```

已有 `Thread.Retry` 保持原有行为不变。

#### 5.9.5 类、接口、Mixin 与 Record 的异步方法

**模式支持**: `[✅ | ✅ | ✅]`

类、接口（含默认方法与抽象声明）、Mixin、Record 均可声明 `async func` 实例/静态方法，支持继承重写、接口实现、
`super`、泛型类与显式 `Result<T, E>` 返回注解；`async func init` 构造器仍被解析期拒绝。`await using` 资源可直接写
`async func DisposeAsync()` 或返回任务的普通方法。

```old8
interface IReader { async func read(ok:bool):Result<int, string> }
class Repo : IReader {
    async func read(ok:bool):Result<int, string> {
        await Task.Delay(1)
        if ok { return Result<int, string>.Ok(41) }
        return Result<int, string>.Err("bad")
    }
    async func load(ok:bool):Result<int, string> {
        v <-? await this.read(ok)
        return Result<int, string>.Ok(v + 1)
    }
}
```

#### 5.9.6 异步等待模型与取消

解释器与 VM 的异步函数体由专用后台 worker 线程执行；解释器异步生成器步骤改用专用后台线程而非线程池线程，避免高并发下阻塞线程池。
VM 异步生成器在 `await` 未完成任务时保存帧状态并返回挂起，任务完成或取消后由异步续体恢复，不阻塞调用线程；取消打断等待时由
`Close`/`Dispose` 展开语言 `finally`（含 `await using` 清理）。取消、双故障 `AggregateError` 与 `async scope` 语义保持不变。

### 5.10 多线程编程

**模式支持**: `[✅ | ✅ | ✅]`

> **⚠️ `spawn` 只创建线程，不会自动启动**（2026-10-08 实测，三种模式行为一致）：
> `spawn` 返回线程句柄后，必须调用 `Start()` 线程才会真正开始执行，
> 之后用 `Join()` 等待结束并取回线程函数的返回值。
> - 只 `spawn` 而不 `Start()`：线程函数**不会执行**，程序继续往下走。
> - 未 `Start()` 就 `Join()`：抛 `Thread has not been started`。
> - 线程函数的参数跟在函数后面传给 `spawn`，例如 `spawn(worker, 1)`。

#### 5.10.1 创建线程

**模式支持**: `[✅ | ✅ | ✅]`

使用 `spawn` 函数（创建 → `Start()` → `Join()`）：

```old8
func worker(id:int) {
    PrintLine("Worker " + id.ToStr() + " started")
    // 执行工作
}

// 创建线程（此时尚未运行）
t <- spawn(worker, 1)

// 启动线程
t.Start()

// 等待线程完成
t.Join()
```

线程函数的返回值可以通过 `Join()` 取回：

```old8
func compute(x:int):int {
    return x * 2
}

t <- spawn(compute, 21)
t.Start()
result <- t.Join()      // result 为 42
PrintLine(result.ToStr())
```

也可以直接传入闭包：

```old8
t <- spawn(() -> {
    PrintLine("closure ran")
})
t.Start()
t.Join()
```

#### 5.10.2 线程管理

**模式支持**: `[✅ | ✅ | ✅]`

> **复核说明**（2026-10-08 实测，同日更新）：自 2026-10-08 起 `Thread.Sleep(...)` 在
> 虚拟机模式下已可用（参数必须是整数，与解释器一致）。
> `Thread.CurrentThread()`、`Thread.Delay`、`Thread.WhenAll`、`Thread.WhenAny` 仍不可用，
> 会报 `VM_UNSUPPORTED_ERROR` 并给出位置与支持清单——它们都围绕解释器的 `ThreadLangValue`
> 构造，而虚拟机用的是 `VMThreadLangValue`，两者不同构。
> 基于 `ThreadCreate`/`ThreadStart`/`ThreadJoin` 指令的线程操作不受影响，
> 且**全局函数** `Sleep(...)`（无需 `Thread.` 前缀）三种模式均可用。

```old8
// 当前线程
currentThread <- Thread.CurrentThread()

// 线程休眠（全局函数，无需 Thread. 前缀）
Sleep(1000)

// 检查线程状态：Start() 之前为 false，启动后为 true，结束后回到 false
PrintLine(t.IsAlive().ToStr())
```

#### 5.10.3 并发资源对象入口

**模式支持**: `[✅ | ✅ | ✅]`

除原有 `MutexCreate` / `ChannelCreate` 等全局函数外，可用对象风格构造：`Mutex()`、`Semaphore(initial, max)`、
`Channel(capacity?)`、`AtomicInt(value)`、`ReadWriteLock()`、`CountDownLatch(count)`、`CyclicBarrier(parties)`。
对象支持 `using` 自动释放，实例方法覆盖加解锁/发收/原子操作/等待计数/屏障等，`select` 同时接受对象与整数通道 ID；
旧全局入口继续兼容。

```old8
using m <- Mutex() { m.Lock(); m.Unlock() }
a <- AtomicInt(5)
PrintLine(a.Increment())      // 6
ch <- Channel(1)
ch.Send(41)
PrintLine(ch.Receive())       // 41
```

### 5.11 异常处理

**模式支持**: `[✅ | ✅ | ✅]`

#### 5.11.1 try-catch-finally

**模式支持**: `[✅ | ✅ | ✅]`

```old8
try {
    result <- 10 / 0
} catch e {
    PrintLine("Caught error: " + e)
} finally {
    PrintLine("Cleanup")
}
```

**类型化 catch**（三模式一致）：`catch 错误类型 变量名` 只捕获匹配的错误，按错误的类型名与继承链判断；
不带类型的 `catch e` / `catch` 捕获所有异常，`catch e:Exception` 兜底非语言异常（如宿主异常包装后的错误）。

```old8
try {
    result <- 10 / 0
} catch e:ZeroDivisionError {
    PrintLine(e.ErrorCode)   // ZERO_DIVISION_ERROR
} catch e:RuntimeError {   // 父类型同样命中
    PrintLine("runtime")
} catch e:Exception {
    PrintLine("other")
}
```

**联合捕获、无绑定捕获与过滤**（2026-12-16，三模式一致）：一个 `catch` 头可用 `|` 列出多个类型，
变量写在类型列表之前（`catch e:ValueError | TypeError`）；省略变量（`catch :KeyError`）表示不绑定；`where 条件` 在类型匹配后进一步筛选。
过滤条件按候选顺序执行，只有首次匹配且条件为真的处理器生效；条件非布尔或求值抛错按“不匹配”处理。

```old8
try {
    throw ValueError("bad")
} catch e:ValueError | TypeError where e.Message != "" {
    PrintLine(e.ErrorCode)
} catch :KeyError {          // 省略变量
    PrintLine("key")
} catch :RuntimeError {    // 弃元
    PrintLine("runtime")
}
```

`where` 条件内不支持直接 `await` 或 `yield`。

**else 成功分支**（2026-12-16，三模式一致）：`try` 可带一个 `else` 块，位于所有 `catch` 之后、
`finally` 之前；只有 `try` 正常完成时才执行。被捕获、未匹配或被 `return`/`break` 结束时都不进入 `else`。
至少需要一个 `catch` 才能写 `else`。

```old8
try {
    PrintLine("ok")
} catch e:ValueError {
    PrintLine("caught")
} else {
    PrintLine("else")   // 仅 try 正常完成时输出
} finally {
    PrintLine("finally")
}
```

**finally 完成语句**（2026-12-08，三模式一致）：`finally` 块内允许 `return`、`break`、`continue`。
`try` 正常完成时它们照常生效；若有异常正在传播，则只结束 `finally` 体，原异常继续传播。
优先级固定为：异常 > `return` > `break`/`continue`。

```old8
func demo():int {
    try {
        return 1
    } finally {
        return 2   // 正常完成时覆盖待返回的 1
    }
}
```

模式差异：生成器与异步状态机 `finally` 内的 `return` 在 IL 模式编译期报错（解释器与虚拟机允许）。

**契约违例错误**（三模式一致）：函数规约与类型不变量失败分别抛出可捕获的 `PreconditionError` / `PostconditionError` / `InvariantError`，错误码为 `PRECONDITION_ERROR`、`POSTCONDITION_ERROR`、`INVARIANT_ERROR`，均继承 `RuntimeError`；主位置为失败子句的声明位置，消息包含函数或类型限定名、子句序号与谓词文本（不输出实参值）。

#### 5.11.2 throw 语句

**模式支持**: `[✅ | ✅ | ✅]`

```old8
throw "Something went wrong"
throw 42
throw [1, 2, 3]

// 在函数中
func divide(a:int, b:int) {
    if b == 0 {
        throw "Division by zero"
    }
    return a / b
}
```

**裸 `throw` 重抛**（2026-12-16，三模式一致）：`catch` 体内可只写 `throw`，重抛当前处理器捕获的记录，
保留原始行号、帧、备注与请求标识。裸 `throw` 在普通 `try` 体、`finally` 体、函数或 lambda 内（即使词法上位于
`catch` 内）都会被解析期拒绝。

```old8
try {
    throw ValueError("origin")
} catch e:ValueError {
    throw                 // 重抛原记录
}
```

**显式原因 `from`**（2026-12-16，三模式一致）：`throw 值 from 原因` 先求值左侧，成功后再求值右侧，
右侧进入新错误的 `Cause`；`from null` 表示显式不关联原因。左侧求值失败时右侧不执行；右侧求值失败时
直接传播右侧错误。未写 `from` 时，若当前有捕获上下文，该上下文进入 `Context`。

```old8
try {
    throw TypeError("outer") from ValueError("why")
} catch e:TypeError {
    PrintLine(e.Cause.Message)   // why
}

throw AttributeError("suppressed") from null   // e.Cause == null
```

#### 5.11.3 throw 表达式

**模式支持**: `[✅ | ✅ | ✅]`

（2026-12-16）`throw 值 [from 原因]` 可出现在三个受限表达式位置：`??` 的末项、三元的两个结果分支、
`switch` 的结果位。其余表达式位置仍为语法错误。仅在对应分支实际执行时求值。

```old8
name <- input ?? throw ValueError("missing")

status <- ok ? "ready" : throw StateError("denied")

message <- switch code {
    case 0 -> "ok"
    default -> throw HttpError("failed", statusCode: code)
}
```

### 5.12 其他语句

**模式支持**: `[✅ | ✅ | ✅]`

#### 5.12.1 return 语句

**模式支持**: `[✅ | ✅ | ✅]`

```old8
func getValue() {
    return 42
}

func noReturn() {
    return  // 无返回值
}
```

#### 5.12.2 break 和 continue

**模式支持**: `[✅ | ✅ | ✅]`

```old8
for i <- 0, i < 10, i++ {
    if i == 5 {
        break  // 跳出循环
    }
    if i % 2 == 0 {
        continue  // 跳过当前迭代
    }
    PrintLine(i)
}
```

**只能用于循环体内**（2026-12-12 三模式统一）：`break` / `continue` 出现在循环外（含函数体内但没有外层循环）时，解析期报 `SYNTAX_ERROR`。

#### 5.12.3 yield 语句

**模式支持**: `[✅ | ✅ | ✅]`

在生成器函数中产生值：

```old8
func generateNumbers() {
    yield 1
    yield 2
    yield 3
}

for num in generateNumbers() {
    PrintLine(num)
}
```

### 5.13 导入语句

**模式支持**: `[✅ | ✅ | ✅]`

`import "Scope"` 是官方按需源码模块，导入后在当前执行会话作用域注册 `object` 扩展方法 `Let` / `Also`（详见 [API_REFERENCE §3.15](./API_REFERENCE.md#315-作用域扩展let--also)）；未导入的会话不可见。

#### 5.13.1 简单导入

**模式支持**: `[✅ | ✅ | ✅]`

```old8
import "math"
import math
```

#### 5.13.2 命名导入

**模式支持**: `[✅ | ✅ | ✅]`

```old8
import { sqrt, pow } from "math"
import { sin, cos } from math
```

#### 5.13.3 带别名的导入

**模式支持**: `[✅ | ✅ | ✅]`

```old8
import { sqrt as square_root } from "math"
import { MyClass as MC } from "utils"
```

### 5.14 原生库导入

**模式支持**: `[✅ | ✅ | ✅]`

导入 C# DLL 中的功能：

#### 5.14.1 单个方法导入

```old8
extern "Math.dll" MathLib Sqrt sqrt
```

#### 5.14.2 批量导入所有方法

```old8
extern "Old8LangLib" MathLib *

// 之后可以直接使用所有方法
result <- Sqrt(16)
pi <- GetPi()
```

#### 5.14.3 选择性导入

```old8
extern "Old8LangLib" Time { GetTimeNow, TimeStamp }
```

#### 5.14.4 类导入

```old8
extern "Math.dll" MathLib as ML
extern "Data.dll" DataClass as DC    // 别名用 as，`-> 别名` 的写法不成立
```

### 5.15 Extern .NET 托管 DLL 导入

**模式支持**: `[✅ | ✅ | ✅]`

导入 .NET 托管程序集（C# DLL）中的静态方法。

#### 5.15.1 支持的前缀格式

| 前缀 | 说明 | 示例 |
|------|------|------|
| `dotnetdll:` | .NET 托管 DLL 文件路径 | `"dotnetdll:MyLibrary.dll"` |
| `C#:` | .NET 程序集名称 | `"C#:System"` |
| `cs:` | 同 `C#:` | `"cs:System"` |
| `csharp:` | 同 `C#:` | `"csharp:System"` |

#### 5.15.2 导入 .NET 标准库

```old8
// 导入 System.Math 类的静态方法
extern "C#:System" Math {
    func Pow(x:double, y:double):double,
    func Sqrt(x:double):double,
    func Abs(value:double):double
}

// 调用导入的方法
result <- Pow(2.0, 10.0)
PrintLine("2^10 = " + result.ToStr())  // 输出: 2^10 = 1024
```

#### 5.15.3 导入自定义 .NET DLL

```old8
// 使用 dotnetdll: 前缀导入自定义 DLL
extern "dotnetdll:MyLibrary.dll" MyMathClass {
    func Add(a:int, b:int):int,
    func Multiply(a:int, b:int):int
}

// 调用导入的方法
sum <- Add(10, 20)
product <- Multiply(5, 6)
```

#### 5.15.4 带别名的导入

```old8
extern "C#:System" Math {
    func Pow(x:double, y:double):double as Power,
    func Sqrt(x:double):double as SquareRoot
}

// 使用别名调用
result <- Power(2.0, 8.0)
```

#### 5.15.5 命名参数支持

```old8
extern "C#:System" Math {
    func Pow(x:double, y:double):double
}

// 使用命名参数（可以乱序）
result <- Pow(y: 3.0, x: 2.0)  // 2^3 = 8.0

// 混合位置参数和命名参数
result <- Pow(2.0, y: 4.0)  // 2^4 = 16.0
```

#### 5.15.6 与 P/Invoke 的区别

| 特性 | .NET 托管 DLL | C/C++ 非托管 DLL (P/Invoke) |
|------|---------------|---------------------------|
| 前缀 | `dotnetdll:` / `C#:` / `cs:` / `csharp:` | 无前缀 |
| 调用约定 | 不需要指定 | 需要指定 (`cdecl`/`stdcall`/`winapi`) |
| 加载方式 | 反射 (Reflection) | P/Invoke |
| 类型安全 | 完全类型安全 | 需要手动映射类型 |

```old8
// .NET 托管 DLL（使用反射加载）
extern "dotnetdll:MyLibrary.dll" MyClass {
    func MyMethod(x:int):int
}

// C/C++ 非托管 DLL（使用 P/Invoke）
extern "kernel32.dll" stdcall {
    func GetCurrentProcessId():int
}
```

### 5.16 Extern 原生函数导入（P/Invoke）

**模式支持**: `[✅ | ⚠️ | ⚠️]`

导入 C/C++ 原生库中的函数（使用 P/Invoke）：

#### 5.16.1 单个函数导入

```old8
// 默认使用 cdecl 调用约定
extern "msvcrt.dll" func abs(x:int):int

// 指定 cdecl 调用约定
extern "msvcrt.dll" cdecl func printf(format:string):int

// 指定 stdcall 调用约定（Windows API 常用）
extern "kernel32.dll" stdcall func GetCurrentThreadId():int

// 指定 winapi 调用约定（等同于 stdcall）
extern "user32.dll" winapi func MessageBoxA(hWnd:int, text:string, caption:string, type:int):int
```

#### 5.16.2 带别名的函数导入

```old8
extern "kernel32.dll" func GetCurrentProcessId():int as GetProcId
```

#### 5.16.3 批量函数导入（块语法）

```old8
// 多个函数共享相同的 DLL 和默认调用约定
extern "user32.dll" {
    func MessageBoxA(hWnd:int, text:string, caption:string, type:int):int,
    func MessageBoxW(hWnd:int, text:string, caption:string, type:int):int
}

// 可以为单个函数指定不同的调用约定
extern "kernel32.dll" stdcall {
    func Sleep(milliseconds:int):void as SleepMs,
    cdecl func GetCurrentThreadId():int as GetTid
}
```

#### 5.16.4 支持的调用约定

- `cdecl`：C 标准调用约定（默认）
- `stdcall`：Windows API 标准调用约定
- `winapi`：等同于 stdcall

#### 5.16.5 支持的类型映射

| Old8Lang 类型 | C# 类型 | C/C++ 类型 |
|---------------|---------|-----------|
| int           | int     | int       |
| long          | long    | long long |
| double        | double  | double    |
| float         | float   | float     |
| bool          | bool    | bool      |
| string        | string  | char*     |
| void          | void    | void      |
| char          | char    | char      |
| byte          | byte    | unsigned char |
| short         | short   | short     |
| uint          | uint    | unsigned int |
| ulong         | ulong   | unsigned long long |
| ushort        | ushort  | unsigned short |

#### 5.16.6 使用示例

```old8
// 导入 Windows API 函数
extern "kernel32.dll" stdcall {
    func GetCurrentThreadId():int,
    func GetCurrentProcessId():int,
    func Sleep(milliseconds:int):void
}

// 调用导入的函数
threadId <- GetCurrentThreadId()
PrintLine("Current Thread ID: " + threadId.ToStr())

Sleep(1000)  // 暂停 1 秒
```

### 5.17 Extern Python 函数导入

**模式支持**: `[✅ | ❌ | ❌]`

Old8Lang 支持使用 `extern` 语句导入 Python 函数，通过 Python.NET (pythonnet) 实现与 Python 代码的无缝集成。

#### 5.17.1 支持的导入格式

**1. Python 脚本文件（.py 扩展名）**：
```old8
extern "path/to/script.py" {
    func add(a:int, b:int):int,
    func greet(name:string):string
}
```

**2. Python 脚本文件（py: 前缀）**：
```old8
extern "py:path/to/script.py" {
    func multiply(a:int, b:int):int
}
```

**3. Python 全局模块（pymodule: 前缀）**：
```old8
extern "pymodule:math" {
    func sqrt(x:double):double,
    func pow(base:double, exp:double):double
}

extern "pymodule:numpy" {
    func array(data:object):object
}
```

#### 5.17.2 语法规则

**基本语法**：
```old8
extern "Python路径或模块名" {
    func 函数名(参数列表):返回类型,
    func 函数名(参数列表):返回类型 as 别名
}
```

**别名支持**：
```old8
extern "math_utils.py" {
    func add(a:int, b:int):int,
    func multiply(a:int, b:int):int as mul
}

// 调用
result1 <- add(10, 20)      // 使用原名
result2 <- mul(5, 6)        // 使用别名
```

#### 5.17.3 类型转换

Old8Lang 类型与 Python 类型自动转换：

| Old8Lang 类型 | Python 类型 | 转换说明 |
|---------------|-------------|---------|
| `int` | `int` | 直接转换 |
| `double` | `float` | 直接转换 |
| `string` | `str` | 直接转换 |
| `bool` | `int` (0/1) | bool → int |
| `null` | `None` | 空值映射 |
| `list` / `array` | `list` | 集合转换 |
| `dict` | `dict` | 字典转换 |

**复杂类型转换**：
- Old8Lang 的 `list` 和 `array` 都转换为 Python 的 `list`
- Python 的 `tuple` 转换为 Old8Lang 的 `list`
- 不支持直接映射的复杂 Python 对象会转换为字符串

#### 5.17.4 使用示例

**示例 1：导入 Python 脚本**

Python 脚本 (`math_utils.py`):
```python
def add(a, b):
    return a + b

def subtract(a, b):
    return a - b

def multiply(a, b):
    return a * b

def greet(name):
    return f"Hello, {name}!"
```

Old8Lang 代码:
```old8
// 导入 Python 函数
extern "math_utils.py" {
    func add(a:int, b:int):int,
    func subtract(a:int, b:int):int as sub,
    func greet(name:string):string
}

// 调用 Python 函数
result1 <- add(10, 20)           // 返回 30
result2 <- sub(50, 20)           // 返回 30
greeting <- greet("Old8Lang")    // 返回 "Hello, Old8Lang!"

PrintLine(result1.ToStr())       // 输出: 30
PrintLine(greeting)              // 输出: Hello, Old8Lang!
```

**示例 2：导入 Python 标准库模块**

```old8
// 导入 Python math 模块
extern "pymodule:math" {
    func sqrt(x:double):double,
    func pow(base:double, exp:double):double,
    func sin(x:double):double,
    func cos(x:double):double
}

// 使用 Python math 函数
root <- sqrt(16.0)               // 返回 4.0
power <- pow(2.0, 3.0)           // 返回 8.0
sine <- sin(1.5707963267948966)  // 返回 1.0 (π/2)

PrintLine("sqrt(16) = " + root.ToStr())
PrintLine("pow(2, 3) = " + power.ToStr())
```

**示例 3：处理列表和字典**

Python 脚本 (`data_utils.py`):
```python
def sum_list(numbers):
    return sum(numbers)

def create_dict():
    return {"name": "Python", "version": 3.10, "active": True}

def process_dict(data):
    return data.get("name", "Unknown")
```

Old8Lang 代码:
```old8
extern "data_utils.py" {
    func sum_list(numbers:object):int,
    func create_dict():object,
    func process_dict(data:object):string
}

// 调用带列表参数的函数
numbers <- {1, 2, 3, 4, 5}
total <- sum_list(numbers)       // 返回 15
PrintLine("Sum: " + total.ToStr())

// 调用返回字典的函数
pythonData <- create_dict()      // 返回字典
name <- process_dict(pythonData) // 返回 "Python"
PrintLine("Language: " + name)
```

#### 5.17.5 限制和注意事项

**支持的执行模式**：
- ✅ **解释器模式** (`-f`): 完全支持
- ❌ **IL 模式** (`-il`): 不支持，会抛出 `NotSupportedException`

**类型注解要求**：
- Python 函数参数必须指定类型注解
- Python 函数返回类型必须指定
- 解释器模式下参数类型用于转换，不做严格检查

**异常处理**：
- Python 异常会被包装为 Old8Lang 的 `ImportError`
- 错误信息包含原始 Python 异常信息

**路径解析**：
- 相对路径相对于当前执行目录
- 支持绝对路径
- `pymodule:` 前缀用于 Python 标准库和已安装的第三方包

**依赖要求**：
- 需要系统安装 Python 运行时
- Old8Lang 使用 pythonnet 3.0.4 进行 Python 互操作
- Python 版本建议 3.7 或更高

#### 5.17.6 与 C/C++ Extern 的区别

| 特性 | C/C++ Extern (P/Invoke) | Python Extern |
|------|------------------------|---------------|
| 前缀 | 无（DLL 路径） | `.py` 或 `py:` 或 `pymodule:` |
| 调用约定 | cdecl / stdcall / winapi | 无（Python 调用） |
| 类型映射 | 严格的 C# ↔ C 类型映射 | 灵活的动态类型转换 |
| IL 模式 | ✅ 支持 | ❌ 不支持 |
| 解释模式 | ✅ 支持 | ✅ 支持 |
| 性能 | 高（直接调用） | 较低（需要类型转换） |

#### 5.17.7 错误示例

```old8
// ❌ 错误：参数缺少类型注解
extern "script.py" {
    func calculate(x, y):int  // 编译错误
}

// ❌ 错误：返回类型缺失
extern "script.py" {
    func getValue(x:int)  // 编译错误
}

// ❌ 错误：在 IL 模式下使用
// 运行时会抛出 NotSupportedException
```

**正确做法**：
```old8
// ✅ 正确：完整的类型注解
extern "script.py" {
    func calculate(x:int, y:int):int,
    func getValue(x:int):string
}

// ✅ 使用解释器模式运行
// dotnet run --project apps/Old8Lang.App -- -f program.old8
```

## 6. 类型系统

### 6.1 动态类型

**模式支持**: `[✅ | ✅ | ✅]`

```old8
x <- 10      // 推断为 int
x <- "hello" // 改变为 string，推断为 string
x <- 3.14    // 改变为 double
```

### 6.2 类型注解

**模式支持**: `[✅ | ✅ | ✅]`

```old8
// 变量类型注解
x:int <- 10

// 函数参数类型注解
func add(a:int, b:int):int {
    return a + b
}

// 无效的赋值会抛出错误
x <- "hello"  // ❌ 类型不匹配
```

### 6.3 泛型集合类型 (Generic Collection Types)

**模式支持**: `[✅ | ✅ | ✅]`

Old8Lang 支持泛型集合类型注解，提供编译时类型检查。

**支持的泛型集合类型**：
- `list<T>`：列表，单类型参数
- `array<T>`：数组，单类型参数
- `dict<K,V>`：字典，双类型参数（键类型和值类型）

#### 6.3.1 基本用法

```old8
// 列表：list<T>
items:list<int> <- {1, 2, 3}
names:list<string> <- {"Alice", "Bob", "Charlie"}

// 数组：array<T>
arr:array<int> <- [1, 2, 3]
prices:array<double> <- [1.5, 2.5, 3.5]

// 字典：dict<K,V>
ages:dict<string, int> <- {"Alice": 30, "Bob": 25}
mapping:dict<int, string> <- {1: "one", 2: "two"}
```

#### 6.3.2 嵌套泛型类型

```old8
// 嵌套列表：list<list<T>>
matrix:list<list<int>> <- { {1, 2}, {3, 4}, {5, 6} }

// 字典的值为列表：dict<K, list<T>>
groups:dict<string, list<int>> <- {
    "a": {1, 2, 3},
    "b": {4, 5, 6}
}

// 列表的元素为数组：list<array<T>>
arrays:list<array<int>> <- {[1, 2], [3, 4]}
```

#### 6.3.3 编译时类型检查

在**IL 模式** (`-il`) 下，泛型集合类型会进行严格的类型检查：

```old8
// ✅ 正确：所有元素类型一致
items:list<int> <- {1, 2, 3}

// ❌ 错误：类型不匹配
items:list<int> <- {1, "hello", 3}
// 编译错误：变量 'items' 列表元素类型不匹配: 第 1 个元素期望类型 int,实际类型 string

// ✅ 正确：字典类型匹配
ages:dict<string, int> <- {"Alice": 30, "Bob": 25}

// ❌ 错误：字典值类型不匹配
ages:dict<string, int> <- {"Alice": 30, "Bob": "twenty-five"}
// 编译错误：变量 'ages' 字典值类型不匹配: 第 1 个值期望类型 int,实际类型 string
```

#### 6.3.4 向后兼容性

在**解释器模式** (`-f`) 下，泛型类型注解是可选的：

```old8
// 不带类型注解：支持混合类型（向后兼容）
mixed <- {1, "hello", 3.14, true}  // ✅ 正常工作
arr <- [1, "world", false]          // ✅ 正常工作

// 带类型注解：IL 模式下会进行类型检查
items:list<int> <- {1, 2, 3}       // ✅ 两种模式都支持
```

**兼容性保证**：
- 所有不带类型注解的现有代码继续正常工作
- 泛型类型注解是可选特性，不强制使用
- IL 模式提供更严格的类型安全，解释器模式保持灵活性

### 6.4 联合类型 (Union Types)

**模式支持**: `[✅ | ✅ | ✅]`

联合类型使用 `|` 符号，表示值可以是多个类型之一，主要用于编译时类型检查。它是匿名类型组合，不等同于带标签的命名 `union` 声明（后者见 [§5.7.11](#5711-可辨识联合类型union)），两者可同时使用但语义独立。

**语法**: `A | B | C`

**使用场景**:

1. **变量声明**：
```old8
// 基本联合类型
value: int | string <- 123
value <- "hello"  // ✅ 可以重新赋值为另一个联合类型成员

// 多类型联合
data: int | string | bool <- true
data <- 456        // ✅ 可以是 int
data <- "text"     // ✅ 可以是 string
```

2. **可空联合类型**：
```old8
// 可空类型的联合
nullable: int? | string? <- null  // ✅ null 兼容于可空类型
nullable <- 123                    // ✅ int 赋值给 int?
nullable <- "test"                 // ✅ string 赋值给 string?
```

3. **函数参数和返回值**：
```old8
// 函数参数支持联合类型
func process(x: int | string):void {
    PrintLine(x.ToStr())
}

process(123)      // ✅ 传入 int
process("hello")  // ✅ 传入 string

// 函数返回值支持联合类型
func getValue(flag: bool):int | string {
    if flag {
        return 123
    } else {
        return "hello"
    }
}
```

4. **类字段**：
```old8
class Container {
    public data: int | string | bool

    func init(value: int | string | bool) {
        data <- value
    }
}

container <- Container(123)
container.data <- "text"  // ✅ 可以改变为另一个联合类型成员
```

5. **泛型联合类型**：
```old8
// 泛型参数中的联合类型
list: List<int | string> <- {1, "hello", 2, "world"}

// 嵌套泛型联合类型
map: Map<string, int | string> <- {"age": 25, "name": "Alice"}
```

**兼容性规则**:
- `A | B` 兼容于 `A`（联合类型可以赋值给任一成员类型）
- `A` 兼容于 `A | B`（任一成员类型可以赋值给联合类型）
- `null` 可赋给任一成员接受 `null` 的联合类型：`int? | string?`、`int | string` 都接受，`int | double` 拒绝（与可空注解规则一致）

### 6.5 交叉类型 (Intersection Types)

**模式支持**: `[✅ | ✅ | ✅]`

交叉类型使用 `&` 符号，表示类型必须同时满足所有约束。主要用于接口组合和泛型约束。

**语法**: `A & B & C`

**使用场景**:

1. **泛型约束**（最常用）：
```old8
// 泛型类型必须同时实现多个接口
func sort<T>(items: List<T>):List<T> where T: IComparable & ICloneable {
    // T 必须同时实现 IComparable 和 ICloneable
    // 实现排序逻辑...
}

// 在泛型类中使用交叉约束
class Box<T: ISerializable & IDisposable> {
    private value: T

    func init(v: T) {
        value <- v
    }
}
```

2. **函数参数**：
```old8
// 参数必须满足多个接口
func process(obj: IReadable & IWritable):void {
    // obj 必须同时实现 IReadable 和 IWritable
}
```

3. **变量声明**：
```old8
// 变量类型必须满足所有接口
handler: ILogger & IMetrics <- MyHandler()
```

**兼容性规则**:
- `A & B` 兼容于 `A`（交叉类型满足所有成员，可以赋值给任一成员）
- `A & B` 兼容于 `B`
- `A` 不兼容于 `A & B`（单个类型不满足所有约束）

**注意事项**:
- 交叉类型主要用于接口组合，不能对基础类型（如 `int & string`）使用
- 在泛型约束中，`&` 和 `|` 都表示"且"关系（历史原因），但在类型注解中有明确区分

### 6.6 类型转换

**模式支持**: `[✅ | ✅ | ✅]`

```old8
a <- 123
b <- a as double      // int → double
c <- b as string      // double → string
d <- c as int         // string → int

// 类型转换规则
// int ↔ double (直接转换)
// 数值 ↔ string (通过 ToStr()/解析)
// bool ↔ string ("true"/"false")
```

## 7. 示例代码

### 6.1 斐波那契数列

```old8
func fibonacci(n:int):int {
    if n <= 1 {
        return n
    }
    return fibonacci(n - 1) + fibonacci(n - 2)
}

result <- fibonacci(10)
PrintLine("F(10) = " + result.ToStr())
```

### 6.2 类和继承

```old8
class Shape {
    public name <- ""
    
    func init(n:string) {
        name <- n
    }
    
    func getArea() {
        return 0
    }
}

class Circle : Shape {
    public radius <- 0.0
    
    func init(n:string, r:double) {
        name <- n
        radius <- r
    }
    
    func getArea() {
        return 3.14 * radius * radius
    }
}

circle <- Circle("MyCircle", 5.0)
PrintLine("Area: " + circle.getArea().ToStr())
```

### 6.3 异步编程

```old8
async func downloadData():string {
    await Task.Delay(1000)
    return "Downloaded data"
}

async func main() {
    PrintLine("Starting download...")
    data <- await downloadData()
    PrintLine("Received: " + data)
}

task <- main()
await task
```

### 6.4 异常处理

```old8
func divide(a:int, b:int) {
    if b == 0 {
        throw "Cannot divide by zero"
    }
    return a / b
}

try {
    result <- divide(10, 2)
    PrintLine("Result: " + result.ToStr())
} catch e {
    PrintLine("Error: " + e)
} finally {
    PrintLine("Done")
}
```

## 8. 预编译指令

**模式支持**: `[✅ | ✅ | ✅]`

Old8Lang 支持类似于 C# 的预编译指令，用于条件编译。

### 支持的指令

#### #define
定义一个预编译符号。

```old8
#define DEBUG
#define FEATURE_A
```

#### #undef
取消定义一个预编译符号。

```old8
#undef DEBUG
```

#### #if
开始一个条件编译块。

```old8
#if DEBUG
    PrintLine("调试模式")
#endif
```

#### #elif
否则如果条件。

```old8
#if DEBUG
    PrintLine("调试模式")
#elif RELEASE
    PrintLine("发布模式")
#endif
```

#### #else
否则分支。

```old8
#if DEBUG
    PrintLine("调试模式")
#else
    PrintLine("发布模式")
#endif
```

#### #endif
结束条件编译块。必须与 `#if` 配对使用。

### 条件表达式

预编译指令支持以下逻辑运算符：

- `!` - 逻辑非
- `&&` - 逻辑与
- `||` - 逻辑或
- `()` - 括号分组

示例：

```old8
#define DEBUG
#define FEATURE_A

#if DEBUG && FEATURE_A
    PrintLine("DEBUG 和 FEATURE_A 都已启用")
#endif

#if DEBUG || RELEASE
    PrintLine("DEBUG 或 RELEASE 至少一个启用")
#endif

#if !PRODUCTION
    PrintLine("非生产环境")
#endif

#if DEBUG && (FEATURE_A || FEATURE_B)
    PrintLine("复杂条件")
#endif
```

### 命令行参数

可以通过命令行 `-D` 参数预定义符号：

```bash
# 解释器模式
dotnet run --project apps/Old8Lang.App -- -f test.old8 -D DEBUG -D FEATURE_A

# IL 模式
dotnet run --project apps/Old8Lang.App -- -il test.old8 -D PRODUCTION -D FAST_MODE
```

### 注意事项

1. 预编译指令必须在行首（忽略前导空格）
2. 预编译指令不能出现在字符串或注释中
3. `#if` 必须有对应的 `#endif`
4. 未激活的代码块会被完全移除，不参与后续解析
5. 预编译指令在词法分析之前处理
6. 每个文件（含主脚本与导入模块）继承入口预定义符号（如命令行 `-D`），文件内的 `#define`、`#undef` 仅影响该文件。

---

## 9. 17 项候选语言扩展（2026-12-23，三模式可用）

以下语法均已实现，模式矩阵与限制见 [MODE_SUPPORT.md](./MODE_SUPPORT.md#候选语言扩展0117边界2026-12-23)，词法产生式见 [Old8Lang.ebnf](./Old8Lang.ebnf)。

### 9.1 集合与比较扩展

- **字典推导式**：`{键表达式: 值表达式 for 模式 in 来源 [if 守卫] ...}`，立即从左到右求值，重复键按字典字面量规则后写覆盖；跳过项不求值投影；异常传播。
- **字典展开**：`{...a, "k": v, ...b}`（至少含一个键值对项时按字典构造），来源须为非 null 字典，按迭代顺序浅复制并覆盖同名键；只含展开项 `{...xs}` 仍按列表字面量解析（来源须为数组/列表），空 `{}` 保持原有空集合语境。
- **链式比较**：`0 <= next() < 10` 仅接受同方向有序比较 `<`/`<=`/`>`/`>=`；中间操作数每处只求值一次，首个比较失败立即短路；混方向、混入 `==`/`!=`/`in`/`is` 或把比较链当 bool 比较报错。

### 9.2 模块级类型别名与字面量/精化类型

```old8
type UserId <- int
type State <- "idle" | "running" | "done"
type Age <- int where 0 <= value and value <= 150
distinct OrderId <- int
```

- `type`：透明别名/字面量类型/精化类型；别名展开后与原类型同义，诊断优先显示别名并附实际类型；直接或间接环、跨模块同名冲突在绑定期报错；`from ... as` 重命名导入保留原声明身份。
- 字面量类型仅支持字符串、整数（含负数）与布尔精确值联合；`switch` 穷尽性检查覆盖全部字面量分支。
- 精化类型底层仅 `int`/`bool`；谓词仅允许受限标量算术、比较、链式比较、`and`/`or`/`not` 与隐式只读 `value`；禁止函数调用、外部变量、属性 getter 与副作用。`Value` 之外的实例读取对 `distinct` 不成立。
- `distinct`：仅支持不可变标量底层类型（`int`/`double`/`float`/`string`/`bool`/`char`），通过显式 `OrderId(7)` 构造，只可读取只读 `Value`；跨模块重命名导入保持声明身份，不同声明不相等、不可互换且可作不同字典键。

### 9.3 泛型默认类型、函数类型与类型收窄

```old8
class Box<T <- string> { public value:T }
func identity<T <- int>(x:T):T -> x
type Fn <- (int) -> string
type NullableFn <- ((int) -> int)?
type AsyncFn <- async (int) -> int
```

- 泛型参数尾部的 `<- 类型` 是默认类型（不是约束）；显式实参优先，不足部分按声明顺序补齐并替换前置形参引用；非尾部默认参数、循环依赖、约束冲突与推断冲突拒绝，不回退默认项。
- 函数类型支持多参数、无参、可空整体 `((...) -> R)?`、`async` 函数类型与命名别名；动态回调按声明签名校验实参和返回值，错误定位到调用点。
- 类型收窄基于稳定局部绑定与 `is`/`is not`/`!(is)`、分支和证据；赋值覆盖、可能写回调用、全局变量、catch/不变量边界清除旧证据；只改善静态诊断/补全，不删除运行期检查。

### 9.4 Result 传播

> `v <-? expr` / `v:T <-? expr` 将内置 `Result<T, E>` 的 `Ok` 解包绑定到单个局部变量，`Err` 按当前函数声明的 `Result<T, E>` 提前返回；同步与异步统一写法，异步可直接写 `v <-? await read()`。旧的后缀写法 `v <- expr?` 已移除，按普通表达式/不完整三元语法错误处理，不输出迁移提示。

```old8
func loadUser(id:int):Result<User, string> {
    cfg <-? readConfig()
    db <-? connect(cfg)
    return db.Find(id)
}

async func fetch(id:int):Result<int, string> {
    raw <-? await fetchRaw(id)
    return Result<int, string>.Ok(raw)
}
```

- 仅用于显式返回内置 `Result<T, E>` 的同步普通函数/方法与具名普通异步函数；类/接口实例或静态 `async func` 方法显式声明 `Result<T, E>` 返回类型时同样可用；目标限当前函数单个局部变量，`_`、成员、索引、解构、全局/外层/导入变量在解析期报 `SYNTAX_ERROR`。
- 右值可写任意完整表达式（`f()?.x`、`f()?[0]`、`cond ? a : b`、`-1` 等）；异步无需给 `await` 加括号，`await read()` 正常等待；未 `await` 的异步调用返回 Task，按非 Result 值报 `TYPE_ERROR`。
- 操作数只求值一次；`Ok(v)`（含 `Ok(null)`）解包成功值，成功类型可与目标不同；`Err(e)` 正常提前返回（异步任务成功携带 `Err`），保留 finally/defer 清理并包装为目标 `Result` 的 `Err`；错误类型须一致（动态边界按目标类型校验载荷）；非内置 Result、同名用户 union、错误类型不一致或传入 Task 报 `TYPE_ERROR`，定位到传播点；返回声明为 `Task<Result<...>>` 等包装类型也按 `TYPE_ERROR` 拒绝。
- 异步函数无显式返回类型声明时在解析期拒绝；生成器、lambda、清理块、类构造器、字段/索引/解构/全局/外层/弃元目标仍拒绝；与 `??`、`??<-`、`?.`、`?[`、`T?` 和三元表达式按记号/语境消歧。

### 9.5 结构化并发与 `await using`

```old8
async func main():int {
    async scope {
        user <- loadUser(id)
        orders <- loadOrders(id)
    }
    await using db <- await openDatabase() {
        await db.Query("SELECT 1")
    }
    return 1
}
```

- `async scope { ... }` 仅异步函数内使用：当前块直接发起的语言异步调用归最近作用域，外部已有任务/线程/`spawn` 不转移归属；正常结束等待全部子任务并保留返回值；失败、主体抛错、取消或提前退出请求兄弟协作取消并等待全部结束；同一任务只登记一次，单故障传播原错误，多故障 `AggregateError`（主体故障在前，其余按登记顺序）；嵌套由内向外完成。
- `await using` 仅异步函数内使用；资源须非空且提供零参 `DisposeAsync()` 返回可等待任务（不匹配协议报 `TYPE_ERROR`，不回退同步释放）；成功、异常、提前返回、取消均等待释放一次，嵌套逆序；清理失败传播，主体与清理双失败抛 `AggregateError`（主体错误在前），取消与清理双失败保留取消错误与清理失败。解释器与 VM 当前清理等待沿用 worker 线程同步等待实现，IL 为原生异步状态机（见支持矩阵已知限制）。

### 9.6 规约算术、入口快照、循环不变量与 `comptime`

```old8
class Counter {
    private count:int <- 0
    public func add(x:int):int
        requires { x >= 0 }
        ensures { result == old(this.count) + x }
        ensures { this.count == old(this.count) + x }
    {
        this.count <- this.count + x
        return this.count
    }
}
while i < limit
    invariant { 0 <= i and i <= limit }
{
    i <- i + 1
}
x <- comptime half()
```

- 规约谓词在原有比较/逻辑/`result` 基础上开放整数 `+`/`-`/`*` 与一元负号（溢出视为该子句失败）；`old(this.field)` 仅在同步实例方法的 `ensures` 中使用，操作数限本类直接声明的私有标量字段，入口成功后逐字段快照一次；嵌套、getter、构造器读取拒绝。静态验证按已知字面量/默认值/局部已知标量/入口区间判定确定违反、确定满足与未知，`checked` 给警告、`strict` 拒绝，动态模式不产生静态诊断且所有模式保留运行期检查。
- 循环不变量写在 `while` 条件与循环体之间，可多条；首轮前检查一次，每次回到条件前检查（含 `continue`），`break` 额外检查退出状态一次，正常条件为假不重复检查，`return`/异常/取消不额外检查；仅允许循环外已绑定局部与形参，按源码顺序报告首条失败。
- 类/记录不变量按各自章节执行；`comptime expr` 仅折叠受限纯标量与同模块表达式体纯函数，拒绝外部变量、I/O、递归、异步/装饰器/泛型、超步骤或深度预算；前缀必须与操作数用空白分隔，绑定到右侧完整表达式（可作子表达式，例如 `1 + (comptime 2)`；一元负号可直接写 `comptime -1` 或 `comptime (-1)`，负号须紧贴操作数；`comptime - 1` 与 `comptime-1` 均按同名变量减法解析）；程序函数表按程序隔离，函数体变化使缓存失效，纯语法检查不执行函数。
