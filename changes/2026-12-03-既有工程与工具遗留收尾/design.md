# 设计方案：既有工程与工具遗留收尾

## 1. CLI `init` 模板与 `run` 脚本执行

- **根因**：`InitCommand` 生成 `scripts` 携带 `"old8lang "` 前缀（如 `"old8lang run src/main.old8"`、库模板 `"old8lang compile src/index.old8"`），而 `RunCommand.RunProjectMode` 仅匹配 `-s`/`-f`/`-il`/`-c`/`run`，导致 `old8lang run start` 报错；且 `RunFileMode` 丢弃文件名之后的选项（`--env`/`--perf`/`-D`）。
- **方案**：
  1. `InitCommand` 统一生成不带 `old8lang ` 前缀的脚本命令（`start`/`test` 用 `run ...`，`dev`/`prod` 用 `-f ... --env ...`，`library` 模板同步更新入口路径并设 `"build": "build-dll src/index.old8"`）。
  2. `RunCommand.RunProjectMode` 在分发前自动剥离首个 `old8lang` / `old8lang.app`（忽略大小写）令牌以兼容旧配置；扩展支持 `-vm`、`build-dll`/`-dll`/`compile-dll` 及历史 `compile`（映射到 `-il`）。
  3. `RunCommand.RunFileMode` 保留并透传文件参数之后的尾随选项（如 `--env`、`--perf`、`-D`）。
  4. 同步更新 `Docs/ENVIRONMENT_GUIDE.md` 中相关说明。

## 2. LSP 实时诊断文档版本校验

- **根因**：
  1. `TextDocumentSyncHandler` 未传递 `request.TextDocument.Version` 到 `DocumentManager`/`DiagnosticsScheduler`，发布 `PublishDiagnosticsParams` 时也未填充 `Version`。
  2. `DiagnosticsScheduler` 仅比较 `result.Version < version`（当前调度时的暂存版本号），在解析完成到 `publishDiagnostics` 回调之间若到达新 `didChange` 或 `didClose`，仍可能乱序发出过期诊断。
- **方案**：
  1. `DocumentParseResult` 新增 `int? ClientVersion`（保留现有单调递增内部 `long Version` 处理无版本号调用场景）。
  2. `DocumentManager` 在 `StageDocumentText`、`UpdateDocument`、`EnsureUpToDate` 透传并记录最新 `ClientVersion`，并提供原子查询/判定方法 `IsLatestDocumentVersion(string uri, long internalVersion, int? clientVersion)`（文档已关闭或存在更新的暂存/已提交版本即返回 `false`）。
  3. `DiagnosticsScheduler` 与 `TextDocumentSyncHandler` 在发布前加按 URI 串行化的版本门控：记录 `lastPublishedVersion`，丢弃 `result.Version < latestVersion`、`result.Version < lastPublishedVersion` 或文档已关闭的过期结果，并在 `PublishDiagnosticsParams` 中设置 `Version = result.ClientVersion`。

## 3. 长期调试与监控方向评估

- 对照代码库实际实现与 `Docs/DEVELOPER_TOOLS.md`：
  - **图形化调试界面**：已通过 VS Code DAP 扩展（`Old8Lang.App --dap` + `vscode-old8lang`）覆盖主流 IDE 场景；独立桌面 GUI 调试器维护成本高且收益低，结论为「以 VS Code DAP 为唯一官方图形调试前端，不自建独立 GUI」。
  - **增强条件表达式**：已实现统一只读表达式求值器（`DebugExpressionEvaluator`），覆盖短路逻辑、集合索引/切片、只读实例方法与内置函数白名单；保持「禁止副作用与用户函数调用」的安全边界，后续按需增量扩展只读方法白名单。
  - **远程调试**：已落地 `--dap --listen [host:]port --auth-token` + `pathMappings` 及非回环令牌强校验；长期可按需补充 TLS/SSH 隧道指南与多会话隔离。
  - **内存监控**：已落地 DAP `Memory & Runtime` 作用域 + VS Code Webview 性能/内存面板（托管堆 SVG 趋势、Top 10 函数耗时/分配、对象池复用率）；后续按需补充长运行进程的连续采样/快照对比。
  - **IL 模式源码级单步调试**：当前已有 `IlExecutionLocationTracker`/`IlDebugMap`/`-il --disasm` 与 `PersistedIlCompiler`；针对 `DynamicMethod` 无法挂接 PDB 的限制，评估两条路线：（a）基于 `PersistedIlCompiler` 生成 Portable PDB + .NET 原生调试器（`vsdbg`）附加；（b）在 `CompilerVisitor` 调试构建中插入 `IDebugExecutionHook` 探针复接现有 DAP。给出分阶段建议并更新 `Docs/DEVELOPER_TOOLS.md` 过时的「未来改进」清单。

## 4. VM 后端四项缺陷

1. **逻辑运算 `&&`/`||` 短路求值**：在 `BytecodeVisitor.Expressions.Operation.cs` 中，在通用二元求值之前单独拦截 `LangTokenType.And` 与 `LangTokenType.Or`：
   - `a && b`：求值 `a` → `Dup` → `JumpIfFalse end` → `Pop` → 求值 `b` → 转为布尔（或按真值语义）→ `end:`（保证结果始终为 `bool`，与解释器/IL 一致）。
   - `a || b`：求值 `a` → `Dup` → `JumpIfTrue end` → `Pop` → 求值 `b` → `end:`（统一 `ToBool` 规范化）。
2. **字节码常量池序列化支持 `System.Object[]`**：在 `ConstantPool.WriteTo`/`ReadFrom` 增加数组类型标记（如 `tag = 7` 表示 `object?[]`，`tag = 0` 表示 `null`），递归读写元素，同时支持 `string[]` 或任意支持常量元素的数组；确保 `BytecodeFile` 含枚举/Mixin/泛型等常量均可无损往返。
3. **字符串 `PadLeft`/`PadRight` 填充字符参数**：检查 `StringPadLeftMethod`/`StringPadRightMethod` 的 `ExecuteInVMInternal` 与 VM 方法分发路径，确保两参数调用时正确解析第 2 个 `char`/`string` 参数。
4. **运算符重载结果对象的 `_getitem` 返回 `null`**：排查 VM `TryCallOperatorMethod` / `ExecuteFunctionAndGetResult` / `GetIndex` 路径（待实测定位确切根因，例如返回栈帧、方法查找或 `BytecodeObjectInstance` 构造/传递问题）。

## 5. 解释器同步生成器 `for` + `yield` 死循环

- **根因**：`InterpreterVisitor.VisitForStatement` 在 `yield` 返回时经由 `finally` 执行 `manager.RemoveChildren()` 销毁循环作用域，且下一次生成器恢复重新进入 `VisitForStatement` 时再次执行 `node.Init`，导致循环变量被重置为初值。
- **方案**：参照 `WhileStatement` / `ForInStatement` 的 `GeneratorExecutionContext` 机制，为 `ForStatement` 引入基于 `GeneratorExecutionContext` 的状态保存与恢复（记录初始化已完成标志与循环变量持久槽位，在 `yield` 暂停时保留循环上下文、仅在循环自然结束或 `break`/`return` 时清理）。

## 6. IL 后端七项缺陷

1. **`GetType(string)` 反射歧义**：`GetTypeFunction.cs` 调用 `GlobalMethodInfoCache.GetMethod(typeof(ReflectionHelper), nameof(ReflectionHelper.GetType), [typeof(string)])`；同时增强 `ReflectionHelper.GetType(string)`，在 `TypeTemplate.FindType` 找不到时兼容内建类型名与 `FindNativeType`。
2. **`Task.Await()` 实例方法**：检查 `DotOperatorILHelper` 与 `TaskAwaitMethod.GenerateIlInternal`，确保原生 `Task` / `Task<T>` / `TaskLangValue` 在 IL 下均可解析并调用 `Await` / `Wait`（支持 `Task` 无返回值与 `Task<T>` 泛型返回）。
3. **`TypeLangValue.IsClass()` 等返回类型**：将 `TypeIsClassMethod`、`TypeIsInterfaceMethod`、`TypeIsPrimitiveMethod`、`TypeIsGenericMethod`、`TypeIsAssignableFromMethod` 的 IL 辅助方法返回值与 `GetReturnTypeInternal` 统一为原生 `bool`（`System.Boolean`），同时检查 `CurrentManager` 为 null 时的兜底逻辑，确保在 IL 模式中可直接用于 `Assert.True`/`Assert.False`/`if`。
4. **`Len(Dict())` 与 `Dict().Count()`**：`DictFunction.GenerateIlInternal` 改为发射 `new Dictionary<object, object>()` 并声明返回 `typeof(Dictionary<object, object>)`（与字典字面量 `{"a": 1}` 在 IL 中保持完全一致）；同时在 `LenFunction.GenerateIlInternal` 补充对 `ILangList`（含 `DictionaryLangValue`）直接调用 `ILangList.GetLength()` 的支持，确保任何返回 `DictionaryLangValue` 的 API 也能用于 `Len(...)`。
5. **`IsInstanceOf` / `HasMember`（及 `HasMethod`/`HasField`）**：在 `ReflectionHelper` 中为原生 CLR 实例（IL 动态程序集用户类）补齐基类链/接口类型名匹配及字段/方法/属性反射查询。
6. **`Char(int)`**：修复 `CharFunction.GetReturnTypeInternal` 错误返回 `typeof(double)` 的 bug（应为 `typeof(char)`），以及 `GenerateIlInternal` 中 `int` 未装箱直接调用 `Convert.ToChar(object)` 导致 `InvalidProgramException` 的 bug（改用 `Convert.ToChar(int)`）。
7. **扩展 JSON 全局函数**：在 `JsonFunction.cs` 中为 `JsonDeserialize`、`JsonDeserializeFromFile`、`JsonSerializeToFile`、`JsonIsValid`、`JsonMinify`、`JsonPrettify`、`JsonMerge`、`JsonCompare`、`JsonGetValue` 实现统一的静态 Helper，并接入 `GenerateIlInternal` 与 `ExecuteInVMInternal`，使三端行为完全对齐。

## 7. 受影响程序集

- `Old8Lang.App`（CLI）
- `Old8Lang.LanguageServer`（LSP）
- `Old8Lang.Runtime`（GlobalFunctions、InstanceMethods、ReflectionHelper、ConstantPool、ForStatement 生成器状态）
- `Old8Lang.Interpreter`（`InterpreterVisitor.VisitForStatement`）
- `Old8Lang.Compiler`（`DotOperatorILHelper` 等，按需）
- `Old8Lang.VirtualMachine`（`BytecodeVisitor`、VM 指令/辅助）
- `Old8Lang.Tests`、`TestFiles/`、`Docs/`
