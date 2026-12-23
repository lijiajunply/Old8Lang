# 验证

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [任务](task.md)

尚未执行任何用例。§1 是阅读代码得到的现状。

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

尚未执行。
