# 任务清单

三平台进程清理证据见[实测第 5、7–8 节](test.md#5-windows-生命周期)与[第 9–10 节](test.md#9-2026-12-29-真实窗口补全悬停高亮与语义令牌刷新修复)：macOS 与 Linux 在当前工作树/候选通过，Windows 在 GitHub Actions 当前候选 `eafdfd75c` 通过（见 §10）。两个编辑器的真实窗口信任、补全、悬停与语义高亮交互已于 2026-12-29 验证（见 §9），并修复了 IDE 侧 DSL 补全被误判为字符串、语义令牌刷新与着色器顺序问题。

## P1 接口

- [x] `IDslLanguageService` 及数据类型
- [x] 测试插件：正常、死循环、崩溃、非法位置、向标准输出打印
- [x] 旧插件不重新编译的兼容用例

## P2 插件进程

- [x] `Program.Main` 支持 `--dsl-host`
- [x] `Old8Lang.Tooling.Protocol` 增加消息类型
- [x] 管理器：启动、取消、超时、重启、停用、闲置退出
- [x] macOS 当前候选确认没有残留进程（含正常关闭和撤销信任，见 test.md §7–§8）
- [x] Linux 在当前工作树（含 2026-12-29 修复）确认没有残留进程（test.md §9：容器内 LanguageServer DSL 43/43、Integration DSL/IDE 27/27）
- [x] Windows 在当前候选确认没有残留进程（test.md §10：GitHub Actions run `52558695239`、候选 `eafdfd75c`；Windows TRX 中 LanguageServer DSL 43/43、Integration DSL/IDE 27/27，含 T09 进程清理）

## P3 信任

- [x] 语言服务器接收信任状态，默认未信任
- [x] VS Code 传递信任状态，授予后通知
- [x] 桌面 IDE 的询问、保存、撤销
- [x] 用“加载即写标记文件”的插件验证 A1

## P4 错误检查

- [x] 不加载 DLL 的配置检查
- [x] 位置换算
- [x] 与普通错误合并发布，丢弃过期结果

## P5 其他功能

- [x] 补全
- [x] 悬停
- [x] 高亮

## P6 Sonqelra

- [x] 确认编译没有副作用
- [x] 实现 `Analyze`
- [x] 在两个编辑器中验证真实 Sonqelra 插件包（2026-12-28：真实 Avalonia IDE 与 VS Code 隔离实例，见 test.md §7）
- [x] 在真实 VS Code 窗口中验证受限模式与信任弹窗的授予/撤销 UI（2026-12-29 隔离 `--shared-data-dir` 后复现，见 test.md §9）
- [x] 在两个编辑器真实窗口中验证补全、悬停与语义高亮（2026-12-29，见 test.md §9；同时修复 IDE 侧三处问题）

## P7 收口

- [x] 包或配置变化后自动重启
- [x] `Docs/ADVANCED_TOPICS.md` 的 DSL 插件开发：新接口、无副作用要求、示例
- [x] `Docs/DEVELOPER_TOOLS.md`：功能、信任、故障排查
- [x] `Docs/MODE_SUPPORT.md`：注明 `-s` 不变
- [x] `vscode-old8lang` 的 README 与受限模式说明
- [x] `Docs/CHANGELOG.md`：仅记录插件接口
- [x] `python3 tools/dev_check.py` 通过（布局、Debug 构建 0 警告、Architecture 79/79、受影响契约 3947/3947）
- [x] 默认档全量测试以标准入口通过（不带 `--project`；2026-12-28 运行 `20261228T112024Z-790def19` 共 13007/13007 通过）
- [x] 实测结果写回 [test.md](test.md)
