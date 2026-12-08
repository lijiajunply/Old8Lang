# 语法解析测试用例

Old8Lang 项目（`o8package.json`）—— 运行时模式：`interpreter`。

## 内容

- 用例数量：**126** 个 `.old8` 文件（2026-12-08 运行器实测 126/126 通过）
- 入口文件：`12_in_expression.old8`

## 运行

整套用例由 `TestFiles/run_syntax_tests.sh` 驱动（**从 `TestFiles/` 目录运行**）：

```bash
cd TestFiles && run_syntax_tests.sh
```

单个文件可用项目脚本运行（在**本目录**下执行）：

```bash
old8lang run start          # 运行 o8package.json 中的 start 脚本
old8lang run <file.old8>    # 单文件，模式由 old8lang.runtime 决定
```

> 注意：`runtime` 只在 `old8lang run <file>` 时生效，取值为 `il`（旧值 `compiler` 仍兼容）
> （其余值一律按解释模式执行）。需要显式指定模式时，直接调用 `old8lang -f|-c|-s <file>`。

## 备注

用例失败判定约定：文件**最后一行**含 `error` 表示期望失败。
跨模式共享契约见 `TestFiles/Conformance/` 与 [TESTING_GUIDE §3.3](../../Docs/TESTING_GUIDE.md#33-共享文件契约与组合覆盖p4)。
