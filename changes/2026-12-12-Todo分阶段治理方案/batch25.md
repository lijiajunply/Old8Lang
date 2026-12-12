# 第二十五批：宿主集合绑定、Vector 原生静态与 IL 乘法溢出（2026-12-13）

## 1. 修复清单

| Todo | 问题 | 处置 |
|---|---|---|
| 637 / 642 | `Csv.WriteCsv`/`WriteCsvFromDictionary`、`TemplateEngine.RenderHtml`/`RenderConfig` 直接强转宿主集合失败 | 新增 `libs/Old8LangLib/HostCollectionConverter`，模块入口按语言值显式转换；非法形态抛带参数名的 `ArgumentException`，由绑定层包装为语言错误 |
| 617 | `Vector.Vector2/3/4/N.Zero`、`VectorN.Unit` 在 IL/VM 不可用 | 解释器/IL/VM 统一解析模块链、别名链与选择性导入的原生类静态成员；VM 模块符号访问与原生接收者调用走 Runtime 原生派发，并排除内联缓存 |
| VectorN | `VectorN(params double[])` 构造无法由多实参调用，零向量 `Normalize` 不可达 | 构造实参统一经 Runtime 原生工厂绑定并传位置信息；零向量 `Normalize` 抛可在语言层捕获的错误 |
| 208 | IL 无注解 `int × int` 溢出按 32 位回绕 | `NumericBinaryOpHelper` 溢出乘积走 `IlDynamicArithmetic.Multiply`；控制流/循环类型分析同步提升类型，避免 IL 栈类型不匹配 |
`API-MOD-VECTOR-STATIC-N1` 的 `KnownDefectLink` 与 `tests/Catalog/known-defects.json` 中 IL/VM 两条登记已删除；严格档已知缺陷由 4 条降为 3 条（`API-STC-TASK002-N1`、`API-STC-TASK004-N1`、`API-STC-THREAD001-N1`）。

## 2. 证据

**Csv / TemplateEngine（三模式）**

- 写入后回读的二维行、字典行与模板变量替换在 `-f`/`-il`/`-vm` 输出一致；空集合与非法形态用例见 `HostCollectionArgumentRegressionTests` 4 例与库级 `CsvTests`/`TemplateEngineTests`。

**Vector 原生类静态成员（三模式）**

- `/tmp` 探针形态（`Vector.Vector2.Zero`、`VectorN.Zero(3)`、`VectorN.Unit(3, 1)`、别名 `V.Vector2.Zero`、选择性导入 `Vector2.Zero`）三模式逐行一致。
- `VectorN(3.0, 4.0, 0.0)` → `(3, 4, 0)`，`Normalize` 后 `(0.6, 0.8, 0)`；零向量 `Normalize` 在三模式均输出 `norm-caught`。
- 回归：`VectorNativeStaticCrossModeTests` 6 例；`ApiVectorModuleConformanceTests` 12 例（含 API-MOD-207 探针改为三模式执行）。

**IL 整数乘法溢出**

- `65536 * 65536` → `4294967296`，`2147483647 * 3` → `6442450941`；边界 `46340²` 保持 `int`，`46341²` 提升；benchmark 形态 `62252062252499000`；类型化函数与索引消费无 IL 栈错误。
- 回归：`IntegerMultiplicationOverflowCrossModeTests` 4 例。

## 3. 提交

- `1cd0996d` Csv/TemplateEngine 集合参数修复（agent 提交 d2895cfe 移植）
- `69cfcf4d` 文档记录
- `778d0c81` Vector 原生类静态成员（agent worktree 提交 da957efa 移植，冲突按 master 的 Mock 分支合并）
- `d9c4abc8` IL 整数乘法溢出按语言语义提升（agent worktree 提交 27a35ce3 移植）
- `3f2f228a` 移除 IL 循环槽位迁移守卫并更新溢出断言（移植回归修复）
- `c81c99c4` 构造函数实参按形参类型装箱或拆箱（门禁发现的无效 IL 修复）
- 移植时**去掉了** worktree 里的 `LocalManager.LoopDepth` 迁移守卫：该守卫让循环内分支汇合的槽位搬运只执行一次，
  但嵌套循环里 `row <- []` 这类每轮重置的变量会因此保留上一轮的值（`NestedGenericTypes_CompilesAndExecutesCorrectly`
  `matrix[0].Length()` 期望 3 实际 6）。去掉后循环入口的 `PrecomputeLoopBodySlots` 仍负责一次性搬运，
  乘法修复不依赖该守卫，全部回归通过。

## 4. 遗留

- 模块命名空间隔离与提升顺序（agent 达到 150 轮上限，worktree 有未验证的 245 行改动，未采纳；后续重派需拆分批次）。
- 泛型类静态方法的调用形态跨模式不一致（`Counter<T>.bump()` IL 可用、VM 方法缺失；`Counter.bump()` 仅解释器可用），见 `changes/Todo.md`。
- `Math.VectorAdd` 等宿主 `double[][]`/`double[]` 参数仍直接强转，待用 `HostCollectionConverter` 收口。
