# 设计

[需求](spec.md) · [计划](plan.md) · [任务](task.md) · [验证](test.md)

## 1. 总体结构

```text
IDE / VS Code ──LSP──> 语言服务器 ──标准输入输出──> 插件进程（每个项目最多一个）
                        不加载插件                     加载插件 DLL
```

插件进程使用语言服务器自己的可执行文件，加参数 `--dsl-host` 启动。

| 方案 | 结论 |
|---|---|
| 在语言服务器进程内加载 | 不选。插件死循环会拖垮编辑器，DLL 加载后也无法更新 |
| 使用 `Old8Lang.Tooling.Worker` | 不选。它由桌面 IDE 启动，且约定只做构建 |
| 语言服务器可执行文件加参数 | **采用**。两个编辑器都已携带它，无需增加分发内容 |

`Program.Main` 目前没有参数，需要增加。带 `--dsl-host` 时不初始化 LSP。

## 2. 插件接口

在 `Old8Lang.Runtime/Dsl/` 新增可选接口。插件工厂实现它即表示支持编辑器功能，做法与现有的 `IDslPluginModuleProvider` 相同：

```csharp
public interface IDslLanguageService
{
    IReadOnlyList<DslTextDiagnostic> Analyze(DslTextDocument document, CancellationToken token);
    IReadOnlyList<DslCompletion> Complete(DslTextDocument document, DslTextPosition position, CancellationToken token) => [];
    DslHover? Hover(DslTextDocument document, DslTextPosition position, CancellationToken token) => null;
    IReadOnlyList<DslToken> Tokenize(DslTextDocument document, CancellationToken token) => [];
}
```

- 只有 `Analyze` 必须实现。
- 语言服务器逐个发送请求，插件不会被并发调用。
- 契约主版本保持 1，旧插件不受影响。
- `DslTextDocument` 包含 DSL id、正文、源文件路径、基准目录，内容与 `DslPluginRequest` 对应。
- 接口文档写明：不得写文件、访问网络或产生其他副作用。宿主无法强制，只能约定。
- 正文位置沿用现有规则：行从 1 开始，列从 0 开始，按 UTF-16 计数。

`DslTextDiagnostic` 包含级别、错误码、消息、起止位置。高亮种类只允许使用语言服务器已声明的类型，其他种类忽略。

## 3. 位置换算

DSL 正文从开启行的下一行开始，内容与源文件逐字符相同。因此：

- 源文件行 = 正文起始行 + 正文行 − 1
- 列不变。LSP 的行从 0 开始，发送前再减 1

超出正文的位置收回到最近的有效位置，保证错误仍能显示。

正文范围使用现有的 `RawDslRegionScanner`，不另写扫描规则。DSL 块没有写完时不请求插件。

## 4. 信任

| 编辑器 | 信任来源 |
|---|---|
| VS Code | 现有的工作区信任。扩展已支持受限模式，授予信任后通知语言服务器 |
| 桌面 IDE | 新增。项目配置了插件且未决定时询问一次，按项目绝对路径保存在用户设置中 |

- 语言服务器没有收到信任信息时，一律视为未信任。
- 使用单独的通知 `old8lang/workspaceTrust` 发送完整的可信目录列表，不放在普通配置中，因为普通配置可能来自项目目录。
- 信任结果不写入项目目录，避免项目自己声明可信。
- 撤销信任后立即结束插件进程，并清除它产生的错误和高亮。
- 桌面 IDE 的询问要列出将加载的包名和路径，默认选项为“不信任”。

未信任时仍可以检查配置：包是否在 `References` 中、目录和 DLL 是否存在。这些只需读取文件，不加载 DLL。

## 5. 请求与更新

| 功能 | 触发 | 时限 |
|---|---|---|
| 错误检查 | 复用现有的输入防抖 | 2 秒 |
| 高亮 | 编辑器请求语义高亮时 | 1 秒 |
| 补全、悬停 | 使用者操作 | 500 毫秒 |

- 每个请求带文档版本。返回时版本已过期就丢弃。
- 新的检查请求会取消同一 DSL 块的旧请求。
- 正文超过 1 MiB 时不请求，并给出提示。
- DSL 错误与普通错误合并后一起发布，否则后发布的会覆盖先发布的。
- 光标在 DSL 正文内时，只返回插件的补全，不混入 Old8Lang 的关键字。

补全和高亮的时限只影响本次请求：超时返回空结果。

## 6. 故障处理

| 情况 | 处理 |
|---|---|
| 单次超时 | 发出取消。1 秒内没有响应则结束进程，下次请求时重启 |
| 崩溃 | 下次请求时重启 |
| 连续失败 3 次 | 停用，直到插件配置或包内容改变，并显示一条提示 |
| 契约版本不符、DLL 加载失败 | 在 `o8package.json` 对应位置显示错误 |
| 返回内容过大或格式错误 | 丢弃，计为一次失败 |

进程间使用一行一个 JSON 的格式，与 `Old8Lang.Tooling.Worker` 相同。插件可能向标准输出打印内容，因此在加载插件之前，先把 `Console.Out` 转到标准错误。

插件进程在以下情况退出：标准输入关闭、闲置 10 分钟、语言服务器进程消失。

`o8package.json` 或插件包中的 DLL 变化时重启进程，每 2 秒检查一次正在使用的项目。因为 DLL 不在语言服务器中，重启即可使用新版本。

Windows 会锁定已加载的 DLL：原地覆盖同一版本的包之前需要先撤销信任或关闭编辑器。安装新版本使用新目录，不受影响。

## 7. Sonqelra

`SonqelraBridge.Compile` 只编译并生成乐谱与导出计划，不写文件，因此可用于检查错误。它遇到第一个错误就抛出异常，首版只能显示一个错误。

补全和高亮需要 `Sonqelra.Lang` 提供词法信息。它在另一个仓库，首版只实现 `Analyze`，其余功能用测试插件验证。

需先确认：正文包含导入时，编译是否只读取文件。

## 8. 受影响的程序集

| 程序集 | 改动 |
|---|---|
| `Old8Lang.Runtime` | 接口与数据类型 |
| `Old8Lang.Tooling.Protocol` | 进程间消息，不含后端类型 |
| `Old8Lang.LanguageServer` | 插件进程、管理器、四种功能的接入 |
| `apps/Old8Lang.Ide`、`Old8Lang.Ide.Core` | 信任询问与保存 |
| `vscode-old8lang` | 传递信任状态 |
| `libs/Old8Lang.SonqelraDsl` | 实现 `Analyze` |

`Old8Lang.Hosting` 中现有的 `DslPluginLoader` 直接复用。语言服务器已引用 Hosting，无需新增依赖。
