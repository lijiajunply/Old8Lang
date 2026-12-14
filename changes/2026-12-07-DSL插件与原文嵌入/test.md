# 测试报告

日期：2026-12-13（UTC，运行当天；Sonqelra 环境专项于 2026-12-14 补充）。状态：通用核心、三后端、包加载、`build-dll` 产物引导与 Sonqelra 包依赖适配均已实现并实测。Sonqelra 适配采用包依赖集成：适配插件不引用相邻仓库源码，运行时从插件包目录解析 Sonqelra DLL。

## 1. 结论

- 原文嵌入 DSL 表达式 `dsl <id> """…"""`、宿主私有插件目录、项目插件配置与包解析、运行时统一分发已落地。
- 解释、IL、VM 三端使用同一 `DslRuntime` 分发；IL 与 VM 均无解释器回退路径。
- 插件工厂实现 `IDslPluginModuleProvider` 时，导出模块随插件自动注册；普通 `import` 后三模式与产物一致。
- `build-dll` 可执行产物嵌入插件包依赖，在全新进程按已还原包引导宿主与插件；运行时不读取 `o8package.json`。
- Sonqelra 适配插件（`libs/Old8Lang.SonqelraDsl`）按包依赖形态实测：解释/IL/VM 摘要与导出一致，
  默认导出基于源文件目录、显式导出可覆盖，`-compile`/`-execute` 可重载，正文与导入文件诊断均映射到真实位置。
- 宿主从插件包目录解析普通依赖 DLL；契约程序集仍只使用宿主身份，不从包目录加载。
- 默认档 Release 门禁通过（exit 0），七个可发现测试项目全部为 0 失败；Conformance 报告门禁通过且计划/证据/TRX/场景清单无差异。

## 2. 环境与门禁命令

- 平台：macOS arm64（`darwin-arm64`），.NET 10.0，Release。
- 默认档全量门禁：

```bash
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

结果：exit 0，runId `20261214T001039Z-f1535c0e`，产物目录 `tests/artifacts/20261214T001039Z-f1535c0e/`。
构建阶段 `Build succeeded. 0 Warning(s) 0 Error(s)`。

中间过程：本轮第一遍全量门禁有 3 条既有网络用例（`HttpWebClientTests`，访问公网 `jsonplaceholder.typicode.com`）因 5 秒超时失败，与本任务无关，已记入 `changes/Todo.md`；隔离重跑该组 5/5 通过后，全量门禁重跑得到上述绿色结果。

| 项目 | 总数 | 通过 | 失败 | 跳过 |
|---|---:|---:|---:|---:|
| Parser | 1057 | 1057 | 0 | 0 |
| Conformance | 1035 | 1035 | 0 | 0 |
| Runtime | 285 | 285 | 0 | 0 |
| Backends | 2488 | 2486 | 0 | 2 |
| Libraries | 144 | 144 | 0 | 0 |
| LanguageServer | 563 | 563 | 0 | 0 |
| Integration | 176 | 176 | 0 | 0 |

Backends 的 2 个 Skip 是既有用例（`ErrorHandlingRetainedTests.cs` 中无法安全捕获的栈溢出场景），与本任务无关，本次未新增 Skip。
`knownFailures`、`failures`、`infrastructureErrors` 均为空。

## 3. 四级顺序（语法 → 解释 → IL → VM）

| 级别 | 证据 | 结果 |
|---|---|---|
| 语法 | `DslRawBlockParserTests`（含原文保真、CRLF、空正文、未闭合、开启行布局、正文中的 `#` 文本、禁用分支不产生块、旧 `dsl` 标识符回归） | 12/12 通过 |
| 语法 | 进程级 `-s`：插件配置无效且包未安装时仍退出 0 并输出 `Syntax Test Result` | 通过 |
| 解释 | Conformance N1–N3、E1–E4 的 Interpreter 模式证据行 | 7/7 通过 |
| IL | Conformance 同上用例的 Il 模式证据行；`Il_CompileDoesNotExecuteDsl_ExecutionCreatesOneInstance` | 8/8 通过（编译期 0 次执行，执行期 1 次） |
| VM | Conformance 同上用例的 Vm 模式证据行；`Vm_CompileDoesNotExecuteDsl_SerializedBytecodeStillExecutes`、`Vm_LoopExecutesPluginOncePerIteration` | 9/9 通过（序列化重载后仍执行，循环 3 次执行 3 次） |

补充：Conformance E5（闭合行引号数量不匹配）在三种模式下均由 Parse 阶段报 `SYNTAX_ERROR` 与「未闭合」。DSL 契约证据共 8 个用例 × 3 模式 = 24 行，全部 `Passed`。

## 4. 聚焦 DSL 测试（Release，`--no-build`）

| 项目 | 过滤条件 | 结果 |
|---|---|---|
| Parser | `FullyQualifiedName~DslRawBlockParserTests` | 12/12，31 ms |
| Runtime | `FullyQualifiedName~Dsl` | 19/19，24 ms |
| Backends | `FullyQualifiedName~Old8Lang.Tests.Backends.Dsl` | 3/3，77 ms |
| Integration | `FullyQualifiedName~Dsl` | 21/21（13 包加载 + 8 CLI 进程级），1 s |

Runtime 19 条覆盖：目录注册/查找、空目录、重复 DSL/插件 id、契约主版本不匹配、冻结后拒绝注册、两宿主同名 DSL 隔离、缺失插件定位、结果包装身份、每次求值新建执行实例、插件异常行列映射、CLR 异常包装、空结果/空执行无效结果、跨插件/跨宿主解包拒绝、宿主上下文缺失、宿主上下文分发、源文件目录与无文件回退。

### 4.1 Sonqelra 环境专项（`EnvironmentRequired`）

机器需存在已构建的相邻 Sonqelra 仓库（默认 `../Sonqelra`，可用 `SONQELRA_HOME` 覆盖）。测试把
`Old8Lang.SonqelraDsl.dll` 与 `Sonqelra.Lang/Core/Backends/Tablature.dll` 组装成
`packages/Old8Lang.SonqelraDsl@0.1.0/`，验证适配插件不引用 Sonqelra 源码时仍能按包依赖运行。

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj \
  -c Release --no-build --settings tests/RunSettings/environment.runsettings \
  --filter "FullyQualifiedName~SonqelraDslIntegrationTests"
```

结果：6/6 通过（约 1 s）。

- 三模式（`-f`/`-il`/`-vm`）从工作子目录运行 `../main.old8`：摘要、`ExportCount`、`Export`、`ExportTo`
  输出一致；默认导出落在源文件目录而非进程工作目录，显式目录覆盖生效，导出文件以 `MThd` 开头。
- Sonqelra 相对导入：`import sonqelra "parts/part.sonqelra"` 在三模式下均按包含原文块的源文件目录解析。
- `-compile` 生成字节码后，新进程 `-execute` 仍按包配置加载插件并执行导出。
- `build-dll` 产物嵌入依赖后改名 `o8package.json`，新进程仍从已还原包解析 Sonqelra 依赖并执行导出。
- 正文语法错误映射为源文件第 4 行、0 起始第 4 列（Sonqelra 报正文第 3 行第 5 列）；导入文件错误给出
  `RelatedPosition`，指向导入文件第 2 行、0 起始第 4 列。

打包脚本（已实测生成包目录）：`python3 tests/Tools/pack_sonqelra_dsl.py --output packages`。

本地适配复验（2026-12-14）：

- 用相邻 `Sonqelra` 的 Release 构建（源文件与产物同为 2026-12-06）生成
  `packages/Old8Lang.SonqelraDsl@0.1.0/`（适配 DLL + `Sonqelra.Lang/Core/Backends/Tablature.dll`）；
  同一目录复制到 `~/.old8lang/packages/` 后，无本地 `packages/` 的项目也能直接解析插件。
- 演示项目在 `-f`/`-il`/`-vm` 三模式从 `work/` 子目录以 `../main.old8` 运行：摘要、导出计数与
  `demo.mid` 一致；默认导出落源文件目录，`ExportTo("exports")` 落显式目录。
- 嵌入本地示例 `Sonqelra/examples/guitar_tablature.sonqelra`（含 tablature 段）在三模式均导出 musicxml，输出一致。
- `-compile` 后新进程 `-execute` 仍按项目插件配置加载并导出；`ExportTo` 目标目录沿用 Sonqelra 语义需事先存在，
  否则报含完整路径的 `midi export failed` 运行期错误（已实测，错误位置映射到调用行）。
- 环境专项复跑 6/6 通过。

## 5. Conformance 契约与覆盖

命令：

```bash
python3 tests/Tools/conformance_report.py \
  --trx tests/artifacts/20261214T001039Z-f1535c0e/Conformance/results.trx \
  --evidence TestResults/conformance-evidence/20261214T001052Z-c1f02e8e.jsonl \
  --output /tmp/o8conf-report-3
```

结果：exit 0，「全部门禁通过」，「无差异：计划、证据、TRX 与场景清单一致」。

- TRX：total=1035，passed=1035，failed=0，skipped=0。
- 计划：runId `20261214T001052Z-c1f02e8e`，catalogVersion `f7faa1ce4092d292`，cases=658，caseModes=1977。
- 证据：records=2004，executed=1974，passed=2004，missing/duplicate/unknown/stale 均为 0。
- 逐断言：planned=6980，observed=7085，failed=0。
- 分模式：Interpreter/Il/Vm 各 657/657 通过，VmRoundTrip 3/3。
- 场景：entries=849，applicable=3023，covered=2731，declared=292，uncovered=0，mappingRate=90.34%；执行率与正确契约通过率均为 2993/3023（99.01%）。
- 阶段契约向量 6 条，覆盖 Compile、Execute、Parse。

布局与索引检查：

```bash
python3 tests/Tools/check_layout.py          # 布局检查通过。
python3 tests/Tools/refresh_resource_index.py --check   # 资源索引校验通过：1079 个文件。
```

操作提示：报告工具的 `--evidence` 应指向本轮 runId 的单个 `.jsonl`；传整个 `TestResults/conformance-evidence` 目录会把历史 run 的行判为「陈旧证据」。这是工具用法，不是仓库缺陷。

## 6. 进程级 CLI 验证

`tests/Old8Lang.Tests.Integration/Dsl/DslCliIntegrationTests.cs` 使用已构建的 `Old8Lang.App.dll` 在临时项目与全新进程中运行：

- `-f` / `-il` / `-vm` 执行同一 `main.old8`，三者 stdout 均含 `import TestDsl` 后 `hello\n\nobject\ntest.echo\n`（插件正文、`TypeToString()=object`、插件导出模块解包）。
- `-compile main.old8 main.o8c` 输出「编译成功」；新进程 `-execute main.o8c` 仍解析 `o8package.json` 的插件配置并输出相同结果。
- `build-dll main.old8 -o dist/main.dll` 成功后，把 `o8package.json` 改名为 `.bak`，新进程 `dotnet dist/main.dll` 仍退出 0 并输出 `hello\n\nobject\ntest.echo\n`：插件依赖来自产物嵌入描述，不走运行期项目配置。
- `-s` 在入口类型不存在且包未安装时退出 0，说明语法检查不读取/不实例化插件。
- 包未还原时 `-f` 退出 1，输出「DSL 插件配置无效」「请先运行包还原/安装」，无 `Unhandled exception`。
- 入口类型不存在或不是 `IDslPluginFactory` 时退出 1，并给出对应类型/接口提示。
- 完全未配置插件时：`-s` 退出 0；`-f` 退出 1 报 `DSL_PLUGIN_NOT_FOUND` 与「未找到 DSL 'echo'」。

## 7. 验收标准逐条对照（spec §5）

| 编号 | 结论 | 证据 |
|---|---|---|
| 5.1 | 通过 | N1–N3 三模式等价；CLI 三模式同一 stdout；未启用插件时报 `DSL_PLUGIN_NOT_FOUND` 且不回退其他宿主；Sonqelra 环境专项三模式摘要、导出计数与 MIDI 文件头一致 |
| 5.2 | 通过 | 原文逐字符保真（含引号、反斜杠、`#` 文本、CRLF）；E1 将正文第 2 行映射到源文件第 3 行；Runtime 行列映射测试；Sonqelra 正文错误映射到 `.old8` 第 4 行，导入文件错误给出关联位置 |
| 5.3 | 通过 | `ResolveSourceDirectory` 以包含源文件的目录为基准、无文件回退 CWD；CLI 新进程测试按源文件所在项目解析插件；Sonqelra 相对导入从工作子目录运行时仍按源文件目录解析，默认导出落源文件目录、`ExportTo` 覆盖基准目录 |
| 5.4 | 通过 | IL/VM 编译期 0 次 DSL 执行（后端测试）；`-s` 不加载插件配置（CLI 测试）；Sonqelra 仅在运行期求值时读取相对导入，编译与字节码生成阶段不写导出文件 |
| 5.5 | 通过 | N2 未命中 `if false` 分支不执行 `diag`、循环每次执行 `stats`；E2 未使用的结果仍执行并抛错；VM 循环 3 次执行 3 次 |
| 5.6 | 通过 | N3 使用第二个插件 `test.stats` 并返回自身领域负载；另注册 `test.diag`；核心无插件特例 |
| 5.7 | 通过 | 四级顺序、Architecture 74/74（Release，113 ms）、默认档全量门禁 exit 0、Conformance 报告门禁通过；本报告记录真实结果 |

## 8. 未验证与限制

- Sonqelra 适配采用包依赖集成：适配插件通过反射调用 Sonqelra.Lang，不引用相邻仓库源码，也未修改 `Sonqelra/`。
  生成可运行包需要本机先构建 Sonqelra 仓库（`tests/Tools/pack_sonqelra_dsl.py` 或测试内组装）；
  环境专项测试标记为 `EnvironmentRequired`，默认档不运行，缺少 Sonqelra 构建输出时该专项会失败而非静默跳过。
- Sonqelra 导出沿用其非事务语义（失败可能留下已写入文件，目标目录需已存在），不提供 PDF/外部音乐软件适配；插件仍为进程内代码，不承诺沙箱或热卸载。
- `build-dll` 仅在编译时存在项目插件配置且使用 `--type exe` 时嵌入依赖；目标机器仍需已还原的插件包（`packages/` 或 `~/.old8lang/packages/`），产物只按编译时源文件目录解析，不会自动安装或联网。
- 包版本范围仅支持精确版本、`^`、`~`；`>`、`<`、`*`、空格区间等返回「暂不受支持」。
- 不包含运行中热卸载、进程沙箱、执行取消、编译缓存；同名依赖的不同版本冲突未做显式拒绝或隔离。
- 三模式等价性以当前 conformance 用例与 CLI 集成用例为证据，未覆盖所有未来插件语义。

## 9. 产物与证据路径

- 新运行时契约：`Old8Lang.Runtime/Dsl/`。
- 原文扫描：`Old8Lang.Core/LangParser/RawDslRegionScanner.cs`；语法节点：`Old8Lang.Syntax/AST/Expressions/DslExpression.cs`。
- 插件加载：`Old8Lang.Hosting/DslPluginLoader.cs`（含包目录依赖探针）；宿主装配：`Old8Lang.Hosting/Old8Host.cs`、`DslPluginInstaller.cs`；产物引导：`Old8Lang.Hosting/DslArtifactBootstrap.cs`；依赖描述：`Old8Lang.Runtime/Dsl/DslPluginDependency.cs`。
- Sonqelra 适配：`libs/Old8Lang.SonqelraDsl/`（工厂、反射桥、`Sonqelra` 模块）；打包脚本：`tests/Tools/pack_sonqelra_dsl.py`；环境专项：`tests/Old8Lang.Tests.Integration/Dsl/SonqelraDslIntegrationTests.cs`。
- 三后端接入：`CompilerVisitor.ExpressionsAndValues.cs`、`BytecodeVisitor.Values.cs`、`InterpreterVisitor.Expressions.cs`、`TypeInferenceVisitor.ExpressionsAndValues.cs` 及 VM `OpCode.DslExecute`。
- 测试：`tests/Old8Lang.Tests.{Parser, Runtime, Backends, Integration, Conformance}` 下 `Dsl` 目录；测试插件在 `tests/Old8Lang.Tests.Shared/Dsl/`。
- 门禁产物：`tests/artifacts/20261214T001039Z-f1535c0e/`；Conformance 证据：`TestResults/conformance-evidence/20261214T001052Z-c1f02e8e.jsonl`；报告输出：`/tmp/o8conf-report-3/`（临时目录）。
