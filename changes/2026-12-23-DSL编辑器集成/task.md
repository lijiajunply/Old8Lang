# 任务清单

状态：方案完成，代码未开始。没有前置批次。

## P1 接口

- [ ] `IDslLanguageService` 及数据类型
- [ ] 测试插件：正常、死循环、崩溃、非法位置、向标准输出打印
- [ ] 旧插件不重新编译的兼容用例

## P2 插件进程

- [ ] `Program.Main` 支持 `--dsl-host`
- [ ] `Old8Lang.Tooling.Protocol` 增加消息类型
- [ ] 管理器：启动、取消、超时、重启、停用、闲置退出
- [ ] 三个平台上确认没有残留进程

## P3 信任

- [ ] 语言服务器接收信任状态，默认未信任
- [ ] VS Code 传递信任状态，授予后通知
- [ ] 桌面 IDE 的询问、保存、撤销
- [ ] 用“加载即写标记文件”的插件验证 A1

## P4 错误检查

- [ ] 不加载 DLL 的配置检查
- [ ] 位置换算
- [ ] 与普通错误合并发布，丢弃过期结果

## P5 其他功能

- [ ] 补全
- [ ] 悬停
- [ ] 高亮

## P6 Sonqelra

- [ ] 确认编译没有副作用
- [ ] 实现 `Analyze`
- [ ] 在两个编辑器中手工检查

## P7 收口

- [ ] 包或配置变化后自动重启
- [ ] `Docs/ADVANCED_TOPICS.md` 的 DSL 插件开发：新接口、无副作用要求、示例
- [ ] `Docs/DEVELOPER_TOOLS.md`：功能、信任、故障排查
- [ ] `Docs/MODE_SUPPORT.md`：注明 `-s` 不变
- [ ] `vscode-old8lang` 的 README 与受限模式说明
- [ ] `Docs/CHANGELOG.md`：仅记录插件接口
- [ ] `python3 tools/dev_check.py` 与默认档全量测试
- [ ] 实测结果写回 [test.md](test.md)
