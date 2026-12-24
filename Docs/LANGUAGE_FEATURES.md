# Old8Lang 语言特性

本文档汇总 Old8Lang 的高级语言特性，包括模式匹配、高级控制流、并发模型、高级类型系统和互操作性。

## 目录

- [模式特定功能](#模式特定功能)
- [模式匹配](#模式匹配)
- [高级控制流](#高级控制流)
  - [Select 语句](#select-语句)
  - [Defer 语句](#defer-语句)
  - [Using 语句](#using-语句)
- [并发模型](#并发模型)
  - [Async/Await](#asyncawait)
  - [生成器 (Generators)](#生成器-generators)
  - [多线程 (Spawn)](#多线程-spawn)
- [运算符重载](#运算符重载)
- [高级类型系统](#高级类型系统)
  - [联合类型 (Union Types)](#联合类型-union-types)
  - [交叉类型 (Intersection Types)](#交叉类型-intersection-types)
  - [可空类型 (Nullable Types)](#可空类型-nullable-types)
  - [泛型集合](#泛型集合)
  - [泛型类型推断](#泛型类型推断)
- [函数规约与类型不变量](#函数规约与类型不变量)
- [互操作性](#互操作性)
  - [原生 P/Invoke](#原生-pinvoke)
  - [Python 互操作](#python-互操作)
- [命名参数](#命名参数)

---

## 模式特定功能

Old8Lang 支持三种执行模式，不同模式下某些语言特性的支持情况有所不同。了解这些差异有助于您选择合适的执行模式。

### 功能支持对比

| 语言特性 | 解释模式 | IL 模式 | VM 模式 |
|---------|---------|---------|---------|
| **基础语法** | ✅ | ✅ | ✅ |
| **函数和类** | ✅ | ✅ | ✅ |
| **异常处理** | ✅ | ✅ | ✅ |
| **函数规约与类型不变量** | ✅ | ✅ | ✅ |
| **模式匹配** | ✅ | ✅ | ✅ |
| **Async/Await** | ✅ | ⚠️ | ✅ |
| **生成器（同步 `yield`）** | ✅ | ❌ | ✅ |
| **异步生成器** | ✅ | ✅ | ✅ |
| **泛型函数** | ✅ | ✅ | ✅ |
| **泛型类** | ✅ | ✅ | ✅ |
| **运算符重载** | ✅ | ❌ | ✅ |
| **Python 互操作** | ✅ | ❌ | ❌ |
| **类型推断** | ✅ | ✅ | ✅ |
| **动态类型** | ✅ | ✅ | ✅ |
| **原文嵌入 DSL 块** (`dsl <id> """…"""`) | ✅ | ✅ | ✅ |

### 泛型支持

#### 三种模式都支持 ✅

三种执行模式都支持泛型函数和泛型类：

```old8lang
// 泛型函数：类型参数在调用时显式给出
func identity<T>(value: T):T {
    return value
}

num <- identity<int>(42)
str <- identity<string>("hello")

// 泛型类
class Box<T> {
    value: T

    func init(v: T) {
        this.value <- v
    }

    func getValue():T {
        return this.value
    }
}

// 实例化不需要 new 关键字
intBox <- Box<int>(100)
strBox <- Box<string>("world")
```

#### IL 模式 ✅

IL 模式同样支持泛型函数和泛型类：类型参数可以显式写出，也可以按实参的静态类型推断；`where`/`new()`/`class`/`struct`/接口等泛型约束同样可用：

```old8lang
func identity<T>(value: T):T {
    return value
}

num: int <- identity(42)                  // 按实参推断为 int
str: string <- identity<string>("hello")   // 显式指定类型参数
```

### 运算符重载

#### 解释模式和 VM 模式 ✅

支持运算符重载：

```old8lang
class Vector {
    public x
    public y

    func init(x, y) {
        this.x <- x
        this.y <- y
    }

    // 重载 + 运算符（Python 风格：以 _ 开头的特殊方法）
    func _add(other) {
        return Vector(this.x + other.x, this.y + other.y)
    }

    // 重载 * 运算符
    func _mul(scalar) {
        return Vector(this.x * scalar, this.y * scalar)
    }
}

v1 <- Vector(1, 2)
v2 <- Vector(3, 4)
v3 <- v1 + v2   // 调用 v1._add(v2)    → Vector(4, 6)
v4 <- v1 * 2    // 调用 v1._mul(2)     → Vector(2, 4)
```

#### IL 模式 ❌

不支持运算符重载。需要使用显式方法调用：

```old8lang
class Vector {
    public x
    public y

    func init(x, y) {
        this.x <- x
        this.y <- y
    }

    // IL 模式：使用显式方法
    func add(other: Vector):Vector {
        return Vector(this.x + other.x, this.y + other.y)
    }

    func multiply(scalar: int):Vector {
        return Vector(this.x * scalar, this.y * scalar)
    }
}

v1 <- Vector(1, 2)
v2 <- Vector(3, 4)
v3 <- v1.add(v2)        // 必须使用方法调用
v4 <- v1.multiply(2)
```

### Python 互操作

#### 解释模式和 VM 模式 ✅

支持与 Python 代码互操作：

```old8lang
// 导入 Python 模块（pymodule: 前缀指向 Python 标准库或已安装的包）
extern "pymodule:math" {
    func sqrt(x:double):double,
    func pow(base:double, exp:double):double
}

// 调用 Python 函数
root <- sqrt(16.0)
power <- pow(2.0, 3.0)
PrintLine("sqrt(16) = " + root.ToStr())     // 4.0
PrintLine("pow(2, 3) = " + power.ToStr())   // 8.0
```

#### IL 模式 ❌

不支持 Python 互操作。需要使用 Old8Lang 原生库或 .NET 互操作。

### 类型系统差异

#### 解释模式和 VM 模式

- **动态类型**: 类型在运行时检查
- **类型推断**: 自动推断变量类型
- **可选类型注解**: 类型注解是可选的

```old8lang
// 类型推断：不需要写类型注解
x <- 42          // 推断为 Int
y <- "hello"     // 推断为 String

// 动态类型：同一个函数可以接收不同类型的实参
func process(value) {
    if Type(value) == "Int" {
        return value * 2
    } else {
        return value + " processed"
    }
}
```

#### IL 模式

- **静态类型**: 类型在编译时检查
- **类型注解**: 建议写全；赋给变量的 lambda 须标注形参类型；其余位置可省略，省略后走动态分派，性能较低
- **严格类型检查**: 不允许隐式类型转换

```old8lang
// IL 模式：建议写全类型注解
x: int <- 42
y: string <- "hello"

func processInt(value: int):int {
    return value * 2
}

func processString(value: string):string {
    return value + " processed"
}
```

### 模式选择建议

#### 使用解释模式或 VM 模式，如果您需要：

- ✅ 运算符重载（解释模式与 VM 模式）
- ✅ Python 互操作（仅解释模式）
- ✅ 动态类型和类型推断
- ✅ 快速开发和原型验证

#### 使用 IL 模式，如果您需要：

- ✅ 最高的运行时性能
- ✅ 静态类型保证
- ✅ 编译时错误检查
- ✅ 生产环境部署

**注意**: 如果您的代码使用了运算符重载或同步生成器（`yield`），则无法在 IL 模式下运行；Python 互操作只能在解释模式下使用。泛型、装饰器与异步生成器在三种模式下均可用。

---

## 模式匹配

Old8Lang 提供强大的模式匹配功能，支持多种模式类型。

### 基本语法

```old8lang
result <- switch value {
    case pattern1 -> result1
    case pattern2 -> result2
    default -> defaultResult   // 无条件兜底使用 default
}
```

### 支持的模式类型

1. ✅ **值匹配** - 匹配特定值
2. ✅ **变量绑定** - 捕获并绑定匹配的值
3. ✅ **通配符** - 匹配任意值
4. ✅ **元组解构** - 解构元组并匹配其元素
5. ✅ **类型匹配** - 根据值的类型进行匹配
6. ✅ **守卫条件** - 为模式添加额外的条件约束
7. ✅ **范围匹配** - 匹配数值范围
8. ✅ **列表模式** - `case []` / `case [only]` / `case [head, ..tail]`，按元素个数与前缀匹配，`..tail` 捕获剩余元素
9. ✅ **对象模式** - `case {name: n, age: a}`，成员存在且子模式匹配才算命中；列表与对象模式均支持嵌套与 `_`

*(详细示例请参考旧版文档或 Grammar 文档)*

---

## 高级控制流

Old8Lang 引入了多种现代控制流结构，简化资源管理和并发处理。

### Select 语句

类似 Go 语言的 `select`，用于处理多个通道（Channel）的发送和接收操作。它会阻塞直到其中一个 case 准备就绪。

```old8lang
ch1 <- ChannelCreate()
ch2 <- ChannelCreate()

select {
    // 发送操作
    case ch1 <- 100 -> {
        PrintLine("Sent 100 to ch1")
    }
    // 接收操作
    case msg from ch2 -> {
        PrintLine("Received from ch2: " + msg.ToStr())
    }
    // 默认分支（非阻塞）
    default -> {
        PrintLine("No channel ready")
    }
}
```

### Defer 语句

`defer` 语句用于推迟函数的执行直到包含它的作用域（通常是函数）结束。常用于清理工作。

```old8lang
func processFile(path:string):void {
    file <- OpenFile(path)
    // 确保文件在函数退出时关闭，无论是否发生异常
    defer CloseFile(file)
    
    // 处理文件...
    if ErrorOccurred() {
        return // CloseFile 会在这里自动调用
    }
}
```

### Using 语句

`using` 语句提供了一种确定性的资源释放机制（Deterministic Disposal）。它确保在代码块结束时自动调用资源的 `Dispose` 方法。

```old8lang
// 形式 1: 声明并使用
using mutex <- MutexCreate() {
    MutexLock(mutex)
    // 临界区...
} // 自动调用 MutexDispose(mutex)

// 形式 2: 使用已有资源
ch <- ChannelCreate()
using ch {
    // 使用通道...
} // 自动调用 ChannelDispose(ch)
```

---

## 并发模型

Old8Lang 内置了丰富的并发编程支持。

### Async/Await

支持基于 `async` 和 `await` 的异步编程模型，简化非阻塞代码的编写。

```old8lang
async func downloadUrl(url:string):string {
    // 模拟网络请求
    await Sleep(1000)
    return "Content of " + url
}

async func main():void {
    print("Downloading...")
    content <- await downloadUrl("http://example.com")
    print("Done: " + content)
}
```

### 生成器 (Generators)

使用 `yield` 关键字轻松创建迭代器。

```old8lang
// 注意：函数不要命名为 range —— 那会遮蔽内置的范围表达式语法
func numberRange(start:int, end:int):object {
    for i in [start~end] {
        yield i
    }
}

for num in numberRange(1, 5) {
    PrintLine(num.ToStr())   // 输出 1, 2, 3, 4, 5
}
```

### 多线程 (Spawn)

使用 `spawn` 关键字启动新的线程（或协程）。

```old8lang
func worker(id:int):void {
    PrintLine("Worker " + id.ToStr() + " started")
}

// 启动并发任务
spawn(worker,1)
spawn(worker,2)
```

---

## 运算符重载

Old8Lang 支持 Python 风格的运算符重载，允许用户为自定义类定义运算符行为。

### 支持的运算符

通过在类中定义特殊方法（以 `_` 开头），可以重载以下运算符：

| 运算符 | 特殊方法 | 说明 |
|--------|---------|------|
| `+` | `_add(other)` | 加法运算 |
| `-` | `_sub(other)` | 减法运算 |
| `*` | `_mul(other)` | 乘法运算 |
| `/` | `_div(other)` | 除法运算 |
| `%` | `_mod(other)` | 取模运算 |
| `^` | `_pow(other)` | 幂运算 |
| `==` | `_eq(other)` | 相等比较 |
| `!=` | 自动实现 | 自动通过 `!_eq(other)` 实现 |
| `<` | `_lt(other)` | 小于比较 |
| `>` | `_gt(other)` | 大于比较 |
| `<=` | `_le(other)` | 小于等于比较 |
| `>=` | `_ge(other)` | 大于等于比较 |
| `obj[key]` | `_getitem(key)` | 索引获取 |
| `obj[key] <- value` | `_setitem(key, value)` | 索引设置 |

### 基本示例

```old8lang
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

if v1 != v2 {        // 自动实现为 not v1._eq(v2)
    PrintLine("不相等")
}
```

### 复数运算示例

```old8lang
class Complex {
    public real
    public imag

    func init(real, imag) {
        this.real <- real
        this.imag <- imag
    }

    // 复数加法：(a + bi) + (c + di) = (a+c) + (b+d)i
    func _add(other) {
        return Complex(this.real + other.real, this.imag + other.imag)
    }

    // 复数乘法：(a + bi) * (c + di) = (ac-bd) + (ad+bc)i
    func _mul(other) {
        newReal <- this.real * other.real - this.imag * other.imag
        newImag <- this.real * other.imag + this.imag * other.real
        return Complex(newReal, newImag)
    }

    // 相等比较
    func _eq(other) {
        return this.real == other.real and this.imag == other.imag
    }
}

c1 <- Complex(1, 2)
c2 <- Complex(3, 4)
c3 <- c1 + c2        // Complex(4, 6)
c4 <- c1 * c2        // Complex(-5, 10)
```

### 链式运算

运算符重载支持链式运算和复杂表达式：

```old8lang
v1 <- Vector(1, 1)
v2 <- Vector(2, 2)
v3 <- Vector(3, 3)

// 链式加法
result <- v1 + v2 + v3  // 依次调用 v1._add(v2) 和 result._add(v3)

// 复杂表达式
result <- (v1 + v2) * 2  // 先加法，再乘法
```

### 比较运算符

比较运算符的特殊方法必须返回 `bool` 类型：

```old8lang
class Point {
    public x
    public y

    func init(x, y) {
        this.x <- x
        this.y <- y
    }

    // 按距离原点的距离比较
    func _lt(other) {
        thisDistance <- this.x * this.x + this.y * this.y
        otherDistance <- other.x * other.x + other.y * other.y
        return thisDistance < otherDistance
    }

    func _gt(other) {
        thisDistance <- this.x * this.x + this.y * this.y
        otherDistance <- other.x * other.x + other.y * other.y
        return thisDistance > otherDistance
    }
}

p1 <- Point(1, 1)
p2 <- Point(2, 2)

if p1 < p2 {  // 调用 p1._lt(p2)
    PrintLine("p1 距离原点更近")
}
```

### 错误处理

如果类未定义对应的运算符方法，会抛出清晰的错误信息：

```old8lang
class SimpleClass {
    public value
    func init(value) { this.value <- value }
}

obj1 <- SimpleClass(10)
obj2 <- SimpleClass(5)

try {
    result <- obj1 + obj2  // 错误：未定义 _add 方法
} catch e {
    // 错误信息：类型 'SimpleClass' 不支持加法操作（未定义 _add 方法）
    PrintLine(e.ToStr())
}
```

### 注意事项

1. **返回类型**：比较运算符（`_eq`、`_lt`、`_gt` 等）必须返回 `bool` 类型
2. **参数数量**：
   - 算术和比较运算符方法必须接受恰好 1 个参数
   - `_setitem` 方法必须接受恰好 2 个参数（key 和 value）
3. **自动实现**：`!=` 运算符会自动通过 `_eq` 方法的取反实现，无需单独定义
4. **当前限制**:
   - 解释模式（`-f`）与虚拟机模式（`-vm`）支持，IL 模式（`-il`）不支持
   - 暂不支持一元运算符重载（如 `-x`、`!x`）
   - 索引运算符的 `_setitem` 方法中修改引用类型字段的内部状态可能需要特殊处理

### 索引运算符示例

```old8lang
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
arr[5] <- 50         // 调用 arr._setitem(5, 50)

val1 <- arr[0]       // 调用 arr._getitem(0)
val2 <- arr[5]       // 调用 arr._getitem(5)

PrintLine("arr[0] = " + val1.ToStr())
PrintLine("arr[5] = " + val2.ToStr())
```

---

## 高级类型系统

Old8Lang 的类型系统非常灵活，支持多种组合类型。

### 联合类型 (Union Types)

表示一个值可以是多种类型之一。

```old8lang
// x 可以是 int 或 string
func printId(id: int | string):void {
    PrintLine("ID: " + id.ToStr())
}
```

### 交叉类型 (Intersection Types)

表示一个值必须同时满足多个类型约束（通常用于接口）。

```old8lang
// obj 必须同时实现 IDrawable 和 IResizable
func process(obj: IDrawable & IResizable):void {
    obj.Draw()
    obj.Resize(100, 100)
}
```

### 可空类型 (Nullable Types)

明确标识可能为 `null` 的类型。

```old8lang
name: string? <- null // 合法
// age: int <- null   // 非法，int 不可为空
```

### 泛型集合

支持 `list<T>`, `array<T>`, `dict<K,V>`，提供编译时类型检查。

```old8lang
numbers: list<int> <- {1, 2, 3}
map: dict<string, int> <- {"one": 1}
```

### 泛型类型推断

编译器可根据参数自动推断泛型类型。

```old8lang
func identity<T>(val: T):T { return val }

x <- identity(42) // 自动推断 T 为 int
```

---

## 函数规约与类型不变量

函数可在签名与块体之间声明有序的 `requires`（调用方约束）与 `ensures`（返回值保证），
`result` 在 `ensures` 中表示最终返回值；类可在成员位置声明 `invariant` 约束对象状态。
三模式（解释 / IL / 虚拟机）都强制执行已声明规约，静态检查级别只影响提前提示。

```old8
func floorAt(x:int, lower:int):int
    requires { lower >= 0 }
    ensures { result >= lower }
    ensures { result >= x }
{
    if x < lower { return lower }
    return x
}

class Counter {
    private count:int <- 0
    invariant { this.count >= 0 }

    public func set(n:int):int
        requires { n >= 0 }
        ensures { result == n and this.count == n }
    {
        this.count <- n
        return this.count
    }
}
```

- **入口与出口**：实参只求值一次；按顺序检查 `requires`，失败抛可捕获的 `PRECONDITION_ERROR` 且函数体不执行。
  正常返回等待 `defer` / `finally` 后按顺序检查 `ensures`，失败抛 `POSTCONDITION_ERROR`；异常退出跳过 `ensures`
  并保留原异常。前后条件读取形参入口快照，函数体改写形参不会影响判定。
- **受限谓词**：仅允许 `int`/`bool` 字面量（含负整数）、形参、`ensures` 中的 `result`、括号、`not`、短路
  `and`/`or`、同型 `==`/`!=`、整数大小比较与整数 `+`/`-`/`*`；类实例方法/不变量另可直读本类直接声明的 `private` 非静态标量字段。
  禁止函数调用、属性 getter、索引、赋值与全局读取，谓词必须严格为 `bool`。
- **类型不变量**：仅支持无继承、无 mixin、无接口实现、非泛型、非抽象的普通类；默认构造或同步 `init`
  正常完成后检查一次，实例方法按“入口不变量 → `requires` → 方法体 → `ensures` → 出口不变量”执行。
  失败抛可捕获的 `INVARIANT_ERROR`，不回滚字段写入；外部直接写受约束字段、构造期泄露 `this`、
  属性访问器写受约束字段与异步/生成器方法等组合会被拒绝。
- **静态检查与导出**：`check` / `--type-check checked|strict` 诊断 `O8-CONTRACT-001/002/003`；
  `check sample.old8 --emit-contracts contracts.json` 在不执行脚本的前提下导出带版本号的 JSON 规约，
  供 AI 与测试工具按绑定树生成边界用例。完整语法与边界见 [语法文档 §5.6.8 / §5.7.12](./Old8Lang_Grammar.md#568-函数规约requires--ensures)
  与 [CLI 指南 §3.1](./CLI_GUIDE.md#31-无执行语义检查与检查级别)。

---

## 互操作性

Old8Lang 提供了强大的外部语言交互能力。

### 原生 P/Invoke

直接调用 C/C++ 动态链接库（DLL）。

```old8lang
// 导入 Windows Kernel32.dll
extern "kernel32.dll" stdcall func GetTickCount():int

start <- GetTickCount()
```

### Python 互操作

直接在 Old8Lang 中调用 Python 代码和库。

```old8lang
// 导入 Python 标准库 math
extern "pymodule:math" {
    func sqrt(x:double):double
}

result <- sqrt(16.0)   // 4.0
```

---

## 命名参数

允许在函数调用时指定参数名称，提高可读性并支持跳过默认参数。

```old8lang
// 默认值写作 `参数名: 默认值`（注意不是类型注解）
func window(title:string, width <- 800, height <- 600):void {
    PrintLine(title + " " + width.ToStr() + "x" + height.ToStr())
}

// 乱序调用，且省略 height 使用默认值
window(width: 1024, title: "App")   // 输出: App 1024x600
```
