# 第四十二批：VM 泛型父链与宿主字典转换（2026-12-13）

子报告：`batch42-vmgen.md`（VM 泛型特化父链）、`batch42-dapper.md`（DapperRow 字典转换）。

## 1. 修复清单

| # | Todo / 问题 | 处置 | 子报告 |
|---|---|---|---|
| 1 | VM 泛型特化类 `parentClassName = null`，`Derived<T> extends Base` 的特化看不到父类方法/字段 | `GenerateSpecializedClass` 新增 `ResolveSpecializedParentClassName`：非泛型父类直接沿用；泛型父类按类型映射替换实参、复用 `Base$int` 命名并预先登记父类特化；实参不匹配/自继承回退原行为 | `batch42-vmgen.md` |
| 2 | `Database.ExecuteQuery` 返回的 `DapperRow` 语言侧字典转换失败 | `ObjToValue` 对只显式实现 `IDictionary<,>`/`IReadOnlyDictionary<,>` 的宿主对象按 `IEnumerable` 枚举条目 `Key`/`Value` 递归转换；非泛型 `IDictionary` 路径不变 | `batch42-dapper.md` |

## 2. 证据

- VM 泛型父链（`/tmp/b42`）：`p1` 泛型子类继承非泛型父类方法/字段，`-vm` 修复前 `METHOD_NOT_FOUND`、修复后与 `-f`/`-il` 一致；`p3` 泛型父类方法同理；`p2` 覆盖方法三模式一致。
- DapperRow（内存库插一行 alice）：修复前 `-f` 打印「字典转换失败…」、`rows[0]["Name"]` 报 `TYPE_ERROR`；修复后三模式 `[{"Id": 1, "Name": "alice"}]`、`{"Id": 1, "Name": "alice"}`、`alice`。

## 3. 回归

- `tests/Old8Lang.Tests.Backends/Compiler/Classes/GenericInheritanceParentChainCrossModeTests.cs`（3 例；临时撤销补丁复跑 0/3，确认回归价值）
- `tests/Old8Lang.Tests.Runtime/TypeSystem/HostDictionaryConversionTests.cs`（模拟 DapperRow、只读字典、标准字典回归）
- `tests/Old8Lang.Tests.Libraries/Database/DatabaseBindingContractTests.cs`（真实 DapperRow）
- `tests/Old8Lang.Tests.Backends/Interpreter/Modules/StandardLibrary/DatabaseRowDictionaryTests.cs`（解释器 `.old8` 打印字典）
- 定向：VM 泛型 3/3、Runtime 3/3、Database 行字典 1/1；各 worktree 全量 Backends 2254 通过、Conformance 996 通过，Dapper 代理 PR 门禁 exit 0。

## 4. 门禁

全量 PR 门禁通过（EXIT=0，runId `20261213T034750Z-4ed8707f`，与批次 41 共用）：七项目共 5281 例，5279 通过、2 跳过、0 失败。见 test.md §8.76。

## 5. 遗留

已登记 `changes/Todo.md`「批次 42 探针顺带发现」：

- mixin 静态字段裸名三模式不一致（`-il` 写不落类级存储、`-vm` `NAME_ERROR`）。
- VM 方法体内裸名读父类实例字段 `NAME_ERROR`。
- IL 父类方法内裸调被覆盖方法按静态绑定。
- 泛型父类字段在子类特化下的解释器校验与 IL 初值。
- 解释器 `super.init()` 调到无 `init` 父类静默通过。
- Backends 与 Conformance 并行运行偶发共享临时目录干扰。
