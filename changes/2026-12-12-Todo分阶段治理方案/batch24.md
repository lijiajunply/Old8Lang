# 第二十四批：错误边界、反射元数据与语法裁决

日期：2026-12-13
状态：实施中（多代理并行，主分支负责合并与门禁）

## 1. 条目分组

| 组 | 条目 | Todo 行 |
|----|------|------|
| il-host-exception | IL 全局函数宿主异常统一包装为 `InvalidOperationError`（同解释器/VM 文案） | 972 |
| reflection-info | `GetFunctionInfo` 函数对象三模式一致、全局函数 `parameters` 在 IL 补齐、`GetTypeInfo` 继承字段在 IL 补齐 | 1752 / 1757 / 1768 |
| lambda-literal | `() -> void` 空 Lambda 裁决与三端统一；字面量接收者方法调用 `42.ToStr()` 裁决 | 1265 / 1843 |
| il-errors | `CreateInstance` 缺少必需 init 参数时 IL 校验；元组越界错误三模式统一 | 1821 / 1779 |
| syntax-args | 类型化 `catch` 裁决；显式泛型 `<list>` 等容器名裁决；IL `spawn(obj.method, args...)` 额外实参 | 1879 / 1890 / 1901 |

## 2. 结果

| 组 | 处置 | 关键证据 |
|----|------|----------|
| il-host-exception | 新增 Runtime `GlobalFunctionIlBoundary`：IL 全局函数调用统一保护，非 `Old8Exception` 宿主异常包装为 `InvalidOperationError`（文案与解释器/VM 一致），语言异常原样重抛 | 探针 `ChannelSend` 释放后调用三模式均进 catch；`GlobalFunctionHostExceptionWrappingIlTests` 5 例 |
| reflection-info | 新增 `FunctionReflectionRegistry`，IL 创建委托时登记方法形参 AQN；`GetFunctionInfo` 的 Delegate 分支按登记补齐 `parameters`；`GetTypeInfo` 继承字段在 IL 补齐 | `ReflectionMetadataCrossModeTests` 5 例 |
| lambda-literal | 裁决「`() -> void` 空 Lambda」和「字面量接收者方法调用」均为正式语法：解析期把裸 `void` 改写为 void 字面量；词法 `IsFractionPoint` 让 `42.ToStr()` 按成员访问分词 | `-f/-il/-vm` 三模式 `VoidLiteralAndLiteralReceiverCrossModeTests` 3 例；Parser `VoidBodyAndLiteralReceiverParsingTests` |
| il-errors | IL 的 void 返回表达式在 `leave`/`ret` 前 `Pop`（修复 `InvalidProgramException`）；元组越界统一为 `IndexError`（运行期边界检查 `IlIndexHelper.GetTupleItem`）；`CreateInstance` 缺少必需 init 参数统一 `ArgumentError` | `final.old8` IL 运行通过；`TupleIndexAndCreateInstanceErrorTests`；探针 `索引越界: 索引 3 超出范围 [0, 2]` 三模式一致 |
| syntax-args | 类型化 catch 定为正式特性：IL `ExceptionHelper.IsMatch` 先把 CLR 除零归一为 `ZeroDivisionError` 再按类型链匹配，VM `CheckCustomType` 按 `Old8Exception` 继承链匹配；显式泛型实参内置类型名表补 `list/array/dict/tuple/function` 等容器名（外层非类型名且后接 `.`/`[` 时仍回退比较，修复 `i < list.Count()` 误判）；IL `spawn(obj.method, args...)` 按目标方法形参类型标注合成 lambda | `TypedCatchCrossModeTests` 5 例、`ExplicitGenericOverloadResolutionTests` 新增 2 例（共 8 例）、`SpawnTests.Spawn_BoundMethodWithExtraArguments_ProducesSameResultInAllModes`；探针 `t1d.old8` 三模式逐行一致 |

## 3. 合并与验证

- 本批 9 个本地提交（master）：`f0d55b38` 反射元数据、`4e08a470` void lambda 与字面量接收者、`9113bb09` IL void 返回清栈、`9e8b8129` IL spawn 额外实参、`b6081cc2` IL 全局函数宿主异常包装、`63a68091` 元组越界与 CreateInstance、`0d21f4cc` 类型化 catch、`4e2fabd3` 显式泛型容器实参、`7343fa60` 内置容器名比较误判回归修复。
- 多代理产物均先合并回 master 再复验；基于旧基线 `7a31a185` 的代理分支冲突按本批语义手工解决（保留双方 `TypeTemplate` 方法、合并 `using`、测试类改名避免重名）。
- 门禁与实测数字见 `test.md` §8.59。
