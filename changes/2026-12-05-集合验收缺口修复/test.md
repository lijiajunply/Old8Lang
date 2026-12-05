# 集合验收缺口修复测试报告

日期：2026-12-05。没有新增语法或 AST 节点，无需修改语法定义或生成 Visitor。

## 失败基线

命令：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter 'FullyQualifiedName~CollectionAcceptanceGapTests|FullyQualifiedName~Closure_CapturedCollectionIndexAssignment|FullyQualifiedName~DynamicCollections_PersistedDllAndProcess'`。

10 项中 8 失败、2 通过：4 条 DLL 集合案例 TypeLoadException，3 条 JSON 案例失败，1 条 VM 捕获集合案例 NameError。日志：[baseline.txt](artifacts/baseline.txt)。

## 修复与专项回归

命令：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --filter 'FullyQualifiedName~CollectionAcceptanceGapTests|FullyQualifiedName~Stage4CollectionOptimizationTests|FullyQualifiedName~VMClosureTests|FullyQualifiedName~AwaitInConditional|FullyQualifiedName~CliDllCompilationTests'`。

61 项通过，覆盖解释/内存 IL/VM 集合语义、5 条原始集合语义的 DLL 加载与独立进程、JSON 小数/嵌套/null/布尔/转义字符串、VM 捕获集合的只读/只写/连续修改/捕获键/嵌套索引。[targeted.txt](artifacts/targeted.txt)。中间 JSON 转换回归曾暴露包装字符串被当作 ILangList 递归处理，已显式处理字符串/字符；初始中间结果保留在 [fixed-initial.txt](artifacts/fixed-initial.txt)，不作为最终结果。

C# 泛型签名消费在之后增强：`CompileToDll_ClassLibrary_CSharpProjectCanReferenceAndInvoke` 新增 Old8 导出 list 参数/返回值，真实 C# 项目以 `List<object>` 接收并传回，输出 `items=2`。独立复跑 1 项通过：[csharp-collections.txt](artifacts/csharp-collections.txt)。

## 构建与完整默认档

- `dotnet build Old8Lang.sln`：通过，0 警告、0 错误。[build.txt](artifacts/build.txt)。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build`：7,585 通过，3 原有跳过，0 失败。[default.txt](artifacts/default.txt)。此全量运行在最后增强既有 C# 消费测试之前；增强后的测试已单独构建并通过，生产代码此后未修改。
- `dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter 'FullyQualifiedName~Old8Lang.Tests.Architecture'`：73 项通过。[architecture.txt](artifacts/architecture.txt)。

## 脚本模式验证

依次执行 `dotnet run --no-build --project Old8Lang.App -- <mode> <file>`，mode 顺序为 `-s` → `-f` → `-il` → `-vm`；每一级全部通过后再进入下一级。

文件：

- `TestFiles/InterpreterTests/json_nested_roundtrip.old8`
- `TestFiles/VirtualMachine/captured_collection_index.old8`
- `TestFiles/CompilerTests/stage4_dynamic_collections.old8`

12 次命令退出码均为 0，执行模式均输出 PASS。[cli-modes.txt](artifacts/cli-modes.txt)。脚本分别保存在其主要回归模式目录，语法检查直接复用相同文件。

## await 偶发项调查

新增 `AwaitInConditional_RepeatedCallsPreserveBothBranchResults` 的 delay=0/1/10 三组，每组 50 次双分支调用，覆盖同步完成与挂起恢复。检查状态机分派、awaiter 保存恢复与返回字段路径，未找到可确定的根因。

命令：`dotnet test Old8Lang.Tests/Old8Lang.Tests.csproj --no-build --filter 'FullyQualifiedName~AwaitInConditional'`，五轮独立进程，每轮 4 项通过；总计原用例 5 次、新增分支调用 1,500 次通过。[await-repeat.txt](artifacts/await-repeat.txt)。默认档也通过。未修改 async 实现，无法据此证明偶发缺陷已修复，该 Todo 继续保留。

## 其他发现与结论

JsonCompare 的字符串比较使用 GetRawText，等价转义写法可能判为不等；本次字符串往返使用 JsonElement.DeepEquals 校验解码后的内容，此无关缺口已记入全局 Todo，未修改比较实现。

三项稳定集合缺口已修复并勾选；await 偶发项调查与新增覆盖完成，根因仍待确认。未运行扩展性能档，本次没有性能/并发实现修改。
