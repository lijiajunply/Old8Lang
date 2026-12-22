# Old8Lang 基于 C# 14 转译与 Roslyn 编译的新一代 `-il` 后端方案 — 测试对标与验收矩阵（Test）

[需求与验收规约](spec.md) · [架构设计](design.md) · [分阶段计划](plan.md) · [任务清单](task.md)

---

## 1. 基线度量快照（Commit `9fa07fd1`，2026-12-21）

| 指标项 | 基线（`9fa07fd1` 手写 Emit） | R0~R4 并存期 | R5 切换后 | R6 终态目标 |
|--------|-------------------------------|--------------|-----------|-------------|
| `Old8Lang.Compiler` 总文件数 / 总行数 | 127 文件 / 42,676 LOC | 双引擎并存 | 双引擎并存 | **≤ 30 文件 / ≤ 8,500 LOC** |
| `Old8Lang.Compiler` 含 `System.Reflection.Emit` 文件数 | **105 文件（38,750 LOC）** | 105（冻结禁增） | 105 | **0 文件** |
| `Old8Lang.Runtime` 含 `System.Reflection.Emit` 文件数 | **260 文件（46,296 LOC）** | 260（冻结禁增） | 260 | **0 文件** |
| `Old8Lang.VirtualMachine` 含 `System.Reflection.Emit` 文件数 | 12 文件（4,413 LOC） | 12 | 12 | **0（完成 R6-04 后）或 ≤ 12** |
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

在 R0 ~ R4 开发期间，复用 `ConformanceRunner` 同时构造 `IlAdapter(IlEngineKind.LegacyEmit)` 与 `IlAdapter(IlEngineKind.RoslynCSharp)`：
- 对每一个已点亮的语法/API 族，在**同一输入**下同时运行新旧两个 IL 引擎及解释器，逐项比对：
  - `Status`（`Succeeded` / `CompileError` / `RuntimeError`）与 `ActualStage`；
  - `Stdout` / `Stderr` 精确文本；
  - `ObservedGlobals` 全部回写变量的类型与值；
  - `ObservedFiles` 文件系统副作用；
  - `Diagnostic.ErrorCode` 与 `Diagnostic.Line`；
  - `EcmaIlVerificationService.Verify` 全方法 ECMA-335 零错误。
- 维护只增不减的 `roslyn-lit-suites.json` 已点亮清单：一旦某个语法族宣告点亮，后续任何提交若使该族在 `RoslynCSharp` 下回退，门禁立即失败。

### 2.3 第三层：54 个历史持久化缺口专项清零验收

针对 [PersistedIlVerificationGaps.cs](../../tests/Old8Lang.Tests.Conformance/Infrastructure/PersistedIlVerificationGaps.cs) 中登记的 54 个历史 `TypeBuilder` / 泛型 / 模块 / `extern` 缺口用例（`SYN-OOP-001/005/006/007-*`、`SYN-FN-001/004/005-*`、`FILE-IMPORT-005`、`ASYNC-CHAIN-001`、`STAGE2-*`、`STAGE3-*`、`STAGE4-*`、`SYN-MOD-*` 等）：
- 建立专项回归测试 `PersistedGapResolutionTests`：逐条验证在 `RoslynCSharp` 引擎及 `build-dll` 独立子进程 `dotnet <out.dll>` 下均能成功编译、通过 `ILVerify` 并输出与解释器完全一致的结果。

### 2.4 第四层：内存可回收性、缓存一致性与性能基准门禁

1. **可卸载性测试（`RoslynCollectibleUnloadTests` — 标 `Category=PerformanceSmoke`）**：
   - 循环 1,000 次动态编译并执行含类、闭包、`async` 状态机与异常抛出的 `.old8` 脚本，保留对 `CollectibleIlLoadContext` 的 `WeakReference`；触发 `GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();` 后，断言超过 99% 的历史上下文 `IsAlive == false`，确保无静态根引用泄漏。
2. **缓存安全与失效测试（`RoslynDiskCacheTests`）**：
   - 验证首次编译落盘缓存、二次命中跳过 Roslyn 编译；
   - 验证修改主文件、修改任意二级 `import` 子模块、修改 `-D` 预编译符号、修改 `--perf` 埋点开关时，缓存键 100% 变化并重新编译，绝不执行陈旧产物。
3. **跨模式性能基准（`Old8Lang.Benchmarks`）**：
   - 对比 `LegacyEmit` vs `RoslynCSharp` 在数值密集循环、递归函数、对象方法分派、闭包高频调用、异步流管道 5 类工作负载下的执行耗时与 GC 分配字节数，要求运行期吞吐不低于 `LegacyEmit` 基线。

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
- 状态：待执行。

### 4.3 阶段 R2 实测记录
- 状态：待执行。

### 4.4 阶段 R3 实测记录
- 状态：待执行。

### 4.5 阶段 R4 实测记录
- 状态：待执行。

### 4.6 阶段 R5 实测记录
- 状态：待执行。

### 4.7 阶段 R6 实测记录
- 状态：待执行。
