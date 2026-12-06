# 需求与约束：测试全覆盖与 `.old8` 断言化

## 背景与目标

根据 `changes/Todo.md` 第 1、2 节，在三端彻底对齐收口之后，全面推进：

1. **测试覆盖全量对齐（`Old8Lang.Tests` 与 `TestFiles/`）**：
   - 对照 `Docs/Old8Lang_Grammar.md`、`Docs/Old8Lang.ebnf`、`Docs/API_REFERENCE.md` 与 `Docs/MODE_SUPPORT.md`，盘点并补齐语法、API 与跨模式一致性回归覆盖。
   - 治理并清理 `TestFiles/` 四个核心目录下的过时语法、重复用例与无效样例，统一遵循 `Docs/TESTING_GUIDE.md` 约定。
2. **`.old8` 测试文件断言化改造**：
   - 核实三模式 `Assert.*` 失败退出语义（非 0 退出码、清晰 `AssertionError` 信息、`try/catch` 可捕获）。
   - 为 `TestFiles/InterpreterTests/`、`TestFiles/CompilerTests/`、`TestFiles/VirtualMachine/` 中仅打印不校验的 `.old8` 用例补齐 `Assert.*` 强校验断言。
   - 增强 `TestFiles/run_*_tests.sh` 运行脚本：保持末行 `error` 负例约定，优化失败输出分类（区分断言失败、编译/运行异常、超时与崩溃），支持按文件/模式快速筛选复跑。

## 范围与边界

- **范围内**：
  - `TestFiles/SyntaxTests/`、`TestFiles/InterpreterTests/`、`TestFiles/CompilerTests/`、`TestFiles/VirtualMachine/` 及 `TestFiles/run_*_tests.sh`。
  - `Old8Lang.Tests/` 下补齐语法、API 与跨模式一致性回归测试。
  - 更新 `changes/Todo.md` 对应勾选状态，并将实测结果写入本目录 `test.md`。
- **明确不做**：
  - 不做 VM 性能优化 / IL 深化 / CLI DLL 输出（属于 Todo 第 3 节）。
  - 不顺手修复与本任务无关的遗留 Bug（如发现则记录到 `changes/Todo.md`）。
  - 不修改 `ManualTests/` 下的手动调试/Extern 用例（遵循 `TESTING_GUIDE.md`）。

## 验收标准

1. `Assert.*` 失败在 `-f` / `-il` / `-vm` 下均以非 0 退出码终止并输出 `[ASSERTION_ERROR]`，且 `try/catch` 可一致捕获。
2. `TestFiles/run_syntax_tests.sh`、`run_interpreter_tests.sh`、`run_compiler_tests.sh`、`run_vm_tests.sh` 均支持筛选参数与失败分类输出，且全量运行通过（100% 通过率）。
3. `TestFiles/InterpreterTests/`、`CompilerTests/`、`VirtualMachine/` 中所有可执行正向测试文件（不含末行 `error` 负例及纯模块/库文件）均包含有效 `Assert.*` 断言。
4. `Old8Lang.Tests` 补齐语法、API 与跨模式一致性矩阵回归测试，且 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` 默认档 0 失败。
5. `changes/2026-11-28-测试全覆盖与断言化/test.md` 完整记录命令、数量与实测结论，`changes/Todo.md` 第 1、2 节全部勾选。
