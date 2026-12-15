# 验证记录与实施期测试计划

## 2026-12-14 方案基线

提交 `9dceaa11`，本机 SDK `11.0.100`。

| 已执行命令 | 结果 |
|---|---|
| `python3 tests/Tools/check_layout.py` | 失败，唯一列出的未登记资源为 tests/TestFiles/Integration/Projects/PackageIntegrationTest/.old8ide/session.json。原两项已在索引中 |
| `dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore` | 通过，0 警告、0 错误。使用本机现有还原产物 |

本次未执行全量构建、后端探针、解析基准或七项目默认档。下列均为实施期验收要求。

## 分项验证

- R1/R2 在隔离副本运行两次 `python3 tests/Tools/refresh_resource_index.py`，比较两次索引内容，检查首次差异仅含预期资源。再运行 `python3 tests/Tools/refresh_resource_index.py --check` 和布局检查。
- I1–I3、V1 按 [设计](design.md) 构造最小入口与依赖模块，依次运行 `dotnet run --project apps/Old8Lang.App -- <模式> <入口文件>`，模式顺序为 `-s` → `-f` → `-il` → `-vm`。逐级通过再继续，记录 stdout、退出码、失败阶段、错误码与行号。预期值见 [范围表](spec.md)。
- 后端机制用例放 Backends，专用文件放 tests/TestFiles/Backends/Compiler 或 VirtualMachine。跨模式入口、依赖和期望在 tests/TestFiles/Conformance/manifest.json 登记。按 [测试指南 §3](../../Docs/TESTING_GUIDE.md#3-清单已知缺陷与门禁) 运行 ScenarioInventoryTests 后刷新场景目录。
- P1 的最小语料放 tests/TestFiles/Parser/Syntax，运行 Parser 测试。对 TestData 中 small_script_500、medium_project_3000、large_script_5000 三份 .old8 分别执行 Tokenize → new LangParser(tokens, code).ParseProgram()，记录输入、声明数及末尾声明。成功解析单独验收，性能测量归 Performance 档。

## 最终门禁

```bash
dotnet build Old8Lang.slnx -c Release
python3 tests/Tools/check_layout.py
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

实施时按编号追加提交、命令、修前失败、修后结果和日志位置。暂缓项若影响门禁，保留首轮结果并单列影响，不放宽断言或新增豁免。

## 2026-12-15 实施记录（工作区基线 `7946cf5f`，改动未提交）

### 阶段 0 B1

- 命令：`dotnet build apps/Old8Lang.Ide/Old8Lang.Ide.csproj -c Release --no-restore`；`dotnet build Old8Lang.slnx -c Release`。
- 结果：均通过，0 警告、0 错误（IDE 4.28s，全解决方案 26.93s）；IDE 不再引用 FluentAvalonia/FAAppWindow，主题迁移已生效。

### 阶段 1 R1

- 修改：`tests/Tools/refresh_resource_index.py` 以 `targetPath -> 旧条目` 保留既有 `oldPath`/`reviewState`，首次登记为 `New`，内容变化只更新哈希、字节与末行字段；新增 `tests/Tools/test_refresh_resource_index.py`（4 个 unittest：保留状态并更新内容、二次刷新幂等、删除记录与 removedTargets 稳定、`--check` 校验内容）。
- 命令：`python3 -m unittest tests/Tools/test_refresh_resource_index.py -v`；真实仓库连续两次 `python3 tests/Tools/refresh_resource_index.py` 并比较索引；`python3 tests/Tools/refresh_resource_index.py --check`；`python3 tests/Tools/check_layout.py`。
- 结果：unittest 4/4 通过；连续刷新两次索引字节一致，`git diff` 仅新增/内容变化的资源条目与 summary 计数；`--check` 通过（1253 个文件基线，加入 I1/I2 Conformance 文件后为 1257 个文件）；布局检查通过。

### 阶段 1 R2

- 复核：`LambdaReassignment.old8`、`Backends/Interpreter/.old8ide/session.json`、`Integration/Projects/Environment/.old8ide/session.json`、`Integration/Projects/PackageIntegrationTest/.old8ide/session.json` 均已登记且哈希与索引一致；三条 `session.json` 含机器绝对路径与 IDE 运行状态，由 `Old8Lang.Ide.Core/Workspace/WorkspaceService.cs` 的 `LoadSessionState`/`SaveSessionState` 自动生成，全仓测试未读取 `tests/TestFiles` 下的这些会话文件（`IdeLayoutPreferencesTests`/`IdeToolingIntegrationTests` 只在临时目录自造）。
- 结果：基线中唯一布局缺项已由基线提交登记，`python3 tests/Tools/check_layout.py` 通过。按设计不整体忽略 `.old8ide`、不改动其他条目；已跟踪的 IDE 自动生成会话文件是否移除、写入位置如何隔离留待单独评审，记入 `changes/Todo.md`。

### 阶段 2 I1/I2

- 修前探针（`/tmp/o8probe_i`、`/tmp/o8probe_i2`）：改名选择性导入 `func f(){return b}` + `import { base as b }` 在函数前/后声明时，`-f`/`-vm` 输出 `41`，`-il` 编译期报 `变量 'b' 未声明`（行 2/3、列 11）；原名子句重赋值探针 `base <- 7` 在 `-il` 运行期退出码 1、报 `[NAME_ERROR] 名称 'base' 未定义`。
- 修改：`Old8Lang.Compiler/GlobalVariableAnalysis.cs` 始终收集函数引用，并为被入口函数引用的选择性导入变量（按入口本地名，含改名 alias）预留 `Types`/`SlotNames`；`Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs` 的 `RegisterVariableAlias` 在入口作用域（`ActiveModuleVariables is null`）把导入值写入入口全局槽而非新建 `LocalVar` 副本，模块内联仍沿用原隔离槽路径。
- 命令：`dotnet run --project apps/Old8Lang.App -- <模式> <探针>`（`-s` → `-f` → `-il` → `-vm`）；`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~SelectiveImportEntryBindingCrossModeTests|FullyQualifiedName~ModuleTopLevelVariableCrossModeTests|FullyQualifiedName~EntryFunctionBeforeImportModuleVariableCrossModeTests|FullyQualifiedName~SelectiveImportOrderCrossModeTests|FullyQualifiedName~ModuleImportScopeCrossModeTests|FullyQualifiedName~SelectiveImportModuleStateCrossModeTests"`。
- 结果：探针 `-s` 通过，`-f`/`-il`/`-vm` 一致：函数前后声明均 `41`；重赋值 `41/7/42`；同名后导入覆盖 `2/2/11/22`；参数遮蔽 `41/5`。新增 `tests/Old8Lang.Tests.Backends/Compiler/Modules/SelectiveImportEntryBindingCrossModeTests.cs`（5 个 Fact，含缺失导出 IL 编译期 `ImportError`）；相关过滤测试 25/25 通过、0 失败、0 跳过。
- 共享契约：新增 `tests/TestFiles/Conformance/lib/selective_vars.old8` 与入口 `selective_import_before.old8`、`selective_import_after.old8`、`selective_import_reassign.old8`，登记 `manifest.json` 的 `FILE-IMPORT-002/003/004` 及 `resources`，刷新 `tests/TestFiles/resource-index.json`（1257 个文件，summary `entries=1079`、`new=200`、`removedTargets=[]`）并 `--check` 通过。
- 命令：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~FileConformanceBridgeTests"`；`dotnet test ... --filter "FullyQualifiedName~ScenarioInventoryTests"` 后 `python3 tests/Tools/update_scenario_catalog.py`；`OLD8_APP_DLL=$PWD/apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll tests/TestFiles/Conformance/run_conformance_tests.sh`。
- 结果：FileConformanceBridgeTests 25/25 通过；ScenarioInventoryTests 1/1 通过，场景目录仅刷新 inventoryRunId/catalogVersion（新自造 FILE 入口不进入 catalog 分母）；Release App 的实际 CLI 验收 33 次执行、0 失败（日志 `/tmp/o8_conf_cli_release.log`）。注：首次未指定 `OLD8_APP_DLL` 时脚本优先选中陈旧 Debug 产物，导致 9 个失败（含 GUI），以新构建 Release 复跑全部通过。

### 阶段 2 I3

- 修前探针（`/tmp/b52probe/clsbefore.old8`、`cls_after.old8`，以及 `/tmp/o8_i3_probe/shadow.old8`）：类声明在别名导入前后两种顺序，`-f`/`-vm` 输出 `42`，`-il` 编译期报 `变量 'm' 未声明`（行 3、列 15，日志 `/tmp/o8_i3_before.out`）；参数 `m: Box` 遮蔽别名的探针在三模式已输出 `box`，因此补别名传播时必须保留局部绑定优先。
- 修改：
  - `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs` 的 `VisitClassInitCore` 把 `ModuleAliases`/`ModuleAliasExports` 复制到 `classLocal`。
  - `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` 的 `DeclareMethodInternal` 把两者复制到 `methodLocal`；`Old8Lang.Runtime/Compiler/Specialization/GenericClassSpecializer.cs` 的 `CreateMethodLocalManager` 同步复制，覆盖泛型类特化方法。
  - `Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`：`GenerateDotOperator` 的模块别名分支先检查 `IsShadowedByLocalBinding`（`LocalVar`/`ArgumentIndices`/`CapturedLocals`/`SharedCapturedLocals`/`FieldVar`），避免形参/局部变量与别名同名时误走模块导出；`TryEmitModuleExportMember` 在类方法体（`InClassEnv != null && !IsInDynamicMethod && AsyncStateMachineGenerator == null`）为 `DynamicMethod` 导出创建同签名委托局部：有 `CompilationSession` 时用 `session.EmitLoadFunctionValue`（随 `FinalizeSlots` 属于本次编译会话），无会话时退回 `CompiledDelegateRegistry.RegisterFunctionValue/Get`，方法实参照常加载转换后 `Callvirt Invoke`，方法返回 void 时补 `VoidLangValue`，值类型结果按别名取值约定装箱。`TryResolveModuleExportFunction` 对同名但无兼容签名继续抛 `TypeError`，不落回全局同名符号。
- 探针命令：`dotnet build apps/Old8Lang.App/Old8Lang.App.csproj -c Release --no-restore`（0 警告、0 错误），随后对 `clsbefore.old8`/`cls_after.old8` 运行 `dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -s/-f/-il/-vm`。
- 探针结果：两种声明顺序 `-s`/`-f`/`-il`/`-vm` 退出码均为 0，输出 `42`；`/tmp/o8_i3_probe/shadow.old8`（形参 `m: Box`）与 `shadow_main.old8`（形参及局部变量 `m <- Box()`）三模式输出 `box`/`box\nbox`；泛型类 `Box<int>` 方法调用别名三模式输出 `42`；不匹配签名 `m.f(1, 2)` 在 `-f`/`-vm` 报 `ARGUMENT_ERROR`、`-il` 编译期报 `TYPE_ERROR` 且提示该模块导出签名为 `()`。
- 新增回归：`tests/Old8Lang.Tests.Backends/Compiler/Modules/ClassMethodModuleAliasCrossModeTests.cs`（6 个 Fact：导入前后类声明、泛型类方法、两模块同名函数按别名选择、同进程连续四次 IL 编译执行不串扰、形参/局部变量遮蔽别名、不匹配签名不落回全局同名函数）。命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~ClassMethodModuleAliasCrossModeTests" --no-restore`；结果 6/6 通过、0 失败、0 跳过。
- 共享契约：新增 `tests/TestFiles/Conformance/lib/alias_bump.old8` 与入口 `module_alias_class_before.old8`、`module_alias_class_after.old8`，登记 `manifest.json` 的 `FILE-IMPORT-005/006` 与资源；刷新 `tests/TestFiles/resource-index.json`（1260 个文件，summary `entries=1082`、`new=203`、`removedTargets=[]`）并 `--check` 通过；`check_layout.py` 通过。
- Conformance 验证：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~FileConformanceBridgeTests|FullyQualifiedName~ScenarioInventoryTests"` 30/30 通过；刷新 `tests/Catalog/scenario-catalog.json`（仅 inventoryRunId/catalogVersion 变化）；`OLD8_APP_DLL=$PWD/apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll tests/TestFiles/Conformance/run_conformance_tests.sh` 39 次执行、0 失败（日志 `/tmp/o8_conf_cli_release.log`）。
- 无关发现（按硬规则 6 记入 `changes/Todo.md`）：同一文件里顶层本地函数与别名导入模块导出函数同名时，`m.f()` 三模式均指向模块正确，但 IL 模式额外调用本地 `f()` 会被内联模块导出覆盖成模块实现（`-f`/`-vm` 输出 `LOCAL`，`-il` 输出模块值）；不在 I3 范围内，未修改。

### 阶段 3 V1

- 修前探针（`/tmp/o8_v1_probe`、`/tmp/o8_v1_probe2`、`/tmp/o8_v1_probe3`）：VM 跨模块导入父类后子类调用 `super.get()` 报 `CLASS_NOT_FOUND_ERROR`（父类未按导入模块的类表解析）；根因一为 `CallSuperMethod`/`ResolveSuperDeclaringClass` 按裸类名在 `_bytecodeFile` 与模块顺序中查找声明类/父类，且调用父方法未携带目标方法所属文件的常量池与函数解析上下文；根因二为导入类实例化 `CreateObjectInstance` 仍用 `new BytecodeObjectInstance(classMetadata.Name)`，丢失精确 `Metadata`，两个模块存在同名 `Base`/`Child` 时 `super` 回退裸名查找串到先加载模块（探针 `main_diffchild` VM 输出 `one:one`/`one:two`，`main_aliasbase` 串到错误父类）。
- 修改：
  - `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs`：`ResolveSuperDeclaringClass` 优先用对象精确 `Metadata`，沿 `GetClassHierarchyWithFiles` 带文件定位声明类；`CallSuperMethod` 用 `ResolveDirectParent` 按当前类文件找直接父类，沿父链逐层带文件查找方法并以 `CallFunction(method.Function, args, methodFile.ConstantPool)` 调用；保留 `METHOD_NOT_FOUND_ERROR`、`ARGUMENT_ERROR`、`INVALID_OPERATION_ERROR` 分类。
  - `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs`：`GetClassHierarchyWithFiles` 改用 `ResolveDirectParent`（先查当前类文件，再查导入类元数据）；`CreateObjectInstance` 改为 `AllocateObjectInstance(classMetadata, ownerClassFile)` 分配保留精确布局/元数据的实例，并通过 `SelectInheritedInitMethodWithFile` 沿父链选择 `init`，以 `init.File.ConstantPool` 调用（旧手动接口/mixin/字段槽位逻辑由 `AllocateObjectInstance` 覆盖）。
- 探针结果（修后，`dotnet build apps/Old8Lang.App/Old8Lang.App.csproj -c Release --no-restore` 0 警告 0 错误）：`main_ext`/`main_col` 三模式输出 `base-A:main`，`main_import_child` 输出 `base-A:in-module`，`main_three` 输出 `base-A:mid:leaf`；`main_missing` 三模式 `METHOD_NOT_FOUND_ERROR`（类 'Base' 中未找到方法 'nope'）；`main_args` 三模式 `ARGUMENT_ERROR`；`main_noparent` 三模式 `INVALID_OPERATION_ERROR`（类 'Alone' 没有父类）；同名类探针 VM 输出 `A-child`/`C-child`（顺序无关）、`one:one`/`two:two`、`one:c1`/`two:c2`。
- 新增回归：`tests/Old8Lang.Tests.Backends/VirtualMachine/Modules/ImportedSuperCrossModeTests.cs`（10 个 Fact：`extends` 三模式、冒号继承解释器+VM、模块内派生类三模式、三级跨模块继承三模式、父方法调用声明模块函数 VM、两模块同名 `Base`+`Child` VM、主文件导入同名父类别名 VM、缺方法/参数错误/无父类三模式错误分类）。命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --filter "FullyQualifiedName~ImportedSuperCrossModeTests" --no-restore`；结果 10/10 通过、0 失败、0 跳过。
- 共享契约：新增 `tests/TestFiles/Conformance/super_base.old8`、`super_mid.old8`、`super_child.old8` 与入口 `module_super_extends.old8`（FILE-SUPER-001）、`module_super_chain.old8`（FILE-SUPER-003）、`module_super_child.old8`（FILE-SUPER-004），登记 `manifest.json` 与 resources；刷新 `tests/TestFiles/resource-index.json`（1266 个文件，summary `entries=1088`、`new=209`，移除临时 `lib/super_*` 与未保留入口路径）并 `--check` 通过，`check_layout.py` 通过。
- Conformance 验证：`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~FileConformanceBridgeTests" --no-restore` 35/35 通过；`dotnet test ... --filter "FullyQualifiedName~ScenarioInventoryTests" --no-restore` 1/1 通过，刷新 `tests/Catalog/scenario-catalog.json` 仅 inventoryRunId/catalogVersion 变化；`OLD8_APP_DLL=$PWD/apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll tests/TestFiles/Conformance/run_conformance_tests.sh` 48 次执行、0 失败（日志 `/tmp/o8_conf_cli_release_v1.log`）。
- 无关发现（按硬规则 6 记入 `changes/Todo.md`）：
  - 解释器：同时导入两个各自声明同名 `Base` 类的模块时报 `DUPLICATE_NAME_ERROR 类 'Base' 已被定义`（`/tmp/o8_v1_probe3/main_diffchild.old8`、`main_aliasbase.old8`）。
  - IL：两个模块各自同名 `Base` + 派生类 `ChildOne`/`ChildTwo` 同时导入时 `super.get()` 串用前模块常量（探针 VM 正确 `one:one`/`two:two`，IL 输出 `one:one`/`one:two`）；选择性导入别名 `import { Base as BaseA }` 报 `IMPORT_ERROR 模块 './base2.old8' 中未找到符号 'Base'`（VM 正确）。
  - IL：冒号继承导入父类 `class Child : Base` 编译期报 `TYPE_ERROR 类 'Child' 的冒号继承列表中包含未知类型 'Base'`（Conformance 初建 FILE-SUPER-002 时暴露，故该入口未保留；解释器/VM 正常）。
  - 解释器：导入模块 `lib/super_mid.old8` 内 `import { Base } from "./super_base.old8"` 相对导入按进程工作目录/测试输出目录而非声明模块目录解析，报 `IMPORT_ERROR 模块文件不存在`（IL/VM 正常）；Conformance 资源共享到套件根目录以避开该既有缺口。
  - IL：跨模块父方法调用声明模块的局部函数 `tagA()` 报 `NAME_ERROR 名称 'tagA' 未定义`（解释器/VM 输出 `A-helper:child`）。
  - VM：模块内类方法读取模块顶层变量 `baseValue` 报 `NAME_ERROR 名称 'baseValue' 未定义`（解释器/IL 输出 `43`），属既有导入类方法无模块闭包环境缺口，非 `super` 定位问题。

### 阶段 4 P1

- 修前失败（`/tmp/p1probe`）：按 `Tokenize → new LangParser(tokens, code).ParseProgram()` 加载三份 TestData 语料，均在文档注释处报 `SYNTAX_ERROR 无法识别的主表达式类型 'DocComment'`（small 报 `位置(63:4)`，medium 报 `位置(358:4)`，large 报 `位置(2148:4)`），未解析到文件末尾；进一步记录注释行号发现 `LangToken.cs` 注释过滤分支未同步维护行/行首索引，导致 DocComment 与 file-header 指令的行列与主扫描器不一致。
- 探针另构造顶层分号与文档注释交错用例（`/// doc\n; func ...`、`;; /// doc`）：修 tokenizer 后仍报 `无法识别的主表达式类型 'Semicolon'`，定位到 `ParseProgram` 只单次跳过两种 trivia，以及 `CollectPrecedingDocComments` 反向扫描被分号截断。
- 修改：
  - `Old8Lang.Core/LangParser/LangToken.cs`：`FilteringCommentsTokenizer.FilteringComments()` 的 `#!` 指令、`//` 单行注释、`/* */` 多行注释三个消费换行的分支补齐 `line++` 与 `lineStartIndex = _currentIndex + 1`，使 DocComment/FileHeaderDirective 与后续主 token 行号一致。
  - `Old8Lang.Syntax/LangParser/LangParser.cs`：`ParseProgram` 循环内改为 `SkipTrivia()` 统一跳过连续交错的 `Semicolon`/`DocComment`，不再因单次跳过停在分号上。
  - `Old8Lang.Syntax/LangParser/Core/ParserBase.cs`：`CollectPrecedingDocComments()` 反向扫描时跳过分号，空语句不阻断文档注释归下一声明。
  - `Old8Lang.Benchmarks/Tools/TestDataGenerator.cs` 与 `Old8Lang.Benchmarks/TestData/{small_script_500,medium_project_3000,large_script_5000}.old8`：语料另有非法 Old8Lang 的 `for (i <- 0, ...)` 括号写法，按支持语法改为 `for i <- 0, ...`，保留原行数、注释密度与规模（三份分别含 29/171/287 个 `for`，文档注释 26/160/266 个）。
- 修后语料统计（`Tokenize → ParseProgram` 均到文件末尾）：small `11686` bytes / `11314` chars / `500` 行 / tokens `2775` / Import `26` + Other `195` = Total `221`，首声明 `FuncInit testFunction_0`（文档 `函数 0 的文档注释`），末声明 `ClassInit TestClass_9`（文档 `类 9 的文档注释`），末语句 `dict_499 <- {...}`；medium `73036` / `70888` / `3000` / tokens `16609` / `160+1155=1315`，末类 `TestClass_59`，末语句 `dict_2999`；large `122322` / `118770` / `5000` / tokens `27777` / `266+1935=2201`，末类 `TestClass_99`，末语句 `dict_4999`。三份首尾声明与文档注释归属均正确。
- 新增语料与测试：
  - `tests/TestFiles/Parser/Syntax/doc_comment_boundary.old8`：前置 `//` 与跨行块注释后，line 8/13/19 的 `///` 文档注释分别归属函数 `first`（line 12 分号后）、`second`（line 14 分号后，line 18 分号后）与类 `Sample`。
  - `tests/Old8Lang.Tests.Parser/Statements/DocCommentBoundaryTests.cs`：2 个 Fact，断言 DocComment token 行号为 `[8,13,19]`、解析结果 3 个顶层声明无 OtherStatements、文档摘要归属，以及内联三函数时注释只归属第二个。
  - `tests/Old8Lang.Tests.Parser/Differential/ParserBenchmarkCorpusTests.cs`：Theory 覆盖三份 Benchmark 语料，断言 bytes/chars/lines、DocComment token 数、解析后的声明数/其它语句数/总数、首函数与文档、末类与文档、末语句前缀。
- 基线更新：Parser differential 语料新增 1 份（133→134）；修 tokenizer 行号后 `StructuredDocCommentTest.old8`（doc 行号 5→6 等）与 `file_header_directive_test.old8`（header 行号修正为 1–5、列修正为 2）记录按真实位置更新，新增 `records/doc_comment_boundary.old8.txt`；以 `O8_PARSER_GOLDEN_REGEN=1` 重生成 `manifest.json` 与 records，并更新 `ParserCorpusCatalog.cs` 常量 `ExpectedFileCount=134`、`ExpectedSuccessCount=109`、`ExpectedSuccessTokenCount=19843`、`ExpectedFailureCount=25`。修前失败证据：`Corpus_MatchesFixedBaselineCountsAndHashes` 报期望 133 实际 134；`Records_MatchBaselineGoldens` 报上述 3 份差异。
- 命令与结果：
  - `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter "FullyQualifiedName~DocCommentBoundaryTests|FullyQualifiedName~ParserBenchmarkCorpusTests"`：5/5 通过。
  - `O8_PARSER_GOLDEN_REGEN=1 dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release --filter "FullyQualifiedName~ParserDifferential|FullyQualifiedName~DocCommentBoundaryTests|FullyQualifiedName~ParserBenchmarkCorpusTests"`：重生成/校验通过。
  - `dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release`：`Failed: 0, Passed: 1098, Skipped: 0, Total: 1098`。
  - `python3 tests/Tools/refresh_resource_index.py` 后 `--check` 与 `python3 tests/Tools/check_layout.py` 均通过（索引 summary：files `1268`、entries `1089`、migrated `1057`、new `211`、removedTargets `[]`）。
- 说明：按测试计划成功解析单独验收，未在默认档断言耗时；性能数据仍归 Performance 档采集。
- 补充 CLI 语法检查：Release App 对 `small_script_500.old8`、`medium_project_3000.old8`、`large_script_5000.old8` 执行 `-s` 均退出码 0，日志 `/tmp/p1_cli_{small_script_500,medium_project_3000,large_script_5000}.old8.out`，输出末尾分别到 `dict_499`、`dict_2999`、`dict_4999` 对应行。

### 阶段 5 汇总验证与 COL4 回归修复

- 首轮默认档门禁：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr` 退出码 1，runId `20261215T033020Z-53f99d7b`。Parser 1098/1098、Conformance 1070/1071、Runtime 285/285、Backends 2510 通过/2 跳过/0 失败、Libraries 170/170、LanguageServer 563/563、Integration 360/360，唯一失败为 `SYN-OOP-002-COL4-IMPORT`。未触及任何暂缓项与阈值/豁免。
- 失败详情（`dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --filter "FullyQualifiedName~ColonInheritanceConformanceTests"` 隔离复跑）：该用例解释器与 IL 输出 `mod:mod-base`，VM 报 `METHOD_NOT_FOUND_ERROR`（`类 'Sub' 中未找到方法 'log'`）；原 VM override 期望的是既有缺口 `CLASS_NOT_FOUND_ERROR`（含 `ModBase`），V1 修复后已不再适用。
- 根因：V1 让 VM 能跨模块解析 `ModBase` 与 `super.greet()`，但 `GetOrBuildClassLayout`/`CallMethod` 的 mixin 方法查找仍只查当前类文件的 `Mixins`，导入模块的 `ModLogger` 不可见；同时 mixin 方法调用需使用 mixin 所属文件的常量池与函数解析上下文，不能沿用调用方文件。该缺口是 V1 改动的直接延续，按规则修复行为而非放宽断言。
- 修复：
  - `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs`：新增 `ResolveMixinWithFile`（先查当前类文件，再查已加载模块的 mixin 表）；`CollectMixinsForLayout` 改为实例方法，支持跨模块 mixin，字段默认值取 mixin 所属文件常量池，递归父 mixin 时携带其文件。
  - `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Exception.cs`：`CallMethod` 的类继承链查找改用带文件的 `GetClassHierarchyWithFiles`；mixin 查找记录 `(Mixin, BytecodeFile)` 并按所属文件递归父链；命中后以 `methodFile.ConstantPool` 调用目标函数，内联缓存同步使用该常量池。
  - `tests/Old8Lang.Tests.Conformance/Language/Classes/ColonInheritanceConformanceTests.cs`：移除 `SYN-OOP-002-COL4-IMPORT` 的过时 VM `ModeOverride`，改为三模式共同期望成功输出 `mod:mod-base\n`。
  - `tests/Old8Lang.Tests.Backends/VirtualMachine/Modules/ImportedSuperCrossModeTests.cs`：新增 `ImportedMixinWithParentMethod_ColonInheritance_AllModes`（导入模块类/接口/mixin 后 `class Sub : ModBase, ModDrawable, ModLogger`，`this.log(super.greet())` 三模式输出 `mod:mod-base\n`），用例数 10→11。
- 定向复验：`dotnet build Old8Lang.slnx -c Release --no-restore` 通过（0 警告、0 错误，3.62s）；`ColonInheritanceConformanceTests` 11/11 通过；`ImportedSuperCrossModeTests` 11/11 通过。
- 最终门禁（修复后全部通过）：
  - `dotnet build Old8Lang.slnx -c Release --no-restore`：0 警告、0 错误（1.25s）。
  - `python3 tests/Tools/check_layout.py`：布局检查通过。
  - `python3 tests/Tools/refresh_resource_index.py --check`：资源索引校验通过（1268 个文件）。
  - `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：74/74 通过、0 失败、0 跳过。
  - `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：退出码 0，runId `20261215T033555Z-da0cb9bd`。七项目结果：Parser 1098/1098、Conformance 1071/1071、Runtime 285/285、Backends 2511 通过/2 跳过/0 失败（共 2513）、Libraries 170/170、LanguageServer 563/563、Integration 360/360；`failures`、`knownFailures`、`infrastructureErrors`、`emptyProjects` 均为空，`knownDefectRecovered` 为空。
- 暂缓项状态：7 项保持未勾选，未做专项排查、插桩、阈值或豁免调整；两轮默认档门禁均未命中暂缓项。

## 2026-12-15 agy 审核修复（工作树基线 `7946cf5f`，改动未提交）

保留既有工作树全部改动，仅针对审核发现补修并补回归：

### 高：选择性导入入口槽位顶层跨类型重赋值

- 根因：`GlobalVariableAnalysis.Analyze` 为入口函数引用的选择性导入变量预留 `object` 槽位后，`InferTopLevelTypes` 仍按首次同类型顶层赋值把槽位收窄为具体类型；模块导入值与顶层重赋值类型不同时 IL 读取全局槽位触发强转异常。
- 修复：`Old8Lang.Compiler/GlobalVariableAnalysis.cs` 将选择性导入变量名集合传入 `InferTopLevelTypes`，这些名字始终固定为 `object`，跳过普通推断并保留 `Annotations`；顶层读写继续走入口全局槽。
- 回归：`SelectiveImportEntryBindingCrossModeTests` 新增 4 个 Fact（三模式断言）：int 导入后顶层改 string/null（含 `??` 读取）、string 导入后顶层改 int、函数体内跨类型写回、改名导入的两个模块各自跨类型重赋值且互不串用。
- 命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~SelectiveImportEntryBindingCrossModeTests"`；结果：9/9 通过、0 失败、0 跳过。

### 中：VM 跨声明模块继承按声明模块导入作用域解析

- 根因：VM `ResolveDirectParent` / `ResolveMixinWithFile` 在声明文件未直接声明基类或 mixin 时按全局类表或模块加载顺序找裸类名，先加载其他模块同名 `Base`/`Tag` 会错误绑定。
- 修复：
  - `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs` 新增 `CollectModuleDependencies`，把静态导入写入 `BytecodeFile.Dependencies`（选择性导入保留原名与别名，普通导入/`*` 记 `ImportAll`，模块别名记 `ModuleAlias`）。
  - `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs` 新增 `ResolveSymbolFromDependencies`，按声明文件 `Dependencies` 逆序、按有效本地名在目标模块 `LoadedModule` 中解析符号并带回所属 `BytecodeFile`；`ResolveDirectParent` 与 `ResolveMixinWithFile` 仅在声明文件没有任何依赖记录时退回旧的兼容查找，有依赖时不再按全局/加载顺序回退。
  - `BuildDeferredFieldDefaults` 与 `VirtualMachine.Instructions.Exception.cs` 的 `RecordFieldInlineCache` 改为沿带文件信息的类继承链查找字段默认值/槽位，并使用声明类所属文件的常量池。
- 回归：`ImportedSuperCrossModeTests` 新增两个 VM Fact：一是审核复现链路（`a.old8`、`c.old8` 同名 `Base`，`mid_c` 选择性导入 `c.Base` 并继承，主程序先导入 `a.Base` 再导入 `MidC`，期望 `C:midC`），二是同名 `Base` + 同名 `mixin Tag` 按声明模块解析（期望 `C:midC` / `C-tag`）。
- 命令与结果：
  - `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~ImportedSuperCrossModeTests"`：13/13 通过、0 失败、0 跳过。
  - `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~Modules"`：306/306 通过、0 失败、0 跳过。
  - `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~ColonInheritanceConformanceTests"`：11/11 通过、0 失败、0 跳过。

### 低：`TestDataGenerator.cs` 不可达分支无关修改

- 回退 `Old8Lang.Benchmarks/Tools/TestDataGenerator.cs` 不可达分支（约第 206 行）为原 C 风格 `for (var i = 0; ...)`；`git diff` 确认仅保留此前任务所需的可达分支（约第 122 行）`for i <- ...` 修改，三份 TestData `.old8` 改动保持原样。

### I3 审核指出的测试盲区

- 为 `ClassMethodModuleAliasCrossModeTests` 新增 3 个三模式 Fact：`static func` 调用模块别名函数、实例方法读取模块别名变量、泛型类声明在 `import` 之前再以 `Box<int>()` 调用别名函数；实测解释器/IL/VM 行为已一致，无需额外源码修改。
- 命令：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~ClassMethodModuleAliasCrossModeTests"`；结果：9/9 通过、0 失败、0 跳过。

### 最终门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore`：通过，0 警告、0 错误（4.17s）。
- `python3 tests/Tools/check_layout.py`：布局检查通过。
- `python3 tests/Tools/refresh_resource_index.py --check`：资源索引校验通过（1268 个文件）。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：74/74 通过、0 失败、0 跳过。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：退出码 0，runId `20261215T040901Z-e1c3a69e`。Parser 1098/1098、Conformance 1071/1071、Runtime 285/285、Backends 2520 通过/2 跳过/0 失败（共 2522）、Libraries 170/170、LanguageServer 563/563、Integration 360/360；`failures`、`knownFailures`、`knownDefectRecovered`、`infrastructureErrors`、`emptyProjects` 均为空。
- 结论：审核三项问题与 I3 回归盲区均已处理并通过全部定向与默认档门禁；未提交任何改动，保留既有工作树改动，等待 agy 复审。

## 2026-12-15 agy 复审修复（VM 别名 mixin 与字节码往返）

保留上一轮全部改动与工作树内容，未提交：

### VM 别名导入 mixin 调用报 TYPE_ERROR

- 修前探针：`/tmp/o8_alias_mixin`（`ma.old8` 定义 `mixin ModLogger { func tag() -> string { return "log" } }`，主文件 `import { ModLogger as L } from "./ma.old8"` + `class Sub : L { func run() -> string { return this.tag() } }`）。`-vm` 报 `TYPE_ERROR 类型不匹配: 期望 ModLogger，但得到 Sub。参数 'this' 类型不匹配`；`-il` 输出 `log`；`-f` 报 `METHOD_NOT_FOUND_ERROR 类 'Sub' 中未找到方法 'tag'`（解释器既有缺口，已记 `changes/Todo.md`，本轮未修改）。
- 根因与修复：`Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs` 的 `CollectMixinsForLayout` 之前只把导入时使用的本地名（别名 `L`）登记到布局的 `mixins` 与 `assignableTypes`，该 mixin 方法 `this` 参数的原始类型名 `ModLogger` 不匹配；改为在解析成功后同时登记本地别名与 `mixin.Name`，并把原 mixin 名加入 `visitedMixins` 去重。
- 复验：重建 Release App 后 `dotnet apps/Old8Lang.App/bin/Release/net10.0/Old8Lang.App.dll -vm /tmp/o8_alias_mixin/main.old8` 退出码 0，输出 `log`。
- 回归：`ImportedSuperCrossModeTests` 新增 `ImportedAliasMixin_ColonInheritance_InvokesMixinMethod_Vm`（审核原复现，VM 输出 `log\n`）。

### `BytecodeFile` WriteTo/ReadFrom 往返跨模块 super/mixin

- 回归：
  - `ImportedSuperCrossModeTests` 新增 `ImportedSuperAndAliasMixin_SurviveBytecodeRoundTrip_Vm`：`import { Base, ModLogger as L } from "./ma.old8"`、`class Sub : Base, L`，`this.tag(super.greet())`；先直跑 VM，再将主文件字节码经 `BytecodeFile.WriteTo`/`ReadFrom` 内存往返后执行，均输出 `log:base\n`（依赖 `Dependencies` 中的选择性别名导入还原）。
  - `ColonInheritanceConformanceTests` 的 `SYN-OOP-002-COL4-IMPORT` 开启 `IncludeVmRoundTrip = true`，使共享契约同时经 `VmRoundTrip` 执行 `colon_base_mod` 的跨模块父类 `super.greet()` 与 mixin `this.log(...)`；`python3 tests/Tools/update_scenario_catalog.py` 同步场景目录（该用例 modes 增加 `VmRoundTrip`）。
- 命令与结果：
  - `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --nologo --filter "FullyQualifiedName~ImportedSuperCrossModeTests"`：15/15 通过、0 失败、0 跳过。
  - `dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~Modules"`：308/308 通过、0 失败、0 跳过。
  - `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --nologo --filter "FullyQualifiedName~ColonInheritanceConformanceTests"`：11/11 通过、0 失败、0 跳过。
  - `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~ScenarioInventoryTests"`：1/1 通过。

### 既有无关缺口核验：不同子目录模块同名 `./base.old8` 注册键串用

- 探针 `/tmp/o8_registry_probe`：`sub1/mid1.old8`、`sub2/mid2.old8` 均 `import { Base } from "./base.old8"` 并继承各自 `Base`（`sub1/base.old8` 返回 `ONE`，`sub2/base.old8` 返回 `TWO`），主文件先导入 `ChildOne` 再导入 `ChildTwo`。`-vm` 输出 `ONE:one` 与 `ONE:two`（期望第二行含 `TWO`）。
- 归属核验：`git diff HEAD -- Old8Lang.VirtualMachine/Bytecode/ModuleSystem/ModuleRegistry.cs Old8Lang.VirtualMachine/Bytecode/ModuleSystem/ModuleLoader.cs` 为空；`VirtualMachine.Helpers.ModuleAndObject.cs` 的 `LoadModule` 命中已加载模块早退及子 VM 注册表复制逻辑也未改动。冲突发生在模块注册/加载缓存以导入原文为键的既有层，不是本轮声明模块依赖解析引入。
- 按硬规则 6 不扩大本轮，已记入 `changes/Todo.md` 的「agy 复审验证发现（2026-12-15）」，并一并记录了解释器别名 mixin `METHOD_NOT_FOUND_ERROR` 的既有缺口。

### 最终门禁

- `dotnet build Old8Lang.slnx -c Release --no-restore`：通过，0 警告、0 错误（1.97s）。
- `python3 tests/Tools/check_layout.py`：布局检查通过。
- `python3 tests/Tools/refresh_resource_index.py --check`：资源索引校验通过（1268 个文件）。
- `dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"`：74/74 通过、0 失败、0 跳过。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：退出码 0，runId `20261215T044140Z-a0aadb0b`。Parser 1098/1098、Conformance 1071/1071、Runtime 285/285、Backends 2522 通过/2 跳过/0 失败（共 2524）、Libraries 170/170、LanguageServer 563/563、Integration 360/360；`failures`、`knownFailures`、`knownDefectRecovered`、`infrastructureErrors`、`emptyProjects` 均为空。
- 结论：VM 别名 mixin 与字节码往返回归已修复并通过定向与默认档门禁；同名相对导入注册键串用经核验为既有无关缺口并记入 Todo；未提交任何改动，等待 agy 复审。

### agy 最终复审与复测（2026-12-15）

- agy 复审通过，未发现需要修复的阻塞问题；独立验证了别名 mixin 及同名 mixin 行为。审核环境无法连接 testhost，因此以下完整门禁另行执行。
- 首次在沙盒中执行默认档时构建卡住，约 10 分钟后中断；沙盒外重跑以下命令，解决方案构建通过，0 警告、0 错误：
  `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`。
- 最终 runId `20261215T053019Z-401d68b2`，退出码 0：Parser 1098/1098、Conformance 1071/1071、Runtime 285/285、Backends 2522 通过 / 2 跳过、Libraries 170/170、LanguageServer 563/563、Integration 360/360；无失败、已知失败或基础设施错误。
