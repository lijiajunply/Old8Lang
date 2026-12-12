# 语法解析测试用例

Old8Lang 项目（`o8package.json`）—— 运行时模式：`interpreter`。

## 内容

- 用例数量：**126** 个 `.old8` 文件（2026-12-08 运行器实测 126/126 通过）
- 入口文件：`12_in_expression.old8`

## 运行

本目录是**语法语料**，不再被按扩展名整目录扫描执行（旧 `run_syntax_tests.sh` 已于
2026-12-12 退役）。消费方是 `tests/Old8Lang.Tests.Parser` 中显式引用具体文件的用例；
新增或迁移文件后需在 `tests/TestFiles/resource-index.json` 中登记（`refresh_resource_index.py`）。

单个文件可手动做语法检查：

```bash
dotnet run --project apps/Old8Lang.App -- -s tests/TestFiles/Parser/Syntax/<file>.old8
```

## 备注

用例失败判定约定：文件**最后一行**含 `error` 表示期望失败。
跨模式共享契约见 `tests/TestFiles/Conformance/` 与 [TESTING_GUIDE §3.3](../../../Docs/TESTING_GUIDE.md#33-共享文件契约与组合覆盖p4)。
