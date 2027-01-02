# Old8Lang API 参考

**最后更新**: 2027-01-02

> **本文档已按源码与实测重建。**
> 此前版本中大量内容与实现不符，最典型的两类错误是：
> 把**实例方法写成全局函数**（如 `Substring("Hello",0,2)`、`Add(list,x)`——这些函数不存在），
> 以及**标准库方法名与实现对不上**（如 `File.Read` 实际叫 `File.FileRead`，
> `Time.Now` 实际叫 `Time.GetLocalTime`）。
>
> 重建办法：从 `libs/Old8LangLib/`、`Old8Lang.Runtime/GlobalFunctions/`、`Old8Lang.Runtime/InstanceMethods/`
> 与 `StandardLibraryRegistry` 提取真实签名，再抽样实跑验证。本文档中的方法名均取自实现。
>
> **注意**：用 `-s` 做语法检查**不能**发现这类错误——动态类型语言里未定义的函数照样通过解析。
> 验证 API 是否存在必须实际运行（`-f`）。

---

## 目录

- [1. 三种调用形式](#1-三种调用形式)
- [2. 全局函数（117 个）](#2-全局函数117-个)
- [3. 实例方法](#3-实例方法)
- [4. 标准库模块](#4-标准库模块)
- [5. 资源管理](#5-资源管理)
- [6. 静态类（无需导入）](#6-静态类无需导入)
- [附录：与旧版文档的主要差异](#附录与旧版文档的主要差异)

---

## 1. 三种调用形式

Old8Lang 的 API 分三类，**调用形式各不相同**——这是旧版文档出错最多的地方。

### 1.1 全局函数：直接调用

不带任何前缀，直接写函数名：

```old8
PrintLine("hello")
m <- MutexCreate()
n <- Len({1, 2, 3})
t <- Type(42)          // "Int"
```

### 1.2 实例方法：值 `.` 方法

字符串、列表、字典、数组、元组、类型值的能力都挂在**值本身**上：

```old8
s <- "hello"
s.ToUpper()            // "HELLO"
s.Length()             // 5
s.Substring(0, 2)      // "he"

l <- {1, 2, 3}
l.Add(4)
l.Count()              // 4
l.Join(",")            // "1,2,3,4"

d <- {"a": 1}
d.ContainsKey("a")     // true
d.GetOrElse("z", 0)    // 0
```

> **不存在** `Length(s)`、`Substring(s,0,2)`、`Add(l,x)`、`Contains(s,x)` 这类全局形式，
> 写了会报 `[NAME_ERROR] 名称 'X' 未定义`。

### 1.3 标准库：`import "模块"` 后 `模块.方法(...)`

模块名取注册名，方法名**与 C# 实现里的方法名完全一致**：

```old8
import "Math"
Math.Sqrt(16.0)        // 4
Math.GetPi()           // 3.141592653589793

import "Time"
Time.GetLocalTime("yyyy-MM-dd")

import "Regex"
Regex.RegexIsMatch("a1", "\\d+", false)   // true
```

> File / Regex / Math 同时提供现代简洁别名（`File.Read` / `File.Write` / `File.Exists`、
> `Regex.IsMatch` / `Regex.Match` / `Regex.Replace`、`Math.PI` / `Math.E`）与原有旧名；两者完全等价，
> 旧名继续保留兼容。以本文档第 4 节为准。

> `Assert` / `TestRunner` / `Mock` / `TaskScheduler` 是**静态类**，不属于以上三种形式：
> 直接写 `类名.方法(...)`，无需 `import`，见 [第 6 节](#6-静态类无需导入)。

---

## 2. 全局函数（117 个）

### 2.1 输出与输入

| 函数 | 参数 | 说明 |
|------|------|------|
| `Print` / `print` | `values...` | 输出，不换行 |
| `PrintLine` / `printLine` | `values...` | 输出并换行 |
| `ReadLine` / `readLine` | — | 读一行，返回 `string` |
| `Input` / `input` | `prompt?` | 带提示地读一行 |
| `Error` / `error` | `values...` | 输出到错误流 |
| `Clear` / `clear` | — | 清屏 |
| `ShowValues` / `showValues` | — | 调试辅助函数，返回 `void`；不保证产生输出，输出格式不作契约 |

### 2.2 类型与转换

| 函数 | 参数 | 说明 |
|------|------|------|
| `Type` / `type` | `value` | 返回值类型名，如 `"Int"`、`"String"`、`"List"`、`"Value"` |
| `Len` / `len` | `value` | 集合长度 / 字符串长度 |
| `int` / `Int` | `value` | 转整数 |
| `double` / `Double` | `value` | 转浮点 |
| `bool` / `Bool` | `value` | 转布尔 |
| `char` / `Char` | `value` | 转字符 |
| `ToObj` / `toObj` | `jsonString` | JSON 字符串转对象 |
| `Dict` / `dict` | — | 创建空字典 |
| `Tuple` / `tuple` | — | 创建空元组 |
| `Range` / `range` | `start, end, step` | 构造范围值 |
| `IsNullOrEmpty` / `IsNullOrWhiteSpace` | `value` | `string` 或 `null` 判空；其他类型报 `TYPE_ERROR` |

> 单个值的转换还可以用**实例方法**：`"123".ToInt()`、`x.ToStr()`、`x.ToDouble()`。
> 字符串安全转换（失败返回 `null` 或有标记元组）见 [3.2 字符串](#32-字符串string)；通用方法见 [3.1 通用实例方法](#31-通用valuetype)。

### 2.3 JSON

| 函数 | 参数 | 说明 |
|------|------|------|
| `JsonSerialize` / `jsonSerialize` / `json` | `value` | 对象 → JSON 字符串（记录保留字段名与类型；union 输出 `$union`、`$unionId`、`$typeArgs`、`$tag`、`$payload`） |
| `JsonDeserializeRecord` | `json, template` | 按模板记录反序列化；缺字段、未知字段与字段类型为 `null` 时抛 `INVALID_OPERATION_ERROR`；union 还须 `$unionId`（项目命名空间 `project:<包/项目身份>:<完整相对路径>` 或独立脚本 `standalone:<绝对路径>`）与 `$typeArgs` 均与模板一致，旧格式或截断/未知身份拒绝并报迁移提示（见 [语法文档 §5.7.11](./Old8Lang_Grammar.md#5711-可辨识联合类型union)） |
| `JsonDeserialize` / `jsonDeserialize` | `json` | JSON 字符串 → 对象 |
| `JsonSerializeToFile` | `obj, filePath` | 序列化到文件 |
| `JsonDeserializeFromFile` | `filePath` | 从文件反序列化 |
| `JsonIsValid` | `json` | 是否为合法 JSON |
| `JsonPrettify` | `json` | 格式化（缩进） |
| `JsonMinify` | `json` | 压缩 |
| `JsonCompare` | `json1, json2` | 比较两个 JSON 是否等价 |
| `JsonMerge` | `jsonObjects...` | 合并多个 JSON |
| `JsonGetValue` | `json, path` | 按路径取值 |

> 旧版文档写的 `JsonParse` / `JsonStringify` **不存在**。

### 2.4 反射

| 函数 | 参数 | 说明 |
|------|------|------|
| `GetAllTypes` | — | 所有已注册类型 |
| `GetType` | `typeName` | 按名取类型值 |
| `TypeOf` | `obj` | 取对象实例的类型值 |
| `GetTypeInfo` | `typeName` | 类型的完整元信息（字典） |
| `GetClassInfo` | `obj` | 对象所属类的信息（字典） |
| `GetFunctionInfo` | `function, methodName?` | 全局函数 / 函数对象 / 类方法信息 |
| `GetMemberInfo` | `obj, memberName` | 成员（字段或方法）元信息 |
| `HasMember` | `obj, memberName` | 是否存在该成员 |
| `GetField` | `obj, fieldName` | 读字段（含 private） |
| `SetField` | `obj, fieldName, value` | 写字段（含 private） |
| `InvokeMethod` | `obj, methodName, args` | 动态调用方法，`args` 为列表 |
| `CreateInstance` | `className, args` | 按类名创建实例并调用 `init` |
| `IsInstanceOf` | `obj, className` | 是否为指定类实例（类名精确匹配） |

**主要返回结构**

`GetTypeInfo(typeName)` 返回字典，含：
`name`、`isInterface`、`isAbstract`、`isMixin`、`baseClass`、`interfaces`、`mixins`、
`methods`、`fields`、`isGeneric`。

`GetClassInfo(obj)` 返回字典，含：
`className`、`methods`、`fields`、`isInterface`、`isAbstract`、`isMixin`、`baseClass`、`interfaces`（虚拟机分支不含 `isMixin`）。

`GetMemberInfo(obj, memberName)`：成员是方法时含 `name`、`type`（值为 `method`）、`isStatic`、
`isPublic`、`isPrivate`、`parameterCount`、`overloadCount`；是字段时含 `name`、
`type`（值为 `field`）、`isStatic`、`isPublic`、`isPrivate`。

`GetFunctionInfo(...)` 按输入类型返回不同结构，`type` 取值：
`global_function`（传全局函数名）、`user_function`（传函数对象）、
`native_function`（原生函数）、`class_method`（传对象 + 方法名）。
常见字段：`name`、`type`、`parameters` 或 `names`、`parameterCount` / `minParameterCount` /
`maxParameterCount`、`isStatic` / `isPublic` / `isPrivate` / `isAbstract` / `isVirtual`、`returnType`。

**模式差异与当前限制**

- 虚拟机下 `GetFunctionInfo(obj, methodName)`（类方法反射）暂不支持，会抛错。
- `GetType` 同时接受用户类名与内建类型名（`int` / `double` / `bool` / `char` / `string` / `null` /
  `array` / `list` / `dict` / `tuple`，大小写不敏感），返回类型值：`PrintLine` 显示类型名，
  `.Name` 同值，内建类型返回的类型值可参与 `.IsPrimitive()` 判断；`GetTypeInfo` 仍然只接受已注册的用户类。
  未知类型名与非字符串实参在三种模式统一抛可捕获的 `INVALID_OPERATION_ERROR`（消息为「找不到类型: …」/
  「类型名必须是字符串」）；类型值作为实参传给模块或静态类入口时按**已求值类型值**传递（交付宿主时是
  类型名字符串），不会再出现 IL/VM 的「类型表达式求值失败」。
- `TypeOf` 接受**任意值**：类实例返回该类，其他值返回语言类型名
  （`Int` / `Double` / `Bool` / `String` / `List` / `Dictionary` / `Tuple` / `Null`…）；
  捕获到的错误值返回异常类名（如 `ZeroDivisionError`）。
- 类型值可与同名的类型值或字符串比较：`GetType("A") == GetType("A")`、`typeof(e) == "ZeroDivisionError"` 均为 `true`。
- 任意值的 `v.GetType()`（2026-12-13 起）返回与 `TypeOf(v)` 等价的类型值，`.Name` 为语言类型名
  （`Int` / `String` / `Bool` / 类名…），三种模式一致；用户类显式声明的 `GetType()` 方法优先。
- 虚拟机下 `TypeLangValue` 的实例方法自 2026-10-10 起全部可用
  （此前整族抛 `ArgumentException`，不是「固定返回 false」）。
- `IsInstanceOf` 是**类名精确匹配**，不沿继承链或接口实现链判断。
- 多数 API 在解释模式返回 `LangValue`（如 `DictionaryLangValue`），
  虚拟机模式返回原生 .NET 字典/列表；使用方需按运行模式适配。

`TypeLangValue` 的实例方法见 [3.10](#310-类型值实例方法typelangvalue)。

> 旧版语法文档里出现的 `GetClassName` / `GetClassMethods` / `GetClassFields` / `GetMethodInfo` /
> `GetFieldInfo` / `HasMethod` / `HasField` **均不存在**，已从语法文档移除。

### 2.5 并发原语

全部为内置全局函数，无需导入。配套的 `using` 自动释放见 [第 5 节](#5-资源管理)。

**Mutex（互斥锁）**

| 函数 | 参数 |
|------|------|
| `MutexCreate` | — |
| `MutexLock` | `mutexId` |
| `MutexTryLock` | `mutexId, timeoutMs` |
| `MutexUnlock` | `mutexId` |
| `MutexDispose` | `mutexId` |

**Semaphore（信号量）**：`SemaphoreCreate(initialCount, maxCount)` · `SemaphoreAcquire(semaphoreId)` ·
`SemaphoreTryAcquire(semaphoreId, timeoutMs)` · `SemaphoreRelease(semaphoreId)` · `SemaphoreDispose(semaphoreId)`

**AtomicInt（原子整数）**：`AtomicIntCreate(initialValue)` · `AtomicIntGet(atomicId)` ·
`AtomicIntSet(atomicId, newValue)` · `AtomicIntIncrement(atomicId)` · `AtomicIntDecrement(atomicId)` ·
`AtomicIntAdd(atomicId, delta)` · `AtomicIntCompareAndSet(atomicId, expectedValue, newValue)` ·
`AtomicIntDispose(atomicId)`

**Channel（通道）**：`ChannelCreate()` · `ChannelCreateBounded(capacity)` · `ChannelSend(channelId, value)` ·
`ChannelTrySend(channelId, value, timeoutMs)` · `ChannelReceive(channelId)` ·
`ChannelTryReceive(channelId, timeoutMs)` · `ChannelClose(channelId)` · `ChannelDispose(channelId)`

**ReadWriteLock（读写锁）**：`ReadWriteLockCreate()` · `ReadLockAcquire(lockId)` · `ReadLockRelease(lockId)` ·
`WriteLockAcquire(lockId)` · `WriteLockRelease(lockId)` · `ReadLockTryAcquire(lockId, timeoutMs)` ·
`WriteLockTryAcquire(lockId, timeoutMs)` · `ReadWriteLockDispose(lockId)`

**CountDownLatch（倒计时门闩）**：`CountDownLatchCreate(count)` · `CountDownLatchCountDown(latchId)` ·
`CountDownLatchWait(latchId)` · `CountDownLatchWaitTimeout(latchId, timeoutMs)` ·
`CountDownLatchGetCount(latchId)` · `CountDownLatchDispose(latchId)`

**CyclicBarrier（循环栅栏）**：`CyclicBarrierCreate(participantCount)` · `CyclicBarrierAwait(barrierId)` ·
`CyclicBarrierAwaitTimeout(barrierId, timeoutMs)` · `CyclicBarrierGetParticipantCount(barrierId)` ·
`CyclicBarrierGetWaitingCount(barrierId)` · `CyclicBarrierDispose(barrierId)`

**CancellationTokenSource**：`CreateCancellationTokenSource()` · `Cancel(ctsId)` · `CancelAfter(ctsId, delayMs)` ·
`DisposeCancellationTokenSource(ctsId)`

**LockedVariable（`Lock(value)` 的返回值）**

`Lock(value)` 返回锁定包装器，三种执行模式均支持以下成员：

| 成员 | 参数 | 返回 | 说明 |
|------|------|------|------|
| `.Value` | — | 当前值 | 读取受锁保护的值 |
| `.Get()` | — | 当前值 | 同 `.Value` |
| `.Set(newValue)` | 1 | void | 写入新值 |
| `.Update(callback)` | 1 个函数 | 新值 | 以当前值为实参调用 `callback`，把返回值写回并返回；`callback` 不是函数时抛 `TypeError` |
| `.Increment()` | — | 新值 | 仅对 `int` 生效，其他类型抛 `TypeError` |
| `.Decrement()` | — | 新值 | 同上，减 1 |
| `.Add(delta)` | 1 | 新值 | 等价于 `Update(x => x + delta)` |

未知成员的支持程度不同：解释模式把未知成员转发给内部值处理；
IL 模式在编译期拒绝未知成员和错误的实参数量（`InvalidOperationError`）；
虚拟机模式运行期抛 `MethodNotFoundError`。`Update` 回调抛出的异常可被语言级 `try/catch` 捕获，锁在异常后保持可用。

并发相关的还有 `Spawn(func, args...)`。
`Spawn` **只创建线程，必须再调用 `Start()` 才会执行**，之后用 `Join()` 等待并取回返回值——
详见语法文档的多线程一节。

**对象风格入口（推荐）**：`Mutex()`、`Semaphore(initial, max)`、`Channel(capacity?)`、`AtomicInt(value)`、
`ReadWriteLock()`、`CountDownLatch(count)`、`CyclicBarrier(parties)` 返回支持 `using` 自动释放的并发资源对象；
实例方法见 §3.17，旧 `XxxCreate` 全局函数与对象 ID 入参继续兼容。`select` 的发送/接收分支同时接受对象与整数 ID。

### 2.6 进程与执行

| 函数 | 参数 | 说明 |
|------|------|------|
| `Sleep` | `milliseconds` | 休眠 |
| `GetCurrentThreadId` | — | 当前线程 ID |
| `GetProcessorCount` | — | CPU 核心数 |
| `GetEnv` / `getEnv` | `key` | 读环境变量 |
| `Exec` / `exec` | `code` | 把字符串作为 Old8Lang 代码动态解析并执行（仅解释模式执行；非字符串实参三种模式均报 `TypeError`），成功返回 `void` |
| `Compiler` / `compiler` | `code?` | 把字符串编译为 IL 动态方法并登记其中函数（仅解释模式），返回 `void` |
| `Assert` / `assert` | `actual, expected` | 断言相等 |

> `Assert(actual, expected)` 在三种执行模式下都执行检查：失败抛 `AssertionError`，语言层 `try/catch` 能捕获；
> 通过时返回 `true`。集合按元素比较。静态类 `Assert.Equal(expected, actual)` 等方法提供更细的断言类型，
> 见 [第 6 节](#6-静态类无需导入)。
> `Exec` / `exec` 是动态代码执行入口（参数为 Old8Lang 源码字符串），不是系统命令入口：系统命令请用 OS 模块的
> `OS.Process(code)`（`import OS` 后也可直接写 `Process(code)`，见 4.10）；IL 与虚拟机模式不执行动态 `Exec` 的代码，
> 合法字符串实参为无操作，非字符串（含 `null`）实参与其他模式一样报 `TypeError`。

### 2.7 惰性序列

圆括号惰性推导式 `(e for x in src if c)` 产生的惰性序列可直接传给下列全局函数；
它们同样接受数组、列表、范围与同步生成器。语法见
[Old8Lang_Grammar.md §4.10](./Old8Lang_Grammar.md#410-圆括号惰性推导式)。

| 函数 | 参数 | 说明 |
|------|------|------|
| `Where` | `source, predicate` | 惰性过滤，谓词须返回布尔 |
| `Select` | `source, selector` | 惰性投影 |
| `SelectMany` | `source, selector` | 惰性展开，内层可为任意可枚举 |
| `Take` | `source, count` | 惰性取前 `count` 项；负数报 `ARGUMENT_ERROR`，`0` 不触碰上游 |
| `Skip` | `source, count` | 惰性跳过前 `count` 项；负数报 `ARGUMENT_ERROR` |
| `ToList` | `source` | 立即消费为列表 |
| `Any` | `source, predicate?` | 立即判断；谓词可省略（判非空）；命中即短路 |
| `Fold` | `source, accumulator` | 按输入顺序以 `accumulator(acc, item)` 聚合；空序列报错 |
| `ForEach` | `source, action` | 立即按顺序消费并执行动作，返回 void |

`source.AsLazy()` 把列表、数组、范围或同步生成器转为惰性序列（惰性序列上幂等），随后可在惰性序列上链式调用上述 9 个方法以及下列扩展方法。下列扩展只提供链式实例方法，不提供同名全局函数：

| 实例方法 | 参数 | 说明 |
|------|------|------|
| `.DistinctBy(keySelector)` | `keySelector` | 按选择器键去重，首次出现的元素保留 |
| `.MinBy(keySelector)` / `.MaxBy(keySelector)` | `keySelector` | 按选择器键取最小/最大元素；空序列报 `INVALID_OPERATION_ERROR` |
| `.OrderBy(keySelector)` / `.OrderByDescending(keySelector)` | `keySelector` | 排序并惰性产出；排序键每个元素只计算一次，稳定排序 |
| `.ThenBy(keySelector)` / `.ThenByDescending(keySelector)` | `keySelector` | 在前一级排序键相等时按新键排序；键同样只计算一次 |
| `.CountBy(keySelector)` | `keySelector` | 立即统计每个键的出现次数，返回 `dict` |
| `.ToDictionary(keySelector, valueSelector)` | `keySelector, valueSelector`（均必填） | 立即构造字典；键重复报 `INVALID_OPERATION_ERROR` |
| `.ToLookup(keySelector, valueSelector)` | `keySelector, valueSelector`（均必填） | 立即按多值分组为 `Dictionary<K, List<V>>` |
| `.WhereNotNull()` | — | 过滤 `null` |
| `.SelectNotNull(selector)` | `selector` | 投影后过滤 `null` |
| `.Sum(selector?)` | `selector?` | 按选择器求和（省略选择器对数值元素求和）；空序列返回 `0` |
| `.OfType<T>()` | 泛型类型实参 | 只保留指定类型的元素，可为空序列；不支持以字符串类型名调用全局 `OfType` |
| `.Random()` | — | 立即从序列中等概率取一个元素；空序列报 `INVALID_OPERATION_ERROR` |
| `.Shuffle()` | — | 立即返回随机打乱后的列表（Fisher–Yates） |

- 创建不执行回调；过滤、投影、排序与展开在消费时按需执行；`Take(0)` 不触碰上游。
- 可重复来源每次消费重新执行；单次来源（生成器等）第二次遍历报 `INVALID_OPERATION_ERROR`。
- `Random()`/`Shuffle()` 结果随机；测试可通过运行时测试钩子 `LazySequenceRandom.UseControlledSource` 在进程内固定选择器并自动恢复。
- 空序列上的 `DistinctBy`、`CountBy`、`ToLookup`、`WhereNotNull`、`OfType<T>` 均正常返回空结果。
- 上述全局函数与链式方法均支持命名参数，三种模式语义一致。

### 2.8 集合容量

| 函数 | 参数 | 说明 |
|------|------|------|
| `ListWithCapacity` | `n` | 立即预留至少 `n` 个位置；元素数量仍为 0；超过后正常扩容 |
| `ListWithCapacityHint` | `expected, min: 4` | 空列表不分配元素数组；首次追加按 `min` 分配；之后参考 `expected` 渐进增长，不缩容 |

`n` / `expected` / `min` 为负数或非整数时报 `ARGUMENT_ERROR`；`min` 可省略，默认 4。

### 2.9 异步数据流

| 函数 | 参数 | 说明 |
|------|------|------|
| `ParallelMap` | `source, callback, concurrency, capacity, ordered` | 并发异步投影；`concurrency` 为最大活动回调数，`capacity` 为已接收未交付项数上限（背压）；`ordered=true` 按输入顺序交付，否则按完成顺序 |
| `Buffer` | `source, capacity` | 有界缓冲阶段；容量满时停止读取上游 |
| `WithCancellation` | `source, token` | 把 `CreateCancellationTokenSource()` 返回的取消令牌链接到序列 |
| `ToListAsync` | `source` | 立即异步消费为列表，返回任务 |
| `ForEachAsync` | `source, action` | 按顺序等待每个异步动作，返回任务 |

实例链式入口：`source.AsAsync()` 把同步序列或异步来源转为异步序列，随后支持 `.ParallelMap(callback, concurrency, capacity, ordered)`、`.Buffer(capacity)`、`.WithCancellation(token)`、`.ToListAsync()`、`.ForEachAsync(action)`；同步链可用 `.AsAsync()` 衔接，均支持显式 `await`。旧全局函数签名保持不变。

- `concurrency` / `capacity` 必须大于 0；回调必须返回任务，否则报 `TYPE_ERROR`。
- 创建只建立流水线、不执行回调；每个序列每次消费建立独立会话。
- 首个回调故障取消整条流水线并保留原异常；外部取消单独上报；清理异常不覆盖原故障。
- 流水线只关闭自建的 Channel，调用方传入的外部 Channel 不被关闭。

---

### 2.10 异步结果捕获

| 全局函数 | 说明 |
|------|------|
| `CaptureAsync(action)` | 等待零参异步回调 `action()` 返回的任务；成功返回 `Result<any, any>.Ok`，可恢复语言错误返回 `Result.Err(Exception.Wrap(e))`；取消（`OperationCancelledError`）、内部/致命故障与宿主退出继续抛出。与静态方法 `Result.Capture(action)` 对应；可按普通函数值引用/高阶传递/直接调用，顶层同名声明优先且模块各自解析，语义与跨模式边界见 [3.13](#313-result-值)。 |

---

## 3. 实例方法

### 3.1 通用（`ValueType`）

所有值都可调用：

| 方法 | 说明 |
|------|------|
| `.ToStr()` | 转字符串 |
| `.ToInt()` / `.ToDouble()` / `.ToBool()` / `.ToChar()` | 数值与字符转换（字符串另有 `ToIntOrNull` / `ToDoubleOrNull` / `ToBoolOrNull` 与 `TryTo*`，见 [3.2](#32-字符串string)） |
| `.ToType(type)` | 转换为指定类型 |
| `.ToHash()` | 哈希值 |
| `.Equal(other)` | 相等比较 |
| `.Sqrt()` | `int` / `double` 开平方，返回 `double`；负数报错（与 `Math.Sqrt` 语义一致） |

> `.ToStr()` 在几个容器类型上还有各自的重载（见下），
> 虚拟机模式下**直接 `Print` 集合会输出 .NET 类型名，必须用 `.ToStr()`**。

**原文嵌入 DSL 的结果值**（`dsl <id> """…"""`）是插件所属的 `object` 值：

- `TypeToString()` 返回 `object`，`PrintLine` / `.ToStr()` 得到插件负载的文本。
- 领域操作只能通过该插件导出的普通模块完成（例如 `TestDsl.PayloadText(piece)`）；
  其他插件或宿主解包同一个值会报错，包装不能跨插件或跨宿主误用。插件工厂通过
  `IDslPluginModuleProvider` 返回的模块随插件自动装配，三模式与 `build-dll` 产物一致。
- 缺失插件、插件执行失败与空结果分别报 `DSL_PLUGIN_NOT_FOUND` / `DSL_EXECUTION_FAILED` / `DSL_INVALID_RESULT`。
  插件启用方式见 [CLI_GUIDE.md](./CLI_GUIDE.md#dsl-插件配置与加载)。

**Sonqelra 插件模块**（`libs/Old8Lang.SonqelraDsl`，DSL id `se`，需按包启用）：

| 方法 | 说明 |
|------|------|
| `Sonqelra.Summary(piece)` | 返回每个乐谱的 `score "标题": tracks=N` 与每个导出计划的 `export <格式> "<路径>"`，以换行分隔 |
| `Sonqelra.ExportCount(piece)` | 返回导出计划条数，不写文件 |
| `Sonqelra.Export(piece)` | 以包含原文块的源文件目录为基准执行导出计划，返回条数 |
| `Sonqelra.ExportTo(piece, baseDirectory)` | 以显式目录为基准执行导出计划，返回条数 |

`dsl se` 只编译并生成乐谱与导出计划，不写文件；Sonqelra 诊断报 `SONQELRA_DSL_ERROR`，
正文行列映射回 `.old8` 源位置，导入文件错误给关联位置。

### 3.2 字符串（`String`）

```
Contains  ContainsIgnoreCase  Count  EndsWith  EqualsIgnoreCase  FromBase64
Indent  IndexOf  IsBlank  Lines  PadLeft  PadRight  RemovePrefix  RemoveSuffix
Repeat  Replace  Reverse  Split  StartsWith  Substring  SubstringAfter
SubstringBefore  ToBase64  ToBoolOrNull  ToCharArray  ToDoubleOrNull  ToIntOrNull
ToLower  ToUpper  Trim  TrimEnd  TrimStart  Truncate  TryToBool  TryToDouble
TryToInt
```

```old8
s <- "Hello"
s.ToUpper()              // "HELLO"
s.Substring(0, 2)        // "He"
s.Split(",")             // ["Hello"]
"7".PadLeft(5, "0")      // "00007"
"abc".Reverse()          // "cba"
```

**注意**：`.Length()` 是方法，需要带括号调用。解释模式下字符串、数组、列表也支持属性写法 `.Length`（返回整数）；跨模式代码建议统一用方法形式 `s.Length()`。

**安全转换与文本方法（三模式一致）**：

| 方法 | 说明 |
|------|------|
| `ToIntOrNull()` / `ToDoubleOrNull()` / `ToBoolOrNull()` | 去除首尾空白后按固定文化解析；整数要求十进制、32 位 int 范围且拒绝分组/下划线；浮点拒绝 NaN/Infinity 与非有限溢出；布尔接受大小写不敏感的 true/false；失败返回 `null`，不抛异常 |
| `TryToInt()` / `TryToDouble()` / `TryToBool()` | 返回 `(成功: bool, 值或 null)` 二元组，解析规则同上 |
| `IsBlank()` | 空串或仅含空白字符为 `true` |
| `EqualsIgnoreCase(other)` / `ContainsIgnoreCase(other)` | 按 OrdinalIgnoreCase 比较或包含 |
| `RemovePrefix(prefix)` / `RemoveSuffix(suffix)` | 仅在匹配时移除一次前缀/后缀；空前缀/后缀返回原串 |
| `SubstringBefore(sep)` / `SubstringAfter(sep)` | 取首个分隔符之前/之后的文本；未找到返回原串；空分隔符报 `ARGUMENT_ERROR` |
| `Lines()` | 按 CRLF/LF/CR 拆行；空串返回 `[""]`，末尾换行保留尾空行 |
| `Indent(count)` | 每个非空行前加 `count` 个空格，保留原行尾；`count` 为负报 `ARGUMENT_ERROR` |
| `Truncate(maxLength)` | 按字素簇截取前 `maxLength` 个（不拆分表情/组合字符）；`0` 得空串，不追加省略号；负数报 `ARGUMENT_ERROR` |

### 3.3 列表（`List`）

```
Add  AddList  Aggregate  BubbleSort  CartesianProduct  Chunk  Clear  Combinations
ElementAtOrDefault  FindAll  First  FlatMap  Flatten  FlattenDeep
GroupAdjacent  GroupAdjacentBy  HeapSort  Insert  InsertionSort  IsEmpty
IsSubsetOf  IsSupersetOf  Last  LastIndexOf  MergeSort  Overlaps  Pairwise
Partition  Permutations  Pop  QuickSort  Remove  RemoveAt  SelectionSort
SetEquals  Single  SingleOrDefault  SkipLast  SkipWhile  SkipWhileIndexed
Slice  SortWith  SymmetricExcept  TakeLast  TakeWhile  TakeWhileIndexed
ToArray  Window  WithIndex
```

不可变集合入口见 [3.14](#314-不可变集合)：`ToImmutableList()`、`SetItem(index, value)`、`Remove(item)`（返回新冻结快照）。

```old8
l <- {1, 2, 3, 4}
l.Add(5)
l.Slice(0, 2)            // [1, 2]
l.Chunk(2)               // [[1, 2], [3, 4]]
l.Window(2)              // [[1, 2], [2, 3]]
l.Flatten()              // 展平一层
```

`List` 同时拥有 `Generic`（见 3.5）的全部高阶方法：`Map` / `Filter` / `Reduce` / `Sum` /
`Sort` / `Reverse` / `Join` / `Count` / `Contains` 等。

`Map` 的回调用 `throw` 抛出的值原样传给调用方：回调 `throw "x"`，`catch e` 得到字符串 `"x"`。

> **容器方法返回新集合**：`l.Sort()`、`a.Reverse()` **不修改原值**，
> 而是返回排好序 / 反转后的新集合。要就地生效需自己接回去：`l <- l.Sort()`。

### 3.4 字典（`Dictionary`）

```
Add  Clear  Clone  ContainsKey  ContainsValue  Count  Filter  ForEach
GetOrAdd  GetOrElse  GetOrNull  GetValue  IsEmpty  Keys  Map  Merge  Remove
ToArray  ToDict  ToList  ToTuple  TryAdd  TryGetValue  TryRemove  Update  Values
```

不可变字典入口见 [3.14](#314-不可变集合)：`ToImmutableDictionary()`、`SetItem(key, value)`、`Remove(key)`（返回新冻结快照）。

> 转换方法继承自通用集合实现：`ToDict()` 三模式都返回字典自身；`ToArray()` / `ToTuple()`
> 当前存在跨模式差异（解释器、IL、虚拟机的返回或异常不一致），属于已知缺陷。
> 需要稳定结果时先用 `.ToList()` / `.Keys()` / `.Values()` 再转换。

```old8
d <- {"a": 1}
d.Add("b", 2)
d.ContainsKey("a")       // true
d.GetOrElse("z", 0)      // 0
d.Merge({"c": 3})        // {"a": 1, "b": 2, "c": 3}（返回新字典，d 本身不变）
d.Keys()                 // ["a", "b"]
```

**安全读写（三模式一致）**：

| 方法 | 说明 |
|------|------|
| `GetOrNull(key)` | 键不存在返回 `null`（已存在且值为 `null` 同样返回 `null`） |
| `TryGetValue(key)` | 返回 `(found: bool, value 或 null)`；缺失时第二项为 `null` |
| `TryAdd(key, value)` | 键不存在时插入并返回 `true`；已存在（含值为 `null`）不覆盖并返回 `false` |
| `TryRemove(key)` | 存在则删除并返回 `(true, 旧值)`；缺失返回 `(false, null)` |
| `GetOrAdd(key, factory)` | 键不存在时调用零参 `factory` 生成值并插入；键已存在（含值 `null`）不调用工厂；工厂抛异常不插入；同键重入保留先写入的值 |

旧 `GetOrElse(key, default)` / `TryGet(key, default)` 保持双参立即求值默认值语义兼容。

### 3.5 高阶方法（`Generic`，适用于列表等集合）

```
All  Any  Average  Concat  Contains  Count  Distinct  ElementAt  Except  Filter
Find  First  FirstOrDefault  ForEach  GroupBy  IndexOf  Intersect  IsSorted
Join  Last  LastOrDefault  Map  Max  Min  Reduce  Reverse  SelectMany  Skip
Sort  SortBy  Sum  Take  ToArray  ToDict  ToList  ToStr  ToTuple  Union  Zip  Zip3
```

```old8
l <- {1, 2, 3, 4}
l.Map((x) -> x * 2)              // [2, 4, 6, 8]
l.Filter((x) -> x > 2)           // [3, 4]
l.Reduce((a, b) -> a + b, 0)     // 10
l.Sum()                          // 10
l.Join(",")                      // "1,2,3,4"
```

### 3.6 数组（`Array`）

```
BubbleSort  Get  GroupAdjacent  GroupAdjacentBy  HeapSort  InsertionSort
MergeSort  Overlaps  Permutations  QuickSort  SelectionSort  Set  SetEquals
Slice  ToList
```

数组取长度用 `len(a)`、`a.Count()` 或 `a.Length`（属性形式，2026-11-15 起三种模式一致）。

### 3.7 元组（`Tuple`）

`Tuple` 支持 [3.5](#35-高阶方法generic适用于列表等集合) 的全部通用/高阶方法（含
`Sum(selector)` / `Average(selector)` / `Min(selector)` / `Max(selector)` 等带选择器重载），此外还有：

```
All  Any  Average  Concat  Contains  Count  Distinct  ElementAt  Except  Filter
Find  First  FirstOrDefault  ForEach  Get  GroupBy  IndexOf  Intersect  IsSorted
Join  Last  LastOrDefault  Map  Max  Min  Reduce  Reverse  SelectMany  Skip
Slice  Sort  SortBy  Sum  Take  ToArray  ToDict  ToList  ToStr  ToTuple  Union
Zip  Zip3
```

```old8
t <- (1, 2, 3)
t.Map((x) -> x * 2)      // [2, 4, 6]
t.Contains(2)            // true
t.ToArray()              // [1, 2, 3]
```

> `ToTuple()` 返回元组自身；`ToArray()` 三模式一致返回列表；`ToDict()` 要求元素是
> 键值对（二元组或双元素列表），否则报错；`ToDict()` / `ToArray()` 的通用转换限制同
> [3.4 字典](#34-字典dictionary) 的说明。

### 3.8 字符（`Char`）

```
CompareTo  GetNumericValue  IsControl  IsDigit  IsLetter  IsLetterOrDigit
IsLower  IsPunctuation  IsSymbol  IsUpper  IsWhiteSpace  ToInt  ToLower  ToUpper
```

### 3.9 任务与线程（`Task` / `Thread`）

`Task` 静态方法：`Delay` `FromResult` `FromException` `Run` `StartNew` `WhenAll` `WhenAny` `WaitAll` `WaitAny` `Completed` `Retry`
`Task` 静态属性：`Factory`（值对象，可调 `StartNew`，打印为 `TaskFactory`）
`TaskScheduler.Default` 是属性，不可作为方法调用；IL 在编译期拒绝，其他模式在运行时报 `ATTRIBUTE_ERROR`。
`Task.Factory.StartNew(action, scheduler)`：第二实参必须是 `TaskScheduler`，命名实参为 `scheduler`
`Task.Retry(factory, attempts, delay, shouldRetry, token?)`：调用异步任务工厂并重试，`attempts` 须大于 0，失败时调用 `shouldRetry(exception)` 决定是否继续，谓词拒绝或次数耗尽原样抛出最后一次业务错误；取消报 `OPERATION_CANCELLED_ERROR`，谓词回调失败报 `CUSTOM_ERROR`。支持命名参数。
`task.WithTimeout(ms)`：等待任务最多 `ms` 毫秒；任务先完成则交付其结果，超时抛 `TIMEOUT_ERROR`，负数报 `ARGUMENT_ERROR`，已完成任务即使超时为 0 也优先交付结果。
`Task` 实例方法：`Await` `Catch` `ContinueWith` `Finally` `Then` `WithTimeout`
`Thread`：`Cancel` `IsAlive` `Join` `Retry` `Start` `Then` `WithTimeout`（旧 `Thread.Retry` / `Thread.WithTimeout` 行为保持不变）
在 `Start()` 前调用 `Cancel()` 后启动不会执行线程主体，`Join()` 立即返回空结果。

#### 3.9.1 TaskCompletionSource

`TaskCompletionSource()` 返回的完成源支持：

| 方法 | 参数 | 说明 |
|------|------|------|
| `SetResult(result)` | 1 | 设置任务结果 |
| `SetException(exception)` | 1 | 设置任务异常；字符串实参会包装为 `Exception` |
| `SetCanceled()` | — | 置为已取消 |
| `TrySetResult(result)` | 1 | 尝试设置结果，返回 `bool` |
| `TrySetException(exception)` | 1 | 尝试设置异常，返回 `bool` |
| `TrySetCanceled()` | — | 尝试置为已取消，返回 `bool` |

三模式均支持；`TrySet*` 在任务已完成时返回 `false`。

#### 3.9.2 `Task.WhenAll` 的结束结果

等待所有输入结束，按输入槽位收集；完成时间不决定错误次序，输入只枚举一次，重复任务按多个槽位计算。

| 结束状态 | `await` 交付 |
|------|------|
| 全成功 | 原结果集合，保持输入顺序 |
| 有取消、无失败 | 组合任务保持取消状态；`await` 抛 `OperationCancelledError` |
| 一个失败 | 原样传播该失败的记录和载荷；手工抛出的 `AggregateError` 也不自动拆开 |
| 两个及以上失败 | 一个 `AggregateError`，`Errors` 只含失败槽位，动态值按各自记录 `Wrap` |

取消与真实故障混合时故障优先；`Then` / `Catch` / `Finally` / `ContinueWith` 观察到一致的终态，回调不重复触发。

旧代码若只捕获首个业务错误，多错场景需先单独接 `AggregateError`：

```old8
try {
    await Task.WhenAll(tasks)
} catch group:AggregateError {
    for item in group.Flatten().Errors {
        PrintLine(item.ErrorCode + ": " + item.ToStr())
    }
}
```

#### 3.9.3 `Task.WhenAny` 的结束结果

返回首个完成任务的结果；进入组合时已有多个任务完成则按输入顺序取第一个。空任务列表立即抛 `InvalidOperationError`（`INVALID_OPERATION_ERROR`，消息 `Task.WhenAny 需要至少一个任务`）；首个完成任务失败时按语言错误传播（字符串异常包装为 `CUSTOM_ERROR` / `RUNTIME_ERROR`），取消时映射为 `OperationCancelledError`（`OPERATION_CANCELLED_ERROR`）；其余任务保持原有状态，不会被取消或改写。

### 3.10 类型值实例方法（`TypeLangValue`）

由 `GetType("X")` / `TypeOf(obj)` 返回的类型值：

| 方法 | 说明 |
|------|------|
| `.IsClass()` | 是否为类（非接口、非 mixin） |
| `.IsInterface()` | 是否为接口 |
| `.IsPrimitive()` | 是否为基本类型 |
| `.IsGeneric()` | 是否为泛型类型 |
| `.IsAssignableFrom(otherType)` | 类型兼容性检查 |
| `.GetBaseType()` | 父类型（无则 `null`） |
| `.GetInterfaces()` | 实现的接口列表 |
| `.GetMethodNames()` | 全部方法名 |
| `.GetFieldNames()` | 全部字段名 |

**属性**（2026-12-13 起）：`.Value` 为类型名的字符串表示；`.Name` 与 `.Value` 相同
（`TypeOf(1).Name == "Int"`、`TypeOf(p).Name == "Point"`），三种模式一致。

**模式差异**：自 2026-10-10 起，以上 9 个方法在虚拟机下全部可用
（`IsGeneric()` 依据虚拟机的特化类名 `Box$int` 上的类型参数映射判断；
`GetBaseType()` / `GetInterfaces()` 返回类型值，`GetMethodNames()` / `GetFieldNames()` 会沿继承链向上收集）。
此前虚拟机下调用任意一个都会抛 `ArgumentException: VM 模式下 TypeLangValue 应该是字符串类型`。

### 3.11 错误对象（语言异常值）

可构造的内置错误（`ValueError`、`TypeError`、`RuntimeError`、`HttpError` 等）用构造式创建，均可被 `try/catch` 按类型或父类型捕获（三种模式一致）：

| 构造 | 位置参数 | 命名参数 |
|------|----------|----------|
| `ValueError(...)`、`TypeError(...)`、`RuntimeError(...)` 等内置错误 | `message`, `errorCode` | `message`, `errorCode` |
| `HttpError(...)` | `message`, `statusCode`, `errorCode` | `message`, `statusCode`, `errorCode` |
| `AggregateError(...)` | `message`, `errors` | `message`, `errors` |
| `Exception.Wrap(value)` | `value` | `value` |

`message` 必填且须为字符串；省略 `errorCode` 时使用该错误的默认码（如 `VALUE_ERROR`）；
`HttpError` 的 `statusCode` 须为 100–599。`Exception.Wrap` 把任意动态值（含 `null`、字符串、集合、
普通对象与已有错误）包装为错误对象；包装已有错误时返回同一记录。

**成员**

| 成员 | 说明 |
|------|------|
| `.Message` / `.ErrorCode` / `.Type` / `.Value` | 消息、稳定错误码、错误类型名、原始载荷 |
| `.Data` | 按错误对象共享的可写字典 |
| `.Position` / `.Line` / `.Column` | 源位置；无源码映射时 `Position` 为空串、行列 0 |
| `.Cause` / `.Context` | 显式原因与捕获上下文；无则为 `null` |
| `.GetChain()` / `.GetRootCause()` | 因果链快照与根因 |
| `.Frames` / `.Notes` / `.Timestamp` / `.RequestId` / `.Suggestion` | 调用帧、备注、时间、请求标识与建议；`Frames` 在解释/IL 返回调用帧，VM 仅同函数直接抛出返回 1 帧、跨函数传播为空列表 |
| `.AddNote(text)` | 追加备注（允许重复） |
| `.Format()` / `.ToDict()` | 带源码片段与预算的排障文本 / 固定字段字典摘要 |
| `.StatusCode` | 仅 `HttpError` |

**聚合错误**

`AggregateError(message, errors)` 的 `errors` 必须是非空、可索引的列表或数组，成员须为错误对象；
空集合报 `ValueError`，形状或成员类型不符报 `TypeError`。`Errors` 返回直接成员快照，`Count` 为直接成员数；
`Flatten()` 返回按深度优先、保留次序与重复引用的新聚合，不沿 `Cause` 展开，路径成环报 `ValueError`。
`AggregateError` 可被 `catch e:AggregateError` 与 `catch e:Exception` 捕获，不匹配 `RuntimeError`，也不能作为继承父类。

**参数检查**

`ArgumentError` 提供 `ThrowIfNull(value)`、`ThrowIfEmpty(value)`、`ThrowIfNegative(value)`、
`ThrowIfOutOfRange(value, min, max)`；失败抛 `ArgumentError`，类型不符抛 `TypeError`，位置为调用点。

**契约错误**

函数规约与类型不变量失败抛出 `PreconditionError`、`PostconditionError`、`InvariantError`，均继承 `RuntimeError`，
默认错误码分别为 `PRECONDITION_ERROR`、`POSTCONDITION_ERROR`、`INVARIANT_ERROR`，可被 `try/catch` 按类型或错误码捕获。
除通用成员外还提供 `.ContractOwner`（函数限定名或类名）、`.ClauseIndex`（失败子句序号）、`.ClauseText`（谓词文本）
与 `.CallPosition`（可获得的调用位置，未知为 `null`）；声明绑定失败抛 `ContractDeclarationError`（`CONTRACT_DECLARATION_ERROR`）。

**业务异常**

业务异常类可直接继承内置错误类型，父类捕获、字段与默认错误码沿用原规则：

```old8
class PaymentError : RuntimeError { }

try {
    throw PaymentError("支付失败")
} catch e:RuntimeError {
    PrintLine(e.ErrorCode)   // RUNTIME_ERROR
}
```

### 3.12 日期时间值（`DateTime` / `TimeSpan`）

三种模式均支持全局静态类 `DateTime` 与 `TimeSpan`（无需导入）。

`DateTime` 静态方法：

| 方法 | 说明 |
|------|------|
| `DateTime.Now()` / `DateTime.UtcNow()` / `DateTime.Today()` | 当前本地/UTC 时间及本地当天零点，返回 `DateTime` 值 |
| `DateTime.Parse(text[, mode])` | 解析 ISO 文本；带 `Z` 或 `±HH:mm` 偏移直接解析，带时间但无偏移时必须传 `"utc"` 或 `"local"` 模式；缺少偏移或模式时报 `ARGUMENT_ERROR` |
| `DateTime.TryParse(text[, mode])` | 返回 `(success: bool, value: DateTime?)`，失败不抛异常 |
| `DateTime.SetClock(value)` | 将当前时钟固定为 `DateTime` 值或 ISO 字符串（测试/回放用） |
| `DateTime.ClearClock()` | 清除固定时钟，恢复系统时间 |

`DateTime` 实例属性/方法：`Year`、`Month`、`Day`、`Hour`、`Minute`、`Second`、`Millisecond`、`Offset`、`OffsetMinutes`、`DayOfWeek`、`UnixTimeSeconds`、`UnixTimeMilliseconds`、`AddDays`、`AddMonths`、`AddYears`、`AddHours`、`AddMinutes`、`AddSeconds`、`AddMilliseconds`、`Format(format)`、`ToUnixTimeSeconds()`、`ToUnixTimeMilliseconds()`、`ToTimeZone(id)`、`ToUtc()`、`ToStr()`。`AddMonths`/`AddYears` 在月末自动截断（如 1 月 31 日加一个月为 2 月底），且不修改原值。比较与相等按 UTC 时刻。

`TimeSpan` 静态方法：`TimeSpan.Zero`、`FromTicks`、`FromMilliseconds`、`FromSeconds`、`FromMinutes`、`FromHours`、`FromDays`。实例属性/方法：`TotalMilliseconds`、`TotalSeconds`、`TotalMinutes`、`TotalHours`、`TotalDays`、`Ticks`、`Days`、`Hours`、`Minutes`、`Seconds`、`Milliseconds`、`Add`、`Subtract`、`Negate`、`Duration`、`ToStr()`。

`DateTime + TimeSpan`、`DateTime - DateTime -> TimeSpan`、`TimeSpan` 算术与比较均受支持。

### 3.13 Result 值

内置 `Result<T, E>` 是基于 `union` 预置的 `Ok(value: T)` / `Err(error: E)` 两标签联合类型，三模式均可用，无需导入：

```old8
ok <- Result<int, string>.Ok(1)          // 成功；Ok(null) 仍为成功
err <- Result<int, string>.Err("bad")
```

| 成员 | 说明 |
|------|------|
| `.IsSuccess()` / `.IsFailure()` | 仅检查标签；`Ok(null)` 保持成功 |
| `.GetOrNull()` | 成功返回原值，失败返回 `null`（不区分成功 `null` 与失败） |
| `.GetOrDefault(value)` | 成功返回原值，失败返回 `value`（立即求值） |
| `.GetOrElse(factory)` | 成功返回原值；仅失败时调用零参 `factory` 一次 |
| `.GetOrThrow()` | 成功返回原值；失败抛出错误——错误值为语言错误时保留原类型与消息，其他值按 `Exception.Wrap` 包装并保留载荷 |
| `.Map(f)` / `.FlatMap(f)` | 仅成功时调用 `f` 一次；`Map` 成功返回 `Result<any, E>.Ok(f(v))`（保留源 `Result` 声明身份与错误类型 E）；`FlatMap` 回调必须返回同一 `Result` 声明且 E 兼容的 `Result`（规范化后 E 相等，或任一侧为动态边界 `any`；`object` 规范化后视同 `any`），否则报 `TypeError`；`Err` 分支返回原对象（类型与身份不变），回调抛出的异常照常传播 |
| `.OnSuccess(action)` / `.OnFailure(action)` | 仅对应分支执行一次 `action`，返回原 `Result`；回调异常继续传播 |

**显式捕获入口：**

- `Result.Capture(action)`（静态方法）：同步调用零参 `action()`，成功返回 `Result.Ok`；仅将约定的可恢复语言错误转换为 `Result.Err(Exception.Wrap(e))`。取消（`OperationCancelledError`）、内部/致命故障（`OutOfMemoryError`、`RecursionError`、`StackOverflowError`、`InternalError`）与宿主退出（`SystemExit`、`ProcessExit`）不会被转换，会继续抛出。
- `CaptureAsync(action)`（全局异步函数）：等待 `action()` 返回的任务并按同一可恢复边界捕获；取消与内部故障同样继续抛出，包括由真实 `CancellationTokenSource` / `CancellationToken` 取消的任务（例如 `Task.Retry` 在令牌取消时抛出的 `OperationCancelledError`）。`Result.CaptureAsync(action)`（静态方法）与全局 `CaptureAsync(action)` 等价，均等待 `action()` 返回的任务并按同一可恢复边界捕获。`CaptureAsync` 按符号使用注入：既可直接调用，也可赋值给函数值或高阶传递；同模块顶层同名声明（函数/类/变量/导入别名）优先于内置入口，各模块独立解析互不覆盖。

### 3.14 不可变集合

冻结快照通过以下实例方法创建，更新返回新的冻结快照，旧快照保持不变：

| 入口 | 说明 |
|------|------|
| `list.ToImmutableList()` | 从列表/数组生成冻结列表（元素浅共享；冻结时复制容器结构） |
| `dict.ToImmutableDictionary()` | 从字典生成冻结字典，重复键规则沿用字典写入语义 |
| `.Add(item)` / `.Add(key, value)` | 返回追加或新增项后的新冻结快照；字典 `Add` 键已存在报 `InvalidOperationError` |
| `.SetItem(index, value)` / `.SetItem(key, value)` | 返回替换后的新冻结快照；列表越界报 `IndexError`，字典缺失键按新增处理。列表值为 `null` 时，无注解或可空元素（`list<int?>` / `list<double?>` 等）保留 `null`，显式非可空元素（如 `list<int>`）沿用既有元素转换规则（`null` 转为 `0`） |
| `.Remove(item)` / `.Remove(key)` | 返回移除后的新冻结快照；列表项不存在或字典键不存在报 `InvalidOperationError` |
| `.ToList()` / `.ToDict()` / `.Clone()` | 转换/克隆冻结容器产生独立可变容器 |
| `.ToMutableCopy()` | 直接返回独立可变副本 |

冻结容器不可通过旧可变容器、索引器赋值或原地修改 API 改变：`Clear`、`Insert`、`Pop`、`RemoveAt`、`Update`、`AddList`、字典 `Clear`/`Update`/`TryAdd`/`TryRemove`/`GetOrAdd` 等破坏性调用在三模式统一抛 `InvalidOperationError`；读取、索引、迭代与 `Count` 正常。宿主桥接解包为独立可变副本，桥接 `Add` 返回新冻结快照；`ToImmutable*` 与更新均保持元素浅共享，不递归深拷贝元素字段。

### 3.15 作用域扩展（`Let` / `Also`）

通过官方按需模块 `import "Scope"` 导入后，可在任意对象/值上调用扩展方法：

| 方法 | 说明 |
|------|------|
| `x.Let(f)` | 调用一次回调 `f(x)` 并返回其结果；不切换 `this`，回调显式接收参数 |
| `x.Also(f)` | 调用一次动作 `f(x)`，随后返回原接收者 `x`（保持同一对象身份） |

```old8
import "Scope"
value <- 4.Let((x) -> x * 2)              // 8
box <- Box(1)
same <- box.Also((x) -> PrintLine(x.v.ToStr()))  // 返回 box 本身
safe <- n?.Let((x) -> x)                  // 接收者为 null 时由安全访问短路，回调 0 次
```

- 仅在导入 `Scope`（或用户自行导入声明 `extension object` 的模块）的会话中可用；未导入脚本调用报方法未找到。对象自有成员优先于扩展方法。
- 回调只执行一次；回调为异步函数时不隐式等待（返回任务由调用方显式 `await`）。`Apply` 与 `Also`、`Run` 与 `Let` 在显式参数下语义重复，按设计暂缓，不提供入口。

### 3.16 原生 `Set<T>` 与 `Bytes`

`Set<T>` 为原生哈希集合（支持 `Set()`、`Set({1, 2, 3})`、`Set<int>()` 与 `Set([1, 2])`）：

| 成员 | 说明 |
|------|------|
| `.Add(item)` / `.Remove(item)` / `.Contains(item)` / `.Clear()` | 增删查清；`Add` 返回是否新增，`Remove` 返回是否存在 |
| `.Count` / `.ToList()` / `for x in s` / `.AsLazy()` | 长度、列表快照、迭代与惰性序列入口；`x in s` 为 O(1) 成员判断 |
| `.Union(other)` / `.Intersect(other)` / `.Except(other)` / `.SymmetricExcept(other)` | 返回新集合（含小写别名） |
| `.IsSubsetOf(other)` / `.IsSupersetOf(other)` / `==` / 嵌套 Set 哈希 | 集合相等与包含关系；支持作为字典键/嵌套集合元素，`JsonSerialize` 输出数组 |

`Bytes` 为不可变字节序列（`0..255`）：

| 入口 | 说明 |
|------|------|
| `Bytes()` / `Bytes(length)` / `Bytes([1, 2])` / `Bytes(existing)` | 构造空、零填充定长、列表、复制字节序列（不再要求用整数数组模拟二进制） |
| `Bytes.Alloc(n)` / `Bytes.FromUtf8(s)` / `Bytes.FromHex(hex)` / `Bytes.FromBase64(s)` / `Bytes.FromList(list)` | 工厂构造；非法长度/元素/编码报 `ARGUMENT_ERROR` 或 `TypeError` |
| `.Length` / `.Count` / `b[i]` / `b[start:end:step]` / `.Slice(start, end[, step])` | 长度、索引返回 `int`（支持负索引）、切片与 `Slice` 返回新的 `Bytes` |
| `.Concat(other)` / `b + other` / `.ToList()` / `x in b` / `for x in b` / `.AsLazy()` | 拼接、转列表、成员判断与迭代 |
| `.ToHex()` / `.ToBase64()` / `.ToUtf8()` / `.ToUtf8String()` | 十六进制、Base64、UTF-8 解码/转字符串 |
| `File.WriteBytes` / `ReadBytes` / `AppendBytes`；`Crypto.*Bytes`；`Net.WebSocketClient.SendBinaryAsync`；`Serialization` | 二进制宿主互操作；旧整数列表/数组入参继续兼容 |

### 3.17 并发资源对象

| 类型 | 构造 | 实例方法 |
|------|------|----------|
| `Mutex` | `Mutex()` | `Lock()` / `TryLock(timeoutMs)` / `Unlock()` |
| `Semaphore` | `Semaphore(initial, max)` | `Acquire()` / `TryAcquire(timeoutMs)` / `Release()` |
| `AtomicInt` | `AtomicInt(value)` | `Get()` / `Value` / `Set(v)` / `Increment()` / `Decrement()` / `Add(delta)` / `CompareAndSet(expected, next)` |
| `ReadWriteLock` | `ReadWriteLock()` | `AcquireRead()` / `ReleaseRead()` / `AcquireWrite()` / `ReleaseWrite()` / `TryAcquireRead(ms)` / `TryAcquireWrite(ms)` |
| `CountDownLatch` | `CountDownLatch(count)` | `CountDown()` / `GetCount()` / `WaitTimeout(ms)` |
| `CyclicBarrier` | `CyclicBarrier(parties)` | `AwaitTimeout(ms)` / `GetParticipantCount()` / `GetWaitingCount()` |
| `Channel` | `Channel(capacity?)` | `Send(v)` / `TrySend(v, ms)` / `Receive()` / `TryReceive(ms)` / `Close()` / `Id` |

全部支持 `using` 自动释放；释放后调用底层操作按具体资源报错（例如 `InvalidOperationError`）。

---

## 4. 标准库模块

导入语法：`import "模块名"`，之后用 `模块名.C#方法名(...)`。
下表的方法名即实现中的方法名。

### 4.1 Math（53 个）

**基础运算**

| 方法 | 签名 |
|------|------|
| `Sqrt` | `(value: double) -> double` |
| `Pow` | `(baseValue: double, exponent: double) -> double` |
| `Abs` / `Ceil` / `Floor` / `Round` / `Trunc` | `(value: double) -> double` |
| `Log` / `Log10` / `Exp` | `(value: double) -> double` |
| `LogBase` | `(value: double, baseValue: double) -> double` |
| `Sign` | `(value: double) -> int` |
| `Factorial` | `(n: int) -> long` |
| `Max` / `Min` | `(a: double, b: double) -> double` |

**三角与双曲**：`Sin` `Cos` `Tan` `Asin` `Acos` `Atan` `Sinh` `Cosh` `Tanh`（均 `(radians: double)`）、
`Atan2(y, x)`

**常量与特殊函数**：`PI` · `E`（等价旧名 `GetPi()` / `GetE()`）· `Gamma(value)` · `Beta(x, y)`

**随机**：`Random() -> double` · `RandomInt(minValue: int, maxValue: int) -> int`

**单位换算**：`DegreesToRadians` `RadiansToDegrees` `CelsiusToFahrenheit` `FahrenheitToCelsius`
`MetersToFeet` `FeetToMeters` `KilogramsToPounds` `PoundsToKilograms`

**向量运算**：`VectorMagnitude(vector)` · `VectorDotProduct(v1, v2)` · `VectorAdd(vectors)` ·
`VectorSubtract(v1, v2)` · `VectorMultiply(vector, scalar)` · `VectorNormalize(vector)` ·
`VectorAngle(v1, v2)` · `VectorSin/Cos/Tan/Exp/Log/Abs/Sqrt(vector)`（斜杠写法是 7 个独立方法）

> 这些方法的 C# 形参是 `params double[]` / `params double[][]`，
> **必须显式传数组，不能展开成变参**：
> `Math.VectorMagnitude([3.0, 4.0])` → `5` ✅；
> `Math.VectorMagnitude(3.0, 4.0)` → `[ARGUMENT_ERROR]` ❌。
> 例外是 `VectorAdd`：传一个二维列表/数组（内层每行一个向量），
> `Math.VectorAdd([[1.0, 2.0], [3.0, 4.0]])` → `[4, 6]`；行不等长或单元格非数值时报可捕获的参数错误。

```old8
import "Math"
PrintLine(Math.Sqrt(16.0).ToStr())     // 4
PrintLine(Math.GetPi().ToStr())         // 3.141592653589793
```

### 4.2 File（31 个）

> 现代别名（推荐）：`Read` / `Write` / `Append` / `Exists` / `Delete`；旧名 `FileRead` / `FileWrite` / `FileAppend` / `FileExists` / `DeleteFile` 继续保留。字节流接口新增 `WriteBytes` / `ReadBytes` / `AppendBytes`，同时保留 `ReadAllBytes` / `WriteAllBytes` / `AppendAllBytes`，均接受 `Bytes`、`byte[]` 与旧的整数列表/数组。

| 方法 | 签名 |
|------|------|
| `FileRead` | `(path: string, encoding: object? ) -> string` |
| `FileWrite` | `(path, content: string, encoding?) -> void` |
| `FileAppend` | `(path, content: string, encoding?) -> void` |
| `FileReadLines` / `FileWriteLines` / `FileAppendLines` | 按行读写，元素为 `array<string>` |
| `FileExists` | `(path) -> bool` |
| `GetFileSize` | `(path) -> long` |
| `CopyFile` / `DeleteFile` / `RenameFile` | 文件操作 |
| `CreateDirectory` / `DeleteDirectory` / `DirectoryExists` / `MoveDirectory` | 目录操作 |
| `GetDirectoryInfo` / `GetFileInfo` | 取信息（返回字符串） |
| `GetDirectories` / `GetFiles` | 枚举 |
| `ReadAllBytes` / `WriteAllBytes` / `AppendAllBytes` | 字节流 |
| `UnpackZip` / `CompressZip` / `ZipReadAll` | ZIP |
| `ReadXml` / `WriteXml` / `ReadYaml` / `WriteYaml` | XML / YAML |
| `GetLastWriteTime` / `SetLastWriteTime` | 时间戳 |

**受限**：`encoding` 参数是 .NET 的 `Encoding` 类型，Old8Lang 侧只能省略（用默认）；
`CompressionLevel`、`SearchOption`、`DateTime` 同理——**这些方法从 Old8Lang 调用时参数类型对不上**，
实际只能走默认值或无法调用。

```old8
import "File"
File.Write("/tmp/o8.txt", "hello")
PrintLine(File.Read("/tmp/o8.txt"))
PrintLine(File.Exists("/tmp/o8.txt").ToStr())
```

### 4.3 Time（25 个）

> 兼容性方法共 5 个（`GetTimeNow` / `TimeFormat` / `TimeStart` / `TimeStop` / `TimeStamp`），其中前 4 个是纯别名（`TimeFormat` → `GetCommonFormats`），`TimeStamp` 为 `GetUnixTimeSeconds().ToString()` 的旧写法。

| 方法 | 签名 |
|------|------|
| `GetLocalTime` / `GetUtcTime` | `(format: string?) -> string` |
| `GetTimeInTimeZone` | `(timeZoneId, format?) -> string` |
| `GetUnixTimeSeconds` / `GetUnixTimeMilliseconds` | `() -> long` |
| `FromUnixTimeSeconds` / `FromUnixTimeMilliseconds` | `(秒/毫秒, format?) -> string` |
| `StartTimer` / `StopTimer` / `ResetTimer` / `GetElapsedMilliseconds` | 计时器：`StopTimer()` 与 `GetElapsedMilliseconds()` 返回 `double` |
| `GetCommonFormats` / `TimeFormat` | `() -> array<string>` |
| `TimeStamp` | `() -> string` |
| `AddDays` / `AddHours` / `AddMinutes` / `AddSeconds` | `(dateTime: object, 数量: int, format?) -> string` |
| `LocalToUtc` / `UtcToLocal` / `ConvertTimeBetweenTimeZones` / `Format` | 需要 `DateTime` 实参，**Old8Lang 侧受限** |
| `FormatOffset` | `(DateTime 值, format) -> string`，按值自身偏移格式化（支持 `zzz` 等偏移占位符） |
| `ConvertTimeBetweenZones` | `(DateTime 值, timeZoneId, format?) -> string`，按 `DateTimeOffset` 转换目标时区 |
| `GetTimeNow` / `TimeStart` / `TimeStop` | 兼容旧版别名：分别等价于 `GetLocalTime(format)`、`StartTimer()`、`StopTimer()` |

```old8
import "Time"
PrintLine(Time.GetLocalTime("yyyy-MM-dd"))     // 2026-10-09
PrintLine(Time.GetUnixTimeSeconds().ToStr())
```

### 4.4 Csv（11 个）

| 方法 | 签名 |
|------|------|
| `ReadCsv` | `(filePath, hasHeader: bool, delimiter: char, quoteChar: char) -> array<array<string>>` |
| `ReadCsvAsDictionary` | `(filePath, delimiter?, quoteChar?, encoding?) -> array<dictionary<string, string>>`（按表头返回字典列表） |
| `WriteCsv` | `(filePath, data: array<array<string>>, headers, delimiter, quoteChar)` |
| `WriteCsvFromDictionary` | 同上，数据源为字典列表 |
| `ParseCsvLine` | `(line: string, delimiter: char, quoteChar: char) -> array<string>` |
| `FormatCsvLine` | `(values, delimiter, quoteChar) -> string` |
| `ParseCsvContent` | `(csvContent, hasHeader, delimiter, quoteChar) -> array<array<string>>` |
| `ConvertCsvToJson` / `ConvertJsonToCsv` | 内容互转 |
| `ConvertCsvToJsonFile` / `ConvertJsonToCsvFile` | 文件互转 |

```old8
import "Csv"
PrintLine(Csv.ParseCsvLine("a,b", 44, 34).ToStr())    // ["a", "b"]
```
（`delimiter` / `quoteChar` 是 `char`，用 ASCII 码传入：`,`=44，`"`=34。）

### 4.5 Crypto（12 个）

| 方法 | 签名 |
|------|------|
| `AesEncrypt` / `AesDecrypt` | `(文本, key: string, iv: string) -> string` |
| `RsaEncrypt` / `RsaDecrypt` | `(文本, 密钥: string) -> string` |
| `Sha256Hash` / `Sha512Hash` | `(input: string) -> string` |
| `HmacSha256Hash` / `HmacSha512Hash` | `(input, key: string) -> string` |
| `Base64Encode` / `Base64Decode` | `(input: string) -> string` |
| `XorEncrypt` / `XorDecrypt` | `(input, key: string) -> string` |

二进制 `Bytes` 接口（参数/返回值同时兼容 `Bytes`、`byte[]` 与整数列表）：`Sha256Bytes`、`Sha512Bytes`、`HmacSha256Bytes`、`AesEncryptBytes`、`AesDecryptBytes`、`Base64EncodeBytes`、`Base64DecodeBytes`、`XorBytes`。

> 旧版文档写的 `Crypto.MD5` / `Crypto.SHA1` **不存在**。

### 4.6 Regex（4 个）

| 方法 | 签名 |
|------|------|
| `RegexIsMatch` | `(input: string, pattern: string, ignoreCase: bool) -> bool` |
| `RegexMatch` | `(input, pattern, ignoreCase) -> string?`（首个匹配） |
| `RegexMatches` | `(input, pattern, ignoreCase) -> array<string>`（全部匹配） |
| `RegexReplace` | `(input, pattern, replacement: string, ignoreCase) -> string` |

> 现代别名（推荐）：`IsMatch` / `Match` / `Matches` / `Replace` / `Split`；旧名 `RegexIsMatch` / `RegexMatch` / `RegexMatches` / `RegexReplace` 继续保留。参数顺序仍是**输入在前、模式在后**。

### 4.7 Terminal（5 个）

`Title(title)` · `ReadAscii() -> int` · `ReadKey() -> string` · `Beep()` · `BeepWindow(tone, duration)`

> `ReadKey()` 需要真实交互控制台；输入被重定向时抛可捕获的 `RUNTIME_ERROR`。`BeepWindow(tone, duration)` 仅在 Windows 平台发声，其他平台抛可捕获的 `RUNTIME_ERROR`；非法音调或时长名在发出蜂鸣前报 `ARGUMENT_ERROR`。

### 4.8 ColorfulTerminal（4 个）

`PrintColorful(context, color)` · `PrintLineColorful(context, color)` ·
`PrintAscii(context)` · `PrintAsciiColorful(context, color)`

### 4.9 TemplateEngine（2 个）

`RenderHtml(template, variables)` · `RenderConfig(template, variables)`
（`variables` 为 `Dictionary<string, object>`）

> 模块名是 **`TemplateEngine`**，不是 `Template`。

### 4.10 OS（2 个）

`OsInfo() -> string` · `Process(code: string) -> string`

`OS.Process(code)` 通过系统 shell 执行并返回去掉末尾换行的标准输出（`import OS` 后也可按模块导出名调用 `Process(code)`）；`Clear()`（全局函数）在标准输出被重定向时为空操作。

> 旧版文档写的 `OS.GetPlatform` / `OS.GetEnv` / `OS.Exec` **不存在**；
> 读环境变量用全局函数 `GetEnv(key)`，执行系统命令用上面的 `OS.Process(code)`。
> 全局函数 `Exec(code)`（见 2.6）执行的是 Old8Lang 源码字符串，不是系统命令，且仅解释模式执行；IL 与虚拟机模式对合法字符串为无操作，非字符串实参同样报 `TypeError`。

### 4.11 Vector / Net / Database / Serialization / MachineLearning

这五个模块注册在案；`Vector` / `Net` 是普通类（需先构造实例），
`Database` / `Serialization` / `MachineLearning` 是静态类，
其中**多数入口可由 Old8Lang 直接调用**，少数需要 CLR 实参的入口仅供宿主 C# 使用（2026-12-13 实测裁决）：

| 模块 | 注册实现 | 语言侧可用范围 |
|------|---------|----------------|
| `Vector` | `Vector2` / `Vector3` / `Vector4` / `VectorN`（普通类，非静态类） | 需先构造实例再用其方法 |
| `Net` | `SocketClient` / `HttpWebClient` / `MqttClientWrapper` / `WebSocketClient` / `WebApiClient` / `WebApiServer` / `WebApiResponse` | 需先构造实例；`WebApiServer` 三种模式均可用，用法见下文 [Net](#net) |
| `Database` | `DatabaseLibBinding` | 连接/建表/命名参数增删改/`ExecuteScalar`/单表操作 `Table` 可用；宿主 ORM 的 `Insert`/`Update`/`Delete` 与 `QueryAll`/`QueryById` **仅供宿主 C#** |
| `Serialization` | `SerializationLibBinding` | MessagePack 读写均可用；Protobuf 需要 protoc 生成的类型，**仅供宿主 C#** |
| `MachineLearning` | `MachineLearningLibBinding` | 训练→评估→保存→加载的完整链路可用；训练产物是**不透明句柄** |

#### Net

`Net.WebApiServer` 在解释模式（`-f`）、IL 模式（`-il` / `-c`）与虚拟机模式（`-vm`）下
都支持同步语言回调，回调在所选后端中执行，不会回退到解释器。

- 构造：`Net.WebApiServer()` 或 `Net.WebApiServer(maxQueueSize)`（请求队列上限，默认 64）。
- 路由：`Get` / `Post` / `Put` / `Delete` / `Patch`，参数均为 `(path, handler)`。同一路径的不同方法可分别注册。
  重复注册报 `INVALID_OPERATION_ERROR`；处理器的参数签名或路径写法不合法报 `ARGUMENT_ERROR`。
- 路径参数写成 `{名称}`，必须占据完整的一段，如 `/users/{id}`。固定文字优先于参数，与注册顺序无关：
  `/users/me` 总是先于 `/users/{id}`。只有参数名不同的两条路径视为同一条。区分大小写，末尾斜杠有意义。
  中文和空格可以直接写在路径里；参数值中的 `%2F` 不会变成新的分段。
- 回调：可为具名函数、捕获闭包或导入模块函数，同步或异步函数均可，不能是泛型函数或生成器；
  首参数接收只读 `request`，后续参数必须带默认值（IL 委托形态要求恰好 1 个参数）。
- 请求：`request` 只读，提供 `Method`、`Path`（未解码）、`ContentType`、`Body`、`Json()` 和下列方法，返回值都是字符串：

  | 方法 | 说明 |
  |---|---|
  | `Param(name)` | 路径参数；路由没有声明该参数时报 `ARGUMENT_ERROR` |
  | `Query(name)` | 查询参数；不存在时为 `null`，同名多次出现取第一个 |
  | `Header(name)` | 请求头，名称不区分大小写；不存在时为 `null` |

  `Json()` 要求 `application/json`（可带合法 `charset` 参数）或 `*/*+json` 媒体类型，
  成功时返回语言字典；空体、非法 JSON、数组/标量根或超过 32 层嵌套返回 `400`，非 JSON 媒体类型返回 `415`。
- 响应：返回 `null` / 无返回值时为 `204` 空体；返回字符串时为 `text/plain; charset=utf-8`；
  其余标量、列表、数组、字典等按 JSON 返回。循环引用、非有限数、超过 32 层嵌套或不支持的对象返回通用 `500`。
  回调主动抛出的异常同样返回通用 `500`，不暴露内部消息；后续请求不受影响。
- 自定义响应：返回 `Net.WebApiResponse(status, body?, headers?)`。`status` 为 200 到 599；`body` 的转换规则与直接返回相同，
  204 和 304 不能带正文；`headers` 是字典，值为字符串，或字符串列表（如多个 `Set-Cookie`）。
  头的值只能包含可见 ASCII 字符和空格，不能设置 `Content-Length`、`Transfer-Encoding`、`Connection`。
  不合法时在构造处报 `ARGUMENT_ERROR`。响应对象可用 `Status` 读状态码，`Header(name)` 读响应头，
  `SetHeader(name, value)` 设置响应头并替换同名的旧值。
- 中间件：`Before(handler)` 在处理器之前执行，接收 `request`；`After(handler)` 在得到响应之后执行，接收 `(request, response)`。
  `Before` 按注册顺序执行，返回非 `null` 值时直接作为响应，跳过后续 `Before` 和处理器。
  `After` 按相反顺序执行，返回非 `null` 值时替换响应；提前返回和出错的响应同样会经过 `After`，`After` 自身出错返回 `500`。
  两者只对匹配到路由的请求生效，`Run` 之后不能再注册。
- 请求数据：`request.Set(name, value)` 保存、`request.Get(name)` 读取，只在当前请求内有效，不存在时为 `null`。
- 生命周期：`Run(host, port)` 绑定监听并阻塞处理请求（端口须在 `1..65535`），通常使用 `127.0.0.1`；
  `Stop()` 可重复调用以停止服务并释放端口，`Dispose()` 释放资源。请求体上限为 1 MiB，超限返回 `413`；
  未知路径返回 `404`，方法不匹配返回 `405`（带 `Allow`），队列满返回 `503`。
- 异步：处理器、`Before`、`After` 可以是异步函数，也可以返回任务，都会等任务结束再继续。
  **请求仍然逐个处理**：前一个请求完全结束后才开始下一个，因此异步不会提高吞吐量，慢请求会让后面的请求排队。
  处理器启动但没有等待的任务会与后续请求并行，此时读写同一个全局变量可能丢失更新。
- 停止：异步处理器执行时收到停止信号，最多再等 5 秒，超时返回 `503`；未结束的任务不会被取消。
  同步回调中的死循环无法中断。

```old8
import "Net"

app <- Net.WebApiServer()
app.Get("/health", (request) -> {
    return {"status": "ok"}
})
app.Post("/echo", (request) -> {
    return request.Json()
})
app.Get("/report", async (request) -> {
    await Task.Delay(100)
    return {"ready": true}
})
app.Get("/users/{id}", (request) -> {
    return {"id": request.Param("id"), "page": request.Query("page") ?? "1"}
})
app.Put("/users/{id}", (request) -> {
    return Net.WebApiResponse(201, request.Json(), {"Location": "/users/" + request.Param("id")})
})
app.Before((request) -> {
    if request.Header("Authorization") == null {
        return Net.WebApiResponse(401, {"error": "未登录"})
    }
    request.Set("user", "alice")
})
app.After((request, response) -> {
    response.SetHeader("X-App", "demo")
})
app.Run("127.0.0.1", 8080)
```

#### Database

```old8
import "Database"
conn <- Database.CreateInMemoryConnection("demo")
Database.OpenConnection(conn)
Database.ExecuteNonQuery(conn, "CREATE TABLE users (Id INTEGER PRIMARY KEY, Name TEXT)")
Database.ExecuteNonQuery(conn, "INSERT INTO users (Name) VALUES (@name)", {"name": "alice"})
n <- Database.ExecuteScalar(conn, "SELECT COUNT(*) FROM users WHERE Name = @name", {"name": "alice"})
```

- `CreateMySqlConnection(connectionString)` / `CreatePostgresConnection(connectionString)` 只构造连接包装对象，不立即连接或校验连接串（空字符串也可构造，返回非空对象）；建立连接在 `OpenConnection` 时进行，非法连接串或无法连接在此时报错。
- `ExecuteQuery` / `ExecuteNonQuery` / `ExecuteScalar` 的 `parameters` 可以传**语言字典**：
  绑定层把键统一转成字符串后交给 Dapper 做命名参数绑定，嵌套字典/列表递归规范化。
  注意 `ExecuteQuery` 返回的行是 `DapperRow`（只显式实现 `IDictionary<string, object>`）；
  运行时自 2026-12-13 起按条目 `Key`/`Value` 把它转换为语言字典，`rows[0]["Name"]` 可直接取值，
  只读泛型字典（`IReadOnlyDictionary<,>`）同样可转换。
- `Database.Table(conn, name, key = "Id")` 返回单表操作对象，创建时不访问数据库：

  | 方法 | 返回 | 说明 |
  |---|---|---|
  | `Insert(row)` | 主键 | 没有给出主键或主键为 `null` 时由数据库生成 |
  | `Update(row)` | 影响行数 | 必须包含主键和至少一个其他列，只更新给出的列 |
  | `Delete(key)` | 影响行数 | |
  | `Find(key)` | 字典或 `null` | |
  | `All()` | 字典列表 | |
  | `Where(condition, parameters?)` | 字典列表 | 见下 |

  `row` 是字典或类实例（取公开字段和属性，含继承的），值只能是字符串、数字、布尔值或 `null`。
  类实例的主键字段请声明为可空；默认值 `0` 会被当作真实主键插入。

  `Where` 的条件是字典时各项同时满足：值为 `null` 表示 `IS NULL`，值为列表表示 `IN`，空列表返回空结果。
  条件是字符串时原样作为 `WHERE` 之后的 SQL，值必须通过 `parameters` 传入，**不要把用户输入拼进字符串**。

  表名和列名会加引号，因此 PostgreSQL 区分大小写。读写会自动加入 `BeginTransaction` 开始的事务。
  不支持表关联、排序和分页，这些请用 `ExecuteQuery`，或在字符串条件中写 `ORDER BY`。

  ```old8
  users <- Database.Table(conn, "users")
  id <- users.Insert({"Name": "alice", "Age": 20})
  users.Update({"Id": id, "Age": 21})
  adults <- users.Where("Age >= @min", {"min": 18})
  names <- users.All().Map((row) -> row["Name"])
  ```
- 宿主 ORM 的 `Insert(orm, entity)` / `Update(orm, entity)` / `Delete(orm, entity)` 要求 entity 是
  **带 `[Table]` / `[Key]` 标注的宿主 CLR 类实例**；`QueryAll(orm, entityType)` / `QueryById(orm, entityType, id)`
  要求 `entityType` 是宿主 `System.Type`。语言侧的字典、列表、类实例与
  `TypeLangValue`/类型名字符串都**不是** CLR 类型，传进去会得到
  `ARGUMENT_ERROR`（消息里注明「仅供宿主 C# 调用」）。
  语言侧请改用上面的 `Database.Table`，或在宿主代码里调用这些入口。

#### Serialization

- `MsgPackSerialize(obj)` / `MsgPackSerializeToFile(obj, path)` / `MsgPackToJson(obj)` /
  `ProtobufSerialize(obj)` / `ProtobufSerializeToFile(obj, path)` / `DeepClone(obj)`
  可以直接传语言值（字典、列表、标量）。MessagePack 还接受类和记录的实例，写入公开字段与属性（含继承的），
  读回时是字典；`DeepClone` 不支持类实例。函数和循环引用报 `ARGUMENT_ERROR`。Protobuf 的被序列化对象必须是 protoc 生成的 `IMessage`，
  否则报「必须实现 IMessage 接口」。
- `MsgPackDeserialize(data)` / `MsgPackDeserializeFromFile(path)` 按数据自身结构还原：

  | MessagePack | 语言值 |
  |---|---|
  | 整数 | `Int`；超出 32 位范围时为 `Double`，绝对值超过 2^53 会损失精度 |
  | 浮点、布尔、字符串、空 | `Double`、`Bool`、`String`、`null` |
  | 数组 | `List`（列表、数组、元组写入后读回都是 `List`） |
  | 字典 | `Dictionary`；键只能是字符串、数字或布尔值 |
  | 二进制 | 字节列表 |
  | 时间戳 | ISO 8601 字符串 |

  `Char` 写入时是整数，读回也是 `Int`。数据损坏、不完整、末尾多余、嵌套过深或含其他扩展类型时报 `ARGUMENT_ERROR`。
- 上述两个函数的第二个参数 `targetType`，以及 `ProtobufDeserialize(data, targetType)` /
  `ProtobufDeserializeFromFile(path, targetType)` 的 `targetType`
  是宿主 `System.Type`（C# 的 `typeof(T)`），**语言侧无法构造**：
  `GetType("X")` 交给宿主时只是类型名字符串，不是 CLR 类型，调用会得到
  `ARGUMENT_ERROR`（消息里注明「仅供宿主 C# 调用」）。

#### MachineLearning

```old8
import "MachineLearning"
MachineLearning.InitMLContext(0)
data <- MachineLearning.LoadDataFromCsv("data.csv", true, ",")
parts <- MachineLearning.SplitData(data, 0.25)
model <- MachineLearning.TrainLogisticRegression(parts[0], "Label")
metrics <- MachineLearning.EvaluateBinaryClassification(model, parts[1], "Label")
MachineLearning.SaveModel(model, parts[0], "model.zip")
restored <- MachineLearning.LoadModel("model.zip")
```

- 二分类训练器（`TrainLogisticRegression` / `TrainFastTreeClassification`）在绑定层**规范化标签列**：
  `Boolean` 原样使用，数值按「非零即真」，文本按 `"true"`/`"false"` 解析。
  CSV 加载出的 `Single` 0/1 标签可直接训练，不再报
  `Schema mismatch for label column ... expected Boolean, got Single`。
- 所有训练方法（含回归与 KMeans）返回 **`MlModelHandle` 不透明句柄**，不再把
  `TransformerChain` 按集合展开成语言列表。语言侧只能观察其类型名
  （`PrintLine(model)` 输出 `MlModelHandle`），或把它原样传回
  `EvaluateBinaryClassification` / `EvaluateRegression` / `EvaluateClustering` / `SaveModel`；
  传其他值（如语言列表）会得到 `ARGUMENT_ERROR`。

返回 `Task` 的宿主方法（如 `WebApiClient.GetAsync`、`SocketClient.ConnectAsync`）立即返回任务，不自动等待。用 `await` 取得结果或失败原因：

```old8
request <- client.GetAsync("items")
response <- await request
// 或
response <- await client.GetAsync("items")
```

异步过程中的失败在 `await` 时抛出，`typeof(e)` 为宿主异常的类型名（如 `HttpRequestException`，超时或请求被取消为 `TaskCanceledException`），`e.Message` 为原消息。调用本身的参数错误仍立即抛出。返回 `ValueTask` 的方法不支持 `await`。

`SocketClient.ReceiveAsync` 按 UTF-8 流解码，拆分的字符可能暂时产生空字符串；`IsReadClosed` 表示已收到远端发送方向的 EOF，`IsConnected` 表示本地连接仍打开，EOF 不阻止本地发送。`MqttClientWrapper` 的异步事件按订阅顺序等待，订阅者失败时停止后续调用；显式断开的取消和错误会传播给调用方。

**`WebSocketClient` 处理函数**（三种模式均可用，可传 lambda、具名函数或 `async` 函数）：

| 方法 | 处理函数收到的参数 |
|------|------|
| `SetConnectedHandler`、`SetDisconnectedHandler` | 说明文本 |
| `SetTextMessageReceivedHandler`、`SetMessageReceivedHandler`（两者等价） | 字符串；空消息也会派发 |
| `SetBinaryMessageReceivedHandler` | 整数数组，每项 `0..255` |
| `SetErrorHandler` | 错误值，可读取 `Message`、`ErrorCode`；处理函数用 `throw` 抛出其他值时收到原值 |

- 每种事件只保留最后设置的处理函数，传入 `null` 取消。处理函数须能以一个参数调用，不能是泛型或生成器函数，否则报 `ARGUMENT_ERROR`；IL 模式还会拒绝带有额外默认值参数的函数，且不能识别生成器函数，其函数体不会执行。
- 处理函数在其他线程执行，与主脚本并行；消息逐条处理，`async` 函数结束后才处理下一条。
- 消息处理函数出错后停止接收，`IsConnected` 变为 `false`，并依次通知错误和断开处理函数；没有错误处理函数时，`DisposeAsync` 报告该错误。

`SendBinaryAsync(data)` 的 `data` 为 `0..255` 的整数列表或数组。`HttpWebClient.UploadFilesAsync(url, filePaths, parameterName?, additionalFields?)` 的 `filePaths` 为非空的字符串列表或数组，按顺序上传；`additionalFields` 为键和值都是字符串的字典。元素类型不符时报 `ARGUMENT_ERROR`，不做隐式转换。

`HttpWebClient` 未重写 `ToString()`，沿用宿主 `object.ToString()`：返回类型全名（`Old8Lang.NetLib.HttpWebClient`），三模式一致；传实参报 `ARGUMENT_ERROR`。

### 4.12 Gui

桌面 UI 模块，支持解释（`-f`）、IL（`-il` / `-c`）与 VM（`-vm` 及字节码往返）三种执行模式；命令行发行版内置 Avalonia 桌面适配器。普通脚本、模板列举与帮助不会初始化图形平台，只有调用 `Gui.Run` 才打开窗口。`Body` 与按钮动作由当前执行后端执行，无需在脚本中指定回调后端。独立持久化 IL 发行物与 Windows / Linux 真窗在各自完成独立验收前不声明支持。

```old8
import "Gui"

count <- Gui.State(0)

func Body() {
    return Gui.VStack([
        Gui.Text("点击次数 " + count.Get().ToStr()).FontSize(24),
        Gui.Button("加一", () -> { count.Set(count.Get() + 1) })
    ]).Spacing(12).Padding(24)
}

Gui.Run("Counter", Body)
```

| 入口 | 说明 |
|---|---|
| `Gui.Run(title, body)` | 在 GUI 主线程打开主窗口并等待它关闭；`body` 必须为零参数同步函数，每次刷新重新执行并返回一个 `Gui` 视图。主窗口关闭时其他窗口一起关闭；任一窗口出错时先关闭全部窗口，再在 `Gui.Run` 处以原异常信息抛出。禁止异步 `Body`、嵌套调用、同一进程第二次运行或已有桌面事件循环时调用。 |
| `Gui.OpenWindow(title, body)` | 打开另一个窗口，立即返回窗口对象；`body` 的要求与 `Gui.Run` 相同。对象提供 `Close()`（可重复调用）和只读的 `IsOpen`。只能在 `Gui.Run` 运行期间、渲染之外调用。 |
| `Gui.Text(text)` | 字符串文本视图；`.FontSize(n)` 仅用于文本视图，`n` 必须为正的有限数值。 |
| `Gui.Button(label, action)` | 按钮视图；`label` 为字符串，`action` 为零参数函数，可以是异步函数。 |
| `Gui.VStack(children)` / `Gui.HStack(children)` | 纵向 / 横向堆叠视图；`children` 为 `Gui` 视图数组 / 列表；`.Spacing(n)` 仅用于堆叠视图，`n` 必须为非负有限数值。 |
| `Gui.State(value)` | 创建状态，返回 `GuiState`。`value` 为字符串、布尔、有限数值，或由它们与 `null` 组成的列表、字典（最多嵌套 32 层）；`.Get()` 读取，`.Set(value)` 写入（类型须与初值一致，内容相同不刷新）。 |
| `Gui.State(value).Bind()` | 返回输入控件使用的绑定，仅用于字符串、布尔和数值状态。 |
| `Gui.TextField(hint, binding)` | 输入框，绑定字符串状态；只在文本实际变化时写回。 |
| `Gui.Checkbox(label, binding)` | 复选框，绑定布尔状态。 |
| `Gui.Select(options, binding)` | 下拉框，绑定字符串状态；`options` 为不重复的字符串列表。状态不在选项中时显示为未选择，状态不变。 |
| `Gui.Slider(min, max, binding)` | 滑块，绑定数值状态。状态超出范围时只影响显示，拖动后才写回。 |
| `Gui.Scroll(child)` | 可滚动区域，只有一个子视图。 |
| `Gui.Table(columns, rows)` | 只读表格；`columns` 为要显示的键，`rows` 为字典或类实例的列表，缺少的键显示为空。只绘制可见行。 |
| `.Padding(n)` / `.Key(id)` | 所有视图可用。`Padding` 要求非负有限数值；`Key` 要求非空字符串，且同一父级同级内唯一（重复键在刷新更新前报错）。 |

- 集合状态按值保存：修改取出的列表不影响状态，必须调用 `Set` 才会刷新。数组和列表取出时都是列表；空列表 `{}` 与字典可以互相写入。
- 没有单独的列表控件，用推导式生成子视图即可。`Gui.Scroll` 和 `Gui.Table` 放在 `Gui.VStack` 中时高度最多 320，其他位置填满可用空间。

```old8
items <- Gui.State(["买菜"])
func Body() {
    return Gui.VStack([
        Gui.Button("添加", () -> { items.Set([...items.Get(), "新任务"]) }),
        Gui.Scroll(Gui.VStack([Gui.Text(x) for x in items.Get()]))
    ])
}
```

- 异步按钮：等待期间界面可以继续操作；同一个按钮的上一次动作结束前，再次点击无效；不同按钮可以同时执行。
  窗口关闭后仍在执行的动作不会取消，`Gui.Run` 也不等待它，之后的错误只写警告。
- 任何线程都可以写状态：值立即生效，刷新转到界面线程。单次 `Get`、`Set` 是安全的，“读出、加一、写回”在并行时可能丢失更新。
- 多个窗口可以使用同一个状态，写入后都会刷新。

```old8
status <- Gui.State("空闲")

func Settings() { return Gui.Text("状态：" + status.Get()) }

func Body() {
    return Gui.VStack([
        Gui.Text(status.Get()),
        Gui.Button("加载", async () -> {
            status.Set("加载中")
            await Task.Delay(1000)
            status.Set("完成")
        }),
        Gui.Button("设置", () -> { Gui.OpenWindow("设置", Settings) })
    ])
}
```

- 视图描述不可变：修饰符返回新描述，原描述可继续复用；每次刷新重新执行 `Body`，同一事件内的多次状态写入合并为一次刷新。
- 控件按父级、类型、`Key` 与同级位置复用：被聚焦的输入框在文本提交、选择 / 光标变化及输入法组合期间遇到无关刷新时保持焦点与组合状态；焦点在输入框上时外部写入延后到失焦再应用。
- 渲染期间禁止创建或写入状态；已关闭会话忽略旧回调；回调错误停止后续事件并关窗。缺少桌面适配器时 `Gui.Run` 报明确错误（`未注册 Gui 桌面适配器`）。

### 4.13 Scope

官方按需作用域扩展模块（语言源码模块），三模式支持：

```old8
import "Scope"
PrintLine(4.Let((x) -> x + 1).ToStr())
```

导入后在当前执行会话作用域注册 `object` 扩展方法 `Let` 与 `Also`（行为与边界见 [3.15](#315-作用域扩展let--also)）。模块只在被导入的会话中生效，不写入进程级扩展表；未导入会话调用 `Let`/`Also` 报方法未找到。

### 4.14 Path（10 个）

| 方法 | 说明 |
|------|------|
| `Join(...)` / `Combine(...)` | 拼接路径片段，支持多个字符串实参或单个字符串列表/数组（最多 6 个顶层实参，列表会展开） |
| `Normalize(path)` | 统一分隔符并折叠 `.` / `..`，空串返回空串 |
| `DirName(path)` / `BaseName(path)` | 目录部分 / 文件名部分 |
| `Extension(path)` / `WithoutExtension(path)` | 扩展名（含点号）/ 去掉扩展名 |
| `IsAbsolute(path)` | 是否绝对路径（跨平台识别 `/`、`\` 与盘符） |
| `RelativeTo(path, basePath)` | 计算相对路径；`basePath` 为空时返回规范化路径 |
| `SeparatorText()` | 当前平台路径分隔符文本 |

### 4.15 Log（13 个）

| 方法 | 说明 |
|------|------|
| `Debug(message, fields?)` / `Info` / `Warn` / `Warning` / `Error` | 输出分级日志；`fields` 为字典或键值对序列，展平为 `key=value` 或 JSON `fields` |
| `SetLevel(level)` / `GetLevel()` | 最低级别：`debug` / `info`（默认）/ `warn` / `error` |
| `SetFormat(format)` / `GetFormat()` | `text`（默认）或 `json`（时间戳/级别/消息/字段） |
| `SetOutput(target)` / `GetOutput()` | `stdout`（默认）/ `stderr` / `none` 或文件路径（追加写入） |
| `IsEnabled(level)` | 指定级别是否达到当前阈值 |
| `Reset()` | 恢复默认配置 `info` + `text` + `stdout` |

配置按执行会话隔离（同一解释器/虚拟机会话共享，不同会话互不影响）；时间戳为 UTC ISO-8601。

### 4.16 Args（9 个）

`Args.Parse(args?, flags?, options?, positionals?)` 解析命令行参数并返回字典：
`flags`、`options`、`positionals` 三个分组字典，加上 `args`（全部位置参数）、`extra`（超出声明位置参数的部分）
以及按参数名直接写入的扁平键（`verbose=true`、`output="..."`、`input="..."`）。`args` 为 `null` 时取当前脚本运行期实参
（文件命令 `-f/-il/-vm/-execute` 后未识别的实参或 `--` 之后的实参）。

- 规格字符串：标志 `verbose|v`；选项 `output|o`、带默认值 `count|c=1`；位置参数 `["input", "output"]`。
- 支持 `--flag`、`--option=value`、`--option value`、`-f`、短标志组合（如 `-vq`）、负数作为位置参数与 `--` 终止符。
- 未知选项、缺少选项取值、给标志传值、非法规格均报 `ARGUMENT_ERROR`。
- 别名：`ParseArgs` / `ParseArguments`；帮助文本 `Help(programName, description?, flags?, options?, positionals?)` 及 `FormatHelp` / `GenerateHelp`；运行期实参读取 `GetArgs()` 及 `RuntimeArgs` / `Current`。
- 传入字典时可省略其余规格参数：`Args.Parse(["-v"], {"flags": ["verbose|v"], "options": ["name|n=default"], "positionals": ["file"]})`。

---

## 5. 资源管理

`using` 语句在块结束时自动调用对应的 `Dispose`：

```old8
// 形式 1：创建并管理
using mutex <- MutexCreate() {
    MutexLock(mutex)
    MutexUnlock(mutex)
}   // 自动 MutexDispose

// 形式 2：管理已有变量
ch <- ChannelCreate()
using ch {
    ChannelSend(ch, 123)
}   // 自动 ChannelDispose
```

支持自动释放的资源：`Mutex` `Semaphore` `AtomicInt` `Channel` `ReadWriteLock`
`CountDownLatch` `CyclicBarrier` `CancellationTokenSource` —— 即所有返回资源 ID 且配有
`XxxDispose` 的并发原语。用 try-finally 实现，异常时同样释放。

> **`await using`**：仅在允许挂起的异步函数内使用；资源须非空且提供零参 `DisposeAsync()` 并返回可等待任务。正常、异常、提前返回、跳转和取消都恰好等待释放一次，嵌套资源逆序释放；主体与清理同时失败抛 `AggregateError`（主体错误在前）。解释器与 VM 的清理等待沿用各自异步 worker 线程模型（VM 异步生成器在 `await` 处采用状态机挂起/续体恢复，不阻塞调用线程；解释器异步生成器步骤改用专用后台线程避免占用线程池）；IL 为原生异步状态机；边界见 [MODE_SUPPORT.md](./MODE_SUPPORT.md#候选语言扩展0117边界2026-12-23)。

---

## 6. 静态类（无需导入）

`Assert` / `TestRunner` / `Mock` / `TaskScheduler` 是内置静态类：直接写 `类名.成员(...)`，
不需要 `import`，也不需要先构造实例。

> **命名实参限制**：静态类的命名实参跨模式不一致——解释器会丢弃命名实参，
> IL/VM 只在部分入口生效。跨模式代码请使用**位置参数**；具体已知缺陷见 `changes/Todo.md`。

### 6.1 Assert 断言类

`Assert` 提供 24 个断言方法。失败时抛断言错误：解释器和虚拟机为 `AssertionError`，
IL 捕获到的语言值为 `ExceptionWrapper`（内部仍为 `AssertionError`）；三种模式都能被
`try/catch` 捕获。每个方法都可选传最后一个 `message` 参数覆盖默认错误信息。

| 方法（别名） | 参数 | 失败条件 |
|--------------|------|----------|
| `Equal` / `AssertEqual` | `expected, actual, message?` | 两值不相等 |
| `NotEqual` / `AssertNotEqual` | `notExpected, actual, message?` | 两值相等 |
| `True` / `AssertTrue` | `condition, message?` | 不为 `true`（非 bool 报 `TypeError`） |
| `False` / `AssertFalse` | `condition, message?` | 不为 `false`（非 bool 报 `TypeError`） |
| `Null` / `AssertNull` | `value, message?` | 不为 `null` |
| `NotNull` / `AssertNotNull` | `value, message?` | 为 `null` |
| `Greater` / `AssertGreater` | `value, other, message?` | `value <= other`（不可比较时报 `TypeError`） |
| `GreaterOrEqual` / `AssertGreaterOrEqual` | `value, other, message?` | `value < other` |
| `Less` / `AssertLess` | `value, other, message?` | `value >= other` |
| `LessOrEqual` / `AssertLessOrEqual` | `value, other, message?` | `value > other` |
| `Contains` / `AssertContains` | `text, substring, message?` | 字符串不包含子串 |
| `NotContains` / `AssertNotContains` | `text, substring, message?` | 字符串包含子串 |
| `StartsWith` / `AssertStartsWith` | `text, prefix, message?` | 不以 `prefix` 开头 |
| `EndsWith` / `AssertEndsWith` | `text, suffix, message?` | 不以 `suffix` 结尾 |
| `Matches` / `AssertMatches` | `text, pattern, message?` | 不匹配正则 |
| `ContainsItem` / `AssertContainsItem` | `collection, item, message?` | 集合不含 `item` |
| `NotContainsItem` / `AssertNotContainsItem` | `collection, item, message?` | 集合含 `item` |
| `Empty` / `AssertEmpty` | `collection, message?` | 集合非空 |
| `NotEmpty` / `AssertNotEmpty` | `collection, message?` | 集合为空 |
| `Length` / `AssertLength` | `collection, expectedLength, message?` | 长度不等于 `expectedLength` |
| `Throws` / `AssertThrows` | `action, message?` | 函数未抛异常；`action` 可为异步函数，见下 |
| `NotThrows` / `AssertNotThrows` | `action, message?` | 函数抛出异常；`action` 可为异步函数，见下 |
| `InstanceOf` / `AssertInstanceOf` | `obj, expectedType, message?` | 不是 `expectedType` 的实例 |
| `NotInstanceOf` / `AssertNotInstanceOf` | `obj, expectedType, message?` | 是 `expectedType` 的实例 |

```old8
Assert.Equal(2, 1 + 1)
Assert.True(true)
try {
    Assert.Equal(1, 2)
} catch e {
    PrintLine("caught:" + Type(e).ToStr())   // AssertionError
}
```

`Throws` / `NotThrows` 的 `action` 是异步函数，或返回一个任务（如 `() -> load()`）时，会等任务结束再判定。
`Throws` 中的断言失败会原样传播，不视为预期异常。

> 与 [2.6](#26-进程与执行) 的全局 `Assert(actual, expected)` 不是同一个 API：
> 全局版本只在解释器执行检查，IL/VM 直接返回 `true`。

### 6.2 TestRunner 测试运行器

| 方法 | 参数 | 说明 |
|------|------|------|
| `Describe` | `suiteName, suiteSetup` | 注册测试套件；`suiteSetup` 为无参同步函数，异步函数或返回任务的函数报 `ARGUMENT_ERROR` |
| `It` | `testName, testAction` | 注册单个测试；`testAction` 为无参函数，可以是异步函数 |
| `Test` | `testName, testAction` | 同 `It` |
| `Each` | `testName, cases, testAction` | 参数化测试：`cases` 的每组数据注册为一个独立测试 |
| `RunTest` | `testName, testAction` | 立即执行一个测试 |
| `RunAll` | — | 执行全部已注册测试，返回结果 |
| `RunSuite` | `suite` | 执行指定套件，返回结果 |
| `Clear` | — | 清空已注册的套件与测试 |
| `GetSuiteCount` | — | 已注册套件数（`int`） |
| `GetTestCount` | — | 已注册测试数（`int`） |
| `PrintSummary` | `results` | 打印结果摘要 |
| `PrintDetailed` | `results` | 打印逐项结果 |
| `RunAllWithReport` | — | 执行全部并打印报告 |
| `GetStatistics` | `results` | 返回统计字典 |

`It` / `Test` / `RunTest` 的函数是异步函数，或返回一个任务时，会等任务结束再判定通过与否，耗时包含等待时间。
没有超时限制，永不结束的任务会让测试一直等待。

```old8
TestRunner.Describe("加载", () -> {
    TestRunner.It("返回数据", async () -> {
        data <- await Load()
        Assert.Equal(3, data.Count())
    })
})
```

`Each` 中，某组数据是列表、数组或元组时展开为多个参数，其他值作为单个参数；要整体传入列表就再包一层。
每组单独执行、单独计时，参数个数不符记为该组失败。`cases` 为空报 `ARGUMENT_ERROR`。

```old8
TestRunner.Describe("数学", () -> {
    TestRunner.Each("加法", [[1, 2, 3], [2, 2, 4]], (a, b, sum) -> {
        Assert.Equal(sum, a + b)
    })
})
```

各组显示为 `加法 #1 [1, 2, 3]`，可以只运行其中一组，见 [CLI_GUIDE](./CLI_GUIDE.md#显式测试运行与测试事件)。

### 6.3 Mock 模拟对象

| 方法 | 参数 | 说明 |
|------|------|------|
| `CreateMock` | `name?` | 创建模拟对象 |
| `CreateMockWithReturns` | `name?, returnValues` | 创建并预设方法返回值 |
| `CreateStub` | `name?` | 创建桩对象 |
| `CreateSpy` | `name?` | 创建间谍对象 |
| `VerifyCalled` | `mock, methodName` | 断言方法被调用过 |
| `VerifyNotCalled` | `mock, methodName` | 断言方法未被调用 |
| `VerifyCallCount` | `mock, methodName, expectedCount` | 断言调用次数 |
| `VerifyCalledOnce` | `mock, methodName` | 断言恰好调用一次 |
| `VerifyLastCallArgs` | `mock, methodName, ...expectedArgs` | 断言最后一次调用的实参 |
| `StubReturns` | `stub, methodReturns` | 设置桩方法的返回值 |
| `GetCallSummary` | `mock` | 返回调用摘要 |
| `PrintCalls` | `mock, methodName` | 打印指定方法的调用记录 |

> 已知限制：验证失败当前抛宿主 `Exception`（语言级 `try/catch` 不可捕获）；
> IL 的 `CreateMock` 路径仍报 `RUNTIME_ERROR`；VM 的 `MockObject.Call` 尚未分派。
> 详见 `changes/Todo.md`。

### 6.4 TaskScheduler

`TaskScheduler.Default` 返回默认任务调度器，可传给需要调度器的 API。

### 6.5 `@test` / `@beforeEach` / `@afterEach` 与 `test` 子命令

`@test` 标记无参（可为 `async func`）测试函数，`@beforeEach` / `@afterEach` 标记同文件内每个用例前后运行的无参钩子；
装饰器不包装函数，只按执行会话登记。测试函数可用 `Assert` / `Mock` / `TestRunner`，失败会被记录并计入退出码。
`old8 test [--mode f|il|vm] [--filter 关键字] [文件或目录...]` 递归发现 `*_test.old8` / `*.test.old8`，逐文件执行并复用
`TestRunner` 输出详细结果与汇总，任一用例失败返回非零退出码。详见 [CLI_GUIDE](./CLI_GUIDE.md#test-子命令)。

---

## 附录：与旧版文档的主要差异

本次重建中，旧版 API_REFERENCE 被证实与实现不符的内容：

| 旧版写法 | 实况 |
|---------|------|
| `Length("Hello")` `Substring(s,0,2)` `ToUpper("hi")` `Trim` `Split` `Replace` `Contains` | 这些**全局函数不存在**，全部是实例方法：`s.Length()`、`s.Substring(0,2)`、`s.ToUpper()`… |
| `Abs(-5)` `Sqrt(16)` `Pow(2,3)` `Floor` `Max` | 全局形式不存在；用 `import "Math"` + `Math.Sqrt(...)` |
| `Count(arr)` `Add(lst,x)` `Remove(lst,x)` `Sort(lst)` `Reverse(lst)` `Contains(lst,x)` | 全局形式不存在；`arr.Count()`、`lst.Add(x)`、`lst.Sort()`… |
| `ToInt("123")` `ToDouble(...)` `ToBool(...)` | 全局形式不存在；`"123".ToInt()` 等实例方法 |
| `JsonParse` / `JsonStringify` | 实为 `JsonDeserialize` / `JsonSerialize` |
| `ReadFile` / `WriteFile` / `AppendFile` / `FileExists` / `DeleteFile` | 实为 `File.FileRead` / `File.FileWrite` / `File.FileAppend` / `File.FileExists` / `File.DeleteFile` |
| `File.Read` / `File.Write` / `File.Exists` / `File.GetSize` / `File.ReadLines` | 实为 `File.FileRead` / `File.FileWrite` / `File.FileExists` / `File.GetFileSize` / `File.FileReadLines` |
| `OS.GetPlatform` / `OS.SetEnv` / `OS.Exec` / `OS.GetCurrentDir` | 不存在；OS 只有 `OsInfo` 与 `OS.Process(code)`（`import OS` 后可用 `Process(code)`），环境变量用全局 `GetEnv(key)`，全局 `Exec(code)` 是仅解释模式执行的 Old8Lang 动态代码 |
| `Time.Now` / `Time.Format` / `Time.Diff` / `Time.Sleep` | 实为 `Time.GetLocalTime` / `Time.Format`（需 `DateTime`）/ 无对应项 / 用全局 `Sleep` |
| `Regex.Match` / `Regex.FindAll` / `Regex.Replace` | 实为 `Regex.RegexIsMatch` / `Regex.RegexMatches` / `Regex.RegexReplace`，且参数顺序为「输入, 模式」 |
| `Crypto.MD5` / `Crypto.SHA1` / `Crypto.AESEncrypt` | 实为 `Sha256Hash` / `Sha512Hash` / `AesEncrypt`（无 MD5/SHA1） |
| `CSV.Read` / `CSV.Write` | 模块名是 `Csv`，方法是 `ReadCsv` / `WriteCsv` |
| `Vector.Create` / `Vector.Add` / `Vector.Dot` | 模块注册的是 `Vector2/3/4/N` 类，无这些静态方法 |
| `Template.Render` | 模块名是 `TemplateEngine` |
| `MySQL.*` / `PostgreSQL.*` / `SQLite.*` / `ORM.*` / `Classification.*` / `Regression.*` / `Clustering.*` / `Predictor.*` / `MessagePack.*` / `Protobuf.*` / `HTTP.*` / `MQTT.*` / `Socket.*` / `WebAPI.*` | 这些**都不是模块名**；对应模块分别是 `Database`、`MachineLearning`、`Serialization`、`Net`。语言侧可用范围与宿主专用入口见 [4.11](#411-vector--net--database--serialization--machinelearning) |
| 全局反射函数 `GetClassName` / `GetClassMethods` / `HasMethod` / `HasField` 等 | 不存在；真实反射 API 见 [2.4](#24-反射) |
