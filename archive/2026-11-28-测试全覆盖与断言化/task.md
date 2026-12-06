# 任务清单：测试全覆盖与 `.old8` 断言化

- [x] 建立变更文档（`spec.md`、`plan.md`、`task.md`）
- [x] 核实三模式 `Assert.*` 失败退出语义与 `try/catch` 一致性
- [x] 增强 `TestFiles/run_*_tests.sh`（失败分类、文件筛选复跑、保留 `error` 约定）
- [x] 盘点并补齐语法全量覆盖（`Old8Lang.Tests` & `TestFiles/SyntaxTests/`）
- [x] 盘点并补齐 API 全量覆盖（全局函数、内建实例方法、标准库/扩展库模块）
- [x] 建立统一跨模式一致性矩阵回归测试（`-f` / `-il` / `-vm`）
- [x] 治理 `TestFiles/` 过时/重复/无效样例
- [x] `TestFiles/InterpreterTests/` 全面断言化并验证
- [x] `TestFiles/CompilerTests/` 全面断言化并验证
- [x] `TestFiles/VirtualMachine/` 全面断言化并验证
- [x] 全量回归验证（`dotnet test` + 4 个 `run_*_tests.sh`），记录 `test.md` 并更新 `changes/Todo.md`
