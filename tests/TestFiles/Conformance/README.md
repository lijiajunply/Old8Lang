# TestFiles/Conformance — 共享文件契约套件

跨三种执行模式（`-f` 解释、`-il` IL、`-vm` 虚拟机）共享的 `.old8` 文件用例。
本目录是 `TestFiles/` 下唯一不按模式分目录的例外，规则如下。

## 真值源：`manifest.json`

- **`entries`**：唯一会被执行的入口。每条声明：
  - `file`：相对本目录的入口路径（目录结构会被原样复制到临时工作区）；
  - `modes`：覆盖模式，必须是 `Interpreter` / `Il` / `Vm`；
  - `resources`：入口依赖的资源文件（含被导入的模块、读取的数据），相对本目录；
  - `expectation`：`kind=success` 时写 `stdout`、`completionMarker`、`expectedFiles`；
    `kind=error` 时写 `stage`、`errorCode`、`exceptionType`、`line`；
  - `environmentDependencies`、`timeoutMs`、`lastLineErrorMarker`。
- **`resources`**：全部依赖资源的总表。只复制、不执行；`lib/util.old8` 这类模块
  出现在这里而不是 `entries`，因此不会被当成测试用例。
- **不变量**：目录下每个 `.old8` 必须恰好是 `entries` 之一或 `resources` 之一（xUnit
  文件桥接会校验）；入口不许与资源重名；入口声明的资源必须出现在总表。

## 末行 `error` 标记

负例文件最后一行写 `error` 或 `// error`（大小写不敏感）。两个运行入口都会在准备源码时
把该行替换为空行并保留原始行号，因此标记本身绝不会被当作可执行语句。负例必须在清单里
另有精确的错误码/阶段/行号预期，不能只依赖「非零退出码」。

## 两个运行入口，共用同一份期望

| 入口 | 用途 |
|------|------|
| `tests/Old8Lang.Tests.Conformance/FileBridge/FileConformanceBridgeTests.cs` | xUnit 进程内三模式契约 + 清单完整性校验 |
| `run_conformance_tests.sh`（本目录内执行） | 真实 CLI 验收：逐入口、逐模式运行并输出 PASS/FAIL 摘要 |

两者都从 `manifest.json` 读取期望，不各自维护期望值。CLI 侧的 IL/VM 计时横幅与
`[编译信息]` 行在比较前会被归一化掉。

## `{{TEMP_DIR}}` 占位符

源码里引用工作目录时一律写 `{{TEMP_DIR}}`，两个入口会把它替换为各自独立的工作区路径。
相对导入按**入口源文件所在目录**解析，不依赖进程当前工作目录。

## 新增用例

1. 在合适子目录放入口 `.old8` 与依赖资源；入口最后一步 `PrintLine` 输出唯一完成标记。
2. 在 `manifest.json` 的 `entries` 登记入口与全部资源，依赖资源同时加入 `resources` 总表。
3. 运行 `cd tests/TestFiles/Conformance && ./run_conformance_tests.sh` 与
   `dotnet test tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj --filter "FullyQualifiedName~FileConformanceBridge"`。
4. 不要在本目录放只是被导入的辅助模块而不登记——它会在清单完整性检查中失败。

## 逐模式覆盖：`modeOverrides`

入口的 `expectation` 描述默认契约；某些模式明确不支持该入口时，可在 `modeOverrides`
中按模式名（`Interpreter` / `Il` / `Vm`）覆盖预期：

- `kind=unsupported` 必须提供 `differenceDocAnchor`，并可写 `stage`、`errorCode`、
  `messageContains`、`line`，用于要求该模式以语言级错误明确拒绝（例如 Gui 模块在
  IL/VM 下报 `MODE_UNSUPPORTED_ERROR`），而不是静默成功或换成其他后端。
- `kind=error` 可用于不同模式诊断细节不同但仍须失败的场景；`kind=success` 不允许出现在覆盖里。
- 至少保留一种受支持模式的成功观察或错误契约，`CommonExpectation` 始终作为默认预期保留。
