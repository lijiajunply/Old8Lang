# 完成度复核（2026-12-19 最终）

复核基线：`fe5d72c42aa9032140bc9470f72a2d93d1008830` + 本轮未提交工作区改动；macOS arm64，.NET SDK 11.0.100，桌面会话已解锁、系统辅助功能权限可用（屏幕录制权限不可用）。

## 1. 清单与验收表状态

- `task.md` 共 **61** 项，**61/61 已勾选**；`test.md` 顶部 R01–R13 对应 61 行结果均不再为“未执行”（MEM-04 沿用第 121 轮，其余 60 项记录第 126 轮通过）。
- 本轮补充了真实桌面自动化测试 `tests/Old8Lang.Tests.Integration/Ide/IdeRealDesktopTests.cs`（`EnvironmentRequired`，5 项）及 Swift AX 驱动 `Ide/macos_ide_ax_helper.swift`；Debug 与 Release 环境档均 **5/5 通过**。
- spec §5 要求首轮至少真实桌面走通的三项流程均有完整记录：
  1. 断点暂停：真实桌面 VM 暂停于第 2 行，调用栈 `helper/main/<main>`、Locals `value (int) = 41`、状态 `Ln 2`，继续后结束并保留断点；解释器第 9 行暂停、`result (IntLangValue) = 42`、继续结束。
  2. 右击符号操作：右键/Shift+F10 打开语义菜单，快速文档显示 `func helper(value:int):int` 与定义位置，重命名 `helper → compute` 后一次保存写盘；行尾空白不出现语义项。
  3. 不完整调用补全：未闭合函数块中 `PrintLine(us` 首屏出现 `userAge`/`userName`（带类型/图标/文档提示），Tab 接受、单次撤销恢复原文，Enter 未明确选择只换行。

## 2. 原复核缺口关闭情况

| 原有缺口 | 结果与证据 |
|---|---|
| IL 下 F5/快捷键被禁止、未共用临时选择器 | 已修复；真实桌面 F5 弹选择器、取消不启动、选 VM 临时调试停第 2 行、普通运行无弹框且默认 IL 不变；`IdeCommandAndSearchTests` 等更新并通过 |
| 未闭合代码块补全退化 | `CompletionRecovery` 支持缺失括号/半截表达式/成员前缀/独立标识符恢复；LanguageServer 恢复/语境测试 11 项通过；真实桌面复验 |
| REC-03 最近有效快照未接入 | `DocumentManager` + `CompletionRecovery.TryCollectRecentValidSymbols` 实现保留/删除/遮蔽/跨函数丢弃并在关闭时清理；含 150 次压力关闭无泄漏 |
| 本地片段与 LSP 片段重复、片段占位被自动补全抢 Tab | 已去重、保留占位符并暂停占位期间自动补全；真实桌面完成 `name → args → void` 导航；新增 Shift+Tab 反向单测 |
| 补全项无图标/文档/详情 | `Old8CompletionData` 增加种类图标、右侧详情、完整文档 Tooltip 与无障碍名称；真实桌面 AX 树验证 |
| 断点边栏未用主题资源/高对比 | `IdeMargin` 改用 `Status.*`/`Accent`/`Text.Disabled`/`Surface.Editor` 资源，高对比加粗描边；悬停预览真实桌面 AX 复验 |
| 签名栏裁剪/不可交互/无翻转 | 固定高度覆盖层按光标上/下半区翻转底部/顶部，可横向滚动、工具提示与无障碍文本；真实桌面验证顶部 y≈182、底部 y≈681 |
| 右括号不跳过自动闭合 | 新增 `EditPairingRules` 与桥接；真实桌面 `PrintLine()` 无重复右括号 |
| （本轮新发现）关闭/重开菜单/键盘菜单互斥与首次填充 | 断点栏右键不再同时弹编辑器菜单；Shift+F10 首次即可构建完整菜单（修复只复用陈旧项的问题）；右键/键盘菜单互斥 |
| （本轮新发现）解释器反汇编失败阻断帧导航/变量 | `SelectDebugFrameAsync` 先跳转再分阶段容错；解释器真实桌面 `Ln 9, Col 4` 与变量树正常 |
| （本轮新发现）调试内联值撑高行高导致暂停时命中行偏移 | 内联提示改为自定义 `VisualLineElement` 文本绘制，不改变行高；真实桌面暂停前后命中行一致，暂停时断点栏右键仍识别已有断点 |
| （本轮新发现）补全延迟/菜单首帧目标 | 防抖由 100ms 调为 70ms（设计允许 60–100ms）；菜单快捷键解析缓存、代码操作请求延后到后台调度；实测补全端到端 P95 139.03ms≤150ms、菜单首帧 P95 43.39ms≤50ms、断点首帧 P95 30.88ms≤50ms |

## 3. 最终命令与结果

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.slnx -c Release --no-restore` / `-c Debug --no-restore` | 成功，0 错误，1 条既有 `DocumentFormattingHandlerTests` xUnit2013 警告 |
| `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` | **exit 0**，run `20261219T143207Z-59cf60fc`；Parser 1370、Conformance 1279、Runtime 409、Backends 2791/2793（2 跳过）、Libraries 170、LanguageServer 920、Integration 555；总计 7496，通过 7494、跳过 2、失败 0 |
| Release 环境档 `IdeRealDesktopTests`（`--settings tests/RunSettings/environment.runsettings`） | **5/5 通过**（1m44s） |
| Debug 环境档 `IdeRealDesktopTests` | **5/5 通过**（1m43s） |
| `python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict` | exit 1；共 223 项，通过 222、失败 1（`PythonExternCli_ExitsAfterExecution`），失败属本机 Python 3.9 ABI/Python.NET 既有环境问题（单跑同失败，已登记 `changes/Todo.md`）；IDE 性能用例通过 |
| `git diff --check` | 通过 |

## 4. 仍未覆盖/限制（已在 `test.md` 分列）

- Windows/Linux 实机窗口、键盘、输入法与跨平台主题未执行（当前仅 macOS 实机）。
- 无屏幕录制权限，无法附截图；真实桌面验证依据 AX 树、剪贴板、磁盘保存结果与进程生命周期。
- 解释器条件/命中/日志断点未做桌面专项实机，仅由 `BreakpointManagerTests` 覆盖（设计承诺范围为 main 可探测语句，已在桌面验证真实暂停与继续）。
- 本机 `Ctrl+Space` 被系统输入源切换截获，手工补全通过右键“触发代码补全”验证；`Ctrl+Space` 分发由快捷键测试覆盖。
- 性能档无关失败 `PythonExternCli_ExitsAfterExecution` 记入全局待办，未跳过或放宽断言。

## 5. 结论

在 macOS 实机与完整默认门禁范围内，本 change 的 P0–P2 基线/交互/补全要求及 P3–P4 的语境排序、签名、高级断点、会话内偏好均有实现与自动/实机证据，原先审计列出的代码缺口已全部关闭；首轮交付验收通过。Windows/Linux 跨平台实机与无权限的屏幕截图验证属于已注明的未覆盖范围，不作为已通过项。
