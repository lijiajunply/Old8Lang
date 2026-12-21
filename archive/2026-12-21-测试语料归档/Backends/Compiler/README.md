# IL 模式测试用例

Old8Lang 项目（`o8package.json`）—— 运行时模式：`compiler`。

## 内容

- 用例数量：**285** 个 `.old8` 文件（2026-12-08 运行器实测 285/285 通过）
- 入口文件：`01_basic_literals.old8`

## 运行

本目录是**语料资源**，不再被按扩展名整目录扫描执行（旧 `run_compiler_tests.sh` 已于
2026-12-12 退役）。消费方是 `tests/Old8Lang.Tests.Backends` 中显式引用具体文件的用例；
新增或迁移文件后需在 `tests/TestFiles/resource-index.json` 中登记（`refresh_resource_index.py`）。

单个文件可手动运行：

```bash
dotnet run --project apps/Old8Lang.App -- -il tests/TestFiles/Backends/Compiler/<file>.old8
```

## 备注

覆盖解构、异常过滤、泛型、闭包、切片、联合类型等编译器行为。

> 历史记录：命名元组字段访问等 IL 缺口曾导致部分用例失败；2026-12-08 旧 runner 双跑已 285/285 全部通过。

跨模式共享契约见 `tests/TestFiles/Conformance/` 与 [TESTING_GUIDE §3.3](../../../Docs/TESTING_GUIDE.md#33-共享文件契约与组合覆盖p4)。
