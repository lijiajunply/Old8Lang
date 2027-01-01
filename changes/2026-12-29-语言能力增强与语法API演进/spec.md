# Old8Lang 语言能力增强与语法/API 演进规格说明

## 1. 背景与目标

Old8Lang 现已具备较完整的现代语言特性（`record`、`union`、`switch` 结构模式匹配、函数规约与不变量、`Result<T,E>`、`async scope`、`await using`、惰性/异步序列、`comptime`、`distinct`、DSL 块、GUI 等）。下一阶段的重点不是堆砌重复关键字，而是**补齐已有核心特性短板、理顺易混淆的语法与 API、补齐高频基础类型与工程标准库**。

本方案覆盖 6 个工作包（W1–W6）；已归档的 [Todo 遗留问题修复](../../archive/2026-12-29-Todo遗留问题修复/task.md) 与仍待实施的 [VM 性能优化达到原生 0.75 倍](../2026-12-29-VM性能优化达到原生0.75倍/task.md) 均不在本方案中重复规划。

---

## 2. 工作包范围与规格

### W1：Result 传播运算符重构（`<-?`）

- **目标**：将 Result 传播语法直接替换为赋值绑定运算符 **`<-?`**（`v <-? expr`、`v:T <-? expr`），同步与异步统一表达，消除 `?` 后缀与可空家族（`?.`/`?[`/`??`/`? :`/`T?`）的冲突，并清理 `ExpressionParser` 中的后缀 `?` 回退代码。
- **合法写法**：
  - `cfg <-? readConfig()`、`db:Db <-? connect(cfg)`、`raw <-? await fetchRaw(id)`（**异步无需对 `await` 加括号**）、`for i <-? init(); ...`
  - 右值支持任意完整表达式（含 `f()?.x`、`f()?[0]`、`cond ? a : b`、`-1`）。
- **明确决策**：
  - **直接替换**：旧写法 `v <- expr?` 直接移除，**不保留兼容，也不输出迁移提示**；按普通表达式/不完整三元语法错误处理。
  - 仅限单局部变量绑定，拒绝弃元 `_`、成员/索引、解构目标（解析期 `SYNTAX_ERROR`），其余上下文与运行期语义沿用既有三模式契约。

### W2：类与接口支持 `async func` 方法（含 `const` 支持矩阵核对）

- **目标**：三模式（解释器 / IL / VM）打通类、接口、Mixin、Record 中的 `async func` 声明、重写、分发与 `await obj.method()` 调用（对应遗留项 CMD-021）。
- **连带收益**：
  - `await using` 的 `DisposeAsync()` 可直接写为 `async func DisposeAsync()`（继续兼容返回任务的普通方法）。
  - 评估并在支持类/静态异步方法后补齐 `Result.CaptureAsync`（保留全局 `CaptureAsync` 兼容）。
  - 允许显式返回 `Result<T, E>` 的类/接口异步方法与 `<-?` 协同。
- **顺手收口**：核对 `const` 绑定在三模式下的行为与关键字/注解定位，补齐 `Docs/MODE_SUPPORT.md` 矩阵条目。

### W3：旧 API 现代化与并发入口收敛

- **标准库命名去冗余**：
  - 为带冗余模块前缀的老入口提供简洁一致的现代别名，例如：`File.Read` / `Write` / `Append` / `Exists` / `Delete`、`Regex.IsMatch` / `Match` / `Matches` / `Replace` / `Split`、`Math.PI` / `Math.E` 等。
  - **兼容策略**：保留原有 `File.FileRead`、`Regex.RegexIsMatch`、`Math.GetPi()` 等旧名一段时间，文档优先推荐新名。
- **并发 API 统一类/构造器入口**：
  - 为 `Mutex`、`Semaphore`、`Channel`、`ReadWriteLock`、`CountDownLatch`、`CyclicBarrier`、`AtomicInt` 提供与 `Lock`、`CancellationTokenSource`、`TaskCompletionSource` 一致的对象风格入口（支持 `using` 自动释放资源）。
  - 原有 C 风格全局并发函数保持向后兼容，文档标注推荐类入口。

### W4：新增基础数据类型——`Set<T>` 与 `Bytes`

- **原生 `Set<T>`（哈希集合）**：
  - 支持构造（如 `Set()`、`Set({1, 2, 3})`、`Set<int>()`）、`in` O(1) 成员判定、`Add`/`Remove`/`Contains`/`Clear`/`Count`/`ToList`、集合运算 `Union`/`Intersect`/`Except`/`SymmetricExcept`/`IsSubsetOf`/`IsSupersetOf`、`for x in s` 遍历、与 `.AsLazy()` 协同。
  - 支持三模式一致的相等、哈希与序列化边界约定。
- **原生 `Bytes`（字节序列）**：
  - 替代目前二进制接口使用 `0..255` 整数列表/数组的做法；支持从长度/字节列表/UTF-8 字符串/Hex/Base64 构造，支持索引、切片、`Length`、`Concat`、`ToUtf8String`、`ToHex`、`ToBase64`、`ToList`。
  - 与 `File`（二进制读写）、`Crypto`、`Net`（`WebSocketClient.SendBinaryAsync` 等）、`Serialization` 模块打通，旧整数列表入参保持兼容。

### W5：模式匹配轻量扩展（`or` 模式与形参解构）

- **`or` 模式（`|`）**：
  - 复用现有 `|` 符号，支持在 `switch` 分支及 `is` 匹配中写多选一模式（如 `case 1 | 2 | 3 -> ...`、`case LoadState.Empty | LoadState.Failed -> ...`）。
  - 约束：`or` 模式分支若包含变量绑定，所有分支必须绑定完全相同的变量名集合（首版可限定无绑定或同名同位置绑定，设计期明确并在解析期校验）。
- **函数/Lambda 形参解构**：
  - 支持在具名函数与 Lambda 形参位置直接解构元组与对象（如 `func dist((x1, y1), (x2, y2))`、`func greet({name, age})`），语义与现有赋值/循环解构保持一致，支持弃元 `_` 与类型注解。

### W6：工程标准库、测试体验与异步底座

- **高频工程标准库**：
  - **`Path` 模块**：跨平台路径 `Join` / `Normalize` / `DirName` / `BaseName` / `Extension` / `WithoutExtension` / `IsAbsolute` / `RelativeTo` / `Combine`。
  - **`Log` 模块**：结构化分级日志（`Debug`/`Info`/`Warn`/`Error`、级别过滤、结构化字段、可配置输出目标）。
  - **`Args` / `Cli` 模块**：命令行参数、标志（`--flag`/`-f`）、选项键值对与帮助信息解析。
- **装饰器驱动的测试体验**：
  - 结合现有装饰器语法与 `Assert` / `TestRunner` / `Mock`，支持 `@test`、`@beforeEach`、`@afterEach` 约定，并在 `apps/Old8Lang.App` 提供 `test` 子命令自动发现并运行测试文件。
- **解释器/VM 异步等待模型改进**：
  - 评估并优化解释器与 VM 中 `await using` 与异步生成器在等待释放/恢复时占用工作线程同步阻塞的问题，降低高并发异步场景下的线程池压力。

---

## 3. 明确不做

- 不引入管道运算符 `|>`（已有 `.AsLazy()` / `.AsAsync()` / `Scope` 链式能力，避免语法臃肿与重复入口）。
- W1 不保留 `v <- expr?` 兼容、不输出迁移提示，也不扩展为表达式级后缀 `?`。
- 不在本方案中重复规划已归档的 [Todo 遗留问题修复](../../archive/2026-12-29-Todo遗留问题修复/task.md) 与仍待实施的 [VM 性能优化](../2026-12-29-VM性能优化达到原生0.75倍/task.md)。

---

## 4. 总体验收标准

- 每个工作包均遵循 `AGENTS.md` 硬规则 1：先写契约用例，再按 **语法 → 解释 → IL → VM** 逐级验证，前一级不过不进下一级。
- 所有新增语法/关键字/上下文关键字均符合 `DEVELOPMENT_WORKFLOW §4.2` 的统一登记规范。
- 每次改动符合程序集分层边界（`Architecture` 测试通过）、零新增编译警告、按分级自检矩阵执行 `python3 tools/dev_check.py`。
- 同步更新 `Docs/Old8Lang_Grammar.md`、`Docs/Old8Lang.ebnf`、`Docs/MODE_SUPPORT.md`、`Docs/API_REFERENCE.md`、`Docs/CHANGELOG.md`。
