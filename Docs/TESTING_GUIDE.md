# Old8Lang 测试指南

本文是 Old8Lang 测试相关约定的**唯一权威说明**：测试怎么跑、测试代码文件怎么写、测试结果往哪放，都以此为准。
代理（AI）在动手写测试前请先读本文件，不要凭记忆臆测。

相关文档：

- 语法本身的定义：[Old8Lang.ebnf](./Old8Lang.ebnf)、[Old8Lang_Grammar.md](./Old8Lang_Grammar.md)
- 开发流程（含新语法测试顺序的上下文）：[DEVELOPMENT_WORKFLOW.md](./DEVELOPMENT_WORKFLOW.md)
- 代码规范与提交规范：[DEVELOPMENT_WORKFLOW.md §9-§10](./DEVELOPMENT_WORKFLOW.md#9-代码规范)

---

## 1. 单元测试（xUnit）

测试项目是 `Old8Lang.Tests`，使用 xUnit。

```bash
# 跑全部单元测试（默认档，已自动排除性能用例，见 1.1）
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj

# 按测试全名筛选
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~TestName"
```

### 1.1 性能/并发用例分档

断言墙钟耗时、GC/内存占用，或用 `Sleep` 同步线程的用例，与其他用例并行时会因 CPU 资源争抢而抖动。
这类用例必须显式标记：

```csharp
[Trait("Category", "Performance")]
```

**例外：关键场景的「粗阈值」用例**用 `Category=PerformanceSmoke`，它们同样断言耗时与分配量，
但阈值放到实测值的 5~10 倍，只拦截灾难性退化（掉回慢路径、重复分配等），
因此可以留在默认档里先于 BenchmarkDotNet 挡住明显退化。示例见
`Old8Lang.Tests/VirtualMachine/Performance/VMPerformanceSmokeTests.cs`。

它们被拆成三档，由 `Old8Lang.Tests/` 下的两个 runsettings 控制：

| 档位 | runsettings | 过滤条件 | 如何启用 |
|------|-------------|----------|----------|
| 默认档 | `default.runsettings` | `(Category!=Performance)\|(Category=PerformanceSmoke)` | 无需额外参数，已通过 csproj 的 `RunSettingsFilePath` 自动生效 |
| 性能档 | `performance.runsettings` | `(Category=Performance)\|(Category=PerformanceSmoke)` | 必须显式传 `--settings` |

```bash
# 默认档：普通 dotnet test / --filter 即为这一档（含 PerformanceSmoke）
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj

# 性能档：跑 Category=Performance（含 PerformanceSmoke）的用例
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings

# 性能档里再挑单个用例
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --settings Old8Lang.Tests/performance.runsettings --filter "FullyQualifiedName~TestName"
```

> **容易踩的坑**：`--filter` 与 runsettings 里的 `TestCaseFilter` 是 **AND** 关系。
> 所以在默认档下用 `--filter` 指定一个性能用例，结果是**匹配不到任何测试**，而不是报错。
> 想跑性能用例，必须带上 `--settings Old8Lang.Tests/performance.runsettings`。

内存测试应分开验证结果、分配和可回收性：全进程 `GC.GetTotalMemory` 的前后差值可能为负，
不能用净增量必须大于零来证明分配正确或发生泄漏。同步工作负载可预热后用
`GC.GetAllocatedBytesForCurrentThread` 记录执行分配量（不包含其他线程）；先校验完整结果，
再用明确存活根检查 GC 后的结果，用隔离方法返回弱引用检查失去根后的可回收性。

---

## 2. 测试用 Old8Lang 代码文件（`.old8`）

### 2.1 文件规范

- 扩展名必须是 **`.old8`**。
- 必须符合 Old8Lang 语法，以 [Old8Lang.ebnf](./Old8Lang.ebnf) 为准。
- 注释用 **`//`**，不是 `#`。
- 用 `PrintLine` 打印结果，方便人工核对。
- **期望失败的用例**：在文件**最后一行**写 `error`（大小写不敏感）。
  测试脚本会用 `tail -n 1 | grep -i error` 判定该用例「应当失败」，从而把「非零退出码」视为通过。
- **共享文件契约套件**（`TestFiles/Conformance/`）：仍遵守以上约定，并且每个文件必须在同目录 `manifest.json` 登记
  入口、期望 stdout / 错误阶段与行号、依赖资源；末行 `error` 继续表示「应以非零退出码失败」。
  未登记为入口的 `.old8` 只作依赖资源，不会被单独执行。

### 2.2 目录归属

按测试的模式放到对应目录：

| 测试类型 | 目录 | 运行方式 |
|----------|------|----------|
| 语法测试 | `TestFiles/SyntaxTests/` | `-s` |
| 解释模式测试 | `TestFiles/InterpreterTests/` | `-f` |
| IL 模式测试 | `TestFiles/CompilerTests/` | `-il` |
| 虚拟机模式测试 | `TestFiles/VirtualMachine/` | `-vm` |
| 共享文件契约 | `TestFiles/Conformance/` | `run_conformance_tests.sh` + xUnit 文件桥接 |

专项用例已并入模式目录：
`InterpreterTests/Profiler/`（性能分析）、`InterpreterTests/Verification/`（三模式一致性）、
`VirtualMachine/legacy/`（原 `VMTests/`）、`VirtualMachine/bytecode/`（原 `BytecodeTests/`）。
`ManualTests/` 存放**刻意不接入 CI**的调试器（`Debugger/`）与 extern（`Extern/`）用例，只能手动运行。
每个目录都有一份自己的 `README.md`，写明用例数量、入口文件和运行方式，动手前先看一眼。

---

## 3. 运行测试

### 3.1 单个测试文件

```bash
# 语法测试（只解析，不执行）
dotnet run --project Old8Lang.App -- -s <path-to-test-file.old8>

# 解释模式测试
dotnet run --project Old8Lang.App -- -f <path-to-test-file.old8>

# IL 模式测试（-c 是 -il 的等价别名）
dotnet run --project Old8Lang.App -- -il <path-to-test-file.old8>

# 虚拟机模式测试
dotnet run --project Old8Lang.App -- -vm <path-to-test-file.old8>
```

加 `-d` 可打开调试输出（Token 流、AST、IL 生成步骤、作用域变化等），也可以配合 `--log-level debug|info|warning|error`。

### 3.2 整套测试脚本

`TestFiles/` 下有一组驱动脚本，**需要先 `cd TestFiles`** 再运行：

```bash
cd TestFiles

./run_syntax_tests.sh                    # 语法测试
./run_interpreter_tests.sh               # 解释模式测试
./run_compiler_tests.sh                  # IL 模式测试
./run_vm_tests.sh                        # 虚拟机模式测试（递归扫描 VirtualMachine/ 及 legacy/、bytecode/）
./run_comprehensive_compiler_tests.sh    # IL 模式综合套件
./run_conformance_tests.sh               # 共享文件契约（按 manifest.json 校验 stdout / 错误阶段与行号）
```

每个脚本会逐个跑目录下的 `.old8` 文件、按 2.1 的 `error` 约定判定通过与否，最后汇总 passed/failed。CI 中会调用其中的语法、解释、IL 与 VM 套件。

### 3.3 共享文件契约与组合覆盖（P4）

`TestFiles/Conformance/` 是跨模式共享的「文件契约」套件，真值源是同目录的 `manifest.json`：

- **入口与资源分离**：manifest 的 `entries` 逐个声明入口文件、覆盖模式（`-f`/`-il`/`-vm`）、
  期望 stdout 或错误阶段/错误码/行号、依赖资源与 `observedFiles`；`resources` 只作依赖，不单独执行。
  未在 manifest 登记为入口的 `.old8` 一律视为资源。
- **两套执行入口共用同一份期望**：`run_conformance_tests.sh` 用 CLI 逐条校验（IL/VM 的计时横幅会先归一化），
  xUnit 侧 `FileConformanceBridgeTests` 把 manifest 转成 ConformanceCase 走三模式运行时；
  两边都不另写期望值。
- **错误行定位**：期望失败的入口用「错误阶段 + 错误码 + 行号」声明，末行 `error` 仍表示应以非零退出码结束；
  行号断言用于验证解析器/后端把错误定位到正确位置。
- **组合覆盖**：`PairwiseGenerationTests` 用固定随机种子做受限成对组合（当前维度：接收者类型 × 元素类型 × 容器长度），
  期望值由 C# 侧独立计算，失败输出包含种子、组合元组和最小化后的 `.old8` 复现路径。

### 3.4 CI 分层与过滤（P5）

| 入口 | 触发 | 内容 | 产物 |
|------|------|------|------|
| `.github/workflows/conformance-gate.yml`（fast） | PR、push `master`、手动 `tier=fast` | Release 构建 → `Category=Conformance` xUnit（含文件桥接）→ `TestFiles/Conformance/run_conformance_tests.sh` → 覆盖门禁脚本 | `TestResults/**/*.trx`、`conformance-artifacts/` |
| 同上（full） | 每周 schedule、手动 `tier=full` | fast 全部内容 + 语法 → 解释 → IL → VM 四套文件套件 | 同上 |
| `.github/workflows/ci-cd.yml` | tag push | 发布验收：全量 xUnit + 四套文件套件 + 共享文件契约 | `ci-artifacts/` 与 TRX，不写 `Reports/` |
| `.github/workflows/performance-regression.yml` | PR（`PerformanceSmoke`）、nightly | 性能分档沿用既有规则 | TRX 与基准输出 |

门禁脚本 `Old8Lang.Tests/Conformance/Tools/conformance_report.py` 在下列情况返回非零：

- TRX 发现用例数为 0、存在失败或 Skip（环境项必须声明为契约，不能靠 Skip 计通过）；
- 清单 `summary` 计数与 `entries` 不一致、状态非 `Mapped*`、`mappedCases` 指向不存在的
  `CaseId` 或声明方法（悬空映射）；
- `TestFiles/Conformance/manifest.json` 中文件缺失或未登记、入口依赖未进 `resources` 总表、
  success 缺 `stdout`/`expectedFiles`、error 缺 `stage`+错误码或末行 `error`；
- 未预期跨模式差异由 xUnit 侧的差分比较直接判失败，脚本不重复执行用例。

Trait 过滤规则：

- 批次：`--filter "Category=Conformance&Phase=P2Syntax"`，`Phase` 取值
  `P1SelfTest` / `P1Pilot` / `P2Syntax` / `P3Api` / `P4Files` / `P4Combinatorial` / `P4HighRisk`；
- 语法族/API 族：按命名空间过滤，如 `--filter "FullyQualifiedName~Conformance.Syntax.Operators"`；
  具体 Feature/API 维度记录在用例的 `FeatureIds` / `ApiIds` 与两份 catalog 中，不再重复做成 Trait；
- 性能沿用 `Category=Performance` / `PerformanceSmoke`；默认 `default.runsettings` 已排除 Performance，
  环境依赖用例在套件内声明（缺失时排除出默认 Theory 并列入未执行清单），不会与 runsettings 叠加成零匹配。

---

## 4. 新语法的测试顺序

新增语法时，测试必须按下面的顺序逐级推进，前一级没过就不要进下一级：

**语法测试 → 解释模式 → IL 模式 → 虚拟机模式**

完整的新语法开发流程（含文档更新与单元测试）见 [DEVELOPMENT_WORKFLOW.md](./DEVELOPMENT_WORKFLOW.md#1-新功能新语法添加流程)。

### 4.1 新增语法/API 必须补的清单与用例

Conformance 套件是语法/API 契约的唯一登记处，新增或修改公开行为时同步补齐：

| 变更 | 必须补什么 | 落点 |
|------|------------|------|
| 新语法规则 | 特性条目（ID、来源锚点、`modeExpectation`、适用场景） | `Old8Lang.Tests/Conformance/Catalog/syntax-catalog.json` |
| 新全局函数/实例方法/模块方法 | API 条目（ID、签名锚点、`modeExpectation`、场景维度） | `Old8Lang.Tests/Conformance/Catalog/api-catalog.json` |
| 行为用例 | `ConformanceCase`：正常例断言值/输出/副作用，边界例写入现有特性或新建条目，负例用 `ExpectError(stage, errorCode, line)` | `Old8Lang.Tests/Conformance/Syntax/<族>/` 或 `Api/<族>/`，`FeatureIds`/`ApiIds` 指向上表 ID |
| 跨模式共享文件用例 | 入口 `.old8` + `manifest.json` 的 `entries`/`resources` 登记（见该目录 README） | `TestFiles/Conformance/` |
| 既定模式差异 | `ModeOverrides` + `differenceDocAnchor` 指向 `Docs/MODE_SUPPORT.md` 的具体锚点；已知产品缺陷用 `KnownDefectLink` 并记 `changes/Todo.md` | 用例定义处 |

必跑检查：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "Category=Conformance"`、
`cd TestFiles/Conformance && ./run_conformance_tests.sh`、
`python3 Old8Lang.Tests/Conformance/Tools/conformance_report.py --trx <trx> --output <dir>`。
清单出现悬空映射、用例发现数为 0、Skip 或未声明差异时，门禁直接失败。

---

## 5. 测试报告

**测试结论要落到对应 change 的 `test.md` 里**，不再往 `Reports/` 新建报告文件。

- 有 change 文件夹（长期开发）：写到 `changes/<日期>-<简述>/test.md`，同一 change 的多次实测按时间顺序追加。
- 没有 change 文件夹（单点小改动）：在当次回复里给出「命令 + 结果 + 结论」，不单独建报告文件。
- 格式：Markdown，包含运行命令、通过的用例、失败项与原因、结论。
- 历史报告已归档到 `archive/Reports/`；`Reports/` 目录现在只作 VM 性能基准的输出目录（由 `Old8Lang.Benchmarks` 写入）。

另外：

- 测试中发现**与本次测试内容无关**的其他错误，不要顺手改，记录下来留到 `changes/Todo.md` 里。
- 测试用 `.old8` 文件如果已经不再使用，**及时删除**，不要留在仓库里。

---

## 6. 覆盖率

```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --collect:"XPlat Code Coverage"
```

新功能建议至少 80% 覆盖率；Bug 修复必须补回归测试。
