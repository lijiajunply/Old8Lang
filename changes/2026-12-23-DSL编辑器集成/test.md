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

2026-12-27，Windows 11 x64，SDK 10.0.116，Release，基线 `6e1cd692`。本节的最终运行时证据对应经独立审核的候选树 `ac0b4aeb03df27f0956b4709b48865483644b3d4`；本次文档更新不改变已测试的源码。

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
