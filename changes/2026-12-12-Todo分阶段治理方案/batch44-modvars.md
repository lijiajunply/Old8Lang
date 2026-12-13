# 第四十四批：模块顶层变量的存储隔离与写回持久（IL + VM）（2026-12-13）

本批把批次 41 报告「遗留」里的两条存储缺口当作同一套模块存储模型一起修：

- **IL**：不同模块的同名顶层变量共用裸名全局槽位，模块函数读到自己模块以外的值。
- **VM**：模块函数写回顶层变量不持久，下一次调用读不到。

## 1. 现象

| 模式 | 探针 | 修复前 |
|---|---|---|
| IL | 模块 A `payload <- 1` + `readOwn()`，模块 B `payload <- 100`，别名导入后 `a.readOwn()/b.payload/a.bump()×2/a.readOwn()/b.payload` | `100/100/3/100`：`a.readOwn()` 读到 B 的值（批次 41 `m4_alias` 的 `PB/PB`），即两模块共享裸名槽位 |
| VM | 模块 `count <- 1` + `get()/inc()`，别名导入后 `get()/inc()/get()/inc()/get()` | `1/2/1`：`inc()` 的写入在调用结束后丢失（批次 41 `m3_mut`） |

解释器在两条探针上分别是 `1/100/3/100` 与 `1/2/3`，是跨模式基准。

## 2. 根因

- **IL**：被导入模块的模块体直接内联进入口方法，模块函数编译成独立 `DynamicMethod`，只能经运行期全局槽位（`RuntimeGlobals`）访问模块顶层变量。批次 41 让 `MergeImportedModuleGlobals` 按模块补槽位，但槽位名就是裸变量名：模块 A、B 的 `payload` 落在同一个槽，后导入者覆盖；模块函数读的自然是最后一次写入的值。
- **VM**：`ModuleRegistry` 为每个导出函数各自 `new ClosureEnvironment(Globals)`。函数体 `count <- count + 1` 的写入落在「本次调用临时建的那份共享单元」上，闭包随调用结束丢弃，模块 `Globals`/别名读取看不到新值，于是 `get()` 仍是 `1`。

## 3. 修复

### 3.1 统一的「模块 + 变量名」存储口径

- 每个模块的顶层变量有自己的一份存储，模块函数读写的、模块别名读取的、导入方裸名提升的，都从同一份存储取值；后导入模块覆盖的是导入方裸名，不覆盖先导入模块自己的存储。

### 3.2 IL：`GlobalVariableScope` 增加当前模块的槽位换名

- `GlobalVariableScope` 新增 `ActiveModuleVariables`（模块内原始名 → 模块隔离槽位名）与 `ResolveSlotName / IsSlotScoped / IsGlobalScoped / GetScopedType / GetScopedAnnotation`。换名只作用在「查询全局槽位」这一步：参数、局部变量、字段先于全局命中，因此类方法、模式绑定、mixin 成员等不受影响。
- `BuildModuleVariableMap` 给每个模块生成前缀 `__o8module_<FNV-1a 路径哈希>_<路径片段>_`，模块变量槽位名 = 前缀 + 原始名。同一文件在入口内联、缓存命中再次导入、嵌套导入时都用同一前缀，跨目录同名模块也不会串味。
- `VisitImportStatement` 的顺序改为：先收集模块顶层赋值名 → 建立映射 → 置 `ActiveModuleVariables` → `MergeImportedModuleGlobals` + `GenerateImportIl(includeBody: true)` → `CaptureModuleVariables`（从隔离槽位取快照）→ `PromoteModuleVariables`（把快照复制回导入方裸名）→ 恢复外层映射。缓存命中分支（`includeBody: false` 但会重发函数/类声明）同样套用该映射，否则模块函数体报「变量未声明」。
- `MergeImportedModuleGlobals` 合并 `Types / Annotations / SlotNames` 时全部经 `ResolveSlotName` 换名。
- 所有全局槽位读写点（`CompilerVisitor.Statements/Statements2/Expressions/ExpressionsAndValues`、`SetStatementRuntimeExtensions`、`ControlFlowTypeAnalyzer`、`TypeInferenceVisitor`、`FuncLangValue.Shared`、`LockFunction`）改用 `IsSlotScoped / IsGlobalScoped / ResolveSlotName / GetScopedType / GetScopedAnnotation`；用户可见的错误信息仍用原始变量名，`del`/`lock` 的注解清理与锁定集合记录隔离槽位名。
- `PromoteModuleVariables` 实现「普通导入把模块顶层变量提升到导入方裸名」的既有契约：入口分析已把裸名提升为槽位时写回裸名槽位，否则写进入口同名局部（或声明一份快照局部）。后导入模块重复执行这一步即「后者覆盖先导入」。别名成员与选择性导入继续用 `FileModuleExports.Variables` 的按模块快照。

### 3.3 VM：每个 `LoadedModule` 共用一个闭包环境

- `LoadedModule` 新增惰性 `Environment`（`ClosureEnvironment(Globals)`），所有导出函数闭包（显式导出与兜底导出两条路径）与 `ExportedSymbolType.Variable` 的读取都用它。函数内 `StoreGlobal` 落到该环境的 `UpValueCell`，变量符号读取也从同一环境取当前值，写回因此持久。

## 4. 探针（修复后，`-f` / `-il` / `-vm`）

| 探针 | 场景 | 修复后 |
|---|---|---|
| `same.old8` | 两模块同名 `payload`，别名 `a.readOwn()/b.payload/a.bump()×2/a.readOwn()/b.payload` | `1/100/3/100`（三模式一致） |
| `mut.old8` | 别名 `c.get()/c.inc()/c.get()/c.inc()/c.get()` | `1/2/3`（三模式一致） |
| `prom.old8` | 普通导入 `counter` 后裸名 `count`、`inc()`、`count` | `1/1`（三模式一致：裸名是导入时的快照） |
| `t1/main.old8` | 批次 41 探针：普通导入 `bump()/count` + 别名 `c.bump()/c.count` | `42/41/42/41`（三模式一致） |
| `t3/main.old8` | 先导入 A（`payload <- 1`）读 `payload`，再导入 B（`payload <- 100`）读 `payload`、`readOwn()` | `100/100/1`（三模式一致：后导入覆盖裸名，A 的模块读仍是自己的 1） |
| `t3/rev.old8` | 先 B 后 A 的普通导入裸名 `payload` | `1`（三模式一致） |
| `plain.old8` | 普通导入后 `get()` 与裸名 `count` | `1/1`（三模式一致） |

## 5. 回归

`tests/Old8Lang.Tests.Backends/Compiler/Modules/ModuleTopLevelVariableCrossModeTests.cs` 新增 3 例（`[Collection("Sequential")]`，三模式对比、剥离 IL `[编译信息]`）：

1. `SameNameTopLevelVariables_AreIsolatedPerModule_AndWritesPersist_AllModes`：同名 `payload` 的两个模块经别名访问，`readOwn/b.payload/bump×2/readOwn/b.payload` → `1/100/3/100`。同时覆盖 IL 槽位隔离与 VM 写回持久。
2. `ModuleFunctionWritesTopLevelVariable_PersistAcrossCalls_AllModes`：`get/inc/get/inc/get` → `1/2/3`。
3. `LaterImportWinsBareName_ButModuleOwnReadsStayIsolated_AllModes`：正向 `100/100/1`、反向 `1`，验证「后导入覆盖裸名」与「模块自身存储不被覆盖」同时成立。

**定向**：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~ModuleTopLevelVariableCrossModeTests"` → 7/7 通过（新增 3 例 + 批次 41 的 4 例）。

**模块相关**：`--filter "FullyQualifiedName~Modules"` → 219/219 通过。

**项目级**：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release` → 通过 2290、跳过 2（既有递归深度用例）、失败 0。

## 6. 遗留

- **解释器选择性导入导出的函数不共享模块状态**：`import { get, inc } from "./mod"` 后 `get/inc/get` 在解释器是 `1/1`，IL/VM 是 `1/2`。选择性导入在本批口径下应看到模块存储的写回，解释器这一路径（`ModuleFactory.CreateSelectiveModule` 抽取符号）与别名导入口径不一致，属解释器侧既有分歧，未在本批改动。
- **IL 的导入仍是编译期展开**：缺失符号只能编译期报 `IMPORT_ERROR`，语言层 `try/catch` 捕获不到（解释器/VM 可捕获），与批次 41 记录一致。
- **普通导入后的裸名读取是导入时快照**：模块函数后来的写回只改模块存储，不刷新导入方裸名（三模式一致，但 `count` 与 `get()` 会不同步）。这是既有裁决，未改。
- **缓存命中分支重新收集模块变量**：为让重发的函数声明解析到隔离槽位，缓存命中时又遍历了一次模块顶层赋值语句；对超大模块有少量重复开销，未做缓存复用。
