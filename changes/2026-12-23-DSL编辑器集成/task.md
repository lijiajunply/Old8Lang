# 任务清单

三平台进程清理证据见[实测第 5、7 节](test.md#5-windows-生命周期)（Windows 见第 5 节；macOS 实机与 Linux aarch64 容器见第 7 节）；两个编辑器的真实交互见[第 7 节](test.md#7-2026-12-28-当前主线复核)。

## P1 接口

- [x] `IDslLanguageService` 及数据类型
- [x] 测试插件：正常、死循环、崩溃、非法位置、向标准输出打印
- [x] 旧插件不重新编译的兼容用例

## P2 插件进程

- [x] `Program.Main` 支持 `--dsl-host`
- [x] `Old8Lang.Tooling.Protocol` 增加消息类型
- [x] 管理器：启动、取消、超时、重启、停用、闲置退出
- [x] 三个平台上确认没有残留进程（含正常关闭和撤销信任；macOS、Linux 当前候选见 test.md §7，Windows 见 §5）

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
- [x] 在两个编辑器中手工检查（2026-12-28：真实 Avalonia IDE 与 VS Code 隔离实例，见 test.md §7）

## P7 收口

- [x] 包或配置变化后自动重启
- [x] `Docs/ADVANCED_TOPICS.md` 的 DSL 插件开发：新接口、无副作用要求、示例
- [x] `Docs/DEVELOPER_TOOLS.md`：功能、信任、故障排查
- [x] `Docs/MODE_SUPPORT.md`：注明 `-s` 不变
- [x] `vscode-old8lang` 的 README 与受限模式说明
- [x] `Docs/CHANGELOG.md`：仅记录插件接口
- [x] `python3 tools/dev_check.py` 与默认档全量测试（dev_check 通过；默认档 12945/12954，9 项与 DSL 无关的既有失败已记录 Todo 与 test.md §7）
- [x] 实测结果写回 [test.md](test.md)
