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

整套用例由 `TestFiles/run_interpreter_tests.sh` 驱动（**从 `TestFiles/` 目录运行**）：

```bash
cd TestFiles && run_interpreter_tests.sh
```

单个文件可用项目脚本运行（在**本目录**下执行）：

```bash
old8lang run start          # 运行 o8package.json 中的 start 脚本
old8lang run <file.old8>    # 单文件，模式由 old8lang.runtime 决定
```

> 注意：`runtime` 只在 `old8lang run <file>` 时生效，取值为 `il`（旧值 `compiler` 仍兼容）
> （其余值一律按解释模式执行）。需要显式指定模式时，直接调用 `old8lang -f|-c|-s <file>`。

## 备注

另有 `../test_interpreter_comprehensive.sh`。用例失败判定约定：文件**最后一行**含 `error` 表示期望失败。

> 历史记录：`test_python_*.old8`（4 个）曾在旧环境因 pythonnet 退出阶段 GIL 死锁被 10 秒超时杀掉；
> 2026-12-08 双跑已 318/318 全部通过，复现时按 `changes/Todo.md` 记录处理。

跨模式共享契约见 `TestFiles/Conformance/` 与 [TESTING_GUIDE §3.3](../../Docs/TESTING_GUIDE.md#33-共享文件契约与组合覆盖p4)。
