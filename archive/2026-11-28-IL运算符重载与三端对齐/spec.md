# IL 补齐用户自定义运算符重载与三端对齐 — 需求规格

- **日期**：2026-11-28
- **对应待办**：`changes/Todo.md` 四、三端彻底对齐 — 「IL 补齐用户自定义运算符重载」

## 目标

1. **IL 补齐全部二元运算符重载**：支持普通类与泛型类上定义的 `_add` / `_sub` / `_mul` / `_div` / `_mod` / `_pow` / `_eq` / 自动 `!=` / `_lt` / `_gt` / `_le` / `_ge`，涵盖带注解、无注解、链式运算、返回类实例并继续成员调用、动态 `object` 操作数、继承多态与 `null` 比较，语义与解释器、VM 一致。
2. **三端统一补齐一元运算符重载**：支持 `_neg()`（`-x`）与 `_not()`（`!x` / `not x`），三端语义一致。
3. **三端统一补齐索引运算符重载**：为 IL 与 VM 补齐 `_getitem(key)`（`obj[key]`）与 `_setitem(key, value)`（`obj[key] <- value`），使 `Docs/Old8Lang_Grammar.md §5.7.7` 全部运算符重载在三端完全对齐。

## 验收标准

- 既有 5 个运算符重载 `.old8` 测试文件在 `-f` / `-il` / `-vm` 三模式下全部通过且输出一致。
- 新增 `OperatorOverloadTests` 单元测试全面覆盖二元、一元、索引、链式、动态 `object`、继承多态、泛型类、`null` 比较与错误路径，三端断言一致。
- 默认档单元测试与架构边界测试全绿；`Docs/MODE_SUPPORT.md`、`Docs/Old8Lang_Grammar.md`、`Docs/CHANGELOG.md`、`changes/Todo.md` 同步更新。
