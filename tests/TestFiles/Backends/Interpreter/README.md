# 解释模式测试用例

Old8Lang 项目（`o8package.json`）—— 运行时模式：`interpreter`。

## 内容

- 用例数量：**318** 个 `.old8` 文件（2026-12-08 运行器实测 318/318 通过，含 `test_python_*.old8`）
- 入口文件：`01_basic_literals.old8`
- 子目录：
  - `Profiler/`（2 个）：性能分析器用例与示例
  - `Verification/`（1 个）：三模式一致性验证
  - `Async/`、`modules/`：异步与模块导入用例

## 运行

本目录是**语料资源**，不再被按扩展名整目录扫描执行（旧 `run_interpreter_tests.sh` 已于
2026-12-12 退役）。消费方是 `tests/Old8Lang.Tests.Backends` 中显式引用具体文件的用例；
新增或迁移文件后需在 `tests/TestFiles/resource-index.json` 中登记（`refresh_resource_index.py`）。

单个文件可手动运行：

```bash
dotnet run --project apps/Old8Lang.App -- -f tests/TestFiles/Backends/Interpreter/<file>.old8
```

## 备注

用例失败判定约定：文件**最后一行**含 `error` 表示期望失败。

> 历史记录：`test_python_*.old8`（4 个）曾在旧环境因 pythonnet 退出阶段 GIL 死锁被 10 秒超时杀掉；
> 2026-12-08 旧 runner 双跑已 318/318 全部通过，复现时按 `changes/Todo.md` 记录处理。

跨模式共享契约见 `tests/TestFiles/Conformance/` 与 [TESTING_GUIDE §3.3](../../../Docs/TESTING_GUIDE.md#33-共享文件契约与组合覆盖p4)。
