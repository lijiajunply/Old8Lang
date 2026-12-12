# 第二十三批：集合写与排序、反射判定、参数与字面量错误形态

日期：2026-12-13
状态：实施中（五个并行代理分别处理集合/切片写/反射/参数/元组条目；主分支同步复检 E5 资源异常）

## 1. 条目分组

| 组 | 条目 | 来源 |
|----|------|------|
| collections | 单标识符字典 for-in 的 `pair[1]`（IL 越界）、元组切片 ToStr 格式、元组相等性 | Todo 1696、1684、1690 |
| slice-write | 切片赋值/删除在 IL/VM 的支持 | Todo 1684 剩余 |
| tuple | 元组索引赋值可变性、`Sort(comparator)` VM 忽略、`-> tuple` 返回 | Todo 1690 剩余 |
| reflection | `IsInstanceOf` 继承判断、`HasMember` 静态成员 | Todo 1701、1706 |
| params | 命名参数边界与 IL 默认值部分覆盖、空字面量 `{}` 字符串 key 赋值错误形态 | Todo 1595、1633 |
| 主分支 | E5 资源异常复检（解释器 Channel 宿主异常已可捕获） | Todo 965 |

## 2. 结果

| 组 | 结果 | 回归 |
|----|------|------|
| collections | IL 单标识符 for-in 构造 `ValueTuple<object, object>`（普通/async）；元组切片用 `CreateNativeTuple` 重建并统一 `(…)` 显示；IL 元组相等性改走 `IlValueBridge.ValuesEqual` | `TupleAndDictionaryCrossModeContractTests` 5 例 |
| slice-write | IL `SetStatement` 与 VM 赋值降级到 `SliceAssignmentRuntime.Assign`，替换/插入/删除/省略边界三模式一致 | `SliceAssignmentCrossModeTests` |
| tuple | VM `Sort(comparator)` 生效；`-> tuple` 映射为 `object`；元组索引赋值三模式 `TYPE_ERROR` | `TupleCrossModeConsistencyTests` 2 例 + E2 用例 |
| reflection | `IsInstanceOf` 精确类名；`HasMember` 含静态成员（含继承） | `ReflectionSemanticsCrossModeTests` |
| params | 命名实参/默认值/params 三模式一致；错误码与消息统一；IL 全默认部分覆盖错误值修复；`{}` 字符串下标三模式 `TYPE_ERROR` | `NamedArgumentsAndListIndexCrossModeTests` 3 例 |
| JSON/通道（批次 16 收尾） | `ToObj`/`JsonDeserialize` 顶层数组与标量、空通道返回 `null` | `CrossModeCollectionValueSemanticsTests` 6 例 |

## 3. 合并与验证

- 五个并行代理在各自 worktree 完成并自测（Backends 1653 / Conformance 999 / Runtime 209 通过），补丁逐个移植回主树；`git apply --3way` 的原子失败问题按文件拆分后解决，两个签名差异文件手工合并。
- 主树复检：`dotnet build Old8Lang.sln -c Release` 0 错误；三个探针集 `/tmp/b23c/*`、`/tmp/b23p/*`、`/tmp/b23p2/*` 三模式逐行一致；定向回归 45 例全过。
- 全量门禁与提交见 test.md §8.58。

