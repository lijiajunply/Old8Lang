# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

§1 是实现前阅读代码得到的现状，实测结果见 [§4](#4-实测记录)。

## 1. 现状核对

2026-12-23，提交 `335615e9`。

| 事实 | 位置 |
|---|---|
| 插件只有 `Execute` | `Old8Lang.Runtime/Dsl/DslContracts.cs` |
| 插件载入默认加载上下文，进程内无法卸载 | `Old8Lang.Hosting/DslPluginLoader.cs` |
| 语言服务器已引用 Hosting，但没有加载插件 | `Old8Lang.LanguageServer/Program.cs` |
| 格式化会保护 DSL 正文 | `Old8Lang.LanguageServer/Services/FormattingService.cs` |
| VS Code 扩展已有受限模式 | `vscode-old8lang/package.json`、`src/workspacePolicy.ts` |
| 桌面 IDE 没有搜到工作区信任功能 | `apps/Old8Lang.Ide`、`Old8Lang.Ide.Core` |

## 2. 待执行的用例

| 编号 | 内容 | 位置 | 对应 |
|---|---|---|---|
| T01 | 未信任、信任、撤销三个阶段。插件被加载时写标记文件，断言标记不存在或存在 | Integration | A1 |
| T02 | 用旧契约编译的插件直接运行 | Integration `Dsl/` | A2 |
| T03 | 位置换算：首行、末行、空正文、中文、表情符号、两种换行、超出范围 | LanguageServer | A3 |
| T04 | 死循环、崩溃、超大返回、非法 JSON、打印到标准输出，同时请求普通补全 | LanguageServer | A4 |
| T05 | 连续失败 3 次停用，修改配置后恢复 | LanguageServer | A4、A7 |
| T06 | 连续输入 50 次，只显示最终版本的结果 | LanguageServer | A5 |
| T07 | `Execute` 计数始终为 0 | LanguageServer | A6 |
| T08 | 替换插件包后显示新版本的结果 | Integration | A7 |
| T09 | 正常退出、强制结束语言服务器后检查进程 | Integration，三个平台 | A8 |
| T10 | 一个文件有两个 DSL 块，且同时有普通语法错误 | LanguageServer | A3、A5 |
| T11 | 正文内的补全不含 Old8Lang 关键字，正文外不变 | LanguageServer | — |
| T12 | VS Code 授予信任后功能启用 | VS Code 测试 | A1 |
| T13 | 桌面 IDE 的询问、保存、撤销 | Integration `Ide/` | A1 |

T01 是发布的硬性条件，不允许跳过。

## 3. 命令

```bash
python3 tools/dev_check.py
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --filter "FullyQualifiedName~Dsl"
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Dsl|FullyQualifiedName~Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

VS Code 测试使用 `vscode-old8lang/package.json` 中已有的测试脚本。

## 4. 实测记录

### 用例落点

2026-12-24，macOS arm64，Release。

| 用例 | 位置 | 结果 |
|---|---|---|
| T01、T04、T05、T07 | LanguageServer `DslEditorServiceTests`（真实插件进程） | 通过 |
| T03 | LanguageServer `DslRegionTests` | 通过 |
| T06、T08、T09、T10、T11 | LanguageServer `DslLanguageServerProcessTests`（真实语言服务器进程） | 通过 |
| T12 | VS Code 测试只覆盖发送内容；授予后的行为由上一行覆盖 | 通过 |
| T13 | Integration `IdeProjectTrustTests` | 通过 |
| Sonqelra | Integration `SonqelraDslIntegrationTests`（环境档，真实 Sonqelra 构建） | 7 项通过 |

- **T02**：使用 master 上已有的旧构建 `Old8Lang.Tests.Shared.dll`，不重新编译。解释、IL、VM 均能运行，插件进程也能加载。
- **T09**：撤销信任、正常退出、强制结束语言服务器三种情况，插件进程都会结束。**仅在 macOS 上验证。**
- **Sonqelra 没有副作用**：检查了 `Sonqelra.Lang` 源码，编译只读取文件；测试同时断言目录内容不变。

### 测试发现并修复的问题

插件返回非法内容时，等待方可能先释放进程对象，之后无法结束进程，插件进程残留。现在先结束进程再通知等待方。

### 没有执行

- Linux。Windows 见 [§5](#5-windows-生命周期)；Windows 上也没有运行 Integration、IDE 与 `tools/dev_check.py`。
- 在桌面 IDE 和 VS Code 窗口中人工查看效果，包括信任对话框的外观。

## 5. Windows 生命周期

2026-12-27，Windows 11 x64，SDK 10.0.116，Release，基线 `6e1cd692`。本节的最终运行时证据对应经独立审核的候选树 `ac0b4aeb03df27f0956b4709b48865483644b3d4`；本次文档更新不改变已测试的源码。该证据不覆盖当前主线（`6e1cd692..HEAD` 已有 LanguageServer/Ide.Core 等文件变更），不能作为最终候选的三平台 T09 / T01 验收。

- 严格 `-warnaserror` 构建：0 警告、0 错误；最终二进制与所有 22 组锁和资产在定向测试和闲置测试前后相同。
- 默认 DSL 定向：`FullyQualifiedName~Services.Dsl&Category!=Performance`，原 27 项（早期 20 + 7）身份全部保留，新增 15 项，**42/42 通过**，无重复、跳过或失败。
- W5 原 0.9–2.5 秒时间窗单列 `Category=Performance`，使用仓库既有 performance.runsettings，**1/1 通过**，实测 1.0218 秒；默认档仍保留取消、终止和恢复的功能断言。
- 所有成功步骤在关闭 Job 前均确认活动进程数为 0 且成员为空；独审未发现残留语言服务器、插件或 testhost。

| 编号 | 场景 | 用例 / 最终实测 |
|---|---|---|
| W1 | shutdown、exit 后语言服务器退出码为 0，插件进程结束 | `ShutdownAndExit_EndServerWithCodeZero_AndPlugin` |
| W2 | 插件死循环时撤销信任 | `RevokingTrust_DuringRequest_StopsProcess_WithoutRestart` |
| W3 | 插件死循环时强制结束语言服务器 | `KillingServer_DuringPluginLoop_EndsPlugin` |
| W4 | 调用方取消，插件配合 | `CallerCancellation_KeepsCooperativePluginRunning` |
| W5 | 调用方取消，插件不响应 | `CallerCancellation_StopsUnresponsivePluginAfterGrace_AndNextRequestRecovers`；另有上述独立计时用例 |
| W6 | 输入关闭但没有 exit，初始化前后各一项；输入半关闭时保留已发送的完整请求的回复 | 原输入关闭用例与新增真实初始化、shutdown 半关闭测试；另有受控阻塞 stdout、生命周期故障与取消测试 |
| W7 | 真实闲置 600 秒 | 独立脚本：590.0 秒时三个进程仍存活；直接启动的进程存活 600.066 秒；插件在请求发出 600.558 秒后退出（请求回答后 599.986 秒；计时从收到请求开始） |
| W8 | 闲置退出后再次请求 | 同一脚本：新进程启动；随后两次崩溃仍能恢复，服务器退出码 0，Job 清零 |

W7、W8 确实等待约 10 分钟，不进入默认档；本次实际验证通过，非伪造计时或沿用旧树结果。

### 发现并修复的问题

- 按项目根查询插件 PID 时返回空：使 URI 路径查询遵循已存在的同平台比较规则，不改变信任判断。
- 输入 EOF 不能直接使服务器返回：早先实现可能抢先丢失尚未送达的回复。现由生命周期协调器在 EOF 后提供最多 5 秒响应及初始化宽限，随后取消、最多等待 1 秒协作清理、释放自有资源并观察退出任务的故障。OmniSharp 异步读取 EOF 时保持传输等待至取消或流释放，避免提前关闭 stdout。超过宽限的回复仍可能丢失；不能将宽限描述为无条件回复保证。
- 已完成任务通过 WaitAsync 保持原结果、故障及取消语义，修复 VSTHRD003；测试同步写使用受控闸门修复 VSTHRD002。未降低分析器级别。

### 历史失败及证据身份

原 27/27 和旧 600 秒记录仅对应旧树；其后的 Windows 构建 run `53467c44ac0ecaf1b1170ed157132dc4` 恢复 22 组依赖成功但 VSTHRD003 两处错误，未运行测试。后续原生整批 run `2934977774a1a34d299fedf850a1d643` 保留每一轮失败：test-1 验证脚本建目录错误、test-2 两处 VSTHRD002、test-3 默认 39/42（半关闭缺陷）、test-4 默认 42/42但计时过滤匹配 0 项（不是通过）；test-5 同源码和 DLL 才达成 42/42 + 1/1。随后 idle-1 在同二进制上完成 W7/W8。

- 测试 test-5 receipt SHA256：`1c5a49c0c0c8761ae1334c2bc3c5a17fb36c7955546bc47e5406e86c7dbbe858`
- 闲置 idle-1 receipt SHA256：`4e1f62cbf19cc04646b890f1b36834746e690a1ee256f49ffd8519c9b7794f1d`
- 作者冻结清单 SHA256：`21f8adf0647d7415334f97d91f4a5ac4a0d0afb3f8a5a39d657bdc46a15629a7`（测试源码树及 63 项产物）
- 2026-12-27 15:20:45（UTC+8），非作者 Opus High 独立只读审核上述树及实物，结论 `PASS_DSL_WINDOWS_SCOPED_ONLY`，无阻断。该审核不构成全量验证或合并授权。

### 尚未完成

本次候选上未执行 `tools/dev_check.py`、Architecture / Integration、CLI DSL、其他测试项目、全量默认门禁、Linux/macOS 实际验收及 VS Code / 桌面 IDE 真实 GUI（授予/撤销信任、补全和悬停等）。异步输入读取异常、超过 5 秒的待处理响应、EOF 时正在运行的 completion/hover/DSL 请求亦未完整覆盖。GUI、全平台 T09 无残留及发布硬性 T01 的最终验收不能由本次 Windows 定向证据替代。温度不可用，本次计时仅为独立功能时窗用例，不是正式跨机性能结论。

## 6. 早期跨平台补充证据

以下为 12 月 25–26 日的独立记录。Windows 后续结果见[第 5 节](#5-windows-生命周期)。

### 2026-12-25 收尾复核（macOS arm64，Release，基线 d9333acb）

外部证据目录：`~/.local/state/t3-pilots/old8lang-il-vm-20261224/dsl-editor-closeout-1856/evidence`（详见其中 `README.md`）。所有实际 dotnet、npm 与本地 GUI 启动命令均经 `serial_gate_explicit_1856.py prep-dsl-editor-closeout-20261225-1856 <秒> ...` 同锁执行并清理。

| 内容 | 命令 / 方式 | exit | 结果 |
|---|---|---:|---|
| 真实 LanguageServer Dsl 定向 | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --filter "FullyQualifiedName~Dsl" --configuration Release` | 0 | 20/20 通过（`trx/language-server-dsl.trx`），含 T01 真实插件进程 `UntrustedProject_NeverStartsPlugin`、`TrustedProject_ReportsProblems_AndStopsWhenTrustIsRevoked` 与 T09 `Trust_ControlsPlugin_AndProcessesAreCleanedUp` |
| Integration Dsl / Ide trust / Architecture 短测 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "(FullyQualifiedName~Dsl\|FullyQualifiedName~IdeProjectTrustTests\|FullyQualifiedName~Architecture)&Category!=EnvironmentRequired" --configuration Release` | 0 | 104/104 通过（`trx/integration-dsl-ide-arch.trx`：Architecture 77、Dsl 21、IdeProjectTrust 3、附带匹配 3）；`Service_AsksOnce_AndGrantOrRevokeAppliesToRunningServer` 覆盖真实 LSP 的授予/撤销 |
| Sonqelra 环境契约（无副作用） | `SONQELRA_HOME=/Users/luckyfish/Documents/Project/RiderProjects/Sonqelra dotnet test ... --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~SonqelraDslIntegrationTests" --configuration Release` | 0 | 7/7 通过（`trx/sonqelra-dsl-integration-env.trx`），含 `Analyze_ReportsErrorsWithoutWritingFiles`；Sonqelra 仓库只读复用，未修改 |
| VS Code 既有测试脚本 | 临时副本执行 `npm test`（只读复用兄弟工作树已装 node_modules，无联网安装、未改全局 profile） | 0 | 全部既有测试通过（`logs/vscode-npm-test-2.log`）；首次尝试因临时副本缺 `tests/TestFiles/Integration/Ide` 路径失败，补只读符号链接后通过，非产品失败 |
| 真实 Avalonia IDE 信任对话框（隔离 fixture） | `evidence/observe_ide.py` 启动真实 Old8Lang Studio，临时数据目录 | 0 | `screenshots/ide-window-6186.png` 显示信任对话框，列项目路径与 `test.editor@1.0.0 / Old8Lang.Tests.Shared.dll`；`loaded.txt`/`executed.txt` 均不存在，无 `--dsl-host`，退出后残留进程 0（`logs/ide-observe.log`）。代码 `confirmIsDefault: false` 使默认动作是“不信任”；截图中“信任”使用强调色，建议人工目视确认外观，未改代码 |
| 真实 VS Code（隔离 profile，安装扩展副本） | `evidence/observe_vscode_regular.py`，独立 `--user-data-dir`/`--extensions-dir` | 0 | `screenshots/vscode-regular2-window-6256.png`、`vscode-regular3-window-6268.png` 显示 DSL 警告/错误波浪线；`loaded.txt` 存在、`executed.txt` 不存在；脚本清理 LanguageServer 与 `--dsl-host`，残留 0 |
| 原云 Linux T09 / DSL 证据（只读核对） | 已有 GitHub Actions artifact `platform=linux-x86_64` | — | LanguageServer TRX 中 20 条 DSL 用例全部 Passed（含 T09 `Trust_ControlsPlugin_AndProcessesAreCleanedUp`），Integration 中 25 条 DSL/项目信任用例全部 Passed；未触发新云端运行 |

**真实窗口人工验收缺口（未勾选）**：

- 本进程 `AXIsProcessTrusted() == false`（屏幕捕获允许），无法真实点击“信任/不信任”、撤销信任或触发补全/悬停/高亮；自动断言未冒充肉眼验收。
- VS Code 1.151.1 在本机全新隔离 profile 下（包括显式写 `security.workspace.trust.enabled: true`）会把 CLI 打开的 fixture 直接视为已信任：未出现信任对话框/受限模式，扩展加载插件并显示诊断。真实 VS Code 信任对话框与授予/撤销 UI 仍需人工复核。
- 首次 Extension Development Host 观察中，脚本按 user-data-dir 清理时遗漏扩展派生的 LanguageServer 与其 `--dsl-host` 子进程（外部 SIGTERM/SIGKILL 编辑器进程树，非正常关闭路径）；已手工终止，随后 `ps` 无残留。正常窗口关闭/撤销信任的残留未据此宣判，需人工复核；若确认缺陷再另行授权处理。
- 真实 GUI 中补全、悬停、高亮及真实 Sonqelra 插件包人工检查仍待做。复现 fixture 位于 `evidence/fixture/`（`ide/ws`、`vscode/ws`），脚本与命令见 `evidence/README.md`。

### 2026-12-25 本轮没有执行

- Windows（未找到原云 Windows 完整 TRX 或 T09 平台证据；`acceptance-all-1242/cloud-acceptance-1343/final-run.json` 的 `full` job 为 skipped；本机 macOS 不冒充跨平台）。
- 真实编辑器窗口中的手工交互（信任授予/撤销、补全/悬停/高亮、Sonqelra）；Avalonia 信任对话框外观与 VS Code 诊断外观已保存实际截图，但未人工点击确认。
- 完整 `python3 tools/dev_check.py` 与默认档全量测试（本轮按要求未跑重型全量/长性能，仍未执行）。

### 2026-12-26 只读证据续核（未启动新测试）

- 当前本地主线 `5cce800ee7c516032e049b9c427a33358f221cfa` 干净，包含原收尾基线 `d9333acb3927337f65d713350c6077b14dfdb1a0`。本工作树继续仅维护两份证据文档，未改产品代码。此前独审对应树 `c1dc070f46f96c0e92e8028f897bfaf2aa2b67c4`，原补丁及证据保留。
- 已有 [GitHub Actions run 51788393609](https://github.com/lijiajunply/Old8Lang/actions/runs/51788393609)（提交 `5cce800ee7c516032e049b9c427a33358f221cfa`）的 Linux 默认档实际七项目共 11643/11643 通过。外部已下载证据 `cloud-special-resume-2055/platform-artifact-linux/tests/artifacts/51788393609-1/`（与前述 `dsl-editor-closeout-1856` 同级状态目录）独立解析如下；不是新的云运行，也不是 strict 或本轮候选的完整验收。
  - `LanguageServer/results.trx`：952/952，`Services.Dsl` 20/20，含 T01、T09 `Trust_ControlsPlugin_AndProcessesAreCleanedUp`；SHA-256 `37f834d11d7e03953263a6aaea4468aa749ec2a588d57fa2d04c17a5f19ff8aa`。
  - `Integration/results.trx`：657/657，其中 `Old8Lang.Tests.Integration.Dsl.` 21/21、`Old8Lang.Tests.Integration.Ide.IdeProjectTrustTests.` 3/3；SHA-256 `5dd353c13983d17de61991e1a1a8b7312325844d89b8813e23e43c6e8bd13d50`。
  - 同一 run 的 Windows job failure：`platform-windows.log` 显示 `cp1252` 解码 UnicodeDecodeError 后 `check_layout.py` 访问空 stdout 引发 AttributeError，布局门禁终止（exit 2），未执行真实 Windows T09；macOS job cancelled。三平台清理仍未验收。
- 原本机四份 TRX 独立重新解析：LanguageServer 20/20、Integration 104/104、Sonqelra 环境档 7/7；另有 `sonqelra-dsl-integration.trx` 0 项。该空 TRX 的 `logs/sonqelra-dsl-integration.log` 明确显示默认筛选组合排除 `Category=EnvironmentRequired`，没有匹配任何 Sonqelra 测试，exit 0 不构成通过。实际有效的 7 项来自带环境档 runsettings 的 `sonqelra-dsl-integration-env.trx`。
- 当前 VS Code 已安装（1.151.1、arm64）；只读复核 `AXIsProcessTrusted() == false`。未修改系统访问权限、真实窗口、用户 profile，也未重启/启动编辑器或重复已通过的测试。此前真实隔离实例只证明窗口/诊断外观和观测脚本退出清理，不能冒充正常关闭与撤销信任时产品清理，更不能证明两编辑器 GUI 的信任、补全、悬停、高亮、Sonqelra 人工验收通过。仍需有现存权限的人工实际操作和集成云端 Windows 复验；保持未勾选项，不扩大权限或触发新运行。

## 7. 2026-12-28 当前主线复核

候选：`4e83b6144`（干净 `master`，独立工作树验证）。macOS arm64、Release；本机辅助功能权限此时可用，可在真实窗口中执行点击和按键。外部证据目录：`~/.local/state/t3-pilots/old8lang-il-vm-20261224/dsl-editor-closeout-1856/evidence/20261228-master-gui`（`README.md`、6 张截图）。

| 内容 | 命令 / 方式 | 结果 |
|---|---|---|
| 构建 | `dotnet build Old8Lang.slnx --configuration Release -warnaserror -v q` | 成功，0 警告、0 错误 |
| 开发自检 | `python3 tools/dev_check.py` | 通过：布局检查通过、Debug 0 警告 0 错误、Architecture 79/79；工作树无差异故未运行受影响契约用例 |
| LanguageServer DSL 定向 | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --configuration Release --filter "FullyQualifiedName~Dsl"` | 42/42 通过，含 T01 未信任不启动、撤销信任终止进程、故障恢复、停止禁用、真实语言服务器进程清理 |
| Integration Dsl / IDE 信任 / Architecture | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --filter "(FullyQualifiedName~Dsl|FullyQualifiedName~IdeProjectTrustTests|FullyQualifiedName~Old8Lang.Tests.Integration.Architecture)&Category!=Performance&Category!=EnvironmentRequired"` | 106/106 通过（配置检查、卸载不影响语言服务器、Sonqelra 诊断映射等） |
| Sonqelra 环境契约 | `SONQELRA_HOME=/Users/luckyfish/Documents/Project/RiderProjects/Sonqelra dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --no-build --settings tests/RunSettings/environment.runsettings --filter "FullyQualifiedName~SonqelraDslIntegrationTests"` | 7/7 通过，含 `Analyze_ReportsErrorsWithoutWritingFiles` 与三模式执行 |
| 旧插件不重编译兼容（A2） | 直接用 2026-12-25 证据目录中的 `Old8Lang.Tests.Shared.dll` 通过当前 `--dsl-host` 进程发送 load + analyze | 加载成功（`supportsEditing: true`），返回 `v1: 不允许 bad` 诊断，`loaded.txt` 出现、`executed.txt` 不存在 |
| Linux 容器 DSL 定向（T09 等） | `docker run --rm --cpus 3 -v <4e83工作树>:/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -lc 'dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --configuration Release --filter "FullyQualifiedName~Dsl" --nologo'`（Linux 7.0.14-linuxkit aarch64） | 42/42 通过，含 `Trust_ControlsPlugin_AndProcessesAreCleanedUp`、撤销信任终止进程、强杀语言服务器清理插件进程；exit 0 |
| VS Code 既有测试脚本 | `node node_modules/typescript/lib/tsc.js -p ./ && node test/run-tests.js`（本机 `node_modules/.bin/tsc` 链接目标缺失，直接用已装 `typescript/lib/tsc.js` 编译） | 全部通过（语法、解析、未信任工具解析、扩展契约、LSP E2E、DAP E2E） |
| 真实 Avalonia Old8Lang Studio 信任流程 | 隔离 fixture 与临时数据目录；辅助功能点击“信任”→“更改项目信任”→“不信任” | 对话框列出 `test.editor@1.0.0 / Old8Lang.Tests.Shared.dll`；信任前 `loaded.txt`/`executed.txt` 不存在、无 `--dsl-host`；信任后 `loaded.txt` 出现、`executed.txt` 不存在，`main.old8:2` 显示 `v1: 不允许 bad`，状态栏“已信任项目，DSL 编辑功能可用”；撤销后 `trusted-projects.json` 记录 false、`--dsl-host` 立即退出、DSL 警告清除而普通错误保留 |
| 真实 Sonqelra 插件包（Avalonia IDE） | 信任询问列出 `Old8Lang.SonqelraDsl@0.1.0 / Old8Lang.SonqelraDsl.dll`，点击信任 | `--dsl-host` 启动；问题面板显示 `main.old8:4 Unexpected statement 'boom'`；关闭 IDE 并等待 EOF 宽限后无残留 IDE / LanguageServer / `--dsl-host` |
| 真实 Sonqelra 插件包（VS Code 1.151.1） | 隔离 `--user-data-dir`/`--extensions-dir` 安装扩展副本，打开 fixture | 扩展激活并启动 LanguageServer 与 `--dsl-host`；`main.old8:4` 的 `boom` 显示错误波浪线、问题计数 1；关闭窗口后无残留 Code / LanguageServer / `--dsl-host` |
| 默认档全量测试 | 独立工作树执行 `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr --project Parser --project Conformance --project Runtime --project Backends --project Libraries --project LanguageServer --project Integration`（`4e83b6144` 上 `f6e99b5f1` 尚未接入的四项 IL P5 前置脚本由显式全部项目绕过；之后 `f6e99b5f1` 已修复且 `test_coverage_history.py` 61/61 通过）。**该命令显式传入全部 `--project`，绕过了 `run_tests.py` 在无 `--project` 时执行的全套前置脚本检查，不能视为标准入口通过** | 共 12954 项：12945 通过、9 项与 DSL 无关的既有失败（见下）；LanguageServer 1010/1010、Integration DSL / IDE 信任全部通过，exit 1 仅由既有失败触发 |

全量测试的 9 项既有失败（已登记到 `changes/Todo.md`，不属于 DSL 编辑器）：`STAGE4-E4-SCOPE-EXTENSIONS` IL 10 ms 延时顺序、`API-MOD-272-boundary` 三模式 60 秒超时、`CMD-024-INFO` / `CMD-024-FIELD` KnownDefectRecovered、`ModuleBridgeArgumentError_ReportsCallSitePosition` `-vm` 行号、4 项 `BenchmarkScriptInventory*` 过期登记。

说明：本机 VS Code 1.151.1 仍会把 CLI 打开的隔离 fixture 自动视为已信任（未出现受限模式/信任对话框）；未信任时扩展只发送空 `trustedRoots` 的协议行为由 `workspacePolicy` 与语言服务器测试覆盖。IDE 默认按钮仍为“不信任”，截图中“信任”为强调色。DSL 范围代码在 `4e83b6144..ddd9cc18e` 无差异，但 §5 的 Windows 证据基于更旧基线 `6e1cd692`，不覆盖该区间之前的变更。真实窗口中的补全、悬停、语义高亮与 VS Code 受限模式 UI 仍待人工验收。

## 8. 2026-12-28 审核修复与当前主线复验

本轮修复审核意见：`DslEditorService` 的 `_hosts`、`_watched`、`_loadProblems` 改用与 `IsTrusted`/`GetHostProcessId` 一致的平台路径比较器，`GetHostProcessId` 使用同一比较器直接查找，避免 Windows/macOS 上大小写不同的同一项目根启动两个插件进程；新增 `HostLookup_AcceptsEquivalentPathCasing` 回归用例。当前验证基于 `44273326b` 的工作树（含本轮 DSL 修复及其他未提交工作树改动）。

| 检查 | 命令 | 结果 |
|---|---|---|
| LanguageServer DSL 定向 | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --configuration Release --filter "FullyQualifiedName~Dsl"` | 43/43 通过，0 失败、0 跳过（含新增路径大小写用例及 T01/T09） |
| Integration DSL / IDE 信任 / Architecture | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --filter "(FullyQualifiedName~Dsl|FullyQualifiedName~IdeProjectTrustTests|FullyQualifiedName~Old8Lang.Tests.Integration.Architecture)&Category!=Performance&Category!=EnvironmentRequired"` | 106/106 通过，0 失败、0 跳过 |
| 布局门禁 | `python3 tests/Tools/check_layout.py` | 通过，0 条存量债务 |
| 开发自检 | `python3 tools/dev_check.py` | exit 0：布局通过；Debug 全解决方案构建 0 警告、0 错误；Architecture 79/79；受影响契约 3947/3947 通过 |
| 标准默认档门禁 | `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`（不带 `--project`，运行目录 `tests/artifacts/20261228T112024Z-790def19`） | exit 0：7 项全部通过，共 **13007/13007**，0 失败 0 跳过；LanguageServer 1011/1011、Integration 1127/1127（含 DSL/IDE 信任）；`conformance_report --self-test` 通过 |

原 7 项既有失败已清理：移除 CMD-049 过时 IL 登记（CMD-024-INFO/FIELD IL 已恢复）、将两条 SCOPE 契约场景纳入默认档、修复 VM 模块桥接错误列号、统一基准脚本 oracle 行尾并更新登记。最终标准默认档结果见 [Playground test.md § A10 收口](../../archive/2026-12-23-WebAssembly在线Playground/test.md#2026-12-28-a10-收口)。

**仍未完成（task.md 保持未勾选）**：Windows 与 Linux 未在同一最终候选上重新验证三平台清理（§5 Windows 为旧基线 `6e1cd692` 的定向树，§7 Linux 为 `4e83b6144` 容器）；VS Code 真实受限模式/信任弹窗授予与撤销 UI、以及两个真实编辑器窗口的补全、悬停、语义高亮人工验收未完成。

## 9. 2026-12-29 真实窗口补全、悬停、高亮与语义令牌刷新修复

当前工作树基于 `d78c710b5`，包含本轮 IDE 修复；macOS 27.3.1 arm64，Release。

### 真实窗口验证发现并修复的问题

1. **IDE 在 DSL 正文内不发送补全请求**：`Old8EditContext.IsInCommentOrString` 把 `dsl edit """…"""` 当成普通字符串，IDE 在调用语言服务器前直接抑制补全。现在识别完整原文 DSL 块正文为插件编辑区（`IsInDslBody`），并让 IDE 手动补全在 DSL 正文内不合并 Old8Lang 本地片段；未闭合块和普通原始字符串仍按字符串处理。新增 `IdeUnicodePrefixTests.DslBodyAllowsPluginCompletionWhileRawStringsStaySuppressed`。
2. **IDE 在信任授予或插件就绪后不刷新语义令牌**：`LspClient` 未声明 `workspace.semanticTokens.refreshSupport`，也不处理服务器发起的 `workspace/semanticTokens/refresh` 请求，导致首次打开时没有 DSL 高亮，撤销信任时也可能残留旧高亮。现在 `LspClient` 声明刷新能力、回应服务器请求并触发 `SemanticTokensRefreshRequested`，`MainViewModel` 收到后重新获取活动文档装饰；`IdeProjectTrustTests` 增加断言：授予后出现 `keyword` 语义令牌，撤销后消失并触发刷新通知。服务器请求处理拆到 `LspClient.IncomingMessages.cs` 以保持 `LspClient.cs` 不膨胀。
3. **IDE 语义令牌着色被 TextMate 覆盖**：`SemanticTokenColorizer` 原先在 `InstallTextMate()` 之前加入 `LineTransformers`，后加入的 TextMate 着色器覆盖前景色，`bad` 仍是字符串色。现在把语义令牌着色器加到 TextMate 之后，真实窗口中 `bad` 显示 `#569CD6` 关键字色。

### 真实窗口实测

fixture 为 `piece <- dsl edit """\nok bad\n"""\n`，插件为 `EditorDslPluginFactory`（`Old8Lang.Tests.Shared.dll`），正文 `bad` 返回警告 `v1: 不允许 bad`、补全 `at-1-3`、悬停 `hover 1:1`、高亮 `keyword`。

| 检查 | 操作与结果 |
|---|---|
| Avalonia IDE 信任 | 信任前无 `loaded.txt`/`executed.txt`/`--dsl-host`；对话框列出 `test.editor@1.0.0 / Old8Lang.Tests.Shared.dll`；点击“信任”后 `trusted-projects.json` 写入 true、`loaded.txt` 出现、`executed.txt` 不存在、无 `Execute` |
| Avalonia IDE 四功能 | 问题面板 `main.old8:2` 显示 `v1: 不允许 bad`；`bad` 为语义关键字色 `#569CD6`；正文空前缀补全只显示插件项 `at-1-3 main.old8`（不再出现本地 `func`/`class` 等片段）；悬停 `ok` 显示 `hover 1:1`；关闭窗口后无 IDE / LanguageServer / `--dsl-host` 残留 |
| VS Code 受限模式与授予 | 使用 `--user-data-dir`、`--extensions-dir`、`--shared-data-dir` 隔离（本机共享存储把 `/` 记为可信导致此前 CLI fixture 自动继承信任；单独隔离 shared-data-dir 后正常弹出 “Do you trust the authors…”，选“No” 进入 Restricted Mode）。未信任时无 `loaded.txt`/`--dsl-host`，打开 `main.old8` 只启动 `--stdio` 语言服务器；点击 Trust 后 `loaded.txt` 出现、`--dsl-host` 启动、`bad` 出现警告波浪线与语义关键字色（紫色）、补全首项为 `at-1-3 main.old8`、悬停显示 `hover 1:1` |
| VS Code 撤销信任 | Workspace Trust 页点击 “Don't Trust” 后恢复 Restricted Mode，扩展宿主退出，旧 `--dsl-host` 结束且未再次加载；关闭隔离窗口后 `--stdio` 语言服务器退出，无残留 |
| 隔离环境清理 | 验证结束后结束隔离 VS Code 并删除 `/tmp/o8v-*`；未改动本机正常 VS Code profile 的信任状态 |

### 本轮命令结果

| 检查 | 命令 | 结果 |
|---|---|---|
| 严格构建 | `dotnet build Old8Lang.slnx --configuration Release -warnaserror --nologo -v q` | 0 警告、0 错误 |
| Integration 定向 | `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --configuration Release --no-build --filter "FullyQualifiedName~IdeProjectTrustTests\|FullyQualifiedName~IdeUnicodePrefixTests\|FullyQualifiedName~Old8Lang.Tests.Integration.Architecture"` | 85/85 通过（Architecture 79 + IDE 信任 3 + Unicode/DSL 上下文 3） |
| LanguageServer DSL 定向（macOS） | `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --configuration Release --no-build --filter "FullyQualifiedName~Dsl"` | 43/43 通过 |
| VS Code 测试 | `node node_modules/typescript/lib/tsc.js -p ./ && node test/run-tests.js` | 全部通过（含受限模式工具解析、扩展契约、LSP/DAP E2E） |
| Linux 容器当前工作树 | 独立 worktree（`d78c710b5` + 本轮补丁），`docker run --rm --cpus 3 -v <worktree>:/src -w /src mcr.microsoft.com/dotnet/sdk:10.0`：LanguageServer `FullyQualifiedName~Dsl` + Integration `Dsl\|IdeProjectTrustTests\|IdeUnicodePrefixTests` | 43/43、27/27 通过；含 T01/T09 进程清理 |
| 布局门禁 | `python3 tests/Tools/check_layout.py` | `d78c710b5` 删除 archive 文件留下的 2 条无关断链（`Docs/DEVELOPER_TOOLS.md:461`、`Docs/PERFORMANCE_GUIDE.md:149`）已改为无链接的归档说明；门禁通过 |

**仍未完成**：Windows 未在同一最终候选上复验进程清理（本机为 macOS，无 Windows runner），`task.md` 对应项保持未勾选。Linux 证据对应当前工作树而非已提交的 `d78c710b5`。

## 10. 2026-12-29 GitHub Actions 三平台当前候选复验

候选提交：`eafdfd75c275ccc0abbf919a317fe72b06dd4160`（分支 `acceptance/dsl-editor-20261229`，包含 §9 的 IDE 修复与两条归档断链的文档修正）。工作流：`.github/workflows/conformance-gate.yml`，`workflow_dispatch`，`full=true`，run [52558695239](https://github.com/lijiajunply/Old8Lang/actions/runs/52558695239)。

| 平台 / 证据 | 结果 |
|---|---|
| Windows `full (windows-latest)`（job `162619907708`，artifact `gate-evidence-windows-latest`） | 严格 `run_tests.py --profile default --configuration Release --gate pr` 构建 **0 警告 0 错误**；LanguageServer **1012/1012 通过**，其中 DSL 定向 **43/43 通过**，包含 `Trust_ControlsPlugin_AndProcessesAreCleanedUp`（T09）、`UntrustedProject_NeverStartsPlugin`（T01）、`TrustedProject_ReportsProblems_AndStopsWhenTrustIsRevoked`、`HostLookup_AcceptsEquivalentPathCasing`、`KillingServer_DuringPluginLoop_EndsPlugin`、`ShutdownAndExit_EndServerWithCodeZero_AndPlugin` 等；Integration **1127/1128**，其中 DSL / IDE 信任 / Unicode 上下文定向 **27/27 通过**（含 `IdeProjectTrustTests.Service_AsksOnce_AndGrantOrRevokeAppliesToRunningServer`、`DslBodyAllowsPluginCompletionWhileRawStringsStaySuppressed`）。唯一 Integration 失败是无关的 `IdeExecutionSessionTests.MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing`（临时目录被占用，已记 `changes/Todo.md`）。 |
| Linux `gate`（job `162619907033`） | 布局与严格构建通过；LanguageServer 1012/1012，Integration 1128/1128，Parser/Conformance/Runtime/Backends/Libraries 中仅 Conformance 6427/6428；唯一失败是无关的 `DirectedReplayPilotEvidenceTests.PilotManifest_RepeatableAndReferencesExactlyFiveExistingCases`（当前仓库快照缺少未跟踪的 `changes/2026-12-23-语言契约测试体系/design.md`，已记 `changes/Todo.md`）。 |
| macOS `full (macos-latest)`（job `162619907373`） | 状态为 `cancelled`，无步骤日志与 artifact，未执行；macOS 证据见 §9 本机与 §8 历史记录。 |

本轮同时将 `Docs/DEVELOPER_TOOLS.md` 与 `Docs/PERFORMANCE_GUIDE.md` 中指向已删除归档文件的两条断链改为无链接的归档说明，`python3 tests/Tools/check_layout.py` 恢复通过（0 条存量债务），`python3 tools/dev_check.py --tier standard --no-examples` 通过（布局、Debug 0 警告、Architecture 79/79）。

**结论**：Windows 与 Linux 进程清理及 DSL 测试已在同一候选 `eafdfd75c` 独立验证通过；`task.md` 三平台进程清理项全部勾选。全量工作流整体退出码 1 仅由上述两条与 DSL 无关的失败触发，已登记 `changes/Todo.md`。
