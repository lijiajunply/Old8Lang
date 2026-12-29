# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [验证](test.md)

当前进度：**方案已定稿（D1–D3 已确认），待开工执行 P0**。基线提交 `d78c710b`（10 项计算/OOP/闭包/集合场景几何平均约 C# 的 0.16×，`ExceptionTryCatch_10k` 已达 2.26×）。

> 注：按根 `.gitignore` 规则，性能类 change 的 `test.md` 不入库，各阶段验收结论须同步回写本文件。

## 评审与决策（2026-12-29 已确认）

- [x] **D1 已确认（选 A）**：引入同构存储策略 `VmList`（初始 `int[]`/`double[]`，遇异构元素自动降级 `object?[]`），`CollectionList_10k` 对标 C# `List<int>` 的 0.75×
- [x] **D2 已确认（选 A）**：瘦身 `BytecodeObjectInstance` 基类，新增无 GC 写屏障纯标量紧凑子类（`InlineInt1..4BytecodeObjectInstance`）
- [x] **D3 已确认（选 A）**：纳入 `DynamicMethod` + `ILGenerator`（`VmIlEmitter`）并提前至 P1 作为统一发射底座
- [x] 确认验收标准 A1–A10（不下调）

## P0 护栏与热路径止血

- [ ] P0-01 新增 VM 特化开/关差分测试护栏（对比默认 JIT 与 `VmJitPolicy.Off` 的输出、返回值、错误码、错误类型与行列号）
- [ ] P0-02 收缩非用户代码路径的 `Volatile.Read`（普通公开字段读写、`List.Add`、`GetIndex`、`string.Concat` 挪入慢路径）
- [ ] P0-03 补齐类构造 JIT 快速路径（对接 `ClassConstructorInlineCache` / 主文件类直构，消除 `InvokeCallByNameFallback` 的 `new CallFrame`）
- [ ] P0-04 `CompiledInvokeByName` 接入 `Instruction.CachedGlobalSlot`，消除按名全局调用的字典查找
- [ ] P0-05 将 `HasUpValueLocals` 细化为槽位级 `CapturedLocalMask`
- [ ] P0-06 标量/字符串常量直嵌 + 已守卫同类字段直读写 + 字符串拼接快路径
- [ ] P0-07 `MatchDeclaredParameter` 预解析 `ClassMetadata`，移除热路径 `_classByName` 字典查询
- [ ] P0-08 阶段验收：差分零差异、`dev_check.py --tier standard` 通过、`StringConcat_2k` 达标、复测 11 场景并记录收益

## P1 `DynamicMethod` + `ILGenerator` 发射底座（D3）

- [ ] P1-01 在 `Old8Lang.VirtualMachine/VM/Jit/Emit/` 实现 `CompiledCodeContext`（只存不可变元数据，不捕获 VM/GlobalSlot）
- [ ] P1-02 实现 `VmIlEmitter`（分拆 `LocalsAndTypes`、`ArithmeticAndBranches`、`CallsAndInlining`、`ObjectsAndCollections`，每文件 ≤ 600 行）对齐 P0 指令集
- [ ] P1-03 接入 `VmJitPolicy.UseIlEmitter` 开关，执行“新 `VmIlEmitter` vs 旧 `Expression` vs `VmJitPolicy.Off`”三方全量差分
- [ ] P1-04 验证跨 VM 共享复用与 `DynamicMethod` GC 可回收性
- [ ] P1-05 测量单函数编译耗时与端到端冷启动，确认达到 A8（≤ 1.0 ms，降 ≥ 70%）后切换默认并清理冗余旧代码

## P2 局部变量与求值栈原生拆箱 + 原生溢出检查

- [ ] P2-01 实现 `VmLocalTypeAnalyzer` 局部与栈槽位类型流分析（保守排除 `CapturedLocalMask`、`del` 风险与多类型汇合）
- [ ] P2-02 在 `VmIlEmitter` 中为纯 `int`/`double`/`bool`/`string` 局部生成 CLR 原生局部，消除循环内 `VmValue[]` 读写与 GC 写屏障
- [ ] P2-03 整数算术改用 `add.ovf`/`sub.ovf`/`mul.ovf` + CLR 零热路径开销异常表，冷路径还原精确 `OVERFLOW_ERROR` 与源码行列号
- [ ] P2-04 补齐内联后纯整数常量传播与折叠
- [ ] P2-05 补充 `del`、溢出、混合类型、异常行号与跨 VM 共享专项回归
- [ ] P2-06 阶段验收：`ArithmeticLoop_50k`、`FunctionCall_8Args_30k` 达到 A1（≤ 1.33× C#）

## P3 强类型原生签名入口与闭包/方法链式内联

- [ ] P3-01 为 0～8 参符合条件的函数/方法生成强类型原生签名 `TypedBody`（零 `RentLocalsBuffer`/`Array.Clear`），通用入口改为薄包装
- [ ] P3-02 放宽内联白名单支持主文件类形参（`ReferenceEquals(obj._layout, expectedLayout)` 守卫）与体内 `CallMethod`/`CallDynamic`
- [ ] P3-03 实现局部闭包定值追踪与二级守卫内联（攻克 `ClosureCapturedDelegate_50k`）
- [ ] P3-04 实现顶层循环只读全局槽位提升与全局闭包守卫内联（攻克 `ClosureCall_8Captures_50k`）
- [ ] P3-05 补充递归深度保护、并发切换、调试器接管、闭包双向写回回归
- [ ] P3-06 阶段验收：`ClosureCall_8Captures_50k`、`ClosureCapturedDelegate_50k` 达到 A2，`ObjectFieldAndMethod_20k` 达到 A1

## P4 多态内联缓存（PIC）与类方法 VTable

- [ ] P4-01 扩展 `CallSiteFeedback` 收集 2～4 态稳定接收者 `ClassInstanceLayout`，触发低成本二次特化生成 PIC 守卫链
- [ ] P4-02 在 `ClassInstanceLayout` 构建扁平 `VTable` 与 `TypedVTable`，>4 态与动态多态走 O(1) 直调
- [ ] P4-03 补充 5+ 态高多态、跨模块继承、方法覆盖、私有/受保护方法访问控制回归
- [ ] P4-04 阶段验收：`PolymorphicDispatch_10k` 达到 A1（≤ 1.33× C#）

## P5 存储层特化与验收收口（D1 / D2）

- [ ] P5-01 （D2）瘦身 `BytecodeObjectInstance` 基类（下沉 `FieldSlots`、复用 `Layout.Class`），落地 `InlineInt1..4BytecodeObjectInstance`（40B/48B 无 GC 写屏障）与 `VmIlEmitter` 直构/直访，验收 `ObjectCreateAndField_10k`（A3：≤ 1.33× C#，≤ 40 B/对象）
- [ ] P5-02 落地只读捕获闭包分析与 `SingleIntClosureValue` 扁平对象，验收 `ClosureCreateAndCall_10k`（A4：≤ 1.33× C#，≤ 88 B/次）
- [ ] P5-03 （D1）在 `Old8Lang.Runtime` 落地 `VmList`（`Empty`/`Int`/`Double`/`Object` 同构与单向降级状态机）
- [ ] P5-04 （D1）适配 VM 内全部 ~72 处 `List<object?>` 分支与宿主互操作边界，补充异构写入降级、切片、拼接、并发、反射互操作回归
- [ ] P5-05 （D1）在 `VmIlEmitter` 中为 `ExactVmList` 内联 `int[]` 直访 `Add`/`GetIndex`/`Count`，验收 `CollectionList_10k`（A5：≤ 1.33× C# `List<int>`，≤ 20 B/元素）
- [ ] P5-06 全量 3 轮 `--cross-mode-report`、`--vm-report-quick`、`--vm-tiering`、`dev_check.py --tier full` 验收（A1–A10）
- [ ] P5-07 补充核心场景 `PerformanceSmoke` 分配/性能粗阈值用例，同步最终验收结论到本文件，按需更新 `Docs/PERFORMANCE_GUIDE.md`
