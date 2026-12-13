# 第四十一批：接口泛型、extern 解析时点、扩展库宿主入口与测试可靠性（2026-12-13）

本批由多个代理并行推进，各子组报告见同目录 `batch41-test.md`、`batch41-iface.md`、`batch41-extern.md`、`batch41-libs.md`、`batch41-mod.md`、`batch41-scope.md`。

## 1. 修复清单

| # | Todo / 问题 | 处置 | 子报告 |
|---|---|---|---|
| 1 | Debug 构建解释器 `sumDown(100)` 误报 `RECURSION_ERROR` | 契约不变（语言上限 200 + 栈探测）；测试改用 `RunWithLargeStack`（8 MB 显式栈线程），`VariateManager` 补注释说明深度依赖宿主栈；Debug/Release 均 8/8 | `batch41-test.md` §1 |
| 2 | `Round2PerformanceSmokeTests` 250 ms 上限在高负载误报 | 时间上限改为 `TimeLimitMs = 2_000`，分配量硬阈值不变；并发四代理构建下连跑 3 次通过 | `batch41-test.md` §2 |
| 3 | 严格档 Conformance 计数在 3↔5 间抖动 | 调查确认判定无随机分支；3 条 `KnownDefectLink` 构造性失败是下限，增量 2 条是 `50d494c8` 已修的真实失败；旧 `conformanceEntries` 指纹待清理（记 Todo） | `batch41-test.md` §3 |
| 4 | 接口类型参数（`Box<int> implements Tagged`）的 `is`/`as` 在 IL/VM 为 false | IL：`GenericClassSpecializer` 在 `CreateType` 后按模板登记「类名 + implements + with」到 `IlInterfaceRegistry`；VM：特化类 `DeclareClass` 补传接口/mixin 名 | `batch41-iface.md` |
| 5 | 模块导出接口的 `as` 失败在 VM 返回原值 | `IsKnownVmTypeName` 同时扫描已加载模块的接口/mixin/类名 | `batch41-iface.md` |
| 6 | 原生 extern 符号解析时点与错误码三模式不一致 | 统一「首次调用解析」：缺符号 → 可捕获 `METHOD_NOT_FOUND_ERROR`，缺库/格式错误 → 可捕获 `IO_ERROR`；解释器改 `Lazy<Delegate>`，IL 生成 try/catch 包装方法，VM 复用同一映射 | `batch41-extern.md` |
| 7 | 机器学习扩展库分类标签与模型返回值 | 标签统一规范化为布尔；新增不透明 `MlModelHandle`，避免 `ObjToValue` 把 TransformerChain 展平 | `batch41-libs.md` |
| 8 | Database / Serialization 宿主专用类型令牌入口 | `System.Type` 参数入口在语言侧统一抛可捕获 `ArgumentException` → `ARGUMENT_ERROR`；Database 语言字典参数规范化为 Dapper 具名参数；可用范围写入 API_REFERENCE | `batch41-libs.md` |
| 9 | IL 被导入模块里「函数体读取本模块顶层变量」编译期报未声明 | `MergeImportedModuleGlobals` 把模块全局槽位并入入口作用域；`CaptureModuleVariables` 增加全局槽分支；选择性导入缺失符号改为 `IMPORT_ERROR` | `batch41-mod.md` |
| 10 | 实例方法内裸名访问静态字段（`count <- count + 1`）三模式不一致 | 解释器静态成员注入改为「当前值快照 + 函数出口写回」，形参同名按 IL/VM 惯例遮蔽；常规类三模式 `1/2/2`、形参遮蔽 `3/7`。mixin 裸名遗留另记 Todo | `batch41-scope.md` |

## 2. 证据

各子报告包含修复前后三模式探针逐行输出：

- 接口泛型（`/tmp/b41-iface/`）：`box is Tagged` 修复前 `-il`/`-vm` 为 false，修复后三模式 true；`as` 失败 VM 返回 null；模块接口选择性导入一致。
- extern（`/tmp/b41-extern/`）：仅声明不调用三模式输出 `after extern`；缺符号 `caught:METHOD_NOT_FOUND_ERROR`；缺库/坏格式 `caught:IO_ERROR`；真实符号 `abs(-42)` 三模式 42。
- 扩展库：标签 `1/0` 归一为 `true/false`；模型打印 `MlModelHandle`；ORM/反序列化宿主令牌三模式一致报 `ARGUMENT_ERROR`。
- IL 模块顶层变量（`/tmp/b41-mod/`）：`m3_plain`/`m3_alias`/`m3_selective` 修复前 `-il` 编译错误，修复后与解释器逐行一致；缺失符号三模式 `IMPORT_ERROR`。
- 静态字段裸名（`/tmp/b42/static_bare.old8`、`shadow.old8`）：`-f` 修复前 `1/1/0`、修复后与 IL/VM 一致 `1/2/2`；形参遮蔽修复前 `3/3/5/5`、修复后 `3/7/5/5`。

## 3. 回归

- `tests/Old8Lang.Tests.Backends/Compiler/Classes/InterfaceGenericAndModuleImportCrossModeTests.cs`（4 例）
- `tests/Old8Lang.Tests.Backends/Compiler/Extern/ExternBindingContractTests.cs`（6 例）及既有 extern 用例更新
- `tests/Old8Lang.Tests.Backends/Compiler/Modules/ModuleTopLevelVariableCrossModeTests.cs`（4 例）
- `tests/Old8Lang.Tests.Libraries/{MachineLearning,Database,Serialization}/` 三个契约测试文件
- 静态字段裸名 `StaticFieldBareNameCrossModeTests.cs`（3 例）
- 定向：模块 10/10、接口族 14/14、extern 76/76、Libraries 143/143；模块代理 worktree 全量 Backends 2241 通过 / 2 跳过 / 0 失败。

## 4. 门禁

全量 PR 门禁通过（EXIT=0，runId `20261213T034750Z-4ed8707f`，与批次 42 共用）：七项目共 5281 例，5279 通过、2 跳过、0 失败。见 test.md §8.76。

## 5. 遗留

均已登记 `changes/Todo.md`「批次 41 探针顺带发现」：

- 接口带泛型实参作 `is`/`as` 目标三模式均未实现（VM 直接抛异常）。
- VM 泛型特化类父类元数据 `parentClassName = null`（批次 42 处理）。
- `tests/Catalog/known-defects.json` 的 `conformanceEntries` 旧指纹待人工清理。
- IL/VM `GetType("User")` 类型表达式求值失败。
- `tests/Catalog/api-catalog.json` 扩展库条目状态未刷新（随 E7）。
- IL 同名模块顶层变量共享全局槽位。
- VM 模块函数写回模块顶层变量不持久。
- IL 缺失导入符号只能编译期报 `ImportError`，语言层不可捕获。
