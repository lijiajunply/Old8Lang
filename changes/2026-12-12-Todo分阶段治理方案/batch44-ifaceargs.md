# 第四十四批：`is`/`as` 目标接口名带泛型实参（2026-12-13）

## 1. 契约裁决

`b is Container<int>` / `b as Container<int>`（类声明 `implements Container`）**只按接口名 `Container`
参与运行时判定，泛型实参不参与检查**。理由：

- 运行时不保留实现处的类型实参信息：类只登记 `implements Container`（语法也不接受 `implements Container<T>`）；
- 与 `implements Container`（不带实参）的既有语义兼容，避免为三种模式新增实参记录与一致化成本；
- 未发现低成本可精确判定的实现处实参保留路径。

因此三模式契约：

| 场景 | `is Container<int>` | `as Container<int>` |
|---|---|---|
| 类实现 `Container` | `true` | 原实例（非 null） |
| 类未实现 | `false` | `null` |
| `is not Container<int>` | 与 `is` 相反 | — |
| 非接口泛型目标（`Box<int>`） | `false` | `null`（实参不参与判定） |

## 2. 修复清单

| 后端 | 改动 |
|---|---|
| 解释器 | `InterpreterVisitor.Expressions` 的 `is` / `is not` / `as` 分支新增 `GenericInstanceExpression` 目标识别：基名在作用域中解析为 `IsInterface` 的 `TypeTemplate` 时，用基名（`Container`）而非求值表达式；非接口泛型目标保持原路径 |
| IL | `TypeCheckILHelper`：`IsInterfaceTypeName` 同时查 `ClassVar`（非泛型接口）与 `GenericClasses`（泛型接口不生成 CLR 类型）。`is`/`is not` 对泛型实参目标与「已知接口名但无 CLR 类型」走 `IlInterfaceRegistry` 判定；`as` 走 `CastTo`；非接口泛型实参目标的 `as` 统一返回 null（此前 IL 返回原值，与解释器不一致） |
| VM | `BytecodeVisitor.Expressions.Operation`：消除 `ResolveTypeOperandName`/`as` 对 `GenericInstanceExpression` 的裸异常。接口目标（含泛型接口，`_interfaceTemplates` + `GenericClasses` 识别）的 `as` 改为 `Dup/IsType/JumpIfFalse` 序列，不再依赖 `Cast` 的「已知类型名」兜底（泛型接口没有字节码接口元数据，原先会把原值当结果返回）；非接口泛型目标 `is` 恒 false、`as` 恒 null |

改动文件：

- `Old8Lang.Interpreter/Visitors/InterpreterVisitor.Expressions.cs`
- `Old8Lang.Compiler/OperationHelpers/TypeCheckILHelper.cs`
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Expressions.Operation.cs`
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/InterfaceGenericArgumentTargetCrossModeTests.cs`（新增 3 例）

## 3. 探针（/tmp/b44-iface/main.old8）

`interface Container<T> { func get() -> T }`，`class Box implements Container`，`class Other` 不实现。

| 输出行 | 修复前 -f | 修复前 -il | 修复前 -vm | 修复后三模式 |
|---|---|---|---|---|
| `b is Container<int>` | false | false | **裸异常**（右操作数为 GenericInstanceExpression） | true |
| `c <- b as Container<int>`；`c == null` | true | false | （未执行） | false |
| `o is Container<int>` | false | false | （未执行） | false |
| `d <- o as Container<int>`；`d == null` | true | false | （未执行） | true |

补充探针（`/tmp/b44-iface/`）：

- `probe2.old8`（泛型类 `Box<T> implements Container` + 普通类 `PlainBox implements Container`）：
  `is Container` / `is Container<int>` 均为 true、`is Box<int>` 为 false、`as Container` 非 null，三模式一致。
- `probe3.old8`：`b is Container`（无实参、泛型接口）修复前 IL 为 false，现三模式 true。
- `probe4.old8`（非接口泛型目标）：`is Box<int>` false、`as Box<int>` null，修复前三模式分别为
  false/true（-f）、false/false（-il）、异常；现三模式一致。

## 4. 测试结果

- 定向：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~InterfaceGenericArgumentTargetCrossModeTests|FullyQualifiedName~InterfaceGenericAndModuleImportCrossModeTests"` → 7/7 通过。
- 相关面：`--filter "FullyQualifiedName~Interface|~TypeCheck|~IsOperator|~AsOperator|~Generic"` → 172/172 通过。
- 默认档（`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`）：
  Parser 965、Conformance 996、Runtime 212、Backends 2287 通过 / 2 跳过 / 0 失败。
  Libraries / LanguageServer / Integration 三项为 `InfrastructureError`：主工作区有并发代理正在改
  `Old8Lang.Runtime/AST/Expression/AnyValues/TypeTemplate.cs`（`error CS0165 ownMapping`），与本批文件无关。
- `dotnet build Old8Lang.sln -c Release`（并发改动出现前）：0 错误。

## 5. 遗留

- 泛型类模板名判定：`Box<int>(5) is Box` 解释器为 true，IL/VM 为 false（CLR/字节码特化名 `Box_int` / `Box$int`）。
  属既有缺口，本批只处理接口目标，未改动。
- VM 模块导入泛型接口符号：`import { Container } from "./mod"`（`interface Container<T>`）报
  `IMPORT_ERROR: 未找到符号 'Container'`；非泛型模块接口（批次 41 路径）正常，回归未受影响。
- `Container<int>` 的泛型实参不做任何精确判定（按本批裁决），后续若要精确化需先在三个后端保留实现处实参。
