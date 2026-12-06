# 三端彻底对齐（剩余 9 项）规格说明

日期：2026-11-28
目标：依据 `changes/Todo.md` 第四部分与 `Docs/MODE_SUPPORT.md`，清零所有非本质的解释器 / IL / VM 行为与特性差异，将三端差异缩减至极个别由后端模型决定的既定边界。

## 范围

1. 修复解释器泛型函数体内显式类型参数缺口（`func relay<T>(v:T)->T { return id<T>(v) }`）。
2. 修复 IL `this.staticField <- ...` 写静态字段生成无效 IL（区分 `FieldAttributes.Static`，发 `Stsfld`）。
3. 统一 `Assert` 异常捕获（三端语言层 `try/catch` 均可捕获 `AssertionError`）与 `(-1.0).Sqrt()` 等数值实例方法在三端的一致口径。
4. VM 补齐 Mixin 字段合并/初始化，并对齐 VM 与解释器/IL 在「未声明类字段赋值（`FIELD_NOT_DECLARED_ERROR`）」上的行为策略。
5. VM 补齐静态类调用剩余限制（静态类方法命名参数、裸引用静态类名如 `value <- Task`）。
6. IL 补齐 `JsonSerialize` / `json`（类实例、嵌套集合与标量）以及 `TaskCompletionSource` / `CancellationTokenSource`（类形式）。
7. IL 补齐同步生成器（`yield`）状态机（惰性迭代 `IEnumerable`/`IEnumerator`）。
8. `extern` 外部互操作三端对齐（补齐 IL 与 VM 对原生 C 库 P/Invoke、托管 C# DLL `extern "C#:..."`/`dotnetdll:` 及标准库托管导入的支持；明确 Python / JavaScript 互操作的跨模式支持边界）。
9. 同步收口 `Docs/MODE_SUPPORT.md` 与 `changes/Todo.md`，完成全量回归测试并输出 `test.md`。

## 明确保留的既定后端边界

- IL 的 `int` 固定映射 CLR 32 位 `unchecked Int32`（溢出回绕），解释器与 VM 溢出提升为 `double`。
- 未定义变量 / 成员 / 私有访问检查阶段差异（IL 在编译期，解释器与 VM 在运行期）。
- Python / JavaScript 外部运行时互操作若依赖解释器动态桥接，则在核验后明确记录边界或打通可用路径。
