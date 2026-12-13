# 第四十一批：接口类型参数与模块导出接口的运行时检查（2026-12-13）

## 1. 修复清单

| Todo | 子项 | 处置 |
|---|---|---|
| 1621 剩余① | 接口类型参数（`Box<int>` 实现形态）的运行时 `is`/`as` | IL：`GenericClassSpecializer.CreateSpecialization` 在 `CreateType` 后按模板把「类名 + `implements` + `with`」登记进 `IlInterfaceRegistry`（特化类型是新的 CLR 类型，原先根本没有登记表项）。VM：`BytecodeVisitor.Generics.GenerateSpecializedClass` 调 `DeclareClass` 时补传 `ImplementsNames` / `MixinNames`（原先传 null，特化类元数据丢失接口列表，类布局的 `AssignableTypeNames` 不含接口） |
| 1621 剩余② | 模块导出接口的运行时检查 | IL 侧在当前 HEAD **已不复现**（模块内联时接口名与 `implements` 名都进了注册表），如实核销不改。实测暴露的是 VM 侧差异：`plain as Greeter`（`Greeter` 来自 `import { Greeter } from "./mod"`）返回原值而非 null，因为 `IsKnownVmTypeName` 只查主字节码文件的类型表。已让该方法同时扫描 `ModuleRegistry` 中已加载模块的接口/Mixin/类名 |

改动文件：

- `Old8Lang.Runtime/Compiler/Specialization/GenericClassSpecializer.cs`（新增 `RegisterAssignableTypeNames`，失败路径不登记）
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Generics.cs`（特化类声明补传接口/Mixin 名）
- `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs`（`IsKnownVmTypeName` 扫描已加载模块）
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/InterfaceGenericAndModuleImportCrossModeTests.cs`（新增 4 例）

## 2. 修复前后探针（/tmp/b41-iface/）

**探针 1 `iface_generic2.old8`**：`class Box<T> implements Tagged`，`b <- Box<int>(5)`

| 输出行 | 修复前 -f | 修复前 -il | 修复前 -vm | 修复后三模式 |
|---|---|---|---|---|
| `box is Tagged` | true | **false** | **false** | true |
| `plain is Tagged` | false | false | false | false |
| `as Tagged null` | false | **true** | **true** | false |
| `c.Tag()` | box | （未执行） | （未执行） | box |
| `plain as Tagged null` | true | true | true | true |

**探针 2 `iface_module.old8`**：`import { Greeter } from "./iface_lib.old8"` 后本模块类 `implements Greeter`

| 输出行 | 修复前 -f | 修复前 -il | 修复前 -vm | 修复后三模式 |
|---|---|---|---|---|
| `is Greeter` | true | true | true | true |
| `plain is Greeter` | false | false | false | false |
| `as Greeter null` | false | false | false | false |
| `c.Greet()` | hi | hi | hi | hi |
| `plain as Greeter null` | true | true | **false** | true |

结论：子项②在 IL 侧已对齐（核销），VM 的 `as` 失败返回原值属同一契约缺口，一并修复；子项①三模式对齐。

## 3. 回归用例

`tests/Old8Lang.Tests.Backends/Compiler/Classes/InterfaceGenericAndModuleImportCrossModeTests.cs`（`[Collection("Sequential")]`，三模式同跑、剥离 IL `[编译信息]` 横幅）：

1. `GenericClassInstance_IsAndAsInterface_MatchAcrossModes`：泛型类实现接口后 `is`/`as` 命中、`as` 取到实例并调用方法、未实现类为 false/null；
2. `NonImplementingGenericSpecialization_IsInterfaceFalse`：未实现接口的泛型类（`Crate<int>`/`Crate<string>`）为 false、`as` 为 null（覆盖两个非匹配特化）；
3. `ModuleExportedInterface_IsAndAsAcrossModes`：`iface_lib.old8` 导出接口、主文件选择性导入后 `is`/`as` 三模式一致；
4. `InterfaceDefaultMethod_RemainsCallableAcrossModes`：接口默认方法回退与类自身覆盖（防回归）。

## 4. 测试结果

- 定向：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~InterfaceGenericAndModuleImportCrossModeTests|FullyQualifiedName~InterfaceRuntimeCheckRetainedTests|FullyQualifiedName~InterfaceRetainedTests"` → 14/14 通过。
- 全量（worktree 内）：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --configuration Release` → **2199 通过 / 2 跳过 / 0 失败**。
- `dotnet build Old8Lang.sln -c Release`：0 错误。

## 5. 遗留

- `b is Container<int>`（接口带泛型实参作 `is` 目标，且类写 `implements Container`）：`-f`/`-il` 为 false（解释器按类名精确比对，特化名不匹配），`-vm` 在 `BytecodeVisitor.Expressions.Operation.VisitOperation` 直接抛异常。语法可解析，但三模式都没有实现泛型接口实参判定，属新缺口，未在本批改动（避免改解释器既有语义）。
- 泛型特化类的父类元数据：VM `GenerateSpecializedClass` 仍以 `parentClassName = null` 声明特化类（`class Derived<T> extends Base` 的特化不继承 `Base` 成员表），本批只补接口/Mixin，父类留待后续核实。
- IL 侧模块函数引用模块级变量、命名空间别名展开仍见 Todo 1566。
