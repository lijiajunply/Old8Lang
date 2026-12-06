# 执行计划：测试全覆盖与 `.old8` 断言化

## 阶段划分

1. **阶段 1：基线摸底与建档**
   - 核实三模式 `Assert.*` 失败退出码与 `try/catch` 行为。
   - 扫描 `TestFiles/` 全部 513 个 `.old8` 文件的基线运行状态与断言覆盖率。
2. **阶段 2：测试运行脚本增强**
   - 改造 `TestFiles/run_syntax_tests.sh`、`run_interpreter_tests.sh`、`run_compiler_tests.sh`、`run_vm_tests.sh`：
     - 保留末行 `error` 负例约定；
     - 自动复用已编译的 `Old8Lang.App.dll` 加速执行；
     - 输出失败分类（`ASSERTION_FAIL`、`RUNTIME_OR_COMPILE_ERROR`、`TIMEOUT`、`CRASH`、`UNEXPECTED_PASS`）；
     - 支持 `--filter <pattern>` / 位置参数按文件筛选复跑，以及 `--timeout <sec>`。
3. **阶段 3：语法、API 与跨模式一致性测试全覆盖**
   - 对照 `Docs/Old8Lang_Grammar.md`、`Docs/Old8Lang.ebnf`、`Docs/API_REFERENCE.md`、`Docs/MODE_SUPPORT.md` 盘点 `Old8Lang.Tests/` 缺口。
   - 补齐语法解析、API 全量（全局函数、内建类型实例方法、标准库/扩展库模块）与统一跨模式（`-f`/`-il`/`-vm`）一致性矩阵回归测试。
4. **阶段 4：`TestFiles/` 治理与 `InterpreterTests/` 断言化**
   - 治理 `SyntaxTests/` 与 `InterpreterTests/` 过时/重复/无效样例。
   - 逐批为 `TestFiles/InterpreterTests/` 所有可执行正向 `.old8` 用例补齐 `Assert.*` 断言并实测通过。
5. **阶段 5：`CompilerTests/` 断言化**
   - 治理并逐批为 `TestFiles/CompilerTests/` 所有可执行正向 `.old8` 用例补齐 `Assert.*` 断言并实测通过。
6. **阶段 6：`VirtualMachine/` 断言化**
   - 治理并逐批为 `TestFiles/VirtualMachine/`（含 `legacy/`、`bytecode/`）所有可执行正向 `.old8` 用例补齐 `Assert.*` 断言并实测通过。
7. **阶段 7：全量回归验收与归档记录**
   - 运行 `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj` 默认档与 `Architecture` 测试。
   - 运行全部 4 个 `TestFiles/run_*_tests.sh` 脚本，确认 100% 通过。
   - 写入 `test.md` 实测报告，更新 `changes/Todo.md`。
