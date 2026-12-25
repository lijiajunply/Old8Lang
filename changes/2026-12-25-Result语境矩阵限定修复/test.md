# Result 语境矩阵限定修复

范围仅限语法 × 语境矩阵测试源、矩阵自测与记录，不改产品实现、门禁、覆盖清单或已知缺陷登记。

## 依据与语义更正

- `Docs/Old8Lang_Grammar.md` §9.4 与 `Docs/Old8Lang.ebnf` 规定 Result 后缀传播只能用于显式返回内置 `Result<T, E>` 的同步函数/方法；`ParserContext.ResultPropagation.cs` 明确拒绝 finally/defer 清理块中的传播。
- `finally`：`SYN-ERR-007` 保留真实负例并继续包裹在 `Result` 返回的 `ctxHostRun` 与 `finally` 中，预期改为 Parse / `SYNTAX_ERROR` / 第 6 行（`parsed <- parse()?`）。
- `default_argument`、`comprehension`：合法位置是显式 `Result<int, string>` 返回的同步 helper `ctxRun()` 被默认参数 / 推导式调用；helper 返回 `Ok(1)`，调用方经 `.GetOrNull()` 解包并保持输出 `1\n1`。`default_argument` 的 VM 与字节码往返仍按原规则等待 `CMD-030`，未撤销或掩盖。
- 其余语境、抽样、用例编号与缺口基线 481 均未改变。

## 自测与证据

- Release 全解决方案构建：`dotnet build Old8Lang.slnx --configuration Release -warnaserror -v minimal`，退出码 0，0 警告 0 错误。
- 定向 Conformance 测试（含 `SyntaxContextMatrixTests` 在 `O8_MATRIX_FEATURES=SYN-ERR-007` 下运行全部同特性语境、`MatrixDomainTests`、`ResourceAndAsyncContractTests`、`ResultPropagationAndAwaitUsingCrossModeTests`、`ResultCrossModeTests`、`ApiResultContractTests`、`AdjudicatedResourceTests`）：556 通过 / 0 失败 / 0 跳过；四个执行模式的逐条证据见本轮外部 evidence 目录的 `conformance-evidence.jsonl` 与 `syn-err-007-evidence-summary.json`。
- `SYN-ERR-007` 共 16 个语境（defer 仍按书面未规定不生成）：64 条模式证据中，`finally` 与 lambda/nested_closure/generator/async_function 在四模式均为 Parse `SYNTAX_ERROR`；`default_argument` 的解释器与 IL 成功，VM/VmRoundTrip 仍观察 `CMD-030` 等待基线；`comprehension` 四模式成功。
- `python3 tests/Tools/check_layout.py`：通过，0 条已登记存量债务，134 个 >600 行存量文件在基线内。
- `python3 tests/Tools/coverage_history.py`：通过，缺口 893 → 481。
