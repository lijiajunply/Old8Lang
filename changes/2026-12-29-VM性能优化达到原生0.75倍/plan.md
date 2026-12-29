# 实施计划

[需求](spec.md) · [设计](design.md) · [任务](task.md) · [验证](test.md)

> 根据已确认的 **D1（`VmList` 对标 `List<int>` 0.75×）**、**D2（无 GC 写屏障标量紧凑对象）** 与 **D3（`ILGenerator` 提前作为统一发射底座）**，将 `VmIlEmitter` 提前至 P1，避免在 `Expression` 树和 `ILGenerator` 上重复实现 P2–P5。

```text
P0 护栏与止血 ──▶ P1 ILGenerator 底座 ──▶ P2 原生拆箱与溢出 ──▶ P3 原生签名与闭包内联 ──▶ P4 多态 PIC/VTable ──▶ P5 紧凑对象/扁平闭包/VmList 与收口
```

每个阶段独立提交、独立验证，前一级不满足完成条件不进入下一阶段。

## P0 护栏与热路径止血

先建立开关差分安全网，同时清理现有路径中确定性的高成本浪费。

- 搭建 VM 特化开/关差分测试器（对比默认 JIT 与 `VmJitPolicy.Off` 的输出、返回值、错误码、错误类型与行列号）。
- 收缩非用户代码路径的 `Volatile.Read`（普通公开字段读写、`List.Add`、`GetIndex`、`string.Concat` 挪入慢路径）。
- 补齐类构造 JIT 快速路径（对接 `ClassConstructorInlineCache` / 主文件类直构，消除 `InvokeCallByNameFallback` 每次 `new CallFrame`）。
- `CompiledInvokeByName` 接入 `Instruction.CachedGlobalSlot`。
- `HasUpValueLocals` 细化为槽位级 `CapturedLocalMask`。
- 标量/字符串常量直嵌 + 已守卫同类字段直读写 + 字符串拼接快路径 + `MatchDeclaredParameter` 预解析 `ClassMetadata`。

**完成条件**：
- 差分测试零差异，`dev_check.py --tier standard` 通过；
- `StringConcat_2k` 达标（≤ 1.33× C#）；
- `ObjectCreateAndField_10k`、`ObjectFieldAndMethod_20k`、`ClosureCall_8Captures_50k` 较基线提速 ≥ 2×～4×，整体几何平均由 ~0.16× 提升至 ≥ 0.40× C#。

## P1 `DynamicMethod` + `ILGenerator` 发射底座（D3）

建立统一、轻量的直接 IL 发射后端，压低编译耗时并为 P2–P5 提供精确 IL 控制能力。

- 在 `Old8Lang.VirtualMachine/VM/Jit/Emit/` 实现 `CompiledCodeContext` 与 `VmIlEmitter`（按职责拆分 partial 文件，每文件 ≤ 600 行），先做到与 P0 后的 `CompiledFunctionCompiler` 指令集与行为 100% 等价。
- 通过 `VmJitPolicy.UseIlEmitter` 开关执行“新 `VmIlEmitter` vs 旧 `Expression` vs `VmJitPolicy.Off`”三方差分验证。
- 验证跨 VM 复用（只嵌入不可变元数据，不捕获 `VirtualMachine`/`GlobalSlot`）与内存回收无泄漏。
- 验证单小函数编译耗时较当前（~5 ms）下降 ≥ 70%（目标 ≤ 1.0 ms），切为默认发射器。

**完成条件**：
- A8 达标（单函数编译耗时 ≤ 1.0 ms，短脚本与跨 VM 复用不劣化）；
- 全量三方差分零差异，11 场景热执行不劣于 P0。

**停止条件**：若 `VmIlEmitter` 在任一边界指令（守卫模式、闭包读写、模块函数）与 `Off` 存在行为差异，必须修到零差异才允许切换默认。

## P2 局部变量与求值栈原生拆箱 + 原生溢出检查

直接基于 `VmIlEmitter` 打破 24B `VmValue[]` 堆读写与 GC 写屏障瓶颈。

- 实现 `VmLocalTypeAnalyzer`（保守格单调类型流分析，自动排除 `CapturedLocalMask` 槽位、`del` 风险槽位与多类型汇合槽位）。
- 对推导为 `Int`/`Double`/`Bool`/`String` 的局部变量与求值槽声明 CLR 原生局部（驻留寄存器），入口解包一次，慢路径/出口按需写回。
- 整数算术直接发射 `add.ovf`/`sub.ovf`/`mul.ovf`，用 CLR 零热路径开销异常表在冷路径还原精确 `OVERFLOW_ERROR` 与源码行列号。
- 补齐内联后的纯整数常量传播与折叠。

**完成条件**：
- `ArithmeticLoop_50k`、`FunctionCall_8Args_30k` 达到 A1（≤ 1.33× C#）；
- 溢出、`del` 清除注解、混合类型赋值、异常行列号专项回归全绿，差分零差异。

## P3 强类型原生签名入口与闭包/方法链式内联

消灭跨函数与闭包调用的 `RentLocalsBuffer`、`Array.Clear` 与委托间接开销。

- 在 `CompiledFunction` 上生成 0～8 参强类型原生签名委托 `TypedBody`（零 `VmValue[]` 租借），通用 7 参入口改为薄包装。
- 放宽内联白名单：允许主文件类形参（`ReferenceEquals(obj._layout, expectedLayout)` 守卫）与体内的 `CallMethod`/`CallDynamic`（深度上限 3，预算上限 256）。
- 实现局部闭包定值追踪与二级守卫内联（攻克 `ClosureCapturedDelegate_50k`）。
- 实现顶层循环只读全局槽位提升与全局闭包守卫内联（攻克 `ClosureCall_8Captures_50k`）。

**完成条件**：
- `ClosureCall_8Captures_50k`、`ClosureCapturedDelegate_50k` 达到 A2（≤ 1.33× C#）；
- `ObjectFieldAndMethod_20k` 达到 A1（≤ 1.33× C#）；
- 递归保护、并发切换、调试器接管、闭包双向写回回归全绿。

## P4 多态内联缓存（PIC）与类方法 VTable

解决面向对象多态分派成本。

- 扩展 `CallSiteFeedback` 收集 2～4 种稳定接收者 `ClassInstanceLayout`，对热点多态调用点触发基于 `VmIlEmitter` 的低成本二次特化，发射 2～4 路守卫内联/原生直调链（PIC）。
- 在 `ClassInstanceLayout` 构建扁平 `VTable` 与 `TypedVTable`，>4 态及动态多态走 O(1) 槽位直调。
- 结合 P3 对包装函数（如 `invokeScore`）的内联，打通 `PolymorphicDispatch_10k`。

**完成条件**：
- `PolymorphicDispatch_10k` 达到 A1（≤ 1.33× C#）；
- 5 态以上高多态、跨模块继承、方法覆盖、私有/受保护权限校验回归全绿。

## P5 存储层特化（紧凑对象 / 扁平闭包 / `VmList`）与验收收口

攻克最后三个分配敏感场景并完成全量门禁验收。

- **P5a 无 GC 写屏障标量紧凑对象（D2）**：瘦身 `BytecodeObjectInstance` 基类（2 引用字段 32B），落地 `InlineInt1..4BytecodeObjectInstance`（40B/48B，零写屏障）及 `VmIlEmitter` 构造/字段直发，验收 `ObjectCreateAndField_10k`（A3：≤ 1.33× C#，≤ 40 B/对象）。
- **P5b 只读捕获闭包扁平化**：编译期只读捕获分析 + `SingleIntClosureValue`（~40B），验收 `ClosureCreateAndCall_10k`（A4：≤ 1.33× C#，≤ 88 B/次）。
- **P5c 同构存储列表 `VmList`（D1）**：落地 `VmList`（`Empty`/`Int`/`Double`/`Object` 单向降级状态机）、全仓 ~72 处 `List<object?>` 分支与宿主互操作边界适配、以及 `VmIlEmitter` 内联 `int[]` 直访，验收 `CollectionList_10k`（A5：≤ 1.33× C# `List<int>`，≤ 20 B/元素）。
- **P5d 收口验收**：
  - 跑连续 3 轮 `--cross-mode-report`、`--vm-report-quick`、`--vm-tiering` 与 `python3 tools/dev_check.py --tier full`；
  - 补齐核心场景的粗阈值分配/性能冒烟用例（`PerformanceSmoke`）；
  - 记录最终实测到 `test.md`，同步关键验收结论到 `task.md`，按需更新 `Docs/PERFORMANCE_GUIDE.md`（不把内部实现细节写入 `Docs/CHANGELOG.md`）。

**完成条件**：A1–A10 全部满足；未达标项如实记录，不下调验收标准。

## 回滚策略

- P0–P4 所有新路径均受 `VmJitPolicy` 开关控制（`UseIlEmitter`、`EnableTypedSpecialization`、`EnablePic`），关闭即退回上一稳定形态，`VmJitPolicy.Off` 退回纯字节码解释。
- P5 的紧凑对象与 `VmList` 各自作为独立子提交（P5a/P5b/P5c），均保留基类/慢路径兼容，支持按子阶段独立 `git revert`；不改动 `.o8c` 序列化格式，无持久化数据迁移回滚风险。
