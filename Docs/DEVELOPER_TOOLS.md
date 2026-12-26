# Old8Lang 开发工具

本文档汇总 Old8Lang 的开发工具，包括 Language Server、VSCode 扩展、Avalonia 桌面 IDE、调试器和性能分析工具。

## 目录

- [Language Server 和 VSCode 扩展](#language-server-和-vscode-扩展)
  - [快速开始](#快速开始)
  - [架构说明](#架构说明)
  - [开发指南](#开发指南)
  - [使用说明](#使用说明)
- [Old8Lang.Ide 桌面编辑器](#old8langide-桌面编辑器)
- [调试器](#调试器)
  - [主要功能](#主要功能)
  - [命令参考](#命令参考)
  - [使用示例](#使用示例)
- [性能分析工具](#性能分析工具)
  - [主要功能](#主要功能-1)
  - [使用指南](#使用指南)
  - [性能指标说明](#性能指标说明)

---

## Language Server 和 VSCode 扩展

### 快速开始

#### 步骤 1: 构建 Language Server

```bash
# 进入 Language Server 目录
cd Old8Lang.LanguageServer

# 构建项目
dotnet build -c Release

# 发布到扩展的 server/ 目录（框架依赖，需要目标机器安装 .NET 10 运行时）
cd ../vscode-old8lang
npm run prepare:server
```

需要独立分发的可执行文件时，再按目标平台发布：

```bash
# macOS (Apple Silicon) / macOS (Intel) / Windows / Linux
dotnet publish Old8Lang.LanguageServer -c Release -r osx-arm64 --self-contained -o vscode-old8lang/server
```

#### 步骤 2: 构建 VSCode 扩展

```bash
# 进入扩展目录
cd vscode-old8lang

# 安装依赖
npm install

# 编译 TypeScript
npm run compile
```

#### 步骤 3: 安装扩展

##### 方法 A: 调试模式（开发）

1. 在 VSCode 中打开 `vscode-old8lang` 目录
2. 按 `F5` 启动扩展开发宿主
3. 在新窗口中打开包含 `.old8` 文件的项目

##### 方法 B: 安装 VSIX（用户）

```bash
# 打包扩展（会先发布 Language Server 到 server/）
npm run package:vsix

# 安装扩展
code --install-extension old8lang-0.3.0.vsix
```

#### 验证安装

创建一个 `test.old8` 文件：

```old8
// 测试语法高亮
func greet(name:string):void {
    message <- $"Hello, {name}!"
    PrintLine(message)
}

// 测试类定义
class Person {
    public name:string
    public age:int

    public func sayHello():void {
        PrintLine($"I'm {name}, {age} years old")
    }
}

// 主程序：Old8Lang 的入口就是脚本顶层，没有隐式的 main 函数
greet("Old8Lang")

person <- Person()
person.name <- "张三"
person.age <- 25
person.sayHello()
```

验证功能：
1. **语法高亮**：关键字应该有不同颜色
2. **错误诊断**：尝试写错误的语法，应该看到红色波浪线
3. **自动补全**：输入 `fu` 应该提示 `func` 等关键字
4. **括号匹配**：输入 `{` 应该自动补全 `}`

### 架构说明

#### Language Server (Old8Lang.LanguageServer)

Language Server 是一个独立的进程，负责提供语言智能功能：

- **文档管理 (DocumentManager)**: 管理打开的文档，维护解析结果、按行 Token 索引（`TokenLineIndex`）与符号表；支持语法错误时的悬空 `.` 容错恢复
- **文档同步与防抖诊断 (TextDocumentSyncHandler / DiagnosticsScheduler)**: 处理文档打开、修改、保存、关闭事件，对 `didChange` 执行按 URI 的防抖合并与后台解析
- **自动补全 (CompletionHandler)**: 提供关键字、代码片段、内置函数、词法作用域符号与成员链智能补全（按访问位置严格区分 `public` / `protected` / `private` 与静态成员）；同项目导出可附带 `additionalTextEdits` 自动导入，已有模块别名时直接插入 `alias.name`
- **项目感知绑定 (BindingResolver)**: 按词法作用域、实际 import、模块导出与同名“后导入覆盖先导入”解析；声明身份含定义 URI、位置与种类，别名单独建绑定边；独立脚本的同项目唯一候选只作推测导航（悬停与诊断标注来源，禁止据此批量改写）；定义、引用、补全、诊断与重命名共用同一结果
- **跳转定义 / 查找引用 / 重命名**: 顶层符号按实际导入跨文件解析；重命名只改可证明绑定到同一目标的位置，导出重命名会同步更新 import 中的原名且保留别名，模块别名成员可定位与重命名；同名导出按项目隔离
- **自动导入快速修复**: 未定义或推测绑定的名字可按项目内模块导出生成 `import { name } from "./..."` 快速修复，多个来源逐个列出；已安装包入口（项目/工作区 `packages/` 与全局 `~/.old8lang/packages/`）的导出以包名为模块说明符参与快速修复与补全；已有模块别名时复用别名改写引用；插入点保留头部注释、宏定义、条件编译边界、现有导入顺序与 CRLF/LF 换行
- **测试静态发现**: `old8lang/discoverTests` 只扫描语法 token 中的 `TestRunner.Describe/It/Test/Each` 字符串字面量注册，不执行源码、不处理动态注册；`Each` 只发现声明，各组数据在运行后按 `parentCaseId` 挂到声明下面，可单独运行；返回项目相对路径、套件/用例位置与稳定用例 ID（`相对路径:行:列:套件/用例`），供两端测试树共享
- **测试运行协议**: 显式测试运行支持 `--test-filter` / `--test-events` / `--test-junit` / `--test-run-id`，Runtime `TestRunner` 提供可选筛选与注册/开始/完成回调，事件经独立 JSONL 文件输出并带有运行 ID、项目相对路径、套件、用例 ID、位置、状态、耗时与错误
- **调用层次与类型层次 (CallHierarchyHandler / TypeHierarchyHandler)**: 支持单文件与跨文件的调用方/被调方追踪，以及类继承、接口实现与混入（冒号继承列表）层次浏览
- **内联变量值 (InlineValuesHandler)**: 实现 LSP 3.17 `textDocument/inlineValue`，在调试暂停时联动 DAP 映射及 `old8lang/updateDebugSnapshot` 变量快照
- **已安装依赖索引**: `InstalledPackageIndex` 解析项目/工作区 `packages/` 与全局包目录的入口导出，按目录清单与入口/清单文件元数据缓存并在包升级、替换或工作区显式失效时刷新；索引状态响应增加 `installedPackageCount`
- **安全重构**: 除提取函数外新增「提取为变量」，仅对单行简单赋值右侧的完整 token 表达式放行，校验 token 边界、禁用声明/控制流/导入/注释片段并生成不冲突的变量名，插入位置保留缩进与换行风格
- **符号重命名入口**: 桌面 IDE 新增「重命名符号」命令（`F2`）与输入对话框，经 LSP 安全门获取可证明绑定的 WorkspaceEdit，多文件修改先展示确认预览再应用
- **LSP 代码操作入口**: 桌面 IDE 的「显示上下文动作」（VS Code / VS 预设均为 `Cmd+.` / `Ctrl+.`）会按当前光标或选区读取 LSP 代码操作（未定义符号快速修复、提取函数/变量等），在对话框中选择后经统一 WorkspaceEdit 安全流程应用
- **工作区索引 (WorkspaceIndex)**: 扫描工作区中的 `.old8` 文件并缓存解析结果；桌面服务状态提示包含最近一次索引详细摘要（含已安装包数量）；按文档版本合入打开缓冲区（未保存内容优先），锁外解析、按代次发布；监听文件创建/删除/移动与清单变化，每 2 秒补扫兜底；按项目根（最近 `o8package.json`）隔离同名声明；文件预算耗尽时通过 `old8lang/workspaceIndexStatus`、`old8lang/workspaceIndexContinue`、`old8lang/workspaceIndexRebuild` 查询已索引数量、追加预算或重建
- **代码镜头 (CodeLensHandler)**: 在函数、类、方法上显示引用数量
- **选择范围 (SelectionRangeHandler)**: token → 括号表达式 → 语句 → 声明块 → 文档
- **参数名内联提示 (InlayHintHandler)**: 在调用点标注 `a:`、`b:`
- **悬停提示 (HoverHandler)**: 显示符号的详细信息

##### 技术栈

- .NET 10.0
- OmniSharp.Extensions.LanguageServer (LSP 实现库)
- Old8Lang 核心解析器

#### VSCode 扩展 (vscode-old8lang)

VSCode 扩展作为 LSP 客户端，与 Language Server 通信：

- **语法高亮**: 基于 TextMate 语法定义
- **语言配置**: 括号匹配、自动闭合、注释等
- **LSP 客户端**: 与 Language Server 通信
- **工作区索引入口**: 状态栏显示已索引数量与未完成/错误状态，命令面板提供「显示工作区索引状态」「继续索引工作区」「重建工作区索引」，可在需要时追加预算或重建
- **测试资源管理器**: 通过 `TestController` 发现 o8package.json 顶层 `test` 脚本的字面量用例并按套件/用例展示；支持运行全部、运行所选（按用例 ID 精确筛选）、失败定位与重跑失败、运行时发现的动态用例展示；未配置 test 入口时给出模板指引命令；调试配置仅对单个可精确筛选用例提供，把 `testFilter`/`testEvents`/`testRunId` 传入 DAP launch，按事件回传通过/失败与错误位置
- **解释会话**: `Old8Lang: 在解释会话中运行选区/当前语句`（`Shift+Enter`）按项目、工具与环境复用持久解释进程；有选区发送选区，无选区用语法扫描取光标处完整顶层语句，句子残缺先提示补全；输出与历史写入「Old8Lang 解释会话」通道，错误可跳回原文件位置；提供取消当前片段（协作式取消，保留会话）、重置与停止命令，配置变更/工作区关闭时回收进程

##### 技术栈

- TypeScript
- VSCode Extension API
- vscode-languageclient

### 开发指南

#### 开发 Language Server

1. 确保已安装 .NET 10.0 SDK

2. 构建项目：
```bash
cd Old8Lang.LanguageServer
dotnet build -c Release
```

3. 运行测试（可选）：
```bash
cd ..   # 回到仓库根
dotnet test tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj --filter "FullyQualifiedName~LanguageServer"
```

4. 发布独立可执行文件：
```bash
# Windows
dotnet publish -c Release -r win-x64 --self-contained

# macOS (Intel)
dotnet publish -c Release -r osx-x64 --self-contained

# macOS (Apple Silicon)
dotnet publish -c Release -r osx-arm64 --self-contained

# Linux
dotnet publish -c Release -r linux-x64 --self-contained
```

#### 开发 VSCode 扩展

1. 安装依赖：
```bash
cd vscode-old8lang
npm install
```

2. 编译 TypeScript：
```bash
npm run compile
```

3. 调试扩展：
   - 在 VSCode 中打开 `vscode-old8lang` 目录
   - 按 `F5` 启动调试
   - 这会打开一个新的 VSCode 窗口，其中已加载扩展

4. 监视模式（自动编译）：
```bash
npm run watch
```

#### 打包和发布

##### 打包 Language Server

`package:vsix` 会自动把 Language Server 发布到扩展的 `server` 目录；

```bash
cd vscode-old8lang
npm run prepare:server
```

##### 打包 VSCode 扩展

```bash
cd vscode-old8lang
npm install
npm run package:vsix
```

脚本等价于先执行 `dotnet publish`，再执行 `vsce package --no-dependencies`。

这会生成 `.vsix` 文件，可以分发给用户。

3. 安装 VSIX：
```bash
code --install-extension old8lang-0.3.0.vsix
```

### 使用说明

#### 安装扩展

1. 从 VSIX 文件安装：
   - 打开 VSCode
   - 按 `Ctrl+Shift+P` (Windows/Linux) 或 `Cmd+Shift+P` (macOS)
   - 输入 "Extensions: Install from VSIX"
   - 选择 `.vsix` 文件

2. 或者直接在 VSCode 扩展市场搜索 "Old8Lang"（如果已发布）

#### 配置

在 VSCode 设置中可以配置：

```json
{
  "old8lang.languageServer.path": "/path/to/Old8Lang.LanguageServer",
  "old8lang.compiler.path": "/path/to/Old8Lang.App",
  "old8lang.compiler.mode": "interpreter",
  "old8lang.diagnostics.level": "warning",
  "old8lang.trace.server": "verbose"
}
```

| 配置项 | 说明 |
| --- | --- |
| `old8lang.languageServer.path` | 服务器可执行文件或 `.dll`；留空时自动探测 `server/` 或从源码项目启动 |
| `old8lang.languageServer.project` | 源码开发模式下启动的项目 |
| `old8lang.compiler.path` / `old8lang.compiler.project` | 编译器可执行文件或项目 |
| `old8lang.compiler.mode` | 运行当前文件的模式：`interpreter` / `il` / `vm` |
| `old8lang.mode` | 按项目根推送给 Language Server 的检查模式；留空使用 `o8package.json` 的 `old8lang.runtime` |
| `old8lang.environment` | 项目环境名；留空表示项目默认，不注入通用 `.env` |
| `old8lang.repositoryRoot` | 显式指定 Old8Lang 源码仓库根目录 |
| `old8lang.dotnet.path` | `dotnet` 命令路径 |
| `old8lang.diagnostics.level` | 客户端显示诊断的最高严重级别 |
| `old8lang.diagnostics.rules` | 按诊断编号覆盖严重级别，例如 `{ "O8-MODE-001": "off" }` |
| `old8lang.editor.parameterHints` / `old8lang.editor.inferredTypes` | 参数名与推断类型内联提示开关（推断类型默认关闭） |
| `old8lang.editor.codeLensReferences` | 引用数量代码镜头开关 |
| `old8lang.trace.server` | LSP 通信跟踪 |

项目根的 `mode`、规则、配置代次与编辑器开关分别通过 `workspace/didChangeConfiguration` 推送；切换模式或规则后旧模式诊断会撤销并重查打开文件。未信任工作区忽略工作区提供的工具路径，运行、调试、脚本与模板安装禁用。

#### 功能使用

1. **语法高亮**：打开 `.old8` 文件即可自动高亮

2. **智能补全**：
   - 输入时自动弹出补全列表
   - 或按 `Ctrl+Space` 手动触发

3. **错误诊断与快速修复**：
   - 诊断带稳定编号（如未定义符号 `O8-SEM-001`、猜测绑定 `O8-SEM-002`、语法错误 `O8-SYN-001/002`、模式不支持 `O8-MODE-001`、契约前置/后置/声明绑定 `O8-CONTRACT-001/002/003`），消息变化不影响修复匹配。函数规约与类型不变量的 `checked`/`strict` 诊断及 `requires` / `ensures` / `invariant` / `result` 语义高亮复用同一绑定结果。
   - 快速修复与重构按 `context.only` 精确筛选；整理导入、同规则批量修复、纯字面量内联与只读输入提取在目标不可写、版本过期或无法证明安全时不提供编辑；客户端声明 `disabledSupport` 时不可用动作附带原因。
   - `O8-MODE-001` 用于模式兼容提示（如显式目标检查下 VM/IL 动态代码缺少类型证据，或仅解释模式模块被其它后端拒绝）；官方 `Gui` 模块在解释、IL、VM 三模式均支持。IDE/项目配置选择的执行模式在 Dynamic 级别不额外告警，保持旧脚本行为；Checked/Strict 仍按级别提示。
   - 扩展的运行与检查任务会把带源码位置的 CLI 错误送到「问题」面板。点击条目可跳转，原始详情保留在终端。需要配套版本的 CLI。
   - 语法错误会在编辑器中以波浪线标记，悬停查看错误详情

4. **跳转定义**：
   - 右键点击符号 → "Go to Definition"
   - 或按 `F12`

5. **查找引用**：
   - 右键点击符号 → "Find All References"
   - 或按 `Shift+F12`

6. **悬停提示**：
   - 鼠标悬停在符号上查看详细信息

7. **代码镜头**：
   - 函数、类和方法声明上显示引用数量，点击查看引用列表

8. **选择范围**：
   - `Shift+Alt+→` / `Shift+Alt+←` 在 token、表达式、语句、声明块之间扩展/收缩选区

9. **参数名与推断类型内联提示**：
   - 调用 `add(1, 2)` 时显示 `add(a: 1, b: 2)`；推断类型默认关闭，可在设置开启（宿主总开关优先）

10. **项目检查**：
   - 命令“Old8Lang: 检查项目”按项目根检查已打开缓冲（未保存缓冲优先）和未打开 `.old8` 源码，跳过 `bin`/`obj`/`.git` 等目录、超大文件与超出预算的文件，并标明部分结果原因。
   - “Old8Lang: 取消项目检查”中断当前扫描并保留已得部分结果；问题面板区分语言服务、项目检查与 CLI 运行来源，删除/重命名/清单与依赖变更/关闭未保存文档后不保留幽灵问题。

11. **签名影响与受限参数改名**：
   - 命令“Old8Lang: 查看签名影响与参数改名预览”只读列出声明、直接调用、无法确认与不可写目标并计数，按文件展示差异；不可确认、不可写或非导出/有逃逸时禁用应用并显示理由。
   - 非导出、无逃逸函数的参数改名会在预览中同步函数体与已绑定命名实参；应用前复核打开文档版本与被修改文件，任一文件冲突或变化则整组作废并重新计算。

12. **格式化**：
   - 手动、选区与保存时格式化保留注释、字符串、预处理文本与 CRLF/LF 混合换行，重复执行无差异；格式化失败或结果过期时保留缓冲并提示原因。

13. **任务与命令**：
   - `Tasks: Run Task` 提供解释 / IL / VM / 语法检查任务
   - 命令面板提供“运行当前文件”“语法检查当前文件”“重启 Language Server”“检查项目”“取消项目检查”“查看签名影响与参数改名预览”“显示引用”

#### 扩展功能

##### 当前已实现的功能

- ✅ 语法高亮（含 `///` 文档注释标签、字符串插值转义/嵌套花括号、预编译指令、装饰器与泛型嵌套）、代码片段
- ✅ 文档同步、实时错误诊断（按 URI 防抖后台执行、按文档版本号丢弃过期结果并回传 `PublishDiagnosticsParams.Version`、可按级别过滤）
- ✅ 智能补全（含词法作用域、继承成员链与按访问位置过滤的私有/受保护成员）、签名帮助、文档符号
- ✅ 跳转定义、查找引用、重命名（按项目与实际 import 解析；独立脚本推测导航禁止批量改写；模块别名成员与导出重命名同步 import）
- ✅ 自动导入快速修复与补全附加编辑（复用模块别名，保留头部注释、条件编译边界、导入顺序与换行）
- ✅ 工作区索引状态栏与「显示索引状态 / 继续索引 / 重建索引」命令
- ✅ 调用层次结构（Call Hierarchy）与类型层次结构（Type Hierarchy，支持跨文件）
- ✅ 悬停提示、文档高亮、折叠范围、语义高亮、文档链接
- ✅ 代码镜头、选择范围、参数名内联提示（Inlay Hints）、调试内联变量值（Inline Values）
- ✅ Debug Adapter（`Old8Lang.App --dap` 与 VS Code `debuggers` 贡献点，支持行/条件/函数/命中次数断点、logpoint、跨文件与模块断点、caught/uncaught 异常断点、按行单步、调用栈、Locals/Globals/Memory & Runtime 作用域、只读表达式求值与闭包变量展示；支持 `mode: "interpreter"` 的解释模式调试；支持 `disassemble`、无源码 `source` 拉取、`pathMappings` 与 TCP `--listen` + `authToken` 远程附加）
- ✅ 性能与内存分析面板：命令 `Old8Lang: 性能与内存分析当前文件` 以当前模式运行 `--perf --perf-output <json>`，在 Webview 中展示执行统计、托管堆 SVG 趋势、函数耗时/分配 Top 10（点击跳转源码定义）与对象池复用率；解释模式用 `--perf-detailed` 获得函数级数据，VM 模式自动并入 `VMProfiler` 统计，IL 模式则通过 `IlFunctionProfiler` 同样给出函数级耗时与分配排行
- ✅ 任务支持、命令与配置校验、VSIX 打包、无头 Client↔Server / DAP / Grammar 端到端测试（`npm test`）

##### 后续演进方向

- ⏳ 扩展更多调试模式支持（IL 模式源码级单步调试）

#### 贡献指南

##### 添加新的 LSP 功能

1. 在 `Old8Lang.LanguageServer/Handlers/` 创建新的 Handler
2. 实现对应的 LSP 接口（如 `ICodeActionHandler`）
3. 在 `Program.cs` 中注册 Handler
4. 更新文档

##### 改进语法高亮

编辑 `vscode-old8lang/syntaxes/old8lang.tmLanguage.json`

##### 添加代码片段

在 `vscode-old8lang/snippets/` 目录创建片段文件，并在 `package.json` 中注册。

#### DSL 插件支持

`dsl <id> """…"""` 的正文可以显示错误、补全、悬停说明和高亮，前提是插件[提供了编辑器功能](./ADVANCED_TOPICS.md#编辑器功能)。桌面 IDE 与 VS Code 行为相同。

**插件只在信任的项目中运行。** 插件是项目指定的 DLL，拥有当前用户的全部权限；它在独立进程中运行，崩溃不影响编辑器，但这不是安全沙箱。

| 编辑器 | 如何信任 |
|---|---|
| VS Code | 使用工作区信任，授予后立即生效 |
| 桌面 IDE | 首次打开配置了插件的项目时询问，默认不信任；之后用命令“更改项目信任（DSL 插件）”修改。结果保存在用户配置目录的 `trusted-projects.json` |

没有功能时按下表检查：

| 现象 | 原因 |
|---|---|
| `o8package.json` 中包名处报错 | 包没有还原、`References` 没有声明版本、入口程序集不存在，或插件加载失败 |
| 标识处提示“没有配置 DSL 插件” | 项目没有 `old8lang.plugins`，或文件不在项目内 |
| 标识处提示“没有插件提供” | 标识写错，或对应的插件没有配置 |
| 没有任何提示 | 项目未信任，或插件没有提供编辑器功能 |
| 弹出“已停用” | 插件连续失败 3 次；更新插件包或修改配置后重新启用 |

更新插件包或修改配置后约 2 秒生效，不需要重启编辑器。引用了其他文件的 DSL，在保存当前文件时重新检查。

#### 故障排查

##### Language Server 无法启动

1. 检查 Language Server 路径配置
2. 确保 Language Server 有执行权限
3. 查看 VSCode 输出面板的 "Old8Lang Language Server" 日志

##### 语法高亮不工作

1. 确认文件扩展名为 `.old8`
2. 尝试重新加载 VSCode 窗口
3. 检查语法定义文件是否正确

##### 补全不工作

1. 检查 Language Server 是否正常运行
2. 查看是否有语法错误阻止解析
3. 启用 trace 日志查看 LSP 通信

---

## Old8Lang.Ide 桌面编辑器

基于 Avalonia + AvaloniaEdit 的本地桌面 IDE，入口为 `apps/Old8Lang.Ide`：

```bash
dotnet run --project apps/Old8Lang.Ide
```

构建 IDE 项目时会同时构建 `Old8Lang.LanguageServer` 与 `Old8Lang.Tooling.Worker`（仅构建依赖，不加入 IDE 程序集引用）；仓库内工具解析按构建时间选择最新的 Debug/Release 产物。

### 能力

- **实时诊断**：错误显示红色波浪线，警告为黄色，提示为蓝色。悬停查看原因，点击「查看修复操作」或按 `Cmd+.` / `Ctrl+.`。只有存在相应修复时才能应用，编辑后旧诊断失效。补全列表显示每项种类图标、标签与类型/来源，分组名称和无障碍名称包含文档/说明，悬停显示完整文档。
- **运行定位**：运行文件或检查语法失败时，带位置的错误会出现在「问题」面板，选中即可跳转。编辑对应文件、重新运行或清空输出会移除旧运行错误。编辑器自动给文件执行进程设置 `OLD8_EDITOR_DIAGNOSTICS=1`，CLI 在标准错误流额外输出 `[Old8Lang] 绝对路径(行:列): 消息`，行列均从 1 开始。缺少文件名时采用入口文件，无法确定行号时只保留原始输出。

- **文件分流**：只有 `.old8` 进入 Language Server；JSON、`.env` / `.old8env` 和普通文本在本地处理，不发送 LSP 文档请求。
- **补全与悬浮**：`.old8` 由 LSP 提供前缀/成员补全、`textEdit` 替换与悬浮说明，自动触发约 70 ms（60–100 ms 区间）、悬浮约 350 ms 且可取消；补全窗口打开时继续响应输入与退格并在同一窗口刷新候选、保留仍合法的选择，接受前核对文档版本与完整编辑范围（仅前缀可证明延长时可映射旧范围，带附加编辑的过期候选要求重新请求）；兼容数组与返回 `isIncomplete` 的 CompletionList，自动模式仅隐藏 Snippet 种类并保留带占位符的函数候选，收到不完整结果后下一次窗口内刷新使用 triggerKind=3；补全请求区分取消、无结果、语言服务未就绪与失败：取消静默，自动无结果关闭窗口，手动模式给出简短原因提示且不打印源码；补全弹窗打开时 Enter 直接接受当前高亮候选（默认首项），方向键/翻页键切换高亮，Tab 同样接受当前高亮候选项；无候选时 Enter 关闭补全并正常换行；手工补全合并本地片段与 LSP 片段时同名片段去重，片段占位编辑期间自动补全不抢 Tab 键；在具名 `func` 声明的返回类型箭头（含多行参数列表与泛型函数头）、非 import（含 lazy/dynamic 修饰符与多行命名导入）语句中的 `as` 类型转换位置、`is`/`isnot`/`is not` 否定类型检查位置、`func` 参数列表冒号后以及变量/字段声明的单行冒号后等类型注解位置，补全只保留类型关键字与类/接口/枚举等类型符号，不混入局部变量、全局函数或片段；lambda 表达式体箭头（如 `(x) -> `）与 import 的别名 `as` 位置仍提供常规补全，不据此过滤；光标位于字符串、行注释、块注释或三引号原始字符串内部时同样不进入类型、导入或声明名位置过滤（单行与多行字典字面量 `{ key: ... }` 的冒号仍保持原有完整补全，不会被声明尾正则误判为类型位置）；在独立的 `import` / `import ... from` 尾部，以及其后已输入的模块路径/包名/标准库名前缀（如 `import "./li`、`import Ma`、`from "./li`，可带未闭合或已闭合引号）处，补全只列出当前工程根下索引的其它 `.old8` 文件的模块路径、已安装包的包名及标准库模块名（均为 Module 类，不混入全局变量或关键字；InsertText 为带双引号的模块字面量）；有输入前缀时按前缀过滤（工程路径前缀可省略开头的 `./`、`../` 等相对目录段或仅用文件名开头，如 `import li` 可命中 `./library.old8`，`../lib/library.old8` 也可按 `li`/`library` 命中；引号前缀中的 `\"`、`\\` 等转义按字符串字面量解码后匹配），并以 TextEdit 替换从引号或前缀起点到模块说明符末尾的整段（包含光标后的原路径后缀与已闭合引号，NewText 为带转义双引号的模块字面量），无工作区索引时无候选；在 func/class/interface/enum/record/struct/mixin/extension 等声明关键字后等待新名称且光标后无声明文本时补全保持安静（不限缩进），已有声明内部仍按原上下文提供；对显式类型变量初始化 `name: Type <- `、当前行 `return` 表达式与函数/方法/构造调用实参位置（含静态与 `?.` 可选访问及命名实参），类型匹配（联合类型任一分支或可选类型基础类型命中均算匹配）的变量/属性/常量/类/函数/方法候选整体先于不匹配候选并再前移 5 档，不匹配与未知动态候选仍保留，其它上下文不改变既有优先级；模块别名接收者后的成员补全只返回该模块解析出的导出项（函数/变量/类型等），不回退全局项；标准库模块别名或普通 import 的隐式模块名（如 `import "Net"` 后的 `Net.`）按标准库注册表的类型导出枚举公开静态方法/属性/字段（保留原名，如 Math.Sqrt）或普通类型名，未知模块不给候选；标准库导出的普通类实例（如 `app <- Net.WebApiServer()` 后的 `app.`）按公开反射元数据补全实例方法/属性/字段并参与表达式类型推断，Gui 视图/状态方法返回具体类型后支持 `Gui.Text(...).FontSize`、`Gui.VStack(...).Spacing`、`Gui.State(0)` 变量的成员补全；基础类型（`int`/`double`/`string`/`bool`/`char`/`dict`/`tuple`）从运行时实例方法注册表补全成员，未注解参数与动态变量提供 `LangValueType` 通用方法，未声明接收者、无法解析的显式联合类型与全私有类保持空候选；独立成句或表达式中间的未完成成员访问（`app.`、`app.Ge`、`a. + b`）恢复当前作用域与接收者成员；联合类型（如 `pet: Dog | Cat`）接收者的成员补全只列各分支公共成员（名称、种类和实例/静态性一致，方法还比较参数数量/类型，字段/属性/常量比较类型），单分支独有或同名但种类/签名冲突的成员不出现，任一分支无法解析时不编造候选；片段接受后若光标位于非空占位内会立即选中该占位文本（直接输入即替换默认内容），Tab 依次选中可编辑占位符，Shift+Tab 回退，越过最后占位回到 `$0` 或片段末尾并结束会话，Esc/切换文档/范围失效或光标移出所有占位与 `$0` 时结束占位编辑；带附加编辑的片段合并插入后按主编辑在合并文本中的实际起点建立占位会话；同名候选仅在标签、种类、签名详情、排序来源和实际编辑完全一致时去重并保留信息更全项，不同签名、来源或自动导入编辑不合并；设置中可开启“按会话偏好排序补全”（默认关闭），其旁“清除”按钮可显式清空本会话记录且不关闭开关：仅在同分候选之间按本窗口会话内接受记录微调客户端优先级，最多保留 100 个键，关闭、清除或切换工作区即清空，不写文件也不上传；已有更早语法错误且无法解析的 `.old8` 优先在内存中尝试有限修复（当前行未闭合括号、悬空成员点号、独立标识符行、半截表达式以及缺失闭花括号，最多两次额外尝试，临时 AST 不写回缓存）；仍失败时按最近一次成功解析快照做已校验绑定保留与偏移映射，删除/移动/遮蔽变化及映射不明项一律丢弃；无可用快照时只从当前 Token 提取可证明位于当前块且可见的局部声明与形参（花括号平衡时返回安全局部项，不返回关键词、内置项或自动导入）；未闭合编辑块恢复当前作用域、参数与成员；项目 JSON 按所在对象层级补全字段，环境文件只在表单中给出可用键名。
- **签名帮助**：输入 `(`、`,` 或 `)` 后独立请求当前签名，不阻塞悬浮请求；签名栏可见时，光标移动会在短延迟后刷新，退格/删除也会刷新，非调用位置返回空即关闭；按文档版本、标签页和请求代次丢弃过期结果，切换文档时清空，当前签名栏按活动参数标签高亮参数并显示从 1 开始的参数序号，标签不匹配时保留完整签名文本；签名栏以固定高度覆盖在编辑器内、不参与编辑器布局测量，按光标位置在底部/顶部之间翻转避让补全，出现/消失或内容变长时不挤动编辑器与滚动条，长签名可横向滚动并用工具提示查看完整文本，窄窗口下裁剪显示并保留无障碍文本，内联参数提示开关只影响编辑器内联提示，不关闭签名栏；折叠边栏保持常驻固定宽度，折叠区为空或切换文档时不再安装/卸载边栏导致代码左右跳动。
- **文本右键菜单**：右击选区内保留原选区方向与活动端，右击选区外重新定位光标并清除旧选区；基础组提供原生撤销、重做、剪切、复制、粘贴、删除、全选，`.old8` 源码追加补全、行注释与格式化命令，复用注册表的快捷键、可用性与禁用原因。右击标识符时优先提供转到定义、查找引用、重命名与快速文档，语义操作使用右击位置而非选区活动端，重命名沿用跨文件预览与取消不写入流程；文档变化后旧菜单目标会被拒绝。有选区时可从右键菜单在解释会话运行选区，已存在的 `.old8` 文件可明确运行或调试该文件，入口固定不随项目主入口改变，运行中的禁用状态复用命令注册表。`.old8` 的“代码操作”子菜单异步分组加载快速修复/重构/文件操作，加载不阻挡基础菜单（首帧先显示菜单占位项，语言服务请求在后台调度），关闭或重开菜单后旧响应不会替换新菜单，应用前再次核对文档版本与选区。只读文档可复制与全选，其余修改命令禁用；JSON 与普通文本不展示源码命令。键盘菜单键或 Shift+F10 在编辑器焦点下按当前光标/选区构建同一菜单，首次打开也填充最新项；编辑器菜单与边栏断点/测试菜单互斥，右击边栏仅打开边栏菜单。
- **断点**：左侧最前方断点/测试栏按当前主题资源绘制并适配高对比描边，点击或 F9 切换，空心=待验证、实心=已绑定、警告=适配器拒绝；空白热区悬停显示预览不入库，左键只切换一次，右键只打开断点菜单（不切换、不触发编辑器菜单），测试列独立保留测试菜单。边栏与列表单行右键可添加/移除、启用/禁用、查看全部，列表右键“编辑断点…”可修改条件表达式、命中次数与日志消息（按当前调试会话能力位逐项开放，未确认/不支持时字段禁用并说明原因；留空清除该配置；非法命中条件阻止保存并显示反馈；取消不改值），列表支持全部启用、全部禁用、确认后删除全部与双击定位，工作区改名会迁移断点路径并清除旧验证状态；插行会跟踪行号；会话关闭/重启恢复本地断点并清除过期验证。IL 模式可预设断点，但 IL 运行不会停在源码断点；工具栏调试与 F5 共用临时后端选择器（VM/解释器/取消），取消不启动且不改变默认 IL 模式。
- **项目运行**：文件树与 `o8package.json` 源码行旁可运行顶层 `scripts`，工具栏可重跑上次脚本；工作目录固定为项目根并调用 `old8lang run <script>`。环境内脚本只读查看与编辑，当前 CLI 不合并执行。
- **配置与环境表单**：`o8package.json` 与 `.env` / `.old8env` 可在「源码 / 表单」间切换；表单修改写入同一缓冲区（单次撤销），无效 JSON、重复键或外部修改时暂停写入/保存，保存使用保留 BOM、权限与换行的原子替换。环境值默认遮盖，切页、失焦或保存后恢复遮盖。
- **工作区索引状态**：状态栏服务区显示已索引文件数量与未完成/错误状态，工具提示与「设置 → 语言服务与诊断」展示明细；提供「继续索引（追加预算）」与「重建索引」按钮，并注册同名命令。
- **测试树与运行记录**：底部「测试」面板静态发现项目 `test` 脚本用例（套件/用例/位置），提供刷新、运行全部、运行所选、重跑失败、调试所选（DAP 单例，解释后端）与事件回传状态；选中用例跳转源码，运行后按事件更新状态并记录运行历史，动态注册显示为运行时发现。
- **解释会话**：底部「解释会话」面板使用选区优先、光标处完整语句提取与残缺提示，按项目/环境/工具复用持久解释进程；输出与历史可查看，错误自动跳转源码位置；提供运行选区/当前语句、取消当前执行（协作式取消并保留会话与绑定）、重置会话、停止会话命令，切换项目/环境/工具或关闭项目时回收进程（标准输入取自输出控制台的 stdin 输入框）。
- **精简壳层与统一设置中心**：顶部工具栏收拢为左（工作区/项目名）/ 中（三段式胶囊 Run Widget + 轻量活动指示）/ 右（统一搜索、设置齿轮与面板开关），消除 Jump Bar 与状态栏的重复信息；按 `Cmd+,` / `Ctrl+,` 打开统一设置中心（6 分类 + 实时搜索 + 即时生效），全局偏好（外观、Islands 岛屿布局、编辑器字体/字号/Tab 宽度/换行/空白符/保存格式化、代码阅读与提示、双 Shift 窗口、快捷键预设、默认运行/调试参数、LSP 跟踪）与项目会话（`.old8ide/session.json`）彻底分层持久化（支持 `OLD8LANG_IDE_SETTINGS_PATH` 覆盖路径，数据根可用 `OLD8LANG_IDE_DATA_ROOT` 隔离）。
- **阅读与导航**：显式跳转记录位置历史，支持后退/前进/回到最后编辑位置/最近位置与多定义选择，跳转返回恢复原选区和视口；接通参数名与引用内联提示、同符号高亮、扩展/缩小选区、折叠、文档链接与语义令牌，按文档版本与服务代次丢弃过期响应，可分别关闭。调用层次标作“调用者 / 被调用者”，类型层次支持父类型/子类型，递归回边可定位。
- **操作框与安全编辑**：上下文动作按“修复当前问题 / 重构选区 / 文件操作”分组，解析服务端禁用原因，无可用动作时区分服务未启动、检查中与无适用修改；确认前复核文档身份、版本与选区，旧结果不写入。格式化在等待后校验目标标签与版本，保存时格式化失败保留缓冲并提示；保存全部与单次撤销行为一致。
- **项目检查**：底部提供“检查当前项目”“取消项目检查”与进度/部分结果状态，按项目根推送模式、规则与配置代次；问题面板可按来源/项目过滤，未打开文件的问题按 URI 去重并在文件删除、清单/依赖变更、切换配置后清理。
- **测试行标与调试内联值**：测试行标与断点分栏，菜单提供运行、调试与上次结果，与测试树/重跑失败共用同一 CaseId；暂停时先跳转当前帧源码与暂停行，再按当前帧和暂停代次拉取只读作用域/变量与内联变量值，继续、终止或切帧后清除过期值；内联值按普通行内文本绘制，不撑高行高或改变暂停态下的断点/行号命中坐标，运行值与静态提示使用不同标签；解释器未加载字节码导致反汇编请求失败时不阻断栈帧跳转、变量树与内联值加载。
- **签名影响与受限参数改名**：命令“查看签名影响”只读列出声明的直接调用、无法确认与不可写项并计数，按文件分组展示差异，条目可导航、可重新计算；存在不确定/不可写项或非导出/有逃逸时禁用应用并显示原因。无逃逸、非导出的参数改名预览支持开放文档与磁盘文件的版本化整组写入，任一目标文件在预览后变化则整组作废并指出冲突文件。
- **设置新增项**：代码阅读与提示卡片提供参数提示、推断类型提示、引用 CodeLens、文档符号高亮、折叠、文档链接、语义令牌与诊断级别开关。

### 快捷键

「设置 → 导航与快捷键 → 快捷键预设」提供 **VS Code**（默认）与 **VS**（Visual Studio 2022 General）两套预设：切换前列出将改变用途、新增或移除的键，应用后立即生效并持久化到用户级 `settings.json` 的 `navigation.shortcutPreset`。JSON 写入 `"vscode"` / `"vs"`；旧版 `"old8Lang"` / `"old8"` / `"default"` / `"legacy"` 迁移读作 VS Code，`"visualStudio"` / `"vs2022"` / `"Visual Studio 2022"` 读作 VS；缺失、未知字符串或越界值安全回退 VS Code（不把整份设置判为损坏）。两套预设共用 `Old8Lang.Ide.Core/Ui` 的统一绑定表、分发器与命令注册表，设置页、命令面板、原生菜单、工具栏与悬停提示都由同一绑定表派生。官方来源与逐项映射调研见 [键位预设调研](../archive/2026-12-19-统一键位预设为VSCode与VS/research.md)。

**VS Code 预设（默认）**

| 按键（macOS / Windows / Linux） | 功能 |
|---|---|
| `Cmd+Shift+N` / `Ctrl+Shift+N` | 新建项目向导（IDE 扩展映射） |
| `Cmd+O` / `Ctrl+O` | 打开文件 |
| `Cmd+K, Cmd+O` / `Ctrl+K, Ctrl+O` | 打开项目文件夹 |
| `Cmd+S` / `Ctrl+S`、`Cmd+Shift+S` / `Ctrl+Shift+S` | 保存当前文件 / 另存为 |
| `Cmd+Alt+S`；Windows/Linux `Ctrl+K, S`（第二键无修饰） | 全部保存 |
| macOS `Cmd+W` / Windows `Ctrl+F4` / Linux `Ctrl+W` | 关闭当前标签页 |
| `Cmd+,` / `Ctrl+,` | 打开 / 关闭统一设置中心 |
| `Cmd+P` / `Ctrl+P` | 统一搜索（文件 / 符号 / 命令） |
| `Cmd+Shift+P` / `Ctrl+Shift+P` | 命令面板 |
| `Cmd+Shift+F` / `Ctrl+Shift+F` | 项目文本搜索 |
| `Cmd+Shift+M` / `Ctrl+Shift+M` | 显示问题面板 |
| macOS `Cmd+Shift+U` / Windows `Ctrl+Shift+U` / Linux `Ctrl+K, Ctrl+H` | 显示输出面板 |
| `Cmd+B` / `Ctrl+B` | 切换左侧栏 |
| `Cmd+Shift+E` / `Ctrl+Shift+E`、`Cmd+Shift+O` / `Ctrl+Shift+O`、`Cmd+Shift+D` / `Ctrl+Shift+D` | 左侧导航：文件 / 大纲（IDE 扩展映射）/ 调试 |
| `Cmd+J` / `Ctrl+J` | 切换底部面板 |
| `Cmd+Alt+0` / `Ctrl+Alt+0` | 切换右侧检查器（IDE 扩展） |
| `Cmd+.` / `Ctrl+.` | 显示当前位置上下文动作 / 快速修复 |
| `Ctrl+Space`（三平台均为物理 Ctrl） | 手动触发补全（含片段） |
| `Alt+Shift+F`；Linux `Ctrl+Shift+I` | 格式化文档 |
| `Cmd+/` / `Ctrl+/` | 切换当前行注释 |
| `Cmd+K, Cmd+C` / `Ctrl+K, Ctrl+C`、`Cmd+K, Cmd+U` / `Ctrl+K, Ctrl+U` | 注释 / 取消注释选中行 |
| `Cmd+F` / `Ctrl+F`、macOS `Cmd+Alt+F` / Windows/Linux `Ctrl+H` | 当前文档查找 / 替换 |
| `Ctrl+G`（三平台均为物理 Ctrl） | 转到行 |
| `F12` / `Shift+F12` / `F2` | 转到定义 / 查找引用 / 重命名符号 |
| macOS `Cmd+Ctrl+Shift+Right` / Windows/Linux `Alt+Shift+Right`、macOS `Cmd+Ctrl+Shift+Left` / Windows/Linux `Alt+Shift+Left` | 扩展 / 缩小选区 |
| macOS `Ctrl+-` / Windows `Alt+Left` / Linux `Ctrl+Alt+-`、macOS `Ctrl+Shift+-` / Windows `Alt+Right` / Linux `Ctrl+Shift+-` | 导航后退 / 前进 |
| `Ctrl+F5`（三平台） | 运行当前目标（不启动调试） |
| `Cmd+Shift+B` / `Ctrl+Shift+B` | 纯构建 |
| `F5` / `Shift+F5` | 启动或继续调试 / 停止调试（无调试会话时给出原因） |
| `F9`、`F6`、`F10` / `F11` / `Shift+F11` | 切换当前行断点、暂停、单步跳过 / 步入 / 步出 |
| `F8` / `Shift+F8` | 下一条 / 上一条可定位诊断（首末回绕并给出边界提示） |

**VS 预设（Visual Studio 2022 General，三平台统一物理 Ctrl）**

| 按键 | 功能 |
|---|---|
| `Ctrl+Shift+N` / `Ctrl+O` / `Ctrl+Shift+O` | 新建项目 / 打开文件 / 打开项目文件夹（官方 Open Project 映射） |
| `Ctrl+S` / `Ctrl+Shift+S` | 保存当前文件 / 全部保存（不回退成保存当前文档） |
| `Ctrl+F4` | 关闭当前标签页 |
| `Ctrl+,` | 打开 / 关闭统一设置中心（IDE 扩展） |
| `Ctrl+T` / `Ctrl+Shift+F` | 统一搜索（Go To All）/ 项目文本搜索 |
| `Ctrl+Shift+P` | 命令面板（IDE 扩展） |
| `Ctrl+\, Ctrl+E` | 显示问题面板（Error List） |
| `Ctrl+Alt+O` | 显示输出面板 |
| `Ctrl+0` / `Ctrl+1`~`Ctrl+4` / `Ctrl+Shift+Y` / `Ctrl+Alt+0` | 切换左侧栏 / 文件、大纲、搜索、调试导航 / 底部区域 / 右侧检查器（均为 IDE 扩展） |
| `Ctrl+.` | 显示当前位置上下文动作 / 快速修复（Show Smart Tag / Quick Actions） |
| `Ctrl+Space` | 手动触发补全（含片段） |
| `Ctrl+K, Ctrl+C` / `Ctrl+K, Ctrl+U` | 注释 / 取消注释选中行 |
| `Ctrl+K, Ctrl+D` | 格式化当前文档 |
| `Ctrl+/` | 切换当前行注释（VS 2022 17.11+ / `Ctrl+K, Ctrl+/` 取主键） |
| `Ctrl+F` / `Ctrl+H` / `Ctrl+G` | 当前文档查找 / 替换 / 转到行 |
| `F12` / `Shift+F12` / `Ctrl+R, Ctrl+R` | 转到定义 / 查找引用 / 重命名符号（Refactor.Rename） |
| `Alt+Shift+=` / `Alt+Shift+-` | 扩展 / 缩小选区 |
| `Ctrl+-` / `Ctrl+Shift+-` | 导航后退 / 前进 |
| `Ctrl+Shift+B` / `Ctrl+F5` | 纯构建 / 运行当前目标（不启动调试） |
| `F5` / `Shift+F5` | 启动或继续调试 / 停止调试 |
| `F9`、`F10` / `F11` / `Shift+F11` | 切换当前行断点、单步跳过 / 步入 / 步出 |
| `F8` / `Shift+F8` | 下一条 / 上一条可定位诊断（首末回绕并给出边界提示） |

补充约定：

- 界面统一按 `Cmd / Ctrl / Alt / Shift` 顺序显示修饰键（macOS 的 `Alt` 即 Option）。VS Code 预设遵循官方默认：macOS 用 `Cmd`（Meta），Windows/Linux 用 `Ctrl`，并保留官方在 macOS 上明确使用物理 Control 的组合（`Ctrl+Space`、`Ctrl+G`、`Ctrl+-`、`Ctrl+Shift+-`、`Cmd+Ctrl+Shift+方向键`）及各平台差异（格式化、显示输出、替换、关闭标签、全部保存等）；VS 预设按 Visual Studio 2022 General 全部使用物理 `Ctrl`，不再保留 macOS `Cmd` 别名。
- 与旧预设的取舍：上下文动作统一改为 `Cmd+.` / `Ctrl+.`（VS Code Quick Fix 与 VS Show Smart Tag），不再绑定 `Option/Alt+Enter`；运行不再使用旧 `Ctrl+R`，改为官方 `Ctrl+F5`（无调试运行），调试停止为 `Shift+F5`；`RunStop` 在两套预设均未绑定，仍可从菜单或命令面板执行。VS 预设 `Ctrl+Shift+S` 固定为全部保存，另存为由菜单或命令面板调用（无默认快捷键）。VS Code 的 `Cmd/Ctrl+P` 与 VS 的 `Ctrl+T` 都映射统一搜索；双 Shift 统一搜索保留为独立开关与别名。
- IDE 特有扩展（官方默认无等价命令）：VS Code 的 `Cmd/Ctrl+Shift+N` 新建项目向导（官方 New Window 位）、`Cmd/Ctrl+Shift+O` 大纲导航（官方 Go to Symbol 位）、`Cmd/Ctrl+Alt+0` 右侧检查器；VS 的 `Ctrl+,` 设置、`Ctrl+Shift+P` 命令面板、`Ctrl+0`/`Ctrl+1`~`Ctrl+4` 导航与面板切换、`Ctrl+Shift+Y` 底部区域、`Ctrl+Alt+0` 右侧检查器。双 Shift 继续作为统一搜索的独立开关与提示别名展示。
- 连续按键：VS Code 预设的 `Cmd/Ctrl+K` 前缀（打开文件夹、注释/取消注释）与 VS 预设的 `Ctrl+K` / `Ctrl+\` 前缀（注释/取消注释/格式化、显示问题）按键命中后在状态栏显示候选与超时提示，默认 2 秒超时；步骤按键按各自的完整修饰键精确匹配（VS Code Windows/Linux 的 `Ctrl+K, S` 第二键不带修饰键，其余序列步骤含修饰键）；Esc 取消；失焦、切换文档、打开浮层/补全、输入法开始、输入法组合或切换预设时清空；错误第二键给出提示后按普通单键重新分发一次，普通字符交回控件且不回放前缀。
- 焦点策略：弹窗与补全优先；搜索框、终端输入、表单不执行源码操作；编辑器作用域操作（格式化、注释、查找/替换、转到行、定义/引用/重命名、扩展/缩小选区、导航历史、补全、断点）仅在编辑器获得焦点时生效；`Ctrl+Space` 仅在编辑器焦点触发，输入法占用时不强抢。macOS 由原生菜单接管全局单步组合并从窗口分发排除（菜单入口同样可点击，系统截获功能键时可用 Fn 或菜单），编辑器作用域与连续按键仍由窗口分发；Windows/Linux 全部由窗口统一分发。macOS 菜单只修改已挂载根菜单的条目，不替换根 `NativeMenu`。
- macOS 原生菜单的全局单步组合由 AppKit 在应用级拦截：设置/搜索/新建项目浮层或补全打开时，这些组合仍可能触发菜单命令；由窗口分发的编辑器作用域与连续按键则严格遵循焦点策略。
- 设置页「导航与快捷键」支持按动作名或按键反查，显示作用域、平台别名与当前禁用原因；未绑定命令仍会列出并可在命令面板执行；命令面板同样支持按按键查找（如 `Ctrl+P` / `Ctrl+T`、`Ctrl+K` 前缀与 VS `Ctrl+R` 序列）。`ShortcutBindingTable.Validate()` 对两套预设 × 三平台检查重复绑定、单键与序列前缀冲突；运行期提示查询 `IdeCommandRegistry.GetShortcutHint` 统一委托绑定表。
- 全量命令与提示由 `Old8Lang.Ide.Core/Ui/ShortcutBindingTable.cs`（绑定表）、`ShortcutDispatcher.cs`（分发与连续按键）、`IdeCommandRegistry.cs`（命令与可用性）维护；核心规则由 `tests/Old8Lang.Tests.Integration/IdeShortcutBindingTests.cs`、`IdeShortcutEditingSupportTests.cs`、`IdeShortcutViewModelTests.cs` 覆盖；官方键位来源与映射表见上述调研文档。

### 限制

- 解释模式只保证 `main` 内可探测语句命中；类方法与原生函数不承诺命中。IL 仅支持运行与错误定位，不支持源码断点。
- 通用 `.env` 文件仅提供编辑，不会自动注入运行进程；加载范围以[环境配置指南](ENVIRONMENT_GUIDE.md#环境变量加载优先级)为准。
- 多行值、引号无法无损解析的环境行不会被表单改写，需切到源码编辑。
- 桌面 UI 交互未纳入无图形环境下的自动化测试；核心规则由 `tests/Old8Lang.Tests.Integration/IdeEnhancementTests.cs` 与 `IdeShortcut*Tests.cs` 覆盖。macOS 原生菜单按键接管、功能键占用、输入法选词与跨平台实机交互仍需按 `changes/2026-12-14-IDE快捷键方案/test.md` 在 Windows、macOS、Linux 上复核。

---

## 调试器

Old8Lang 调试器是一个功能强大的调试工具，支持断点、变量监视、单步执行和调用栈分析等调试功能。

### 主要功能

#### 1. 断点管理
- **行断点**: 在指定文件的指定行设置断点
- **函数断点**: 在函数入口处设置断点
- **条件断点**: 满足特定条件时才触发的断点

#### 2. 变量监视
- 实时监视变量值的变化
- 支持复杂表达式监视
- 自动更新变量状态

#### 3. 执行控制
- **继续执行**: 继续运行程序直到下一个断点
- **单步进入**: 逐行执行，遇到函数时进入函数内部
- **单步跳过**: 逐行执行，遇到函数时跳过函数调用
- **单步跳出**: 执行完当前函数并返回到调用者

#### 4. 调用栈分析
- 显示完整的函数调用链
- 查看每个栈帧的局部变量
- 跟踪程序的执行流程

#### 5. DAP 变量作用域与表达式求值（虚拟机 / 解释模式）

`scopes` 请求返回三个作用域：

| 作用域 | 内容 | 说明 |
|--------|------|------|
| `Locals` | 当前帧参数、局部变量与**闭包捕获变量** | 闭包变量来自 `ClosureEnvironment.SnapshotToDictionary()` |
| `Globals` | 全局变量 | 跳过类/函数元数据 |
| `Memory & Runtime` | 托管堆、累计分配、GC 堆、工作集、GC 次数/暂停占比；启用 `--profile` 时附函数级分配 Top 5（`alloc:<函数名>`） | `expensive=true`，按需展开 |

`evaluate`、条件断点与变量监视共用同一套**只读**表达式求值器，支持：

- 括号、运算符优先级与结合性；短路 `&&`/`||`、`??`、三元 `?:`
- 算术/比较/取模/幂，`is`/`is not`、`in`、`as`
- 索引（含负索引）、切片 `arr[1:3]`、成员访问、只读实例方法（字符串/列表/字典）
- 内置函数白名单：`Len`/`Count`、`Abs`、`Sqrt`、`Floor`、`Ceil`、`Round`、`Pow`、`Min`、`Max`、`ToString`/`Str`、`ToInt`、`ToDouble`
- 字符串插值 `$"x={x}"`

命名参数、用户函数调用与任何有副作用的操作会被拒绝，求值不会改变程序状态。

断点与远程调试补充：

- `setBreakpoints` 支持 `condition`、`hitCondition`（`5`、`%3`、`>=2` 等）与 `logMessage`（`{expr}` 占位符；logpoint 只输出不暂停）
- `setExceptionBreakpoints` 支持 `caught` / `uncaught` 过滤器，暂停后可用 `exceptionInfo` 查看异常值与描述
- 栈帧带 `instructionPointerReference`（`函数名@指令偏移`），`disassemble` 据此返回反汇编及源码位置；模块文件可用 `source` 请求按 `sourceReference` 拉取内容
- TCP 远程：服务端 `--dap --listen [host:]port --auth-token 令牌`，客户端在 `launch`/`attach` 中回传 `authToken` 并可用 `pathMappings` 做 `localRoot`↔`remoteRoot` 映射；绑定非回环地址时缺少令牌会被拒绝

#### 6. 解释模式调试（`mode: "interpreter"`）

`launch` 参数增加 `"mode": "vm" | "interpreter"`（默认 `vm`）。解释模式下不编译字节码：

- 变量来自 `VariateManager.GetVisibleVariables()`（`Locals`）与 `GetGlobalVariablesSnapshot()`（`Globals`），当前作用域优先；
- `evaluate`、条件断点、logpoint 使用 `LangValueDebugVariableProvider`，与 VM 模式共用同一套只读求值器；
- 断点、单步（进入/跳过/跳出）、暂停、函数断点由 `IDebugExecutionHook` 在语句与函数调用前后判定，命中时用同一套 `stopped`/`resume` 门闩阻塞执行线程；
- `Memory & Runtime` 的 `Execution mode` 显示 `interpreter`，启用详细监控时附函数级分配 Top 5。

- 每个栈帧保存自己的 `VariateManager`，`Locals` 与 `evaluate` 按 `frameId` 取对应帧的作用域；
- 模块与闭包函数通过解释器级 `DebugHook` 也能命中（`ILangInterpreter.DebugHook` 作为 `VariateManager.DebugHook` 的后备）。

局限：解释模式调试以 `main` 为入口，不提供模块级调用栈；类方法与原生函数不在探针范围内；异常断点只支持 `uncaught`（`caught` 返回 `verified: false`）。

#### 7. IL 模式的源码位置与反汇编

IL 模式由 Roslyn 编译并输出 Portable PDB，同时保留语句级运行时位置标记：

- 转译器在每条语句前生成 `IlExecutionLocationTracker.Mark(file, line, column)` 调用，并通过 `#line` 指令与 PDB 序列点把源码位置回填到 `IlDebugMap`；
- `Compiler.Compile` 的包装委托在捕获未处理异常时读取该标记，`Old8Exception.Position` 因而能指向精确的 `.old8` 行列号；
- `-il --disasm` 打印 `IlDisassembler` 结果：按 `IlDebugMap` 在指令间穿插 `.old8` 源码行，并通过 `Module.Resolve*` 还原方法、字段、类型与字符串；
- `-il --dump-csharp` / `--emit-csharp <路径>` 输出实际编译的 C# 14 源码，是排查转译问题的第一手诊断材料；
- 位置保存在 `[ThreadStatic]` 字段中，每条语句只做一次结构体赋值，不产生堆分配；异步状态机跨线程时位置可能短暂过期，仅影响异常定位精度；
- 可通过 `IlCompilerOptions.DebugLocationsEnabled = false` 关闭位置标记（例如对比生成代码体积）。

### 命令参考

#### 启动调试

```bash
# 启动调试会话
old8lang debug-start <文件路径>

# 示例
old8lang debug-start tests/TestFiles/Manual/Debugger/test_breakpoints.old8
```

#### 断点管理

```bash
# 添加行断点
old8lang debug-bp add <文件路径> <行号> [条件]

# 添加函数断点
old8lang debug-bp func <函数名>

# 列出所有断点
old8lang debug-bp list

# 移除断点
old8lang debug-bp remove <断点ID>

# 清除所有断点
old8lang debug-bp clear

# 示例
old8lang debug-bp add test.old8 10
old8lang debug-bp add test.old8 15 "x > 5"
old8lang debug-bp func main
old8lang debug-bp list
old8lang debug-bp remove 1
```

#### 调试控制

```bash
# 继续执行
old8lang debug continue

# 单步执行
old8lang debug step        # 单步进入
old8lang debug stepinto    # 单步进入（同上）
old8lang debug stepover    # 单步跳过
old8lang debug stepout     # 单步跳出

# 暂停执行
old8lang debug pause

# 停止调试
old8lang debug stop

# 显示调用栈
old8lang debug stack

# 显示当前变量
old8lang debug vars
```

### 使用示例

#### 基础调试流程

1. **启动调试会话**:
   ```bash
   old8lang debug-start example.old8
   ```

2. **设置断点**:
   ```bash
   old8lang debug-bp add example.old8 10
   old8lang debug-bp func calculate
   ```

3. **开始执行**:
   程序会在断点处暂停

4. **检查状态**:
   ```bash
   old8lang debug stack
   old8lang debug vars
   ```

5. **单步执行**:
   ```bash
   old8lang debug step
   ```

6. **继续执行**:
   ```bash
   old8lang debug continue
   ```

#### 条件断点示例

设置只在特定条件下触发的断点：

```bash
old8lang debug-bp add loop.old8 15 "i == 5"
old8lang debug-bp add logic.old8 20 "flag == true"
```

#### 变量监视

虽然当前版本通过 `debug vars` 查看变量，未来的版本将支持：

```bash
# 添加变量监视（计划功能）
old8lang debug-watch add x
old8lang debug-watch add "result * 2"

# 列出监视变量
old8lang debug-watch list
```

### 测试文件

调试器包含以下测试文件：

- `tests/TestFiles/Manual/Debugger/test_breakpoints.old8` - 断点功能测试
- `tests/TestFiles/Manual/Debugger/test_variables.old8` - 变量监视测试
- `tests/TestFiles/Manual/Debugger/test_callstack.old8` - 调用栈测试

#### 运行测试

```bash
# 编译测试
dotnet build

# 运行调试器单元测试
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Diagnostics"

# 测试调试功能
old8lang debug-start tests/TestFiles/Manual/Debugger/test_breakpoints.old8
```

### 架构说明

调试器由以下核心组件组成：

1. **BreakpointManager**: 管理断点的设置、移除和命中检测
2. **VariableWatcher**: 监视变量值的变化
3. **Debugger**: 调试器核心引擎，协调各组件工作
4. **CallStack**: 管理函数调用栈
5. **DebuggableInterpreter**: 支持调试的解释器包装器

### 事件系统

调试器提供丰富的事件通知：

- **StateChanged**: 调试状态变化
- **BreakpointHit**: 断点命中
- **ErrorOccurred**: 运行时错误

这些事件可以用于构建图形化调试界面。

### 注意事项

1. 调试器目前主要支持解释模式；完整 DAP 协议（含 Memory & Runtime 作用域）在虚拟机模式可用
2. 条件断点与变量监视支持完整只读表达式；命名参数与用户函数调用不支持
3. IL 模式的调试支持正在开发中
4. 调试会话会在程序结束或手动停止时自动清理

### 故障排除

#### 常见问题

**Q: 断点不命中？**
A: 确保文件路径正确，行号有效，断点已启用。

**Q: 变量显示不正确？**
A: 检查变量是否在当前作用域内，确保已执行到相关代码。

**Q: 调试器启动失败？**
A: 确保文件存在且有读取权限，检查语法是否正确。

#### 调试技巧

1. 在关键逻辑处设置断点
2. 使用条件断点避免不必要的暂停
3. 结合调用栈分析程序流程
4. 利用单步执行逐步验证逻辑
5. 注意作用域对变量可见性的影响

### 长期调试与监控方向评估

结合当前仓库已落地的工具链能力，对各长期方向的现状与演进结论如下：

| 方向 | 当前落地状态 | 评估结论与后续策略 |
|---|---|---|
| 图形化调试界面 | 已通过 `Old8Lang.App --dap` + `vscode-old8lang` 提供完整 IDE 图形调试（行/条件/函数/命中次数断点、logpoint、异常断点、调用栈、Locals/Globals/Memory 作用域、Inline Values、反汇编与无源码查看） | **以标准 DAP + VS Code 扩展为唯一官方图形前端**，不自建独立桌面 GUI 调试器，避免重复维护；任何支持 DAP 的编辑器（VS Code / Neovim / Zed 等）均可直接复用。 |
| 增强条件表达式 | 已统一实现只读求值器 `DebugExpressionEvaluator`（覆盖短路逻辑、`??`、三元、索引/切片、只读实例方法与内置函数白名单），VM 与解释模式共用 | **维持「严格只读、禁止副作用与用户函数调用」边界**；仅按高频需求增量扩充无副作用内置函数与容器只读方法白名单。 |
| 远程调试 | 已落地 `--dap --listen [host:]port --auth-token <token>`、`pathMappings` 及非回环地址强校验令牌 | 基础能力已完备；生产跨网段调试推荐结合 SSH 端口转发或 TLS 代理，暂无需在 DAP 内自建传输加密层；后续按需补强多并发调试会话隔离。 |
| 内存监控 | 已落地 DAP `Memory & Runtime` 作用域、CLI `--perf`/`--perf-detailed`/`--perf-output`（支持三端函数耗时与分配排行）及 VS Code Webview 托管堆 SVG 趋势与对象池复用率面板 | 短期分析场景已覆盖；后续若面向长运行服务，可评估按需增加定时增量采样（RingBuffer）与两次堆快照差异对比，保持默认零开销。 |
| IL 模式调试 | 已落地 `IlExecutionLocationTracker`、`IlDebugMap`、`-il --disasm`/`--disasm-all`/`--disasm-filter`、`--dump-csharp`/`--emit-csharp`、`IlFunctionProfiler` 与 Roslyn Portable PDB（`-il` 与 `build-dll` 共用） | 推荐复用 `vsdbg`/Rider 等 .NET 原生调试器直接调试生成的 Portable PDB；如需与现行 DAP 无缝统一，可在转译器调试开关下注入 `IDebugExecutionHook` 语句探针（仅调试模式开启，保证默认零性能损耗）。 |

---

## 性能分析工具

Old8Lang Profiler 是一个强大的性能分析工具，用于分析 Old8Lang 代码的执行性能，识别性能瓶颈，并提供优化建议。

### 主要功能

#### 1. 性能数据收集
- **执行时间跟踪**: 测量函数执行时间
- **内存使用监控**: 实时监控托管和非托管内存使用
- **垃圾回收统计**: 跟踪 GC 次数和频率
- **函数调用统计**: 记录函数调用次数和频率
- **自定义指标**: 支持添加自定义性能数据点

#### 2. 性能瓶颈检测
- **高执行时间检测**: 识别执行时间过长的函数
- **高内存使用检测**: 监控内存泄漏和过度分配
- **频繁垃圾回收检测**: 识别 GC 频繁的代码模式
- **函数调用过频检测**: 发现可能需要缓存的热点函数
- **执行时间不稳定检测**: 识别执行时间波动大的函数

#### 3. 性能分析报告
- **文本报告**: 详细的文本格式报告
- **JSON 报告**: 结构化数据，便于自动化处理
- **CSV 报告**: 适合 Excel 分析
- **Markdown 报告**: 适合文档集成

#### 4. 性能评级系统
- **A 级别**: 90-100分，优秀性能
- **B 级别**: 80-89分，良好性能
- **C 级别**: 70-79分，一般性能
- **D 级别**: 60-69分，较差性能
- **F 级别**: 0-59分，需要优化

### 使用指南

#### 命令行接口

```bash
# 启动性能分析
old8lang profile start <文件> [会话名称]

# 停止性能分析
old8lang profile stop

# 查看分析状态
old8lang profile status

# 清除当前会话
old8lang profile clear
```

#### 编程接口集成

```csharp
using Old8Lang.Profiler;

// 创建性能分析器
var profiler = new ProfilerManager();

// 启动分析
var sessionId = profiler.StartProfiling("MyAnalysis", "script.old8", "解释模式");

// 记录函数执行
profiler.RecordFunctionStart("myFunction", "script.old8", 10);
// ... 函数执行代码 ...
profiler.RecordFunctionEnd("myFunction", "script.old8", 15);

// 添加自定义数据
profiler.RecordCustomData("CustomMetric", 42.5, "ms");

// 停止分析并获取摘要
var summary = profiler.StopProfiling();
var report = new ReportGenerator().GenerateReport(summary, ReportFormat.Text);
Console.WriteLine(report);
```

### 性能指标说明

#### 1. 函数性能指标

| 指标 | 说明 | 单位 |
|------|------|------|
| 调用次数 | 函数被调用的总次数 | 次 |
| 总执行时间 | 函数累计执行时间 | 毫秒 |
| 平均执行时间 | 函数平均执行时间 | 毫秒 |
| 最小执行时间 | 最短执行时间 | 毫秒 |
| 最大执行时间 | 最长执行时间 | 毫秒 |
| 标准差 | 执行时间的标准差 | 毫秒 |
| 中位数 | 执行时间的中位数 | 毫秒 |

#### 2. 内存使用指标

| 指标 | 说明 | 单位 |
|------|------|------|
| 托管内存 | .NET 托管的堆内存 | MB |
| 非托管内存 | 非托管堆内存 | MB |
| 工作集 | 进程占用的内存 | MB |
| 专用内存 | 进程专用内存 | MB |
| GC 代数 0 | 第 0 代 GC 次数 | 次 |
| GC 代数 1 | 第 1 代 GC 次数 | 次 |
| GC 代数 2 | 第 2 代 GC 次数 | 次 |

#### 3. 瓶颈类型

| 类型 | 严重程度 | 触发条件 | 建议 |
|------|----------|----------|------|
| 高执行时间 | 中等 | 平均执行时间 > 100ms | 优化算法、减少循环 |
| 高内存使用 | 高 | 峰值内存 > 100MB | 使用对象池、及时释放 |
| 频繁垃圾回收 | 高 | GC 次数 > 10/分钟 | 减少临时对象分配 |
| 函数调用过频 | 中等 | 调用次数 > 10000 | 使用缓存、内联函数 |
| 执行时间不稳定 | 低 | 标准差/平均值 > 0.5 | 检查条件分支 |

### 性能优化建议

#### 1. 高执行时间优化

**问题**: 函数执行时间过长

**建议**:
- 检查算法复杂度，使用更高效的算法
- 减少不必要的循环和递归
- 使用缓存机制避免重复计算
- 考虑并行处理独立的计算任务

#### 2. 内存优化

**问题**: 内存使用过高或存在内存泄漏

**建议**:
- 使用对象池减少分配开销
- 及时释放不再使用的对象
- 避免频繁的大对象分配
- 监控内存增长趋势

#### 3. 垃圾回收优化

**问题**: GC 频繁，影响性能

**建议**:
- 减少临时对象创建
- 预分配和重用缓冲区
- 使用结构体替代小对象
- 避免 finalize 方法

#### 4. 函数调用优化

**问题**: 函数调用过于频繁

**建议**:
- 使用函数缓存
- 内联频繁调用的小函数
- 使用委托和事件优化
- 减少不必要的函数调用层次

### 集成到开发流程

#### 1. 开发阶段性能测试

```csharp
// 在开发过程中启用性能分析
var profiler = ProfilerService.GetProfiler();

try
{
    // 执行业务代码
    profiler.StartProfiling("dev-test");

    // ... 运行业务逻辑 ...

    var summary = profiler.StopProfiling();

    if (summary.OverallScore < 70)
    {
        Console.WriteLine("⚠️ 性能分数较低，建议优化");
        Console.WriteLine(summary.Recommendation);
    }
}
finally
{
    profiler.ClearSession();
}
```

#### 2. CI/CD 性能回归测试

```bash
# 在持续集成中直接产出性能报告（单进程内完成）
old8lang -f performance-test.old8 --perf --perf-output performance-report.json
```

> `profile start` / `profile stop` 的会话保存在**当前进程**的静态字段里，分成两次命令行调用
> （两个进程）不会共享会话；需要脚本化时用上面的 `--perf --perf-output` 一步完成。

#### 3. 生产环境监控

```csharp
// 生产环境中的性能监控
var profiler = ProfilerService.GetProfiler();
profiler.StartProfiling("prod-monitoring", "production.old8");

// 设置性能阈值告警（阈值属性在 PerformanceAnalyzer 上）
var analyzer = new PerformanceAnalyzer
{
    HighExecutionTimeThresholdMs = 50.0,   // 50ms
    HighMemoryUsageThresholdMb = 200.0     // 200MB
};

// 定期检查性能状态
Timer t = new Timer(_ =>
    var status = profiler.GetSessionStatus();
    var isProfiling = (bool)status["isProfiling"];
    if (isProfiling &&
        ((double)status["collector_memoryPeakMB"] ?? 0) > 500.0))
    {
        SendAlert("内存使用过高，需要关注");
    }
}, null, TimeSpan.FromMinutes(5));
t.Start();
```

### 高级功能

#### 1. 自定义性能指标

```csharp
// 记录自定义性能数据
profiler.RecordCustomData("DatabaseQuery", 125.5, "ms", new Dictionary<string, string>
{
    ["query_type"] = "SELECT",
    ["table"] = "users"
});
```

#### 2. 条件性能分析

```csharp
// 基于条件的性能分析
analyzer.HighExecutionTimeThresholdMs = 50.0;
analyzer.FrequentGcThresholdPerMinute = 15;

// 只有当条件满足时才记录
if (executionTime > analyzer.HighExecutionTimeThresholdMs)
{
    profiler.RecordCustomData("SlowQuery", executionTime, "ms");
}
```

#### 3. 性能数据导出

```csharp
// 导出为不同格式
await profiler.SaveReportAsync("performance-report.md", ReportFormat.Markdown);
await profiler.SaveReportAsync("performance-report.json", ReportFormat.Json);
await profiler.SaveReportAsync("performance-report.csv", ReportFormat.Csv);
```

### 故障排除

#### 常见问题

1. **无法启动性能分析**
   - 确保没有其他活跃的分析会话
   - 检查源文件是否存在且可读
   - 验证权限设置

2. **性能数据不准确**
   - 确保在真实的执行环境中测试
   - 避免在调试模式下测量性能
   - 多次运行取平均值

3. **内存监控异常**
   - 检查平台兼容性
   - 确保有足够的系统权限
   - 考虑降低监控频率

4. **报告生成失败**
   - 检查输出路径权限
   - 确保磁盘空间充足
   - 验证数据格式正确性

#### 调试模式

```csharp
// 获取完整的会话状态（键值对，便于排查）
var status = profiler.GetSessionStatus();
foreach (var kvp in status)
{
    Console.WriteLine($"{kvp.Key}: {kvp.Value}");
}
```

### 最佳实践

1. **定期性能分析**: 在开发过程中定期运行性能分析
2. **基准测试**: 建立性能基准并定期回归测试
3. **监控趋势**: 跟踪性能指标的变化趋势
4. **阈值告警**: 设置合理的性能阈值和告警机制
5. **持续优化**: 根据分析结果持续优化代码

---

## 总结

Old8Lang 提供了完整的开发工具链：

- **Language Server**: 提供 IDE 智能功能
- **VSCode 扩展**: 提供舒适的编辑体验
- **调试器**: 强大的调试功能
- **性能分析工具**: 性能优化利器

通过合理使用这些工具，可以显著提升开发效率和代码质量。

## 参考资料

- [Language Server Protocol 规范](https://microsoft.github.io/language-server-protocol/)
- [VSCode 扩展 API](https://code.visualstudio.com/api)
- [OmniSharp LSP 库文档](https://github.com/OmniSharp/csharp-language-server-protocol)
- [TextMate 语法](https://macromates.com/manual/en/language_grammars)
