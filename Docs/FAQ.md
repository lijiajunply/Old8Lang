# Old8Lang 常见问题 (FAQ)

本文档收集 Old8Lang 使用过程中的常见问题和解答。

## 目录

- [安装和配置](#安装和配置)
- [语法和基础概念](#语法和基础概念)
- [编译器和解释器](#编译器和解释器)
- [类型系统](#类型系统)
- [错误处理](#错误处理)
- [性能相关](#性能相关)
- [并发编程](#并发编程)
- [互操作性](#互操作性)
- [开发工具](#开发工具)

---

## 安装和配置

### Q: Old8Lang 需要什么运行环境?

**A**: Old8Lang 需要 .NET 10.0 SDK 或更高版本。

安装步骤:
1. 下载并安装 [.NET 10.0 SDK](https://dotnet.microsoft.com/download)
2. 克隆 Old8Lang 仓库
3. 运行 `dotnet build Old8Lang.slnx`

### Q: 如何验证安装成功?

**A**: 运行以下命令:
```bash
dotnet run --project apps/Old8Lang.App -- --version
```

### Q: 如何配置 VS Code 支持 Old8Lang?

**A**: 参考 [开发工具 · Language Server 与 VSCode 扩展](DEVELOPER_TOOLS.md#language-server-和-vscode-扩展) 配置 Language Server Protocol 支持,获得语法高亮、自动补全等功能。

---

## 语法和基础概念

### Q: Old8Lang 的注释语法是什么?

**A**: Old8Lang 使用 `//` 表示单行注释,**不支持** `#`。

```old8
// 这是正确的注释
# 这是错误的,会导致语法错误
```

### Q: 为什么使用 `<-` 而不是 `=` 赋值?

**A**: 因为我发现很多人真会认为 = 是 等于而不是赋值，且有些人会认为是把左值赋值给右值。现在看来很难以置信，但是在我设计这门语言那会儿，真有人这么以为并且问我问题。这件事让我意识到：还是把赋值设计成一个更 “直观” 的符合吧！
```old8
a <- 10        // 变量声明和赋值
a:int <- 10    // 带类型标注的赋值
b:const <- 10  // 设置一个常量，因为常量是不变的，所以常量的类型假注也是恒定的，为右值结果
```

### Q: 列表、数组、字典的语法有什么区别?

**A**:
- **列表**: 使用花括号 `{1, 2, 3}` (动态大小)
- **数组**: 使用方括号 `[1, 2, 3]` (固定大小)
- **字典**: 使用花括号带冒号 `{"key": value}`。可以使用 dict() 来新建一个字典。

```old8
list <- {1, 2, 3}             // 列表
array <- [1, 2, 3]            // 数组
dict <- {"name": "Old8"}      // 字典
dict_new <- dict()            // 新建一个空字典
```

### Q: 为什么是 `.ToStr()` 而不是 `.ToString()`?

**A**: Old8Lang 使用简洁的命名约定,所有内置方法名称简短易记:
- `.ToStr()` 而非 `.ToString()`
- `.ToInt()` 而非 `.ToInteger()`

### Q: Old8Lang 支持类继承吗?

**A**: **支持**。Old8Lang 支持继承，同时支持泛型，Minix，多态。

---

## 编译器和解释器

### Q: IL 模式和解释器模式有什么区别?

**A**:

| 特性 | IL 模式 (`-il`) | 解释器模式 (`-f`) |
|------|------------------|------------------|
| 执行速度 | 快 (5-10x) | 慢 |
| 类型要求 | 严格（必须标注） | 宽松（可选） |
| 启动时间 | 中等 | 快 |
| 适用场景 | 生产环境 | 开发调试 |

### Q: IL 模式下为什么必须标注类型?

**A**: IL 模式生成优化的 CIL代码(.Net 中间代码) ,需要在编译时确定类型信息。解决方法:

```old8
// ✅ 显式类型标注
func add(a:int, b:int) -> int {
    return a + b
}

// ✅ 使用默认值推断类型
func greet(name:string, prefix: "Hello") -> string {
    return prefix + ", " + name
}
```

### Q: 如何运行 Old8Lang 代码?

**A**:
```bash
# 解释器模式
dotnet run --project apps/Old8Lang.App -- -f mycode.old8

# IL 模式
dotnet run --project apps/Old8Lang.App -- -il mycode.old8

# 语法测试（不执行）
dotnet run --project apps/Old8Lang.App -- -s mycode.old8

# 虚拟机模式
dotnet run --project apps/Old8Lang.App -- -vm mycode.old8
```

---

## 类型系统

### Q: Old8Lang 是静态类型还是动态类型?

**A**: Old8Lang 是**动态类型**语言,但支持**可选类型标注**:
- 解释器模式: 完全动态,类型标注可选
- IL 模式: 要求函数签名必须有类型

### Q: 类型推断如何工作?

**A**: Old8Lang 使用 TypeScript 风格的渐进式类型推断:

```old8
a <- 10          // 推断为 int
b <- 3.14        // 推断为 double
c <- "hello"     // 推断为 string
d <- {1, 2, 3}   // 推断为 list<int>
```

详细文档: [渐进式类型推断系统](ADVANCED_TOPICS.md#渐进式类型推断系统)

### Q: 如何禁用类型推断?

**A**: 在 C# 代码中设置:
```csharp
Compiler.EnableTypeInference = false;
TypeInferenceConfig.Instance.EnableTypeInference = false;
```

### Q: 支持哪些基本类型?

**A**:
- **数值**: `int`, `double`, `long`, `decimal`
- **文本**: `string`, `char`
- **布尔**: `bool`
- **集合**: `array`, `list`, `dict`, `tuple`
- **特殊**: `void`, `object`, `any`

---

## 错误处理

### Q: Old8Lang 如何处理异常?

**A**: 使用 `try-catch` 语句:

```old8
try {
    riskyOperation()
} catch (e) {
    PrintLine("错误: " + e.ToStr())
}
```

### Q: 如何主动抛出异常?

**A**: 使用 `throw` 语句:

```old8
func validateAge(age:int) -> void {
    if age < 0 {
        throw "年龄不能为负数"
    }
}
```

### Q: 常见语法错误有哪些?

**A**:

1. **使用 `#` 注释**
   ```old8
   # 错误
   // 正确
   ```

2. **使用 `=` 赋值**
   ```old8
   a = 10     // 错误
   a <- 10    // 正确
   ```

3. **把 `.ToStr()` 写成 `.ToString()`**
   ```old8
   num.ToStr()     // 推荐
   num.ToString()  // 兼容别名，结果相同
   ```

4. **IL 模式缺少类型标注**
   ```old8
   func add(a, b) { return a + b }  // 错误
   func add(a:int, b:int) -> int { return a + b }  // 正确
   ```

---

## 性能相关

### Q: Old8Lang 程序运行很慢,如何优化?

**A**: 按以下步骤优化:

1. **使用 IL 模式** (`-il`) 而非解释器模式
2. **添加类型标注** 到所有函数
3. **使用性能监控** 找到热点:
   ```bash
   dotnet run --project apps/Old8Lang.App -- -f code.old8 --perf
   ```
4. **优化算法** 降低时间复杂度
5. **选择合适的数据结构** (数组/列表/字典)

详细参考: [PERFORMANCE_GUIDE.md](PERFORMANCE_GUIDE.md)

### Q: 如何进行性能分析?

**A**: 两条路径：

```bash
# 1. 命令行开关：输出执行时间、内存、GC、变量查找次数、缓存命中率与对象池统计
dotnet run --project apps/Old8Lang.App -- -f mycode.old8 --perf

# 2. 交互式会话里的 profile 命令：按函数聚合的诊断（热点排序）
profile start mycode.old8    # 开始分析
profile status               # 查看状态
profile stop                 # 结束并输出报告
profile clear                # 清除会话
```

### Q: 并发编程时如何提升性能?

**A**:
- 使用 **AtomicInt** 替代 Mutex (计数器场景,快3-5倍)
- 使用 **Channel** 替代共享内存+锁 (避免锁竞争)
- 使用 **ReadWriteLock** (读多写少场景)
- **减小锁粒度** (只锁必要代码)

---

## 并发编程

### Q: Old8Lang 支持哪些并发原语?

**A**: Old8Lang 提供 8 种内置并发原语:
- **Mutex** (互斥锁)
- **Semaphore** (信号量)
- **AtomicInt** (原子整数)
- **Channel** (通道)
- **ReadWriteLock** (读写锁)
- **CountDownLatch** (倒计时门闩)
- **CyclicBarrier** (循环栅栏)
- **CancellationTokenSource** (取消令牌源)

详细文档: [API_REFERENCE.md](API_REFERENCE.md#25-并发原语)

### Q: 如何创建和管理互斥锁?

**A**: 推荐使用 `using` 语句自动管理:

```old8
using mutex <- MutexCreate() {
    MutexLock(mutex)
    // 临界区代码
    MutexUnlock(mutex)
}  // 自动调用 MutexDispose
```

### Q: 什么是 select 语句?

**A**: `select` 语句类似 Go 语言,用于通道多路复用:

```old8
ch1 <- ChannelCreate()
ch2 <- ChannelCreate()

select {
    case ch1 <- 100 -> {
        PrintLine("发送到 ch1")
    }
    case val from ch2 -> {
        PrintLine("从 ch2 接收")
    }
    default -> {
        PrintLine("没有通道就绪")
    }
}
```

### Q: 如何避免资源泄漏?

**A**: 使用 `using` 语句确保自动释放:

```old8
// ✅ 推荐
using ch <- ChannelCreate() {
    // 使用通道
}  // 自动调用 ChannelDispose

// ❌ 不推荐
ch <- ChannelCreate()
// ... 使用
ChannelDispose(ch)  // 可能忘记调用
```

---

## 互操作性

### Q: Old8Lang 如何调用 C# 代码?

**A**: 使用 `extern` 语句按托管程序集导入。

> `native` 关键字已不再存在——早期写法 `native X() -> Y` 现在会报
> `语法错误：表达式 'native' 不能作为独立语句使用`。

```old8
// 导入 System.Math 的静态方法
extern "C#:System" Math {
    func Sqrt(x:double) -> double,
    func Pow(x:double, y:double) -> double
}

root <- Sqrt(16.0)
PrintLine("sqrt(16) = " + root.ToStr())   // 4
```

导入自定义 .NET DLL 用 `dotnetdll:` 前缀：

```old8
extern "dotnetdll:MyLibrary.dll" MyMathClass {
    func Add(a:int, b:int) -> int
}
```

### Q: 如何导入外部库?

**A**: 使用 `import` 语句:

```old8
import "Old8LangLib"    // 导入内置库
import "MyCustomLib"     // 导入自定义库
```

### Q: Old8Lang 支持哪些外部库?

**A**: 官方提供:
- **Old8LangLib**: 数学、文件、正则、CSV、加密、时间、向量、终端
- **Old8Lang.NetLib**: MQTT、高级网络功能
- **Old8Lang.SerializationLib**: 序列化支持
- **Old8Lang.MachineLearningLib**: 机器学习功能

---

## 开发工具

### Q: 有 IDE 支持吗?

**A**: 支持 VS Code,通过 LSP (Language Server Protocol):
- 语法高亮
- 自动补全
- 错误诊断
- 跳转定义

配置方法: [开发工具 · Language Server 与 VSCode 扩展](DEVELOPER_TOOLS.md#language-server-和-vscode-扩展)

### Q: 如何调试 Old8Lang 代码?

**A**: 使用内置调试器:

```bash
dotnet run --project apps/Old8Lang.App -- debug-start mycode.old8
```

详细文档: [开发工具 · 调试器](DEVELOPER_TOOLS.md#调试器)

### Q: 如何运行测试?

**A**:
```bash
# 七个测试项目统一入口（默认档，PR 门禁）
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr

# 单项目诊断
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj

# 单个 .old8 用例
dotnet run --project apps/Old8Lang.App -- -f tests/TestFiles/Backends/Interpreter/<case>.old8
```

### Q: 如何提交 Bug 或功能请求?

**A**: 在 GitHub Issues 中提交,请包含:
- Old8Lang 版本
- 操作系统和 .NET 版本
- 重现步骤
- 预期行为 vs 实际行为
- 最小可重现示例代码

---

## 其他常见问题

### Q: Old8Lang 支持模式匹配吗?

**A**: 支持。详见 [模式匹配](LANGUAGE_FEATURES.md#模式匹配)

```old8
result <- match value {
    case 1 -> "One"
    case 2 -> "Two"
    case 3 -> "Three"
    case _ -> "Other"    // 通配分支写作 `_`
}
PrintLine(result)
```

### Q: Old8Lang 支持生成器(Generator)吗?

**A**: 支持,使用 `yield` 语句:

```old8
// 注意：函数不要命名为 range —— 那会遮蔽内置的范围表达式语法
func numberRange(start:int, end:int) -> object {
    for i in [start~end] {
        yield i
    }
}

for num in numberRange(1, 5) {
    PrintLine(num.ToStr())   // 输出 1, 2, 3, 4, 5
}
```

### Q: 命名参数如何使用?

**A**: 调用函数时可以指定参数名:

```old8
func greet(name:string, age:int) -> void {
    PrintLine(name + " is " + age.ToStr())
}

greet(age: 25, name: "Alice")  // 命名参数,可以乱序
```

详见: [命名参数](LANGUAGE_FEATURES.md#命名参数)

### Q: Old8Lang 支持泛型吗?

**A**: 支持泛型函数、泛型类与泛型类型推断,三种执行模式均支持（泛型类实例化不用 `new`）。详见:
- [泛型类型推断](LANGUAGE_FEATURES.md#泛型类型推断)
- [泛型集合](LANGUAGE_FEATURES.md#泛型集合)

### Q: 如何处理 JSON 数据?

**A**: 使用内置 JSON 函数:

```old8
// 解析 JSON
json <- JsonDeserialize("{\"name\":\"Old8\",\"version\":1}")
PrintLine(json["name"])  // "Old8"

// 序列化为 JSON
data <- {"name": "Old8", "version": 1}
jsonStr <- JsonSerialize(data)
```

### Q: Old8Lang 的文件扩展名是什么?

**A**: `.old8`

### Q: Old8Lang 是开源的吗?

**A**: 是的，Old8Lang 是开源项目。参见 [DEVELOPMENT_WORKFLOW.md](DEVELOPMENT_WORKFLOW.md)

---

## 还有问题?

如果您的问题未在此列出:

1. **查阅文档**:
   - [Old8Lang_Grammar.md](Old8Lang_Grammar.md) - 完整语法参考
   - [API_REFERENCE.md](API_REFERENCE.md) - API 文档
   - [PERFORMANCE_GUIDE.md](PERFORMANCE_GUIDE.md) - 性能优化

2. **查看示例代码**: `tests/TestFiles/` 目录包含大量示例

3. **提交 Issue**: 在 GitHub 上提问

4. **查看变更日志**: [CHANGELOG.md](CHANGELOG.md) 了解最新变化

