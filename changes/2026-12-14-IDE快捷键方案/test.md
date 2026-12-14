# 验证计划与记录

2026-12-14 方案阶段。静态核对微软 General 表与仓库命令、菜单和按键处理代码。确认 F5 未区分修饰键、Ctrl+Shift+S 已有用途。未修改可执行代码，未运行构建、xUnit 或桌面交互测试。

实施时在 tests/Old8Lang.Tests.Integration 增加 IDE 快捷键测试，复用 IdeCommandAndSearchTests、IdeSettingsTests 的上下文。运行以下命令并逐阶段补记结果。

```sh
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj --filter "FullyQualifiedName~Ide"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

| 阶段 | 输入 | 预期 |
|---|---|---|
| A | 遍历预设、平台和焦点 | ID 有效、无歧义，提示与分发一致，未知配置安全回退 |
| A | 空闲、暂停、调试中、IL 下分别按三种 F5 | 只执行目标命令一次或解释禁用原因，绝不误启动 |
| A | Ctrl+Shift+S、Alt+F12、按住 F5 | 不误保存、不跳定义、不重复启动 |
| B | 模拟时钟超时、Esc、错误第二键、切换标签 | 清空等待，无串键或吞字 |
| B | 反向多行选区、空行、只读、撤销 | 范围正确，一次撤销恢复 |
| C | 多个脏文档中途取消或遇到磁盘冲突 | 不覆盖冲突文件，未保存项仍标脏 |
| C | 无结果、非法行号、首末条诊断 | 无异常，给出边界反馈 |

每阶段在 Windows、macOS、Linux 实机检查原生菜单与窗口是否重复触发、中文输入法选词、补全弹窗、表单、搜索框、终端输入、功能键占用及预设切换重启。记录系统、键盘布局、可复现步骤和结果。
