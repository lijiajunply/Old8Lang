# Plan & Tasks: VM 性能优化、IL 深化利用与 CLI DLL 输出

## 阶段划分（全部已完成 ✅）

1. **阶段 1：VM 编译期优化与超级指令（3.1 前半）**
   - [x] 定义超级指令 `OpCode`（`0xE0–0xEE` 共 15 条：`IncLocal`, `DecLocal`, `AddLocalConst`, `SubLocalConst`, `AddLocals`, `SubLocals`, `MulLocals`, `BranchIfNotEqual`, `BranchIfEqual`, `BranchIfGreaterEqual`, `BranchIfGreater`, `BranchIfLessEqual`, `BranchIfLess`, `LoadLocalAddStore`, `AddLocalConstStore`）并更新序列化/反汇编。
   - [x] 实现 `BytecodeOptimizer`（常量折叠、死代码消除、窥孔优化与超级指令融合、局部变量槽位压缩），保证跳转、Defer 与异常表偏移精确重映射。
   - [x] 在 `ExecuteFrameLoop` 内联分发超级指令与 `Div`/`Neg`（并修复 `DivideByZeroException` 替换后 `throw ex;` 遗漏）。
   - [x] 单元测试（`BytecodeOptimizerTests` 5/5）覆盖优化遍与字节码往返序列化，`run_vm_tests.sh` 80/80 通过。

2. **阶段 2：VM 内联缓存与热点治理（3.1 后半）**
   - [x] 在 `Instruction` 增加 `InlineCache`，新增 `InlineCaches.cs`（`FieldAccessInlineCache`、`MethodCallInlineCache`、`BuiltinMethodInlineCache`、`NativeCallInlineCache`）。
   - [x] 在 `ExecuteFrameLoop` 内联 `LoadThis`/`GetField`/`SetField` 单态/多态命中热路径；在 `CallMethod` 接入零分配栈上快速调用路径与内建方法 IC；在 `CallNative` 接入单重载 IC。
   - [x] 在 `VMModePerformanceBenchmarks` 新增对象字段/方法调用基准；在 `VMPerformanceSmokeTests` 新增 2 项冒烟用例并收紧耗时与分配基线阈值。

3. **阶段 3：IL 减少回退与增强类型推断（3.2 前半）**
   - [x] `Match` 常见模式（`Wildcard`/`VariableBinding`/`Value`/`Range`/`TypeMatch` 及守卫条件）直编原生 IL，消除 `IlMatchRegistry` 回退。
   - [x] 新增 `IlFastCollectionHelper` 轻量化静态集合 Helper，在 `DotOperatorILHelper` 优先直调，跳过 `IlNativeCollectionBridge` 包装。
   - [x] 异步函数接入 `TypeInferenceEngine` 参数类型推断；Lambda 接入 `ExpectedLambdaParamTypes` 反向目标类型推断。
   - [x] 新增 `IlEnhancementsTests` 4/4 通过，`run_compiler_tests.sh` 155/155 通过。

4. **阶段 4：IL 工具链与诊断完善（3.2 后半）**
   - [x] 增强 `IlDebugMap` 与 `-il`：`IL Compile Time` 耗时统计、`--disasm-all` 与 `--disasm-filter <名称>`。
   - [x] `run` 命令支持 `--mode <il|f|vm|s>` 与 `-vm`。

5. **阶段 5：IL 持久化 CLI DLL 编译器与端到端测试（3.3）**
   - [x] 基于 .NET 10 `PersistedAssemblyBuilder` + `ManagedPEBuilder` 实现 `PersistedIlCompiler`、`DllCompilationOptions` 与 `PersistedAssemblyHelper`，与 `CompilerVisitor` 共享核心 IL 生成。
   - [x] 解耦 `RuntimeGlobals`（转静态字段）、`CompiledDelegateRegistry`（转静态方法/显示类委托）、`RuntimeConstantRegistry`（标准库走 `StandardLibraryILHelper.InvokeClrStaticMethod`）与临时 `AssemblyBuilder`（状态机复用持久模块）；实现 ECMA-335 `System.Runtime` 引用规范化、`.runtimeconfig.json` / `.deps.json` 生成与运行期依赖复制。
   - [x] 在 `Old8Lang.App` 新增 `build-dll`（别名 `-dll`/`compile-dll`）命令并注册到 `Program.cs`。
   - [x] 新增 `CliDllCompilationTests` 5/5 全部通过（`AssemblyLoadContext`、独立 `dotnet` 子进程、标准库调用、C# 项目引用互操作与 `build-dll` CLI 端到端测试）。

6. **阶段 6：全量回归、文档同步与收尾**
   - [x] 运行全量 `dotnet test Old8Lang.Tests`（7,452/7,452 通过，0 失败，含 `Architecture` 与 `PerformanceSmoke`）。
   - [x] 运行四大 Shell 测试套件（Syntax 91/91、Compiler 155/155、VM 80/80、Interpreter 187/188 其中唯一失败项为既有的硬编码时间戳断言并已记入 `Todo.md`）。
   - [x] 同步更新 `Docs/CLI_GUIDE.md`、`Docs/CHANGELOG.md`、`changes/Todo.md` 与 `test.md`。
