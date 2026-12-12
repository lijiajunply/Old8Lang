# 虚拟机特性测试用例

Old8Lang 项目（`o8package.json`）—— 运行时模式：`vm`。

## 内容

- 用例数量：**209** 个 `.old8` 文件（含 `legacy/`、`bytecode/`；2026-12-08 运行器实测 209/209 通过）
- 入口文件：`GenericTest.old8`
- 子目录：
  - `legacy/`（27 个）：原 `TestFiles/VMTests/` 的 `vm_*` 语言特性用例
  - `bytecode/`（6 个）：原 `TestFiles/BytecodeTests/` 的泛型字节码、LINQ groupBy 等用例

## 运行

本目录是**语料资源**，不再被按扩展名整目录扫描执行（旧 `run_vm_tests.sh` 已于
2026-12-12 退役）。消费方是 `tests/Old8Lang.Tests.Backends` 中显式引用具体文件的用例；
新增或迁移文件后需在 `tests/TestFiles/resource-index.json` 中登记（`refresh_resource_index.py`）。

单个文件可手动运行：

```bash
dotnet run --project apps/Old8Lang.App -- -vm tests/TestFiles/Backends/VirtualMachine/<file>.old8
```

## 备注

覆盖解构赋值、异常过滤、泛型集合、闭包、切片、联合类型，以及 `vm_*` 语言特性与字节码泛型用例。

> 历史记录：旧 runner 全量运行 209/209 通过（2026-12-08 双跑实测）；跨模式共享契约见 `tests/TestFiles/Conformance/`。
> 期望失败的用例在文件最后一行写 `error`；运行期才失败的用例用注释形式 `// error`，
> 避免标记本身被当成语句而产生语法错误。

解构赋值用例只覆盖语言当前支持的 `[a, b] <- 序列` 形式；
元组模式 `(a, b) <- ...` 尚未实现（三种模式一致）。
