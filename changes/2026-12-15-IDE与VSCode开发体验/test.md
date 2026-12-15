# 验证记录与验收计划

## 2026-12-15 已执行

基线 `4ab0e00f`。本次仅新增方案和索引，以下验证已有功能。

| 命令 | 结果 |
|---|---|
| `cd vscode-old8lang && npm test` | 通过。含 TextMate、项目创建工具与 CLI JSON、LSP stdio、重启与重复关闭、DAP stdio。使用本地可用二进制，未启动真实扩展宿主。 |
| `unzip -Z1 vscode-old8lang/old8lang-0.3.0.vsix` | 本地包有 extension/out/extension.js、extension/server/Old8Lang.LanguageServer.dll，未列出 Old8Lang.App.dll。未检查其他分发版本。 |
| `dotnet build Old8Lang.slnx -c Release --no-restore --disable-build-servers -m:1 -v:q` | 通过，0 警告、0 错误。 |
| `dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj -c Release --no-build --settings tests/RunSettings/default.runsettings` | 563 通过，0 失败，0 跳过。 |

沙箱内首轮出现 MSBuild 服务连接超时和 VSTest 绑定套接字权限错误，以上 .NET 结论取自沙箱外重跑。未跑七项目全量、桌面交互、真实 VSIX 安装或性能测量。

## 实施时逐端验收，均待执行

在临时目录准备独立项目 A、B，路径含中文和空格，配置不同入口、环境和同名导出。分别在桌面发布版和干净的 VS Code 配置中执行。桌面若只支持单根，用切换工作区和嵌套项目验证隔离。每条记录版本、系统、操作、期望、实际和脱敏日志。

| 场景 | 操作 | 通过条件 |
|---|---|---|
| A 安装 | 仓库外打开 B，依次模拟 CLI 缺失、路径错误、选择有效工具 | 仍可编辑，提示可修复，修复后不用复制仓库即可运行 |
| B 上下文 | 从 A 切到 B，运行、检查、分析、调试，取消一次保存 | 参数与 cwd 指向 B，显示的模式与实际一致，取消时无子进程 |
| B 断点 | 解释和 VM 在 main 可执行行停下，再从 IL 发起调试，检查自定义 launch | 验证行号和局部变量，IL 不静默切换，显式配置保留 |
| C 保护 | 选择半条语句、捕获局部变量或已有同名函数，再在预览后改文件 | 危险操作禁用或提示刷新，文件无部分覆盖 |
| D 绑定 | 同名导出、后导入覆盖、别名、局部遮蔽、未保存修改、移动与删除 | 跳转和引用集合一致，重命名不改无关项目，导入保留注释和 CRLF，可一次撤销 |
| D 容量 | 两根共超过 1000 个文件，查询末尾文件，边索引边输入 | 完成前有明确状态，完成后能找到目标，旧诊断不覆盖新版本 |
| E 测试 | 成功、失败、同名、动态注册、零匹配、取消，重跑失败项 | 结果与实际执行集合相符，失败能定位，脚本级入口不虚报用例数 |
| F 会话 | 定义变量，下一次读取，触发错误后继续，切项目并重置 | 同会话保留状态，错误行可定位，不跨项目共享，关闭后子进程退出 |

自动化分工遵循[测试指南](../../Docs/TESTING_GUIDE.md#1-七个测试项目)。LanguageServer 覆盖绑定和版本，Integration 覆盖 CLI、桌面服务与协议，扩展增加真实宿主安装测试。项目资源走现有测试目录与清单，避免向跟踪夹具写入会话。性能与并发测试标记 Performance，使用 performance.runsettings。固定机器分别记录冷启动、热补全和诊断的中位数、P95、峰值内存与样本量。若改变模块装配或作用域派生，追加 Architecture 测试。
