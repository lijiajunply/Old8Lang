# 第四十一批：原生 extern 符号解析时点与错误码三模式统一（2026-12-13）

## 1. 契约裁决

**裁决：三种模式都在「首次调用」时解析原生符号；缺符号统一为可捕获的 `METHOD_NOT_FOUND_ERROR`，缺库/库格式错误统一为可捕获的 `IO_ERROR`。**

理由：

1. **与 IL 的固有模型一致，且不牺牲动态性**：IL 用 `DefinePInvokeMethod` 生成的 P/Invoke 由 CLR 在首次调用时解析，本身就是延迟解析；若改成导入时解析，IL 需要在声明处主动 `NativeLibrary.Load/GetExport`，等于把「声明」变成「绑定」，与动态语言只登记符号的语义相反。
2. **VM 已经是该契约**：`LoadExtern` 只创建 `ExternFunctionWrapper`，第一次 `CallExtern` 才加载库与符号并抛 `MethodNotFoundError`；只需把解释器与 IL 对齐，改动面最小。
3. **错误码语义正确**：缺符号是「方法/入口点找不到」，`METHOD_NOT_FOUND_ERROR` 比 `INVALID_OPERATION_ERROR`（解释器原值）或泛化 `RUNTIME_ERROR`（IL 原值）更精确；缺库是 IO 资源问题，继续用 `IO_ERROR`。两者都是语言级 `Old8Exception`，可被 `try/catch` 捕获并读取 `e.ErrorCode`。
4. **「只声明不调用不报错」符合延迟绑定直觉**：方便平台相关配置（例如同一脚本在 macOS 声明 `libc.dylib`、在 Windows 声明 `msvcrt.dll`）在未走到的分支上不因缺符号中断。

放弃的备选：「三模式导入时解析，统一 `INVALID_OPERATION_ERROR`」。它能复用解释器现有实现，但要把 IL 改成声明期主动探测、VM 改成 `LoadExtern` 立即解析，三处都要新增绑定逻辑，且把不可用的库/符号变成脚本启动失败，成本与语义都更差。

## 2. 修复清单

| 位置 | 修复内容 |
|---|---|
| `Old8Lang.Runtime/ExternProviders/NativeExternBindingErrors.cs`（新增） | 共享诊断：`MissingSymbol` → `MethodNotFoundError`、`LibraryLoadFailure` → `IOError`、`Translate` 把 `EntryPointNotFoundException` / `DllNotFoundException` / `BadImageFormatException` 映射为语言错误，其余异常原样返回。 |
| `Old8Lang.Runtime/ExternProviders/NativeDllProvider.cs` | 解释器 `LoadFunctions` 只登记 `NativeDelegateFuncLangValue`，委托解析放到首次调用（`ResolveNativeDelegate`）；IL `CreatePInvokeMethod` 额外生成同签名的托管包装方法 `__extern_<name>`，方法体为 `try { call pinvoke } catch (Exception ex) { throw Translate(ex, dll, func) }`，`DelegateVar` 登记包装方法。符号仍由 CLR 在包装方法首次调用 P/Invoke 时解析。 |
| `Old8Lang.Runtime/AST/Expression/Value/Special/NativeDelegateFuncLangValue.cs` | 委托改为 `Lazy<Delegate>`，新增「延迟解析器」构造重载；首次 `Run` / 命名参数重排时解析，解析失败在调用点抛语言错误。相等性只按函数名比较，避免为了比较触发解析。 |
| `Old8Lang.VirtualMachine/Bytecode/Interop/ExternFunctionWrapper.cs` | 原生库加载改为统一走 `NativeExternBindingErrors`：`DllNotFoundException`/`BadImageFormatException` → `IO_ERROR`，缺符号 → `METHOD_NOT_FOUND_ERROR`（解析时点不变，仍是首次调用）。 |
| `Docs/MODE_SUPPORT.md` §12 | 原生 C 库一行改为「首次调用解析、只声明不调用不报错、缺库 `IO_ERROR`、缺符号 `METHOD_NOT_FOUND_ERROR`（2026-12-13 起三模式一致）」，并在「本次复核修正的条目」新增本批说明。 |
| `Docs/ADVANCED_TOPICS.md` NativeDllProvider | 补充解析时点与错误码说明。 |
| `tests/Old8Lang.Tests.Conformance/.../ModulesTypesConformanceTests.cs` | `SYN-MOD-003-E1` 由「解释器 `INVALID_OPERATION_ERROR` + IL `RUNTIME_ERROR` + VM `METHOD_NOT_FOUND_ERROR` 三套期望」改为三模式共同 `METHOD_NOT_FOUND_ERROR`，删除 `ModeOverrides`。 |
| 既有解释器 extern 测试 | `ExecuteNativeDll_NonExistentDll_ThrowsException`、`Extern_EmptyFileName_ThrowsException`、`Extern_SpecialCharactersInPath_HandlesCorrectly` 增加调用并改为期望 `IOError`；`ExecuteNativeDll_NonExistentFunction_ThrowsException`（Windows）改为 `MethodNotFoundError`。 |

## 3. 证据

**探针**（`/tmp/b41-extern/`，macOS，`libc.dylib`）

| 探针 | 场景 | 修复前 `-f` / `-il` / `-vm` | 修复后 `-f` / `-il` / `-vm` |
|---|---|---|---|
| `no_call.old8` | 仅声明缺符号不调用 | `INVALID_OPERATION_ERROR`（导入阶段中断） / `after extern` / `after extern` | 三模式均输出 `after extern` |
| `call_catch.old8` | 调用缺符号，`try/catch (e)` 打印 `e.ErrorCode` | 导入阶段 `INVALID_OPERATION_ERROR`（catch 不生效） / `caught:RUNTIME_ERROR` / `caught:METHOD_NOT_FOUND_ERROR` | 三模式 `caught:METHOD_NOT_FOUND_ERROR` + `done` |
| `missing_lib.old8` | 调用不存在的库 | 解释器导入阶段 `INVALID_OPERATION_ERROR`，IL/VM `IO_ERROR`（VM 为 `DllNotFoundException` 桥接） | 三模式 `caught:IO_ERROR` + `done` |
| `bad_format.old8` | 把文本文件当 `.dylib` 加载 | 解释器 `INVALID_OPERATION_ERROR`，IL `RUNTIME_ERROR`，VM `IO_ERROR` | 三模式 `caught:IO_ERROR` + `done` |
| `real_symbol.old8` | `extern "libc.dylib" func abs(value:int) -> int`，`abs(-42)` | 三模式 `42` | 三模式 `42`（无回归） |

**命令**

```bash
export PATH="/usr/local/share/dotnet:$PATH"
dotnet run --project apps/Old8Lang.App -- -f|-il|-vm /tmp/b41-extern/<file>.old8
```

## 4. 回归

新增 `tests/Old8Lang.Tests.Backends/Compiler/Extern/ExternBindingContractTests.cs`（`[Collection("Sequential")]`，三模式内联断言）：

- `MissingSymbol_DeclaredButNotCalled_AllModesProceed`
- `MissingLibrary_DeclaredButNotCalled_AllModesProceed`
- `MissingSymbol_Called_ThrowsCatchableMethodNotFoundInAllModes`
- `MissingLibrary_Called_ThrowsCatchableIoErrorInAllModes`
- `MalformedLibrary_Called_ThrowsCatchableIoErrorInAllModes`
- `ValidSymbol_Called_AllModesReturnSameResult`

**实测**

| 命令 | 结果 |
|---|---|
| `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~ExternBindingContractTests"` | 6 passed，0 failed |
| `dotnet test tests/Old8Lang.Tests.Backends/... --filter "FullyQualifiedName~Extern"` | 76 passed，0 failed |
| `dotnet test tests/Old8Lang.Tests.Conformance/... --filter "FullyQualifiedName~ModuleTypeContract_PassesThreeModes"` | 31 passed，0 failed（含更新后的 `SYN-MOD-003-E1`） |
| `dotnet test tests/Old8Lang.Tests.Backends/... --configuration Release`（全量默认档） | 2201 passed，2 skipped，0 failed（1 m 43 s） |

## 5. 遗留

- 任务要求不改 `changes/Todo.md` 与 `test.md`；本条 Todo 的核销状态由后续批次统一处理。
- 原生调用本身的宿主异常（非绑定失败，例如封送参数错误）仍按各模式原有兜底归类，不在本批统一范围内。
- 解释器延迟解析使用 `Lazy<Delegate>`（`ExecutionAndPublication`），同一 extern 函数并发首次调用只会解析一次；库句柄仍与旧实现一样不主动 `NativeLibrary.Free`，沿用进程生命周期。
