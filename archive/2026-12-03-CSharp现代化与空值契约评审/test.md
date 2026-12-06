# 评审验证记录

日期：2026-12-03。工作目录：仓库根。SDK：`dotnet --version` → `11.0.100`；目标框架仍是 net10.0。未用本机 SDK 版本推断项目语言版本。

## 解决方案构建基线

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -v:minimal
```

结果：退出码 0，0 错误、2 警告，耗时 9.40 秒。显式关闭增量跳过以取得实际编译诊断；`--no-restore` 使用现有依赖，不代表干净机器的还原验证。

| 文件 | 位置 | 诊断 |
| --- | --- | --- |
| Old8Lang.Runtime/Debugging/DebugValueAccess.cs | 211:44 | CS8604，IDictionary.Contains 键可能为 null |
| Old8Lang.Runtime/Debugging/DebugExpressionEvaluator.cs | 735:44 | CS8604，同上 |

## 测试工程 nullable 覆盖探测

```bash
dotnet build Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore --no-incremental -p:Nullable=enable -v:minimal
```

结果：退出码 0，0 错误、240 警告，耗时 9.03 秒。其中 Runtime 原有 2 条，Tests 新增暴露 238 条。命令行覆盖只用于探测，未修改 csproj。日志中编译输出与末尾汇总重复出现的诊断按“文件、行、列、代码、消息”去重。

| 诊断 | Tests 条数 |
| --- | ---: |
| CS8602 可能解引用 null | 106 |
| CS8600 可能为 null 的值转换为非空类型 | 94 |
| CS8604 可能传入 null 参数 | 14 |
| CS8625 null 传入非空引用类型 | 14 |
| CS8605 可能取消装箱 null | 9 |
| CS8601 可能赋值 null | 1 |
| 合计 | 238 |

详表见 [nullable-diagnostics.tsv](nullable-diagnostics.tsv)。这些是编译器诊断，未逐条判定为产品缺陷；故意传 null 的负向测试需另行分类。

## 语言版本与配置

```bash
dotnet msbuild Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj -getProperty:LangVersion,Nullable,TargetFramework
dotnet msbuild Old8Lang.Runtime/Old8Lang.Runtime.csproj -getProperty:LangVersion,Nullable,TargetFramework
```

实测 LSP 为 13 / enable / net10.0；Runtime 为 14.0 / enable / net10.0。全部 22 个 csproj 的静态扫描确认 Tests 为 annotations，其余为 enable。

## 覆盖与限制

使用 `git ls-files '*.cs'` 排除 archive 后分组扫描：生产 1,002 文件、Tests 639 文件、Benchmarks 39 文件，共 1,680 文件。正则统计仅用于寻找候选，人工核查支持 design.md 中的具体结论。

本次仅新增评审文档和诊断清单，未修改实现、未运行 xUnit 或四模式脚本、未运行性能基准。因此不声称功能/性能回归通过，也不将静态风险描述为已复现故障。后续实施按 plan.md 补行为、流分析和兼容性验证。

两条 Runtime 警告属于本次 NRT 评审范围，已在本 change 立项；未发现需另增到 changes/Todo.md 的无关测试故障。期间的外部 HttpWebClient.cs 修改不属于本次交付。


## 未使用变量等专项检查（2026-12-03 追加）

```bash
dotnet format style Old8Lang.sln --no-restore --verify-no-changes --diagnostics IDE0059 IDE0060 IDE0051 IDE0052 IDE0064 --severity hidden --report /tmp/old8-unused-format-report --verbosity minimal
```

退出码 2，表示 verify 检测到可修复诊断，未应用修复。报告包含 245 条诊断，涉及 158 个文件。

随后使用外置 globalconfig/targets 开启同样五条规则：

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -p:EnforceCodeStyleInBuild=true -p:CustomAfterMicrosoftCommonTargets=/tmp/old8-unused-review.targets -v:minimal
```

退出码 0，0 错误、247 警告（245 条指定 IDE 诊断 + 原有 2 条 CS8604），耗时 19.25 秒。IDE 清单与 format 报告按文件、行、列、规则核对完全一致；这比以文本引用计数猜测变量是否使用更可靠。IDE0064 没有命中，不代表反射场景都已证明安全。

外置配置已保存为本目录的 unused-code.globalconfig 和 unused-code.targets。后续可从仓库根复现（下方路径使用本次仓库实际绝对位置）：

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -p:EnforceCodeStyleInBuild=true '-p:CustomAfterMicrosoftCommonTargets=/Users/luckyfish/Documents/Project/RiderProjects/Old8Lang/changes/2026-12-03-CSharp现代化与空值契约评审/unused-code.targets' -v:minimal
```

本次只检查并记录，没有清理实现或运行功能测试。配置不是默认自动加载的项目规则。保留工作区外部修改 HttpWebClient.cs 和 TestFiles/CompilerTests/reflection_test.old8。

## 资源、异步与边界专项检查（2026-12-03 追加）

### 质量分析构建

```bash
dotnet build Old8Lang.sln --no-restore --no-incremental -p:CustomAfterMicrosoftCommonTargets=/tmp/old8-quality-review.targets -v:minimal
```

退出码 0，耗时 16.27 秒，0 错误、49 警告。新增 CA 规则诊断 47 条：CA2000 39 条、CA1068 7 条、CA2213 1 条，原有 CS8604 两条。生产代码 44 条、测试 3 条。警告按“文件、行、列、规则、消息”去重，详见 quality-diagnostics.tsv；未命中其余选定规则不等于已证明这些方面无风险。

实际启用的 11 条规则保存在 quality-review.globalconfig，复现导入文件为 quality-review.targets；二者不是默认项目配置。后续从仓库根重跑可将上方临时路径替换为本目录 quality-review.targets 的绝对路径。

### 本地边界复现

先在临时 .NET 10 项目直接 ProjectReference 当前 NetLib 进行探测，再保存并执行同等探针：

```bash
python3 changes/2026-12-03-CSharp现代化与空值契约评审/run-quality-probe.py
```

保存后的探针运行退出码 0，得到四项预期观察：

```text
CONFIRMED WebSocket pending receive disposal: InvalidOperationException
CONFIRMED TCP UTF8 boundary: expected=中 actual=���
OBSERVED TCP EOF state: bytes=0 IsConnected=True
CONFIRMED WebSocket empty text: expected_callbacks=2 actual_callbacks=1
Matched observations: 4/4 (3 defects and 1 EOF contract observation)
```

前三个确定缺陷分别为 runtime-quality.md 的 Q2、Q1、Q3；EOF 是 Q8 待定契约行为，不算第四个确定缺陷。探针退出码 0 表示成功复现当前异常行为，不表示功能正确或缺陷已经修复。

网络仅使用回环 TcpListener/WebSocket，无外部服务；操作等待设置了 5 秒边界，Python 为整体子进程设置 90 秒上限。Q2 使用反射注入未完成接收 Task，完成路径测试后才做最终清理；不是实际网络竞态压力复现。Q1 使用 bufferSize=1 确定性切开 UTF-8，Q3 使用真实握手并发送空文本与非空文本，等待正常关闭以避免依赖 Sleep。

MQTT 多订阅者、ML 对象释放、CLI 命令资源与取消吞没仅完成源码/官方契约核查，没有运行 broker、训练或资源泄漏压力测试；不把分析器所有权转移提示算成确认泄漏。没有修改生产源码或运行全量 xUnit/四模式脚本。

评审期间其他工作区变更（含 Docs/CHANGELOG.md、changes/Todo.md 和其他 change 文件）均保留，未由本轮修改。此轮发现都属于本轮扩展审查范围，记录到本 change；未执行出无关测试故障需要另加全局 Todo。

## 开发实测（2026-12-03）

- `dotnet build Old8Lang.sln --no-restore --no-incremental`：初批修改构建成功；随后 N2 修改带来三条可空警告，已沿原生构造器参数修正，需在最终构建重新核实。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter 'FullyQualifiedName~InteropNullContractTests|FullyQualifiedName~DebugExpressionEvaluatorTests|FullyQualifiedName~SourceContextWindowTests' --no-restore`：33 通过。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore`：7460 通过、3 跳过；此运行早于 WebSocket 空消息修改。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter 'FullyQualifiedName~WebSocketClientTests' --no-restore`：回环测试通过，覆盖空文本、空二进制、空最终分片及后续消息。
- WebSocket 测试首次编译因新增命名空间遮蔽既有 NetLib 引用而失败；改用 Libraries 命名空间后通过。

- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter 'FullyQualifiedName~SocketClientTests' --no-restore`：4 通过（包括 WebSocket 测试），覆盖 UTF-8 拆分和 EOF。
- 最终 `dotnet build Old8Lang.sln --no-restore --no-incremental`：成功，0 警告、0 错误。全量默认测试尚需在网络修改后重跑。

## 第二批开发实测（2026-12-03）

- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-restore`：7473 通过、3 跳过；该次运行包含网络、MQTT、ML 和集合互操作修复，早于生成器字段清理及新增的文件级 nullable 指令。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter 'FullyQualifiedName~AsyncGeneratorTests|FullyQualifiedName~SyncIteratorTests|FullyQualifiedName~InteropNullContractTests|FullyQualifiedName~SocketClientTests|FullyQualifiedName~MqttClientWrapperTests|FullyQualifiedName~ModelPredictorTests' --no-restore`：59 通过，覆盖生成器及新增行为。
- `dotnet build Old8Lang.sln --no-restore --no-incremental`：0 错误、0 警告，生产 nullable 门禁已启用；临时注入 CS8602 后 Core 构建如预期失败，探针已移除。
- 测试项目编译探针在 `#nullable enable` 下以 `Assert.NotNull` 收窄 `string?` 并将 nullable 警告视为错误，构建通过；探针已移除。
- 临时 nullable 消费者直接引用构建后的程序集：使用 `List<object?>` 的新契约编译通过；现有 `List<object>` 实参对 `ListLangValue` 构造函数产生 CS8620，在警告即错误配置下为源码不兼容，二进制签名不变。首次通过临时 ProjectReference 测试因临时目录下传递引用路径解析失败，后改用程序集引用完成验证。
- 本机 ML.NET 6.0.0 反射显示 `PredictionEngineOptions.OwnsTransformer` 默认值为 true；实现显式设为 false 后，以可观察 IDisposable 的 transformer 验证两次预测均未释放调用方模型。
- TCP 半关闭测试首次因在 Shutdown 后重新调用 TcpClient.GetStream 而失败，缓存 NetworkStream 后通过；这是测试夹具修正。

- 对解析、LINQ、列表方法、LSP profiler 和生成器执行筛选测试：1171 通过；本批清理保留了 IL 局部变量注册与资源释放动作。
- 对互操作、WebSocket 和类型转换执行筛选测试：106 通过，覆盖字典 null 值及释放接收期间不报告错误。
- 重跑显式未使用代码分析构建：0 错误、232 条去重 IDE 诊断（IDE0059 85、IDE0060 81、IDE0052 43、IDE0051 23）；原评审为 245 条。代码与测试均已变化，数量不能简单等同于逐条完成数；仍需逐项分类。此次统计后又对兼容性构造器显式丢弃保留参数，统计未重跑。

- 最新全量默认测试：7474 通过、3 跳过；运行早于后续 N4 初始化边界及 Try 注解调整。
- N4 初始化、枚举、生成器与 profiler 筛选：101 通过；包括 JSON 反序列化恢复会话，以及未初始化读取和非法 null 设置。这里保留公开无参构造与 setter，以免 required/init 改变既有调用及序列化方式；对象在读取必需成员前仍须完成初始化。
- 进一步筛选初始化、字节码序列化、调试、枚举、异步生成器：158 通过。包括空异步枚举器的 Current 边界及含 null 的指令数组序列化。
- `dotnet build Old8Lang.sln --no-restore --no-incremental`：Try 注解批次构建成功，0 错误、0 警告。外部 nullable 消费者成功分支直接读取两个 TryResolve 输出编译通过；失败分支未检查输出触发预期 CS8602。

- MessagePack nil、MessagePack 序列化及工厂筛选测试通过（见本批运行）；nil 对 string 和 int? 返回 null，对 int 抛 MessagePackSerializationException，覆盖接口、扩展、流、文件和反射绑定。
- nullable 外部消费者编译：检查 string? 返回值和接收 int 通过；未经检查直接赋给 string 在警告即错误下产生预期 CS8600。此公共注解变更可能使现有 nullable 消费者出现源码警告，但 CLR 签名未改变。

- 之后全量默认测试：7480 通过、1 失败、3 跳过。失败为 `PerformanceEvolutionTests.DetailedMonitoring_ShouldTrackFunctionAllocationAndMemoryHistory` 的 `TotalAllocatedBytes > 0`；筛选复跑仍失败（同次 58 项文件头测试通过）。此前两次全量通过，该性能采样问题已按仓库规则记入 `changes/Todo.md`，未作无关修复。
- 两个文件头测试文件启用 nullable 流分析，改用 `Assert.IsType<T>` 返回值；以 `WarningsAsErrors=nullable` 构建成功，相关测试 58 项通过（上述筛选运行）。

## 第三批开发实测（2026-12-04）

- 逐批迁移泛型集合、扩展方法、联合类型、装饰器、边界、预处理、LSP、VM 与序列化测试；相应筛选运行分别通过 26、215、109、28、81、35 和 43 项。测试通过 `Assert.IsType` / `Assert.IsAssignableFrom` 或先检查可空结果，未批量使用 null 抑制。
- 最后一次临时 `Nullable=enable` 测试项目重编译：0 警告、0 错误；随后测试工程正式改为 `Nullable=enable`，并将其纳入 nullable 警告即错误门禁。解决方案全量重编译成功，0 警告、0 错误。
- 在测试项目临时注入 CS8602，默认构建按预期失败；探针已移除。
- 对 .NET 原生方法数组参数新增 null 回归，修复前 `int?[]` 输入触发 InvalidCastException；修复后引用数组和可空值数组保留 null，非空值类型数组拒绝 null。互操作、模块和函数筛选测试 760 通过；补充边界后互操作/初始化/集合测试 38 通过。
- 对模块缓存与函数缓存的 Try 输出补条件保证并验证成功/失败和非法 C# null 输入；`ListToObjects` 明确接受 null 列表但拒绝 C# null 元素，语言 null 由 NullLangValue 表示。

- 项目正式开启完整 nullable 分析后的默认全量测试：7485 通过、3 跳过；此前曾出现的性能监控采样失败本次未重现，仍保留在全局 Todo 中。
- 独立宿主导出原生类，分别在解释、IL 和 VM 执行模块构造器并传入语言 null：3 项全部通过。该筛选运行在上述全量测试之后。

- C# 14 field 候选先检查 `_operand` 引用与反射，确认仅属性自身使用；改造后用测试核对 int → 字符串 → int → null 时整数缓存同步，字节码序列化、优化和 profiler 相关 75 项通过。Span 候选未建立热点和分配证据，因此未作性能改动。
- Try 契约补充：包加载、工作区符号、IL match 和静态类编译在成功时提供真实的非空输出；调试器成功结果允许语言 null，失败原因保证非空。模块符号、变量缓存等成功时可能保存 null，未错误添加非空保证；双输出互斥的解析结果也不对单一输出作虚假保证。

- Try 条件契约扩展后，函数调用、类型转换、工作区索引、调试及初始化筛选测试 1228 项通过；`out value!` 搜索在生产项目中无剩余命中。包加载、匹配、静态类、异步与工作区索引筛选测试 365 项通过。

- 生产 Try 契约继续排查发现 `out variable!` 掩盖了字典未命中的 null 输出：已修正捕获局部变量、内建类型名、符号缓存及 LSP 索引，并消除 DAP 地址解析中的抑制。相关函数、类型转换、调试及索引测试 1228 通过。
- 代表性未使用赋值与局部绑定进一步清理：解析器保留消费 token、IL/字节码生成保留有副作用的注册和定义操作，移除纯多余赋值或缩小变量作用域；解析、LINQ、异步、异常、语义分析、字节码和集合筛选测试 2459 通过、2 跳过。

- CodeGen 参数清理后：在 `Old8Lang.CodeGen` 目录执行 `dotnet run -- --preview`、`dotnet run --no-build -- generate-stubs --preview` 和 `dotnet run --no-build -- make-partial --dry-run` 均成功，未写入生成文件；首次从仓库根运行默认 preview 因相对配置路径不对失败，切换到指定目录后通过。

- 代码清理的测试用例进一步核查：类型转换 IL 测试保留生成动作并丢弃未用的 MethodBuilder，循环依赖测试只丢弃未用的返回项；成员访问测试为此前未断言的结果补充断言。相关筛选分别 44 和 18 项通过。成员访问新增断言首次错误预期为整数，实测带 string 返回注解的结果为字符串，修正期望后通过。

- 未使用私有方法排查发现函数缓存失效未接线：直接在 `VariateManager` 缓存一个绑定并重新设置后，修复前 `TryGetCachedFunction` 仍命中旧值。修复绑定写入、作用域进入/退出、作用域替换及管理器复用时的失效；相关缓存、闭包、函数及 Architecture 测试 352 项通过。`dotnet run --project Old8Lang.App -- -f TestFiles/InterpreterTests/test_function_reference_cache.old8` 通过。普通语言层的函数重绑定用例在修复前后均通过，不将其误称为已复现的语言层故障。

- 未使用代码分析重跑：181 条去重诊断（IDE0052 43、IDE0051 22、IDE0060 77、IDE0059 39），0 错误；其后又清理三条生产 IDE0059，尚待重测。
- 删除包兼容管理器未使用的项目根目录计算，以及数组解构中无效的类型名绑定（保留 token 消费）后，解析、VM 解构、函数缓存和包相关测试 37 项通过；新增解析测试包含有/无类型名、可空类型名与缺失类型名。

## 第四批开发实测与最终验收（2026-12-04）

- 未使用代码收尾前基线复跑（`unused-code.targets`）：113 条去重诊断（IDE0051: 11、IDE0052: 3、IDE0059: 22、IDE0060: 77）。
- IDE0059 全部 22 条（测试 10 + 基准 12）清理后，筛选运行涉及的 8 个测试类：126 通过、0 失败、0 跳过。
- IDE0051（11 条）与 IDE0052（3 条）清理后，筛选运行 LSP、VM 类型/边界/并发、Database 测试：704 通过、0 失败、0 跳过。
- IDE0060 全部私有/内部方法及基准内部入口参数（含 5 条级联暴露项）清理后，复跑 `unused-code.targets`：0 错误、剩余 30 条去重诊断全部为经核查保留的公开方法 `IDE0060`；`IDE0051`、`IDE0052`、`IDE0059`、`IDE0064` 及非公开 `IDE0060` 均为 0。
- 全量无增量重编译 `dotnet build Old8Lang.sln --no-restore --no-incremental -v:minimal`：0 警告、0 错误（耗时 6.15 秒，全部 22 个项目开启 `Nullable=enable` 与 nullable 警告即错误门禁）。
- 全量默认单元测试 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build`：7501 通过、0 失败、3 跳过（总计 7504，耗时 1 分 2 秒，含 Architecture 架构边界测试）。
