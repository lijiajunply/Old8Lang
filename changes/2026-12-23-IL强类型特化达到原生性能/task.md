# 任务清单

[需求](spec.md) · [设计](design.md) · [计划](plan.md) · [验证](test.md)

当前进度：评审通过，P0、P1 完成；P2 功能完成，FunctionCall_8Args 未达 A1，待维护者决定后进入 P3。

## 评审

- [x] 确认 [spec.md §4](spec.md#4-已确认的行为变化) 的 D1、D2、D3（2026-12-23 用户接受）
- [x] 确认验收标准 A1~A9（不下调）

## P0 语义护栏

- [x] P0-01 将语义探测脚本转成三模式 Conformance 用例
- [x] P0-02 加入 `EnableTypedLowering` 与全语料差分执行器
- [x] P0-03 修复 `r:bool <- a < b`（string）编译失败，锁定字符串排序规则
- [x] P0-04 修复 `c:string <- a + b` 遇 `null` 时结果错误
- [x] P0-05 增加固定预热的 IL 稳态测量，重录基线
- [x] P0-06 梳理断言错误行列号的现有用例，作为位置回归集

## P1 类型化降级与冷路径

- [x] P1-01 `StaticType` 与注解解析
- [x] P1-02 `Lowered` 单一入口。`TryEmitTypedExpressionAny` 只留给关闭特化时的形态与纯标量判定
- [ ] P1-03 `VariableSlotPlanner` 复用同一套推断（未做：P2 的返回类型改为试生成函数体得出，不需要另一套推断；顶层变量槽仍用规划器自己的规则，留待 P4-02 一并处理）
- [x] P1-04 `IlFast` 算术、比较、拼接及冷路径，整数溢出统一抛 `OVERFLOW_ERROR`
- [x] P1-05 `int * int` 总是原生乘法，静态类型为 `Int`（取代整型推测）
- [x] P1-06 按需发射 `Mark`（在降级时直接记录，未单独建 `EffectAnalyzer`）
- [x] P1-07 安静函数省去 `BeginFunctionScope`，验证错误原因链不变
- [x] P1-08 差分、位置回归、ArithmeticLoop 验收

## P2 函数直调

- [x] P2-01 `FunctionSignaturePlanner`：资格判定与返回类型不动点
- [x] P2-02 核心层与通用层发射，函数体只生成一次
- [x] P2-03 按需生成定位适配层，保持实参求值与校验顺序
- [x] P2-04 覆盖局部函数与静态方法
- [x] P2-05 递归、互递归、`return null`、无返回落空、函数名重新赋值用例
- [x] P2-06 `--perf`、`--disasm`、`build-dll` 回归
- [ ] P2-07 差分、FunctionCall_8Args、冷编译验收（差分与冷编译通过；FunctionCall_8Args 为 C# 的 2.35 倍，仅因溢出检查未达 A1，待维护者决定）

## P3 类与对象

- [ ] P3-01 `ClassLayoutPlanner`：字段资格、模块图类名唯一性
- [ ] P3-02 字段原生存储，五条动态写入边界统一校验
- [ ] P3-03 类槽与已知接收者的字段直接访问
- [ ] P3-04 虚方法组与空接收者转发方法
- [ ] P3-05 强类型构造，按需发射必填检查与初始化守卫
- [ ] P3-06 `PropertyInitGuard` 对 IL 对象改用实例字段，处理 `CloneRecord`
- [ ] P3-07 跨模块同名类、异签名覆盖、`null` 接收者、反射写入用例
- [ ] P3-08 差分、ILVerify、三个对象场景验收

## P4 集合、顶层变量与闭包

- [ ] P4-01 `List<object?>` 的 `Add`、索引、`Count`、`for-in` 快速路径
- [ ] P4-02 顶层变量按类型读写，省去可证明的初始化检查
- [ ] P4-03 顶层 lambda 直调
- [ ] P4-04 `IlCallable` 0~4 参数入口
- [ ] P4-05 差分、集合与闭包场景验收

## P5 收口

- [ ] P5-01 完整门禁与 11 个场景结果写入 `test.md`
- [ ] P5-02 更新 IL 分配预算，补六个核心场景的粗阈值用例
- [ ] P5-03 更新 CHANGELOG、MODE_SUPPORT、PERFORMANCE_GUIDE
- [ ] P5-04 关闭对应 Todo，评估 `double` 字段结构体存储是否立项
