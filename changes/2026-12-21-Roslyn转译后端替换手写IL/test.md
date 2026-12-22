# Old8Lang 基于 C# 14 转译与 Roslyn 编译的新一代 `-il` 后端方案 — 测试对标与验收矩阵（Test）

[需求与验收规约](spec.md) · [架构设计](design.md) · [分阶段计划](plan.md) · [任务清单](task.md)

---

## 1. 基线度量快照（Commit `9fa07fd1`，2026-12-21）

| 指标项 | 基线（`9fa07fd1` 手写 Emit） | R0~R4 并存期 | R5 切换后 | R6 终态目标 |
|--------|-------------------------------|--------------|-----------|-------------|
| `Old8Lang.Compiler` 总文件数 / 总行数 | 127 文件 / 42,676 LOC | 双引擎并存 | 双引擎并存 | **R6 实测：73 文件 / 15,740 LOC（非 Roslyn 核心 10 文件 / 1,702 LOC），无手写 Emit 文件** |
| `Old8Lang.Compiler` 含 `System.Reflection.Emit` 文件数 | **105 文件（38,750 LOC）** | 105（冻结禁增） | 105 | **0 文件（R6 实测）** |
| `Old8Lang.Runtime` 含 `System.Reflection.Emit` 文件数 | **260 文件（46,296 LOC）** | 260（冻结禁增） | 260 | **0 文件（R6 实测）** |
| `Old8Lang.VirtualMachine` 含 `System.Reflection.Emit` 文件数 | 12 文件（4,413 LOC） | 12 | 12 | **0 文件（R6-04 实测）** |
| `Conformance` IL 模式契约通过率 | 100%（既有基线） | 逐族点亮追平 | **100%** | **100%** |
| `PersistedIlVerificationGaps` 跳过用例数 | **54 个** | 逐步递减 | **0 个** | **0 个（文件已删除）** |
| `EcmaIlVerificationService`（`ILVerify`）覆盖率 | 2,358 / 2,412（97.8%） | 随点亮递增 | **100%（零豁免）** | **100%（零豁免）** |
| 1,000 次动态编译卸载后残留动态程序集数 | N/A（`DynamicMethod`） | **0** | **0** | **0** |

---

## 2. 四层验证体系设计

### 2.1 第一层：C# 转译快照与源码可读性单测（`Old8Lang.Tests.Backends/Compiler/Roslyn/`）

验证 `CSharpTranspilerVisitor` 对关键边界生成的 C# 14 代码结构干净、符合预期且无冗余装箱：
1. **变量槽分类断言**：验证 `x:int <- 1` 生成原生 `int` 局部变量（无 `object` 装箱）；直线重赋 `x <- 1; x <- "a"` 生成 SSA 多版本强类型局部变量；分支多态重赋生成 `object?` 槽；含 `del x` 生成 `IlDeleteIntrinsics` 守卫，不含 `del` 零守卫代码。
2. **`#line` 行号映射断言**：故意在 `.old8` 第 17 行触发除零（`ZERO_DIVISION_ERROR`）、前置条件失败（`PRECONDITION_ERROR`）或空引用（`NULL_REFERENCE_ERROR`），断言捕获到的异常诊断行号精确等于 `17`。
3. **非 C# `dynamic` 断言**：静态扫描生成的全部 C# 源码，断言**绝对不包含** `dynamic ` 关键字（防止任何开发分支偷懒走 C# DLR 导致语义漂移）。

### 2.2 第二层：双引擎差分对账门禁（`RoslynParityGateTests`）

在 R0 ~ R4 开发期间，复用 `ConformanceRunner` 同时构造 `IlAdapter(IlEngineKind.LegacyEmit)` 与 `IlAdapter(IlEngineKind.RoslynCSharp)`；R6 退役 `LegacyEmit` 后改为与解释器结果及固定契约期望逐项比对：
- 对每一个已点亮的语法/API 族，在**同一输入**下同时运行新旧两个 IL 引擎及解释器，逐项比对：
  - `Status`（`Succeeded` / `CompileError` / `RuntimeError`）与 `ActualStage`；
  - `Stdout` / `Stderr` 精确文本；
  - `ObservedGlobals` 全部回写变量的类型与值；
  - `ObservedFiles` 文件系统副作用；
  - `Diagnostic.ErrorCode` 与 `Diagnostic.Line`；
  - `EcmaIlVerificationService.Verify` 全方法 ECMA-335 零错误。
- 维护只增不减的 `roslyn-lit-suites.json` 已点亮清单：一旦某个语法族宣告点亮，后续任何提交若使该族在 `RoslynCSharp` 下回退，门禁立即失败。

### 2.3 第三层：54 个历史持久化缺口专项清零验收

R5 已清零原 `PersistedIlVerificationGaps` 的 54 个历史 `TypeBuilder` / 泛型 / 模块 / `extern` 缺口用例（`SYN-OOP-001/005/006/007-*`、`SYN-FN-001/004/005-*`、`FILE-IMPORT-005`、`ASYNC-CHAIN-001`、`STAGE2-*`、`STAGE3-*`、`STAGE4-*`、`SYN-MOD-*` 等），并删除 `PersistedIlVerificationGaps.cs` 与 `known-defects.json#persistedIlVerificationGaps`：
- 这些用例现全部在 `RoslynCSharp` 引擎及 `build-dll` 持久化 PE+PDB 管线中编译、执行并通过 `EcmaIlVerificationService`（`ILVerify`）零错误校验，结果与解释器一致。

### 2.4 第四层：内存可回收性、缓存一致性与性能基准门禁

1. **可卸载性测试（`RoslynCollectibleUnloadTests` — 标 `Category=PerformanceSmoke`）**：
   - 循环 1,000 次动态编译并执行含类、闭包、`async` 状态机与异常抛出的 `.old8` 脚本，保留对 `CollectibleIlLoadContext` 的 `WeakReference`；触发 `GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();` 后，断言超过 99% 的历史上下文 `IsAlive == false`，确保无静态根引用泄漏。
2. **缓存安全与失效测试（`RoslynDiskCacheTests`）**：
   - 验证首次编译落盘缓存、二次命中跳过 Roslyn 编译；
   - 验证修改主文件、修改任意二级 `import` 子模块、修改 `-D` 预编译符号、修改 `--perf` 埋点开关时，缓存键 100% 变化并重新编译，绝不执行陈旧产物。
3. **跨模式性能基准（`Old8Lang.Benchmarks`）**：
   - R5 在切换前对比 `LegacyEmit` vs `RoslynCSharp` 的数值密集循环、递归函数、对象方法分派、闭包高频调用、异步流管道 5 类工作负载；R6 删除 `LegacyEmit` 后保留 `RoslynCSharp` 绝对性能基线与编译/卸载基准（`CompileChurnRunner`），并继续运行性能档门禁。

---

## 3. 标准验证命令集

```bash
# 1. 秒级代码规范、单文件 <= 600 行与架构边界自检（每次改动必跑）
python3 tools/dev_check.py

# 2. 运行 Roslyn 后端专项单元测试与双引擎对账套件
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --filter "FullyQualifiedName~Roslyn"
dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~RoslynParity"

# 3. 强制在全量七项目默认门禁下以 Roslyn 引擎执行验收
O8_IL_ENGINE=roslyn python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr

# 4. 性能与内存卸载回归验收
O8_IL_ENGINE=roslyn python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
```

---

## 4. 分阶段实测记录（随 R0 ~ R6 推进逐阶段填写）

### 4.1 阶段 R0 实测记录
- 状态：已完成。
- 实现：`IlEngineKind`/`IlExecutionContext`/`IOld8CompiledModule` 契约；`CompilationOptions.Engine`、`O8_IL_ENGINE` 与 CLI `--il-engine` 切换；`CSharpSourceWriter`（缩进/`#line`/标识符与字面量转义）、`RoslynReferenceCache`、`CollectibleIlLoadContext`、`RoslynCompilerDriver`（诊断带源码行号映射）与最小真实转译器 `CSharpTranspiler`（顶层字段、`ExportGlobals`、`IlDynamicIntrinsics.Add`）；`--dump-csharp`/`--emit-csharp`；`EcmaIlVerificationService` 增加 Roslyn PE 的 ECMA-335 校验路径。默认引擎保持 `LegacyEmit`。
- 实测：
  - `dotnet run --project apps/Old8Lang.App -c Release -- -il <minimal.old8> --il-engine roslyn` 输出 `3`。
  - `RoslynParityGateTests` 5/5 通过（真实 C# 执行与全局回读、生成源码含 `#line`/字段/无 `IlAstBridge`/无 `dynamic`、ILVerify 零错误、默认引擎 LegacyEmit、未支持语法显式报错）。
  - `RoslynCollectibleUnloadTests` 1/1 通过（加载上下文可被 GC 回收）。
  - `NuGetAudit=false python3 tools/dev_check.py` 通过（布局 0 债务、0 警告、Architecture 78/78）。

### 4.2 阶段 R1 实测记录
- 状态：已完成。
- 实现：`VariableSlotPlanner` 三轨变量槽（静态 / SSA / `object?`）与 `del` 守卫；`IlDynamicIntrinsics` 动态算术/比较/切片/复合赋值原语；`IlFastBuiltIns` + `IlBuiltInBridge` 两层内建桥；标量/字符串/集合/解构字面量与基础控制流转译。
- 实测：`RoslynConformanceGateTests` 的 `Lexical`、`ControlFlow`、`Collections` 套件 100% 通过；`RoslynParityGateTests` R1 与解释器输出及全局变量一致；全量 Conformance 2754/2754 通过。

### 4.3 阶段 R2 实测记录
- 状态：已完成。
- 实现：具名/本地函数、lambda、默认/命名/`params`/spread 参数；C# 原生闭包捕获与循环快照；泛型函数与约束、装饰器链、`requires`/`ensures`/`result` 契约转译。
- 实测：`RoslynConformanceGateTests` 的 `Functions` 与契约套件 100% 通过；`RoslynParityGateTests` R2 与解释器输出一致（含 `PRECONDITION_ERROR` / `POSTCONDITION_ERROR`）。

### 4.4 阶段 R3 实测记录
- 状态：已完成。
- 实现：类/继承/`super`/泛型类/嵌套类、接口/`mixin`/属性/`required`/对象初始化器/运算符重载/`invariant`、枚举/`record`/`union` 与 `switch`/`match` 全模式匹配转译。
- 实测：`RoslynConformanceGateTests` 的 `Classes`、`Types`、`PatternsQuery` 套件 100% 通过；`RoslynParityGateTests` R3 与解释器输出一致。

### 4.5 阶段 R4 实测记录
- 状态：已完成。
- 实现：异常体系（联合 catch/`where`/`else`/`finally`）、`using`/`defer`、`async`/`await`/同步与异步生成器、LINQ/推导式/并发、多文件 `import`/`extern`（C P/Invoke 与 C# DLL）/`dsl`/`Gui` 对接，以及 `build-dll` 统一到 Roslyn PE+PDB、`--perf`/`--disasm` 接入。
- 实测：全量 Conformance 2754/2754 通过；`RoslynParityGateTests` R4 覆盖套件通过；持久化 DLL 与独立子进程回归通过。

### 4.6 阶段 R5 实测记录
- 状态：已完成。
- 实现：L1 内存 + L2 磁盘 SHA256 编译缓存（`RoslynCompilationCache`、`--no-cache`、`O8_IL_CACHE_DIR`）；清零 54 个持久化缺口并删除豁免表；新增 1,000 次可回收编译卸载测试；默认引擎切换为 `RoslynCSharp`。
- 实测：
  - `RoslynDiskCacheTests` 5/5 通过；`RoslynCollectibleUnloadTests` 1,000 次卸载测试通过。
  - `RoslynParityGateTests` R5 默认引擎断言通过；全量 Conformance 默认引擎 2754/2754 通过；Backends Roslyn 1764/1764 通过（含性能烟雾 `CapturedDelegate_KnownSignature_DoesNotAllocatePerCall`）。
  - `python3 tools/dev_check.py` 通过；全量默认档门禁见 R6 记录（R6 修复了 Benchmark 工具对 `IlCallable` 的兼容）。

### 4.7 阶段 R6 实测记录
- 状态：全部完成（R6-01 ~ R6-04）。
- 实现：
  - 删除 `Old8Lang.Compiler` 旧手写 Emit 管线（`Visitors/`、`AsyncGeneration/`、`OperationHelpers/`、`Specialization/`、`Linq/`、`Helpers/`、`CodeGeneration/`、`Compilers/`、`CompilationSession`、`CompiledDelegateRegistry`、`GlobalVariableAnalysis*` 等 100+ 文件）；`Compiler` 仅保留 Roslyn 转译入口与诊断/持久化/校验设施。
  - 净化 `Old8Lang.Runtime`：删除 `Compiler/CodeGeneration/LocalManager*.cs`、`CompilerSupport/`、`ContractIlEmitter.cs`、`ContractTypeRegistry.cs`、`GlobalFunctionIlBoundary` 的 IL 发射、`RuntimeGlobals`/`DeletedBindingRuntime`、`TypeInferenceVisitor`/`TypeInferenceEngine`/`GenericTypeResolver` 等；`IGlobalFunction`/`IInstanceMethod` 移除 `GenerateIl` 与 `LocalManager` 参数，260+ 实现文件仅保留解释器/VM 执行与返回类型元数据；原生 extern 改用泛型非托管函数指针调用（`ExternNativeInvoker`），不依赖动态委托类型生成。
  - 退役 `IlEngineKind.LegacyEmit` 与 CLI `--il-engine legacy`；`RoslynParityGateTests` 改为与解释器/固定契约对账。
  - 加固 `BackendAssemblyBoundaryTests.RuntimeAndCompilerSources_DoNotUseIlGeneratorOrLocalManager`：扫描 `Old8Lang.Runtime` 与 `Old8Lang.Compiler` 源码禁止 `System.Reflection.Emit` / `ILGenerator` / `LocalManager`；同步更新 `Docs/ARCHITECTURE.md`、`Docs/CLI_GUIDE.md`、`Docs/MODE_SUPPORT.md`、`Docs/CHANGELOG.md` 及相关文档。
- 实测：
  - `NuGetAudit=false python3 tools/dev_check.py`：布局门禁通过，Debug `-warnaserror` 0 警告 / 0 错误，Architecture 77/77 通过。
  - 全量默认档门禁（`--profile default --configuration Release --gate pr`）：七个项目 7,980 用例全部通过（Parser 1417、Conformance 2755、Runtime 405、Backends 1746、Libraries 170、LanguageServer 925、Integration 562），0 失败 / 0 跳过；`conformance_report` 契约门禁通过（修复 R5 删除豁免表后脚本仍强制要求 `persistedIlVerificationGaps` 字段的遗留问题，现按空列表兼容）。
  - 性能档门禁（`--profile performance --configuration Release --gate strict`）：七个项目 446 用例全部通过（Parser 4、Conformance 74、Runtime 38、Backends 232、Libraries 10、LanguageServer 33、Integration 55），0 失败 / 0 跳过；`CompileChurnAcceptanceTests` 端到端通过（修复 `CompileChurnRunner` 兼容 Roslyn `IlCallable` 闭包与 `Old8LangDynamic_*` 程序集计数）。
  - 审核后 P1 修复回归：
    - `VariableSlotPlanner` 把 lambda 内对顶层变量的赋值并入槽位规划，新增 `R6_LambdaAssigningTopLevelVariable_PromotesSlotToPolymorphic`；
    - `RuntimeGlobalWriter.Write(VariateManager target, ...)` 与生成 `ExportGlobals(target, ...)` 直接回写目标管理器，持久化 `Execute()` 与直接 `IOld8CompiledModule.ExportGlobals(target)` 均已覆盖；
    - L2 缓存键纳入 Compiler/Runtime 模块 MVID 与外部引用大小/时间戳（缓存格式升至 v2），新增外部引用变更失效测试；
    - 持久化 `__PersistedEnsureInstance` / `Execute()` 使用 `System.Threading.Lock` 双重检查保护，新增并发导出初始化测试；
    - 清理 `AwaitInterleavingMatrixTests` / `IlDiagnosticsAndDisassemblyTests` 中已不可达的旧引擎分支，拆分 `CSharpTranspiler.Calls.cs`（600 行 → 259 + 357 行）。
- R6-04（VM 热点 JIT 表达式树迁移与零 Emit 达成）实测记录：
  - 实现：
    - 将 `Old8Lang.VirtualMachine/VM/Jit/CompiledFunctionCompiler.*.cs`（9 个 partial 文件）全部从 `DynamicMethod` + `ILGenerator.Emit` 迁移至 `System.Linq.Expressions` 表达式树编译（保留 `CompiledFunctionBody` 委托契约、内联整数溢出保护、全局槽并发 `Volatile.Read` 刷新、直接调用/方法/动态调用内联等全部优化）；
    - 将 `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs` 的原生 DLL 动态委托生成（`AssemblyBuilder`）替换为复用 `Old8Lang.Runtime.IlSupport.ExternNativeInvoker.Invoke`，达成全解决方案生产代码 `0` 处 `System.Reflection.Emit` / `ILGenerator`；
    - 扩展 `BackendAssemblyBoundaryTests.RuntimeCompilerAndVmSources_DoNotUseIlGeneratorOrLocalManager` 将 `Old8Lang.VirtualMachine` 纳入硬门禁；
    - 新增 `VMCompiledHotPathTests.CompiledHotFunctions_ActuallyPopulateCompiledCacheWithoutFallback` 断言表达式树 JIT 确实命中 `VmCompiledCache.Compiled` 而非回退解释执行。
  - 实测：
    - `NuGetAudit=false python3 tools/dev_check.py`：布局门禁 0 债务，Debug `-warnaserror` 0 警告 / 0 错误，Architecture 77/77 通过；
    - 全量默认档门禁（`--profile default --configuration Release --gate pr`）：七个项目 **7,981 / 7,981** 全部通过（Parser 1417、Conformance 2755、Runtime 405、Backends 1747、Libraries 170、LanguageServer 925、Integration 562），0 失败 / 0 跳过，`conformance_report` 门禁通过；
    - `Old8Lang.Tests.Backends` 性能档（`performance.runsettings`，Release）：**232 / 232** 全部通过（27s），0 失败 / 0 跳过。
