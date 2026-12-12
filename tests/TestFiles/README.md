# tests/TestFiles

全部 `.old8` 与静态测试资源。入口和依赖由 `Conformance/manifest.json` 或本目录的
`resource-index.json` 登记，**不按扩展名扫描执行**。

| 分组 | 用途 |
|------|------|
| `Parser/Syntax/` | 语法语料（`-s`） |
| `Backends/Interpreter/` | 解释模式语料（`-f`） |
| `Backends/Compiler/` | IL 模式语料（`-il`） |
| `Backends/VirtualMachine/` | 虚拟机与字节码语料（`-vm`） |
| `Conformance/` | 三模式共享文件契约，期望登记在 `manifest.json` |
| `Libraries/` | 库资源（含 `OldLib/`） |
| `Integration/Projects/` | 项目/CLI 集成资源 |
| `Manual/` | 刻意不接入 CI 的人工场景 |
| `Performance/` | 性能输入 |
| `Scripts/` | 工具脚本样例 |

约束：

- 注释用 `//`，用 `PrintLine` 打印结果；期望失败的用例在**最后一行**写 `error`。
- `Conformance/` 的入口、期望 stdout、错误阶段与行号必须与 `manifest.json` 同步。
- 移动或新增文件后运行 `python3 tests/Tools/refresh_resource_index.py` 刷新索引；
  `python3 tests/Tools/check_layout.py` 会校验未登记文件与哈希。
- 旧的四模式目录（`SyntaxTests/InterpreterTests/CompilerTests/VirtualMachine`）与其 runner 已退役。
