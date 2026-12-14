# 验证计划与记录

方案阶段仅静态核对源码和文档。下列场景均待实施后验证，不代表已通过。

| 阶段 | 操作与通过条件 |
|---|---|
| P0 隔离 | 用模拟 LSP 记录方法及 URI。仅打开配置不启动服务。混合标签打开、修改、保存全部、改名、关闭、重连后，非源码 URI 请求数为零。以虚构密钥作为标记，确认报文和日志中均无该值。 |
| P0 本地编辑 | 断开 LSP，依次编辑含引号和 # 的环境值、重复键、错误 JSON、嵌套项目配置。逐层核对着色、错误范围、键提示及修复后清除。 |
| P1 补全 | IDE 与 VS Code 干净配置分别测试 fu、局部变量前缀、已知对象点号、成员链、不可访问成员、注释和字符串。快速键入不等 180 ms，确认弹窗来自 Old8 服务，接受后不重复前缀、不暴露片段占位符。 |
| P1 悬浮 | 光标放在另一行，悬浮同名遮蔽变量、类、方法、有无注释的声明、含中文及 emoji 的行。慢响应期间切页，无过期内容。 |
| P2 断点 | 依次验证 VM 和解释模式。点击、F9、插行、无效行、末个断点删除、命中、切帧、单步和停止后状态正确。IL 显示限制。 |
| P3 运行 | 对比 IDE 与项目根目录执行 old8lang run dev 的输出和退出码。覆盖带空格路径、环境同名脚本、命令错误、停止、重跑和普通目录。 |
| P4 保存 | 修改表单后切源码并撤销，反向编辑再保存重开。验证未知字段、换行和权限保留。模拟外部修改、无效 JSON、只读目录，确保原文件未损坏且草稿可恢复。 |
| P5 编辑 | 单独打开 .env.local，新增空值，搜索并修改带引号的键值，删除重复键中的一行，定位源码、撤销、保存重开。逐字核对其他行、空行、注释、CRLF 和文件末尾换行。复杂多行内容保持原样。 |
| P5 语义与隐私 | 对比 .env 与 .old8env 中的 `KEY=a=b #x`，后者值保留 ` #x`。核对项目根和子目录的加载提示。切页后恢复遮盖，差异、日志、会话和 LSP 均无测试密钥。模拟外部修改，确认不覆盖磁盘且草稿保留。 |

## 实施后的自动化入口

- 语言协议和候选内容归入 LanguageServer，工作区、项目读写和 CLI 一致性归入 Integration。两个真实客户端分别保留菜单与悬浮的手工验收记录。
- 新增 .old8 测试资源按用途遵循 [测试指南](../../Docs/TESTING_GUIDE.md)。性能或并发专项按 Performance 分档。

```bash
dotnet build Old8Lang.slnx
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```
