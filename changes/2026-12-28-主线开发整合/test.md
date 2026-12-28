# 验证记录

整合前 python3 tools/dev_check.py 通过布局检查，在 VM 编译阶段出现 CS7036 与 CA1031。

## 2026-12-28 本地检查

`08dca08a7` 修复调用位置传递和同步等待的异常处理。Debug 增量构建通过，0 警告、0 错误，Architecture 79 项通过。以下各组分别执行，计数不作去重汇总。

| 项目 | 过滤条件或命令 | 通过 |
|---|---|---:|
| Backends | VMAwaitBoundaryRegressionTests、VmStaticNativeSourcePositionTests、VmLoopEntryTests | 184 |
| Conformance | GenericStaticMemberCrossModeTests、InheritedStaticMethodAndGenericStaticFieldCrossModeTests | 15 |
| Parser | NamedArgumentShorthandParserTests、AsyncResultPropagationParserTests | 25 |
| LanguageServer | Services.Dsl、NamedArgumentShorthandLanguageServerTests，排除 Performance 与 EnvironmentRequired | 60 |
| Integration | PlaygroundPreflight | 223 |
| 云端验收工具 | `python3 -I tests/Tools/test_cloud_acceptance.py` | 33 |

.NET 定向组使用 `dotnet test`、`--no-build` 和 FullyQualifiedName 过滤。未运行真实云任务、跨平台 GUI、浏览器手工验收或正式性能测量。补充触发的全量契约用例运行被中断，未纳入通过记录。
