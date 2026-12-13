# 第四十三批：继承分派、按名 GetType 与测试目录隔离（2026-12-13）

本批由四个代理并行推进，另有测试基础设施一项由主线完成。子报告：`batch43-super.md`、`batch43-vmfield.md`、`batch43-vmdispatch.md`、`batch43-gettype.md`。

## 1. 修复清单

| # | Todo / 问题 | 处置 | 子报告 |
|---|---|---|---|
| 1 | 解释器 `super.init()`/`super.foo()` 在父类链找不到目标时静默通过或报 `ATTRIBUTE_ERROR` | `SuperProxy.CallParentConstructor` 不再返回 null、`CallParentMethod` 改抛可捕获 `MethodNotFoundError`，与 VM 的 `METHOD_NOT_FOUND_ERROR` 一致；合法 super 不变 | `batch43-super.md` |
| 2 | VM 方法体裸名读/写父类实例字段编译期 `NAME_ERROR` | `BytecodeCompiler.IsClassField` 改为「本类直查 → `BaseClassName` 链实例字段（防环、复用特化名）→ 本类静态字段」；mixin 合成上下文仍走本类直查 | `batch43-vmfield.md` |
| 3 | IL 父类方法内裸调被覆盖方法按静态绑定 | 复查确认非泛型已正确；真因是 `GenericClassSpecializer` 特化实例方法只标 `Public`。统一为 `Public \| Virtual \| HideBySig`（不带 `NewSlot`） | `batch43-vmdispatch.md` |
| 4 | IL/VM `GetType("User")` 桥接场景报「类型表达式求值失败」 | 解释器对值形态 `TypeLangValue` 直接返回；IL 改走 `GetTypeChecked(object)` 桥接、值类型先装箱；VM 非字符串实参改 `InvalidOperationError`、空串按未知类型名处理 | `batch43-gettype.md` |
| 5 | Backends/Conformance 并行偶发共享临时目录干扰 | 模块测试根目录按进程号隔离（`TemporaryDirectory.ProcessScopedRoot`），`BytecodeFileTests` 固定文件名改 GUID | 本报告 §3 |

## 2. 证据

- super（`/tmp` 探针）：缺父类 `init` 时 `-f` 修复前 `done` exit 0、修复后 `METHOD_NOT_FOUND_ERROR 类 'A' 中未找到方法 'init'`；`super.nope()` 由 `ATTRIBUTE_ERROR` 改同错误码；合法 `super.init(n)`+`super.hello()` 三模式 `a:x:b`。IL 仍编译期 `INVALID_OPERATION_ERROR`（阶段差异，已登记）
- VM 父类字段：p1 读写 `5/6/6`、p3 多级 `3`、p8 泛型父类 `4`，修复前 VM 均 `NAME_ERROR`
- IL 特化分派：泛型子类探针修复前 `-il` `derived/base`，修复后三模式 `derived/derived`；非泛型探针三模式本就一致
- GetType：直接按名三模式**修复前已一致**（返回类型值）；桥接实参 `Csv.WriteCsv(path, GetType("User"))` 修复前 `-f` `ARGUMENT_ERROR`、`-il`/`-vm` `INVALID_OPERATION_ERROR`「类型表达式求值失败」，修复后三模式一致
- 临时目录：定位到模块导入测试跨进程共用 `old8lang-module-tests` 按类名子目录，以及 `test_bytecode.o8c` 固定名

## 3. 回归

- `tests/Old8Lang.Tests.Backends/Interpreter/Classes/SuperMissingTargetCrossModeTests.cs`（5 例）及 `SuperExpressionTests` 旧静默断言更新
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/InheritedFieldBareNameCrossModeTests.cs`（4 例）
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/ParentMethodImplicitOverrideDispatchCrossModeTests.cs`（6 例）
- `tests/Old8Lang.Tests.Backends/Compiler/GetTypeByNameCrossModeTests.cs`（4 例）
- 临时目录：定向 8 例通过（提交 `2c60128a`）
- 各代理全量：Backends 2275 通过 / 2 跳过 / 0 失败，Runtime 212，Conformance 996

## 4. 门禁

全量 PR 门禁通过（EXIT=0，runId `20261213T040823Z-d51a088f`）：七项目共 5302 例，5300 通过、2 跳过、0 失败；`knownFailures`、`knownDefectRecovered`、`infrastructureErrors` 均为空。见 test.md §8.77。

## 5. 遗留

已登记 `changes/Todo.md`「批次 43 探针顺带发现」：IL super 编译期错误码、祖类 init、VM 特化类继承 init、VM 带实参裸调、直接继承泛型特化父类、静态字段裸名继承。
