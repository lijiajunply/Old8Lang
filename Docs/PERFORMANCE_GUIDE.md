# Old8Lang 性能指南

**最后更新**: 2026-12-24

本文档是 Old8Lang 性能相关的唯一说明，分两部分：

- **第一部分 · 写代码**：怎么选执行模式、怎么写得更快、怎么测量。
- **第二部分 · 运行时内部优化**：解析器与解释器内部做了哪些优化、有哪些监控 API、性能目标。

> 本文档由原先的三份性能文档合并而成（另外两份标题几乎同名，读者无法判断该看哪份），现在只保留这一份。

## 目录

- 第一部分 · 写代码
  - [执行模式性能](#执行模式性能) · [性能分析工具](#性能分析工具) · [IL 模式 vs 解释器模式](#il-模式-vs-解释器模式)
  - [类型系统优化](#类型系统优化) · [内存管理](#内存管理) · [并发优化](#并发优化) · [数据结构选择](#数据结构选择)
  - [常见性能陷阱](#常见性能陷阱) · [基准测试最佳实践](#基准测试最佳实践) · [性能优化检查清单](#性能优化检查清单)
- 第二部分 · 运行时内部优化
  - [解析器优化技术](#解析器优化技术) · [解释器优化技术](#解释器优化技术)
  - [性能监控 API](#性能监控-api) · [性能目标](#性能目标) · [常见问题](#常见问题)

---

## 静态性能提示

不运行脚本也可以查看静态证据能否判断调用目标，以及后端结构限制：

```bash
dotnet run --project apps/Old8Lang.App -- check main.old8 --target il --explain-performance
dotnet run --project apps/Old8Lang.App -- check main.old8 --target vm --explain-performance
```

提示附在 `check` 原有诊断之后，并逐个文件给出覆盖范围；原因编号（`IL01`/`IL02`/`VM01`/`VM02`/`U01`）与输出格式见 [CLI_GUIDE §3.1](CLI_GUIDE.md#31-无执行语义检查与检查级别)。静态提示只说明缺少什么证据或哪种结构被后端排除，不承诺已经编译、直接调用或提升性能；解释器分阶段测量见本文档的基准测试章节。

## 执行模式性能

Old8Lang 支持三种执行模式，每种模式有不同的性能特征。选择合适的执行模式对应用性能至关重要。

### 三种模式性能对比

性能取决于脚本、类型信息、动态桥接和输入规模。先区分进程启动、解析/编译、热执行与产物加载，再选择模式；不能用热循环倍数推导短脚本端到端耗时。

| 指标 | 解释模式 (`-f`) | IL 模式 (`-il`) | VM 模式 (`-vm`) |
|------|------|------|------|
| 执行准备 | 解析 AST | 解析并生成 IL，由 CLR JIT 编译 | 解析并编译字节码 |
| 热执行成本 | AST 分派与运行时值包装 | 静态路径可直调；动态路径仍有分派、装箱 | 字节码分派、类型化栈与槽位、调用帧复用 |
| 分配 | 需按实际脚本测量 | 静态算术低；动态集合、逃逸闭包仍有分配 | 算术/调用低；集合和对象创建仍有必要分配 |
| 异常 | AST 异常展开 | CLR 异常与栈展开 | 帧内异常表处理；成本模型不同 |
| 分发 | 源码 | 持久化 DLL；集合泛型 TypeRef 仍有已知缺口 | 序列化字节码；支持范围见 MODE_SUPPORT |

### 性能选择指南

#### 何时使用解释模式

**优势**:
- 省去后端编译，适合开发与短脚本；端到端耗时仍需实测
- 无编译开销，适合频繁修改的开发场景
- 支持完整的动态特性（泛型、运算符重载）

**劣势**:
- 运行时性能较低
- 循环和递归密集型任务较慢

**推荐场景**:
```bash
# 自动化脚本（运行时间 < 10秒）
dotnet run --project apps/Old8Lang.App -- -f scripts/deploy.old8

# 快速原型验证
dotnet run --project apps/Old8Lang.App -- -f prototypes/algorithm_test.old8

# 开发调试
dotnet run --project apps/Old8Lang.App -- -f src/main.old8 -d
```

#### 何时使用 IL 模式

**优势**:
- 类型信息充分时可减少动态分派，适合计算密集型脚本
- JIT 优化，热点代码自动优化
- 静态类型检查，减少运行时错误

**劣势**:
- 启动时间长（需要编译）
- 缺少类型注解时走动态分派，性能收益下降
- 不支持某些动态特性

**推荐场景**:
```bash
# 长时间运行的服务
dotnet run --project apps/Old8Lang.App -- -il services/api_server.old8

# 计算密集型任务
dotnet run --project apps/Old8Lang.App -- -il algorithms/matrix_multiply.old8

# 生产环境部署
dotnet run --project apps/Old8Lang.App -- -il production/app.old8
```

#### 何时使用 VM 模式 ⚠️ 实验性

**优势**:
- 平衡启动速度和运行性能
- 支持字节码序列化和跨平台分发
- 内置性能分析器，便于优化
- 支持范围以 [模式支持矩阵](MODE_SUPPORT.md) 为准

**劣势**:
- 动态调用、集合及异常的成本不同，需按负载测量
- 实验性功能，可能不稳定

**推荐场景**:
```bash
# 跨平台分发：编译为字节码，再分发执行
dotnet run --project apps/Old8Lang.App -- -compile app.old8 app.o8c
dotnet run --project apps/Old8Lang.App -- -execute app.o8c

# 调试输出
dotnet run --project apps/Old8Lang.App -- -vm app.old8 --debug
```

### 第二轮性能证据（2026-12-05 Release）

环境为 Apple M4 / .NET 10。以下均为**同后端、相同测量口径的前后对照**，各阶段的基线不同，不能跨行合并为一个版本的横向倍数。原始样本、版本身份、BDN 与限制见 `Reports/` 与 `BenchmarkDotNet.Artifacts/` 的性能基线。

| 场景与阶段 | 前 → 后热执行 ms | 前 → 后执行分配 B |
|------|------:|------:|
| VM 50k 算术循环（§10） | 4.5200 → 2.6464 | 480 → 480 |
| VM 30k 八参调用（§10） | 9.5534 → 6.5485 | 992 → 992 |
| VM 10k List（§10） | 3.1817 → 1.2070 | 1,285,008 → 404,616 |
| VM 5k 对象聚合（§10） | 15.092 → 9.218 | 1,301,256 → 860,864 |
| IL 50k 捕获委托调用（§11） | 1.1311 → 0.4448 | 4,802,824 → 2,824 |
| IL 10k 闭包创建调用（§11） | 3.3802 → 1.6686 | 5,444,968 → 1,922,576 |
| IL 10k List（§13） | 0.4402 → 0.1753 | 1,865,032 → 745,032 |
| IL 5k 过滤累加（§13） | 0.3366 → 0.1995 | 1,593,912 → 1,087,152 |

IL List 的 BDN 三 launch 确认时间与分配收益；对象聚合时间波动超过收益，不能声称稳定加速。动态集合仍保留混合类型与别名，C# `List<int>` 只适合作为原生表示参照；表示匹配对照使用 `List<object?>`。内存 IL 的收益不自动适用于持久化 DLL。

优化后 VM/Runtime 的 30 分钟 soak 见报告 §12：强制 GC 存活量前后半段中位数 1.23 → 1.24 MB，终态 1.16 MB，资源计数归零。累计分配、自然堆、工作集和强制 GC 存活量含义不同；低分配不能替代长期引用保留验证。最后 Compiler 捕获赋值补丁由内存/ALC/子进程回归验证，未声称跑过该次长期负载。

JSON 全量校验与热计时分离，热测消费每条输出；批次 P95/P99 是整批时长分位数，只有带时间戳的独立探针才报告单消息延迟。CLI 使用预构建产物计时，OS 文件缓存可能为热；诊断复跑见 change 下 `diagnostics/run.py`。

### VM 函数编译的开销与收益（2026-12-24 Release）

VM 默认在函数首次进入时把字节码编译成委托，编译结果挂在字节码对象上，同一进程内再次创建 VM 可以复用。以下在 Apple M4、.NET 10 上测得，采样后源码仍有小幅修改，只用于判断量级。

| 情形 | 编译 | 只执行字节码 |
|---|---:|---:|
| 10 次整数循环，新字节码首次执行 | 约 5.8 ms | 约 0.004 ms |
| 5 万次整数循环，重复执行 | 约 0.12 ms | 约 0.97 ms |
| 约 96 万次循环，只调用一次，`.o8c` 整个进程 | 约 102 ms | 约 149 ms |
| 10 次整数循环，`.o8c` 整个进程 | 约 100 ms | 约 76 ms |

- 编译一个小函数约 5 ms。只运行一次的短脚本，执行阶段的时间几乎都花在编译上。
- 长期运行的宿主应复用同一个字节码对象，不要每次重新反序列化，否则每次都要重新编译。
- 含 `try`、规约、默认参数、可变参数、泛型映射的函数，以及异步函数和生成器不参与编译，始终执行字节码。热循环尽量放在普通函数里。
- 同一调用点出现的接收者类型超过四种时，多出的类型走完整分派，耗时约为四种以内的十倍以上。
- 挂载调试器或分析器后，VM 改为执行字节码。启动线程或异步任务、给任务登记 `Then` 等回调后也是如此，且该 VM 不再恢复。这时测得的耗时不代表正常运行。

内部另有先执行字节码、变热后再编译的自适应策略，默认未启用：它让单次长循环和每次新建 VM 的负载明显变慢。数据与判定见 2026-12-22 分层 JIT 验证记录（归档文档已移除）。

### IL 强类型特化（2026-12-24 Release）

IL 模式会把注解完整的代码编译成原生类型的调用和字段访问。下表是提交 `aeaf559de` 在 macOS Arm64 / .NET 10 上三次稳态测量的范围。“关闭特化”是同一次运行中的动态形态，C# 对照同样检查整数溢出。

| 场景 | IL ms | IL / C# | 关闭特化 ms | IL 分配 B | 关闭特化分配 B |
|------|------:|------:|------:|------:|------:|
| 50k 算术循环 | 0.062～0.077 | 1.04～1.24 | 0.203～0.226 | 2,000 | 1,800 |
| 30k 八参调用 | 0.034 | 1.01～1.02 | 16.17～16.21 | 2,000 | 26,161,800 |
| 20k 对象方法调用 | 0.015 | 0.51～0.60 | 4.68～4.81 | 2,096 | 5,442,544 |
| 10k 对象创建 | 0.035～0.037 | 1.15～1.18 | 6.37～6.48 | 402,064 | 11,121,864 |
| 10k 多态调用 | 0.013 | 1.53～1.55 | 5.81～5.86 | 2,144 | 11,763,160 |
| 10k List（对照为 `List<object?>`） | 0.070～0.082 | 1.07～1.14 | 1.64～1.92 | 504,456 | 2,184,256 |

要用上特化：

- 给形参、局部变量和字段写全标量或类类型注解。
- 标量字段的初值写成同类型字面量，如 `x:int <- 0`。无初值，或初值是表达式、函数调用的 `int` 字段仍是动态存储。
- 热路径避开不特化的写法：异步函数、生成器、泛型、装饰器、规约、多重载函数，以及含混入或 `invariant` 的类、`record` 和 `union`。它们仍可运行，但走动态分派。
- 循环中不要反复读写 `double` 字段。它仍是动态存储，2 万次读取累加约 2.2 ms，`int` 字段约 0.01 ms。先读到 `double` 局部变量，算完再写回。

复跑：`dotnet run -c Release --project Old8Lang.Benchmarks -- --il-steady [场景名]`。

#### 复跑命令

```bash
# 先构建 Release 产物
dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj --configuration Release

# 三端 + C# 全量分层基线报告（支持 --filter / --warmup / --rounds / --out）
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --warmup 5 --rounds 7

# BenchmarkDotNet 独立进程三端对照（支持透传 BDN 参数如 --filter）
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode --filter "*Object*"

# 阶段 5 专项：真实负载 / 并发扩展 / 冷启动摊销 / 长时内存曲线
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --phase5-suite --soak --minutes 30

# VM 函数编译策略：首次 / 同 VM 重复 / 跨 VM 复用（策略 off、eager、observe、adaptive、tier2）
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --vm-tiering --policies eager,off,adaptive --processes 5
```

### 性能优化建议

#### 1. 根据场景选择模式

```bash
# 开发阶段：使用解释模式
dotnet run --project apps/Old8Lang.App -- -f src/app.old8

# 性能测试：使用 IL 模式
dotnet run --project apps/Old8Lang.App -- -il src/app.old8

# 生产部署：使用 IL 模式
dotnet run --project apps/Old8Lang.App -- -il production/app.old8

# 跨平台分发：使用 VM 模式
dotnet run --project apps/Old8Lang.App -- -compile src/app.old8 app.o8c
```

#### 2. 混合使用模式

对于复杂应用，可以混合使用不同模式：
- 主程序使用 IL 模式（高性能）
- 配置脚本使用解释模式（灵活性）
- 插件系统使用 VM 模式（隔离和安全）

#### 3. 性能分析

**三种模式都有性能分析入口**：解释模式用 `-f --perf`（`--perf-detailed` 提供函数级数据），
或交互式 `profile start` 会话；IL 模式用 `-il --perf`（由 `IlFunctionProfiler` 给出函数耗时与分配排行）；
虚拟机模式用 `-vm --profile` 或 `-vm --perf`（由 `VMProfiler` 生成函数级报告，`--perf-output` 可落盘）。
虚拟机侧的整体性能评估走基准测试套件：

```bash
# VM Quick（PR 场景快速回归）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-quick

# VM Nightly（全量回归，出现性能 FAIL 时退出码为 1）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-nightly
```

针对**函数级热点**的分析用交互式会话里的 `profile start` 命令（作用于解释模式）。
定位到热点后按情况改用 IL 模式运行。

---

## 性能分析工具

### 内置性能分析器

Old8Lang 提供内置的性能分析器（Profiler）用于识别性能瓶颈。

**启用方法**（`-f` 的性能参数必须写在**文件名之后**）：

```bash
# 基础监控
dotnet run --project apps/Old8Lang.App -- -f mycode.old8 --perf

# 详细监控（包含函数级指标）
dotnet run --project apps/Old8Lang.App -- -f mycode.old8 --perf-detailed

# 报告写入文件（支持 .txt / .json / .csv）
dotnet run --project apps/Old8Lang.App -- -f mycode.old8 --perf --perf-output report.json
```

**实测输出**（对一个 500 行脚本运行 `--perf`）：

```
=== Old8Lang 性能报告 ===
开始时间: 2026-10-09 21:03:12
结束时间: 2026-10-09 21:03:12

--- 执行统计 ---
执行时间:       149 ms
内存使用:       1115.77 KB
GC 回收次数:    0

--- 运行时统计 ---
函数调用次数:   0
变量查找次数:   746
循环迭代次数:   0
对象分配次数:   0
缓存命中率:     66.5%

--- 对象池统计 ---
  BoolPool: 分配=250, 归还=0, 活跃=250
  IntPool: 分配=498, 归还=0, 活跃=498
  ...
```

对象池那一节给出各类值的分配/归还/活跃计数，可直接看出池化是否生效。

> 需要**按函数聚合**的分析（调用次数、总时间、平均时间、热点排序）用交互式会话里的
> `profile start <文件>` 系列命令，见 [开发工具 · 性能分析工具](DEVELOPER_TOOLS.md#性能分析工具)。

### BenchmarkDotNet 基准测试

对于精确的性能测试,使用 BenchmarkDotNet 项目:

```bash
dotnet run --project Old8Lang.Benchmarks --configuration Release

# VM 基线（基础场景）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm

# VM Quick（PR 快速回归）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-quick

# VM Nightly（全量回归，遇到 FAIL 返回非零退出码）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-nightly

# VM 扩展（手动排障/趋势分析）
dotnet run --project Old8Lang.Benchmarks --configuration Release -- --vm-report-extended
```

---

## IL 模式 vs 解释器模式

### 性能对比

| 模式 | 执行速度 | 启动时间 | 内存使用 | 适用场景 |
|------|---------|----------|---------|---------|
| IL 模式 (`-il`) | 静态路径减少分派 | 包含后端编译，需实测 | 按脚本实测 | 生产环境、长时间运行 |
| 解释器模式 (`-f`) | AST 分派 | 无后端编译 | 按脚本实测 | 开发调试、脚本执行 |

### 选择建议

**使用 IL 模式**:
- 生产环境部署
- CPU 密集型计算（循环、数学运算）
- 长时间运行的服务
- 性能敏感的应用

**使用解释器模式**:
- 快速原型开发
- 脚本工具
- 短期任务
- 调试阶段

### 示例性能差异

```old8lang
// 计算斐波那契数列（递归版本）
func fib(n:int):int {
    if n <= 1 {
        return n
    }
    return fib(n-1) + fib(n-2)
}

result <- fib(35)
```

递归示例的耗时取决于输入规模与后端调用路径。本文未对该片段保留当前版本的成对实测，不提供固定倍数。

---

## 类型系统优化

### 显式类型标注

虽然 Old8Lang 支持类型推断,但显式类型标注可以提升性能。

**慢**（类型推断）:
```old8lang
func calculate(a, b) {
    return a * b + a / b
}
```

**快**（显式类型）:
```old8lang
func calculate(a:double, b:double):double {
    return a * b + a / b
}
```

**原因**: 显式类型避免运行时类型检查和装箱/拆箱操作。

### IL 模式的类型要求

IL 模式要求所有函数参数和返回值必须有类型标注:

```old8lang
// ✅ 正确 - 完整类型标注
func add(a:int, b:int):int {
    return a + b
}

// ✅ 正确 - 使用默认值推断类型
func greet(name:string, prefix <- "Hello"):string {
    return prefix + ", " + name
}

// ❌ 错误 - IL 模式缺少类型
func multiply(x, y) {
    return x * y
}
```

### 避免不必要的类型转换

**慢**（频繁转换）:
```old8lang
total:int <- 0
for i in [0~1000] {
    value:double <- ToDouble(i)
    total <- total + ToInt(value * 2.5)
}
```

**快**（直接使用合适类型）:
```old8lang
total:double <- 0.0
for i in [0~1000] {
    total <- total + (i * 2.5)
}
```

---

## 内存管理

### 使用局部变量而非全局变量

**慢**（全局变量）:
```old8lang
globalCounter <- 0

func increment():void {
    globalCounter <- globalCounter + 1  // 全局变量访问较慢
}
```

**快**（局部变量）:
```old8lang
func processData():void {
    counter <- 0  // 局部变量访问快
    for i in [0~1000] {
        counter <- counter + 1
    }
}
```

### 避免不必要的对象创建

**慢**（频繁创建对象）:
```old8lang
for i in [0~10000] {
    temp <- {i, i*2, i*3}  // 每次循环创建新列表
    process(temp)
}
```

**快**（复用对象）:
```old8lang
temp <- {0, 0, 0}
for i in [0~10000] {
    temp[0] <- i
    temp[1] <- i * 2
    temp[2] <- i * 3
    process(temp)
}
```

### 使用 using 语句管理资源

**不推荐**（手动管理）:
```old8lang
mutex <- MutexCreate()
MutexLock(mutex)
// ... 使用
MutexUnlock(mutex)
MutexDispose(mutex)  // 容易忘记
```

**推荐**（自动管理）:
```old8lang
using mutex <- MutexCreate() {
    MutexLock(mutex)
    // ... 使用
    MutexUnlock(mutex)
}  // 自动释放,防止资源泄漏
```

---

## 并发优化

### 选择合适的并发原语

| 场景 | 推荐并发原语 | 理由 |
|------|-------------|------|
| 保护临界区 | Mutex | 简单直接 |
| 限制并发数 | Semaphore | 控制资源访问数量 |
| 线程间计数器 | AtomicInt | 无锁操作,性能最优 |
| 线程间通信 | Channel | 类型安全,避免共享状态 |
| 读多写少 | ReadWriteLock | 允许多读者并发 |
| 等待多个任务完成 | CountDownLatch | 一次性同步 |
| 多线程同步点 | CyclicBarrier | 可重用屏障 |

### AtomicInt vs Mutex

**慢**（使用 Mutex）:
```old8lang
using mutex <- MutexCreate() {
    counter <- 0
    for i in [0~10000] {
        MutexLock(mutex)
        counter <- counter + 1
        MutexUnlock(mutex)
    }
}
```

**使用原子整数**（适合单个整数的原子更新，收益需实测）:
```old8lang
using counter <- AtomicIntCreate(0) {
    for i in [0~10000] {
        AtomicIntIncrement(counter)  // 无锁操作
    }
}
```

### 避免过度锁定

**慢**（锁的粒度太大）:
```old8lang
using mutex <- MutexCreate() {
    MutexLock(mutex)
    data1 <- processData1()  // 长时间计算
    data2 <- processData2()  // 长时间计算
    sharedResource <- data1 + data2
    MutexUnlock(mutex)
}
```

**快**（减小锁的粒度）:
```old8lang
using mutex <- MutexCreate() {
    data1 <- processData1()  // 在锁外计算
    data2 <- processData2()  // 在锁外计算

    MutexLock(mutex)
    sharedResource <- data1 + data2  // 只锁定必要部分
    MutexUnlock(mutex)
}
```

### 使用 Channel 避免锁竞争

**传统方式**（共享内存 + 锁）:
```old8lang
using mutex <- MutexCreate() {
    sharedQueue <- {}

    async func producer():void {
        for i in [0~100] {
            MutexLock(mutex)
            sharedQueue.Add(i)
            MutexUnlock(mutex)
        }
    }
}
```

**推荐方式**（通道通信）:
```old8lang
using ch <- ChannelCreateBounded(10) {
    async func producer():void {
        for i in [0~100] {
            ChannelSend(ch, i)  // 无需显式锁
        }
    }

    async func consumer():void {
        while true {
            val <- ChannelTryReceive(ch, 100)
            if val == null { break }
            process(val)
        }
    }
}
```

---

## 数据结构选择

### 数组 vs 列表 vs 字典

| 数据结构 | 访问速度 | 插入/删除 | 内存占用 | 适用场景 |
|---------|---------|----------|---------|---------|
| 数组 `[1,2,3]` | O(1) | O(n) | 低 | 固定大小,频繁随机访问 |
| 列表 `{1,2,3}` | O(1) | O(1) 尾部, O(n) 中间 | 中等 | 动态大小,尾部操作 |
| 字典 `{"key":value}` | O(1) | O(1) | 高 | 键值对查找 |

### 示例优化

**慢**（频繁搜索列表）:
```old8lang
users <- {"Alice", "Bob", "Charlie", "Dave", "Eve"}

for i in [0~1000] {
    if users.Contains("Charlie") {  // O(n) 查找
        // ...
    }
}
```

**使用字典索引**（避免重复线性查找，收益取决于数据规模）:
```old8lang
users <- {"Alice": true, "Bob": true, "Charlie": true, "Dave": true, "Eve": true}

for i in [0~1000] {
    if users["Charlie"] != null {  // O(1) 查找
        // ...
    }
}
```

### 预分配容量

**慢**（动态扩容）:
```old8lang
result <- {}
for i in [0~10000] {
    result.Add(i)  // 多次内存重新分配
}
```

**快**（预分配）（假设有预分配函数）:
```old8lang
result <- {}
// 注：Old8Lang 当前不支持预分配,但这是一般优化原则
for i in [0~10000] {
    result.Add(i)
}
```

---

## 常见性能陷阱

### 1. 字符串拼接

**慢**（循环中拼接字符串）:
```old8lang
result <- ""
for i in [0~1000] {
    result <- result + i.ToStr() + ","  // 每次创建新字符串 O(n²)
}
```

**快**（使用列表再合并）:
```old8lang
parts <- {}
for i in [0~1000] {
    parts.Add(i.ToStr())
}
// 假设有 Join 函数
result <- Join(parts, ",")
```

### 2. 嵌套循环

**慢**（O(n²) 算法）:
```old8lang
for i in [0~n] {
    for j in [0~n] {
        if data[i] == data[j] {
            // ...
        }
    }
}
```

**快**（使用字典 O(n) 算法）:
```old8lang
seen <- {}
for i in [0~n] {
    if seen[data[i]] != null {
        // 已存在
    } else {
        seen[data[i]] <- true
    }
}
```

### 3. 递归调用

**慢**（深度递归）:
```old8lang
func factorial(n:int):int {
    if n <= 1 {
        return 1
    }
    return n * factorial(n - 1)  // 深度递归,栈溢出风险
}
```

**快**（迭代版本）:
```old8lang
func factorial(n:int):int {
    result <- 1
    for i in [1~n+1] {
        result <- result * i
    }
    return result
}
```

### 4. 不必要的函数调用

**慢**（重复计算）:
```old8lang
for i in [0~data.Count()] {  // 每次循环都调用 Count()
    process(data[i])
}
```

**快**（缓存结果）:
```old8lang
len <- data.Count()
for i in [0~len] {
    process(data[i])
}
```

---

## 基准测试最佳实践

### 使用 BenchmarkDotNet

Old8Lang 项目包含基准测试项目:

```bash
cd Old8Lang.Benchmarks
dotnet run -c Release
```

### 编写基准测试

在 `Old8Lang.Benchmarks` 项目中添加测试:

```csharp
using BenchmarkDotNet.Attributes;

public class MyBenchmark
{
    [Benchmark]
    public void TestMethod()
    {
        // 测试代码
    }
}
```

### 测试注意事项

1. **使用 Release 模式**: 始终用 `-c Release` 编译
2. **预热**: 多次运行避免冷启动影响
3. **隔离测试**: 关闭其他程序减少干扰
4. **多次测量**: 取平均值,关注标准差
5. **对比基线**: 与优化前版本对比

### 性能测试示例

> Old8Lang 目前没有取当前时间的全局函数（`GetCurrentTimeMs` 之类的写法并不存在），
> 因此脚本内计时需要靠外部工具或内置的性能监控。命令行最快的做法是 `--perf`：

```bash
# 跑完直接输出执行时间、内存、GC、变量查找次数、缓存命中率与对象池统计
dotnet run --project apps/Old8Lang.App -- -f test_performance.old8 --perf

# 需要函数级指标时
dotnet run --project apps/Old8Lang.App -- -f test_performance.old8 --perf-detailed

# 报告存成文件（支持 .txt / .json / .csv）
dotnet run --project apps/Old8Lang.App -- -f test_performance.old8 --perf --perf-output report.json
```

`--perf` 系列参数必须写在**文件名之后**。

---

# 第二部分 · 运行时内部优化

这一部分讲 Old8Lang 自己做了哪些优化：对使用者不可见，但解释了「为什么这样写更快」，
并在需要定位性能问题时给出可用的监控 API。

## 解析器优化技术

### 零拷贝 (Zero-Copy)

**原理**：用 `Span<T>` / `ReadOnlySpan<char>` 直接在原字符串上切片，避免 `StringBuilder` 与 `Substring` 的对象分配。

**实现位置**：`Old8Lang.Core/LangParser/LangToken.cs`

```csharp
// 优化前：逐字符 Append 再 ToString
var sb = new StringBuilder();
for (int i = startIndex; i <= endIndex; i++) sb.Append(code[i]);
var numberStr = sb.ToString();

// 优化后：零拷贝切片
var numberSpan = code.AsSpan(startIndex, endIndex - startIndex + 1);
var numberStr = new string(numberSpan);
```

**适用场景**：数字、字符串字面量、标识符、文件头指令的解析。

### 内存池化 (Memory Pooling)

**实现位置**：`Old8Lang.Core/LangParser/Optimization/CharBufferPool.cs`、`TokenListPool.cs`

```csharp
// 字符缓冲区：Dispose 时自动归还
using var buffer = CharBufferPool.Rent(256);
var bufferSpan = buffer.Span;

// 临时 Token 列表：需显式归还
var list = TokenListPool.Rent();
try
{
    list.Add(token1);
    list.Add(token2);
}
finally
{
    TokenListPool.Return(list);
}
```

**注意**：对象池只适合短期临时对象，不要长期持有；按实际需要租用合适容量。

### 字符串缓存 (String Caching)

**实现位置**：`Old8Lang.Core/LangParser/Optimization/StringCache.cs`

用 `ConcurrentDictionary` 缓存**长度 ≤ 64** 的字符串，默认上限 10000 条，缓存满时拒绝新条目。

```csharp
var cache = new StringCache(maxCacheSize: 10000);
var cachedStr = cache.GetOrAdd("identifier".AsSpan());

var stats = cache.GetStatistics();
Console.WriteLine($"命中率: {stats.HitRate:P2}");
```

适用场景：标识符、关键字、常用字符串字面量。

### 算法优化：文档注释合并的 O(n²) → O(n)

**实现位置**：`Old8Lang.Core/LangParser/LangToken.cs:818-879`

```csharp
// 优化前：每次 InsertRange(0, group) 都要移动全部已有元素
foreach (var group in docCommentGroups) relevantDocs.InsertRange(0, group);

// 优化后：先追加，最后反转一次
foreach (var group in docCommentGroups) relevantDocs.AddRange(group);
relevantDocs.Reverse();
```

这是当年收益最大的一处改动，大文件解析时间的绝大部分来自这里。

### 递归深度保护

**实现位置**：`Old8Lang.Core/LangParser/Core/ParserContext.cs`、`Old8Lang.Syntax/LangParser/Parsers/ExpressionParser.cs`

```csharp
Context.EnterRecursion();
try
{
    // 递归解析逻辑
}
finally
{
    Context.ExitRecursion();
}
```

**默认上限 500 层**，超过时报「表达式嵌套过深，超过最大限制（500层）」。对正常代码无开销。

### 预计算：SourceLines 提前切分

**实现位置**：`Old8Lang.Core/LangParser/Core/ParserContext.cs`

```csharp
// 优化前：延迟初始化，报错路径上可能重复切分
public string[] SourceLines => _sourceLines ??= SourceCode.Split('\n');

// 优化后：构造时切分一次
public ParserContext(string sourceCode, ...)
{
    if (!string.IsNullOrEmpty(sourceCode))
    {
        SourceLines = sourceCode.Split('\n');
    }
}
```

## 解释器优化技术

### 对象池

解释器对高频值类型做了池化：`BoolLangValue`、`IntLangValue`、`DoubleLangValue`、
`StringLangValue`、`CharLangValue`、`ControlFlowState`。

```csharp
var intVal = IntLangValue.Create(42);  // 自动从池获取
intVal.ReturnToPool();                  // 不再需要时归还
```

`VoidLangValue.Instance` 是无状态单例，避免频繁分配。
池的实时分配/归还/活跃计数可以直接看 `--perf` 报告末尾的「对象池统计」。

### 作用域缓存

`VariateManager` 用 `ThreadLocal<Stack<Dictionary<string, LangValueType>>>` 缓存作用域字典，
进入/退出作用域时复用字典对象，减少 GC 压力。

### 函数调用缓存

`FunctionCallExpression` 缓存已解析的函数引用，避免每次调用重复查找：

```csharp
if (!TryGetCachedFunction(manager, out var func))
{
    func = LookupFunction(manager);
    CacheFunctionReference(func);
}
```

### 变量查找优化

`VariateManager` 用多级缓存加速变量查找：`_lookupCache`（变量名 → 作用域索引）与
`_globalVariableCache`（全局变量快速访问）。

### 递归深度控制

解释器限制 **200 层**递归（`MaxRecursionDepth = 200`），超过抛 `RecursionError`。
注意这与解析器的 500 层是两回事：一个是表达式嵌套深度，一个是函数调用深度。

## 性能监控 API

### 解释器：PerformanceMonitor

命令行方式见上文的[性能分析工具](#性能分析工具)。以下是编程方式：

> `PerformanceMonitor`、`PerformanceReporter`、`PerformanceMonitorConfig` 位于 `Old8Lang.Profiler` 命名空间。

```csharp
var monitor = new PerformanceMonitor();
monitor.StartMonitoring(PerformanceMonitorConfig.Detailed);

var interpreter = new LangInterpreter(monitor);
var ast = interpreter.Build(code);
ast.Run(interpreter.Manager);

monitor.StopMonitoring();
var metrics = monitor.GetMetrics();

var reporter = new PerformanceReporter();
Console.WriteLine(reporter.GenerateTextReport(metrics));
```

| 指标 | 说明 |
|------|------|
| `ExecutionTimeMs` | 总执行时间（毫秒） |
| `MemoryUsageBytes` | 内存使用增量（字节） |
| `FunctionCallCount` | 函数调用总次数 |
| `VariableLookupCount` | 变量查找总次数 |
| `LoopIterationCount` | 循环迭代总次数 |
| `CacheHitRate` | 变量查找缓存命中率（0-1） |
| `GCCollectionCount` | GC 回收次数 |

### 解析器：ParserPerformanceMetrics

**实现位置**：`Old8Lang.Core/LangParser/Optimization/ParserPerformanceMetrics.cs`

```csharp
var (metrics, stopwatch, memoryBefore, gc0Before, gc1Before, gc2Before) =
    ParserPerformanceMetrics.BeginCollection(sourceCode.Length);

var tokens = LangTokenizer.Tokenize(sourceCode);

ParserPerformanceMetrics.EndCollection(
    metrics, stopwatch, memoryBefore, gc0Before, gc1Before, gc2Before, tokens.Count);

Console.WriteLine(metrics.ToString());
```

| 指标 | 说明 |
|------|------|
| TokenizationTimeMs / ParsingTimeMs / TotalTimeMs | 词法、语法、总耗时 |
| TokenCount / SourceCodeLength | Token 数、源码字符数 |
| MemoryAllocatedBytes / PeakMemoryUsageBytes | 内存分配量与峰值 |
| GCGen0Collections / GCGen1Collections / GCGen2Collections | 各级 GC 次数 |
| TokensPerSecond / CharsPerSecond | 吞吐量 |

### 解析器：两个快捷入口

```csharp
// 生产环境：集成全部优化，无额外开销
var tokens = LangTokenizer.TokenizeOptimized(code);

// 性能测试：附带指标（有轻微开销，会强制 GC 收集）
var (tokens2, metrics2) = LangTokenizer.TokenizeWithMetrics(code);
```

## 性能目标

**解析器**（`Old8Lang.Benchmarks` 的 `PerformanceValidator` 断言）：

| 场景 | 目标 |
|------|------|
| 小型脚本（500 行） | < 100 ms |
| 中型项目（3000 行） | < 500 ms |
| 大型脚本（5000 行） | < 800 ms |
| StringCache 命中率 | > 50% |

**运行时回归门禁**：默认 xUnit 包含 `PerformanceSmoke`，覆盖 VM 算术、调用、闭包、对象和集合，以及 IL 闭包、集合和强类型特化的六个核心场景。分配上限一般取稳定值的 5～10 倍；IL 用例在 5 倍仍高于动态形态时取约 3 倍，使退回动态分派时超出预算。算术循环例外：它的动态形态也几乎不分配，预算发现不了退回，只能发现新增的逐次装箱。阈值见各用例，IL 强类型特化的基线见 [任务记录](../archive/2026-12-23-IL强类型特化达到原生性能/task.md#p5-状态)。性能档单独运行，不与默认测试争用 CPU。长期验收使用预热后的多点 Forced Live 曲线及资源计数，不用“5 分钟内存增长百分比”替代。

> **关于「优化前后」的对比数字**：旧版本给过一组优化后快照（500/3000/5000 行 → 126/32/30 ms），
> 那是 2026-02 在特定测量口径下的结果。2026-10-09 用 `-s` 冷启动口径复测约为 41/53/64 ms，
> 两者差异很大、无法互相印证。**具体数字请以本机 `Old8Lang.Benchmarks` 现场测量为准**，
> 本文不再照抄历史快照。

## 常见问题

### Q1: 为什么小型脚本的性能没有明显提升？

小型脚本的耗时主要被固定开销占据：JIT 编译（首次运行）、系统负载、冷启动效应。
建议多次运行取平均，或用 BenchmarkDotNet 精确测量，并关注中大型文件的收益。

### Q2: 如何选择合适的缓存大小？

`StringCache` 的默认 10000 条适用于大多数场景。调整依据是代码中唯一标识符的数量、
可用内存与命中率要求；建议监控命中率（目标 > 50%）后再调整。

### Q3: 对象池何时归还资源？

`CharBufferPool` 在 `Dispose` 时自动归还（用 `using` 模式）；
`TokenListPool` 需要显式调用 `Return()`。优先用 `using`，或在 `finally` 中归还，
不要让池化对象长期挂在你手里。

### Q4: 如何处理递归深度限制？

解析器的 500 层对正常代码足够。触限时先检查代码是否有过深嵌套，用中间变量拆解表达式。
**不建议调高上限**——那只会把「清晰的报错」换成「栈溢出」。

### Q5: 性能优化是否影响向后兼容性？

不影响。这些都是内部实现，公开 API 与语言行为均未改变，既有代码无需修改。

---

## 性能优化检查清单

在优化性能时,按照以下顺序检查:

- [ ] **1. 使用 IL 模式** (`-il`) 而非解释器模式
- [ ] **2. 添加类型标注** 到所有函数参数和返回值
- [ ] **3. 性能分析** 用 `--perf` / `--perf-detailed`（或交互式的 `profile start` 命令）找到热点
- [ ] **4. 算法优化** 降低时间复杂度 (O(n²) → O(n))
- [ ] **5. 数据结构** 选择合适的数据结构(数组/列表/字典)
- [ ] **6. 避免内存分配** 复用对象,减少创建销毁
- [ ] **7. 并发优化** 使用 AtomicInt 替代 Mutex(计数器场景)
- [ ] **8. 减小锁粒度** 只锁定必要的代码段
- [ ] **9. 缓存计算结果** 避免重复计算
- [ ] **10. 使用 using 语句** 防止资源泄漏

---

## 总结

性能优化的黄金法则:

1. **先测量,再优化** - 使用性能分析工具找到瓶颈
2. **优先优化热点** - 80% 的时间花在 20% 的代码上
3. **算法 > 优化技巧** - 降低时间复杂度比微优化更重要
4. **可读性优先** - 不要为了微小的性能牺牲代码可读性
5. **持续测试** - 优化后必须验证性能提升

更多信息:
- [开发工具 · 性能分析工具](DEVELOPER_TOOLS.md#性能分析工具) - 性能分析器详细文档
- [开发工具 · 调试器](DEVELOPER_TOOLS.md#调试器) - 调试工具使用
- [CLI 指南 · 性能监控和基准测试](CLI_GUIDE.md#性能监控和基准测试) - `--perf` 参数与基准测试命令
- [模式支持矩阵](MODE_SUPPORT.md) - 三种执行模式的实测支持情况
- [API_REFERENCE.md](API_REFERENCE.md) - 标准库 API 参考
- [架构文档 · 性能优化架构](ARCHITECTURE.md#14-性能优化架构) - 优化在整体架构中的位置
