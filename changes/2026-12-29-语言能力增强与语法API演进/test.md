# 语言能力增强与语法/API 演进测试报告

## 实测环境与最终门禁

- 平台：darwin-arm64，.NET 10，Release 配置，`profile=default`、`gate=pr`
- 最终全量命令：`python3 tools/dev_check.py --tier full`
- 最终运行编号：`20270101T183717Z-842442fc`
- 结果：**通过**（退出码 0）

| 项目 | 通过/总数 | 失败 | 跳过 | 未登记失败 |
|---|---:|---:|---:|---:|
| Parser | 1566/1566 | 0 | 0 | 0 |
| Conformance | 6726/6726 | 0 | 0 | 0 |
| Runtime | 482/482 | 0 | 0 | 0 |
| Backends | 2269/2269 | 0 | 0 | 0 |
| Libraries | 298/298 | 0 | 0 | 0 |
| LanguageServer | 1014/1014 | 0 | 0 | 0 |
| Integration | 1236/1236 | 0 | 0 | 0 |

- 合计 13591 条测试数据行全部通过，`failedRows=0`、`knownFailureRows=0`。
- 契约报告：`conformance gate passed: 6726 tests, scenarios covered 4080/4082 (99.95%), gaps 0, defect-only 0, deferred 2`。
- 布局检查：0 条新增存量债务，132 个历史大文件在基线内。
- 覆盖登记历史校验通过；`MODE_SUPPORT` 绑定通过；Roslyn/Visitor 代码生成漂移检查通过（55 个文件无漂移）；编译 0 警告、0 错误。
- Docs/examples 全文本运行：`f` 模式 11/11 通过；`vm` 模式通过 10/11，1 项已标注不兼容（`api-globals.old8` 的 `Exec` 动态注入）；`il` 模式通过 9/11，2 项已标注不兼容（同上及 `api-testing.old8` 的 `Mock.CreateMock`）；失败 0。

## 已覆盖范围

本次自测覆盖 W1–W6 的全部交付内容：

- **W1 `<-?` Result 传播**：新运算符解析、合法右值（`await`、`?.`/`?[`、三元、负数、`for` 头）、非法左值拒绝、旧写法 `v <- expr?` 解析拒绝，以及解释器/IL/VM/字节码往返。
- **W2 类/接口 `async func` 与 `const`**：类、接口、Mixin、Record 的实例/静态异步方法，重写与接口分发，`DisposeAsync`/`await using`，`Result.CaptureAsync`，`const` 声明/参数/重写与删除拒绝。
- **W3 API 现代别名与并发类入口**：`File`/`Regex`/`Math` 新旧别名等价；`Mutex`/`Semaphore`/`Channel`/`ReadWriteLock`/`CountDownLatch`/`CyclicBarrier`/`AtomicInt` 对象入口的构造、方法、`using` 释放及 `select` 协作。
- **W4 原生 `Set<T>` 与 `Bytes`**：构造、集合运算、遍历/`.AsLazy()`/序列化；字节索引、切片、拼接、编码与 `File`/`Crypto`/`Net`/`Serialization` 互操作及旧整数列表兼容。
- **W5 `or` 模式与形参解构**：`switch`/`is` 多选一匹配、绑定集合校验、穷尽分析；具名函数、Lambda、方法、异步函数形参的元组/对象/列表解构与类型注解。
- **W6 工程标准库、`@test` 与异步底座**：`Path`/`Log`/`Args` 模块与运行期 `ScriptArguments`；`@test`/`@beforeEach`/`@afterEach` 会话隔离与 `old8 test` 子命令；VM 异步生成器非阻塞等待、取消清理回归，解释器异步生成器使用专用后台线程。

新增/迁移的契约测试包括：

- `tests/Old8Lang.Tests.Conformance/Language/Collections/SetAndBytesCrossModeTests.cs`
- `tests/Old8Lang.Tests.Conformance/Language/Classes/AsyncClassMethodCrossModeTests.cs`
- `tests/Old8Lang.Tests.Conformance/Language/ControlFlow/ConstBindingCrossModeTests.cs`
- `tests/Old8Lang.Tests.Conformance/Language/Concurrency/ConcurrencyClassEntrypointTests.cs`
- `tests/Old8Lang.Tests.Conformance/Language/Concurrency/AsyncResultPropagationScopeContractTests.cs`
- `tests/Old8Lang.Tests.Conformance/Language/PatternsQuery/OrPatternAndParameterDestructuringCrossModeTests.cs`
- `tests/Old8Lang.Tests.Conformance/Language/AsyncGenerators/AsyncGeneratorConcurrencyContractTests.cs`
- `tests/Old8Lang.Tests.Conformance/Api/ApiW6StdlibContractTests.cs`
- `tests/Old8Lang.Tests.Conformance/Api/ApiCliW6ContractTests.cs`
- `tests/Old8Lang.Tests.Conformance/Api/ApiW6TestDecoratorContractTests.cs`
- `tests/Old8Lang.Tests.Conformance/Api/ApiW3W4GeneratedContractTests.cs`
- `tests/Old8Lang.Tests.Integration/Cli/W6ExperienceTests.cs`

同时补齐了语法/API/场景维度清单、`scenario-dimensions.json`、`mode-support-bindings.json`、EBNF/Grammar/MODE_SUPPORT/API_REFERENCE/CLI_GUIDE/CHANGELOG 与 LSP 适配。

## 复审修复（第 1 轮）

针对独立审核提出的 8 项问题已全部修复并纳入上述全量结果：

- VM 异步生成器状态保存改为无损 `VmValue[]` 求值栈，修复表达式内 `await`（二元运算、多参调用、连续 `await`）丢栈崩溃；新增跨模式契约用例 `SYN-ERR-005-W6-EXPR-AWAIT`、`SYN-ERR-005-W6-MULTI`、`SYN-ERR-005-W6-BODY-OUTPUT`。
- `ExecutionSessionContext` 改用 VM 实例稳定的 `SessionKey`，同一 VM 的顶层脚本、回调与 `@test` 钩子共享 Log 会话，不同 VM/IL/解释器会话保持隔离；新增 `ApiCliW6ContractTests` 顶层 Log 配置在 `@test` 内可见的 f/il/vm 用例以及 `W6ExperienceTests` 三模式隔离回归。
- `Set<int>` 元素类型实参在解释器/IL/VM 统一传递并校验构造、`Add`、`Union`/`SymmetricExcept` 与参数数量；新增 `SYN-COL-011-T1` 负例/边界契约。
- `or` 模式结构类型绑定不再吞掉模式级 `|`，补通 `case a:int | a:string` 与 `if x is a:int | a:string`；新增 `SYN-PAT-007-N3` 三模式契约。
- 移除 `W6ExperienceTests` 的 `Performance` 分类并在 `file-layout.json` 登记非性能功能测试豁免，使 Log 隔离、VM 非阻塞等待与取消清理在默认档真实执行（本轮 Integration 实际执行 4 条）。
- `Bytes.Slice` 注册补到 2-3 参数并同步 `step` 参数名，清理文档中未实现的 `.ToHex(separator?)`；新增 `SYN-COL-012-SLICE` 三模式与命名参数契约。
- 形参对象解构字段类型注解支持泛型与可空类型（`{items: List<int>}`、`{name: string?}`）及泛型集合类型名大小写兼容；新增 `SYN-FN-011-N3` 三模式契约。
- 解释器异步生成器状态机改为每个生成器实例按需复用一个专用后台线程，随完成/取消释放，并显式传递 `ExecutionContext`；新增多元素并发与生成器体内输出契约验证。
- 顺手修正 `task.md` 现代别名兼容性文案；补充 `PlaygroundRunnerTests.SynchronousResult_IsNotRejectedAsAsync` 验证同步 `Result` 不再被异步预检误拒（Playground 146 项集成测试通过）。

## 已知限制与未验证事项

- 普通异步函数的 `await using` 在解释器、IL、VM 均可用；VM 异步生成器内的 `await` 与清理已改为挂起/恢复模型。解释器异步生成器中使用 `await using` 仍会触发既有运行期状态机降级问题（`__await_using_failed_*` 未定义），IL 异步生成器中使用 `await using` 仍受 Roslyn 异步迭代器编译限制；本次未修复、也未宣称支持这两种组合。
- 语言层 `async for` 在同步枚举器路径上仍需通过 `MoveNext()` 阻塞取元素；本次仅对异步生成器本身的等待/恢复做了非阻塞改造。
- 方案明确不做的内容保持不做：不引入管道运算符 `|>`；W1 不保留 `v <- expr?` 兼容、不输出迁移提示，也不扩展表达式级后缀 `?`。
- 当前改动全部保留在工作区，未提交、未推送、未合并；需等待独立审核后再完成交付。
