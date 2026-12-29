<div align="center">

<img src="./apps/Old8Lang.Ide/Assets/Icons/file-old8.svg" width="84" height="84" alt="Old8Lang" />

# Old8Lang

**基于 .NET 10 的现代多模式编程语言与跨平台开发套件**

<sub>为西安建筑科技大学（“老八校”之一）而生的开源编程语言项目</sub>

<p>
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10.0" />
  <img src="https://img.shields.io/badge/version-1.0.0-4F6EF7?style=flat-square" alt="Version 1.0.0" />
  <img src="https://img.shields.io/badge/platform-macOS%20%7C%20Windows%20%7C%20Linux-2EA043?style=flat-square" alt="Platform" />
  <a href="./LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue?style=flat-square" alt="MIT License" /></a>
</p>

<p>
  <a href="./Docs/GETTING_STARTED.md">快速上手</a> ·
  <a href="./Docs/README.md">文档中心</a> ·
  <a href="./Docs/DEVELOPER_TOOLS.md#old8langide-桌面编辑器">桌面 IDE</a> ·
  <a href="./Docs/PLAYGROUND.md">浏览器 Playground</a> ·
  <a href="./Docs/CHANGELOG.md">更新日志</a>
</p>

</div>

---

## ✨ 核心亮点

- **三种执行模式**：支持解释模式（`-f`）、经 Roslyn 编译为 .NET 程序集的 IL 模式（`-il`）与可序列化分发的自定义虚拟机模式（`-vm`）。
- **原生桌面 IDE**：基于 Avalonia 打造的 `Old8Lang.Ide`，提供补全悬浮、实时诊断、断点调试、测试面板与项目配置表单。
- **浏览器 Playground**：基于 WebAssembly 在浏览器中直接运行与通过链接分享 `.old8` 代码，免配置体验。
- **现代语言体验**：支持闭包写回、泛型、`record`、模式匹配（`switch`）、函数规约、`async/await`、并发原语与原文嵌入 DSL。
- **开箱即用生态**：内置标准库及 GUI、网络、数据库、机器学习等扩展库，配套包管理、LSP 服务与 VS Code 扩展。

## 🧩 应用与工具

| 组件 | 位置 | 说明 |
| --- | --- | --- |
| **CLI 工具** | [`apps/Old8Lang.App`](./apps/Old8Lang.App) | 多模式运行、语法检查、字节码编译、DAP 调试与包管理 |
| **桌面 IDE** | [`apps/Old8Lang.Ide`](./apps/Old8Lang.Ide) | 基于 Avalonia 的跨平台桌面开发环境 |
| **浏览器 Playground** | [`apps/Old8Lang.Playground`](./apps/Old8Lang.Playground) | 基于 WebAssembly 的在线单文件代码运行与分享站点 |
| **VS Code 扩展与 LSP** | [`vscode-old8lang`](./vscode-old8lang) | 语法高亮、语义补全、重构与实时诊断服务 |

## 🚀 快速体验

> 需要安装 [.NET 10.0 SDK](https://dotnet.microsoft.com/)。

```bash
# 克隆并构建解决方案
git clone https://github.com/lijiajunply/Old8Lang.git
cd Old8Lang
dotnet build Old8Lang.slnx

# 运行官方示例脚本
dotnet run --project apps/Old8Lang.App -- -f Docs/examples/examples.old8

# 启动桌面 IDE
dotnet run --project apps/Old8Lang.Ide
```

更多三模式运行、字节码编译、包管理、浏览器 Playground 与 VS Code 扩展说明，请查看 **[快速上手指南](./Docs/GETTING_STARTED.md)**。

## 💻 语法一览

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

## 📚 文档导航

| 主题 | 文档 |
| --- | --- |
| 新手入门 | [快速上手](./Docs/GETTING_STARTED.md) · [常见问题](./Docs/FAQ.md) · [完整文档中心](./Docs/README.md) |
| 语言与标准库 | [语法参考](./Docs/Old8Lang_Grammar.md) · [EBNF 规范](./Docs/Old8Lang.ebnf) · [语言特性](./Docs/LANGUAGE_FEATURES.md) · [API 参考](./Docs/API_REFERENCE.md) |
| 执行模式与工具 | [模式支持矩阵](./Docs/MODE_SUPPORT.md) · [CLI 与包管理](./Docs/CLI_GUIDE.md) · [开发工具（IDE / LSP / 调试）](./Docs/DEVELOPER_TOOLS.md) · [浏览器 Playground](./Docs/PLAYGROUND.md) |
| 架构与演进 | [架构设计](./Docs/ARCHITECTURE.md) · [开发流程](./Docs/DEVELOPMENT_WORKFLOW.md) · [更新日志](./Docs/CHANGELOG.md) |

## 📄 开源协议

本项目基于 [MIT License](./LICENSE) 开源。

- 开发人员：LuckyFish
- 归属：LuckyFish 与西安建筑科技大学 iOS 众创空间俱乐部
