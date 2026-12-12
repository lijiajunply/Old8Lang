# 可执行数据契约与对账规则

本文件细化已接受方案；字段为开发设计而非仓库现有接口。先在 P1 证明 xUnit discovery 和 TRX 可支持下述身份，否则暂停相关门禁，记录 PoC 并修改方案；不得将动态 Theory 未发现的行当作已覆盖。

## 1. 稳定标识与命名空间

- `runId`：每次运行唯一；同一次分项目测试共享，不复用历史运行 ID。`sourceDigest` 是按 execution.md 排除产物后，对显式纳入路径和文件内容算出的摘要。
- `projectId` 为七项目短名；`profile` 为 default、environment、performance、extended；`platform` 区分 OS、架构、运行时版本。
- `testId` 为明确登记的稳定逻辑 ID，`dataKey` 为测试数据行稳定键；不可把本地化显示名或数据对象的 ToString 当唯一真值。
- Conformance 使用 CaseId、ScenarioId、Mode、Variant 和 AssertionId；Mode 为 Interpreter、Il、Vm，VmRoundTrip 是独立变体，不替代 Vm。单元测试允许 executor 为 Parser、Library、Backend、Lsp、Integration 等。

## 2. 计划与发现

计划条目的最小格式示意：

```json
{
  "schemaVersion": 1, "runId": "example", "sourceDigest": "sha256:...",
  "projectId": "Conformance", "profile": "default", "platform": "linux-x64",
  "testId": "SYN-EXAMPLE-001", "dataKey": "case-01",
  "scenarioId": "SYN-EXAMPLE-001:normal", "executor": "Vm",
  "variant": "direct", "assertionIds": ["value", "write-count"],
  "environment": [], "applicability": "Required"
}
```

执行计划主键为 `(runId, projectId, profile, platform, testId, dataKey, scenarioId, executor, variant)`；assertionIds 是该键必须完成的集合，禁止空集合或重复值。平台与环境适用性独立记录；显式所选环境缺失不是不适用。

静态测试与可枚举 Theory：发现、登记和计划三者双向对账。动态 Theory：在发现时不能枚举的，登记一个确定的 provider ID、数据源指纹、预期枚举方案和运行时行键；P1 必须证明 provider 可确定性枚举并与实际执行逐键关联。provider 失败、枚举为空、重复键或只拿到汇总数量均视为设施错误，禁止按数量猜测行一致。

## 3. 证据

```json
{
  "schemaVersion": 1, "runId": "example", "sourceDigest": "sha256:...",
  "projectId": "Conformance", "testId": "SYN-EXAMPLE-001", "dataKey": "case-01",
  "scenarioId": "SYN-EXAMPLE-001:normal", "executor": "Vm", "variant": "direct",
  "assertionId": "value", "status": "Failed", "stage": "Observe",
  "expected": {"kind": "Int", "value": "2"},
  "actual": {"kind": "Int", "value": "1"},
  "diagnostic": null, "trxResultId": "platform-result-id", "artifactRefs": []
}
```

完整证据需同时携带 profile、platform、catalogVersion、时间和执行终止信息；示例省略字段不代表可省。每个计划键×AssertionId 在最终归档中恰好一个终态。若事件流包含 start/finish，聚合前按 eventId 去重并要求唯一终态；禁止并发直接共享同一文件导致半行。

`status` 至少包括 Passed、Failed、KnownFailure、EnvironmentMissing、Blocked、NotRun、InfrastructureError；计划要求却没有观测记录的断言报告 MissingEvidence，不能把缺失默认为通过。若实际在 Compile 失败导致 Execute 的断言无法观察，保留 Compile 失败，并将剩余断言标为 Blocked；不得只收集第一条断言后声称已检查全部结果。

TRX ResultId 到测试数据行可一对多关联多个 Scenario/Mode/Assertion。校验 TestId/dataKey、完整运行终态、原始 TRX 状态和证据：TRX Passed 而 evidence 有 Failed 是不一致；TRX Failed 的每个失败都必须被证据完整解释。进程崩溃、超时、TRX 不存在或错误退出不得由缺陷基线掩盖。

## 4. 精确缺陷基线

```json
{
  "schemaVersion": 1, "defectId": "DEF-EXAMPLE-001",
  "todoLink": "changes/Todo.md#example", "testId": "SYN-EXAMPLE-001",
  "dataKey": "case-01", "scenarioId": "SYN-EXAMPLE-001:normal",
  "executor": "Vm", "variant": "direct", "platforms": ["linux-x64"],
  "assertionId": "value", "stage": "Observe",
  "expectedRef": "catalog:example:correct",
  "actualFingerprint": {"kind": "Int", "value": "1"},
  "evidenceRef": "artifact:run-id/result", "state": "Active"
}
```

实际条目还应记录问题依据、来源版本和审阅证据。匹配键、阶段、断言及类型化实际值均需一致；字符串只允许测试契约明确指定的换行规范化，不能通配异常类型、错误值或任意平台。应为每个不匹配观察创建独立条目；文件变化、额外异常与已有值错误不能互相放行。

状态：未登记失败→新增回归；经审阅登记且精确匹配→KnownFailure；不同表现→ChangedFailure；正确通过→RecoveredNeedsReview，需清理基线；基线指向的用例未执行→Incomplete。新增基线不能由同一次测试自动生成并接受。`pr` 只放行已审阅且精确匹配，`strict` 对任何 KnownFailure 失败；两种门禁均不能将其记为 Passed。

## 5. 迁移集合和原子切换

迁移期 membership 清单按稳定旧测试键列 `oldOwner`、`newOwner`、`phase`、`activeOwner` 和验证证据。常规运行中旧集合与新集合交集为空，且并集等于本批期望集合；仅 migration-compare 档允许显式双跑，并将双跑结果隔离，不算两条覆盖。

切换顺序：先建立新测试和对应键 → 生成旧/新观察映射 → 比较结果与差异 → 在同一变更中更新 membership、相关规则/CI 和目标入口 → 删除旧方法 → 重跑新集合及集合对账。新旧测试尚未稳定关联时不切换、不删除。

## 6. 必须通过的反例

1. 多端同错、错误类型相同但值改变、已知 VM 错误伴随新的 IL 错误。
2. 缺失模式、缺失第二断言、结果先失败后崩溃、旧 runId 或重复终态。
3. 动态 Theory 零行、重复 dataKey、发现数相同但集合不同。
4. provider 未能枚举、TRX Passed 与 evidence Failed、TRX 缺失。
5. 缺陷恢复、平台不匹配、阶段改变、额外副作用或未登记新缺陷。
6. 旧新集合重叠或遗漏、误把迁移对照算入常规覆盖。
7. 资源和 bin/obj 写入不改变输入指纹；被纳入的未跟踪测试源码变化必须改变指纹。

## 7. 运行结果与许可边界

这些 JSON 样例只定义形状，不能直接运行；必须为 schema、版本迁移、字段类型和未知枚举写校验器。任何无法确认的执行结果均不得计入覆盖分子。P1 最小 PoC 成功后再定具体 Test SDK 提取机制和可复制命令，禁止在未验证前承诺固定 adapter API。

## 8. 证据必须覆盖所有后置检查

当前 `ConformanceHarness` 先记录 report，随后才执行 `ConformanceAssert.Pass`、模式数量和临时目录清理等检查；因此不能认为现有 evidence 与最后 TRX 已对齐。新记录必须在所有观察、模式完整性、fixture 清理和最终断言结束后生成完整终态；发生中断时由外部聚合器标记 Incomplete，不得凭已有部分 Passed 判成功。

测试功能成功但 cleanup 失败、匹配已知产品缺陷且 cleanup 失败、进程在写 JSONL 时崩溃，三种情况都必须阻断；清理类或设施类失败不能加入产品缺陷基线。现有 `EvidenceRecorder.ResolveModeOutcome` 的 case 级 KnownDefectLink 不足以安全分类各模式；迁移后按模式和观察逐项匹配。

现有 ScenarioInventory 只收 catalog-bound 内容，不是所有 Conformance 测试的发现清单。执行器必须分别得到完整测试发现集和 catalog 场景分母，显式关联并双向对账；框架自测、组合和其他非绑定用例仍须在完整发现/执行集合中。
