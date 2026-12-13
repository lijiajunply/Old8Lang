# 计量与验证

[目标](spec.md) · [执行清单](task.md)

## 1. 复算手写 C# 规模

从仓库根执行。为复现初筛，使用近似有效行数，保留括号行，略过空行和常见注释前缀。该指标无法精确识别块注释或多行字符串，须配合差异审阅。按 Git 提交读取，未提交的文件不参与统计。

```bash
python3 - 5c5ea636 HEAD <<'PY'
import subprocess, sys, tarfile
for rev in sys.argv[1:]:
    files = lines = 0
    with subprocess.Popen(['git', 'archive', rev, '--', '*.cs'], stdout=subprocess.PIPE) as proc:
        with tarfile.open(fileobj=proc.stdout, mode='r|') as archive:
            for item in archive:
                path = item.name
                if not item.isfile() or path.startswith(('tests/', 'Old8Lang.Benchmarks/')):
                    continue
                if any(s in path for s in ('.generated.', '/Generated/', '.g.cs')):
                    continue
                files += 1
                source = archive.extractfile(item).read().decode('utf-8-sig')
                for line in source.splitlines():
                    text = line.strip()
                    if text and not text.startswith(('//', '/*', '*')):
                        lines += 1
        if proc.wait():
            raise SystemExit('git archive failed')
    print(rev, files, lines)
PY
```

原始净减少 = 175,156 − 候选版本行数。另列迁入模板、配置或其他语言的手写实现成本，扣除机械搬移和格式变化形成的虚假收益。并行功能变更按独立提交对账，另列项目净贡献与全仓实测值，不能将他人删行记为本项目收益。验收同时列出两项，差异未核清前不宣称达标。

## 2. 验证步骤

**P0 和每批**记录提交、操作系统、架构、SDK、配置与完整命令。先在旧实现跑新增特征测试，再在新实现跑同一组。下列 Parser 为首批定向测试，其余批次替换为对应项目。每批构建并跑七项目默认档。

```bash
dotnet --info
dotnet build Old8Lang.slnx -c Release
dotnet test tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj -c Release
python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr
```

- 按[测试指南](../../Docs/TESTING_GUIDE.md)维护测试语料。语法相关改动依次验证语法、解释、IL、VM，前一级失败先停。依照[模式矩阵](../../Docs/MODE_SUPPORT.md)逐模式对照相同输入的 stdout、stderr、退出码、异常阶段和行列。对不支持的组合保留原失败行为。
- 对比导出类型和成员签名、内置调用清单、别名、CLI 帮助及实际命令结果。涉及 VM 时用基线字节码在候选版本执行。工具改动复放补全、跳转、诊断及调试会话。
- 模块装配或作用域变化必须运行下列架构测试。涉及并发、热路径或阶段总验收时执行性能档与相关基准。性能与并发新测试按指南标记 Performance。

```bash
dotnet test tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj -c Release --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"
python3 tests/Tools/run_tests.py --profile performance --configuration Release --gate strict
dotnet build Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj -c Release
dotnet Old8Lang.Benchmarks/bin/Release/net10.0/Old8Lang.Benchmarks.dll --cross-mode-report --warmup 5 --rounds 7
```

**阶段与最终验收**按相同平台、相同负载交替对照至少三组，比较耗时中位数、分配与冷启动。若持续超出基线波动，定位并复测，无法解释则不合入。按服务契约补跑相关环境档，最终复跑严格默认档和跨平台 CI。环境缺失标记未验证。核对用例身份、跳过及已知失败，禁止通过放宽断言或扩大豁免放行。遇到无关问题按仓库规则登记在 [Todo](../Todo.md)。

## 3. 实测记录

2026-12-13 方案期仅复核静态规模。基线为 1,055 个文件、175,156 行。产品代码未修改，本轮未执行构建、功能测试或性能基准。历史默认档结果不能代替 P0。

| 批次与提交 | 影响路径和回滚点 | 删除 / 新增 / 净减少 | 累计 / 剩余 | 命令、结果和证据 | 未验证项 |
|---|---|---|---|---|---|
| 方案期 5c5ea636 | 仅文档 | 0 / 0 / 0 | 0 / 35,032 | §1 规模复核 | P0 待执行 |
| P0 基线 171139a7 | macOS 27.2.0 / arm64 / SDK 11.0.100 | 0 / 0 / 0 | 0 / 35,032 | §1 复算：1,055 文件 / 175,156 行；`dotnet build Old8Lang.slnx -c Release` 0 警告 0 错误；七项目默认档 `--gate pr` 退出码 0（无失败、无已知失败豁免）；Parser 1018/1018；Libraries 144/144 | 环境档、性能样本、公开契约导出对比留待 P6 |
| P1b dcc5840d | `Old8Lang.Syntax/LangParser/Parsers/{ClassParser,FunctionParser,GenericParameterParserBase}.cs`，回滚点 171139a7 | 405 / 214 / **−133**（有效行；含测试新增 312 行，不计入指标） | −133 / 34,899 | 先写 24 条特征测试（`tests/Old8Lang.Tests.Parser/Types/GenericParameterSharedParsingTests.cs`），旧实现全绿；抽取后同组全绿；Parser 项目 1018/1018；默认档退出码 0；`git archive` 复算 175,156 → 175,023 | — |
| B a8772a45 | `libs/Old8Lang.DatabaseLib/` 三个驱动连接/事务包装器，回滚点 dcc5840d | 678 / 198 / **−216** | −349 / 34,683 | `dotnet build libs/Old8Lang.DatabaseLib/...csproj -c Release` 0 警告 0 错误；Libraries 144/144；默认档退出码 0；`git archive` 复算 175,023 → 174,807 | 真实数据库连接仅由现有契约测试覆盖，未连外部实例 |
| P3a 47b69103 | `Old8Lang.Runtime/GlobalFunctions/Implementations/Concurrency/{AtomicIntFunctions,IntResourceFunctionBases}.cs`，回滚点 a8772a45 | 有效行 313 → 181 / **−132** | −481 / 34,551 | 先补 12 条特征测试（Runtime 元数据/VM 10 条、Backends 解释器 2 条），旧实现全绿；换用 `IntResourceGlobalFunction<T>`/`IntVoidResourceGlobalFunction` 后同组全绿；`AtomicIntArgumentValidationIlTests`、`ConcurrencyIdArgumentIlTests` 8/8；默认档退出码 0；`git archive` 复算 174,807 → 174,675 | 解释器逐调用新增一次 ≤8 槽 `stackalloc`，无堆分配；IL 发射顺序与调用目标不变 |
| P3b 8d71e7c8 | `Old8Lang.Runtime/GlobalFunctions/Implementations/Concurrency/` 六个族与 Channel 四个纯 int 函数，复用 P3a 骨架；回滚点 47b69103 | 有效行 1,643 → 602 / **−1,041** | −1,522 / 33,510 | 先补 38 条元数据特征测试，旧实现全绿；转换后 38/38；VM/解释器并发行为测试 80/80；Runtime 构建 0 警告 0 错误；默认档 `--gate pr` 退出码 0（各项目 failed=0）；`git archive` 复算 174,675 → 173,634 | Channel 的 Send/TrySend/Receive/TryReceive 含 object 载荷与结果展开，保留独立实现 |
| P3c 27837a28 | `Old8Lang.Runtime/InstanceMethods/Implementations/{Char,String}/` 无参实例方法复用 `CharMethodBase`/`StringMethodBase` 三端骨架；回滚点 4f613814 | 有效行 1,084 → 596 / **−488** | −2,010 / 33,022 | 以现有多模式 Conformance 为特征基线（Char 21/21、String 8/8），旧实现全绿；抽取后同组 29/29；Runtime 构建 0 警告 0 错误；默认档 `--gate pr` 退出码 0（Parser 1018、Conformance 1026、Runtime 266、Backends 2454、Libraries 144、LanguageServer 563、Integration 155，failed=0，Backends 仅 2 例既有 skip）；`git archive` 复算 173,634 → 173,146（文件 1,059 → 1,061） | `CharCompareTo`、带参方法、`StringLength` 的 IL 属性特例路径未动，保持独立实现 |
| P4a 0ed9477f | `Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow/` for-in 与 async for-in 共 12 处绑定分支收敛到新增 `LoopVariableBinding`；回滚点 6a32680f | 有效行 1,409 → 1,214 / **−195**（ForIn 568→526、AsyncForIn 841→660、新增辅助 28；测试新增 214 行不计入指标） | −2,205 / 32,827 | 先写 13 条特征测试（`tests/Old8Lang.Tests.Backends/Interpreter/Statements/ForInLoopBindingCharacterizationTests.cs`），旧实现全绿；抽取后同组 13/13；Runtime 构建 0 警告 0 错误；Backends 2465 通过 / 0 失败 / 2 例既有 skip，Conformance 1026/1026；默认档 `--gate pr` 退出码 0；`git archive` 复算 173,146 → 172,951（文件 1,061 → 1,062） | 标准路径 `SetLocal` 与 async/生成器上下文 `Set` 的语义差异按分支保留，未统一；单标识符专用分支（Range/异步生成器等）未改，保持原绑定路径 |
| P4b 5d9ce32d | `Old8Lang.Runtime/Execution/LegacyNodeExtensions/ControlFlow/{TryStatementRuntimeExtensions,WhileStatementRuntimeExtensions}.cs`，回滚点 9bb765d3 | 有效行 434 → 403 / **−31**（Try 328→298、While 106→105；测试新增 145 行不计入指标） | −2,236 / 32,796 | 先写 7 条特征测试（`tests/Old8Lang.Tests.Backends/Interpreter/Statements/TryCatchMatchingCharacterizationTests.cs`），旧实现全绿；抽取后同组 7/7；try/while 定向 Backends 测试 39/39；Backends 2472 通过 / 0 失败 / 2 例既有 skip，Conformance 1026/1026；默认档 `--gate pr` 退出码 0；`git archive` 复算 172,951 → 172,920 | 生成器上下文 resuming 分支（直接执行首个 catch、不重新匹配）保持原样；SelectStatement 接收分支的 ChannelReceive 特判未合并 |
| P5a 5a0dec06 | `Old8Lang.Compiler/OperationHelpers/ComparisonOpHelper.cs`，回滚点 fa5c5e42 | 有效行 544 → 334 / **−210**（测试新增 137 行不计入指标） | −2,446 / 32,586 | 先写 7 条 IL 特征测试（`tests/Old8Lang.Tests.Backends/Compiler/Expressions/ComparisonOperatorIlCharacterizationTests.cs`），旧实现全绿；重构后同组 7/7，比较相关定向 14/14；Backends 2479 通过 / 0 失败 / 2 例既有 skip，Conformance 1026/1026；`-il` CLI 探针 21 个标记与重构前一致（含 dict 深比较与类实例 SafeEquals）；默认档 `--gate pr` 退出码 0（Parser 1018、Conformance 1026、Runtime 266、Backends 2481、Libraries 144、LanguageServer 563、Integration 155，failed=0）；`git archive` 复算 172,920 → 172,710 | `DotOperatorILHelper` 扫描 0 处 ≥25 行完全重复，未改；`!=` 现由 `==` 结果取反组成，跨枚举分支多压一个常量后异或，可观察结果不变 |
| P5b 8f332aa9 | `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs`，回滚点 5a0dec06 | 有效行 1,945 → 1,908 / **−37** | −2,483 / 32,549 | 同步函数、异步函数与异步生成器三个入口共用 `CompileFunctionBody`；VM 命名空间测试 631/631；同步/异步/异步生成器+闭包捕获探针 `-f` 与 `-vm` 输出一致（11/12/8/7）；Backends 2479 通过 / 0 失败 / 2 例既有 skip，Conformance 1026/1026；`git archive` 复算 172,710 → 172,673 | P5b 七项目门禁与 P5c 审查合并执行，退出码 0（各项目 failed=0）；既有 `VMAsyncGeneratorDebugTests` 直接断言 IsAsync/IsGenerator 标志 |
| P5c 审查（无提交） | `Old8Lang.LanguageServer/Services/SemanticAnalyzer.cs`、`Old8Lang.Compiler/OperationHelpers/DotOperatorILHelper.cs`、`Old8Lang.VirtualMachine/VM/{VirtualMachine.Exceptions,VmStaticClassRegistry}.cs` | 0 / 0 / 0 | −2,483 / 32,549 | 结构归一化 ≥20 行重复扫描：SemanticAnalyzer 1,743 有效行、DotOperatorILHelper 2,946 有效行均 0 处；finally 三执行器的 throw 分发抽取试做后实测 +19 有效行，已回退；VmStaticClassRegistry 为别名注册数据表，非重复分支；finally 执行器三条路径的 Return 语义（异常传播路径丢弃返回值并结束块体、不回卷嵌套 finally）确属不同，保留 | 大文件长度来自覆盖面而非重复；继续压缩需按行为域拆分，不做机械抽取 |
| P2 9a33f789 | `Old8Lang.Syntax/LangParser/{Core/ParserBase.cs,Parsers/{FunctionParser,ClassParser,GenericParameterParserBase,LinqParser,PrimaryParser.Literals,StatementParser.ControlFlow}.cs}`，回滚点 45bba1c6 | 有效行 FunctionParser 535→456、ClassParser 665→622、LinqParser 260→221、PrimaryParser.Literals 75→58、ControlFlow 154→149、GenericParameterParserBase 145→190、ParserBase 129→148，合计 1,963→1,844 / **−119**；测试新增 3 文件 27 条不计入指标 | −2,602 / 32,430 | 先写 27 条特征测试（`tests/Old8Lang.Tests.Parser/{Declarations/FunctionSignatureParseCharacterizationTests,Statements/ForInIdentifierListCharacterizationTests,Expressions/LinqClauseSharingCharacterizationTests}.cs`），旧实现全绿；抽取后同组全绿，Parser 项目 1045/1045；干净默认档 `--gate pr` 退出码 0（Parser 1045、Conformance 1026、Runtime 266、Backends 2479 通过 / 2 例既有 skip、Libraries 144、LanguageServer 563、Integration 155，failed=0）；`git archive` 复算 172,673 → 172,554（Syntax 8,430 → 8,311） | 同批合并：同步/异步函数签名前缀与尾部、for-in/async for-in 标识符列表、LINQ 范围变量与查询体（主查询与 `into` 延续的终止子句错误文案保持不同）、where 子句核（类缺冒号走通用 Expect、函数缺冒号走显式提示）、implements/with 名单、共享 `ParseIdentifierToken`；async 箭头仍只接受单标识符，与同步复杂注解路径的分叉未统一 |
| P5d 761ef47c | `Old8Lang.LanguageServer/{Handlers/CompletionHandler,Services/SymbolTableBuilder}.cs`、`apps/Old8Lang.App/Commands/` 六个包命令与 `CommandHelper`、`Old8Lang.Compiler/{Compiler.cs,OperationHelpers/NumericBinaryOpHelper.cs}`，回滚点 21ee289e | 删除 601 / 新增 243 / **−307**（有效行：LanguageServer 11,656→11,476、App 5,437→5,340、Compiler 22,933→22,903） | −2,909 / 32,123 | Release 构建 0 警告 0 错误；LanguageServer 563/563；干净七项目默认档 `--gate pr` 退出码 0（Parser 1045、Conformance 1026、Runtime 266、Backends 2479 通过 / 2 例既有 skip、Libraries 144、LanguageServer 563、Integration 155，failed=0）；`git archive` 复算 172,554 → 172,247 | 补全项字段（Detail/InsertText/SortText）由 LanguageServer 既有测试覆盖，未跑真实 LSP 客户端会话；密码回显行为仅代码审阅，未在交互终端复验；IL 发射顺序由 NumericBinaryOpHelper 既有 IL 测试覆盖 |
| P5e 1b6f48da | `Old8Lang.Compiler/{ClosureDisplayClassFactory.cs,Compilers/FuncLangValueIlCompilerExtensions.cs,Visitors/CompilerVisitor.ExpressionsAndValues.cs}`、`apps/Old8Lang.App/Commands/{CommandHelper,SignCommand,UnpackCommand,VerifyCommand}.cs`，回滚点 2fc6b641 | 删除 190 / 新增 56 / **−84**（有效行：Compiler 22,903→22,841、App 5,340→5,318） | −2,993 / 32,039 | Release 构建 0 警告 0 错误；Backends 定向 61/61（改动前后同组通过）；CLI 探针 `verify`/`sign`/`unpack` 均输出「✗ 错误: 缺少包文件路径参数」；`Assert` 三模式探针一致输出 `ok`；首轮默认档 Runtime `StopProfiling_ShouldReturnMetricsWithAllocationTotals` 并行负载下偶发断言失败（单独隔离 3/3 通过，已按硬规则登记 [Todo](../Todo.md)，未放宽断言），重跑干净默认档 `--gate pr` 退出码 0（Parser 1045、Conformance 1026、Runtime 266、Backends 2479 通过 / 2 例既有 skip、Libraries 144、LanguageServer 563、Integration 155，failed=0）；`git archive` 复算 172,247 → 172,163 | 未跑真实 LSP 客户端会话；密码回显未在交互终端复验；静态类型 token 发射由既有三模式测试覆盖 |
| P5f b8574027 | `Old8Lang.Runtime/Compiler/{CodeGeneration/LocalManager.cs,Specialization/GenericMethodSpecializer.cs,Specialization/GenericClassSpecializer.cs,Specialization/GenericIlEmitHelpers.cs}`、`Old8Lang.Runtime/GlobalFunctions/Implementations/Reflection/{GetClassInfoFunction,GetMemberInfoFunction}.cs`，回滚点 92dd7bb1 | 删除 413 / 新增 260 / **−229**（有效行：Runtime 75,813→75,584；测试新增 435 行不计入指标） | −3,222 / 31,810 | 先补特征基线：`LocalManagerTests` 新增 Clone/Restore 集合保真用例、`GenericDefaultReturnCharacterizationTests`（int/string/char 缺省返回）在旧实现定向 40/40 全绿；重构后同组 40/40，`ApiGlobalFunctionsConformanceTests` 30/30；`GetClassInfo`/`GetMemberInfo` 的 `-f`/`-il`/`-vm` CLI 探针输出与重构前一致（Foo/method/field 及非实例报错文案）；泛型缺省返回三模式探针一致（`[0]`/`[]`/NUL 字符，len=1、cmp=false）；Release 构建 0 警告 0 错误；干净七项目默认档 `--gate pr` 退出码 0（Parser 1045、Conformance 1026、Runtime 266、Backends 2485 中 2483 通过 / 2 例既有 skip、Libraries 144、LanguageServer 563、Integration 155，failed=0）；`git archive` 复算 172,163 → 171,934 | `LocalManager.Restore` 的恢复集合与原实现逐项一致（注解/只读/锁定/`FuncParameters`/`ArgumentIndices` 本就不恢复，特征测试钉住该边界）；默认值发射合并后 `Ldloca_S` 短形式改为 `Ldloca` 长形式，语义相同；string 缺省返回经全局槽归一化为 null 为实测旧行为，未改 |
| P3d-sort ccbd54c0 | `Old8Lang.Runtime/InstanceMethods/Implementations/List/` 六个 `List*SortMethod.cs` 与新增 `ListSortMethodBase.cs`，回滚点 195ffad9 | 删除 435 / 新增 106 / **−272**（有效行：Runtime 75,584→75,312） | −3,494 / 31,538 | 基线 `ApiListInstanceConformanceTests` 17/17（六排序 × 三模式，含空表/单元素/重复元素），抽取后同组 17/17；`VMNativeSequenceRegressionTests`+`NativeCollectionMethodBridgeTests`+`VMIntegrationTests` 55/55；三模式 CLI 探针 12 行输出完全一致（六排序结果、原列表不变、字符串/浮点/字符、重复元素、`Count()`）；Runtime Release 构建 0 警告 0 错误；干净七项目默认档 `--gate pr` 退出码 0（Parser 1045、Conformance 1026、Runtime 266、Backends 2485 中 2483 通过 / 2 例既有 skip、Libraries 144、LanguageServer 563、Integration 155，failed=0）；`git archive` 复算 171,934 → 171,662 | IL 调用目标由各排序类的 `XSortNativeHelper` 收敛为 `ListSortMethodBase.SortNativeHelper`（同实现，仅内部名字）；六个算法逐字保留；`Less` 移入基类，异常文案不变 |
