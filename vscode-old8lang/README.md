# Old8Lang VSCode 扩展

这是 Old8Lang 编程语言的 Visual Studio Code 扩展，提供语法高亮、智能提示、错误检测、任务运行等功能。

## 功能特性

- **语法高亮**：为 `.old8` 文件提供完整的语法高亮支持
- **代码片段**：函数、异步函数、类、条件、循环、异常处理、switch、import、Lambda 等
- **智能补全**：提供关键字和符号的自动补全
- **错误诊断**：实时显示语法错误和警告，诊断带稳定规则编号（如 `O8-SEM-001`、`O8-MODE-001`），可按严重级别和 `old8lang.diagnostics.rules` 单独覆盖
- **快速修复与重构**：按 `context.only` 精确筛选（快速修复、提取、整理导入、内联等），不可用动作显示原因；整理导入、同规则批量修复、纯字面量内联与只读输入提取在无法安全改写时保持只读
- **代码格式化**：保留注释、字符串与混合换行，支持手动与保存时格式化，重复格式化无差异
- **跳转定义**：支持跳转到符号定义位置（F12），顶层符号支持跨文件
- **查找引用**：查找符号的所有引用位置（Shift+F12），顶层符号支持跨文件；引用计数排除声明，大结果集可查看完整去重列表
- **重命名符号**：重命名符号并自动更新所有引用（F2），顶层符号跨文件生效
- **查看签名影响**：右键“查看签名影响与参数改名预览”，只读列出声明的直接调用、无法确认与不可写目标，按文件展示差异；非导出、无逃逸的参数改名可整组应用，任一不确定项或预览期间文件/版本变化都会阻止写入
- **悬停提示**：鼠标悬停显示符号信息和文档注释
- **代码镜头**：在函数、类和方法声明上显示引用数量，点击可查看引用列表
- **参数名与推断类型内联提示**：分别由 `old8lang.editor.parameterHints`、`old8lang.editor.inferredTypes` 控制
- **选择范围**：按 `Shift+Alt+→` / `Shift+Alt+←` 在 token、表达式、语句、声明块之间扩展/收缩选区
- **项目检查**：命令“Old8Lang: 检查项目”按项目根与配置检查已打开和未打开源码，支持进度、取消、扫描预算与部分结果提示；问题面板区分语言服务、项目检查与 CLI 运行来源
- **任务支持**：通过 `Tasks: Run Task` 运行解释模式、IL 模式、虚拟机模式或语法检查
- **命令**：运行当前文件、语法检查当前文件、重启 Language Server、检查/取消项目检查、查看签名影响

## 安装

### 从 VSIX 安装

1. 下载 `.vsix` 文件
2. 在 VSCode 中打开命令面板 (`Ctrl+Shift+P` 或 `Cmd+Shift+P`)
3. 输入 "Install from VSIX" 并选择下载的文件

### 从源码安装

1. 克隆仓库
2. 进入 `vscode-old8lang` 目录
3. 运行 `npm install`
4. 运行 `npm run compile`
5. 按 `F5` 启动调试模式

## 配置

在 VSCode 设置中可以配置以下选项：

| 配置项 | 默认值 | 说明 |
| --- | --- | --- |
| `old8lang.languageServer.path` | `""` | Language Server 可执行文件或 `.dll` 路径；留空时自动探测 `server/` 目录或从源码项目启动 |
| `old8lang.languageServer.project` | `Old8Lang.LanguageServer` | 源码开发模式下要启动的 Language Server 项目 |
| `old8lang.compiler.path` | `""` | `Old8Lang.App` 可执行文件或 `.dll` 路径 |
| `old8lang.compiler.project` | `apps/Old8Lang.App` | 编译器项目路径，`compiler.path` 为空时使用 |
| `old8lang.compiler.mode` | `interpreter` | “运行当前文件”使用的模式：`interpreter`、`il` 或 `vm` |
| `old8lang.mode` | `""` | 按项目根推送给 Language Server 的检查模式；留空时使用 `o8package.json` 的 `old8lang.runtime` |
| `old8lang.environment` | `""` | 项目环境名（对应 `o8package.json` 的 `environments` 或 `.old8env.<env>`） |
| `old8lang.repositoryRoot` | `""` | Old8Lang 源码仓库根目录；留空自动探测 |
| `old8lang.dotnet.path` | `dotnet` | `dotnet` 可执行文件路径或命令名 |
| `old8lang.diagnostics.level` | `hint` | 客户端显示诊断的最高严重级别：`error`、`warning`、`information`、`hint` |
| `old8lang.diagnostics.rules` | `{}` | 按诊断编号覆盖严重级别，例如 `{ "O8-MODE-001": "off" }` |
| `old8lang.editor.parameterHints` | `true` | 是否显示调用参数名内联提示 |
| `old8lang.editor.inferredTypes` | `false` | 是否显示推断类型内联提示（宿主总开关优先生效） |
| `old8lang.editor.codeLensReferences` | `true` | 是否显示引用数量代码镜头 |
| `old8lang.trace.server` | `off` | 跟踪 Language Server 通信 |

配置项会在修改时校验：路径不存在、模式或诊断级别取值无效时会给出警告。每个工作区根的模式、规则、代次与编辑器开关分别通过 `workspace/didChangeConfiguration` 同步，不会把一个根的模式广播给其他根。未信任工作区忽略工作区提供的工具路径，并禁用运行、调试、项目脚本、模板安装与 DSL 插件。授予信任后 DSL 插件立即启用。

## 运行与任务

命令面板中的命令：

- `Old8Lang: 运行当前文件`：按 `old8lang.compiler.mode` 运行当前 `.old8` 文件
- `Old8Lang: 语法检查当前文件`：等价于 `-s`
- `Old8Lang: 重启 Language Server`：修改服务器配置后重新启动
- `Old8Lang: 检查项目` / `Old8Lang: 取消项目检查`：按项目根对已打开缓冲和未打开源码做可取消、有预算的检查
- `Old8Lang: 查看签名影响与参数改名预览`：预览参数影响与受限参数改名，整组文件差异确认后应用

也可以在 `tasks.json` 中直接引用任务类型：

```json
{
  "version": "2.0.0",
  "tasks": [
    {
      "label": "Old8Lang: 语法检查",
      "type": "old8lang",
      "command": "check",
      "file": "${file}"
    },
    {
      "label": "Old8Lang: IL 模式运行",
      "type": "old8lang",
      "command": "il",
      "file": "${file}",
      "args": ["--debug"]
    }
  ]
}
```

`command` 支持 `interpreter`（`-f`）、`il`（`-il`）、`vm`（`-vm`）、`check`（`-s`）。

## 构建 Language Server

打包扩展前会把 Language Server 发布到 `server/` 目录：

```bash
npm run prepare:server
```

也可以手动执行：

```bash
cd ../Old8Lang.LanguageServer
dotnet publish -c Release -o ../vscode-old8lang/server
```

## 开发

### 要求

- Node.js 18+
- .NET 10.0 SDK
- VSCode 1.75+

### 构建

```bash
npm install
npm run compile
```

`npm run compile` 先由 `tsc` 做类型检查，再用 `esbuild` 把扩展及其依赖打包为 `out/extension.js`。

### 打包

```bash
npm run package:vsix
```

该命令会先发布 Language Server，再执行 `vsce package --no-dependencies`，产物为 `old8lang-<version>.vsix`。

## 已知限制

- 参数重排与移除、跨文件受限重构尚未开放；更改签名首版只允许非导出、无逃逸函数的参数改名，动态调用、函数值传递、索引不完整或任何无法确认的用法都会阻止整组写入。
- 语法检查覆盖项目时可跳过超大文件、二进制/不可读文件或超出预算的文件，并在结果中标记为部分扫描；扫描未完成不能视为“全部通过”。
- 跨文件能力基于 token 级索引：若另一个文件自己声明了同名顶层符号，会被视为独立程序并跳过，
  以避免把互不相关的脚本算进引用；同一项目根内按绑定身份隔离，第二个项目的同名符号不会混入。
- 方法、参数等文件内作用域的符号仍只在当前文件内查找引用和重命名（受限参数改名通过签名影响显式触发，覆盖绑定到的调用与命名实参）。
- 未信任工作区只允许静态编辑，运行、调试、性能分析、项目脚本、任务、新建项目、本地模板安装与 DSL 插件均被禁用。
- IL 模式不支持源码级断点单步，启动调试时会要求选择解释/VM 临时后端或取消；解释模式的断点仅保证在可探测位置命中。

## 许可证

与 Old8Lang 主项目保持一致（MIT）。
