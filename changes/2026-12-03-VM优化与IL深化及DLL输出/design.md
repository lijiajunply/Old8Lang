# Design: VM 性能优化、IL 深化利用与 CLI DLL 输出

## 1. 程序集边界规划

严格遵守仓库分层约束（`App/Hosting → 后端 → Runtime → Syntax → Core`）：
- `Old8Lang.Runtime`：
  - `Bytecode/Core/OpCode.cs`：新增超级指令枚举值（`0xE0–0xEF` 区间）。
  - `Bytecode/Core/Instruction.cs`：新增 `internal object? InlineCache` 通用内联缓存槽，更新序列化与反汇编支持。
  - `Bytecode/Metadata/ClassMetadata.cs` 与 `BytecodeObjectInstance.cs`：字段槽位表 `ResolvedFieldTable`、方法分派表与 `VmValue[]` 字段槽位存储（保留 `Fields` 字典兼容视图）。
  - `Compiler/CodeGeneration/LocalManager.cs`：新增持久化模式上下文（`IsPersistedAssemblyMode`、`PersistedTypeBuilder`、静态方法/字段注册表）。
  - `InstanceMethods/Core/IlFastCollectionHelper.cs`：轻量静态集合 Helper，供 IL 模式直接调用避免 `IlValueBridge` 包装。
- `Old8Lang.VirtualMachine`：
  - `Bytecode/Optimization/BytecodeOptimizer.cs`（及各 Pass）：常量折叠、死代码消除、窥孔优化/超级指令融合、局部槽位压缩。
  - `VM/VirtualMachine.Core.cs` 与 `Instructions/`、`Helpers/`：主循环内联超级指令与 `Div`/`Neg`，接入字段/方法/调用/内建实例方法内联缓存。
- `Old8Lang.Compiler`：
  - `Visitors/` 与 `OperationHelpers/`：Match 原生 IL 编译、Lambda 目标类型推断、集合元素类型推断、异步函数推断消费、扩展方法原生 IL 编译。
  - `Persistence/`：`PersistedIlCompiler`、`DllCompilationOptions`、`DllCompilationResult`、`PersistedClosureHelper`、`RuntimeConfigGenerator`。
  - `Verification/` & `IlDisassembler.cs`：增强反汇编与诊断输出。
- `Old8Lang.App`：
  - `Commands/BuildDllCommand.cs`（`build-dll` / `-dll`）与 `Program.cs` / `HelpCommand.cs` / `CompilerCommand.cs` / `RunCommand.cs`。

## 2. 关键设计细节

### 2.1 VM 字节码优化与安全重映射
- 所有优化 Pass 在 `BytecodeCompiler.Compile` 末尾针对每个 `FunctionMetadata` 执行。
- 引入 `JumpTargetTracker`：收集所有跳转指令目标（`Jump`/`JumpIfFalse`/`JumpIfTrue`/`JumpIfNotNull`/新融合跳转）及 `ExceptionTable` 中全部边界（`TryStart`/`TryEnd`/`CatchStart`/`CatchEnd`/`FinallyStart`/`FinallyEnd`）。
- 任何多指令合并/消除不得跨越受保护的跳转或异常边界。
- 每次删改指令后统一构建 `oldIndex -> newIndex` 映射表，原子更新所有跳转操作数与 `ExceptionTable` 索引。

### 2.2 VM 字段槽位与内联缓存
- `ClassMetadata` 惰性构建 `FieldLayout`（继承链 + Mixin 展平后的字段槽位数组 `FieldSlotInfo[]` 和 `Dictionary<string, int> NameToSlot`）及 `MethodDispatchTable`（展平后的 `Dictionary<string, FunctionMetadata>`）。
- `BytecodeObjectInstance` 持有 `VmValue[]? SlotValues`（按 `FieldLayout` 分配）并按需与 `Fields` 同步，常规 `GetField`/`SetField` 命中单态 IC（`FieldInlineCache`）时直接通过 `SlotValues[slot]` 零装箱读写；仅非 `Public` 字段或类型校验必要时做轻量校验，消除运行期 LINQ 与模块遍历。
- `CallMethod` 命中单态 IC（`MethodInlineCache`）时直接复用零分配栈上快速调用路径，跳过参数数组两次分配。
- `CallNative` 与 `InvokeTypeMethod` 使用 `Instruction.InlineCache` 缓存解析结果（按接收者类型与参数个数），跳过反射属性探测与重载 LINQ 匹配。

### 2.3 IL 持久化程序集（PersistedAssemblyBuilder）
- .NET 10 提供 `System.Reflection.Emit.PersistedAssemblyBuilder`，支持通过 `GenerateMetadata(out BlobBuilder ilStream, out BlobBuilder mappedFieldData)` + `ManagedPEBuilder` 生成包含完整 PE 头与可选 `EntryPoint` 的 `.dll`。
- 与 `DynamicMethod` 共享 `CompilerVisitor` 核心逻辑：
  - `LocalManager` 提供统一辅助：在内存模式下创建 `DynamicMethod`，在持久化模式下通过 `PersistedTypeBuilder.DefineMethod(...)` 创建 `public static MethodBuilder`；
  - 顶层跨函数变量在持久化模式下映射到 `PersistedTypeBuilder.DefineField(..., FieldAttributes.Private | FieldAttributes.Static)`，通过 `Ldsfld`/`Stsfld` 读写；
  - Lambda/闭包在持久化模式下生成显示类（含捕获字段与实例方法）或静态方法（无捕获时），通过 `Ldftn` + `Newobj(Func/Action)` 创建原生 .NET 委托；
  - 异步/生成器状态机在持久化模式下直接定义在 `local.DynamicModule`（即持久化 `ModuleBuilder`）中。
- 生成 `<AssemblyName>.runtimeconfig.json`（指向 `Microsoft.NETCore.App` 10.0.0）与 `<AssemblyName>.deps.json`，并在 `--copy-runtime`（默认开启）时复制 `Old8Lang.Runtime.dll` 等运行期程序集至输出目录。
