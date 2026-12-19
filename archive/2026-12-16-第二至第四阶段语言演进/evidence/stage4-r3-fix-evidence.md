# 第四阶段 R3 外部身份碰撞修复证据（2026-12-18）

审核报告：`changes/2026-12-16-第二至第四阶段语言演进/evidence/stage4-codex-review-r3.md`
基线：`dd2397d10eee1fd009cecba0aa50c86598cac07b`（保留全部第四阶段未提交成果）

## 0. 约束

- 未改写原 R1/R2/R3 审核报告、4.4 核验、历史 raw 日志与 `archive/`；未编辑/暂存/回退/清理保护文件 `Docs/README.md`、`Docs/examples/*`、`changes/Todo.md`（修复后 `/tmp/old8-phase4.rDUPzu/files` 哈希复核一致）。
- 未派人/启动审核代理/agy；未暂存/提交/推送/建分支/工作树/发布；仅本地合成与正式测试验证。

## 1. R3-1 修复

- **根因**：`Old8Lang.Runtime/Execution/UnionRuntime.cs` 的 `ToExternalModuleKey` 对临时顶层截断、无项目根取末尾两段、项目根只取相对路径，导致 `one/lib/state.old8` 与 `two/lib/state.old8` 外部 `$unionId` 相同，错误模板可恢复。
- **新身份规则**：
  - 项目/包内：`project:<转义逻辑项目身份>:<转义完整项目根相对路径>`。逻辑身份：最近根 `o8package.json` 的有效 `name`；无有效 name 时取根目录名；`o8package.json` 不存在时按 `.git`（文件/目录）或 `Old8Lang.slnx` 根目录名。路径保留全部层级，逐段 `Uri.EscapeDataString`，不使用临时目录/tail 截断。
  - 无稳定项目根：`standalone:<转义规范化绝对路径>`（唯一定位）；移动/改名改变身份，旧 JSON 新模板明确拒绝。
  - 虚拟源码名 `<...>` 与空文件名保持原样；空文件名仅限同一内联源码上下文。
  - 恢复端保持严格精确校验 `$union`/`$unionId`/`$typeArgs`/`$tag`/`$payload`；旧格式、R2 截断/无命名空间身份与未知身份均报 `INVALID_OPERATION_ERROR`，不猜测兼容。
  - 重定位契约：项目整体复制/移动到新绝对位置且逻辑身份与相对路径不变时 `$unionId` 不变；项目/包改名、独立脚本移动须重序列化/校正。相同逻辑身份+相对路径视为同一逻辑项目命名空间（用不同 `name` 或根目录名隔离）。
- **持久化补齐**：`Old8Lang.Runtime/Execution/RecordRuntime.cs` `TryGetIlRecord` 在持久化 DLL 独立加载（新 AssemblyLoadContext/子进程）时从 `IlUnionMetadataAttribute` 恢复 union 隐藏字段视图，使 `LangObject._eq`/哈希/JSON 往返在持久化 IL 生效；VM v2.2 字节码带源路径往返保持项目身份。
- **文档/注释**：更新 `UnionRuntime.GetExternalDeclarationIdentity` XML 注释与实现一致；同步 `Docs/Old8Lang_Grammar.md`（5.7.11 union JSON/身份/迁移）、`Docs/API_REFERENCE.md`（JsonDeserializeRecord）、`Docs/MODE_SUPPORT.md`（union 行）、`Docs/CHANGELOG.md`、`design.md`（R2-2 注记 + R3 决定）；`e1_union_identity.old8` 去除路径相关原始 JSON 打印，manifest/资源索引刷新。

## 2. 正式回归覆盖

- `Stage4UnionCrossModeTests.JsonIdentity_DistinguishesFullPathsAndProjectNamespaces_AllModes`：同项目 `one/lib` vs `two/lib`；不同 `.git` 根 `projectA`/`projectB` 同相对路径；不同 `o8package.json` 包名 `pkg-alpha`/`pkg-beta` 同路径；同声明往返；跨模板拒绝。
- `Stage4UnionCrossModeTests.JsonIdentity_AllowsProjectRelocationAndRejectsStandaloneMove_AllModes`：项目复制到不同绝对根后 `$unionId` 不变且三模式输出一致；独立脚本 `standalone:` 移动后旧 JSON 模板恢复三模式均 `err:InvalidOperationError`。
- `Stage4UnionCrossModeTests.JsonIdentity_StandaloneSiblingDirectoriesWithSameTailPath_AllModes`：无项目根 `one/lib`/`two/lib` 同尾路径运行期 false 且跨模板恢复拒绝。
- 既有 `JsonStrictUnionFormatAndLegacyErrors_AllModes`、`JsonIdentity_DistinguishesDeclarationAndGenericIdentity_AllModes` 更新新格式期望并保持旧格式/泛型错误边界。
- `Stage4PersistedIlTests.UnionAndResultPrelude_PersistedDllAndProcess`：新增持久化 IL JSON 身份输出（`union:project:old8-stage4-persist:main.old8:1:0:LoadState`）与 `json-roundtrip:true`，ALC 加载与独立进程通过。
- `VMBytecodeSerializationTests.UnionJsonIdentity_RoundTripsThroughVersion22BytecodeWithFilePath`：带项目路径编译的 v2.2 字节码序列化往返后身份与输出一致；既有无文件名内联身份测试保持。

## 3. 自测记录

| 验证 | 结果 | 日志 |
|---|---|---|
| Backends Stage4Union/Result/PersistedIl/VMBytecodeSerialization | 78 通过 / 0 失败 | `logs/stage4-r3-backends-targeted.log` |
| Conformance 全量 | 1279 通过 / 0 失败 | `logs/stage4-r3-conformance.log` |
| 14 个 stage_4 入口 `-s/-f/-il/-vm` | 全 rc=0 `ALL_STAGE4_ORDERED_OK` | `logs/stage4-r3-ordered-corpus.log` |
| R3 collision 探针 + R2 四探针 | collision `-s` 0，`-f/-il/-vm` rc=1 声明身份不一致；R2 四探针保持满足 | `logs/stage4-r3-probes.log` |
| 资源索引/场景清单刷新 | refresh 退出 0（1412 文件）；scenario 退出 0 | `logs/stage4-r3-refresh-index.log` |

## 4. 最终门禁

- 命令：`python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`
- 日志：`logs/stage4-r3-final-gate.log`（START_UTC=2026-12-18T14:20:20Z，END_UTC=2026-12-18T14:24:18Z，**EXIT_CODE=0**）；runId `20261218T142020Z-1ffdf63b`，产物 `tests/artifacts/20261218T142020Z-1ffdf63b/`；正常默认完整 manifest；`knownFailures`/`failures`/`knownDefectRecovered`/`emptyProjects`/`infrastructureErrors` 均为空。
- 七项目全部 `Completed`、`exitCode: 0`：

| 项目 | 总计 | 通过 | 跳过 | 失败 |
|---|---:|---:|---:|---:|
| Parser | 1370 | 1370 | 0 | 0 |
| Conformance | 1279 | 1279 | 0 | 0 |
| Runtime | 408 | 408 | 0 | 0 |
| Backends | 2791 | 2789 | 2（既有递归测试） | 0 |
| Libraries | 170 | 170 | 0 | 0 |
| LanguageServer | 762 | 762 | 0 | 0 |
| Integration | 465 | 465 | 0 | 0 |
| 合计 | 7245 | 7243 | 2 | 0 |

- 正常默认完整门禁通过，未用缩减 manifest、临时 runtime、PGO 关闭或跳过检查替代。

## 5. 停写交接

修复、自测与正常默认全量门禁全部结束后停止写入，交 Codex 主会话复审；未启动审核代理/派人，未提交。
