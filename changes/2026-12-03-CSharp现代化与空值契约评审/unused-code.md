# 未使用变量、字段与参数专项检查

日期：2026-12-03。补充此前现代 C# / NRT 评审。结论：确实存在，且普通构建的两条 nullable 警告没有覆盖这类问题。

## 检查范围与结果

针对 `Old8Lang.sln` 的全部项目运行 SDK 内置 Roslyn 代码样式分析，检查 IDE0059、IDE0060、IDE0051、IDE0052、IDE0064。没有修改 C# 实现；`dotnet format` 使用 verify 模式，构建分析配置通过临时 targets 注入。

| 规则 | 含义 | 生产代码 | 测试 | 基准 | 合计 |
| --- | --- | ---: | ---: | ---: | ---: |
| IDE0059 | 某次赋值的值后续未使用 | 40 | 46 | 12 | 98 |
| IDE0060 | 未使用参数 | 77 | 0 | 3 | 80 |
| IDE0052 | 私有成员只写不读 | 11 | 33 | 0 | 44 |
| IDE0051 | 未使用私有成员 | 18 | 5 | 0 | 23 |
| IDE0064 | 未赋值私有字段 | 0 | 0 | 0 | 0 |
| 合计 | | 146 | 84 | 15 | 245 |

共涉及 158 个文件、14 个项目。生产代码含 CLI、CodeGen、LSP、扩展库，排除 Tests/Benchmarks。诊断按文件、行、列、规则和消息去重。没有命中的项目只表示这五条规则未报告问题。

完整位置见 [unused-code-diagnostics.tsv](unused-code-diagnostics.tsv)。这 245 条是静态诊断，不等于 245 个运行时缺陷，也不是可无条件删除的 245 个变量。尤其 IDE0059 可能只是变量的初值多余，变量本身仍然需要。

## 人工核查的代表项

| 优先级与类别 | 文件和位置（相对仓库根） | 发现及处理建议 |
| --- | --- | --- |
| P3，纯冗余局部值 | Old8Lang.Syntax/LangParser/Parsers/PrimaryParser.Collections.cs:26 | savedIndex 保存 CurrentIndex 后没有读取，可删除局部声明及过时注释；仍需运行解析相关测试 |
| P3，纯冗余字符串计算 | Old8Lang.Runtime/ExternProviders/CSharpDllProvider.cs:205 | classNamePart 截取后没有读取；删除该局部及其字符串分配，保留 namespacePart 推断逻辑 |
| P3，多余初值 | Old8Lang.Runtime/InstanceMethods/Implementations/List/ListRemoveMethod.cs:34 | isEqual=false 在所有 if/else 路径都被覆盖；可改成 `bool isEqual;`，不能删除后续比较变量与逻辑 |
| P3，未使用 out 值 | Old8Lang.LanguageServer/Services/DebugProfilerService.cs:100 | TryGetValue 的 existingSession 没使用；可用 out _，或保持锁内语义改 ContainsKey；StopProfilingSession 仍需执行 |
| P3，析构变量 | Old8Lang.Concurrency/Concurrency/ResourceManager.cs:989 起 | Shutdown 多个 foreach 的 wrapper 没有读取；可将未用元素改为 discard，保留 TryRemove 返回的 removedWrapper 的 Dispose，不能误删资源释放 |
| P2，需要保留副作用 | Old8Lang.Compiler/Linq/LinqExpression.Compiler.cs:38、108 | rangeVarLocal 未读取，但右侧 GetOrCreateRangeVariable 会获取或注册 IL 局部槽；可以移除左侧绑定，不能直接删除整句调用 |
| P2，需要保留解析推进 | Old8Lang.Syntax/LangParser/Parsers/StatementParser.Assignment.cs:120、130 | assumptionType 被读取拼接但最终未消费；可疑为丢弃类型注解，也可能只是消费语法。先明确类型注解契约；Expect 调用必须保留，不能以清理变量为由删除语法推进 |
| P2，可能遗漏配置接线 | Old8Lang.Runtime/Interpreter/VariateManager.cs:82 | GetPackageManager 计算 projectRoot，随后 new PackageManager() 未传入该结果；需核查项目根定位设计，再决定接线或删除，不能据此直接断言功能失效 |
| P2，公共参数语义 | Old8Lang.App/Services/PackageService.cs:120 | InstallPackageAsync 的 isDevelopmentDependency 完全未使用；需检查依赖分类由哪一层负责，判断是冗余兼容参数还是缺失行为，不直接删除公开参数 |
| P2，状态对象冗余依赖 | Old8Lang.Runtime/AsyncGeneration/GeneratorStateMachine.cs:53、68 | Function 只在构造器赋值，没有读取；与前次 N4 中 BuildFromFunc 传 null! 的问题关联。核对反射依赖后优先去掉不必要存储；公开构造签名是否调整单独评估 |
| P2，测试清理需保持执行 | Tests 中 46 条 IDE0059 | 测试经常为了验证调用、异常或副作用而忽略结果；移除接收变量应保留调用及必要断言，不直接删除整行 |
| P2，基准意图 | Old8Lang.Benchmarks/Benchmarks/Reflection/SimpleReflectionBenchmark.cs:72–74 等 | 结果未用，但反射查询就是被测工作；不能删除被测操作。后续若规范基准消费方式，应确认执行没有被优化掉，而非将诊断自动修复视为性能优化 |

详表保存完整仓库相对路径。以上只人工核查代表项，完整清单其余项尚待逐项分类。

## 评断与处理顺序

1. 先处理局部纯值、冗余初值、无用 out/解构变量。这些以可读性改进为主，不夸大性能收益。
2. 再核查私有成员。删除前搜索反射、字符串名称、序列化、框架约定或动态调用，尤其本项目包含 IL、extern 与代码生成，不能只依据 C# 静态引用数。
3. 参数分为私有实现细节、接口/委托约定、公共 API、尚未完成的功能接线。只能在明确可兼容后删除签名；重命名为 `_` 只能表达有意忽略，不能代替业务判断。
4. 有状态变更、token 消费、IL 注册、资源创建/释放、基准测试的调用，先保留调用，再清理绑定；必要时用 `_ = ...` 明确忽略返回值。
5. 同一任务可在后续分批加入 IDE0059/IDE0051/IDE0052 的分析门禁；IDE0060 先分类公共边界。不要一次对全部项目执行自动修复。

这次是检查并补方案，不是清理实现。语法行为/API 变动另按原计划的兼容性和分模式测试要求验收。未对表中“可能遗漏”项下功能缺陷结论，因此没有把未经验证的候选当作已复现故障写入全局 Todo。

## 为什么原先 build 看不见

SDK 默认命令行构建不启用全部代码样式分析。必须启用 EnforceCodeStyleInBuild，并配置相应 IDE 诊断的严重性；分析器也无法证明反射等动态用途不存在。参见 [Microsoft 代码分析说明](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/overview)、[IDE0059 规则](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/style-rules/ide0059)、[IDE0051 规则](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0051)。

本次核查不是 Rider/ReSharper 全套 inspection，也没有覆盖全部未使用 using、冗余条件或跨项目 public 死代码；不得由这份清单推断整个项目已无其他冗余。

## 可复现配置

本目录的 `unused-code.globalconfig` 和 `unused-code.targets` 仅通过显式传参加载，不修改默认项目策略。使用仓库根绝对路径设置 `CustomAfterMicrosoftCommonTargets` 后按 test.md 命令构建。它们作为评审取证配置保留，不代表已经决定将全部现存诊断升级为日常构建警告。

## 开发期间的处理与剩余判断（2026-12-04）

- Roslyn 复测从原 245 条变为 181 条；期间增加及修改了测试，不能将差值直接解释为完成数量。后续又处理了原先仍报告的 `projectRoot` 和数组解构注解的无用绑定，具体复测以最新记录为准。
- `VariateManager.GetPackageManager()` 及 `PackageManager.AddSearchPathsFromSourceFile()` 在仓库中没有调用方；`GetPackageManager` 构造的兼容管理器使用全局包目录，项目模式主加载路径另有实现。原 `projectRoot` 计算既不参与构造也不参与查找，删除死计算，不把目录当成 `packagesDir` 误传或改变主加载策略。
- 数组解构的可选类型名与 `?` 原先仅被读取、拼接后丢弃，AST 没有保存它们；保留 token 消费与错误检查，只删除无用绑定。现有权威语法文档未定义这种注解的语义；未在本轮推断或新增类型检查。解析测试覆盖无注解、有注解、可空注解及缺失类型名。
- 保留对 `DefineMethod`、`DefineDefaultConstructor` 和异步生成器编译等有副作用的调用，只移除其未读取返回值；测试侧对未检查的成员访问结果补充断言，对不使用的元组返回项用 discard。

## 最终逐项核查与收尾结论（2026-12-04）

- 从剩余 113 条诊断（IDE0051: 11、IDE0052: 3、IDE0059: 22、IDE0060: 77）逐项核查清理完毕；最新复测共 **30 条** 去重诊断（全部为公开方法 `IDE0060`），其中 `IDE0051`、`IDE0052`、`IDE0059`、`IDE0064` 及全部非公开 `IDE0060` 均已 **清零**。
- **IDE0059（22 → 0）**：测试侧改用 discard、移除未读取局部绑定或补充 `Assert.Same` / `Assert.IsType` 断言；基准侧保留解析与反射被测操作（改用 `_ = ...` 或 `out _`，并为 `MemoryLeakTest.stats1` 补充上限断言）。
- **IDE0051（11 → 0）**：移除 `ResourceManager` 未接入的闲置定时器死代码（`CleanupTimer`/`_cleanupTimer`/`CleanupResources`/`AutoCleanupIntervalMinutes`）、`OrmWrapper.Query` 非泛型死重载、`CompletionHandler.GetSymbolCompletions`、`DocumentManager.BuildSymbolTable`、`VirtualMachine.RegisterTask`（及 `_nextTaskId`）和 5 个测试类未调用私有辅助方法；`VMThreadWrapper._status` 显式初始化为 `StatusCreated`。
- **IDE0052（3 → 0）**：移除 `PackageService.ProjectRoot` 与 `GetProfilingStatusHandler._logger` 冗余字段（保留公开/DI 构造签名并在构造体或处理入口显式丢弃）；移除 `SymbolTableBuilder._sourceCode` 及同程序集未用的可选参数传递。
- **IDE0060（77 → 30）**：清理全部 44 条私有/内部方法及基准内部工具入口的未使用参数（含级联暴露的 `ExecuteHotOperation`、`RunValidate`/`RunQuickCompare`、`GenerateSpecializedClassMembers`、`EmitDeclaredMethodBody`、`DefineMethod`/`DefineMethodInternal`）。
- **保留的 30 条公开 `IDE0060`（均经核查，不破坏公开签名或约定）**：
  - **委托/可调用/Visitor 约定（8 条）**：`TaskHelper.ReturnNull(Task)`（`ContinueWith` 委托签名）、`TypeInferenceVisitor.VisitClassMemberId(ClassMemberId)`、`AsyncGeneratorLangValue.Run(manager, args, obj)`（2）、`GeneratorLangValue.Run(manager, args, obj)`（2）、`FuncLangValue.RunGenerator(..., obj)`、`NativeDelegateFuncLangValue.Run(..., obj)`。
  - **构造函数重载消歧标记（3 条）**：`CSharpDllImportDeclaration(..., bool importAll)`、`CSharpDllImportDeclaration(..., bool isClassImport)`、`NativeStatement(..., bool isAliasImport, ...)`。
  - **公开 API 兼容与对称占位（19 条）**：`PackageService.InstallPackageAsync(..., isDevelopmentDependency)`、`DebuggableInterpreter.CreateDebuggableManager(..., debugger)`、`SymbolFinder.FindTokenAtPosition(..., sourceCode)`、`ModelPredictor.GetFeatureImportance(..., featureColumnName)`、`PerformanceCollector.RecordFunctionStart(..., sourceFile, lineNumber)`（2）、`BytecodeCompiler.FreeLocal(localIndex)`、`TypeTemplate.InstantiateGeneric(..., typeAnnotationManager, ...)`、`FuncLangValue.InstantiateGeneric(..., typeAnnotationManager, ...)`、`ThreadLangValue(..., parameter, ...)`、`TypeLangValue.GetTypeTemplate(manager)`、`GeneratorStateMachineBuilder.Build(..., arguments)`、`LocalManager.GetOrCreateLocalVar(name, type)`、`GenericMethodSpecializer.InferTypeArguments(..., local)`、`VMReflectionHelper.GetInterfaces(vm, className)`（2）、`GenericTypeInference.InferFunctionTypeArguments(..., position)`、`GenericTypeInference.InferClassTypeArguments(..., position)`、`TypeInferenceEngine.InferExpressionType(..., localManager)`。
