# 三端彻底对齐测试报告

日期：2026-11-28
变更目录：`changes/2026-11-28-三端彻底对齐/`

## 覆盖范围

本次完成 `changes/Todo.md` 第四部分「三端彻底对齐」剩余全部 9 项（含新增跨模式回归测试 `Old8Lang.Tests/Compiler/ThreeModeAlignmentTests.cs` 共 12 个测试方法）：

1. **解释器泛型函数体内显式类型参数转发**：`func relay<T>(v:T)->T { return id<T>(v) }` 在三端均通过。
2. **IL `this.staticField` 读写与三端对齐**：IL 区分 `FieldAttributes.Static` 发射 `Ldsfld`/`Stsfld`（不压栈 `this`），解释器与 VM 同步补齐 `this.staticField` 读写。
3. **统一 `Assert` 异常捕获与数值 `.Sqrt()` 实例方法**：三端 `Assert` 24 个方法全齐且失败统一抛 `AssertionError`（语言层 `try/catch` 均可捕获）；三端统一 `int`/`double` `.Sqrt()` 实例方法且负数抛相同错误。
4. **VM Mixin 字段与 `FIELD_NOT_DECLARED_ERROR`**：`MixinMetadata` 持久化字段与父 Mixin，类实例化递归合并并深拷贝初值；未声明类字段赋值三端统一报 `FIELD_NOT_DECLARED_ERROR`。
5. **VM 静态类调用剩余限制**：支持静态类方法命名参数（按形参名表重排）与裸引用静态类名（`VmStaticClassValue`，如 `t <- Task`、`ts <- TaskScheduler`）。
6. **IL `JsonSerialize` / `json` 与 `TaskCompletionSource` / `CancellationTokenSource`**：IL 打通类实例字段/嵌套集合/标量 JSON 序列化；打通 `TaskCompletionSource` / `CancellationTokenSource` 类形式构造、全部 9 个实例方法、`Task`/`Token`/`IsCancellationRequested` 属性及 `Task.Delay(ms, cts.Token)`。
7. **IL 同步生成器（`yield`）**：新增 `IlSyncGenerator` 惰性同步状态机（0 额外线程占用，支持循环/分支/无限生成器与 `for-in` 提前 `break` 时 `IDisposable.Dispose` 清理）。
8. **`extern` 外部互操作三端对齐**：IL 与 VM 补齐托管库导入（`extern "Old8LangLib" ...` 单方法/列表/通配符）、托管 C# DLL（`extern "C#:..."` / `dotnetdll:`）与原生 C 库 P/Invoke；明确 Python / JavaScript 动态脚本运行时的跨模式边界。
9. **文档收口**：同步更新 `Docs/MODE_SUPPORT.md`（全表仅剩 2 项后端本质既定差异）与 `changes/Todo.md`。

## 实测命令与结果

| 测试套件 | 命令 | 结果 |
|------|------|------|
| 新增三端对齐测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~ThreeModeAlignmentTests" -v minimal` | **12 通过 / 0 失败 / 0 跳过**（395 ms） |
| 全量单元测试（默认档） | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj -v minimal` | **7,423 通过 / 0 失败 / 3 跳过**（总计 7,426，52 s） |
| 程序集边界架构测试 | `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter "FullyQualifiedName~Old8Lang.Tests.Architecture" -v minimal --no-build` | **73 通过 / 0 失败 / 0 跳过** |

## 结论

全部 9 项三端彻底对齐任务均已实现并通过全量回归验证，无任何意外回归或编译错误。
