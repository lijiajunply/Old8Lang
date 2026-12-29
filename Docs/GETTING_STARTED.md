# Old8Lang 快速上手

本文档承接项目首页的快速体验，介绍环境准备、构建与运行、三种执行模式、核心语言能力、桌面与浏览器工具以及包管理入门。

## 环境要求

- 必备：[.NET 10.0 SDK](https://dotnet.microsoft.com/)
- 可选（仅本地构建 VS Code 扩展或发布浏览器 Playground 时需要）：Node.js 与 npm、Python 3

## 构建与 CLI 运行

在仓库根目录执行：

```bash
# 构建完整解决方案
dotnet build Old8Lang.slnx

# 查看版本与帮助
dotnet run --project apps/Old8Lang.App -- --version
dotnet run --project apps/Old8Lang.App -- --help

# 以三种模式运行脚本
dotnet run --project apps/Old8Lang.App -- -f  example.old8   # 解释模式
dotnet run --project apps/Old8Lang.App -- -il example.old8   # IL 模式（-c 为等价别名）
dotnet run --project apps/Old8Lang.App -- -vm example.old8   # 虚拟机模式
dotnet run --project apps/Old8Lang.App -- -s  example.old8   # 仅做语法检查

# 编译并执行自定义字节码（.o8c）
dotnet run --project apps/Old8Lang.App -- -compile example.old8 example.o8c
dotnet run --project apps/Old8Lang.App -- -execute example.o8c
```

### 运行官方示例集

仓库在 [`Docs/examples/`](./examples/) 下提供了按主题拆分的官方示例（总目录为 [`Docs/examples/examples.old8`](./examples/examples.old8)）：

```bash
# 运行示例总览
dotnet run --project apps/Old8Lang.App -- -f Docs/examples/examples.old8

# 一键以 -f / -vm / -il 三模式运行全部官方示例
python3 tools/run_examples.py
```

## 启动桌面 IDE、Playground 与编辑器插件

- **原生桌面 IDE（`apps/Old8Lang.Ide`）**：
  ```bash
  dotnet run --project apps/Old8Lang.Ide
  ```
  详细能力（诊断、补全、断点调试、测试树、解释会话、配置表单与快捷键预设）见 [开发工具文档](./DEVELOPER_TOOLS.md#old8langide-桌面编辑器)。
- **浏览器 Playground（`apps/Old8Lang.Playground`）**：
  通过 WebAssembly 在浏览器 Web Worker 中运行单文件 VM 程序，支持 URL 压缩分享。本地发布与预览命令见 [浏览器 Playground 文档](./PLAYGROUND.md)。
- **VS Code 扩展与 LSP（`vscode-old8lang/`、`Old8Lang.LanguageServer/`）**：
  打包与安装说明见 [开发工具文档](./DEVELOPER_TOOLS.md#language-server-和-vscode-扩展)。

## 三种执行模式与选择建议

| 模式 | 命令参数 | 工作方式与特点 | 适用场景 |
| --- | --- | --- | --- |
| **解释模式** | `-f` | 直接执行 AST，启动最快，动态特性与外部互操作最完整 | 日常脚本、快速原型与实验 |
| **IL 模式** | `-il` / `-c` | 转译为 C# 14 并由 Roslyn 编译为 .NET 程序集执行，运行性能最高；建议写全类型注解（赋给变量的 lambda 须标注形参类型） | 性能敏感场景与 .NET 生态互操作 |
| **虚拟机模式** | `-vm` | 编译为自定义字节码由 VM 执行，支持 `.o8c` 序列化分发与标准 DAP 调试（`--dap`） | 跨平台分发、调试与性能分析 |

各语法、标准库与边界情况在三种模式下的逐项实测状态，请以唯一权威说明 **[模式支持矩阵](./MODE_SUPPORT.md)** 为准。

## 核心能力一览

- **现代语言特性**：函数、闭包与外层写回、高阶函数、类 / 继承 / 接口 / Mixin、`record`、枚举、泛型函数与泛型类（含 `where` 约束）、可空 / 联合 / 交叉类型、类型别名、函数装饰器、扩展方法、`switch` 模式匹配、函数规约与类型不变量、LINQ 查询、列表推导式、步长与字符范围（`[1~10:2]`、`['A'~'Z']`）以及原文嵌入 DSL。
- **异步与并发**：`async` / `await`、`async scope`、`await using`、异步生成器（`yield`）与 `async for-in`、`Task` API、`spawn` 线程、`Channel`、`select`、`Mutex`、`Semaphore`、`AtomicInt`、`ReadWriteLock`、`CountDownLatch`、`CyclicBarrier` 等并发原语。
- **标准库与扩展库**：`Math`、`OS`、`File`、`Terminal`、`Time`、`String`、`Collection`、`Crypto`、`Csv`、`Json`、`Regex`、`Vector`、`Net`、`Database`、`Serialization`、`MachineLearning`、`Gui` 等模块。
- **工具链**：Language Server（`Old8Lang.LanguageServer`）、桌面 IDE（`Old8Lang.Ide`）、虚拟机与解释器 DAP 调试器（`Old8Lang.App --dap`）、浏览器 Playground 与 VS Code 扩展（`vscode-old8lang/`）。

## 语法初体验

创建 `hello.old8`：

```old8
import "Math"

func fib(n: int):int {
    if n <= 1 {
        return n
    }
    return fib(n - 1) + fib(n - 2)
}

nums: list<int> <- {1, 2, 3, 4, 5}
squares <- nums.Map((x: int) -> x * x)
PrintLine($"fib(10) = {fib(10)}, squares = {squares}")
PrintLine($"sqrt(16) = {Math.Sqrt(16)}")
```

使用任意一种模式运行：

```bash
dotnet run --project apps/Old8Lang.App -- -f hello.old8
```

## 包管理入门

Old8Lang 使用 `o8package.json` 管理项目依赖，支持项目级隔离与全局包模式，提供 `init` / `install` / `restore` / `remove` / `list` / `search` / `registry` / `pack` / `sign` / `verify` / `publish` 等命令：

```bash
# 初始化项目
old8lang init myproject
cd myproject

# 配置包仓库并搜索、安装、查看、发布
old8lang registry set https://your-registry.example.com
old8lang search math
old8lang install demo_math
old8lang list
old8lang publish
```

完整命令选项、环境变量配置与签名发布流程，请参考 [CLI 与包管理指南](./CLI_GUIDE.md) 和 [环境配置指南](./ENVIRONMENT_GUIDE.md)。

## 下一步阅读

- [完整文档中心](./README.md) — 项目长期定位与全量文档目录
- [语法参考](./Old8Lang_Grammar.md) · [语言特性](./LANGUAGE_FEATURES.md) — 系统学习语法与高级特性
- [标准库 API 参考](./API_REFERENCE.md) — 查阅全局函数、实例方法与模块签名
- [模式支持矩阵](./MODE_SUPPORT.md) — 确认各特性在不同执行模式下的支持与已知边界
- [架构设计](./ARCHITECTURE.md) · [开发流程](./DEVELOPMENT_WORKFLOW.md) — 参与源码开发与贡献
