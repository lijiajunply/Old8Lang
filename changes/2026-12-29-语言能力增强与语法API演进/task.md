# Old8Lang 语言能力增强与语法/API 演进执行清单

> 状态：W1–W6 已实现并完成第 1 轮审核修复与全量复测，等待独立复审。

---

## M1 / W1：Result 传播运算符重构（`<-?`）
- [x] 盘点并迁移现有 Parser / Runtime / Conformance / Combinatorial Matrix 用例为 `<-?`
- [x] 新增正例：`v <-? await read()`、`v:T <-? expr`、`v <-? f()?.x`、`v <-? f()?[0]`、`v <-? cond ? a : b`、`v <-? -1`、`for i <-? init(); ...`
- [x] 新增负例：旧写法 `v <- expr?` 解析失败（无迁移提示）；`_ <-?`、`a.b <-?`、`a[0] <-?`、`[a, b] <-?`、`{a} <-?` 报 `SYNTAX_ERROR`
- [x] `Old8Lang.Core`：新增 `LangTokenType.ResultPropagationAssignment`（`<-?`）与一元负号前驱支持；核查清理 `ParserContext.IsInsideForHeader`
- [x] `Old8Lang.Syntax`：`StatementParser` 赋值分派与 `ParseSet` 支持 `<-?`，清理 `ExpressionParser` 后缀 `?` 回退/前瞻代码
- [x] 同步 `ResultPropagationExpression`、`ResultPropagationRuntime`、`ResultPropagationLowering` 及三后端文案
- [x] 逐级验证：Parser → 解释器 → IL → VM（含 `.o8c` 往返）
- [x] 适配 `Old8Lang.LanguageServer` 与 `vscode-old8lang` 高亮
- [x] 更新 `Old8Lang_Grammar.md`、`Old8Lang.ebnf`、`MODE_SUPPORT.md`、`CHANGELOG.md` 并通过 `dev_check.py`（`standard`）

---

## M2 / W2：类与接口 `async func` 方法 + `const` 矩阵核对
- [x] 编写类/接口/Mixin/Record `async func`、`async func DisposeAsync()`、类异步方法内 `<-?` 与 `async func init` 拒绝契约用例
- [x] 打通 Parser 与三后端（解释器 → IL → VM 及字节码往返）的类/接口异步方法调用
- [x] 评估并补齐 `Result.CaptureAsync` 静态入口（保留全局 `CaptureAsync` 兼容）
- [x] 核对 `const` 三模式行为并补齐 `Docs/MODE_SUPPORT.md` 矩阵条目
- [x] 更新文档并通过 `dev_check.py`（`standard`）

---

## M3 / W3：旧 API 现代化与并发类入口
- [x] 梳理 `File`、`Regex`、`Math` 等老模块冗余命名清单并编写新旧等价契约用例
- [x] 实现标准库现代别名（保留旧名向后兼容，文档优先推荐新名）
- [x] 实现并发类入口（`Mutex`、`Semaphore`、`Channel`、`ReadWriteLock`、`CountDownLatch`、`CyclicBarrier`、`AtomicInt`），支持 `using` 与 `select`
- [x] 更新 `Docs/API_REFERENCE.md`、`Docs/CHANGELOG.md` 并通过 `dev_check.py`（`standard`）

---

## M4 / W4：原生 `Set<T>` 与 `Bytes`
- [x] 编写 `Set<T>` 与 `Bytes` 跨模式契约用例
- [x] 在 `Old8Lang.Runtime` 实现 `SetLangValue` 与 `BytesLangValue` 及实例方法
- [x] 三后端打通 `Set` 的 `in`/遍历/`.AsLazy()` 及 `Bytes` 的索引/切片/拼接/`HostCollectionConverter` 互操作
- [x] 接入 `File`、`Crypto`、`Net`、`Serialization` 二进制接口（保留整数列表兼容）
- [x] 更新文档并通过 `dev_check.py --tier full`

---

## M5 / W5：`or` 模式（`|`）与形参解构
- [x] 编写 `or` 模式与函数/Lambda 形参解构的 Parser 与跨模式 Conformance 契约用例
- [x] 实现 `StructuralOrPattern` 解析、绑定约束校验、三后端匹配与 `StaticSemanticAnalyzer` 穷尽分析
- [x] 实现形参元组/对象解构前端降级与三后端验证
- [x] 适配 `Old8Lang.LanguageServer`、更新语法文档/EBNF 并通过 `dev_check.py`（`standard`）

---

## M6 / W6：工程标准库、`@test` 与异步底座
- [x] 新增 `Path`、`Log`、`Args` 标准库模块并在 `Modules.Official` / `Hosting` 注册，补全跨模式测试与文档
- [x] 实现 `@test` / `@beforeEach` / `@afterEach` 装饰器与 `apps/Old8Lang.App` `test` 子命令
- [x] 改进解释器与 VM 中 `await using` / 异步生成器的非阻塞等待模型并完成并发/取消回归验证
- [x] 全量验收 `python3 tools/dev_check.py --tier full`，撰写 `test.md` 并更新 `changes/Todo.md`
