# 全局待办清单（Todo）

记录在各开发任务测试中发现的、与当次任务范围无关的遗留问题与后续待办。

## 函数规约与类型不变量审查发现（2026-12-21）

- [ ] **`ContractIlEmitter` / `ContractTypeRegistry` 仍位于 `Old8Lang.Runtime`，与程序集边界约定有张力**
  - **来源**：函数规约与类型不变量实现审查；`ContractIlEmitter.cs` 直接使用 `System.Reflection.Emit`，`ContractTypeRegistry` 为 IL 编译期类型映射。
  - **现象**：当前未触犯 `BackendAssemblyBoundaryTests`，但 `DEVELOPMENT_WORKFLOW.md §4.1` 约定 IL 生成逻辑应归 `Old8Lang.Compiler`；现因 `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` 仍在 Runtime 发射 IL 而暂留。
  - **待办**：随 `ClassInitRuntimeExtensions` 一起将契约 IL 发射与类型登记迁入 `Old8Lang.Compiler`，并同步更新三后端引用与架构测试。

## Todo 存量修复复验中发现（2026-12-21）

- [ ] **VM：返回嵌套闭包写回外层共享变量时运行期按 null 处理**
  - **来源**：T23 IL 嵌套块闭包验证使用的 `make(seed)` 双返回闭包探针（`outer <- make(0); first <- outer(); first()`）。
  - **现象**：解释器输出 `122232`；基线 IL 旧快照语义为 `112112`（随 T23 共享写回修复后 IL 亦为 `122232`）；VM 运行时报 `INVALID_OPERATION_ERROR 无法对类型 Null 和 Int 执行加法`（`state <- state + 1`）。已在基线 `deec2a8b` 上复现 VM 同样失败，属既有 VM 闭包写回缺口，未在本次 T23（IL）范围内顺手修改。
  - **待办**：排查 VM 返回的嵌套闭包在第二次调用外层闭包后捕获单元初始化/共享路径，补三模式回归。
