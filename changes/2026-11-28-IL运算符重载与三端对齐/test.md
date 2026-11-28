# IL 补齐用户自定义运算符重载与三端对齐 — 测试报告

- **测试日期**：2026-11-28
- **测试范围**：解释器（`-f`）、IL（`-il`）、虚拟机（`-vm`）三模式用户自定义运算符重载（二元算术/比较、自动 `!=`、一元 `_neg`/`_not`、索引 `_getitem`/`_setitem`、链式调用、动态 `object`、继承多态、泛型类、`null` 比较与错误路径）及全量回归。

## 实测命令与结果

### 1. 构建验证
```bash
dotnet build Old8Lang.sln
```
- **结果**：成功（0 错误，0 警告）。

### 2. 新增三端一致性测试 + 架构边界测试
```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter "FullyQualifiedName~OperatorOverloadTests|FullyQualifiedName~Old8Lang.Tests.Architecture"
```
- **结果**：**83 通过 / 0 失败 / 0 跳过**（耗时 327 ms）。
  - `OperatorOverloadTests`：10/10 通过（含三模式同源对比与泛型类自返回 IL/VM 验证）。
  - `Old8Lang.Tests.Architecture`：73/73 通过。

### 3. 既有运算符重载 `.old8` 脚本三模式实测
```bash
for f in TestFiles/InterpreterTests/operator_overload_basic.old8 \
         TestFiles/InterpreterTests/operator_overload_comparison.old8 \
         TestFiles/InterpreterTests/operator_overload_chain.old8 \
         TestFiles/CompilerTests/operator_overload.old8 \
         TestFiles/CompilerTests/operator_overload_simple.old8; do
  for mode in -f -il -vm; do
    dotnet run --no-build --project Old8Lang.App -- "$mode" "$f"
  done
done
```
- **结果**：**15/15 全部通过**，三模式输出完全一致。原先在 IL 下编译失败的 `operator_overload_basic.old8`、`operator_overload_chain.old8` 以及 `!=` 误判的 `operator_overload_comparison.old8` 均已转绿。

### 4. 全量默认档单元测试回归
```bash
dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build
```
- **结果**：**7,411 通过 / 0 失败 / 3 跳过**（总计 7,414，耗时 46 s）。

## 结论

全部验收标准已达成，无回归问题。
